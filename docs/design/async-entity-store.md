# Design proposal: `IAsyncEntityStore<T, TId>`

Status: **proposal, for review.** This proposal contains the interface and no backend. It refines #95 (Stores v1.1),
leaves room for #96 (Stores v2) and sits next to #86 (in-memory store variants).

The interface is in `src/Olve.Utilities/Stores/Async/` and compiles. Its XML docs are the contract. This document
explains the reasoning.

**Scope (Oliver's decision, 2026-12-20).** This document designs in full what stages 1 and 2 ship: the interface,
indexes and codecs, the in-memory and SQLite backends, a single-instance schema manager, the contract suite and the
1.0.0 release. MongoDB, PostgreSQL and several live instances of different releases each get their own detailed
design, checked by two reviewers, at the start of stages 3 and 4. §12 lists what this design keeps possible for
them and how. §13 records every finding about them that earlier reviews raised, so nothing found is lost.

**Revisions.** All are on 2026-12-20.
- **Revision 1:** the first proposal.
- **Revision 2,** after Oliver's review:
  - a separate schema manager
  - optional codecs
  - fingerprinted index versions
  - a multi-instance protocol
  - the MongoDB client chosen at stage 3
- **Revision 3,** after two reviews:
  - physical naming
  - conditional manager writes
  - target generations and rollback
  - streaming guarantees
  - one no-op rule
  - `StreamAllAsync`
  - bounds, sourcing
  - .NET 11 at 1.0.0
- **Revision 4,** after two second-round reviews. Each change is listed with the finding it answers in
  Appendix A:
  - **Scope:** MongoDB, PostgreSQL and multi-instance are cut to requirements and known issues (§12, §13).
  - **Names:** a hash collision of physical names is refused, never shared. Every table's logical store and
    segment is recorded and checked, and the index-name hash grew to 64 bits (§5).
  - **Contract details:**
    - the exact no-op comparison
    - versions drawn after the read
    - Set and Mutate across a delete and re-add
    - duplicate ids in a batch
    - events per commit, so a call that fails partway has already reported what it committed
    - `DeleteWhereAsync` conditional on the version read
    - caps on page size and batch size
  - **SQLite:**
    - unique violations map by extended result code and column list
    - the lease check and each chunk share one `BEGIN IMMEDIATE`
    - manager writes condition on `(version, sg)`
  - **Indexes:**
    - a building unique index leaves its columns alone when a write keeps the key
    - `In()` reads in index order: grouped by key on unordered indexes, merged across at most 16 keys on ordered
      ones
    - a unique ordered index is stored as `UNIQUE (key, sort)`
    - an enum sort key needs an explicit codec
  - **Fingerprints:** comments and whitespace between tokens are ignored, and a selector that isn't itself a lambda
    is refused.
  - **Stages 1 and 2 have one writing release at a time,** with no instance registry. `OpenAsync` refuses code
    whose declared index versions aren't the ones the manager last applied, and a sweep of the `sg` index catches
    a process that kept running old code.
  - **Generation records** are garbage-collected.
  - **Open questions** are cut to what stages 1 and 2 need, each with a proposed answer (§19).
- **Revision 5** (this one), after two final-check reviews of revision 4. Each change is listed in Appendix B:
  - **Index incarnations:** generation records name a per-creation incarnation, so an index dropped, compacted and
    added back is rebuilt in full instead of trusting stamps from before the drop (§11, §12).
  - **Blocked unique indexes:** `RequireReady` is on by default, `ResolveDuplicatesAsync` resolves duplicates
    without deleting rows, and stores re-read index states while open (§4, §11, question 13).
  - **`MutateWhereAsync`** returns committed, declined and failed counts with a sample of failures (§3).
  - **SQLite whole-index reads** carry the index's `IS NOT NULL` predicate, so they return only indexed rows and
    seek (§4).
  - **In-memory copies:** the in-memory backend keeps only serialized bytes and deserializes every read, so a
    mutated entity can't desynchronise it (§5, question 6).
  - **Fingerprints** are 64 bits, and the manager stores and compares the full SHA-256 identity (§4, §5).
  - Smaller fixes: string literals inside interpolation holes, the id tie-break on unique ordered indexes, the
    in-memory structures named, `SetAsync`'s retry budget, the drift check stated as a boundary (question 20), and
    the ARM question dropped.

The layering:

```
domain service ──► IAsyncEntityStore ◄── IEntityStoreSchemaManager
                   (reads, writes, queries      (tables, index columns, backfill,
                    on a schema that exists)     readiness, verification, drops)
```

## 1. Why

Olve.Pipelines' prod server ran out of memory. Every entity sat in an in-memory `EntityStore` loaded at startup:
runs, attempts, CI runs, pull requests, and versions carrying large manifest JSON. Pipelines' backend has 66
`store.List()` calls, most of them `List().Where(...)` scans. The count is reproducible: in
`github.com/OliverVea/Olve.Pipelines` at commit `46a9ffb` (2026-12-16), run
`grep -rn "\.List()" src/backend --include=*.cs | grep -vi test | wc -l`. A second reviewer reran it and got 66.

What Pipelines needs is a store whose data lives on disk. Reads should go through indexes, and the one real full
pass (retention, cleanup) should stream. The store must eventually work against four backends: in-memory, SQLite,
MongoDB and PostgreSQL.

The query shapes in Pipelines' `List()` calls decide what the interface must express:

| Shape | Example in Olve.Pipelines | How this interface expresses it |
|---|---|---|
| Equality on one key | `previews.Where(p => p.PipelineId == id)` | `EntityIndex<T,TKey>.Equal(key)` |
| Equality on a set of keys | `State is Deploying or Live or Removing` | `EntityIndex<T,TKey>.In(a, b, c)`, grouped by key |
| Equality plus order | failing previews of a pipeline `OrderBy(Pull)`; runs of a pipeline by number | `OrderedIndex<T,TKey,TSort>.Equal(key)`, optionally `.Descending()` |
| Range on a sort key | `RetryAt <= now`; retention by age | `OrderedView<T,TSort>.Query().AtMost(now)`, or `.Below(cutoff)` on an `OrderedIndex` |
| Top-1 by order | `MaxNumber(pipelineId)`, `Max(Sequence) + 1` | `FirstAsync(index.Equal(key).Descending())` |
| Unique lookup | `_byNumber.TryGet((pipelineId, number))` | `FirstAsync(byPipelineNumber.Equal(p).Exactly(n))` on a unique `OrderedIndex` |
| A small "open" subset | active attempts (`a.Status.IsActive()`), live previews | a **partial** index on a stored field: `includeWhen: a => a.Status is AttemptStatus.Queued or AttemptStatus.Running` (§4 explains why not `IsActive()`) |
| Distinct keys | `runs.Select(r => r.PipelineId).Distinct()` | `DistinctKeysAsync(index)` |
| Real full pass | leftover-job cleanup, retention | `StreamAllAsync()`: keyset chunks by id, never a list |
| Count | dashboards, "N active" | `CountAsync(query)`, answered from the index |

Arbitrary predicates are left out on purpose. They can't be fast on every backend, and they can't be translated
without runtime expression compilation, which rules out Native AOT.

## 2. The interface

```csharp
public interface IAsyncEntityStore<T, TId> where T : class, IHasId<TId> where TId : notnull
{
    EntitySchema<T, TId> Schema { get; }
    Event<IReadOnlyList<EntityChange<T, TId>>> Changed { get; }

    // single entity
    ValueTask<T?> GetAsync(TId id, CancellationToken ct = default);
    ValueTask<Result> AddAsync(T entity, CancellationToken ct = default);
    ValueTask<Result> SetAsync(T entity, CancellationToken ct = default);
    ValueTask<Result<T>> MutateAsync(TId id, Func<T, Result<T>> change, CancellationToken ct = default);
    ValueTask<DeletionResult> DeleteAsync(TId id, CancellationToken ct = default);

    // batches: per-entity results, at most StoreOpenOptions.MaxBatchSize items
    ValueTask<IReadOnlyList<T>> GetManyAsync(IReadOnlyCollection<TId> ids, CancellationToken ct = default);
    ValueTask<IReadOnlyList<Result>> SetManyAsync(IReadOnlyList<T> entities, CancellationToken ct = default);
    ValueTask<IReadOnlyList<Result<T>>> MutateManyAsync(IReadOnlyList<TId> ids, Func<T, Result<T>> change, CancellationToken ct = default);
    ValueTask<BulkMutationResult<TId>> MutateWhereAsync(EntityQuery<T> query, Func<T, Result<T>> change, CancellationToken ct = default);
    ValueTask<IReadOnlyList<DeletionResult>> DeleteManyAsync(IReadOnlyList<TId> ids, CancellationToken ct = default);
    ValueTask<long> DeleteWhereAsync(EntityQuery<T> query, CancellationToken ct = default);

    // queries: declared indexes only
    ValueTask<Slice<T>> QueryAsync(EntityQuery<T> query, OffsetPagination page, CancellationToken ct = default);
    ValueTask<T?> FirstAsync(EntityQuery<T> query, CancellationToken ct = default);
    ValueTask<long> CountAsync(EntityQuery<T> query, CancellationToken ct = default);
    IAsyncEnumerable<T> StreamAsync(EntityQuery<T> query, CancellationToken ct = default);
    IAsyncEnumerable<T> StreamAllAsync(CancellationToken ct = default);   // the one full pass, by id
    IAsyncEnumerable<TKey> DistinctKeysAsync<TKey>(IKeyedIndex<T, TKey> index, CancellationToken ct = default);
}

public interface IAsyncEntityStoreProvider : IAsyncDisposable   // one per backend + database
{
    // Checks the layout is the one last applied; never changes it.
    ValueTask<IAsyncEntityStore<T, TId>> OpenAsync<T, TId>(EntitySchema<T, TId> schema,
        StoreSegment segment = default, StoreOpenOptions? options = null, CancellationToken ct = default) …;
}

public interface IEntityStoreSchemaManager   // one per backend, next to its provider
{
    ValueTask<IReadOnlyList<StoreStatus>> GetStatusAsync(IReadOnlyList<StoreTarget> targets, CancellationToken ct = default);
    ValueTask<IReadOnlyList<SchemaChange>> PlanAsync(IReadOnlyList<StoreTarget> targets, CancellationToken ct = default);
    ValueTask<IReadOnlyList<StoreStatus>> ApplyAsync(IReadOnlyList<StoreTarget> targets, SchemaApplyOptions? options = null, CancellationToken ct = default);
    ValueTask<IReadOnlyList<StoreStatus>> ReconcileAsync(IReadOnlyList<StoreTarget> targets, SchemaApplyOptions? options = null, CancellationToken ct = default);
    ValueTask<IReadOnlyList<StoreStatus>> DropRetiredAsync(IReadOnlyList<StoreTarget> targets, CancellationToken ct = default);
    ValueTask<IReadOnlyList<StoreStatus>> CompactAsync(IReadOnlyList<StoreTarget> targets, CancellationToken ct = default);
    ValueTask<IReadOnlyList<StoreStatus>> ResolveDuplicatesAsync<T, TId>(EntitySchema<T, TId> schema, EntityIndex<T> index,
        Func<IReadOnlyList<T>, IReadOnlyList<T>> resolve, StoreSegment segment = default, CancellationToken ct = default) …;
    ValueTask<IReadOnlyList<IndexVerification>> VerifyAsync(StoreTarget target, int sampleSize, CancellationToken ct = default);
}
```

Declaring and using a store:

```csharp
public static class Runs
{
    // No codecs: Id<T>, int, enums (as keys) and DateTimeOffset have built-in defaults. No versions: each index's
    // fingerprint comes from its selector source, captured at compile time.
    public static readonly OrderedIndex<Run, Id<Pipeline>, int> ByPipelineNumber = new(
        "by_pipeline_number", r => r.PipelineId, r => r.Number, unique: true);

    public static readonly EntityIndex<Run, RunStatus> Active = new(
        "active", r => r.Status, includeWhen: r => r.Status == RunStatus.Running);   // a stored field (§4)

    public static readonly OrderedView<Run, DateTimeOffset> ByCreated = new(
        "by_created", r => r.CreatedAt);

    public static readonly EntitySchema<Run, Id<Run>> Schema = new(
        "runs", AppJson.Default.Run, ByPipelineNumber, Active, ByCreated);
}

// At startup, before the stores open (single process), or in a migrate command:
await schemaManager.ApplyAsync([new StoreTarget(Runs.Schema)]);
var runs = await provider.OpenAsync(Runs.Schema);                       // checks the layout, changes nothing
var latest = await runs.FirstAsync(Runs.ByPipelineNumber.Equal(pipelineId).Descending());
var page = await runs.QueryAsync(Runs.ByPipelineNumber.Equal(pipelineId).Descending(), new(0, 50));
var done = await runs.MutateAsync(id, r => r with { Status = RunStatus.Succeeded });
var gone = await runs.DeleteWhereAsync(Runs.ByCreated.Query().Below(now.AddDays(-90)));
```

**What has been checked, and where it can be reproduced:**
- **The interface compiles under `IsAotCompatible` and `TreatWarningsAsErrors`.** Every build of
  `src/Olve.Utilities` reproduces this, and so does CI on this PR. A second reviewer also ran an AOT analyzer build
  (Release) and found 0 IL2xxx/IL3xxx warnings in `Stores/Async`.
- **A throwaway sample was compiled against the interface, published with Native AOT without warnings, and run.**
  It is not in the PR, so treat its results as **unreproducible from the repo**. Stage 1's contract suite and an
  AOT smoke project replace it.
- **What the sample checked:**
  - Codec round trips for `Id<T>`, `ShortId<T>`, enums, `DateTimeOffset?`, and enums by value.
  - Fingerprints were equal across spacing (`r=>r.Status` against `r => r.Status`), comments (`/* v1 */`,
    `// n`, a comment containing an apostrophe), and line breaks.
  - Fingerprints differed for `>=` against `>`, for whitespace inside a string literal, and for a literal inside
    an interpolation hole (`$"{r.Number}{" x"}"` against `$"{r.Number}{"x"}"`).
  - A fingerprint is 16 hex characters and a prefix of the 64-character identity hash. `RequireReady` defaults to
    on.
  - Refused, as expected: method-group and wrapped selectors (`Wrap(r => r.Number)`), a default enum sort key, NaN,
    1001 distinct `In` keys, and 17 keys on an ordered `In`. 1500 keys with 1000 distinct were accepted.
  - The longest table name came out at 63 characters and the longest index name at 52.

## 3. Member by member

**`ValueTask` everywhere.** The in-memory backend, and a tiered store serving from its in-memory tier, finish
synchronously, and `ValueTask` saves them the `Task` allocation. (The in-memory backend still allocates the
entity it deserializes for each read, §5.) On .NET 11, runtime async should also cut the
state-machine cost for database backends without changing the signatures. That is an **assumption** from the
runtime-async design notes, not measured here. Stage 2's benchmarks measure it.

**`where T : class`.** Entities are records. `T?` then means "absent" without wrapping the result in `Result<T>`
or a `(bool, T)` tuple. The synchronous `IEntityStore` keeps allowing structs for Olve.Trains.

**`GetAsync` → `T?`.** Absence is ordinary on a read, so it isn't a failure.

**`AddAsync` and `SetAsync` return `Result`.** #95 had `Task SetAsync`. Unique indexes are now part of the
interface, so a write can be refused (`UniqueIndexViolationProblem`), and the caller has to see that. `AddAsync`
brings back the insert-if-absent that #95 dropped. Pipelines' run creation relies on it: with a unique index on
`(PipelineId, Number)`, the in-process `lock (_createGate)` becomes `AddAsync` plus a retry on a unique violation.

**The no-op rule, exactly.** Let `S(x)` be the UTF-8 bytes of `JsonSerializer.SerializeToUtf8Bytes(x, typeInfo)`
under the schema's type info. A write of `next` over a current entity is a no-op exactly when `S(next)` equals
`S(current)`, where `current` is the stored document deserialized with the same type info.
- **Both sides are serialized by the same code,** so the stored bytes are never compared. Legacy formatting, a
  property order written by older code, and unknown properties the type doesn't map don't count. (PostgreSQL
  `jsonb` reorders keys, so comparing stored bytes would never work there anyway.)
- **A no-op writes nothing.** The version stays and no event fires. So a no-op `Set` **doesn't rewrite a legacy
  document.** The next real change does, from `S(next)`, and that drops unknown properties unless the type has
  `[JsonExtensionData]`.
- **A converter that isn't round-trip stable** (for which `S(Deserialize(S(x)))` differs from `S(x)`) can make an
  unchanged value look changed. That costs one extra write and event, and never loses a change.
- **A lossy converter** (one that truncates precision, say) makes values that differ only in the lost part count as
  equal. That's correct, because storage would lose the difference anyway.
- **The in-memory backend follows the same rule.** It stores only `S(current)` and compares bytes, so a write
  serializes once. Tests written against in-memory therefore hold on SQLite.
- **This is not what `main` does.** `EntityStore` compares with record equality (`EqualityComparer<T>.Default`,
  `src/Olve.Utilities/Stores/EntityStore.cs:78` and `:127`). The new rule differs on purpose. Record equality on a
  record holding a list compares list references, so an equal copy counts as a change. And a database backend
  can't run record equality without deserializing anyway.

**`MutateAsync(id, Func<T, Result<T>>)`.** The delegate is pure and may run more than once. That is today's
meaning, now with a way to decline. A plain `r => r with { … }` converts implicitly through `Result<T>`'s
conversion from `T`, so the common case reads the same. Returning a failure, for example "not active any more",
writes nothing and returns that failure. The call returns the committed value. §6 covers the mechanics.

**Batches.** Each entity's result is independent, in input order, and equal to what consecutive single calls
would have returned.
- **Repeated ids follow the same rule.** `SetManyAsync` applies entities with the same id in input order.
  `MutateManyAsync([id, id])` applies the delegate twice, the second time on the first result. `DeleteManyAsync`
  deletes once and reports not-found for the repeat. `GetManyAsync` reads a repeated id once.
- **The batch never fails as a whole.** Transactions are #96.
- **Every batch call takes at most `StoreOpenOptions.MaxBatchSize` items** (default 10,000). More throws
  `ArgumentOutOfRangeException`, because a batch holds its input and results in memory.
- **`MutateManyAsync` takes one delegate for every id.** A per-id delegate (#95's `(TId, Func)` tuples) costs a
  closure per entity, and one delegate can switch on the entity when the change differs.
- **`MutateWhereAsync` and `DeleteWhereAsync` read the matches in keyset chunks.** So "cancel every running run of
  pipeline X" or "delete runs older than 90 days" never holds the whole match in memory. `DeleteWhereAsync` returns
  a count as `long`.
  - Both condition each write on the version read. A row that changed in between is re-read, and is mutated or
    deleted only if it still matches. So `Before` is always the value replaced or deleted.
  - `MutateWhereAsync` returns a `BulkMutationResult<TId>`: `Committed`, `Declined` and `Failed` counts, and
    `FailureSample`, the first 100 failures in pass order, each an `EntityFailure<TId>(Id, Problem)`. A failure is
    what the same single write would have returned: a unique violation, an invalid key, a key refused by a unique
    index that isn't ready, or `ConcurrencyConflictProblem` after the retry budget. The pass goes on past it.
    Declines are the delegate's own choice, so they are counted, not sampled. So "cancel every running run" that
    lost one run to a busy worker says which run is still running, and why. A deletion can't fail per row, so
    `DeleteWhereAsync` keeps its count.
  - An entity the mutation moves ahead of the cursor is seen and counted again, so the change should be
    idempotent, or the query should filter on the old key.
  - Neither sees an entity that starts matching behind the cursor during the pass.
  - Each chunk is its own transaction and fires its own `Changed` event. A failure leaves earlier chunks committed
    and already reported.

**Queries take an `EntityQuery<T>`.** It is a small struct holding the *encoded* keys and bounds, built only from an
index: its range and direction setters are internal. Backends see `IndexValue`s and never `TKey`, so the query
methods aren't generic per key type. Only `DistinctKeysAsync<TKey>` is generic, because it decodes keys.
- **A store throws `ArgumentException`** for `default(EntityQuery<T>)` and for a query on an index its schema
  doesn't declare.
- **`In(...)` removes duplicate keys, then enforces a cap** on the distinct keys that remain, throwing
  `ArgumentOutOfRangeException` past it:
  - `EntityQuery<T>.MaxKeys` (1000) on an unordered index. SQLite's default limit is 32766 bound parameters
    ([limits](https://www.sqlite.org/limits.html#max_variable_number)).
  - `EntityQuery<T>.MaxOrderedKeys` (16) on an ordered index. §8 explains why it is smaller.

**`QueryAsync` returns `Slice<T>`** with `TotalCount`, the repo's existing paging contract, which the HTTP APIs
already return.
- **Bounds, checked before any read** (each failure throws `ArgumentOutOfRangeException`):
  - `Offset` must be between 0 and `StoreOpenOptions.MaxOffset` (default 10,000).
  - `Limit` must be between 1 and `StoreOpenOptions.MaxLimit` (default 1,000).
  - `OffsetPagination` is `(int Offset, int Limit)` on `main`, and both caps are far below `int.MaxValue`. So
    `Offset + Limit` can't overflow in `Slice.HasMore`.
- **The total saturates.** `Slice<T>.TotalCount` is an `int` while `CountAsync` returns `long`, so `QueryAsync`
  caps the total at `int.MaxValue` instead of widening the shared type.

**`FirstAsync`.** It covers the top-1 and unique-lookup shapes as one indexed `LIMIT 1`.

**`StreamAsync` and `StreamAllAsync`.** Both are keyset-chunked, so they hold no cursor or transaction between
chunks. `StreamAllAsync` is the only full pass, and it is explicit. §8 states what a pass guarantees.

**`Changed`.** §7 covers it.

## 4. Indexes, codecs and fingerprints

An index is declared once, in the schema, as a name and a selector. Optionally it has `unique`, `includeWhen`, a
codec (inferred for built-in key types) and a manual version (a fingerprint otherwise):

- `EntityIndex<T, TKey>`: equality. `Equal(k)` matches in id order, and `In(…)` in (key, id) order.
- `OrderedIndex<T, TKey, TSort>`: an equality prefix plus a sort key, with ranges and direction. Ties on the sort
  key are broken by id, so the order is total and paging is stable.
- `OrderedView<T, TSort>`: a sort key alone. It is an `OrderedIndex` without the prefix.

**How an index reaches storage.** The selector is a `Func<T, TKey>`. On every write the backend calls
`index.TryGetEntry(entity, out key, out sort)` and stores the encoded values as **real columns next to the JSON**,
with a database index over them. This is the key decision of the proposal. The alternative was "generated columns
over `json_extract`", as #95 suggested:

| | **App-computed columns (proposed)** | Generated columns / JSON-path indexes |
|---|---|---|
| Source of truth | the C# selector, the same on every backend | a JSON path string per index, per backend dialect |
| AOT | a delegate call; nothing to translate | needs a path that matches `JsonTypeInfo` naming; deriving it from a lambda needs expression trees |
| Naming drift | none: the column is what the app computed | the path silently breaks if a naming policy or a `[JsonPropertyName]` changes |
| Derived keys (`(PipelineId, Number)`, a lowered string) | any C# expression | only what each dialect's JSON functions can express |
| Write cost | the selectors run in the app; the columns are written with the row | the database extracts from the JSON on write (SQLite VIRTUAL columns on read) |
| Adding an index | backfill: stream rows, compute, write (§11) | `ALTER TABLE ADD COLUMN … GENERATED`, then `CREATE INDEX` |
| v2 database-side updates (#96) | must recompute the columns, or be limited to non-indexed fields | the database keeps the columns right |

In the SQLite spike (§14) both produced the same query plans over the same B-tree. The decision rests on AOT,
naming drift and expressiveness, not speed. Its real costs are the backfill when an index is added or changed, and
that #96's database-side updates can't touch indexed fields without recomputing them.

**Keys are typed in C# and scalar in storage.** `IndexKeyCodec<TKey>` maps a key to one or more `IndexValue`s
(Int64, Double, String, Guid or Boolean), types every backend stores natively.

- **Codecs are optional.** A missing one resolves to `IndexKeyCodec<TKey>.Default`, once per key type, through a
  static generic cache:
  - **Primitives:** `string`, `bool`, `Guid`, `byte`, `short`, `int`, `long`, `uint`, `float`, `double`,
    `DateTimeOffset` and `DateTime` (UTC ticks), and `Id`. Each is found by a `typeof(TKey) == typeof(…)`
    comparison, which AOT folds per instantiation.
  - **`Id<T>` and `ShortId<T>`:** recognised by their generic type definitions and encoded by reinterpreting their
    bytes as the `Guid` or `uint` they wrap (`Unsafe.As`), with no member reflection.
  - **`Nullable<X>`** of any of these, such as Pipelines' `DateTimeOffset? RetryAt`: the codec of `X`.
  - **Enums as keys:** stored **by name**, so renumbering members can't silently corrupt stored keys. The codec's
    identity lists the member names, so renaming, adding or removing a member gives every index on the enum a new
    fingerprint and a rebuild, instead of leaving rows under a name no member has any more.
  - **Enums as sort keys:** names sort alphabetically (`High, Low, Medium`), which nobody means by "ordered". So an
    ordered index or view on an enum sort key without an explicit codec is refused at construction. Pass
    `IndexKeyCodecs.EnumByValue<TEnum>()` to sort by value. Its identity lists names and values, so renumbering
    rebuilds. Or pass `IndexKeyCodecs.Enum<TEnum>()` if alphabetical order is really what you want.
  - **Tuples:** registered by the Stores source generator. A tuple's element codecs can't be reached from an
    unconstrained `TKey` without `MakeGenericMethod`, which AOT forbids. The generator emits a
    `[ModuleInitializer]` that calls `IndexKeyCodecs.Register(IndexKeyCodecs.Composite<A, B>())` for each tuple key
    an index declares, and reports a compile-time error for a key type it can't infer. Until it lands, that line
    is written by hand.
  - **Custom key types:** pass a codec, or register one.
- **The id** is encoded through the schema's id codec, inferred the same way.

**Index versions are fingerprints.** Each selector parameter carries a `[CallerArgumentExpression]` companion, so
the compiler passes the selector's source text into the index.

- **What is hashed.** `EntityIndex.IdentityHash` is the full SHA-256, in hex, over the parts below, and
  `EntityIndex.Fingerprint` is its first 16 hex characters (64 bits). Two versions of one index collide with
  probability about n²/2⁶⁵. The manager also stores the full identity hash with each index version and refuses a
  declared index whose fingerprint matches a stored one with a different identity, so even a collision can't reuse
  another version's columns. The hash is over:
  - the **selector, sort and filter text, tokenized**. Outside literals, comments are dropped and whitespace is
    removed. One space is kept only where removing it would join two tokens: two identifier characters, or two
    operator characters, so `> =` stays different from `>=`. String, char, verbatim and raw literals are copied
    as they are, so `"a  b"` and `"a b"` are different keys. An interpolated string is copied whole, holes
    included: a string literal nested in a hole (`$"{r.A + "  "}"`) no longer ends the outer literal early, so
    editing it changes the fingerprint. Whitespace inside a hole is kept too, which can only cost a needless
    rebuild, never a missed one.
  - the column kinds and uniqueness
  - the **identity of each codec**, for example `int64`, `utc-ticks`,
    `enum-name:RunStatus(Running,Succeeded,Failed)`, `enum-value:Priority(Low=0,Medium=1,High=2)`, `(guid,int64)`,
    or the name a custom codec gives
- **What changes it.** Editing a selector makes a new index version by itself. Reformatting, `dotnet format` and
  edited comments don't. Renaming the lambda parameter (`r =>` to `run =>`) or adding redundant parentheses does,
  and costs a rebuild. That's the price of not parsing C#.
- **A manual `version:`** pins the fingerprint, for a refactor that keeps the meaning. Raising it forces a rebuild.
- **Only lambdas are accepted.** A selector must itself be a lambda (`r => …`, `(Run r) => …`, optionally
  `static`) or an anonymous method (`delegate`). A variable, a method group (`Runs.StatusOf`) or a call that
  builds a selector (`Wrap(r => r.A)`) hides its logic in text the fingerprint can't see. The constructor throws
  `ArgumentException` unless a manual `version:` takes responsibility.
- **The fingerprint is part of the column names:** `ix_<name>_<fingerprint>_k<n>` (§5). Two versions of an index
  are two sets of columns, and old and new code never overwrite each other's.
- **What it can't see.** These are invisible to the fingerprint:
  - a change inside a member the selector calls (the body of `IsActive` in `r => r.IsActive`)
  - the value of a captured variable or static field (`cut` in `r => r.A > cut`)
  - a change in what a custom codec does without a change of its identity

  The schema manager's sampled verification (§11) is a **check** for those, **not a guarantee**.

  **An accepted boundary.** Oliver's requirement that index drift be caught holds for everything the fingerprint
  sees. For what it can't see, the sampled check is probabilistic: a drift in a rare entity can pass it (§11 gives
  the odds). This design states that as a boundary of the requirement rather than claiming more. Whether to accept
  it, and what to add if not, is §19 question 20.

**Where index drift can come from, and the recommendation.** Stored index values drift from what the code would
compute only when the outcome of a selector or `includeWhen` depends on something its own text doesn't show:
- a member with a body (`IsActive`), a method or a helper
- a captured variable or a static field
- a custom codec whose behaviour changed under the same identity

A selector that reads stored fields and literals only (`r => r.Status`, `r => (r.PipelineId, r.Number)`,
`r => r.Status == RunStatus.Running`) is fully covered by its fingerprint.

So the recommendation is to **index stored fields**: `r => r.Status` with `includeWhen: r => r.Status ==
RunStatus.Running`, rather than `r => r.IsActive`. Computed selectors stay allowed, covered by the fingerprint for
their own text and by the sampled check for the rest. This is a recommendation, not a rule the library enforces
(§19, question 14).

**Order.**
- **Strings** compare by Unicode code point: SQLite `BINARY` over UTF-8, and in memory `IndexValue.CompareTo`.
  `string.CompareOrdinal` compares UTF-16 code units, which puts U+FF5E after U+1F600, so the in-memory backend
  doesn't use it.
- **Numbers** compare numerically and **booleans** false-first.
- **NaN can't be a key.** The codec refuses it and the write fails with `InvalidIndexKeyProblem`. `-0.0` is
  stored as `0.0`.
- **GUIDs** order by `Guid.CompareTo`. That equals comparing `ToByteArray(bigEndian: true)` byte by byte, and SQLite
  stores GUID ids and keys as exactly those 16 bytes. So in-memory and SQLite return the same order for `Id<T>`
  ids, keys and tie-breaks. A probe sorting 2,000 random GUIDs by the field-wise comparison and by big-endian bytes
  gave the same order, and so did .NET sorting 2,000 random GUIDs with `Guid.CompareTo` against ordinal order of `ToByteArray(bigEndian: true)`. Later backends must store GUIDs in a form with the same order.
- **Ties** are broken by the encoded id, so paging is stable and identical on both backends. The in-memory
  structures order ids by their encoded `IndexValue`s, never by `TId`'s own comparer.

**Null keys and failing selectors.**
- **A null key or sort key is never indexed**, the same as an `includeWhen` that returns false. So
  `OrderedView<Preview, DateTimeOffset?>` over `RetryAt` holds only the previews that have one. A null key is not a
  failure.
- **A selector or codec that throws is a failure.** The write fails with `InvalidIndexKeyProblem` naming the index,
  instead of an exception escaping the store.

**Partial indexes** (`includeWhen`) keep "the open ones" cheap without holding them in memory. An index of active
attempts holds only active attempts.

**Every SQLite index is partial, and every query on it says so.** An entity outside an index (a null key or sort
key, or `includeWhen` false) has NULL in that index's columns. So every database index is created with
`WHERE <first column> IS NOT NULL`, the first key column, or the first sort column of an `OrderedView`. And every
query the store runs on an index repeats that predicate, including the whole-index reads: `DistinctKeysAsync`,
`CountAsync` without keys, and an `OrderedView` with no range. Without it, a whole-index read returns rows that
aren't in the index (a NULL key decoded as a `TKey`, or left-out entities sorted first), and SQLite can't use a
partial index for it, so it scans the table and sorts. The third-round Claude review probed this on SQLite 3.45.1:
without the predicate, `SELECT DISTINCT k0` and `ORDER BY s0, id` planned `SCAN runs` with a temp B-tree over a
partial index; with it, both planned `SEARCH … USING (COVERING) INDEX (k0>?)`. The contract suite pins it (§15).

**Unique ordered indexes are stored without the id.** A non-unique ordered index is stored over
`(key…, sort…, id)`, which gives the total order. A unique one can't use that shape, because adding `id` makes
every entry unique. It is stored as `UNIQUE (key…, sort…)` instead. Its ties can't exist, so the order is already
total, and the backend leaves `id` out of `ORDER BY` and of the keyset for such an index: `ORDER BY s` and
`s > ?` instead of `ORDER BY s, id` and `(s, id) > (?, ?)`. With `id` left in, SQLite adds `USE TEMP B-TREE FOR
RIGHT PART OF ORDER BY` (probed by the third-round Claude review). In SQLite, `WHERE k = ? ORDER BY s`, the keyset form `k = ? AND s > ?` and `s <= ? … DESC LIMIT 1` all read
that index without a temp B-tree. This was checked with `EXPLAIN QUERY PLAN` on SQLite 3.45.1.

**A unique index that isn't ready.** While a unique index is `Building`, rows not yet backfilled have no value in
its columns, so the constraint can't see their keys. The rule for a store write, by what the write does to the
entity's key in that index:

| The write… | Outcome |
|---|---|
| sets a key the row didn't have, or changes it | refused with `IndexNotReadyProblem(IndexName)`, a `Result`, nothing written |
| keeps the entity's key | goes through, but **leaves that index's columns as they are** and stamps `sg` with a generation that lacks the index, so the catch-up fills them later. It neither fills the columns nor can fail on them |
| takes the entity out of the index (`includeWhen` false, null key) | goes through and clears the columns, which is always safe |

The "keeps the key" row matters when existing rows hold a duplicate. Rows X and Y share key k from before the index
existed. The backfill fills X and fails on Y, so the index stays `Building` with the duplicate listed. Writes to Y
still succeed, because they don't touch the column.

**A blocked unique index is an outage for new keys,** so it must not open silently. For Pipelines' unique
`(PipelineId, Number)`, every `AddAsync` of a new run sets a new key and would be refused until the duplicate is
gone. And renumbering X or Y changes its key, so the store itself could resolve the duplicate only by deleting a
row. Three rules follow:
- **`StoreOpenOptions.RequireReady` is on by default.** With one writing release at a time the manager runs
  first, so a `Building` index at open means something blocks it. `OpenAsync` throws
  `StoreSchemaNotReadyException`, naming the index and its blocker (the colliding keys), and the app fails at
  startup instead of refusing writes later. Turning it off starts the app anyway, with the refusals above.
- **The manager resolves duplicates without deleting rows.** `ResolveDuplicatesAsync(schema, index, resolve)`
  runs under the migration lease while no release serves. It passes each group of entities sharing a key to the
  app's `resolve` delegate (renumber all but one, say) and writes the replacements it returns: the same ids, a new
  version, stamped and with the index columns filled. Each group commits in one transaction, conditional on no
  entity of the group having changed. A replacement that collides again is reported in `Blocker`, and a rerun
  continues. Once no duplicate is left, the catch-up makes the index `Ready`. Manager writes fire no `Changed`
  events, because no store is open.
- **An open store re-reads index states.** At open, after a write hits a not-ready index (at most once a second),
  and every 30 seconds on the app's `TimeProvider`. So with `RequireReady` off, an index the manager makes
  ready stops refusing keys without a restart.

**Who creates the "generation that lacks U".** The store does, inside the write's own `BEGIN IMMEDIATE`: it looks
up or inserts the generation record for "the target minus U" before stamping the row. Reconcile's garbage
collection of unreferenced records also runs inside `BEGIN IMMEDIATE`, so SQLite's single writer orders the two:
the GC never deletes a record a committed row references, and a store write never stamps a record the GC deleted.

### How the two stage-1/2 backends answer each query

Table `runs`: `id`, `version`, `sg` (schema generation, §11), `data`, plus `ix_<index>_<fp>_k<n>` key columns and
`ix_<index>_<fp>_s<n>` sort columns. The table shortens `ix_a_<fp>_k0` to `k0`, and leaves out the
`k0 IS NOT NULL` (or `s0 IS NOT NULL`) predicate that every SQLite query on an index carries (above). The
in-memory structures are immutable snapshots, swapped as a whole under the write lock (§5).

| Query | SQLite | In-memory |
|---|---|---|
| `Equal(k)` | `WHERE k0 = ? ORDER BY id` on index `(k0, id)` | `ImmutableDictionary<IndexKey, ImmutableSortedSet<id>>` |
| `In(a, b)` (unordered) | a page: `WHERE k0 IN (?, ?) ORDER BY k0, id` on `(k0, id)`, read in index order with no sort. A stream: key by key in key order, `WHERE k0 = ? AND id > ? ORDER BY id LIMIT 500`, then the next key. Both plans were checked with `EXPLAIN QUERY PLAN`: `(k=?)` and `(k=? AND id>?)`, with no temp B-tree. A row-value keyset `(k0, id) > (?, ?)` over the whole `IN` list doesn't seek, so it isn't used | the sets in key order |
| `OrderedIndex.Equal(k).AtMost(s).Descending()` | `WHERE k0 = ? AND s0 <= ? ORDER BY s0 DESC, id DESC` on `(k0, s0, id)`; on a unique index `ORDER BY s0 DESC` on `(k0, s0)` | per-key `ImmutableSortedSet<(sort, id)>` |
| `OrderedIndex.In(a, b)` | one range per key, merged: `UNION ALL` of per-key `… LIMIT n` subqueries, then `ORDER BY s0, id LIMIT n`. Reads at most keys × n rows per chunk | k-way merge of the per-key structures |
| `FirstAsync` | the query + `LIMIT 1` | first element |
| `CountAsync` | `SELECT count(*) … WHERE k0 IS NOT NULL` (and the keys), over the index (covering) | set count |
| `QueryAsync(page)` | `LIMIT ? OFFSET ?` + count | slice |
| `StreamAsync` | keyset chunks: `WHERE (s0, id) > (?, ?) ORDER BY s0, id LIMIT 500` | keyset over the sorted structure, same guarantees (§8) |
| `DistinctKeysAsync` | `SELECT DISTINCT k0 … WHERE k0 IS NOT NULL`, a covering index search, streamed | the dictionary's keys |
| unique | `CREATE UNIQUE INDEX` over `(k…)` or `(k…, s…)` | checked under the write lock |

## 5. Storage: in-memory and SQLite

Each backend package holds three things next to each other:
- the store provider, which reads, writes and queries
- the schema manager (§11)
- the shared `StoreNaming`, public in Olve.Utilities, the only source of physical names

The store never issues DDL.

**Names.** A store name has at most 40 characters. A segment or index name has at most 32: lower-case letters,
digits and single `_`, starting with a letter, with no trailing `_`, no `__` and no `sqlite_` prefix. The physical
forms:

| Name | Form | Longest |
|---|---|---|
| table / collection | `<store>` for the default segment; `<store>__<segment>` when that fits in 63; else `<store>__<segment prefix>__h<10 hex>`, 40 bits of SHA-256(`store/segment`) | 63 |
| column / field | `ix_<index>_<fp>_k<n>`, `ix_<index>_<fp>_s<n>`, with the 16-hex fingerprint | 56 |
| database index | `ix_<index>_<16 hex>`, 64 bits of SHA-256(`table/fingerprint`) | 52 |

- **Long names hash, and a hash collision is refused, never shared.** Truncated hashes are not injective. Two long
  segments of one store collide with probability about n²/2⁴¹: 0.27% at 77,000 segments. So the meta records store
  every table's **logical store and segment**. The manager refuses to create, and the provider refuses to open, a
  table whose record names a different owner.
- **Index names get the same ownership check.** Index names carry 64 bits of a hash of the table and the
  fingerprint (about n²/2⁶⁵), so two segments, or two versions of one index, get different names.
  Before treating an existing index of the expected name as built, the manager checks it belongs to the expected
  table (SQLite `sqlite_master.tbl_name`).
- **Names can't collide by construction.** Names contain no `__` of their own, so the plain and hashed table forms
  can't collide with each other. The meta tables start with `__olve_`, which no store name can.
- **The meta records map hashed tables back to stores.** Tenant tables named like `…__tenant_0__h88fb892fe9` are
  identified that way.
- **Quoting and parameters.** Identifiers are always quoted, so a name that is a reserved word (`order`, `user`)
  still works. Key values travel only as bound parameters, never in SQL text.

**SQLite** (`Microsoft.Data.Sqlite`, raw ADO.NET):
- **The table:** `id` (the encoded id: a GUID as BLOB(16) of big-endian bytes, a string as TEXT) `PRIMARY KEY`, `version INTEGER NOT NULL`, `sg INTEGER NOT NULL`, `data BLOB
  NOT NULL`, the index columns, and an index on `sg`. It is an ordinary rowid table, not `WITHOUT ROWID`, because
  rows carry large JSON and the spike measured `WITHOUT ROWID` 3-19x slower for those reads.
- **`data`** holds UTF-8 JSON. SQLite's binary JSONB is an option if #96 needs `json_*` functions.
- **The connection:** WAL mode with `synchronous=NORMAL` and `busy_timeout` of 5 s. One write connection guarded
  by a `SemaphoreSlim` (SQLite has one writer anyway) and a small pool of read connections.
- **Meta tables in the same file:**

  | Table | Holds |
  |---|---|
  | `__olve_store_tables` | physical table → logical store and segment |
  | `__olve_store_indexes` | one row per **incarnation** of an index version (its row id is the incarnation id, §11): name, fingerprint, full identity hash, columns, state, blocker, backfill progress, `retired_at`, `dropped_at` |
  | `__olve_store_generations` | per table: generation number → its set of incarnation ids; which one is the target, and when it was applied |
  | `__olve_store_sequences` | per table, so per store **and segment**: the version counter (§6) |
  | `__olve_store_locks` | per table: lease owner, expiry, fencing token (§11) |

**In-memory**: a new class, not today's `EntityStore`, because it must honour the same contract: versions, unique
indexes, the JSON no-op rule and `Slice` order.
- **Entities are kept only as their serialized bytes** `S(x)`, never as objects. Every read deserializes a fresh
  instance, and so does every input to a `MutateAsync` delegate. Mutating a returned entity, an entity passed to
  `AddAsync`, or a delegate's input therefore changes nothing stored, exactly as on SQLite. The interface says
  entities are immutable values, but `where T : class` can't enforce it, and cached objects would let a mutation
  show in reads while the bytes and index entries stayed old. The cost is a deserialization and its allocation
  per read. The in-memory backend is for tests and small data, and the synchronous `EntityStore` stays the fast
  path (§19, question 6).
- **Index structures** are immutable: `ImmutableDictionary<IndexKey, ImmutableSortedSet<…>>` per unordered index
  and `ImmutableSortedSet<(sort, id)>` per key of an ordered one, plus the id → bytes map. A write builds the new
  snapshot and swaps it in as one reference under one write lock per store. The lock covers only the
  compare-and-swap, never the `MutateAsync` delegate (§6).
- **Reads are lock-free:** each takes the current snapshot reference and reads it, in line with #86.
- **Its schema manager** registers the schema in the provider's catalogue and builds the index structures, so the
  same "apply, then open" order holds. Nothing persists, so every index is ready as soon as it is applied.

## 6. Writes, optimistic concurrency, batches

**Versions.** Every row has a `version`, an int64 drawn from **one sequence per store and segment** on every
committed change, deletes included.
- **When it is drawn:** after the read the write is based on, and anew for every attempt and every retried row.
  So a version can never go backwards for an entity. In memory it is an `Interlocked.Increment` counter per
  store. In SQLite it is the counter row in `__olve_store_sequences`, bumped inside the write transaction. SQLite
  has one writer, so the order is commit order.
- **A conditional write compares the version it read** (`WHERE id = ? AND version = ?`). A delete and re-add of
  the same id in between gives the row a new, higher version, so the write is a conflict and is retried. It is
  never mistaken for the row it read. There is no ABA.
- **A delete draws a number too,** and `EntityChange.Version` for a delete is that number.

**Reads and writes.** On every backend the store reads, runs any delegate outside any store lock or transaction,
then makes a conditional write. The delegate can therefore run more than once, and a slow delegate never blocks
other writers.

- **`MutateAsync`:**
  1. Read `(data, version)`. If the row is absent, return `NotFoundProblem`.
  2. Deserialize and run the delegate. If it declines, return its failure. If the result is a no-op (§3), return
     without writing.
  3. In SQLite, `BEGIN IMMEDIATE`, then
     `UPDATE … SET data = ?, version = <next>, sg = ?, ix_… = ? WHERE id = ? AND version = ?`, then commit.
  4. If no row changed, re-read and retry, up to a per-store budget (default 10, as today), then return
     `ConcurrencyConflictProblem`.

  A delete in between makes step 4's re-read find nothing, so the call returns `NotFoundProblem`. A re-add in
  between is retried against the new entity.
- **`SetAsync`** needs `Before`, the value it replaced. It is `MutateAsync` with a constant delegate, except
  when the row is absent: then it inserts (`INSERT … ON CONFLICT (id) DO NOTHING`, an insert that targets the
  primary key only). If another writer inserted first, it goes back to the read. If the entity is deleted between
  the read and the write, the retry finds it absent and adds it, an `Added` change with no `Before`: Set means
  "make it this value". In SQLite the whole loop runs inside one `BEGIN IMMEDIATE`, so it never conflicts, never
  retries and never returns `ConcurrencyConflictProblem`. The retry budget applies only on a backend whose read
  runs outside the write's transaction (the `SetAsync` XML docs say the same).
- **`AddAsync`** inserts the same way. Losing the insert is `EntityExistsProblem`.
- **Batches.**
  - **SQLite:** one read for the batch (`WHERE id IN (…)`, chunked under the parameter limit), the delegates in the
    app, then one `BEGIN IMMEDIATE` transaction per statement-sized chunk with the conditional writes. Rows with a
    version conflict are re-read and retried on their own. One row's conflict, unique violation or invalid key
    never fails the others, because SQLite reports constraint failures per statement, and each row is its own
    prepared statement inside the transaction. Repeated ids are applied in input order (§3).
  - **In-memory:** the same, under the write lock per row.
- **Concurrent single calls are never batched implicitly.**

**Unique violations in SQLite.** SQLite doesn't report the constraint's name. A primary-key collision is extended
result code `SQLITE_CONSTRAINT_PRIMARYKEY` (1555) with `UNIQUE constraint failed: runs.id`. A unique index is
`SQLITE_CONSTRAINT_UNIQUE` (2067) with the column list, `UNIQUE constraint failed: runs.ix_p_<fp>_k0,
runs.ix_p_<fp>_s0`. Both were checked with SQLite 3.45.1.
- **1555** maps to `EntityExistsProblem` from `AddAsync`. Inside `SetAsync` it means "another writer inserted
  first", so the write is retried.
- **2067** maps to `UniqueIndexViolationProblem`, with `IndexName` taken from the columns through
  `EntityIndex.ColumnPrefix`.

The constraint is authoritative, with no check-then-write race. A unique index that isn't ready follows §4's rule.

**Invalid keys:** a selector or codec that throws, or a NaN, fails that entity with `InvalidIndexKeyProblem` and
writes nothing.

## 7. Change events

`Changed` is the repo's existing synchronous `Event<T>`. It fires **after each commit**, with every change that
commit made, as an `IReadOnlyList<EntityChange<T, TId>>` of `(Kind, Id, Before, After, Version)`.
- **How often:** once for a single write, once per committed statement or transaction of a batch (a batch that fits
  one commit fires once), and once per chunk for `MutateWhereAsync` and `DeleteWhereAsync`.
- **A call that throws or is cancelled partway has already reported everything it committed.** Revision 3 fired
  once per call "after all its statements … have committed". A batch that failed in its third statement would then
  have reported nothing for the first two, which had committed.
- **Never** for a rolled-back write, a no-op, a declined mutation or a missing id.
- **Why one event, not today's `OnAdded`/`OnUpdated`/`OnDeleted` triple:** a batch fires one dispatch per commit,
  not N; the SSE bridge and the tiered store want one ordered stream; and `Kind` still separates the three.
- **Why the synchronous `Event<T>`:**
  - It matches the rest of the repo.
  - Handlers that derive state see a change before the write returns.
  - SSE subscribers put changes into their own `Channel` at the subscription site, as the `Event<T>` docs already
    advise.
  - It fires outside the write lock, so a slow handler doesn't stall other writers.
- **Ordering:** calls from different threads can deliver out of order. `Version` orders the changes of each entity,
  across a delete and a re-add, so a consumer keeps the highest version per id. On the in-memory and SQLite
  backends, versions are also commit order across entities.
- **In-process only.** `Changed` covers this store's own writes in this process. A cross-instance feed is a stage
  3/4 concern (§12).

## 8. Paging and streaming

- **`QueryAsync`** returns `Slice<T>` with `TotalCount`, so each page costs two indexed reads: the page and a count.
  - The count reads only the index. At Pipelines' scale (thousands of runs per pipeline), the SQLite spike supports
    "well under a millisecond". It is a throwaway measurement (§14).
  - Deep offsets get slower, because the skipped rows are still walked, hence `MaxOffset` and `MaxLimit` (§3).
  - A pipeline with more than 10,000 runs can't page past the cap. `StreamAsync` reaches them, and a keyset
    "load more" cursor is §19 question 4.
- **`StreamAsync`** is for bulk work. It runs keyset chunks of about 500 rows ("after `(sort, id)`"), so every
  chunk of an `Equal` or range query is an index seek. It holds no snapshot. What a pass guarantees:
  - An entity whose position in the order doesn't change during the pass appears **exactly once** if it is
    present throughout, and maybe if it is added or removed during it.
  - An entity whose **sort key changes** during the pass can be **missed** (it moved behind the cursor) or
    **appear twice** (it moved ahead of it). Keyset paging can't avoid that without a snapshot.
  - Id order (`StreamAllAsync`) and sort keys the app never changes (run number, creation time) keep the
    exactly-once guarantee.
  - The same holds for `MutateWhereAsync` and `DeleteWhereAsync`, which read the same way (§3).
- **`In(...)` on an ordered index** must merge several index ranges in sort order. Run as one query, it sorts every
  match in each chunk: a second reviewer measured a temp B-tree on SQLite and a Sort node on PostgreSQL, about
  O(N²/500) work over a stream. So backends run one range per key and merge them, which reads at most
  keys × chunk-size rows per chunk. That is why ordered `In` is capped at 16 keys.
- **`In(...)` on an unordered index** is ordered by (key, id), not by id. The `(k0, id)` index then serves it in
  order with no sort at all. A stream walks it key by key, seeking `k0 = ? AND id > ?` within the current key.
  A row-value keyset over the whole `IN` list wouldn't seek: SQLite plans it as `(k=?)` alone and rescans
  earlier rows on every chunk.

## 9. Segmentation

The question is whether a segment or partition key (per tenant, per pipeline, hot vs finished) belongs in the
interface. Three options:

| | A. Segment-free API, segment chosen when opening (**proposed**) | B. Segment parameter on every method | C. Segment as a schema-declared partition of one store |
|---|---|---|---|
| API | `OpenAsync(schema, new StoreSegment("tenant_a"))` returns an ordinary store | `GetAsync(segment, id)`, `QueryAsync(segment, …)` | invisible in calls; the backend partitions by a selector |
| SQLite | a table per segment | the same, chosen per call | not available natively: a leading index column only |
| Cross-segment query | in the app, one store per segment | possible, but each backend fans out | natural |
| Dropping a segment | `DROP TABLE`: instant | the same | depends on the backend |
| Cost | none for unsegmented stores | every call gets a parameter almost nobody uses | uneven backend support; a row moving between partitions on update |

**Recommendation: A in v1.** `StoreSegment` is already on `OpenAsync`. Per-tenant or per-pipeline separation then
needs no interface change, and dropping a whole segment is cheap. A new segment is a new table, so it needs the
schema manager's DDL rights: create tenant segments through the manager (§11).

**Hot vs finished is not segmentation.** It is the tiered store Pipelines plans: open entities in memory, finished
ones in SQLite. That is a composition of two `IAsyncEntityStore`s behind the same interface. Partial indexes
already make "the open ones" a small, cheap query in one store.

## 10. Serialization and Native AOT

- **No reflection, no runtime expressions.** The schema carries a source-generated `JsonTypeInfo<T>`. Every
  backend writes `JsonSerializer.SerializeToUtf8Bytes(entity, typeInfo)` (into a pooled `ArrayBufferWriter` on hot
  paths) and reads with `Deserialize(ReadOnlySpan<byte>, typeInfo)`.
- **EF Core is not used.** Index keys go through explicit codecs, and ids through the schema's id codec. #95
  floated EF Core JSON columns, but EF's query pipeline compiles expressions at runtime, which conflicts with the AOT
  rule.
- **In-memory:** AOT-safe. That rests on the interface files building under the AOT analyzers (§2).
- **SQLite:** `Microsoft.Data.Sqlite` is **assumed** to work under Native AOT. That's unverified here, and stage 2's
  AOT smoke project (publish the contract tests' host with `PublishAot` and run them) is the check.
- `IsAotCompatible` stays on for `Olve.Utilities`.

## 11. The schema manager (single instance)

**The split.** The store does reads, writes and queries against a layout that already exists. It never creates a
table, adds or drops an index column, or backfills. The **schema manager** (`IEntityStoreSchemaManager`), one per
backend, owns the layout:
- it creates stores and records their logical names
- it tracks index versions, adds index columns and database indexes, and backfills them
- it catches up and marks indexes ready
- it verifies stored values against the selectors
- it retires and drops what the last applied schemas no longer declare

`IAsyncEntityStoreProvider.OpenAsync` only **checks**:

| `OpenAsync` finds | Default (`WhenAbsent = Fail`) | `WhenAbsent = Wait` |
|---|---|---|
| store missing, a declared index **Absent**, or the code's declared index versions ≠ the target generation | throws `StoreSchemaNotReadyException` naming each difference and saying to run the schema manager | waits until a manager applies matching schemas, up to `WaitTimeout`, then throws |
| a physical table owned by another logical store or segment | throws | throws |
| a declared index **Building** | throws by default (`RequireReady` is on), naming the index and its blocker (§4). With `RequireReady` off: opens; writes maintain it; queries on it throw `IndexNotReadyException` | waits for it to become ready, up to `WaitTimeout` (with `RequireReady` off, opens as in the default column) |
| all **Ready** | opens | opens |

**Queries on a not-ready index throw**, rather than returning a `Result`. A not-ready index is a deployment state,
not a domain outcome, and keeping it out of the return types keeps every query signature plain.

**Where it runs.** It runs in the app's own binary, because backfill and verification need the app's selectors and
JSON contract. The app hands its schemas over as `StoreTarget`s, one list over the non-generic `IEntitySchema`. The
manager reaches the typed schema through `schema.Accept(visitor)` → `Visit<T, TId>(EntitySchema<T, TId>)`, never
through `MakeGenericMethod`. It runs either:
- **at startup**, before the stores open. This is Pipelines' case, and SQLite's: its file is on a volume pinned to
  one node.
- **or as a migrate command** of the app's CLI (`app migrate-stores`), run by hand or as a job against the same
  file.

Where the backend allows it, give the manager credentials that may change the layout and the stores credentials
that may only read and write rows.

**One writing release at a time.** In stages 1 and 2, only one release writes a store at a time:
- **The new release starts only after the old one has stopped.** A single process, or a Kubernetes Deployment with
  strategy `Recreate`. A default `RollingUpdate` overlaps the two releases.
- **A migrate job runs while no release serves,** between stopping the old one and starting the new one, or it is
  the new release's own startup apply. Running a job while the old release serves would move the target under
  it. Expand-only jobs alongside a serving release are a stage 3/4 concern (§13, item 25).
- **What enforces it:** `OpenAsync` refuses code whose declared index versions differ from the target generation.
  So an old process that restarts after a newer release migrated can't open and write rows the new indexes would
  miss.
- **The safety net:** `ApplyAsync` and `ReconcileAsync` probe the `sg` index for rows stamped with a generation that
  lacks a `Ready` index. Such rows come from a process that was still running old code. If any are found, that
  index goes back to `Building` for a catch-up, with the count in `Blocker`.
- **No instance registry, heartbeat or lease of an instance.** So a crashed process leaves nothing that a restart
  must wait for: the restarted process applies, backfills and opens. Several live releases at once are a stage 3/4
  design (§12).

**The migration lease.** Every mutating manager call holds a lease row in `__olve_store_locks`, with an owner, an
expiry (judged with the app's `TimeProvider`) and a fencing token that grows with every acquisition. This is what
keeps an app's startup manager and a CLI migrate job from racing.
- **It is taken and renewed** in short `BEGIN IMMEDIATE` transactions. `BEGIN IMMEDIATE` takes the write lock up
  front instead of failing later with `SQLITE_BUSY_SNAPSHOT`
  ([result codes](https://www.sqlite.org/rescode.html#busy_snapshot)).
- **Every backfill, catch-up or rebuild chunk checks the token inside the same `BEGIN IMMEDIATE` transaction as its
  writes.** SQLite has one writer at a time, so once another manager has taken the lease, a manager that lost it
  can't commit anything more. Fencing only works when storage rejects stale tokens at write time
  ([fencing tokens](https://martin.kleppmann.com/2016/02/08/how-to-do-distributed-locking.html)), and this is that
  case.
- **Every call is idempotent** and continues where the last run stopped.

**The target generation.** Each `ApplyAsync` records the set of index versions its schemas declare as the store's
target generation; the last call wins. States follow from it:

| Index version | State |
|---|---|
| in the target, columns absent | `Absent` |
| in the target, columns exist, some rows not yet backfilled or caught up, or a unique index blocked by duplicates | `Building` |
| in the target, every row has its values, database index built | `Ready` |
| not in the target, columns still there | `Retiring`; nothing queries it, and it is dropped after `RetainRetiredFor` |

**`ApplyAsync` (expand):**
1. Create missing stores, and record each table's logical store and segment, refusing a physical name another
   store owns. For each target index version with no live incarnation, insert an incarnation record (state
   `Absent`, with its fingerprint and identity hash). Then record the target generation over the incarnation ids.
   `OpenAsync`'s target check compares the code's fingerprints and identity hashes with the target's, read through
   those records.
2. For each target index version that is absent, add its columns, then its database index. In SQLite,
   `ALTER TABLE ADD COLUMN` is a schema change that doesn't touch rows
   ([ALTER TABLE](https://www.sqlite.org/lang_altertable.html#altertabaddcol)). `CREATE INDEX` scans the whole
   table and holds the write lock while it does. That is an app-write pause proportional to the table size, not a
   free step, so stage 2's benchmarks measure it at Pipelines' sizes.
3. **Backfill** in keyset chunks of `ChunkSize` rows, each in its own `BEGIN IMMEDIATE` transaction that first
   checks the lease token. Each row is deserialized, and every target index its `sg` generation lacks is computed.
   - **The write:** `UPDATE … SET ix_… = ?, sg = <target> WHERE id = ? AND version = ? AND sg = ?`. It is
     conditional on both the version and the generation read.
   - **Against store writes:** a store write always draws a new version, so a row a store rewrote in between is
     skipped, and that writer already filled the columns.
   - **Against other manager writes:** another manager's write changes `sg`, so a row it touched is skipped too.
     And the lease check in the same transaction means a manager that lost the lease writes nothing at all.
   - **No version bump, no events.** The backfill doesn't change `version` and fires no events.
   - **A duplicate key** among existing rows makes that row's write fail with a unique violation on index U. The
     row is written again without U's columns, stamped with a generation that lacks U, so the row's other new
     indexes still fill and can become `Ready`. U stays `Building`, and `Blocker` lists up to 10 colliding keys
     (`GROUP BY <key columns> HAVING count(*) > 1 LIMIT 10`).
4. Verify a sample of ready indexes (below), then run `ReconcileAsync`. With `WaitForReady`, keep reconciling until
   every target index is `Ready` or `WaitTimeout` passes. A unique index blocked by duplicates never becomes
   ready by waiting: `ResolveDuplicatesAsync` (§4) or a fix to the data unblocks it.

**`ReconcileAsync`** never changes the target. It does four things:
- **Catch-up:** a `Building` index is caught up, with the same conditional, lease-checked chunks. The rows
  recomputed are those whose `sg` generation lacks it, found through the `sg` index. Once no row lacks it and no
  duplicate blocks it, it is `Ready`.
- **The `sg` sweep:** a `Ready` index with rows stamped by a generation lacking it goes back to `Building`.
- **Retiring and dropping:** an index outside the target is `Retiring`, and is dropped once past
  `RetainRetiredFor` (7 days by default).
- **Generation records:** a record that isn't the target and that no row references (one probe on the `sg` index)
  is deleted. A record exists only while rows carry it. A backfill restamps every row it touches to the target, and
  rows nobody touches keep their old generation. So the number of records is bounded by the generations rows
  actually carry. It is never one per apply forever.

**Dropping.** `ReconcileAsync` drops after the grace period, and `DropRetiredAsync` drops at once. Either way the
database index goes first. SQLite's `DROP COLUMN` fails while an index uses the column, and it rewrites the whole
table when it runs ([ALTER TABLE](https://www.sqlite.org/lang_altertable.html#altertabdropcol)). So SQLite drops
only the index, and the columns go in `CompactAsync`, in a maintenance window. A NULL column costs about one header
byte per row in SQLite's record format ([file format](https://www.sqlite.org/fileformat2.html#record_format)), so
leftover columns are cheap. With one writing release, no live writer still uses a dropped index. Drops while
several releases are live are a known issue for stage 3/4 (§13).

**Incarnations.** Generation records list **incarnation ids**, not index names and fingerprints. Each time the
manager creates an index version's database index (and its columns, unless leftover ones of the same name are
still there), it inserts a new row in `__olve_store_indexes`, and that row's id is the incarnation. Dropping the
database index ends the incarnation (`dropped_at`). Without this, a drop followed by a re-add loses rows:
1. Release A declares index X with fingerprint f1, and every row carries generation G1, which lists X_f1.
2. Release B drops X. Rows B never touches keep G1, so G1 survives the GC and still lists X_f1.
3. After the grace period X's index is dropped, and `CompactAsync` removes its columns.
4. Release A comes back. The selector text is the same, so the fingerprint is f1 again, and the new columns are
   empty.
5. If generations named fingerprints, every row on G1 would seem to have X_f1 already, so the backfill would skip
   it and the catch-up would mark X `Ready` while it misses every row untouched since release A. A unique X's
   constraint couldn't see those keys either.

With incarnations, the re-added X is a new incarnation that no old generation lists. Every row lacks it, so the
backfill recomputes every row. Leftover SQLite columns of the same name (a drop without compaction) still hold the
old incarnation's values, and those can be stale: rows written while the index was undeclared kept keys they no
longer have. So before creating the database index of a new incarnation over leftover columns, the manager sets
them to NULL in lease-checked chunks. Otherwise `CREATE UNIQUE INDEX` would index the stale keys, and the backfill
could hit a false unique violation against a key a row no longer has, a phantom `Blocker` that `RequireReady` turns
into a failed startup. This is
also the rule before compaction: a re-add after a drop always rebuilds, even when the old columns are still there.
That can cost a rebuild the old values might have spared, and keeps one simple rule: after a drop, nothing from the
old incarnation is trusted.

**Rollback** is applying the previous release's schemas. A single process does it by starting the previous image,
whose startup apply runs first. Its index versions re-enter the target. Inside `RetainRetiredFor` their database
index was never dropped, so they keep their incarnation: they go back to `Building`, and the catch-up recomputes
only the rows the newer release wrote, whose `sg` lacks that incarnation. No full rebuild. Past the grace period
the incarnation has ended, so a rollback rebuilds in full (above).

**`VerifyAsync`** also runs in `ApplyAsync`, with `VerifySampleSize`, default 100 rows per index.
1. Pick rows by seeking from random ids (`WHERE id >= ? ORDER BY id LIMIT 1`, repeated), never with
   `ORDER BY random()`, which is a full scan.
2. Recompute each row's entry and compare it with the stored columns.
3. On a mismatch, act per `OnDrift`: `Fail` (the default, naming the index and example ids), `Rebuild` (recompute
   every row with the same conditional, lease-checked chunks) or `Report`.

It is a **check, not a guarantee**. If a fraction `p` of rows has drifted, a sample of `n` finds at least one with
probability `1 - (1 - p)^n`. With `n = 100`:
- drift in 5% of rows is found 99.4% of the time
- drift in 0.5% of rows about 39% of the time
- drift in one row out of a million about 0.01% of the time

So it catches a changed computed member that affects many rows, not a rare edge case, and that is why §4 recommends
indexing stored fields. That is the accepted boundary of the drift requirement (§4, §19 question 20).

**Changing a selector that must stay queryable.** A new fingerprint is a new index version, and it can't answer
queries until it is `Ready`. With startup apply, the backfill finishes before the store opens, so a single process
sees no gap. The price is downtime while the backfill runs, which for Pipelines' sizes is assumed to be seconds
(below). A table too large for that needs migrations alongside a serving release, which is a stage 3/4 design.

**Changes to the entity's JSON** (a new property, a renamed one) are the JSON contract's business: tolerant reading
and defaults. They are not schema-manager work.

**What Pipelines does:**
1. At startup it calls `ApplyAsync`, then `OpenAsync`.
2. A previous process that crashed left nothing to wait for.
3. Backfill runs straight through, and every index is `Ready` before `OpenAsync`.
4. For Pipelines-sized tables (thousands to tens of thousands of rows), this should take seconds. That is an
   **estimate** from the SQLite spike's per-row write cost, not a measured backfill. Stage 2's benchmarks measure
   it.

## 12. Requirements the interface keeps possible (stages 3 and 4)

MongoDB, PostgreSQL and several live instances of different releases each get their own detailed design, checked
by two reviewers, at the start of stages 3 and 4. These are the requirements, and why nothing in the interface or
the stage 1/2 format blocks them:

| Requirement | Why it isn't blocked |
|---|---|
| **MongoDB and PostgreSQL backends** behind the same contract | The interface names no backend type. Queries are `EntityQuery` over `IndexValue`s, and every contract rule (§3, §6, §7) is stated as behaviour, not SQL. |
| **Scalar index fields in MongoDB** (one field per column, partial filters for missing values) | `StoreNaming.ColumnName` already yields one scalar name per column (`ix_<index>_<fp>_k0`). The `IndexKey`/`IndexValue` model never assumes arrays. |
| **Their own physical names** (for example PostgreSQL sequences) | `StoreNaming` is the only source of physical names and gains `SequenceName` with the same hash-plus-ownership rule. `__olve_store_tables` already records logical owners. |
| **Per-row independent batches on PostgreSQL** | The contract fixes the outcome: per-row results, repeated ids in input order, inserts that target only the id conflict (§3, §6), and events per commit. How PostgreSQL meets it is a backend choice. |
| **One ordered version per store and segment** | The rule "drawn after the read, fresh per attempt" is in the contract (`EntityChange.Version`). Cross-entity commit order is only promised for in-memory and SQLite. Other backends state their own. |
| **Fencing that storage enforces on PostgreSQL and MongoDB** | The lease row with its token is in the stage-2 format. The contract only says chunks must be fenced at write time (`IEntityStoreSchemaManager` docs). |
| **Index incarnations on every backend** | Generation records name incarnation ids, not (name, fingerprint), in the stage-1/2 format (§11). Every later backend must do the same: a drop ends an incarnation, and a re-add of the same version starts a new one that no old generation lists, so it rebuilds in full. A MongoDB or PostgreSQL manager that keyed generations by fingerprint would reintroduce the drop-compact-re-add gap. |
| **Several live releases**: an instance registry, generations across instances, catch-up before `Ready`, retiring only once no live instance writes an index | `sg` per row, generation records over incarnations, the target generation and the index states are in the stage-1/2 format. `IndexStatus` takes added details as init-only properties. A registry is a new meta table, and `OpenAsync`'s target check becomes "my generation is acceptable". |
| **A cross-instance change feed** | `Changed` is defined as in-process (§7). A feed is a separate opt-in interface on the provider (for example `IEntityChangeFeed<T, TId>`), polled by `version` or driven by a backend mechanism. Nothing in the store changes. |
| **Online DDL on a shared database** | DDL lives only in the manager, so lock timeouts, concurrent index builds and invalid-index recovery are manager internals. |

## 13. Known issues for the stage 3/4 designs

Every finding about MongoDB, PostgreSQL or several live instances is recorded here. The stage 3/4 designs must
resolve each one or reject it with evidence. Pointers name the review and its item:
- "R2-Claude" is the round-2 Claude review of 279721c, which probed real PostgreSQL 17, MongoDB 8.0 and SQLite
  3.45.1.
- "R2-Codex" is the round-2 Codex review.
- "R1" is a first-round finding fixed in revision 3, whose backend detail moves here.

The review files are not in the repo.

**MongoDB**
1. **Array document shape breaks indexes.** With keys and sort keys stored as arrays, every index is multikey: a
   composite unique key collides per element, an ordered index fails with "cannot index parallel arrays", and a
   range filter matches any element. The fix to start from is one scalar field per column. (R2-Claude B1)
2. **A unique build over un-backfilled documents fails at once,** because a missing field indexes as null. Every
   index needs `partialFilterExpression: { <k0>: { $exists: true } }`, which also implements "a null key is never
   indexed". The `E11000` description in revision 3 was wrong. (R2-Claude B1)
3. **`distinct` doesn't stream.** It returns one document capped at 16 MB, so `DistinctKeysAsync` needs an
   aggregation. (R2-Claude B1)
4. **A version block can go backwards.** Revision 3's "reserve a block per write call" lets an entity's version
   decrease, or a re-add carry a lower number than the delete. Numbers must be drawn after the read, per attempt;
   the contract now says so. Cross-instance ordering of blocks is unsolved. (R2-Claude B14, R2-Codex B4)
5. **Multi-document atomicity needs a replica set,** so "check the token, then `bulkWrite`" isn't atomic on a
   standalone server. (R2-Claude B2)
6. **The `commitQuorum` default** was stated without a source. (R2-Claude R1)
7. **The client choice:** the official driver is not trim- or AOT-annotated
   ([CSHARP-4840](https://jira.mongodb.org/browse/CSHARP-4840) open,
   [CSHARP-4201](https://jira.mongodb.org/browse/CSHARP-4201) closed Won't Fix, both as of 2026-12-20). The choice
   is that driver, JIT-only, or our own AOT-safe client; it changes the document-shape answer. (rev 2 decision,
   former open question 7)

**PostgreSQL**

8. **`unnest` batches aren't per-row.** One unique violation in an `unnest` UPDATE or INSERT fails the whole
   statement, and a duplicate id in a batch UPDATE is silently applied once. The contract outcome is fixed (§3,
   §6), but the mechanism isn't. (R2-Claude B3)
9. **An untargeted `ON CONFLICT DO NOTHING`** swallows unique-index conflicts and loops into
   `ConcurrencyConflictProblem`. It must target `(id)`. (R2-Claude B3)
10. **Sequence names get truncated.** A 63-character table plus `_version_seq` is silently cut, so two segments can
    share a sequence. `StoreNaming.SequenceName` is needed. (R2-Claude B5)
11. **Reading the token doesn't fence.** A plain read of the lease token doesn't block the next acquirer, so a
    chunk committed under token 1 after token 2 was taken. The token must be enforced in each write (a lock row
    held `FOR SHARE` or updated in the transaction), and DDL such as `CREATE/DROP INDEX CONCURRENTLY` can't share
    the transaction. (R2-Claude B2, R2-Codex B3)
12. **Manager writes can overwrite each other:** two managers' chunks condition on the same unchanged version. The
    stage-2 fix is `sg` in the condition plus the atomic lease check. PostgreSQL needs a write-time token.
    (R2-Claude B2, R2-Codex B2)
13. **Online DDL lock queueing:** `ADD COLUMN` needs `ACCESS EXCLUSIVE`, queues behind a long reader, and blocks
    everything behind it. It needs `lock_timeout` plus retry
    ([explicit locking](https://www.postgresql.org/docs/current/explicit-locking.html)). (R2-Claude B18)
14. **A failed or interrupted `CREATE INDEX CONCURRENTLY`** leaves an `INVALID` index. It must be detected through
    `pg_index.indisvalid`, dropped and rebuilt. CIC scans the heap twice, so building it over empty columns isn't
    cheap ([CREATE INDEX](https://www.postgresql.org/docs/current/sql-createindex.html#SQL-CREATEINDEX-CONCURRENTLY)).
    (R1 item 8, R2-Claude R1)
15. **Index-name ownership:** besides the 64-bit hash, check that `pg_index.indrelid` is the expected table.
    (R2-Claude B6)
16. **The column limit:** a table holds at most 1600 columns, counting dropped ones until a rewrite
    ([limits](https://www.postgresql.org/docs/current/limits.html)). `DROP COLUMN` is catalog-only, and needs a
    short `ACCESS EXCLUSIVE` lock under `lock_timeout`. (R1 item 4)
17. **Cross-entity version order:** `nextval()` is not commit order across transactions, which matters for a "since
    N" feed. (R1 item 14)
18. **`jsonb`, `json` or `bytea` for `data`.** `jsonb` is queryable (#96), and the others are cheaper to write.
    (former open question 8)
19. **AOT through `NpgsqlSlimDataSourceBuilder`** is an assumption. It needs an AOT smoke test. (R1 item 15)

**Several live instances**

20. **A shared or fixed instance id** used during a rolling update lets the new pod replace the old pod's
    registration while the old one still writes, so an index becomes `Ready` with missing rows. Ids need to be
    unique per process, or an (id, incarnation) pair. (R2-Claude B4 scenario 1)
21. **Zombie writers:** an instance paused past its lease resumes and writes rows without a new index. Stores should
    refuse writes once their last heartbeat is older than the lease minus a margin. The `sg` sweep from §11 is the
    backstop. (R2-Claude B4 scenario 2)
22. **Restart after a crash with a registry:** a restarting single replica must not wait on its own dead
    registration (fixed in stages 1-2 by having no registry). The fix must not reintroduce item 20. (R2-Claude B7)
23. **Drops versus live writers:** never drop while a live instance writes an index, unless overridden explicitly.
    (R2-Claude B8)
24. **Retiring with live instances:** a retiring index stays usable while every live instance still writes it, and
    becomes not-ready from the first heartbeat at which one doesn't. This was revision 3's rule. (R1 item 4)
25. **Who moves the target:** with several instances, only the migrate step may apply, or an old instance
    restarting mid-rollout moves the target back. Enforce it or document it? (R2-Claude R4/B7, former open question
    22)
26. **Cross-instance event ordering:** `Changed` is local, so SSE on other replicas needs a durable feed (outbox,
    change stream or polling by `version`), with defined semantics for gaps and deletes. (R2-Codex B8)
27. **The heartbeat clock:** the app's `TimeProvider` (testable, relies on synced clocks) or the database's clock
    (immune to skew). (former open question 13)
28. **Removing an index used by old instances:** "retire, old instances throw after their next refresh, remove in
    two deploys", or refuse until no live instance has queried it recently. (former open question 14)
29. **Per-tenant segments need DDL at tenant creation,** which conflicts with separate DDL and DML credentials
    unless tenant creation runs as a manager job. (R2-Claude R4)
30. **The real-database CI job:** a `.pipelines/` step with a shared pool of MongoDB and PostgreSQL deployments,
    leased per test group, excluded from GitHub Actions. Should it be a required check on PRs to `main`? Proposed:
    yes, from stage 3. (revision 3 §13, former open question 18)

## 14. Performance expectations

- **No hidden full scans.** Every query method is an index seek or range, or a merge of a bounded number of ranges
  (ordered `In`). The only table scan is `StreamAllAsync`, which is visible in code review. A query over a whole
  index (an `OrderedView` with no range, `CountAsync` of an index without keys, `DistinctKeysAsync`) reads the
  whole index, linear in the index's size, and never the table: in SQLite it carries the `IS NOT NULL` predicate,
  so it is a search over the partial index (§4).
- **Memory** scales with the page (at most `MaxLimit`), the chunk or the batch (at most `MaxBatchSize`), not the
  table. This is the property Pipelines needs.
- **Round trips.** A read takes one. A write takes a read and a conditional write, plus one more per conflict. On
  SQLite, `SetAsync` runs both in one `BEGIN IMMEDIATE` transaction. `MutateAsync` reads outside the transaction,
  because its delegate runs outside any transaction. A batch takes one read and one write transaction per
  statement-sized chunk, plus one per conflicted row.
- **Allocations.**
  - Single-column keys encode without allocating (`IndexValue` and `IndexKey` are structs), and a composite key
    allocates one small array.
  - Rows deserialize from pooled buffers.
  - The in-memory backend deserializes each entity it returns, one allocation per entity, as SQLite does (§5).
- **The SQLite spike** (Python `sqlite3` against SQLite 3.45, rows of about 2 KB JSON, WAL) was a throwaway script
  in a scratch directory, not in the PR. Its numbers are **unreproducible from the repo**, and stage 2's
  BenchmarkDotNet suite in C# replaces them and decides. What it showed:
  - Both layouts produced the same query plans (`SEARCH … USING INDEX`).
  - At 100k rows, with JSON stored as TEXT in both, over two runs:

    | Query | App-computed columns | Generated columns |
    |---|---|---|
    | per-pipeline "newest 50" | 0.07-0.08 ms | 0.08 ms |
    | "all running" (1,000 rows) | 1.7-2.6 ms | 1.6-1.8 ms |
    | the same filter by `json_extract`, no index | 172-182 ms | 184-186 ms |

  - `WITHOUT ROWID` with 2 KB rows made those reads 3-19x slower.

## 15. Test plan

**One contract suite.** It is an abstract TUnit class, `AsyncEntityStoreContract`, that each backend's test project
inherits with `[InheritsTests]`, supplying a factory for a fresh, isolated store. Every backend runs it exactly once:
each backend is a different configuration, and nothing runs twice against the same one. It covers:

- **The basic operations:** get, add, set, mutate and delete, with their results and problem types (messages
  asserted).
- **The no-op rule:**
  - A value with the same `S(x)` writes nothing, keeps the version and fires nothing. That includes a record holding
    an equal copy of a list, which record equality would call a change.
  - A stored document with an unknown property and different formatting counts as equal, and keeps its bytes after
    a no-op `Set`.
  - A converter that isn't round-trip stable causes one extra write, never a lost one.
- **Optimistic concurrency:** two mutators racing on one id both commit, with the delegate re-run.
  - The delegate itself is where the two interleave: it waits on a signal while the other writer commits. That
    needs no sleeps, no test-only members and no `InternalsVisibleTo`.
  - The same pattern drives a delete, and a delete-then-re-add, between the read and the write. `MutateAsync`
    returns `NotFoundProblem` or retries against the new entity. `SetAsync` re-adds with no `Before`. Versions
    strictly increase.
- **Failures:**
  - the retry budget is exhausted into `ConcurrencyConflictProblem`
  - a declined mutation writes nothing
- **Batches:**
  - They equal consecutive single calls, row by row, including repeated ids.
  - One row's conflict, unique violation or invalid key doesn't fail the others.
  - A batch over `MaxBatchSize` throws.
- **Unique indexes:**
  - Enforced on add, set and mutate, including two concurrent adds, with `IndexName` on the problem.
  - A primary-key collision on `AddAsync` is `EntityExistsProblem`.
  - While the index is `Building`: a new key is refused with `IndexNotReadyProblem`, and a write keeping the key
    succeeds, leaves the column untouched, and is filled by the catch-up. That includes the row blocked by a
    pre-existing duplicate.
- **Invalid keys:** a throwing selector and a NaN key fail with `InvalidIndexKeyProblem`, and a null key leaves the
  entity out of the index.
- **Whole-index reads skip left-out entities:** with entities whose key or sort key is null, or whose
  `includeWhen` is false, `DistinctKeysAsync`, `CountAsync` without keys and an `OrderedView` read with no range
  return only indexed entities. On SQLite the same rows also assert `EXPLAIN QUERY PLAN` shows a `SEARCH` on the
  index and no temp B-tree, for a plain and a partial index, and for a unique ordered index read by key and sort.
- **Copies:** mutating an entity returned by `GetAsync`, an entity after passing it to `AddAsync`, and a
  `MutateAsync` delegate's input before declining, changes nothing: reads, queries and the next no-op check see
  the stored value. This runs on every backend, so in-memory can't drift from SQLite.
- **`MutateWhereAsync` failures:** a pass with a unique violation, a throwing selector and a declined entity
  returns the right counts, and the sample names each failed id with its problem (messages asserted), capped at
  100.
- **Bounds:** these all throw, with messages asserted:
  - `In(...)` over `MaxKeys` distinct keys (and duplicates are removed first)
  - an ordered `In` over 16 keys
  - an offset over `MaxOffset`, a negative offset, a limit of 0 or over `MaxLimit`
  - `default(EntityQuery<T>)`, and a query on an index from another schema
- **Every query shape from §1**, checked against a model: the same query computed with LINQ over the inserted
  entities, in table-driven rows per shape. That includes `In` order (by key, then id) and ordered `In` merged
  order.
- **Order and paging:**
  - Paging is stable under ties.
  - `StreamAsync` over id order or an immutable sort key neither duplicates nor misses rows while writes happen.
  - Over a mutable sort key, the documented skip and duplicate cases are pinned down as tests.
  - `DeleteWhereAsync` keeps an entity that stopped matching between read and delete.
  - Keys outside the BMP sort by code point.
- **Events:**
  - Events fire after each commit with the right `Before`/`After`/`Version`, and never for a no-op or a failure.
  - A batch whose third commit fails has already reported the first two.
- **The store never changes the layout:**
  - `OpenAsync` on an absent store or index, on a store whose target generation differs from the code's indexes, or
    on a table owned by another logical store, throws `StoreSchemaNotReadyException` with its message asserted.
  - Under `Wait`, it opens once a manager applies.
  - With `RequireReady` off, a query on a `Building` index throws `IndexNotReadyException`.
- **The schema manager,** a contract suite of its own run against every backend's manager:
  - **Lifecycle:**
    - Add an index to a populated store and apply: it is backfilled and `Ready`.
    - Edit a selector: a new fingerprint and new columns, and the old version `Retiring`, then dropped after
      `RetainRetiredFor` on the fake clock.
    - Remove an index.
  - **Rollback:** apply release B, then release A's schemas again inside the grace period. A's index comes back
    `Ready` after a catch-up that touches only rows B wrote.
  - **Races:**
    - A store write between the backfill's read and write of a row survives.
    - Two managers: the one that lost the lease (fake clock) commits nothing after the other took it.
    - A chunk conditioned on a stale `sg` is skipped.
  - **The `sg` sweep:** rows written with an older generation after an index became `Ready` send it back to
    `Building`, and the catch-up fixes them.
  - **Names:** two segments with the same index get different index names, and a forced hash collision (a seeded
    meta record) is refused. The longest store and segment produce valid names.
  - **Plan:** `PlanAsync` lists exactly the steps `ApplyAsync` then takes.
  - **Drift:** a selector whose meaning changed without a new fingerprint is found by `VerifyAsync`, and each
    `DriftAction` behaves as stated.
  - **Generations:** unreferenced generation records are deleted by reconcile, and a store write's "generation
    lacking U" racing the GC never leaves a row on a deleted record.
  - **Incarnations:** declare index X and populate, apply a release without X, drop and compact it, then apply X
    again with the same fingerprint. Every row is rebuilt, and a query on X returns every matching row.
  - **Leftover columns:** declare a unique index, apply a release without it and drop it without compacting,
    move rows' keys while it is undeclared (row 1 from k to j, row 2 from i to k), then re-add it. It becomes
    `Ready` with no blocker, and queries return the current keys.
  - **Fingerprint identity:** a seeded index record with the declared fingerprint and a different identity hash
    is refused.
  - **Blocked unique index:** with a pre-existing duplicate, `ApplyAsync` leaves the index `Building` with the
    keys in `Blocker`, and `OpenAsync` throws by default, its message asserted. `ResolveDuplicatesAsync` with a
    renumbering delegate makes it `Ready`, a delegate that creates a new collision leaves it blocked and reported,
    and a store opened with `RequireReady` off accepts new keys after the index becomes ready, without reopening
    (fake clock).
- **Restart:** close, reopen and read back. For in-memory this is skipped with an explicit reason, since there is
  nothing to persist.
- **The JSON contract:** entities round-trip through the source-generated `JsonTypeInfo`.

**Parallel by default.** Each test opens its own store with a unique store name or segment (a table in SQLite).
Tests run in parallel with no shared state. Time goes through `TimeProvider`. No test needs serial execution.

**Where it runs.** In-memory and SQLite (a temp-directory file per test class) run in normal CI: GitHub Actions
today, on Ubuntu and Windows. The real-database job for MongoDB and PostgreSQL is part of the stage 3/4 designs
(§13, item 30).

## 16. Staged delivery

Oliver decided (2026-12-19) that delivery is staged. Each stage ships complete on its own:
- the implementation
- the contract suite passing for that backend
- docs: README, XML docs, DocFX and the `olve-packages` skill
- README snippets through embedme
- benchmarks where relevant
- a release

The next stage starts only when the previous one is done.

| Stage | Ships | Contract suite and infrastructure |
|---|---|---|
| **1. In-memory** | The interface and the schema-manager interface (`Olve.Utilities`, `Stores.Async`); `InMemoryEntityStoreProvider` and `InMemorySchemaManager`; the Stores source generator (tuple codec registration, and a diagnostic for key types with no codec); both contract suites as a test library; README section and snippets; DocFX; skill update; **release 1.0.0 on .NET 11**. | Both suites run against in-memory in normal CI (Ubuntu and Windows), every section of §15, with restart tests marked not applicable. |
| **2. SQLite** | `Olve.Utilities.Stores.Sqlite`: provider and schema manager side by side (Microsoft.Data.Sqlite). The meta tables, `sg`, the store-wide sequence, logical-name records and versioned column names, all in their final format. The migration lease; `CompactAsync`; a migrate-command example; an AOT smoke project (like `Olve.TypeSpec.AotSmoke`). A BenchmarkDotNet suite: single ops, batches, queries, backfill, `CREATE INDEX` pause, and computed vs generated columns in C#. Docs; release. Pipelines can adopt it here. | Both suites run against SQLite in normal CI, including migration, races and restart, with temp files per test class. |
| **3. MongoDB** | Starts with its own detailed design and a two-reviewer check, resolving §13's MongoDB and multi-instance items (including the client choice). | Defined by that design. |
| **4. PostgreSQL** | Starts with its own detailed design and a two-reviewer check, resolving §13's PostgreSQL items. | Defined by that design. |

**Target framework (decided by Oliver, 2026-12-20).** Olve.Utilities moves to .NET 11 only, with no multi-targeting,
in a **1.0.0** release that ships together with stage 1. The async store is new surface, and 1.0.0 marks the break.
Later stages release as 1.x. This PR changes no target frameworks: the move happens in stage 1's PR. Runtime async is
a .NET 11 runtime feature, and the `ValueTask` signatures don't change for it.

## 17. Relation to what exists

- **`IEntityStore<T, TId>` and `EntityStore<T, TId>` stay.** They remain the synchronous fast path for small, hot,
  in-process state: Olve.Trains, and Pipelines' open entities. #86's snapshot and chunked variants improve that path
  and don't conflict with this proposal.
- **#95's sketch, changed:**
  - `ValueTask` instead of `Task`.
  - Writes return `Result`.
  - `AddAsync` is back, and `MutateAsync` can decline.
  - Queries go through `EntityQuery`, built from three index kinds, instead of `IIndex` and `IOrderedView` with a
    single key.
  - `FirstAsync`, `CountAsync`, `StreamAsync`, `StreamAllAsync`, `DistinctKeysAsync` and `DeleteWhereAsync` are
    added for the shapes in §1.
  - `Changed` is the repo's `Event<T>` instead of `IObservable`.
  - Schema changes are a separate schema manager. #95 had none: migration was implied in opening.
  - Batches return per-entity results in input order.
- **Two places where this proposal reverses #95** (§19, question 16):
  - #95 had `EntityStore<T, TId>` implement the async interface. This proposal adds a new in-memory class instead.
    The contract (store-wide versions, the JSON no-op rule, unique indexes, `Slice` order, index states) differs
    from what `EntityStore` does, and changing `EntityStore` would change behaviour for Olve.Trains.
  - #95 listed LiteDB as a backend to compare. This proposal drops it. SQLite already covers the embedded
    single-file case for Pipelines, and each extra backend is another configuration of the contract suite to keep
    green. Nobody needs LiteDB yet.
- **#96 (v2)** adds database-side updates, transactions and named operations on top. Index columns computed in C#
  mean declarative updates must either leave indexed fields alone or have the backend recompute those columns.
- **Prior art:**
  - EF Core's migrations history table is the model for `__olve_store_generations`.
  - Expand/contract is what MySQL's online schema-change tools do (gh-ost, pt-online-schema-change).
  - Marten's duplicated fields are the closest .NET relative of app-computed index columns.
- **#95's comment said "ARM first".** ARM is deprecated in favour of Orca, so Pipelines, the consumer with the
  out-of-memory problem, is the proving ground.

## 18. Interface files

All are in `src/Olve.Utilities/Stores/Async/`, one type per file:

| Group | Types |
|---|---|
| The store and backends | `IAsyncEntityStore`, `IAsyncEntityStoreProvider`, `IEntityStoreSchemaManager` |
| Bulk results | `BulkMutationResult`, `EntityFailure` |
| Schema | `EntitySchema`, `IEntitySchema`, `IEntitySchemaVisitor`, `StoreSegment`, `StoreNames`, `StoreNaming`, `StoreTarget` |
| Indexes | `EntityIndex`, `EntityIndex<T>`, `EntityIndex<T, TKey>`, `OrderedIndex`, `OrderedView`, `IKeyedIndex` |
| Queries | `EntityQuery`, `OrderedQuery`, `IndexBound` |
| Codecs and keys | `IndexValue`, `IndexValueKind`, `IndexKey`, `IndexKeyCodec`, `IndexKeyCodecs` |
| Events | `EntityChange`, `EntityChangeKind` |
| Manager state | `IndexState`, `IndexStatus`, `StoreStatus`, `SchemaChange`, `SchemaChangeKind`, `SchemaApplyOptions`, `DriftAction`, `IndexVerification`, `StoreOpenOptions`, `AbsentIndexBehavior` |
| Exceptions | `StoreSchemaNotReadyException`, `IndexNotReadyException` |
| Problems | `EntityExistsProblem`, `UniqueIndexViolationProblem`, `IndexNotReadyProblem`, `InvalidIndexKeyProblem`, `ConcurrencyConflictProblem` |

## 19. Open questions for stages 1 and 2

Each has a proposed answer. The stage 3/4 questions are in §13.

1. **Index columns computed in C#, instead of `json_extract` generated columns?** *Proposed: yes.* It is AOT-safe,
   free of naming drift, and the same everywhere. The cost is a backfill per added index.
2. **Segments chosen when the store is opened,** with no segment parameter on any method? *Proposed: yes.* Hot vs
   finished is Pipelines' tiered store.
3. **A store-wide version sequence per store and segment**, drawn after the read? *Proposed: yes.* It is one counter
   row in SQLite's write transaction, and an `Interlocked` counter in memory.
4. **Paging:** keep `Slice<T>` with `TotalCount` for `QueryAsync`, capped at `MaxOffset` 10,000 and `MaxLimit`
   1,000? *Proposed: yes.* Add a keyset "load more" cursor in stage 2 only if Pipelines pages past 10,000 runs.
   `StreamAsync` reaches them meanwhile.
5. **Exposing versions** (`GetVersionedAsync`, `ReplaceAsync(entity, expectedVersion)`) for HTTP ETags?
   *Proposed: not in v1.* It can be added without changing existing members.
6. **The in-memory backend and mutable entities:** copy (store bytes only, deserialize on every read and delegate
   input), freeze, or leave mutation undefined? *Proposed: copy.* `where T : class` can't enforce immutability, so
   with cached objects a mutated entity shows the change in reads while its bytes and index entries stay old, and
   a later no-op check can suppress the write. Freezing has no general mechanism for arbitrary records in .NET.
   Leaving it undefined makes in-memory tests pass where SQLite behaves differently. Copying makes every backend
   behave like SQLite, at one deserialization per read, and a contract test pins it (§5, §15).
7. **Where it lives:** the interface in `Olve.Utilities` (`Olve.Utilities.Stores.Async`), backends in separate
   `Olve.Utilities.Stores.*` packages? *Proposed: yes.*
8. **Proving ground:** Pipelines. *Settled:* ARM is deprecated in favour of Orca, and Pipelines has the
   out-of-memory problem.
9. **Not-ready queries throw `IndexNotReadyException`** rather than returning a `Result`? *Proposed: yes,* to keep
   query signatures plain.
10. **The fingerprint source:** `[CallerArgumentExpression]` with the tokenizer, lambdas only? *Proposed: yes for
    1.0.* A source generator that also hashes the members a selector calls can come later.
11. **Tuple codecs** from the source generator's module-initializer registration, rather than factory overloads
    (`EntityIndexes.Create((Run r) => (r.A, r.B))`)? *Proposed: the generator.*
12. **Enums:** keys stored by name with every member name in the codec identity, so adding a member rebuilds its
    indexes. Sort keys refuse the default and need `EnumByValue` or `Enum` explicitly. *Proposed: yes.* The
    alternative, hashing only the type name, makes adding a member free but lets a rename orphan rows silently.
13. **A building unique index:** refuse writes that set a new key, let writes that keep the key leave its columns
    alone, open with `RequireReady` on by default, and resolve duplicates with `ResolveDuplicatesAsync` (§4)?
    *Proposed: yes.* A blocked index then fails the app at startup, naming the duplicates, instead of refusing every
    new key while running, and the duplicates can be fixed without deleting rows. The alternatives are to accept
    new keys and live with possible duplicates until the index is ready, or to have `ApplyAsync` fail outright
    when a unique index is blocked (stricter, but it also stops the release's other indexes from going ready).
14. **Indexing stored fields:** a recommendation, or a rule (an analyzer warning when a selector calls a member with
    a body or captures a variable)? *Proposed: a recommendation in 1.0; an analyzer later if drift shows up.*
15. **Retired indexes:** `RetainRetiredFor` of 7 days, with SQLite columns removed only by `CompactAsync`?
    *Proposed: yes.* Seven days covers a rollback after a weekend.
16. **The two reversals of #95** (§17): a new in-memory class instead of `EntityStore`, and LiteDB dropped?
    *Proposed: agree.*
17. **One writing release at a time in stages 1 and 2** (a single process, or `Recreate`), enforced by
    `OpenAsync`'s target check and backed by the `sg` sweep, with no instance registry until stage 3? *Proposed:
    yes.* Pipelines runs one replica.
18. **Defaults for the bounds:** `MaxKeys` 1,000, `MaxOrderedKeys` 16, `MaxOffset` 10,000, `MaxLimit` 1,000,
    `MaxBatchSize` 10,000? *Proposed: yes,* all configurable on `StoreOpenOptions`, except the two query constants.
19. **Legacy documents:** should a no-op `Set` leave a legacy document's bytes as they are, with no API to force a
    rewrite? *Proposed: yes.* Add a manager "rewrite documents" operation later if a migration needs one.
20. **The drift requirement's boundary:** the fingerprint catches every change to a selector's own text, but a
    change inside a member it calls, a captured value or a codec under the same identity is caught only by the
    sampled check, which misses rare drift (§11: one row in a million is found about 0.01% of the time). Accept
    that as a stated boundary of the requirement? *Proposed: yes,* with the recommendation to index stored fields
    (question 14) and a manual `version:` bump whenever a computed selector's members change. The stricter options
    are an analyzer that requires `version:` on selectors calling members with bodies or capturing values, or a
    full verification (every row) in `ApplyAsync`, linear in the table. Oliver's choice.

## Appendix A. Round-2 findings and where they went

**Codex, round 2**

| Item | Disposition |
|---|---|
| A1 / B1: short hashes vs "never collide" | **Fixed:** logical-name records refuse collisions; the index hash is 64 bits; the "never" claim is gone (§5, `StoreNaming`). |
| A6 / B5: no-op comparison underspecified | **Fixed:** the exact `S(next)` = `S(current)` rule, legacy bytes, unknown fields, unstable converters (§3, `IAsyncEntityStore` docs). |
| A9: enum renames under the same selector source | **Rejected as stated:** the enum codec identity already lists member names (`enum-name:RunStatus(Running,Succeeded,Failed)`), so a rename changes the fingerprint. The schema-change procedure now says so prominently (§4). |
| A14: generation rows grow forever | **Fixed:** reconcile deletes unreferenced records; the bound is stated (§11). |
| A14: `MaxKeys`/`MaxOffset`/`GetManyAsync` semantics | **Fixed:** after dedupe, caps, `MaxLimit`, `MaxBatchSize` (§3). |
| A15: sourcing | **Fixed:** the Pipelines repo, commit and path; the spike and sample marked unreproducible (§1, §2, §14). |
| B2: `sg` stamping race | **Fixed for SQLite:** writes condition on `(version, sg)` and the lease check shares the transaction (§11). Its premise that store writes don't change the version is **rejected**: they always draw a new version (§6). Other backends: §13 item 12. |
| B3: fencing must be atomic with writes | **Fixed for SQLite** (§11). PostgreSQL and MongoDB: §13 items 5 and 11. |
| B4: version blocks; per-segment counter | **Fixed in the contract:** one counter per store and segment, drawn after the read (§6, `EntityChange`). MongoDB mechanism: §13 item 4. |
| B6: Set/Mutate ABA across delete and re-add | **Fixed:** the version comparison makes ABA a conflict; outcomes defined (§6). |
| B7: offset arithmetic, negatives, dedupe, `GetManyAsync` | **Fixed** (§3). The premise "MaxOffset is a long" is **rejected**: `OffsetPagination` on `main` is `(int, int)`; the overflow is prevented by `MaxLimit`. |
| B8: cross-instance event ordering | **Deferred:** §13 item 26; `Changed` is stated as in-process (§7). |

**Claude, round 2**

| Item | Disposition |
|---|---|
| B1: MongoDB arrays, unique builds over missing fields, `distinct` | **Deferred:** §13 items 1-3. |
| B2: fencing on PostgreSQL/MongoDB; manager vs manager | SQLite **fixed** (§11). The rest is §13 items 5, 11 and 12. |
| B3: PostgreSQL `unnest` batches, untargeted `ON CONFLICT`, duplicate ids | The duplicate-id semantics and the targeted insert are **fixed in the contract** (§3, §6). PostgreSQL mechanics: §13 items 8 and 9. |
| B4: shared instance ids, zombies | **Deferred:** §13 items 20 and 21. Stages 1-2 have no registry; the `sg` sweep is the safety net. |
| B5: PostgreSQL sequence names | **Deferred:** §13 item 10. `StoreNaming` gains `SequenceName`. |
| B6: 32-bit index-name hash | **Fixed:** 64 bits plus an ownership check (§5). PostgreSQL `indrelid`: §13 item 15. |
| B7: single-instance startup after a crash | **Fixed:** no registry in stages 1-2 (§11). Multi-instance: §13 item 22. |
| B8: drops vs live writers | **Deferred:** §13 item 23. Not reachable with one writing release. |
| B9: building unique index, unchanged key | **Fixed:** such writes leave the columns alone (§4, `IndexNotReadyProblem`). |
| B10: fingerprint and formatting/comments; wrapped lambdas | **Fixed:** tokenizer drops comments and whitespace; non-lambdas refused. Captured variables documented (§4, `EntityIndex`). |
| B11: SQLite unique mapping by name | **Fixed:** by extended code and column list (§6, `UniqueIndexViolationProblem`). |
| B12: unbounded page size | **Fixed:** `MaxLimit` (§3). |
| B13: `Changed` lost on partial batch failure | **Fixed:** events per commit (§7). |
| B14: MongoDB version going backwards | Contract rule **fixed** (§6). MongoDB: §13 item 4. |
| B15: `MaxKeys` exception type; SQLite transaction wording; `DeleteWhereAsync` conditional | **Fixed** (`EntityQuery`, `EncodeAll`, §3, §14). |
| B16: enum sort order | **Fixed:** the default is refused for sort keys; `EnumByValue` added; open question 12. |
| B17: `In()` sorts every match; unique ordered storage | **Fixed:** unordered `In` in (key, id) order; ordered `In` merged and capped at 16; unique ordered stored as `UNIQUE (key, sort)` (§4, §8). |
| B18: PostgreSQL lock queueing | **Deferred:** §13 item 13. |
| Item 17: the stored-fields claim overstated | **Fixed:** captured variables, statics and codecs named (§4). |
| R1: "cheap" index builds, "raw ADO.NET is faster", `commitQuorum` | **Fixed:** `CREATE INDEX` cost stated; the ADO.NET claim removed; `commitQuorum` in §13 item 6. |
| R4: tenant segments need DDL | §9, and §13 item 29. |
| R5 nit: `OffsetPagination.Validate(maxLimit)` returns a `Result`, but the store throws on bounds | **Rejected:** a bound violation is a caller error, like the `In` caps and `ArgumentException` for a foreign index, so it throws. An HTTP layer calls `page.Validate(options.MaxLimit)` first and turns that `Result` into a 400. |
| R6: internal inconsistencies | **Fixed:** single `ON CONFLICT (id)` rule, SQLite transaction wording, MongoDB shape removed from kept sections, the `MaxKeys` exception, the "never" claim. |
| R9: meta records store logical names; generation growth | **Fixed** (§5, §11). |
| R10: silently decided defaults | **Fixed:** open questions 12, 17 and 18. MongoDB blocks: §13 item 4. |

## Appendix B. Final-check findings on revision 4 and where they went

| Item | Disposition |
|---|---|
| Claude H1: drop, compact and re-add gives a `Ready` index with rows missing | **Fixed:** generation records list per-creation incarnation ids; a drop ends the incarnation, a re-add rebuilds in full, and leftover columns are cleared before the new database index is created; a rollback inside the grace period keeps its incarnation and its catch-up (§11, `IEntityStoreSchemaManager`). Carried into §12 as a requirement on every backend. Contract test in §15. |
| Claude M1: a blocked unique index refuses every new key; duplicates resolvable only by deleting | **Fixed:** `RequireReady` on by default, so the app fails at startup naming the duplicates; `ResolveDuplicatesAsync` rewrites duplicate groups through an app delegate; stores re-read index states at open, on a not-ready hit and every 30 s; the store creates the "generation lacking U" inside its `BEGIN IMMEDIATE`, ordered against the GC (§4, §11, `StoreOpenOptions`, `SchemaApplyOptions`). Question 13 updated. |
| Claude M2: `MutateWhereAsync` drops failures silently | **Fixed:** returns `BulkMutationResult<TId>` with counts and up to 100 sampled failures with problems (§3, `BulkMutationResult`, `EntityFailure`). |
| Claude M3: whole-index SQL returns left-out rows and scans partial indexes | **Fixed:** every SQLite index is partial on its first column, and every query on it carries `IS NOT NULL` (§4, §14). Contract test with an `EXPLAIN QUERY PLAN` check (§15). |
| Codex medium: in-memory cached objects desynchronise from bytes and indexes | **Fixed by copying:** in-memory stores bytes only and deserializes on every read and delegate input (§5, question 6). Contract test on every backend (§15). |
| Codex low: 32-bit fingerprints can alias | **Fixed:** 64-bit fingerprint, and the full SHA-256 identity stored and compared by the manager (§4, §5, `EntityIndex.IdentityHash`). Index names are `ix_<index>_<16 hex of SHA-256(table/fingerprint)>`, at most 52 characters. |
| Claude L1: a literal in an interpolation hole collapses | **Fixed:** the tokenizer tracks hole depth and nested literals, so the interpolated string is copied whole (§4, `EntityIndex`). Probe: `$"{r.Number}{" x"}"` and `$"{r.Number}{"x"}"` now differ. Whitespace inside holes is kept, which can cost a needless rebuild only. |
| Claude L2: unique ordered index and the id tie-break | **Fixed:** the backend leaves `id` out of `ORDER BY` and the keyset for unique ordered indexes (§4). |
| Claude L3: mutable dictionaries vs lock-free snapshots | **Fixed:** immutable structures named, swapped as one reference under the write lock (§4, §5). |
| Claude L4: `SetAsync` retry budget on SQLite | **Fixed:** the budget applies only where the read is outside the write's transaction; SQLite never conflicts (§6, `SetAsync` XML docs). |
| Codex low: sampled drift check vs requirement 8 | **Stated as an accepted boundary** (§4, §11) and put to Oliver as question 20, with a proposed answer. |
| Coordinator: ARM | **Dropped:** ARM is deprecated in favour of Orca; question 8 settled, §17 updated. |
