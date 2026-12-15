# Paging

Generated from `src/typespec-csharp/test/fixtures/widgets.tsp` by the emitter's tests; do not edit.

`@paged` (from `import "@olivervea/typespec-csharp"`, `using Olve.CSharp;`) pages a list operation by offset and limit. It adds the optional query parameters `offset` (default 0) and `limit` (default `defaultLimit`, at most `maxLimit`; library defaults 20 and 500), and the operation returns `Slice<T>` (or a union holding it), whose items have an `id` unless it sets `noId: true`. On the wire a slice is `{ items, offset, limit, totalCount }`; OpenAPI names it `<T>Slice` and marks the operation `x-olve-paged: { defaultLimit, maxLimit }`. The generated endpoint binds `offset` and `limit` itself, and the request carries an `OffsetPagination Pagination`, already checked: a negative offset, a limit outside 1..maxLimit, or a value that isn't one whole number (`abc`, `1.5`, an overflow, the parameter given twice) is a 400 from the app's `IApiErrorWriter` that names the allowed range (each problem an Olve.TypeSpec `ParameterProblem` whose `Parameter`, `offset` or `limit`, the writer can give as the field), the same under Native AOT, and the handler doesn't run. The limits are on the operation (`FixtureOperations.WidgetPagesList.Paging`, a `PagingOptions(DefaultLimit, MaxLimit)`) for an app that needs them. `Slice<T>` is Olve.Utilities' own, so the handler orders its items and calls `.Paginate(request.Pagination)` (an `IQueryable` is paged by its provider), then `.Map(...)` to turn domain records into contract items; the slice converts implicitly to `Ok`. **Order by a field that never changes and break ties by id**, or pages skip and repeat items as the list changes. The app references Olve.Utilities.

## Contract

```typespec
@route("/widget-pages")
interface WidgetPages {
  /** Pages through the widgets, oldest first; `color` filters them. */
  @paged(#{ defaultLimit: 2, maxLimit: 5 })
  @get
  list(@query color?: Color): Slice<Widget> | BadRequest;
}
```

## Generated

```csharp
/// <summary>Input of <c>WidgetPages_list</c> (GET /api/widget-pages).</summary>
public sealed record WidgetPagesListRequest(Color? Color, Olve.Utilities.Paginations.OffsetPagination Pagination);

/// <summary>The responses <c>WidgetPages_list</c> declares; its handler returns one.</summary>
public abstract record WidgetPagesListResponse : IOperationResponse
{
    private WidgetPagesListResponse()
    {
    }

    /// <inheritdoc />
    public abstract int Status { get; }

    /// <inheritdoc />
    public abstract IResult ToHttpResult();

    /// <summary>200.</summary>
    public sealed record Ok(Olve.Utilities.Paginations.Slice<Widget> Body) : WidgetPagesListResponse
    {
        /// <inheritdoc />
        public override int Status => 200;

        /// <inheritdoc />
        public override IResult ToHttpResult() => new JsonResponse<Olve.Utilities.Paginations.Slice<Widget>>(Body, 200);
    }

    /// <summary>400.</summary>
    public sealed record BadRequest(FixtureErrorEnvelope Body) : WidgetPagesListResponse
    {
        /// <inheritdoc />
        public override int Status => 400;

        /// <inheritdoc />
        public override IResult ToHttpResult() => new JsonResponse<FixtureErrorEnvelope>(Body, 400);
    }

    public static implicit operator WidgetPagesListResponse(Olve.Utilities.Paginations.Slice<Widget> body) => new Ok(body);
}
```

```csharp
WidgetPagesList = app.MapGet("/api/widget-pages", async (
        [FromServices] IWidgetPagesListHandler handler,
        [FromServices] IApiErrorWriter errors,
        [FromQuery(Name = "color")] string? color,
        [FromQuery(Name = "offset")] string[]? offset,
        [FromQuery(Name = "limit")] string[]? limit,
        CancellationToken ct) =>
    {
        if (OffsetPaging.Bind(offset, limit, FixtureOperations.WidgetPagesList, errors, out var boundOffset, out var boundLimit) is { } invalid)
        {
            return invalid;
        }

        var pagination = new Olve.Utilities.Paginations.OffsetPagination(boundOffset, boundLimit);
        return (await handler.HandleAsync(new WidgetPagesListRequest(color is null ? null : FixtureParameters.ParseColor(color, "color"), pagination), ct)).ToHttpResult();
    })
    .WithName("WidgetPages_list")
    .WithMetadata(FixtureOperations.WidgetPagesList)
    .Produces<Olve.Utilities.Paginations.Slice<Widget>>(200)
    .Produces<FixtureErrorEnvelope>(400),
```

## Hand-written handler

```csharp
[OperationHandler]
internal sealed class ListWidgetPages : IWidgetPagesListHandler
{
    // Ordered by a field that never changes, ties broken by id, so pages neither skip nor repeat items as the
    // list grows. Paginate counts the matches and takes the requested slice (an IQueryable is paged by its provider).
    public Task<WidgetPagesListResponse> HandleAsync(WidgetPagesListRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<WidgetPagesListResponse>(PagedWidgets
            .Where(w => request.Color is null || w.Color == request.Color)
            .OrderBy(w => w.CreatedAt)
            .ThenBy(w => w.Id)
            .Paginate(request.Pagination));
}
```

## Reading every page from TypeScript

`pageAll` (`@olivervea/typespec-csharp/paging`, typed) reads a paged list page after page, for a Hey API client or any other: an async iterator from offset 0 until a page is empty or the offset reaches `totalCount`, dropping an item whose `id` it has already yielded (items shift between pages when the list changes while it is read). `fetchPage` answers the slice or a Hey API result `{ data, error }` (an `error` is thrown); options `limit` (page size) and `key` (identity for `noId` items).

```ts
import { pageAll } from "@olivervea/typespec-csharp/paging";
import { widgetPagesList } from "./client/sdk.gen"; // Hey API

for await (const widget of pageAll((page) => widgetPagesList({ query: { ...page, color: "red" } }))) {
  console.log(widget.id);
}
```

## Lists are paged by default

The `olve` lint ruleset (`linter: extends: ["@olivervea/typespec-csharp/olve"]` in `tspconfig.yaml`) warns on a GET operation whose success body is an array, or a model with a property holding a bare array of models with an `id`, unless it is `@paged` or says why not with `@unpaged("<reason>")` (`paged-lists`). An empty reason, or `@paged` with `@unpaged`, is an error.

```tsp
@unpaged("At most one per pipeline stage.")
@get @route("stages") op stages(): Stage[];
```