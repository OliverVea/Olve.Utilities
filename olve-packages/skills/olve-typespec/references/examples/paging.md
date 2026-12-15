# Paging

Generated from `src/typespec-csharp/test/fixtures/widgets.tsp` by the emitter's tests; do not edit.

`@paged` (from `import "@olivervea/typespec-csharp"`, `using Olve.CSharp;`) pages a list operation by offset and limit. It adds the optional query parameters `offset` (default 0) and `limit` (default `defaultLimit`, at most `maxLimit`; library defaults 20 and 500), and the operation returns `Slice<T>` (or a union holding it), whose items have an `id` unless it sets `noId: true`. On the wire a slice is `{ items, offset, limit, totalCount }`; OpenAPI names it `<T>Slice`. The request carries an `OffsetPagination Pagination`, already checked: a negative offset or a limit outside 1..maxLimit is a 400 from the app's `IApiErrorWriter` that names the allowed range (each problem an Olve.TypeSpec `ParameterProblem` whose `Parameter`, `offset` or `limit`, the writer can give as the field), and the handler doesn't run. `Slice<T>` is Olve.Utilities' own, so the handler orders its items and calls `.Paginate(request.Pagination)` (an `IQueryable` is paged by its provider); the slice converts implicitly to `Ok`. **Order by a field that never changes and break ties by id**, or pages skip and repeat items as the list changes. The app references Olve.Utilities.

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
        [FromQuery(Name = "offset")] int? offset,
        [FromQuery(Name = "limit")] int? limit,
        CancellationToken ct) =>
    {
        var pagination = new Olve.Utilities.Paginations.OffsetPagination(offset ?? 0, limit ?? 2);
        if (OffsetPaging.Invalid(pagination.Offset, pagination.Limit, 5, errors, FixtureOperations.WidgetPagesList) is { } invalid)
        {
            return invalid;
        }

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