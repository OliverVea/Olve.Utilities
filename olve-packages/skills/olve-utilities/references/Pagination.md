# Pagination

API docs: [https://olivervea.github.io/Olve.Utilities/api/Olve.Utilities.Paginations.html](https://olivervea.github.io/Olve.Utilities/api/Olve.Utilities.Paginations.html)

Source: `src/Olve.Utilities/Paginations/` (namespace `Olve.Utilities.Paginations`, plural)

A request is an `OffsetPagination(Offset, Limit)`; the answer is a `Slice<T>`. The offset need not be a multiple of the limit. Page-number pagination (`Pagination`, `Page<T>`) was removed in 1.0.0: a page is a UI notion, computed by the client from an offset and a limit.

**Bounds are always explicit.** There are no library defaults or maximums: callers pass them to `Validate(max)` or `Clamp(default, max)`. `Paginate(...)` throws `ArgumentOutOfRangeException` on a negative offset or a limit of zero or less, so always `Clamp` (lenient) or `Validate` (strict) request input first.

## OffsetPagination

```csharp
public readonly record struct OffsetPagination(int Offset, int Limit)
{
    public Result Validate(int maxLimit);                            // Offset >= 0, 1 <= Limit <= maxLimit
    public OffsetPagination Clamp(int defaultLimit, int maxLimit);   // Offset < 0 -> 0, Limit <= 0 -> default, > max -> max
}
```

## Slice\<T\>

```csharp
public sealed record Slice<T>(IReadOnlyList<T> Items, int Offset, int Limit, int TotalCount)
{
    public bool HasMore { get; }                 // Offset + Limit < TotalCount
    public OffsetPagination? Next { get; }       // request for the next slice, or null at the end
    public Slice<TResult> Map<TResult>(Func<T, TResult> selector);  // maps the items; keeps Offset, Limit, TotalCount
}
```

`Map` turns a slice of domain records into a slice of contract items without rebuilding it by hand: `records.OrderBy(r => r.At).ThenBy(r => r.Id).Paginate(request).Map(ToContract)`. Page first, then map, so only the page's items are mapped.

JSON (web defaults): `{ "items": [...], "offset": 0, "limit": 20, "totalCount": 57 }`. `HasMore` and `Next` are `[JsonIgnore]`: they follow from the four. This is the wire shape of a TypeSpec `@paged` operation's `Slice<T>` (see the olve-typespec skill).

## PaginationExtensions

```csharp
public static class PaginationExtensions
{
    public static Slice<T> Paginate<T>(this IEnumerable<T> source, OffsetPagination pagination);
    public static Slice<T> Paginate<T>(this IQueryable<T> source, OffsetPagination pagination);
}
```

- `IEnumerable<T>`: enumerated once; materialized to a list unless it already is an `IReadOnlyList<T>`.
- `IQueryable<T>`: `Count()`, `Skip`, `Take` are composed onto the query (EF translates them). The query executes twice: once to count, once to fetch.

## Examples

Lenient: clamp whatever the client sent.

```csharp
var request = new OffsetPagination(Offset: 1, Limit: 2).Clamp(defaultLimit: 20, maxLimit: 100);

Slice<string> slice = users.Paginate(request);
// slice.Items == ["bob", "charlie"], slice.HasMore == true
// slice.Next == OffsetPagination { Offset = 3, Limit = 2 }
```

Strict: reject invalid input as a `Result`.

```csharp
Result<Slice<User>> GetUsers(OffsetPagination pagination)
{
    if (pagination.Validate(maxLimit: 100).TryPickProblems(out var problems))
    {
        return problems;
    }

    return db.Users.OrderBy(u => u.Name).Paginate(pagination);
}
```
