# Design proposal: `IAsyncEntityStore<T, TId>`

Status: **proposal, for review.** This proposal contains the interface and no backend. It refines #95 (Stores v1.1),
leaves room for #96 (Stores v2) and sits next to #86 (in-memory store variants).

The interface is in `src/Olve.Utilities/Stores/Async/` and compiles. Its
XML docs are the contract. This document explains the reasoning.

**Revision 2 (2026-12-20), after Oliver's review:**
- Schema management is split out of the store into a per-backend schema manager (§11).
- Codecs are optional for the built-in key types (§4).
- An index's version comes from a fingerprint of its selector source, checked by sampled verification (§4, §11).
- The design now covers multiple app instances: migration lock, instance registry, expand/contract (§11.4).
- The MongoDB client is decided at the start of stage 3 (§10).

**Revision 3 (2026-12-20), after two reviews of revision 2:**
- Storage names include store and segment, fit 63 bytes by hashing, and are always quoted (§5).
- Every manager write (backfill, catch-up, rebuild) is conditional on the row's version (§11.3).
- A unique index that isn't ready refuses writes that set its key (§4, §6).
- Index versions move through a target generation. Retired indexes are kept for a grace period, so a rollback
  doesn't rebuild. Column drops are spelled out per backend (§11.3, §11.4).
- Streaming guarantees are stated for mutable sort keys. `*WhereAsync` fire one event per chunk and return
  `long` (§3, §7, §8).
- One no-op rule for every backend, which is not what `main` does today (§3).
- `SetAsync` reports the value it actually replaced (§6).
- Index build failures are detected: an invalid PostgreSQL index, a unique index over duplicates (§11.3).
- The fingerprint keeps whitespace inside literals and hashes the codecs. Selectors whose source it can't see are
  refused. Sampled verification is described as a check, with its odds (§4, §11.3).
- A migration lease with a fencing token replaces "a SQLite write transaction" as the lock (§11.4).
- `EntityQuery<T>.All` is gone, replaced by `StreamAllAsync` (§2).
- Default codecs cover `ShortId<T>` and nullable keys (§4). Smaller contract fixes are listed in §6.
- Unsourced claims are linked or marked as assumptions. Stage 1 ships with Olve.Utilities 1.0.0, .NET 11 only
  (§14).

The layering:

```
domain service ──► IAsyncEntityStore ◄── IEntityStoreSchemaManager
                   (reads, writes, queries      (tables, index columns, backfill,
                    on a schema that exists)     readiness, verification, drops)
```

## 1. Why

Olve.Pipelines' prod server ran out of memory. Every entity sat in an in-memory `EntityStore` loaded at startup:
runs, attempts, CI runs, pull requests, and versions carrying large manifest JSON. Pipelines' backend has 66
`store.List()` calls (non-test code at Olve.Pipelines commit `46a9ffb`, counted with
`grep -rn "\.List()" src/backend --include=*.cs | grep -vi test | wc -l`), most of them `List().Where(...)` scans. What Pipelines needs is a store whose data lives on
disk. Reads should go through indexes, and the one real full pass (retention, cleanup) should stream. That store
must work against four backends: in-memory, SQLite, MongoDB and PostgreSQL.

The query shapes in Pipelines' `List()` calls decide what the interface must express:

| Shape | Example in Olve.Pipelines | How this interface expresses it |
|---|---|---|
| Equality on one key | `previews.Where(p => p.PipelineId == id)` | `EntityIndex<T,TKey>.Equal(key)` |
| Equality on a set of keys | `State is Deploying or Live or Removing` | `EntityIndex<T,TKey>.In(a, b, c)` |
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

    // batches: per-entity results, one read and one write round trip
    ValueTask<IReadOnlyList<T>> GetManyAsync(IReadOnlyCollection<TId> ids, CancellationToken ct = default);
    ValueTask<IReadOnlyList<Result>> SetManyAsync(IReadOnlyList<T> entities, CancellationToken ct = default);
    ValueTask<IReadOnlyList<Result<T>>> MutateManyAsync(IReadOnlyList<TId> ids, Func<T, Result<T>> change, CancellationToken ct = default);
    ValueTask<long> MutateWhereAsync(EntityQuery<T> query, Func<T, Result<T>> change, CancellationToken ct = default);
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

public interface IAsyncEntityStoreProvider : IAsyncDisposable   // one per backend + database, per app instance
{
    // Verifies the layout exists; never changes it.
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
    ValueTask<IReadOnlyList<IndexVerification>> VerifyAsync(StoreTarget target, int sampleSize, CancellationToken ct = default);
}
```

Declaring and using a store:

```csharp
public static class Runs
{
    // No codecs: Id<T>, int, enums and DateTimeOffset have built-in defaults. No versions: each index's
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

// At startup (single instance), or in a migrate command / pipeline step:
await schemaManager.ApplyAsync([new StoreTarget(Runs.Schema)]);
var runs = await provider.OpenAsync(Runs.Schema);                       // checks the layout, changes nothing
var latest = await runs.FirstAsync(Runs.ByPipelineNumber.Equal(pipelineId).Descending());
var page = await runs.QueryAsync(Runs.ByPipelineNumber.Equal(pipelineId).Descending(), new(0, 50));
var done = await runs.MutateAsync(id, r => r with { Status = RunStatus.Succeeded });
var gone = await runs.DeleteWhereAsync(Runs.ByCreated.Query().Below(now.AddDays(-90)));
```

A throwaway project, kept out of the PR, compiled this sample against the interface to check the shape. It
covered the conditional mutation `r => r.IsActive ? r with { … } : new ResultProblem("…")` and codec-free
declarations. It was also published with Native AOT, without warnings, and run. In revision 3 it also checked:
- The inferred codecs for `Id<T>`, `ShortId<T>`, enums and `DateTimeOffset?` round-tripped.
- Fingerprints ignored whitespace between tokens but changed with whitespace inside a string literal.
- A method-group selector was refused.
- NaN was refused, and `-0.0` encoded equal to `0.0`.
- Table names for a 40-character store and a 32-character segment came out at exactly 63 characters.

## 3. Member by member

**`ValueTask` everywhere.** The in-memory backend, and a tiered store serving from its in-memory tier, finish
synchronously, and `ValueTask` makes those calls allocation-free. On .NET 11, runtime async should also cut the
state-machine cost for the database backends without changing the signatures. That is an assumption from the
runtime-async design notes, not measured here. Stage 2's benchmarks measure it.

**`where T : class`.** Entities are records. `T?` then means "absent" without wrapping the result in `Result<T>`
or a `(bool, T)` tuple. The synchronous `IEntityStore` keeps allowing structs for Olve.Trains.

**`GetAsync` → `T?`.** Absence is ordinary on a read, so it isn't a failure. `GetManyAsync` reads a set in one
round trip and leaves out the ids it doesn't find.

**`AddAsync` and `SetAsync` return `Result`.** #95 had `Task SetAsync`. Unique indexes are now part of the
interface, so a write can be refused (`UniqueIndexViolationProblem`), and the caller has to see that. `AddAsync`
brings back the insert-if-absent that #95 dropped. Pipelines' run creation relies on it: with a unique index on
`(PipelineId, Number)`, the in-process `lock (_createGate)` becomes `AddAsync` plus a retry on a unique violation.
That also keeps working the day there are two writers.

**One no-op rule, on every backend.** The store serializes the new value with the schema's `JsonTypeInfo` and
compares it, in the app, with the current value deserialized and serialized again the same way. Equal UTF-8 bytes
mean a no-op: no write, no version change, no event. The comparison never uses the database's stored bytes,
because PostgreSQL `jsonb` reorders keys and drops whitespace, so stored and fresh bytes would never match.
Revision 2 said this was "the same rule as today's `Set` and `Mutate`". That was wrong: `EntityStore` compares
with record equality (`EqualityComparer<T>.Default`, `src/Olve.Utilities/Stores/EntityStore.cs:78` and `:127`).
The new rule differs on purpose. Record equality on a record holding a list compares list references, so an equal
copy would count as a change. And a backend can't run record equality without deserializing anyway. The in-memory
backend follows the same JSON rule, so tests written against it hold on every backend.

**`MutateAsync(id, Func<T, Result<T>>)`.** The delegate is pure and may run more than once. That is today's
meaning, now with a way to decline. A plain `r => r with { … }` converts implicitly through
`Result<T>`'s conversion from `T`, so the common case reads the same. Returning a failure, for example "not
active any more", writes nothing and returns that failure. The call returns the committed value, which a handler
usually needs for its response. Section 6 covers how each backend implements it.

**Batches.** Each entity's result is independent, in input order, and equal to what N single calls would have
returned. The batch never fails as a whole; transactions are #96. `MutateManyAsync` takes one delegate for every
id. A per-id delegate (#95's `(TId, Func)` tuples) costs a closure per entity, and one delegate can switch on the
entity when the change differs. `MutateWhereAsync` and `DeleteWhereAsync` read the matches in keyset chunks, so
"cancel every running run of pipeline X" or "delete runs older than 90 days" never holds the whole match in
memory. They return counts as `long`, not per-entity results, because the match can be unbounded.
`MutateWhereAsync` counts committed changes. An entity the mutation moves ahead of the cursor is seen and counted
again, so the change should be idempotent, or the query should filter on the old key. `DeleteWhereAsync` counts
deleted rows. Neither sees an entity that starts matching behind the cursor during the pass. Each chunk is its own
transaction and fires its own `Changed` event. A failure leaves earlier chunks committed.

**Queries take an `EntityQuery<T>`.** It is a small struct, built only from a declared index, holding the
*encoded* keys and bounds. Backends see `IndexValue`s and never `TKey`, so the query methods aren't generic per
key type. Only `DistinctKeysAsync<TKey>` is generic, because it has to decode keys. A query can only be built from an index (its range and direction setters are
internal), so there is no way to build one that no index backs. Revision 2 had `EntityQuery<T>.All` (the
`default` value), and every query method accepted it. That made `QueryAsync`, `CountAsync` and `DeleteWhereAsync`
full scans after all. `All` is gone: the full pass is `StreamAllAsync`, and a store throws `ArgumentException`
for `default(EntityQuery<T>)` and for a query on an index its schema doesn't declare. `In(...)` takes at most
`EntityQuery<T>.MaxKeys` (1000) keys. SQLite's default limit is 32766 bound parameters
([limits](https://www.sqlite.org/limits.html#max_variable_number)), and a bounded `IN` list keeps every backend's
statement and plan small.

**`QueryAsync` returns `Slice<T>`** with `TotalCount`, the repo's existing paging contract, which the HTTP APIs
already return. `Slice<T>.TotalCount` is an `int` while `CountAsync` returns `long`. `QueryAsync` saturates the
total at `int.MaxValue` instead of widening the shared type. An offset past `StoreOpenOptions.MaxOffset` (10,000 by
default) throws. Section 8 covers what that costs.

**`FirstAsync`.** It covers the top-1 and unique-lookup shapes as one indexed `LIMIT 1`.

**`StreamAsync` and `StreamAllAsync`.** Both are keyset-chunked, so they hold no cursor or transaction between
chunks. `StreamAllAsync` is the only full pass, and it is explicit. Section 8 states what a pass guarantees.

**`Changed`.** Section 7 covers it.

## 4. Indexes: declared, computed in C#, stored as columns

An index is declared once, in the schema, as a name and a selector. Optionally it has `unique`, `includeWhen`, a
codec (inferred for built-in key types) and a manual version (a fingerprint otherwise):

- `EntityIndex<T, TKey>`: equality. Matches come in id order.
- `OrderedIndex<T, TKey, TSort>`: an equality prefix plus a sort key, with ranges and direction. Ties on the sort
  key are broken by id, so the order is total and paging is stable.
- `OrderedView<T, TSort>`: a sort key alone. It is an `OrderedIndex` without the prefix.

**How an index reaches each backend.** The selector is a `Func<T, TKey>`. On every write the backend calls
`index.TryGetEntry(entity, out key, out sort)` and stores the encoded values as **real columns next to the
JSON**, with a database index over them. This is the key decision of the proposal. The alternative was
"generated columns over `json_extract`", as #95 suggested:

| | **App-computed columns (proposed)** | Generated columns / JSON-path indexes |
|---|---|---|
| Source of truth | the C# selector, the same on all four backends | a JSON path string per index, per backend dialect |
| AOT | a delegate call; nothing to translate | needs a path that matches `JsonTypeInfo` naming; deriving it from a lambda needs expression trees |
| Drift | none: the column is what the app computed | the path silently breaks if a naming policy or a `[JsonPropertyName]` changes |
| Derived keys (`IsActive`, `(PipelineId, Number)`, a lowered string) | any C# expression | only what each dialect's JSON functions can express |
| Write cost | the selectors run in the app; the columns are written with the row | the database extracts from the JSON on write (SQLite VIRTUAL columns on read) |
| Adding an index | backfill: stream rows, compute, write (section 11) | `ALTER TABLE ADD COLUMN … GENERATED`, then `CREATE INDEX` |
| v2 database-side updates (#96) | must recompute the columns, or be limited to non-indexed fields | the database keeps the columns right |
| Mongo | an extra `ix` sub-document per document | indexes on document paths, but then the document must be real BSON (section 10) |

In the SQLite spike (section 12) both produced the same query plans over the same B-tree. With the same storage
type, their read times matched across repeated runs, but that rests on a small, throwaway measurement, and stage
2's BenchmarkDotNet suite settles it. The decision rests on AOT, drift and expressiveness, not speed. The real cost of the proposal is the backfill when an
index is added or changed, and that #96's database-side updates can't touch indexed fields without recomputing
them.

**Keys are typed in C# and scalar in storage.** `IndexKeyCodec<TKey>` maps a key to one or more `IndexValue`s
(Int64, Double, String, Guid or Boolean), the types every backend stores natively.

- **Codecs are optional.** A missing one resolves to `IndexKeyCodec<TKey>.Default`, once per key type, through a
  static generic cache:
  - **Primitives:** `string`, `bool`, `Guid`, `byte`, `short`, `int`, `long`, `uint`, `float`, `double`,
    `DateTimeOffset` and `DateTime` (UTC ticks), and `Id`. Each is found by a `typeof(TKey) == typeof(…)`
    comparison, which AOT folds per instantiation.
  - **`Id<T>` and `ShortId<T>`:** recognised by their generic type definitions and encoded by reinterpreting their
    bytes as the `Guid` or `uint` they wrap (`Unsafe.As`), with no member reflection.
  - **`Nullable<X>`** of any of these, such as Pipelines' `DateTimeOffset? RetryAt`: the codec of `X`.
  - **Enums:** stored **by name**, so renumbering members can't silently corrupt stored keys. The codec's identity
    includes the member names, so renaming or adding a member gives the index a new fingerprint and a rebuild,
    instead of leaving rows under a name no member has any more.
  - **Tuples:** registered by the Stores source generator. A tuple's element codecs can't be reached from an
    unconstrained `TKey` without `MakeGenericMethod`, which AOT forbids. The generator emits a
    `[ModuleInitializer]` that calls `IndexKeyCodecs.Register(IndexKeyCodecs.Composite<A, B>())` for each tuple key
    an index declares, and reports a compile-time error for a key type it can't infer. Until the generator lands,
    that one line is written by hand.
  - **Custom key types:** pass a codec, or register one.
  - **Checked under Native AOT:** the sample above was published with `IsAotCompatible` and
    `TreatWarningsAsErrors` without warnings.
- **The id** is encoded through the schema's id codec, inferred the same way.

**Index versions are fingerprints.** Each selector parameter carries a `[CallerArgumentExpression]` companion, so
the compiler passes the selector's source text (`r => r.Status`) into the index.

- `EntityIndex.Fingerprint` is 8 hex characters of a SHA-256 over:
  - the selector, sort and filter text, with whitespace between tokens collapsed and whitespace inside string,
    char, verbatim and raw literals kept (`"a  b"` and `"a b"` are different keys)
  - the column kinds and uniqueness
  - the **identity of each codec** (`int64`, `utc-ticks`, `enum-name:RunStatus(Running,Succeeded,Failed)`,
    `(guid,int64)`, or the name a custom codec gives), so swapping a codec changes the version even when the
    selector text doesn't
- Editing a selector therefore makes a new index version by itself. Reformatting doesn't. Renaming the lambda
  parameter (`r =>` to `run =>`) does, and costs a rebuild. That's the price of not parsing C#.
- A manual `version:` pins the fingerprint as an override, for a refactor that keeps the meaning. Raising it
  forces a rebuild.
- **Selectors whose source the compiler can't pass are refused.** A selector passed as a variable or method
  group (`Runs.StatusOf`, `selector`) arrives as that name, so editing its body would never change the
  fingerprint. The constructor throws `ArgumentException` unless a manual `version:` takes responsibility.
- The fingerprint is part of the column names: `ix_<name>_<fingerprint>_k<n>` (§5 has the full naming). Two
  versions of an index are two sets of columns, and old and new code never overwrite each other's (§11.4).
- **The limit:** the text is `r => r.IsActive`, not the body of `IsActive`. A change inside a member the selector
  calls is invisible to the fingerprint. The schema manager's sampled verification (§11.3) is a check for that,
  not a guarantee.

**Where index drift can come from, and the recommendation.** Stored values only drift from what the code would
compute when a selector or `includeWhen` calls computed logic: a property with a body like `IsActive`, a method,
or a helper. A selector that reads stored fields (`r => r.Status`, `r => (r.PipelineId, r.Number)`) can't drift,
because the fingerprint covers all of it. So the recommendation is to **index stored fields**, for example
`r => r.Status` with `includeWhen: r => r.Status == RunStatus.Running`, rather than `r => r.IsActive`. Computed
selectors stay allowed, covered by the fingerprint for their own text and by the sampled check for what they call.
This is a recommendation, not a rule the library enforces (open question 19).
- Oliver asked for a source generator here. A generator could hash the bodies of referenced members too.
  `CallerArgumentExpression` gets most of the value with no generator, works in this PR already, and the
  generator stays as an extension (open question).

**Order is the same on every backend.** Strings compare by Unicode code point (SQLite `BINARY` over UTF-8,
PostgreSQL `COLLATE "C"` over UTF-8, MongoDB's simple collation). The in-memory backend uses
`IndexValue.CompareTo`, which compares code points too. `string.CompareOrdinal` compares UTF-16 code units, which
puts U+FF5E after U+1F600, so it would disagree with the databases on characters outside the BMP. Numbers compare
numerically and booleans false-first. NaN can't be a key: the codec refuses it and the write fails with
`InvalidIndexKeyProblem`, because the backends order NaN differently. `-0.0` is stored as `0.0`. GUID order differs
between backends, so GUIDs are for keys, not for sorting. Ties are broken by the encoded id, so paging is
stable on every backend, though the order of tied rows differs between backends.

**Partial indexes** (`includeWhen`) are how a store keeps "the open ones" cheap without holding them in memory:
an index of active attempts holds only active attempts. They map to SQLite and PostgreSQL partial indexes
(`WHERE ix_active_<fp>_k0 IS NOT NULL`) and to MongoDB `partialFilterExpression`. A nullable sort key such as
`RetryAt` needs no filter. A `null` key or sort key is never indexed, the same as an `includeWhen` that returns
false, so `OrderedView<Preview, DateTimeOffset?>` over `RetryAt` holds only the previews that have one. A null
key is not a failure. A selector or codec that **throws** is a failure: the write fails with
`InvalidIndexKeyProblem` naming the index, instead of an exception escaping the store.

**A unique index that isn't usable refuses its keys.** While a unique index is `Building`, rows not yet
backfilled have no value in its columns, so the database's constraint can't see their keys. The same holds for a
`Retiring` one once a live instance stops writing it. A write could
then create a duplicate the index would never report. So a write that sets or changes a key in such an index
fails with `IndexNotReadyProblem(IndexName)`, a `Result` and not an exception. Writes that
leave the key unchanged, or keep the entity out of the index, go through. A single instance never hits this:
`ApplyAsync` makes the index ready before the store opens. In a rolling deploy, the window lasts from the first
new instance starting until reconcile marks the index ready. A caller that must create entities in that window
retries on `IndexNotReadyProblem`. Removing a unique index ends its guarantee the moment the first instance
without it writes.

### How each backend answers each query

Table `runs`: `id`, `version`, `sg` (schema generation, §11.4), `data`, plus `ix_<index>_<fp>_k<n>` for key
columns and `ix_<index>_<fp>_s<n>` for sort columns (§5 has the full naming). The table below shortens `ix_a_<fp>_k0` to `ix_a_k0`.

| Query | SQLite | PostgreSQL | MongoDB | In-memory |
|---|---|---|---|---|
| `Equal(k)` | `WHERE ix_a_k0 = ? ORDER BY id` on index `(ix_a_k0, id)` | same, B-tree | `find({ "ix.a.k": k }).sort({ _id: 1 })` on index `{ "ix.a.k": 1, _id: 1 }` | `Dictionary<IndexKey, SortedSet<id>>` |
| `In(a, b)` | `WHERE ix_a_k0 IN (?, ?)` | `= ANY($1)` | `$in` | union of the sets |
| `OrderedIndex.Equal(k).AtMost(s).Descending()` | `WHERE k0 = ? AND s0 <= ? ORDER BY s0 DESC, id DESC` on `(k0, s0, id)` | same | `find({ k, s: { $lte } }).sort({ s: -1, _id: -1 })` | per-key sorted structure |
| `FirstAsync` | the query + `LIMIT 1` | `LIMIT 1` | `limit(1)` | first element |
| `CountAsync` | `SELECT count(*)` over the index (covering) | same, index-only scan when the visibility map allows | `countDocuments` with the index | set count |
| `QueryAsync(page)` | `LIMIT ? OFFSET ?` + count | same | `skip/limit` + count | slice |
| `StreamAsync` | keyset chunks: `WHERE (s0, id) > (?, ?) ORDER BY s0, id LIMIT 500` | same, row comparison | `$or` on `(s, _id)` after the last pair | keyset over the sorted structure, same guarantees (§8) |
| `DistinctKeysAsync` | `SELECT DISTINCT k0` (index scan) | `DISTINCT` (or a recursive skip-scan for many rows per key) | `distinct` | the dictionary's keys |
| unique | `CREATE UNIQUE INDEX` | `UNIQUE` index | `unique: true` | checked under the write lock |

## 5. Storage layout per backend

Each backend package holds three things next to each other:
- the store provider, which reads, writes and queries
- the schema manager (§11)
- `StoreNaming` (in Olve.Utilities, public so every backend shares it), which both use for table, column,
  collection and index names, so they can't disagree.

The store never issues DDL.

**Names.** Revision 2 named tables `<store>[__<segment>]` and database indexes after the index alone. That had
three bugs. An index name in SQLite and PostgreSQL is scoped to the schema, not the table, so two segments
collided. `__` inside a name made `a__b` + `c` collide with `a` + `b__c`. And 48 + 2 + 32 characters exceeded
PostgreSQL's 63-byte limit, which truncates silently
([identifiers](https://www.postgresql.org/docs/current/sql-syntax-lexical.html#SQL-SYNTAX-IDENTIFIERS)). Now:

| Name | Form | Longest |
|---|---|---|
| store | lower-case letters, digits, single `_`, starts with a letter, no trailing `_`, no `__`, not `sqlite_…` | 40 |
| segment, index | the same rules | 32 |
| table / collection | `<store>` for the default segment, `<store>__<segment>` when that fits, else `<store>__<segment prefix>__h<10 hex of SHA-256("store/segment")>` | 63 |
| column / field | `ix_<index>_<fp>_k<n>`, `ix_<index>_<fp>_s<n>` | 47 |
| database index | `ix_<index>_<fp>_<8 hex of SHA-256(table)>` | 53 |

Names have no `__` of their own, so the plain and hashed table forms can't collide. The meta tables start with
`__olve_`, which no store name can. Backends quote every identifier anyway, so a future name that happens to be a
reserved word (`order`, `user`) still works. Key values only ever travel as bound parameters, never in SQL text,
and MongoDB field paths are built only from validated names. `StoreNaming` checks the limits in code, and
the sample run in §2 checked a 40-character store with a 32-character segment.

- **SQLite** (`Microsoft.Data.Sqlite`, raw ADO.NET):
  - The table is `<name>[__<segment>]` with `id BLOB/TEXT PRIMARY KEY, version INTEGER NOT NULL, sg INTEGER NOT
    NULL, data BLOB NOT NULL`, plus the index columns. It is an ordinary rowid table, not `WITHOUT ROWID`, because rows carry large
    JSON and the spike measured `WITHOUT ROWID` several times slower for those reads (3-19x).
  - `data` holds UTF-8 JSON. SQLite's binary JSONB is an option if #96 needs `json_*` functions.
  - WAL mode with `synchronous=NORMAL`.
  - One write connection guarded by a `SemaphoreSlim` (SQLite has a single writer anyway) and a small pool of
    read connections.
  - The meta tables of §11.4 (`__olve_store_indexes`, `__olve_store_generations`, `__olve_store_instances`)
    live in the same file. They are the same on every backend, so one instance on SQLite is the multi-instance
    protocol with one live instance.
- **PostgreSQL** (Npgsql through `NpgsqlSlimDataSourceBuilder`. That it is AOT-capable is an assumption from
  Npgsql's documentation, not checked here; stage 4's AOT smoke test checks it): the same table shape with
  `id uuid/text`, `version bigint` and `data jsonb`. `jsonb` costs a parse on write but makes the data queryable
  for #96 and by hand. Plain `json` or `bytea` would be cheaper if #96 doesn't need it (open question). Index
  columns are typed and carry `COLLATE "C"` for strings. Writes are version-conditional `UPDATE`s and
  `INSERT … ON CONFLICT DO NOTHING`, with `unnest()` arrays for batches (§6). Each index version adds columns, and a
  table holds at most 1600 columns, counting dropped ones until a rewrite
  ([limits](https://www.postgresql.org/docs/current/limits.html)). A store with 10 indexes of 2 columns uses 20 per
  generation, so the limit is far away, and `CompactAsync` reports how close a table is.
- **MongoDB** (client decided at stage 3, §10): one collection per store and segment. Documents are
  `{ _id, v, sg, ix: { <index>_<fp>: { k: […], s: […] } }, d: <entity> }`. The store-wide version (§6) comes
  from a counter document. Section 10 covers how `d` is written.
  The meta records are collections (`__olve_store_indexes`, …).
- **In-memory**: a new class, not today's `EntityStore`, because it must honour the same contract: versions,
  unique indexes and `Slice` order.
  - Entities are kept as **objects**, not JSON, so reads allocate nothing. The JSON contract still runs in the
    contract tests, but not on the hot path (open question: serialize-on-write for parity?).
  - Index structures are maintained under one write lock per store. The lock covers only the
    compare-and-write, never the `MutateAsync` delegate (section 6).
  - Reads are lock-free over immutable snapshots, in line with #86.
  - Its schema manager registers the schema in the provider's catalogue and builds the index structures, so the
    same "apply, then open" order holds there too. Nothing persists, so every index is ready as soon as it is
    applied.

## 6. Writes, optimistic concurrency, batches

Every row has a `version`: an int64 drawn from **one sequence per store and segment** on every committed change.
Revision 2 used a per-row counter (1 on insert, +1 per change). That restarted at 1 after a delete and re-add, so a
consumer keeping "the highest version per id" would drop the re-added entity's first changes. Per backend:

| Backend | Sequence |
|---|---|
| In-memory | an `Interlocked.Increment` counter per store |
| SQLite | a counter row in the meta tables, bumped inside the write transaction (one writer, so no contention) |
| PostgreSQL | a sequence per table, `nextval()` in the write statement |
| MongoDB | a counter document per store and segment. Each write call reserves a block of numbers with one `findOneAndUpdate({ $inc: { next: n } })` (n = the batch size, or one), so a batch costs one counter update, not one per row. Contention on that document is an assumption to measure at stage 3. |

A delete draws a number too, and `EntityChange.Version` for a delete is that number. A PostgreSQL sequence is not
commit order across transactions. Two writers can commit in the opposite order of their numbers, which matters
only for a future "changes since N" feed (§7). The cost is one sequence call per write, and that is assumed small
until stage 4 measures it.

- **On every backend, in-memory included,** the store reads, runs the delegate outside any store lock or
  transaction, and then makes a conditional write. The delegate can therefore run more than once on every
  backend, and a slow delegate never blocks other writers.
- **`MutateAsync` on a database:**
  1. Read `(data, version)`.
  2. Deserialize and run the delegate.
  3. If the result is a failure, return it. If it is a no-op under the rule in §3, return without writing.
  4. Otherwise run `UPDATE … SET data = ?, version = <next>, sg = ?, ix_… = ? WHERE id = ? AND version = ?`.
  5. If zero rows changed, re-read and retry, up to a per-store budget (default 10, as today), then return
     `ConcurrencyConflictProblem`.

  That is one read and one write round trip, with no transaction held across the delegate. In MongoDB it is
  `findOneAndUpdate`/`updateOne` filtered on `{ _id, v }`. SQLite has a single writer, so conflicts there only
  come from interleaving between the read and the write. The loop is the same.
- **`SetAsync`** needs `Before`, the value this write replaced, for the change event and the no-op check.
  Revision 2 had PostgreSQL use one CTE that selected the old row and upserted. Under READ COMMITTED, a
  concurrent write between the CTE's snapshot and the upsert's row lock makes the CTE return a value that was
  never the one replaced ([MVCC](https://www.postgresql.org/docs/current/transaction-iso.html#XACT-READ-COMMITTED)).
  So `SetAsync` now works like `MutateAsync` with a constant delegate, on every database backend:
  1. Read `(data, version)`.
  2. If the row is absent, `INSERT … ON CONFLICT (id) DO NOTHING` (MongoDB: `insertOne`, where a duplicate `_id`
     is the same signal). If another writer inserted first, go back to step 1.
  3. If it is present, apply the no-op rule. Otherwise `UPDATE … WHERE id = ? AND version = ?` (MongoDB:
     `replaceOne({ _id, v })`). If no row changed, go back to step 1, within the same retry budget.

  SQLite runs the whole loop inside one `BEGIN IMMEDIATE` transaction, so it never retries. `Before` is then
  always the committed value the write replaced, and the event never lies. The cost is a read before every
  write, which batches amortise (one read for the batch).
- **Batches** take two round trips whatever the count:
  1. One read: `WHERE id IN (…)`, or the index query, chunked.
  2. One batched write, checked per row: SQLite runs prepared statements in one transaction, PostgreSQL uses
     `unnest`, MongoDB uses `bulkWrite` with `ordered: false`.
  3. Rows with a version conflict are re-read and retried on their own. One row's conflict or unique violation
     never fails the others.
  Concurrent single calls are never batched implicitly.
- **Unique violations** come back from the database's constraint, mapped to `UniqueIndexViolationProblem`. The
  mapping goes by the constraint's name (`StoreNaming.IndexName`), so the problem's `IndexName` says which index
  fired. A primary-key collision is never a unique-index problem: `AddAsync` maps it to `EntityExistsProblem`,
  and inside `SetAsync` it means "another writer inserted first, retry". That makes the constraint authoritative,
  with no check-then-write race. A unique index that isn't ready refuses new keys with `IndexNotReadyProblem`
  (§4).
- **Invalid keys:** a selector or codec that throws, or a NaN, fails that entity with `InvalidIndexKeyProblem`
  and writes nothing.

**Bounds.** `GetManyAsync` and the batch writes take any count and split themselves into statements under each
backend's parameter limit, but they hold the whole input and result in memory. That is the caller's choice. For
unbounded sets, use the `…WhereAsync` methods or `StreamAsync`. `In(...)` takes at most 1000 keys, and `QueryAsync`
offsets at most `StoreOpenOptions.MaxOffset`.

## 7. Change events

`Changed` is the repo's existing synchronous `Event<T>`. It fires after commit, with an
`IReadOnlyList<EntityChange<T, TId>>` of `(Kind, Id, Before, After, Version)`. That is once per call for a single
write or a `…ManyAsync` batch, after all its statements and per-row retries have committed (a batch may take several
statements, so it is not one transaction), and once per chunk for `MutateWhereAsync` and `DeleteWhereAsync`. Revision 2 said "once per
call", which for the `…WhereAsync` methods meant holding every change of an unbounded pass in memory. That
contradicted their bounded-memory promise.

- **Why one event, not today's `OnAdded`/`OnUpdated`/`OnDeleted` triple:**
  - A batch fires one dispatch, not N.
  - The SSE bridge and the tiered store want one ordered stream.
  - `Kind` still separates added, updated and deleted.
- **Why the synchronous `Event<T>` and not `IObservable` or a `Channel`:**
  - It matches the rest of the repo.
  - Handlers that derive state (indexes, caches) see a change before the write returns (read-your-writes).
  - SSE subscribers put the change into their own `Channel` at the subscription site, as the `Event<T>` docs
    already advise.
- **When it fires:** after commit, never for a rolled-back or no-op write. It fires outside the write lock, so
  a slow handler doesn't stall other writers, but before the call returns.
- **Ordering:** calls from different threads can deliver out of order. `Version` comes from the store-wide
  sequence (§6), so it orders the changes of each entity, across a delete and a re-add, and a consumer keeps the
  highest version per id. This settles revision 2's open question 3 in favour of the store-wide sequence, because
  delete-then-re-add ordering needs it anyway. On MongoDB it costs a counter document, and reserving blocks per
  write call keeps that to one extra update per call.
- **In-process only in v1**, as #95 says. Pipelines runs one replica. With several instances (§11.4), each sees
  only its own writes. A cross-instance feed can be added later without changing `Changed` or any member of the
  store. It would be a separate opt-in interface on the provider, e.g. `IEntityChangeFeed<T, TId>` with
  `ReadSinceAsync(position)` and `WatchAsync(position)`, implemented per backend:
  - **PostgreSQL:** `LISTEN/NOTIFY` as the wake-up signal, with the rows read from the table.
  - **MongoDB:** change streams, which need a replica set (the test chart runs a single-node one, §13).
  - **Any backend:** polling the `version` column, which is now the store-wide sequence, with tombstones for
    deletes. On PostgreSQL a poller must not skip numbers that are still in flight (they commit late), for
    example by reading only up to the oldest open transaction's start.

  None of these needs a table rewrite, because the sequence is in the layout from stage 2.

## 8. Paging and streaming

- `QueryAsync` returns `Slice<T>` with `TotalCount`, so each page costs two indexed reads: the page and a count.
  - The count reads only the index. At Pipelines' scale (thousands of runs per pipeline) both reads should take
    under a millisecond. The SQLite spike (§12) supports that for SQLite. For PostgreSQL and MongoDB it is an
    assumption until stages 3 and 4 measure it.
  - Deep offsets get slower on every database backend, because the skipped rows are still walked.
  - `Slice` is the right fit for UI lists.
- `StreamAsync` is for bulk work. It runs keyset chunks of about 500 rows ("after `(sort, id)`"), so every chunk
  is an index seek. It holds no snapshot. What a pass guarantees, on every backend:
  - An entity whose position in the order doesn't change during the pass appears **exactly once** if it is
    present throughout, and maybe if it is added or removed during it.
  - An entity whose **sort key changes** during the pass can be **missed** (it moved behind the cursor) or
    **appear twice** (it moved ahead of it). Revision 2 claimed "none appears twice and none present throughout
    is missed" for every query. That is false for a mutable sort key, such as an index on `Status`. Keyset paging
    can't avoid it without a snapshot.
  - Id order (`StreamAllAsync`) and sort keys the app never changes (run number, creation time) keep the
    exactly-once guarantee.
  - The same holds for `MutateWhereAsync` and `DeleteWhereAsync`, which read the same way (§3).
- Keyset paging for a "load more" UI (a cursor token instead of an offset) is a possible addition, not in this
  proposal (open question).

## 9. Segmentation

The question is whether a segment or partition key (per tenant, per pipeline, hot vs finished) belongs in the
interface. Three options:

| | A. Segment-free API, segment chosen when opening (**proposed**) | B. Segment parameter on every method | C. Segment as a schema-declared partition of one store |
|---|---|---|---|
| API | `OpenAsync(schema, new StoreSegment("tenant_a"))` returns an ordinary store | `GetAsync(segment, id)`, `QueryAsync(segment, …)` | invisible in calls; the backend partitions by a selector |
| SQLite | a table per segment (or an attached file) | the same, chosen per call | not available natively: a leading index column only |
| PostgreSQL | a table per segment | the same | declarative `PARTITION BY LIST` |
| MongoDB | a collection per segment | the same | a shard key (needs a sharded cluster) |
| Cross-segment query | in the app, one store per segment | possible but each backend fans out | natural |
| Dropping a segment | `DROP TABLE` / drop the collection: instant | the same | `DETACH PARTITION` (Postgres) |
| Cost | none for unsegmented stores | every call gets a parameter almost nobody uses | uneven backend support; a row moving between partitions on update |

**Recommendation: A in v1.** `StoreSegment` is already on `OpenAsync`. Per-tenant or per-pipeline separation
then needs no interface change, maps cleanly onto all four backends, and dropping a whole segment is cheap.

**Hot vs finished is not segmentation.** It is the tiered store Pipelines plans: open entities in memory,
finished ones in SQLite. That is a composition of two `IAsyncEntityStore`s behind the same interface, moving an
entity when it finishes. Partial indexes already make "the open ones" a small, cheap query in a single database
store, which may make the tier unnecessary for some entity types.

A later move to C (Postgres partitioning) would be a backend option on the same schema, with no change to the
interface. The trade-off of A is that a cross-segment query is the app's job.

## 10. Serialization and Native AOT

- The schema carries a source-generated `JsonTypeInfo<T>`. Every backend writes the bytes from
  `JsonSerializer.SerializeToUtf8Bytes(entity, typeInfo)` (into a pooled `ArrayBufferWriter` on hot paths) and
  reads them with `Deserialize(ReadOnlySpan<byte>, typeInfo)`. Nothing uses reflection serialization or runtime
  expression compilation.
- Index keys go through explicit codecs, and ids through the schema's id codec. **EF Core is not used.** #95
  floated EF Core JSON columns, but EF's query pipeline compiles expressions at runtime, which conflicts with the
  AOT rule. Raw ADO.NET is also faster for this table shape.
- **Per backend:**
  - **In-memory:** AOT-safe, checked by the AOT publish of the sample.
  - **SQLite:** `Microsoft.Data.Sqlite` is assumed to work under Native AOT. That's unverified here, and stage 2's
    AOT smoke test (publish the contract tests' host with `PublishAot` and run them) is the check.
  - **PostgreSQL:** assumed AOT-safe through `NpgsqlSlimDataSourceBuilder` (§5), checked the same way at stage 4.
  - **MongoDB: the client is decided at the start of stage 3.** The official MongoDB.Driver is not trim- or
    AOT-annotated: [CSHARP-4840](https://jira.mongodb.org/browse/CSHARP-4840), the tracking ticket for trimming
    support, is open, and the older AOT ticket [CSHARP-4201](https://jira.mongodb.org/browse/CSHARP-4201) was
    closed Won't Fix (both as of 2026-12-20). That leaves two choices:
    - **The official driver:** the Mongo backend is JIT-only. It is mature and has everything.
    - **Our own small client:** Oliver is fine with writing one. It would be AOT-safe and cover only what the
      store and schema manager use:
      - the OP_MSG wire protocol, and BSON reading and writing
      - SCRAM-SHA-256 authentication, TLS and connection pooling
      - the `hello` handshake and server selection
      - cursors (`getMore`, `killCursors`) and retryable writes
      - later: sessions (for #96's transactions) and change streams (for a cross-instance feed)

      It needs its own wire-level contract tests against the real server. With our own client, real BSON
      converted from System.Text.Json output is AOT-safe, and that changes the answer to open question 7, which
      is revisited at stage 3.
- `IsAotCompatible` stays on for `Olve.Utilities`, and the interface files build clean under it.

## 11. Schema management

### 11.1 The split

The store does reads, writes and queries against a layout that already exists. It never creates a table, adds
or drops an index column, or backfills. A separate component per backend, the **schema manager**
(`IEntityStoreSchemaManager`), owns the layout:

- it tracks which index versions each store has in the database
- it creates stores, adds index columns and database indexes, and backfills them
- it catches up and marks indexes ready
- it verifies stored values against the selectors
- it retires what the target generation no longer declares, and drops it after a grace period

`IAsyncEntityStoreProvider.OpenAsync` only **checks**. The store must exist and every declared index version must
be at least `Building`.

| `OpenAsync` finds | Default (`WhenAbsent = Fail`) | `WhenAbsent = Wait` |
|---|---|---|
| store or a declared index **Absent** | throws `StoreSchemaNotReadyException`, naming each missing index version and saying to run the schema manager | waits until a manager creates it, up to `WaitTimeout`, then throws |
| a declared index **Building** | opens; writes maintain it; queries on it throw `IndexNotReadyException` | the same, unless `RequireReady` |
| all **Ready** | opens | opens |

"Wait" waits for Absent to become Building, not for Ready. During a rolling deploy an index only becomes ready
after the new instances are up and writing it (§11.4), so waiting for Ready at open would deadlock. `RequireReady`
exists for the single-instance case, where the manager ran first.

**Queries on a not-ready index throw**, rather than returning a `Result`. A not-ready index is a deployment
state, not a domain outcome. Keeping it out of the return types keeps every query signature plain. The message
says which index version, its state and the blocker, e.g. "1 live instance does not write it yet" (open
question).

### 11.2 Where the manager runs

It runs **in the app's own binary**, because backfill and verification need the app's selectors and JSON
contract. No generic tool can compute them.

- **The schema list:** the app hands its schemas to the manager as `StoreTarget`s, one list over the non-generic
  `IEntitySchema`. The manager reaches the typed schema through `schema.Accept(visitor)` →
  `Visit<T, TId>(EntitySchema<T, TId>)`, never through `MakeGenericMethod`.
- **Three ways to run it:**
  - **At startup**, before the stores open (`ApplyAsync`, then `OpenAsync`). This is Pipelines' case. SQLite has to
    migrate this way or in an init container: its file is on a volume pinned to one node, so a pipeline step
    elsewhere can't reach it.
  - **As a migrate command of the app's CLI** (`app migrate-stores`), run by hand or as a job.
  - **As a pipeline step before deploy** that runs that command with the new image against the database
    (PostgreSQL, MongoDB), followed by a post-deploy `ReconcileAsync`. An instance can also call
    `ReconcileAsync` periodically in the background: it is cheap when there is nothing to do.
- **Credentials:** the manager needs DDL rights (create tables and indexes, alter, drop), and stores need only
  row reads and writes. Give them separate database users where the backend allows it, so a compromised app
  process can't drop a table.

### 11.3 What the manager's calls do

All of them hold the migration lease (§11.4) and are idempotent: a rerun continues where the last one stopped.
`PlanAsync` lists the steps without taking them, and `GetStatusAsync` reads the state.

**The target generation.** Revision 2 derived states from what live instances declare. An index some live
instance didn't declare became `Retiring`. During a forward rolling deploy, that made a brand-new index look
retiring, because the old instances don't declare it yet. Now each `ApplyAsync` records the set of index versions
its schemas declare as the store's **target generation**. The last call wins. Generations are ordered by when they
were applied, never by a number in the code. States follow from the target:

| Index version | State |
|---|---|
| in the target, columns absent | `Absent` |
| in the target, columns exist, not every live instance writes it, or not caught up, or its database index is not valid | `Building` |
| in the target, every live instance writes it, caught up, database index valid | `Ready` |
| not in the target, columns still there | `Retiring`: still used, as if `Ready`, while every live instance writes it. Not ready once one doesn't. Dropped after `RetainRetiredFor`, counted from when it left the target |

Who may move the target: in a **multi-instance** deployment, only the pre-deploy step or the migrate command calls
`ApplyAsync`. Instances call only `ReconcileAsync`, which never changes the target. Otherwise an old instance
restarting mid-rollout would apply its old schemas and turn the new index back into `Retiring`. A
**single-instance** app applies at startup.

- **`ApplyAsync` (expand):**
  1. Record the target generation. Create missing stores and their meta records.
  2. For each index version in the target that is absent, add its columns, then its database index. Building the
     index over still-empty columns is cheap, and from then on the database checks each new value.
     - **PostgreSQL:** `CREATE INDEX CONCURRENTLY`, which can't run inside a transaction block. If it fails or is
       interrupted it leaves an `INVALID` index that is still maintained on writes but never used
       ([CREATE INDEX](https://www.postgresql.org/docs/current/sql-createindex.html#SQL-CREATEINDEX-CONCURRENTLY)).
       The manager checks `pg_index.indisvalid` after every build and at the start of every run. An invalid index is
       dropped with `DROP INDEX CONCURRENTLY` and built again. Until it is valid, the index stays `Building`, with
       the cause in `Blocker`.
     - **MongoDB:** `createIndexes`. A unique build over duplicate keys fails with `E11000`. On a replica set the
       build waits for `commitQuorum` (all voting members by default), so a lagging member delays `Ready`, not
       correctness.
     - **SQLite:** `CREATE INDEX` inside the chunk transaction. It's fast over empty columns.
  3. **Backfill** in keyset chunks of `ChunkSize` rows, each in its own short transaction. Each row is deserialized
     with the schema's `JsonTypeInfo` and its entry computed. The write is **conditional on the version read**:
     `UPDATE … SET ix_… = ?, sg = ? WHERE id = ? AND version = ?`. Revision 2's unconditional write could put
     values computed from an old row over a row a store had just rewritten. A row whose version changed was
     rewritten by a store, and is skipped. If its writer declares the index, its columns are already right. If
     not, its `sg` lacks the index and the catch-up recomputes it. The backfill stamps `sg` with the generation
     "the row's old set plus this index" (generation rows are cheap), so the catch-up only revisits rows that old
     instances wrote after the backfill passed them. It doesn't bump `version` and fires no events.
  4. Verify a sample of ready indexes, then run `ReconcileAsync`. With `WaitForReady` it keeps reconciling until
     every index of the target is `Ready` or `WaitTimeout` passes.
- **`ReconcileAsync`:**
  - A `Building` index of the target that every live instance writes gets its **catch-up**: rows whose `sg` is a
    generation lacking it are recomputed (`WHERE sg IN (…)`, on an index over `sg`), with the same
    version-conditional write. Then, if its database index is valid, it is marked `Ready`.
  - An index outside the target is `Retiring`. One past `RetainRetiredFor` (7 days by default) is dropped.
  - Instance registrations whose lease expired more than an hour ago are deleted. Generation rows are kept, since
    they are tiny and `sg` values point at them.
- **Dropping**, by `ReconcileAsync` after the grace period or at once by `DropRetiredAsync`, always removes the
  database index before the columns:

  | Backend | Index | Columns |
  |---|---|---|
  | PostgreSQL | `DROP INDEX CONCURRENTLY` | `ALTER TABLE … DROP COLUMN`, which only marks the column dropped (instant, with a short `ACCESS EXCLUSIVE` lock taken under `lock_timeout`). The slot still counts toward the 1600-column limit until a table rewrite ([ALTER TABLE](https://www.postgresql.org/docs/current/sql-altertable.html)). |
  | SQLite | `DROP INDEX` | left in place. `DROP COLUMN` fails while an index uses the column and rewrites the whole table when it runs ([ALTER TABLE](https://www.sqlite.org/lang_altertable.html#altertabdropcol)), so it only runs in `CompactAsync`, in a maintenance window. A NULL column costs about one header byte per row in SQLite's record format ([file format](https://www.sqlite.org/fileformat2.html#record_format)), so leftover columns are cheap. |
  | MongoDB | `dropIndex` | `$unset` of `ix.<index>_<fp>` in chunks |
  | In-memory | dropped with the structure | — |

- **Rollback** is applying the previous release's schemas: the pipeline's rollback re-runs the old image's
  migrate step. Its index versions re-enter the target. If their columns are still there (inside
  `RetainRetiredFor`), they go back to `Building`. The catch-up then recomputes only the rows that instances
  without them wrote, which have an `sg` lacking them, and they become `Ready`. No full rebuild. Revision 2's
  `DropRetired = true` dropped them at the first reconcile and made every rollback a rebuild. Past the grace
  period, a rollback rebuilds.
- **`VerifyAsync`** (also run by `ApplyAsync`, `VerifySampleSize`, default 100 rows per index):
  1. Pick rows by seeking from random ids (`WHERE id >= ? ORDER BY id LIMIT 1`, repeated; Mongo `$sample`),
     never with `ORDER BY random()`, which is a full scan.
  2. Recompute each row's entry and compare it with the stored columns.
  3. On a mismatch, act per `OnDrift`: `Fail` (default, naming the index and example ids), `Rebuild` (recompute
     every row, version-conditional like a backfill) or `Report`.

  It is a **check, not a guarantee**. If a fraction `p` of rows has drifted, a sample of `n` finds at least one
  with probability `1 - (1 - p)^n`. With `n = 100`, drift in 5% of rows is found 99.4% of the time, in 0.5% of
  rows about 39% of the time, and in one row out of a million about 0.01% of the time. It catches a changed
  computed member that affects many rows. It won't catch a rare edge case, and that's why §4 recommends indexing
  stored fields.
- **Unique indexes:** the database's unique index exists from the moment the columns do. Uniqueness is guaranteed
  only from `Ready`, because rows not yet backfilled or caught up have no values. Until then, store writes that set
  a key in it fail with `IndexNotReadyProblem` (§4). A duplicate among existing rows makes a backfill or catch-up
  write fail. The index stays `Building`, and `Blocker` lists up to 10 colliding keys
  (`GROUP BY <key columns> HAVING count(*) > 1 LIMIT 10`) for a person to resolve.
- **Changing a selector that must stay queryable.** A new fingerprint is a new index version, and it can't
  answer queries until it is `Ready`. To swap without a gap, add the new selector under a **new index name**,
  deploy, switch queries once it is ready, then remove the old index in a later release.
- **Changes to the entity's JSON** (a new property, a renamed one) are the JSON contract's business: tolerant
  reading, defaults. They are not schema-manager work.

### 11.4 Multiple instances (PostgreSQL and MongoDB; the same records everywhere)

Several app instances can share one PostgreSQL or MongoDB database. A new index has to become ready without a
moment where queries give wrong answers.

- **The migration lease.** Every mutating manager call holds it, so two managers (a job and a restarting
  instance) queue instead of racing. It works the same on every database backend: a row in `__olve_store_locks`
  (a document in MongoDB) with an owner, an expiry and a **fencing token** that grows with every acquisition.
  - It is taken and renewed in short transactions. In SQLite these are `BEGIN IMMEDIATE`, which takes the write
    lock up front instead of failing later with `SQLITE_BUSY_SNAPSHOT`
    ([result codes](https://www.sqlite.org/rescode.html#busy_snapshot)), with a `busy_timeout` of 5 s.
  - Every backfill or catch-up chunk is its own short transaction (`BEGIN IMMEDIATE` in SQLite) that first checks
    the token is still current. A manager that paused past its expiry and lost the lease stops at its next chunk
    instead of racing the new holder ([fencing tokens](https://martin.kleppmann.com/2016/02/08/how-to-do-distributed-locking.html)).
  - Revision 2 said "a SQLite write transaction on the meta table". Holding one transaction across a backfill of
    many per-chunk transactions isn't possible, and holding the write lock for the whole backfill would block the
    app's own writes. The lease fixes both.
  - PostgreSQL's `pg_advisory_lock` is the obvious alternative, but a session-level advisory lock belongs to one
    connection. That is fragile with pooling (PgBouncer in transaction mode), and it has no token. The lease row
    works the same everywhere.
- **Meta records,** identical on every backend:

  | Record | Holds |
  |---|---|
  | `__olve_store_indexes` | per store, segment and index version: name, fingerprint, columns, state, blocker, backfill progress, `retired_at` |
  | `__olve_store_generations` | per store: generation number → the set of index versions it writes; which one is the target and when it was applied |
  | `__olve_store_instances` | per instance and store: instance id, generation, `heartbeat_at` |
  | `__olve_store_locks` | per store: lease owner, expiry, fencing token |
  | `__olve_store_sequences` | SQLite only: the store-wide version counter (§6) |

- **Instances register.** `OpenAsync` records the instance's generation, which is the set of index versions its
  code declares. The provider renews `heartbeat_at` every 10 s. An instance is live while its heartbeat is newer
  than the lease, 30 s by default.
  - Disposing the provider removes the instance's rows at once, so a normal restart doesn't wait for a lease.
  - A provider can take a **stable instance id**, such as the pod name or a fixed name for a single replica. A
    restart under the same id replaces its own row, so even a crash doesn't make the next start wait for the
    lease.
  - A crashed instance without a stable id expires after the lease, and reconcile deletes its row later.
  - Every row write stamps `sg` with the writer's generation.
- **Expand: a new or changed index (version F)** becomes ready only after all of these:
  1. A manager put F in the target and added its columns (`Building`).
  2. Every live instance writes F. Instances whose code declares F have opened, and those that don't have stopped.
  3. The backfill has finished.
  4. A final catch-up has recomputed every row whose `sg` is a generation lacking F. That covers rows that old
     instances wrote during the overlap.
  5. Its database index is valid.

  Until then, queries on F throw `IndexNotReadyException`, and if F is unique, writes that set its key fail with
  `IndexNotReadyProblem`. Code that needs F to answer requests should ship one release after the index itself,
  or accept failures on those requests during the overlap.
- **Contract: a removed or changed index.** When the pre-deploy step applies a target that lacks the old
  version, it becomes `Retiring`. Nothing changes for the running old instances yet: they all still write it, so
  its values are right, and they keep querying it.
  - When the first new instance registers without it, its values start to go stale. Old instances see that with
    their next heartbeat refresh, and from then on throw `IndexNotReadyException` instead of answering stale. A
    unique key in it is refused with `IndexNotReadyProblem`. There is a window of at most one heartbeat interval
    where an old instance can still answer from values that new instances no longer maintain.
  - Old instances keep writing it until they stop, which keeps the rollback path cheap.
  - A unique index stops guaranteeing anything as soon as the first instance without it writes.
  - The columns are dropped after `RetainRetiredFor`, or by `DropRetiredAsync`.
  - The safe pattern is two deploys: stop querying the index, then remove its declaration.
- **Changed selectors are new versions.** Because the fingerprint is in the column names, old and new code fill
  different columns during the overlap. A change is "expand F2, contract F1", never an in-place rewrite. The
  same expand/contract pattern is what online schema-change tools use for MySQL (gh-ost, pt-online-schema-change),
  and Marten's "duplicated fields" are the closest .NET relative of app-computed index columns.
- **The clock.** Heartbeats are written and judged with the app's `TimeProvider`. That keeps the protocol
  testable without real time, at the cost of relying on instance clocks being roughly in sync. The lease of 3
  heartbeat intervals tolerates seconds of skew. The alternative, the database's clock (`now()`, `$$NOW`), is
  immune to skew but can't be faked in tests (open question).
- **Change events stay in-process** (§7).

This lands with stages 3 and 4. But the records, the `sg` column, versioned column names, the store-wide sequence
and the index states are in the format from stage 1 (in-memory) and stage 2 (SQLite). The later stages add more
live instances, not a table rewrite. A SQLite app with a CLI job against the same file already exercises two
instances and the lease.

### 11.5 Single instance: what Pipelines does

1. At startup the app calls `ApplyAsync`, then `OpenAsync`.
2. The provider uses a stable instance id, so a previous process that crashed doesn't hold anything up.
3. The app is the only live instance, so backfill and catch-up run straight through, and every index is
   `Ready` before `OpenAsync`.
4. For Pipelines-sized tables (thousands to tens of thousands of rows) this should take seconds. That's an
   estimate from the SQLite spike's per-row write cost, not a measurement of a backfill. Stage 2's benchmarks
   measure it.

## 12. Performance expectations

- **No hidden full scans.** Every query method is an index seek or range. The only table scan is
  `StreamAllAsync`, and it is visible in code review. A query over a whole index (an `OrderedView` with no range,
  `CountAsync` of an index without keys) is an index scan, linear in the index's size, and the docs say so.
- **Memory.** A database store holds no entities between calls. Memory scales with the page or chunk size, not
  the table. This is the property Pipelines needs.
- **Round trips.** A read takes one. A write takes two, a read with the version and a conditional write, plus
  one more per conflict (on SQLite both run in one `BEGIN IMMEDIATE` transaction). A batch takes two per
  statement-sized chunk whatever its size, plus one per conflicted row.
- **Allocations.**
  - Encoding keys allocates nothing for single-column keys (`IndexValue` and `IndexKey` are structs). A
    composite key allocates one small array.
  - `EntityQuery` with one key allocates one single-element array.
  - Rows deserialize from pooled buffers.
  - The in-memory backend's reads allocate nothing beyond the `Slice`.
- **Spike** (throwaway, not in this PR; Python `sqlite3` against SQLite 3.45, rows of about 2 KB JSON, WAL):
  - Both layouts produced the same query plans (`SEARCH … USING INDEX`).
  - At 100k rows, with JSON stored as TEXT in both layouts and two runs each:

    | Query | App-computed columns | Generated columns |
    |---|---|---|
    | per-pipeline "newest 50" | 0.07-0.08 ms | 0.08 ms |
    | "all running" (1,000 rows) | 1.7-2.6 ms | 1.6-1.8 ms |
    | the same filter by `json_extract`, no index | 172-182 ms | 184-186 ms |

  - An earlier run at 200k rows stored BLOB for the computed layout and TEXT for the generated one. Generated
    columns read about 2x faster there (14.4 vs 6.8 ms and 0.19 vs 0.10 ms), which the second run attributes to
    that difference, not to the layout.
  - `WITHOUT ROWID` with 2 KB rows made those reads 3-19x slower, hence ordinary rowid tables.
  - These are small, throwaway measurements. Stage 2 repeats them as a BenchmarkDotNet suite in C#, and that
    suite decides.

## 13. Test plan

**One contract suite.** It is an abstract TUnit class, `AsyncEntityStoreContract`, that each backend's test
project inherits with `[InheritsTests]`, supplying a factory for a fresh, isolated store. Every backend runs it
exactly once: each backend is a different configuration, and nothing runs twice against the same one. It covers:

- get, add, set, mutate and delete, with their results and problem types (messages asserted)
- the no-op rule: a value that serializes to the same JSON writes nothing, keeps the version and fires nothing,
  including a record holding an equal copy of a list, which record equality would call a change
- optimistic concurrency: two mutators racing on one id both commit, with the delegate re-run. The delegate
  itself is where the two interleave: it waits on a signal while the other writer commits. That needs no sleeps,
  no test-only members and no `InternalsVisibleTo`.
- the retry budget is exhausted into `ConcurrencyConflictProblem`
- a declined mutation writes nothing
- batches equal N single calls, row by row, and one row's conflict or unique violation does not fail the others
- unique indexes are enforced on add, set and mutate, including two concurrent adds, with `IndexName` on the
  problem. A primary-key collision on `AddAsync` is `EntityExistsProblem`, never a unique-index problem. A write
  setting a key in a unique index that isn't ready fails with `IndexNotReadyProblem`, and one leaving the key
  unchanged succeeds
- invalid keys: a throwing selector and a NaN key fail the write with `InvalidIndexKeyProblem`, and a null key
  leaves the entity out of the index
- versions: a delete and re-add of one id give strictly increasing versions, and `SetAsync`'s reported `Before`
  is the value it replaced when another writer commits between its read and write (the race is driven by the
  signal pattern above)
- bounds: `In(...)` over `MaxKeys`, an offset over `MaxOffset`, `default(EntityQuery<T>)` and a query on an
  index from another schema all throw, with messages asserted
- every query shape from section 1 (equality, `In`, ordered with ranges and direction, `First`, counts,
  distinct keys, partial indexes), checked against a model, i.e. the same query computed with LINQ over the
  inserted entities. Table-driven rows per shape.
- paging is stable under ties. `StreamAsync` over id order or an immutable sort key neither duplicates nor misses
  rows while writes happen during the pass. Over a mutable sort key, the documented skip and duplicate cases are
  pinned down as tests, so a backend can't quietly do something else
- string order: keys outside the BMP sort by code point on every backend, the same as `IndexValue.CompareTo`
- events fire after commit, once per call (per chunk for `…WhereAsync`), with the right
  `Before`/`After`/`Version`, and never for a no-op or a failure
- the store never changes the layout: `OpenAsync` on an absent store or index throws
  `StoreSchemaNotReadyException` with its message asserted, and under `Wait` it opens once a manager applies.
  A query on a `Building` index throws `IndexNotReadyException`.
- schema manager, a contract suite of its own run against every backend's manager:
  - **Lifecycle:** add an index to a populated store and apply (backfilled, `Ready`). Edit a selector, which
    makes a new fingerprint, new columns and the old version retiring, then dropped after `RetainRetiredFor` on
    the fake clock. Remove an index.
  - **Rollback:** apply release B, then release A's schemas again inside the grace period. A's index comes back
    `Ready` after a catch-up that touches only rows B wrote, with no full rebuild.
  - **Backfill races:** a store write that lands between the backfill's read and write of a row survives, and the
    backfill skips the row instead of overwriting it.
  - **Names:** two segments with the same index never collide on index names, and the longest store and
    segment produce valid names on the real backend.
  - **Plan:** `PlanAsync` lists exactly the steps `ApplyAsync` then takes.
  - **Drift:** a selector whose meaning changed without a new fingerprint is found by `VerifyAsync`, and each
    `DriftAction` behaves as stated.
  - **Unique indexes:** duplicates found during backfill block readiness and are named. On PostgreSQL, an
    interrupted `CREATE INDEX CONCURRENTLY` (the test cancels it) leaves an invalid index that the next run drops
    and rebuilds.
  - **Multiple instances, simulated with two providers on one database,** each with its own instance id and a
    shared fake `TimeProvider`:
    - the new index stays `Building`, not `Retiring`, while the "old" instance that doesn't declare it is live
    - rows it wrote are caught up
    - it becomes `Ready` after the old instance deregisters, or after its lease lapses when the fake clock is
      advanced
    - the retiring index throws on the old instance after its refresh
    - columns are dropped only after the grace period
    - two concurrent `ApplyAsync` calls queue on the lease and finish with one result, and a manager whose lease
      expired (fake clock) stops at its next chunk

    No real time is used anywhere.
- a restart round trip: close, reopen and read back. For in-memory this is skipped with an explicit reason, since
  there is nothing to persist.
- the JSON contract: entities round-trip through the source-generated `JsonTypeInfo`

**Parallel by default.** Each test opens its own store with a unique store name or segment: a table in SQLite, a
schema in PostgreSQL, a database in MongoDB. Tests run in parallel with no shared state. Time goes through
`TimeProvider`. No test needs serial execution.

**Where each backend runs:**

| Backend | Infrastructure | Runs in |
|---|---|---|
| In-memory | none | normal CI (GitHub Actions today, Ubuntu + Windows) |
| SQLite | a temp-directory file per test class | normal CI |
| MongoDB | a shared, long-lived MongoDB in the homelab cluster | a CI step of an Olve.Utilities `.pipelines/` definition |
| PostgreSQL | a shared, long-lived PostgreSQL in the homelab cluster | the same `.pipelines/` CI step |

**How the pipeline provides the databases.** Olve.Utilities has no `.pipelines/` today; it builds with GitHub
Actions. At stage 3 it gets one. Nothing is created yet:

1. **A deploy part (`onPush` to `main`).** A `steps.helmDeployInCluster` step installs a small chart from the
   repo (`.pipelines/test-databases/`): MongoDB at stage 3, PostgreSQL added at stage 4, in a dedicated
   `olve-utilities-test` namespace.
   - Storage is ephemeral (emptyDir), because the data is disposable.
   - A pool of N=2 releases (`test-db-0`, `test-db-1`) follows the "shared pool, leased per test group" rule.
     They are long-lived, so CI never waits for a database to start.
2. **A CI part (`checks()`).** A step runs `dotnet test` for `Olve.Utilities.Stores.MongoDb.Tests` and
   `….PostgreSql.Tests`.
   - CI steps can't declare `clusterAccess`. The step reaches the databases by in-cluster service DNS, with
     credentials from a pipeline secret (connection strings, scoped to the test namespace).
   - Each run leases a pool member: the run id modulo N, or a lease row in the database itself.
   - Tests create unique schemas or databases named `t_<run>_<test>` and drop them at the end.
   - A janitor at the start of each run drops anything older than a day, so a killed run leaves nothing behind.
3. Locally, the same projects read the connection strings from environment variables. Without them they fail
   with a message saying which variable to set, rather than silently skipping. CI must never pass with the real
   backends unrun. The SDK version, the pinned database image versions and the pool size go in `.pipelines/` and
   the chart, and an upgrade of either database image counts as a configuration change worth a full run.
4. GitHub Actions (`pr_to_main.yml`) leaves the MongoDB and PostgreSQL test projects out, through a solution
   filter or an explicit project list. Only the `.pipelines/` CI step runs them. That way a missing connection
   string doesn't fail the GitHub checks, and no test runs twice against the same configuration.

The CI step follows the existing `ovea-olve-pipelines` rules: a `description` on every step, `pl dev validate`
before pushing, and `pl wait reconcile` after.

## 14. Staged delivery

Oliver decided (2026-12-19) that delivery is staged. Each stage ships complete on its own: implementation, the
contract suite passing for that backend, docs (README, XML docs, DocFX, the `olve-packages` skill), README
snippets through embedme, benchmarks where relevant, and a release. The next stage starts only when the previous
one is done. The interface in this PR is designed for all four now, so later stages add backends rather than
change it.

| Stage | Ships | Contract suite and infrastructure |
|---|---|---|
| **1. In-memory** | the interface and the schema-manager interface (`Olve.Utilities`, `Stores.Async`); `InMemoryEntityStoreProvider` and `InMemorySchemaManager`; the Stores source generator (tuple codec registration and a diagnostic for key types with no codec; optionally deeper fingerprints, open question); both contract suites as a test library; README section and snippets; DocFX; skill update; release | both suites run against in-memory in normal CI (Ubuntu + Windows). They are written whole here, every section of §13, with restart and persistence tests marked not applicable to in-memory. The multi-instance tests run here too, on two in-memory providers sharing a catalogue |
| **2. SQLite** | `Olve.Utilities.Stores.Sqlite`: provider and schema manager side by side (Microsoft.Data.Sqlite, AOT-checked by an AOT smoke project like `Olve.TypeSpec.AotSmoke`). The meta records, `sg` stamps, store-wide sequence and versioned column names in their final format; the migration lease; the instance registry with heartbeats, used by an app plus a CLI job on one file; `CompactAsync`; a migrate-command example. BenchmarkDotNet suite (single ops, batches, queries, backfill, computed vs generated columns in C#); docs; release. Pipelines can adopt it here | both suites run against SQLite in normal CI, all tests including migration, multi-instance and restart; temp files per test class |
| **3. MongoDB** | first, the client decision (official driver, JIT-only, or our own AOT-safe client, §10). Then `Olve.Utilities.Stores.MongoDb` with its schema manager and the lease document; the first `.pipelines/` for Olve.Utilities with the test-database chart (MongoDB as a single-node replica set) and the CI step; docs; release | both suites run against MongoDB in the pipeline's CI step against the shared pool; a client of our own also gets wire-level tests there. In-memory and SQLite stay where they are, so no test runs twice |
| **4. PostgreSQL** | `Olve.Utilities.Stores.PostgreSql`: provider and schema manager (Npgsql slim data source, AOT-checked, lease row, `CREATE INDEX CONCURRENTLY` with invalid-index recovery); PostgreSQL added to the chart; docs; release | both suites run against PostgreSQL in the same CI step |

**Target framework (decided by Oliver, 2026-12-20).** Olve.Utilities moves to .NET 11 only, with no
multi-targeting, in a **1.0.0** release that ships together with stage 1. The async store is new surface, and 1.0.0
marks the break. Later stages release as 1.x. This PR changes no target frameworks: the move happens in stage 1's
PR. Runtime async is a .NET 11 runtime feature, and the `ValueTask` signatures don't change for it.

## 15. Relation to what exists

- **`IEntityStore<T, TId>` and `EntityStore<T, TId>` stay.** They remain the synchronous fast path for small,
  hot, in-process state: Olve.Trains, and Pipelines' open entities. #86's snapshot and chunked variants improve
  that path and don't conflict with this proposal.
- **#95's sketch, changed:**
  - `ValueTask` instead of `Task`.
  - Writes return `Result`.
  - `AddAsync` is back.
  - `MutateAsync` can decline.
  - Queries go through `EntityQuery` built from three index kinds instead of `IIndex` and `IOrderedView`
    with a single key.
  - `FirstAsync`, `CountAsync`, `StreamAsync`, `DistinctKeysAsync` and `DeleteWhereAsync` are added for the
    shapes in section 1.
  - `Changed` is the repo's `Event<T>` instead of `IObservable`.
  - Schema changes are a separate schema manager. #95 had none: migration was implied in opening.
  - Batches return per-entity results in input order.
- **#96 (v2)** adds database-side updates, transactions and named operations on top. Two notes for it:
  - Index columns computed in C# mean declarative updates must either leave indexed fields alone or have the
    backend recompute those columns.
  - `jsonb` (Postgres) and JSONB (SQLite) keep database-side updates possible.
- **Two places where this proposal reverses #95** (open question 16):
  - #95 had `EntityStore<T, TId>` implement the async interface. This proposal adds a new in-memory class
    instead, because the contract (store-wide versions, the JSON no-op rule, unique indexes, `Slice` order,
    index states) differs from what `EntityStore` does, and changing `EntityStore` would change behaviour for
    Olve.Trains.
  - #95 listed LiteDB as a backend to compare. This proposal drops it. SQLite already covers the embedded
    single-file case for Pipelines, and each extra backend is another configuration of the contract suite to keep
    green. Nobody needs LiteDB yet.
- Prior art: EF Core's migrations history table is the model for `__olve_store_generations`. Marten's duplicated
  fields and gh-ost's expand/contract are noted in §11.4.
- **#95's comment said "ARM first".** This proposal is shaped by Pipelines, the consumer with the out-of-memory
  problem, as the task asked. Whether ARM still goes first is Oliver's call.

## 16. Open questions for Oliver

1. **Index columns computed in C# instead of `json_extract` generated columns.** Is this the right default? It
   is AOT-safe, can't drift and works the same on all four backends. The cost is a backfill when an index is
   added, and #96's database-side updates must recompute indexed columns.
2. **Segmentation.** Segments are chosen when the store is opened (one table or collection per segment), with
   no segment parameter on any method. Is that enough for v1? Hot vs finished history is left to Pipelines'
   tiered store.
3. **Events.** *Proposed answer in revision 3:* `Version` is now a store-wide sequence (§6), because ordering a
   delete and re-add needs it. On MongoDB that is a counter document with block reservation per write call, one
   extra round trip per call. Agree?
4. **Paging.** Keep `Slice<T>` with `TotalCount`, which costs a count per page, for `QueryAsync`, and add a
   keyset "load more" cursor later only if needed?
5. **Exposing versions.** Should callers see an entity's version, through `GetVersionedAsync` and
   `ReplaceAsync(entity, expectedVersion)`, for HTTP ETags and `If-Match`? Left out to keep the interface small.
6. **The in-memory backend.** Should it store objects (zero-copy reads), as proposed, or serialize on write so
   it behaves exactly like the databases (catching mutable entities and JSON-contract bugs, at an allocation
   cost)?
7. **MongoDB document shape and client.** This is revisited at the start of stage 3, together with the client
   decision. With our own AOT-safe client, real BSON converted from System.Text.Json output is AOT-safe and
   queryable in tools, and it is the likely answer. With the official driver, it is BinData JSON or BSON, either
   way JIT-only.
8. **PostgreSQL `data` column.** `jsonb` (queryable, needed for #96) or `bytea`/`json` (cheaper writes)?
9. **Where it lives.** The interface goes in `Olve.Utilities` (`Olve.Utilities.Stores.Async`), and backends in
   separate `Olve.Utilities.Stores.*` packages. Should the interface instead move to its own package?
10. **Proving ground.** #95's comment said ARM first, then Pipelines. Is Pipelines now first?

New in revision 2:

11. **Not-ready queries.** Throw `IndexNotReadyException`, as proposed, which keeps every query signature plain?
    Or return a `Result` from every query method?
12. **Fingerprint source.** Is `[CallerArgumentExpression]` enough? It works today and has no generator, but it
    sees only the selector's text. The alternative is a source generator that also hashes the bodies of the
    members a selector calls. Sampled verification backs up either.
13. **Heartbeat clock.** Use the app's `TimeProvider`, as proposed: testable, and it relies on roughly synced
    clocks. Or the database's clock: immune to skew, not fakeable in tests?
14. **Removing an index.** Is "it leaves the target and retires, old instances throw instead of answering stale
    after their next heartbeat refresh, recommend removing in two deploys" acceptable? Or should the manager
    refuse to retire an index until no live instance has queried it recently?
15. **Tuple codecs.** Should they come from the source generator's module-initializer registration, as proposed?
    Or from explicit factory overloads (`EntityIndexes.Create((Run r) => (r.A, r.B))`), which need no generator
    but make a second way to declare an index?

New in revision 3:

16. **The two reversals of #95** (§15): a new in-memory class instead of `EntityStore` implementing the async
    interface, and LiteDB dropped from the comparison. Agree with both?
17. **Enums by name.** Keys are stored by member name, and the codec identity includes every member name, so
    renaming or adding a member rebuilds the index. That's safe, but adding a member to an indexed enum costs a
    backfill. Accept that, or store by name and hash only the type name (adding members is free, renaming
    silently orphans rows)?
18. **Real-database tests as a required check.** Should the `.pipelines/` CI step that runs the MongoDB and
    PostgreSQL suites be a required check on PRs to `main`, next to the GitHub Actions checks? Proposed: yes,
    from stage 3, or a backend can merge broken.
19. **Indexing stored fields (§4).** Keep it a recommendation, with computed selectors allowed and covered by the
    fingerprint plus the sampled check? Or make it a rule, such as an analyzer warning when a selector calls a
    member with a body?
20. **Unique index not ready.** Refuse writes that set a key in a not-ready unique index with
    `IndexNotReadyProblem` (proposed), or accept them and live with possible duplicates until the index is ready?
21. **Retention of retired indexes.** `RetainRetiredFor` defaults to 7 days, the rollback window. Is that the
    right default, given SQLite never drops the columns without `CompactAsync`?
22. **Who moves the target generation.** In multi-instance deployments only the migrate step calls `ApplyAsync`,
    and instances only reconcile. Should `OpenAsync` enforce that, for example with an option that marks a
    provider as "instances only", or is a documented rule enough?
