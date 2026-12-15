# Olve.Utilities

[![NuGet](https://img.shields.io/nuget/v/Olve.Utilities?logo=nuget)](https://www.nuget.org/packages/Olve.Utilities)
[![Docs](https://img.shields.io/badge/docs-API%20Reference-blue)](https://olivervea.github.io/Olve.Utilities/api/Olve.Utilities.html)

`Olve.Utilities` is a meta-package bundling typed IDs, specialized collections, datetime formatting, pagination, graph utilities, and more for .NET projects.

---

## Installation

```bash
dotnet add package Olve.Utilities
```

---

## Included Sub-packages

Installing `Olve.Utilities` also brings in:

| Package | Description |
| --- | --- |
| [`Olve.Results`](https://www.nuget.org/packages/Olve.Results) | Lightweight functional result types for non-throwing error handling |
| [`Olve.Paths`](https://www.nuget.org/packages/Olve.Paths) | Cross-platform path manipulation (Unix and Windows) |
| [`Olve.Validation`](https://www.nuget.org/packages/Olve.Validation) | Fluent validation helpers |

---

## Overview

| Category | Key Types | Description |
| --- | --- | --- |
| **IDs** | `Id`, `Id<T>`, `UnionId<T1, T2>` | GUID-backed typed identifiers with deterministic generation (UUIDv5) |
| **Collections** | `BidirectionalDictionary<T1, T2>`, `FixedSizeQueue<T>`, `OneToManyLookup<TLeft, TRight>`, `ManyToManyLookup<TLeft, TRight>` | Specialized collection types with `TryGet` pattern lookups |
| **DateTime** | `DateTimeFormatter` | Human-readable relative time formatting |
| **Pagination** | `OffsetPagination`, `Slice<T>` | Offset/limit pagination with a result wrapper (`Pagination` and `Page<T>` are obsolete) |
| **Stores** | `EntityStore<T>`, `EntityStoreIndex<T, TKey>`, `EntityStoreUniqueIndex<T, TKey>`, `EntityStoreOrderedView<T, TId>`, `EntityStoreColumns<T, TId>`, `Event<T>`, `Event` | Concurrent, observable in-memory entity store with secondary indexes, ordered views and dense columns |
| **Graphs** | `DirectedGraph`, `Node`, `DirectedEdge` | ID-based directed graph with node/edge management |
| **Builders** | `IBuilder<T>`, `BuilderExtensions` | Builder pattern interface with validation integration |
| **Sentinel types** | `NotFound`, `Success`, `AlreadyExists`, `Waiting`, `Skipped`, `Yes`, `Any` | Zero-size marker types for use with `OneOf<T>` discriminated unions |
| **Startup** | `IAsyncOnStartup` | Priority-based async startup task interface with DI integration |
| **Extensions** | `DictionaryExtensions`, `EnumerableExtensions`, `OneOfTryGetExtensions` | Collection, enumerable, and `OneOf` helper extensions |

---

## Usage Examples

### Typed IDs

`Id<T>` provides compile-time safety so you can't accidentally pass a user ID where an order ID is expected. `Id.FromName()` generates deterministic UUIDv5 identifiers from strings.

```cs
// ../../tests/Olve.Utilities.Tests/ReadmeDemo.cs#L20-L28

// Create a random typed ID
var userId = Id.New<User>();

// Deterministic ID from a name (UUIDv5)
var aliceId = Id.FromName<User>("alice");
var aliceId2 = Id.FromName<User>("alice"); // same as aliceId

// Parse from string
Id.TryParse<User>(userId.Value.ToString(), out var parsed); // parsed == userId
```

---

### BidirectionalDictionary

`BidirectionalDictionary<T1, T2>` maintains two-way lookups. Both directions use the `TryGet` pattern.

```cs
// ../../tests/Olve.Utilities.Tests/ReadmeDemo.cs#L37-L44

var dict = new BidirectionalDictionary<string, int>();

dict.Set("alice", 1);
dict.Set("bob", 2);

// Look up in both directions
dict.TryGet("alice", out var id);    // 1
dict.TryGet(2, out var name);        // "bob"
```

---

### OneToManyLookup

`OneToManyLookup<TLeft, TRight>` maps one key to many values. Reverse lookup returns the single owner of a value.

```cs
// ../../tests/Olve.Utilities.Tests/ReadmeDemo.cs#L53-L64

var lookup = new OneToManyLookup<string, int>();

// A parent maps to many children
lookup.Set("alice", 1, true);
lookup.Set("alice", 2, true);
lookup.Set("bob", 3, true);

// Get all values for a key
lookup.TryGet("alice", out var aliceValues); // { 1, 2 }

// Reverse lookup: which key owns this value?
lookup.TryGet(1, out var owner); // "alice"
```

---

### ManyToManyLookup

`ManyToManyLookup<TLeft, TRight>` maintains a bidirectional many-to-many relationship. Both directions use the `TryGet` pattern.

```cs
// ../../tests/Olve.Utilities.Tests/ReadmeDemo.cs#L73-L83

var enrollment = new ManyToManyLookup<string, int>();

enrollment.Set("alice", 101, true);
enrollment.Set("alice", 102, true);
enrollment.Set("bob", 101, true);

// Get all course IDs for a student
enrollment.TryGet("alice", out var aliceCourses); // { 101, 102 }

// Get all students in a course
enrollment.TryGet(101, out var mathStudents); // { "alice", "bob" }
```

---

### FixedSizeQueue

`FixedSizeQueue<T>` automatically manages items when the maximum size is exceeded. Configure the behavior with `FullQueueBehavior`: `DropOldest` (default), `DropNewest`, or `Throw`.

```cs
// ../../tests/Olve.Utilities.Tests/ReadmeDemo.cs#L92-L113

var queue = new FixedSizeQueue<string>(maxSize: 3);

queue.Enqueue("a");
queue.Enqueue("b");
queue.Enqueue("c");
queue.Enqueue("d"); // "a" is dropped, queue is now { "b", "c", "d" }

queue.TryDequeue(out var first); // "b"

// configure back-pressure behavior
var strict = new FixedSizeQueue<string>(maxSize: 2, FullQueueBehavior.Throw);
strict.Enqueue("x");
strict.Enqueue("y");
// strict.Enqueue("z"); // throws InvalidOperationException

var dropping = new FixedSizeQueue<string>(maxSize: 2, FullQueueBehavior.DropNewest);
dropping.Enqueue("x");
dropping.Enqueue("y");
var accepted = dropping.Enqueue("z"); // false — "z" is rejected

// TryEnqueue fails when full, regardless of policy
var tried = strict.TryEnqueue("z"); // false — queue is at capacity
```

---

### DateTime formatting

`DateTimeFormatter.FormatTimeAgo()` produces human-readable relative time strings like "2 days ago" or "just now".

```cs
// ../../tests/Olve.Utilities.Tests/ReadmeDemo.cs#L124-L127

var now = new DateTimeOffset(2025, 6, 15, 12, 0, 0, TimeSpan.Zero);
var then = new DateTimeOffset(2025, 6, 13, 12, 0, 0, TimeSpan.Zero);

var text = DateTimeFormatter.FormatTimeAgo(now, then); // "2 days ago"
```

---

### Pagination

`OffsetPagination` addresses a list by offset and limit; `Slice<T>` wraps the items with the total count and navigation metadata. `Validate(max)` returns a `Result`, `Clamp(default, max)` fixes up out-of-range values (the bounds are always passed explicitly), and `.Paginate(...)` works on `IEnumerable<T>` and `IQueryable<T>`. A `Slice<T>` serializes as `{ items, offset, limit, totalCount }`.

```cs
// ../../tests/Olve.Utilities.Tests/ReadmeDemo.cs#L177-L184

var users = new[] { "alice", "bob", "charlie", "dave", "eve" };

// e.g. bound from a request body like { "offset": 1, "limit": 2 }
var request = new OffsetPagination(Offset: 1, Limit: 2).Clamp(defaultLimit: 20, maxLimit: 100);

var slice = users.Paginate(request);
// slice.Items == ["bob", "charlie"], slice.TotalCount == 5
// slice.HasMore == true, slice.Next == OffsetPagination { Offset = 3, Limit = 2 }
```

`Map` turns a slice's items into another type and keeps its position, e.g. domain records into the items a contract answers:

```cs
// ../../tests/Olve.Utilities.Tests/ReadmeDemo.cs#L228-L232

UserRecord[] records = [new("alice", "a@x"), new("bob", "b@x"), new("charlie", "c@x")];

Slice<UserRecord> page = records.Paginate(new OffsetPagination(Offset: 1, Limit: 1));
Slice<UserDto> dtos = page.Map(r => new UserDto(r.Name));
// dtos.Items == [UserDto { Name = "bob" }], dtos.Offset == 1, dtos.Limit == 1, dtos.TotalCount == 3
```

`Pagination` and `Page<T>` (page number and size) are obsolete: a page is a UI notion, computed by the client from an offset and a limit.

---

### EntityStore

`EntityStore<T>` is a concurrent, observable in-memory store keyed by `Id<T>`. Every change fires `OnAdded`, `OnUpdated` or `OnDeleted` with the committed values (`EntityAdded`, `EntityUpdated` with `Before`/`After`, `EntityDeleted`), which keeps secondary indexes (`CreateIndex`, `CreateUniqueIndex`), ordered views (`CreateOrderedView`) and columns (`CreateColumns`) in sync with any `IEntityStore<T, TId>`.

Entities are immutable values: use records and change them with `with`. Events fire after the write, and events for the same id can arrive out of order across threads, so derived state should re-read the store rather than trust arrival order.

The store doesn't keep indexes and views alive: hold them for as long as you read them. One that becomes unreachable is garbage-collected and stops tracking the store; `Dispose()` stops it immediately.

```cs
// ../../tests/Olve.Utilities.Tests/ReadmeDemo.cs#L196-L214

// record Train(Id<Train> Id, string Line, int Order) : IHasId<Id<Train>>;
EntityStore<Train> trains = [];

// Keep indexes and views as long as you read them, e.g. in a field next to the store
var byLine = trains.CreateIndex(t => t.Line);
var byOrder = trains.CreateOrderedView(Comparer<Train>.Create((a, b) => a.Order.CompareTo(b.Order)));

// Events carry the committed values
trains.OnDeleted.Subscribe(e => Console.WriteLine($"{e.Entity.Line} train removed"));

var express = new Train(Id.New<Train>(), "red", 2);
trains.Set(express);
trains.Set(new Train(Id.New<Train>(), "red", 1));

// Mutate is an atomic read-modify-write; indexes follow key changes
var mutated = trains.Mutate(express.Id, t => t with { Line = "blue", Order = 3 });

var redTrains = byLine.GetForKey("red"); // 1 id
var first = byOrder[0]; // the Order = 1 train
```

Event handlers run synchronously and in isolation: a handler that throws doesn't stop the others and never fails the write that raised the event. The exception goes to `EventDispatch.OnHandlerException` instead, which is `null` (swallow) by default, so route it to your logger at startup:

```cs
EventDispatch.OnHandlerException = ex =>
    logger.LogError(ex, "Unhandled exception in an event handler; other handlers still ran.");
```

---

### DirectedGraph

`DirectedGraph` provides an ID-based directed graph with node and edge management.

```cs
// ../../tests/Olve.Utilities.Tests/ReadmeDemo.cs#L135-L147

var graph = new DirectedGraph();

// Create nodes
var nodeA = graph.CreateNode();
var nodeB = graph.CreateNode();
var nodeC = graph.CreateNode();

// Create edges: A -> B, A -> C
graph.CreateEdge(nodeA, nodeB);
graph.CreateEdge(nodeA, nodeC);

// Query outgoing edges
graph.TryGetOutgoingEdges(nodeA, out var edges); // 2 edges
```

---

### DictionaryExtensions

High-performance `GetOrAdd` and `TryUpdate` extensions using `CollectionsMarshal` for zero-overhead dictionary operations.

```cs
// ../../tests/Olve.Utilities.Tests/ReadmeDemo.cs#L156-L166

var cache = new Dictionary<string, List<int>>();

// GetOrAdd: get existing value or create it
var list = cache.GetOrAdd("scores", () => []);
list.Add(100);

var same = cache.GetOrAdd("scores", () => []); // same reference as list

// TryUpdate: update only if the key exists
var updated = cache.TryUpdate("scores", old => [..old, 200]); // true
var missed = cache.TryUpdate("missing", _ => []); // false
```

---

## Documentation

Full API reference:
[https://olivervea.github.io/Olve.Utilities/api/Olve.Utilities.html](https://olivervea.github.io/Olve.Utilities/api/Olve.Utilities.html)

---

## License

MIT License © [OliverVea](https://github.com/OliverVea)
