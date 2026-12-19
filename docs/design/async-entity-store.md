# Design proposal: `IAsyncEntityStore<T, TId>`

Status: **proposal, for review.** This proposal contains the interface and no backend. It refines #95 (Stores v1.1),
leaves room for #96 (Stores v2) and sits next to #86 (in-memory store variants).

The interface is in `src/Olve.Utilities/Stores/Async/` and compiles. Its
XML docs are the contract. This document explains the reasoning.

## 1. Why

Olve.Pipelines' prod server ran out of memory. Every entity sat in an in-memory `EntityStore` loaded at startup:
runs, attempts, CI runs, pull requests, and versions carrying large manifest JSON. Pipelines' backend has 66
`store.List()` calls, most of them `List().Where(...)` scans. What Pipelines needs is a store whose data lives on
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
| A small "open" subset | active attempts, live previews | a **partial** index: `includeWhen: a => a.Status.IsActive()` |
| Distinct keys | `runs.Select(r => r.PipelineId).Distinct()` | `DistinctKeysAsync(index)` |
| Real full pass | leftover-job cleanup, retention | `StreamAsync(EntityQuery<T>.All)`: keyset chunks, never a list |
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
    ValueTask<int> MutateWhereAsync(EntityQuery<T> query, Func<T, Result<T>> change, CancellationToken ct = default);
    ValueTask<IReadOnlyList<DeletionResult>> DeleteManyAsync(IReadOnlyList<TId> ids, CancellationToken ct = default);
    ValueTask<int> DeleteWhereAsync(EntityQuery<T> query, CancellationToken ct = default);

    // queries: declared indexes only
    ValueTask<Slice<T>> QueryAsync(EntityQuery<T> query, OffsetPagination page, CancellationToken ct = default);
    ValueTask<T?> FirstAsync(EntityQuery<T> query, CancellationToken ct = default);
    ValueTask<long> CountAsync(EntityQuery<T> query, CancellationToken ct = default);
    IAsyncEnumerable<T> StreamAsync(EntityQuery<T> query, CancellationToken ct = default);
    IAsyncEnumerable<TKey> DistinctKeysAsync<TKey>(IKeyedIndex<T, TKey> index, CancellationToken ct = default);
}

public interface IAsyncEntityStoreProvider   // one per backend + database
{
    ValueTask<IAsyncEntityStore<T, TId>> OpenAsync<T, TId>(
        EntitySchema<T, TId> schema, StoreSegment segment = default, CancellationToken ct = default) …;
}
```

Declaring and using a store:

```csharp
public static class Runs
{
    public static readonly OrderedIndex<Run, Id<Pipeline>, int> ByPipelineNumber = new(
        "by_pipeline_number", r => r.PipelineId, IndexKeyCodecs.IdOf<Pipeline>(),
        r => r.Number, IndexKeyCodecs.Int32, unique: true);

    public static readonly EntityIndex<Run, RunStatus> Active = new(
        "active", r => r.Status, IndexKeyCodecs.Enum<RunStatus>(), includeWhen: r => r.IsActive);

    public static readonly OrderedView<Run, DateTimeOffset> ByCreated = new(
        "by_created", r => r.CreatedAt, IndexKeyCodecs.DateTimeOffset);

    public static readonly EntitySchema<Run, Id<Run>> Schema = new(
        "runs", AppJson.Default.Run, IndexKeyCodecs.IdOf<Run>(), ByPipelineNumber, Active, ByCreated);
}

var runs = await provider.OpenAsync(Runs.Schema);                       // migrates the table first
var latest = await runs.FirstAsync(Runs.ByPipelineNumber.Equal(pipelineId).Descending());
var page = await runs.QueryAsync(Runs.ByPipelineNumber.Equal(pipelineId).Descending(), new(0, 50));
var done = await runs.MutateAsync(id, r => r with { Status = RunStatus.Succeeded });
var gone = await runs.DeleteWhereAsync(Runs.ByCreated.Query().Below(now.AddDays(-90)));
```

A throwaway project compiled this sample against the interface to check the shape. That includes the
conditional mutation `r => r.IsActive ? r with { … } : new ResultProblem("…")`.

## 3. Member by member

**`ValueTask` everywhere.** The in-memory backend, and a tiered store serving from its in-memory tier, finish
synchronously, and `ValueTask` makes those calls allocation-free. On .NET 11 runtime async also removes most of
the state-machine cost for the database backends, and the signatures don't change.

**`where T : class`.** Entities are records. `T?` then means "absent" without wrapping the result in `Result<T>`
or a `(bool, T)` tuple. The synchronous `IEntityStore` keeps allowing structs for Olve.Trains.

**`GetAsync` → `T?`.** Absence is ordinary on a read, so it isn't a failure. `GetManyAsync` reads a set in one
round trip and leaves out the ids it doesn't find.

**`AddAsync` and `SetAsync` return `Result`.** #95 had `Task SetAsync`. Unique indexes are now part of the
interface, so a write can be refused (`UniqueIndexViolationProblem`), and the caller has to see that. `AddAsync`
brings back the insert-if-absent that #95 dropped. Pipelines' run creation relies on it: with a unique index on
`(PipelineId, Number)`, the in-process `lock (_createGate)` becomes `AddAsync` plus a retry on a unique violation.
That also keeps working the day there are two writers. A `SetAsync` whose JSON is byte-equal to what is stored
is a no-op: no write and no event, the same rule as today's `Set` and `Mutate`.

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
memory. They return counts, not per-entity results, because the match can be unbounded.

**Queries take an `EntityQuery<T>`.** It is a small struct, built only from a declared index, holding the
*encoded* keys and bounds. Backends see `IndexValue`s and never `TKey`, so the query methods aren't generic per
key type. Only `DistinctKeysAsync<TKey>` is generic, because it has to decode keys. A query can only be built from a declared index (its range and direction setters are
internal), so there is no way to build one that no index backs.

**`QueryAsync` returns `Slice<T>`** with `TotalCount`, the repo's existing paging contract, which the HTTP APIs
already return. Section 8 covers what that costs.

**`FirstAsync`.** It covers the top-1 and unique-lookup shapes as one indexed `LIMIT 1`.

**`StreamAsync`.** This is the only full pass, and it is explicit. It is keyset-chunked, so it holds no cursor or
transaction between chunks.

**`Changed`.** Section 7 covers it.

## 4. Indexes: declared, computed in C#, stored as columns

An index is declared once, in the schema, as a name, a version, a selector, a codec, and optionally `unique` and
`includeWhen`:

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
(Int64, Double, String, Guid or Boolean), the types every backend stores natively. Built-ins cover `string`,
`int`, `long`, `double`, `bool`, `Guid`, `DateTimeOffset` (UTC ticks), `Id` and `Id<T>` (GUID), and enums.
Enums are stored **by name**, so renumbering members can't silently corrupt stored keys. `Composite(a, b)`
covers multi-column keys such as `(PipelineId, Status)`. The id itself is encoded through a codec on the
schema, so no reflection is needed anywhere.

**Order is the same on every backend.** Strings compare by code point (SQLite `BINARY`, PostgreSQL
`COLLATE "C"`, MongoDB's simple collation), numbers numerically and booleans false-first. GUID order differs
between backends, so GUIDs are for keys, not for sorting. Ties are broken by the encoded id, so paging is
stable on every backend, though the order of tied rows differs between backends.

**Partial indexes** (`includeWhen`) are how a store keeps "the open ones" cheap without holding them in memory:
an index of active attempts holds only active attempts. They map to SQLite and PostgreSQL partial indexes
(`WHERE ix_active_k0 IS NOT NULL`) and to MongoDB `partialFilterExpression`. A nullable sort key such as
`RetryAt` is handled the same way: `includeWhen: p => p.RetryAt is not null`.

### How each backend answers each query

Table `runs`: `id`, `version`, `data`, plus `ix_<index>_k<n>` for key columns and `ix_<index>_s<n>` for sort
columns.

| Query | SQLite | PostgreSQL | MongoDB | In-memory |
|---|---|---|---|---|
| `Equal(k)` | `WHERE ix_a_k0 = ? ORDER BY id` on index `(ix_a_k0, id)` | same, B-tree | `find({ "ix.a.k": k }).sort({ _id: 1 })` on index `{ "ix.a.k": 1, _id: 1 }` | `Dictionary<IndexKey, SortedSet<id>>` |
| `In(a, b)` | `WHERE ix_a_k0 IN (?, ?)` | `= ANY($1)` | `$in` | union of the sets |
| `OrderedIndex.Equal(k).AtMost(s).Descending()` | `WHERE k0 = ? AND s0 <= ? ORDER BY s0 DESC, id DESC` on `(k0, s0, id)` | same | `find({ k, s: { $lte } }).sort({ s: -1, _id: -1 })` | per-key sorted structure |
| `FirstAsync` | the query + `LIMIT 1` | `LIMIT 1` | `limit(1)` | first element |
| `CountAsync` | `SELECT count(*)` over the index (covering) | same, index-only scan when the visibility map allows | `countDocuments` with the index | set count |
| `QueryAsync(page)` | `LIMIT ? OFFSET ?` + count | same | `skip/limit` + count | slice |
| `StreamAsync` | keyset chunks: `WHERE (s0, id) > (?, ?) ORDER BY s0, id LIMIT 500` | same, row comparison | `$or` on `(s, _id)` after the last pair | snapshot enumeration |
| `DistinctKeysAsync` | `SELECT DISTINCT k0` (index scan) | `DISTINCT` (or a recursive skip-scan for many rows per key) | `distinct` | the dictionary's keys |
| unique | `CREATE UNIQUE INDEX` | `UNIQUE` index | `unique: true` | checked under the write lock |

## 5. Storage layout per backend

- **SQLite** (`Microsoft.Data.Sqlite`, raw ADO.NET):
  - The table is `<name>[__<segment>]` with `id BLOB/TEXT PRIMARY KEY, version INTEGER NOT NULL, data BLOB NOT
    NULL`, plus the index columns. It is an ordinary rowid table, not `WITHOUT ROWID`, because rows carry large
    JSON and the spike measured `WITHOUT ROWID` several times slower for those reads (3-19x).
  - `data` holds UTF-8 JSON. SQLite's binary JSONB is an option if #96 needs `json_*` functions.
  - WAL mode with `synchronous=NORMAL`.
  - One write connection guarded by a `SemaphoreSlim` (SQLite has a single writer anyway) and a small pool of
    read connections.
  - A `__olve_store_meta` table records each store's indexes and versions.
- **PostgreSQL** (Npgsql through `NpgsqlSlimDataSourceBuilder`, which is AOT-capable): the same table shape with
  `id uuid/text`, `version bigint` and `data jsonb`. `jsonb` costs a parse on write but makes the data queryable
  for #96 and by hand. Plain `json` or `bytea` would be cheaper if #96 doesn't need it (open question). Index
  columns are typed and carry `COLLATE "C"` for strings. Writes use `INSERT … ON CONFLICT … RETURNING` and
  `unnest()` arrays for batches.
- **MongoDB** (MongoDB.Driver): one collection per store and segment. Documents are
  `{ _id, v, ix: { <index>: { k: […], s: […] } }, d: <entity> }`. Section 10 covers how `d` is written.
- **In-memory**: a new class, not today's `EntityStore`, because it must honour the same contract: versions,
  unique indexes and `Slice` order.
  - Entities are kept as **objects**, not JSON, so reads allocate nothing. The JSON contract still runs in the
    contract tests, but not on the hot path (open question: serialize-on-write for parity?).
  - Index structures are maintained under one write lock per store. The lock covers only the
    compare-and-write, never the `MutateAsync` delegate (section 6).
  - Reads are lock-free over immutable snapshots, in line with #86.

## 6. Writes, optimistic concurrency, batches

Every row has a `version` (int64, 1 on insert, +1 per committed change).

- **On every backend, in-memory included,** the store reads, runs the delegate outside any store lock or
  transaction, and then makes a conditional write. The delegate can therefore run more than once on every
  backend, and a slow delegate never blocks other writers.
- **`MutateAsync` on a database:**
  1. Read `(data, version)`.
  2. Deserialize and run the delegate.
  3. If the result is a failure, return it. If it is equal (JSON bytes), return without writing.
  4. Otherwise run `UPDATE … SET data = ?, version = version + 1, ix_… = ? WHERE id = ? AND version = ?`.
  5. If zero rows changed, re-read and retry, up to a per-store budget (default 10, as today), then return
     `ConcurrencyConflictProblem`.

  That is one read and one write round trip, with no transaction held across the delegate. In MongoDB it is
  `findOneAndUpdate`/`updateOne` filtered on `{ _id, v }`. SQLite has a single writer, so conflicts there only
  come from interleaving between the read and the write. The loop is the same.
- **`SetAsync`** needs `Before` for the change event and for the no-op check. SQLite runs a read and an upsert
  in one write transaction. PostgreSQL uses a CTE that selects the old row and upserts, in one statement.
  MongoDB uses `findOneAndReplace` with `upsert` and `ReturnDocument.Before`.
- **Batches** take two round trips whatever the count:
  1. One read: `WHERE id IN (…)`, or the index query, chunked.
  2. One batched write, checked per row: SQLite runs prepared statements in one transaction, PostgreSQL uses
     `unnest`, MongoDB uses `bulkWrite` with `ordered: false`.
  3. Rows with a version conflict are re-read and retried on their own. One row's conflict or unique violation
     never fails the others.
  Concurrent single calls are never batched implicitly.
- **Unique violations** come back from the database's constraint, mapped to `UniqueIndexViolationProblem` with
  the index name. That makes the constraint authoritative, with no check-then-write race.

## 7. Change events

`Changed` is the repo's existing synchronous `Event<T>`. It fires once per write call, with an
`IReadOnlyList<EntityChange<T, TId>>` of `(Kind, Id, Before, After, Version)`.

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
- **Ordering:** calls from different threads can deliver out of order. `Version` gives a total order per entity,
  so a consumer keeps the highest version per id. It restarts after a delete and re-add.
  A store-wide sequence (a change-feed cursor, "changes since N") would be stronger, but it costs a hot counter on
  MongoDB. It is an open question.
- **In-process only.** Cross-process change events (Postgres `LISTEN/NOTIFY`, Mongo change streams) are out of
  scope, as #95 says. Pipelines runs one replica.

## 8. Paging and streaming

- `QueryAsync` returns `Slice<T>` with `TotalCount`, so each page costs two indexed reads: the page and a count.
  - The count reads only the index. At Pipelines' scale (thousands of runs per pipeline) both reads take well
    under a millisecond.
  - Deep offsets get slower on every database backend, because the skipped rows are still walked.
  - `Slice` is the right fit for UI lists.
- `StreamAsync` is for bulk work. It runs keyset chunks of about 500 rows ("after `(sort, id)`"), so every chunk
  is an index seek. It holds no snapshot. An entity written during the pass may or may not appear, but none
  appears twice, and none that was present throughout is missed.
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
  - **In-memory and SQLite:** AOT-safe. `Microsoft.Data.Sqlite` works under Native AOT.
  - **PostgreSQL:** AOT-safe through `NpgsqlSlimDataSourceBuilder`.
  - **MongoDB:** outside the AOT guarantee. MongoDB.Driver is not trim- or AOT-annotated. CSHARP-4840, the
    tracking ticket for trimming support, is open, and the older AOT ticket CSHARP-4201 was closed Won't Fix.
    The Mongo backend would avoid the reflection serializer by building documents itself: `d` written either as
    a `RawBsonDocument` converted from the System.Text.Json output (queryable by hand, extra conversion cost) or
    as BinData of the UTF-8 JSON (fastest, opaque). Even so, the driver itself carries AOT warnings, so the Mongo
    backend is documented as JIT-only until the driver supports AOT. Pipelines, the AOT consumer, uses SQLite.
- `IsAotCompatible` stays on for `Olve.Utilities`, and the interface files build clean under it.

## 11. Schema and index migration

`OpenAsync` brings storage in line with the schema before returning. It uses the meta table of
`(store, segment, index, version, columns)`:

- **A new store:** `CREATE TABLE`, the index columns and the database indexes.
- **A new index, or an index whose `Version` rose:**
  1. Add the columns (nullable).
  2. **Backfill** by streaming the rows in keyset chunks of about 1000, computing entries with the selector and
     writing the columns, one transaction per chunk.
  3. Create the database index (`CONCURRENTLY` on PostgreSQL), then record the version.
  Writes during the backfill already fill the new columns. The store is usable once the backfill finishes, so
  startup waits for it. For Pipelines-sized tables that takes seconds.
- **A removed index:** drop the database index and the columns.
- **A changed codec** (column kinds) is treated as a version change.
- **Selectors can't be compared between runs.** A selector that changes meaning without a version bump leaves
  stale columns, and nothing can detect that automatically. The rule is "raise `Version`". A
  `VerifyIndexAsync(index, sample)` helper that recomputes a sample and reports mismatches could catch mistakes
  in tests (open question).
- **Changes to the entity's JSON** (a new property, a renamed one) are the JSON contract's business:
  tolerant reading, defaults. They are not store migrations.

## 12. Performance expectations

- **No hidden full scans.** Every query method is an index seek or range. The only scan is
  `StreamAsync(EntityQuery<T>.All)`, and it is visible in code review.
- **Memory.** A database store holds no entities between calls. Memory scales with the page or chunk size, not
  the table. This is the property Pipelines needs.
- **Round trips.** A single read or write takes one (`SetAsync` on SQLite takes one transaction with two
  statements). A batch takes two whatever its size, plus one per conflicted row.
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
- the no-op rule: an equal value writes nothing and fires nothing
- optimistic concurrency: two mutators racing on one id both commit, with the delegate re-run. The delegate
  itself is where the two interleave: it waits on a signal while the other writer commits. That needs no sleeps,
  no test-only members and no `InternalsVisibleTo`.
- the retry budget is exhausted into `ConcurrencyConflictProblem`
- a declined mutation writes nothing
- batches equal N single calls, row by row, and one row's conflict or unique violation does not fail the others
- unique indexes are enforced on add, set and mutate, including two concurrent adds
- every query shape from section 1 (equality, `In`, ordered with ranges and direction, `First`, counts,
  distinct keys, partial indexes), checked against a model, i.e. the same query computed with LINQ over the
  inserted entities. Table-driven rows per shape.
- paging is stable under ties, and `StreamAsync` neither duplicates nor misses rows while writes happen during
  the pass
- events fire after commit, once per call, with the right `Before`/`After`/`Version`, and never for a no-op or a
  failure
- migration: add an index to a populated store and reopen (backfilled), raise a version (recomputed), remove an
  index (dropped)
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
| **1. In-memory** | the interface (`Olve.Utilities`, `Stores.Async`); `InMemoryEntityStoreProvider`; the abstract contract suite as a test library; README section and snippets; DocFX; skill update; release | the suite runs against in-memory in normal CI (Ubuntu + Windows). The suite is written whole here, every section of §13, with migration and restart tests marked as not applicable to in-memory |
| **2. SQLite** | a new package `Olve.Utilities.Stores.Sqlite` (Microsoft.Data.Sqlite, AOT-checked by an AOT smoke project like `Olve.TypeSpec.AotSmoke`); migrations; BenchmarkDotNet suite (single ops, batches, queries, backfill; computed columns vs generated columns confirmed in C#); docs; release. Pipelines can adopt it here | the suite runs against SQLite in normal CI, all tests including migration and restart; temp files per test class |
| **3. MongoDB** | `Olve.Utilities.Stores.MongoDb` (documented as JIT-only); the first `.pipelines/` for Olve.Utilities with the test-database chart (MongoDB) and the CI step; docs; release | the suite runs against MongoDB in the pipeline's CI step against the shared pool; in-memory and SQLite stay where they are, so no test runs twice |
| **4. PostgreSQL** | `Olve.Utilities.Stores.PostgreSql` (Npgsql slim data source, AOT-checked); PostgreSQL added to the chart; docs; release | the suite runs against PostgreSQL in the same CI step |

Multi-targeting `net10.0;net11.0` belongs in stage 1 or 2, whichever comes first after Oliver agrees. The .NET 11
SDK (11.0.101) is on this machine. Runtime async is a .NET 11 runtime feature turned on per target, and the
`ValueTask` signatures don't change for it. This PR changes no target frameworks.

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
  - Batches return per-entity results in input order.
- **#96 (v2)** adds database-side updates, transactions and named operations on top. Two notes for it:
  - Index columns computed in C# mean declarative updates must either leave indexed fields alone or have the
    backend recompute those columns.
  - `jsonb` (Postgres) and JSONB (SQLite) keep database-side updates possible.
- **#95's comment said "ARM first".** This proposal is shaped by Pipelines, the consumer with the out-of-memory
  problem, as the task asked. Whether ARM still goes first is Oliver's call.

## 16. Open questions for Oliver

1. **Index columns computed in C# instead of `json_extract` generated columns.** Is this the right default? It
   is AOT-safe, can't drift and works the same on all four backends. The cost is a backfill when an index is
   added, and #96's database-side updates must recompute indexed columns.
2. **Segmentation.** Segments are chosen when the store is opened (one table or collection per segment), with
   no segment parameter on any method. Is that enough for v1? Hot vs finished history is left to Pipelines'
   tiered store.
3. **Events.** One `Changed` event carrying a batch, on the repo's synchronous `Event<T>`, ordered per entity by
   `Version`. Or do you want a store-wide sequence number ("changes since N") for SSE resume and catching up the
   tiered store? It is cheap on SQLite and PostgreSQL and costs a hot counter document on MongoDB.
4. **Paging.** Keep `Slice<T>` with `TotalCount`, which costs a count per page, for `QueryAsync`, and add a
   keyset "load more" cursor later only if needed?
5. **Exposing versions.** Should callers see an entity's version, through `GetVersionedAsync` and
   `ReplaceAsync(entity, expectedVersion)`, for HTTP ETags and `If-Match`? Left out to keep the interface small.
6. **The in-memory backend.** Should it store objects (zero-copy reads), as proposed, or serialize on write so
   it behaves exactly like the databases (catching mutable entities and JSON-contract bugs, at an allocation
   cost)?
7. **MongoDB document shape.** BinData JSON (fast, opaque) or real BSON converted from System.Text.Json output
   (queryable in tools, slower). Is it acceptable that the Mongo backend stays JIT-only while the driver lacks
   AOT support?
8. **PostgreSQL `data` column.** `jsonb` (queryable, needed for #96) or `bytea`/`json` (cheaper writes)?
9. **Where it lives.** The interface goes in `Olve.Utilities` (`Olve.Utilities.Stores.Async`), and backends in
   separate `Olve.Utilities.Stores.*` packages. Should the interface instead move to its own package?
10. **Proving ground.** #95's comment said ARM first, then Pipelines. Is Pipelines now first?
