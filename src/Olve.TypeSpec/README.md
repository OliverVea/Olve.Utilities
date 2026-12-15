# Olve.TypeSpec

[![NuGet](https://img.shields.io/nuget/v/Olve.TypeSpec?logo=nuget)](https://www.nuget.org/packages/Olve.TypeSpec)
[![Docs](https://img.shields.io/badge/docs-API%20Reference-blue)](https://olivervea.github.io/Olve.Utilities/api/Olve.TypeSpec.html)

The runtime behind [`@olivervea/typespec-csharp`](https://www.npmjs.com/package/@olivervea/typespec-csharp), the TypeSpec emitter that turns an HTTP contract into a C# minimal-API surface: records, one response union per operation, one handler interface per operation, the route map, request validators and the JSON source-gen context. The generated code is compiled into the service; this package holds the hand-written types it relies on.

---

## Installation

```bash
dotnet add package Olve.TypeSpec
npm install --save-dev @olivervea/typespec-csharp @typespec/compiler @typespec/http
```

The package's MSBuild targets compile the contract before the build and compile the C# it emits. Point them at the contract's entry file and at the folder its `tspconfig.yaml` sends `@olivervea/typespec-csharp`'s output to (`emitter-output-dir`):

```xml
<ItemGroup>
  <TypeSpecContract Include="../spec/main.tsp" GeneratedDir="../../artifacts/generated/" />
</ItemGroup>
```

The compile runs `tsp compile` in the contract's folder when a `.tsp`, `tspconfig.yaml`, `package.json` or lockfile changed, and installs its packages first when `node_modules` is missing: with bun when the folder has a `bun.lock`, otherwise npm. `TypeSpecInstallCommand` and `TypeSpecCompileCommand` override the commands. `-p:SkipSpecGen=true` compiles already-emitted files without node, for a Docker stage or a CI step that compiled the contract earlier.

A contract in a subfolder of the one that holds the packages (a second contract next to the service's, in its own project) names that folder as `Root`:

```xml
<TypeSpecContract Include="../spec/device/main.tsp" Root="../spec/" GeneratedDir="../../artifacts/device/" />
```

The install and the compile then run in `Root`, and every `.tsp` under it is an input, so a change to a shared file the contract imports rebuilds it. `tsp` still uses the `tspconfig.yaml` next to the contract. One `TypeSpecContract` per project.

---

## Overview

| Type | Description |
| --- | --- |
| `IOperationHandler<TRequest, TResponse>` | Implements one contract operation; returns a variant of the operation's generated response union, so an undeclared status can't compile. |
| `OperationHandlerAttribute` | Marks a class as an operation's handler: `AddOperationHandlers()` registers exactly the marked classes. |
| `IOperationResponse` | A response variant: its status and how it writes itself. |
| `ApiOperation` | An operation's id and declared statuses; attached to each generated endpoint as metadata. |
| `IApiErrorWriter` | The app's answer to binding and validation failures, in its own error body. One registration per app. |
| `RequestValidation` | Runs the generated request-body validator before the handler. |
| `OffsetPaging` | Binds and checks a `@paged` operation's `offset` and `limit` before the handler (`Bind`); a bad value (out of range, not a whole number, repeated) is the error writer's 400, naming the parameter and the allowed range. |
| `PagingOptions` | A paged operation's `DefaultLimit` and `MaxLimit`, on its `ApiOperation.Paging`, for an app that needs them. |
| `ParameterBindingException` | A parameter the generated code couldn't bind (a string-enum value outside the contract: `'view' must be one of a, b, but was 'c'.`). The middleware hands its `ParameterProblem` to the error writer. |
| `ParameterProblem` | A problem with one request parameter (`Parameter`, its wire name), such as a paged `offset` or `limit` out of range or an unknown string-enum value; an error writer reads it to name the field, or to answer that parameter its own way. |
| `BindingFailureMiddleware` | Answers `BadHttpRequestException` (malformed JSON, an `int` parameter given `abc`, a missing parameter) through the error writer, and a bare 400 the endpoint set without a body (how the request delegate generator reports a bad optional parameter). A `ParameterBindingException` reaches the writer as its `ParameterProblem`; the framework's own failures don't name their parameter. |
| `JsonResponse<T>` | A response variant's JSON body with its status, serialized through the app's `JsonOptions` (no reflection, so it suits Native AOT). |
| `TextResponse`, `StreamResponse` | A `text/*` body written as is; a binary body copied from a `Stream` as it is read, then disposed. |
| `ResponseHeaders` | Sets a variant's declared `@header`s (null = not sent) before its body. |
| `PathParameters` | `CatchAll`: a `{+path}` value, with the `%2F` generated clients send read as `/`; a `.` or `..` segment is a binding failure (400). |
| `IServerSentEvent`, `ServerSentEvent<T>`, `ServerSentEventsResult<T>` | SSE streams of an `@events` union: event name = the variant's `type`. |
| `TypeSpecApiExtensions` | `AddTypeSpecApi` / `UseTypeSpecApi`, called by the generated `Add…Api` / `Use…Api`. |

---

## Usage

The examples below are the conformance suite's fixture (`tests/Olve.TypeSpec.Conformance`), which the emitter's tests keep current. The contract is a `.tsp` file:

```ts
// ../typespec-csharp/test/fixtures/widgets.tsp#L30-L45

model Circle {
  kind: "circle";
  radius: float64;
}

model Square {
  kind: "square";
  side: float64;
}

/** A shape, discriminated on `kind`. */
@discriminated(#{ envelope: "none", discriminatorPropertyName: "kind" })
union Shape {
  circle: Circle,
  square: Square,
}
```

```ts
// ../typespec-csharp/test/fixtures/widgets.tsp#L145-L156

/** The area of a shape. */
model Area {
  value: float64;
}

@route("/shapes")
interface Shapes {
  @get get(@path id: string): Shape | NotFound;

  /** Takes a shape, answers its area: the handler switches on the variant. */
  @route("area") @post area(@body shape: Shape): Area;
}
```

`tsp compile` with the emitter writes `<prefix>Models.g.cs`, `<prefix>Api.g.cs` and `<prefix>JsonContext.g.cs` into a folder the service compiles (an MSBuild target can run the compile before the build). The prefix is the service namespace's name unless set in `tspconfig.yaml`:

```yaml
emit:
  - "@typespec/openapi3"
  - "@olivervea/typespec-csharp"
options:
  "@olivervea/typespec-csharp":
    emitter-output-dir: "{project-root}/artifacts/generated"
    namespace: "Fixture.Api"
    external-types:
      ErrorEnvelope: "Fixture.FixtureErrorEnvelope"   # a spec model the app already has a type for
```

A handler is a class marked `[OperationHandler]` that implements the generated interface and returns one of the declared responses. A success body converts implicitly; errors are named:

```cs
// ../../tests/Olve.TypeSpec.Conformance/FixtureHandlers.cs#L351-L365

/// <summary>A union in the response: the stored data decides the variant; it converts implicitly to <c>Ok</c>.</summary>
[OperationHandler]
internal sealed class GetShape : IShapesGetHandler
{
    private static readonly Dictionary<string, Shape> Shapes = new()
    {
        ["c-1"] = new Circle { Radius = 1.5 },
        ["s-1"] = new Square { Side = 2 },
    };

    public Task<ShapesGetResponse> HandleAsync(ShapesGetRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<ShapesGetResponse>(Shapes.TryGetValue(request.Id, out var shape)
            ? shape
            : new ShapesGetResponse.NotFound(Error("SHAPE_NOT_FOUND", request.Id)));
}
```

A discriminated union in a request arrives as the abstract record; the handler switches on the variant records:

```cs
// ../../tests/Olve.TypeSpec.Conformance/FixtureHandlers.cs#L335-L349

/// <summary>A union in the request: the handler switches on the variant records.</summary>
[OperationHandler]
internal sealed class ShapeArea : IShapesAreaHandler
{
    public Task<ShapesAreaResponse> HandleAsync(ShapesAreaRequest request, CancellationToken cancellationToken)
    {
        var area = request.Body switch
        {
            Circle circle => Math.PI * circle.Radius * circle.Radius,
            Square square => square.Side * square.Side,
            _ => throw new UnreachableException(),
        };
        return Task.FromResult<ShapesAreaResponse>(new Area { Value = area });
    }
}
```

The error writer decides the body of a binding or validation failure. This one answers its envelope when the operation declares the status and the bare status otherwise:

```cs
// ../../tests/Olve.TypeSpec.Conformance/FixtureErrors.cs#L46-L67

/// <summary>
/// Answers binding and validation failures with the envelope when the operation declares the
/// status, else with the status alone: the first problem is the message, every problem goes in
/// <c>details.problems</c> when there are several, and a <see cref="ParameterProblem"/> names its parameter as the
/// <c>field</c>.
/// </summary>
public sealed class FixtureErrorWriter : IApiErrorWriter
{
    public IResult InvalidRequest(IReadOnlyList<ResultProblem> problems, int status, ApiOperation? operation)
    {
        if (operation?.Declares(status) != true)
        {
            return TypedResults.StatusCode(status);
        }

        var entries = problems
            .Select(p => new FixtureErrorProblem(FixtureErrors.InvalidRequest, p.FormattedMessage, (p as ParameterProblem)?.Parameter))
            .ToList();
        var error = new FixtureError(FixtureErrors.InvalidRequest, entries[0].Message, new FixtureErrorDetails { Problems = entries.Count > 1 ? entries : null }, entries[0].Field);
        return TypedResults.Json(new FixtureErrorEnvelope(error), FixtureErrorJsonContext.Default.FixtureErrorEnvelope, statusCode: status);
    }
}
```

The writer is also where an app answers a binding failure its own way, per parameter. The runtime's middleware answers binding failures itself (an app middleware added before `Use…Api` never sees them), so the writer is the place to refine them; it gets the matched operation, and the generated code's own binding (a paged `offset` or `limit`, a string-enum value outside the contract) arrives as a `ParameterProblem` naming the parameter: `problems[0] is ParameterProblem { Parameter: "view" }`. The framework binds other parameters (an `int` or `bool` given text), and its failures carry no name; under Native AOT they arrive as `A request parameter could not be bound.`

Wiring: the generated `Add…Api` registers the JSON context and makes binding failures reach the middleware; `AddOperationHandlers()`, generated into the app by the package's source generator, registers every `[OperationHandler]` class in the assembly (transient, under its operation's interface; a class that only implements the interface, such as a decorator, isn't registered); the app registers its `IApiErrorWriter`; the generated `Use…Api` checks every handler is registered (fail fast, not a runtime 500), adds the middleware and maps every operation. It returns the route builders, for app-side conventions such as authorization (`endpoints.ShapesGet.RequireAuthorization("read")`).

```cs
// ../../tests/Olve.TypeSpec.Conformance/FixtureApp.cs#L36-L48

/// <summary>Builds (but doesn't start) the fixture app; <paramref name="adjust"/> changes its services first.</summary>
public static WebApplication Build(Action<IServiceCollection>? adjust = null)
{
    var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
    builder.WebHost.UseTestServer();
    builder.Services.AddFixtureApi().AddOperationHandlers();
    builder.Services.AddSingleton<IApiErrorWriter, FixtureErrorWriter>();
    adjust?.Invoke(builder.Services);

    var app = builder.Build();
    app.UseFixtureApi();
    return app;
}
```

The generator's checks are build errors: two handlers for one operation (OTSP001), a private or protected handler (OTSP002), a marked class that implements no operation (OTSP003) or can't be instantiated (OTSP004), and, when the assembly calls `AddOperationHandlers()`, an operation without a marked handler (OTSP005). To register handlers yourself, don't call `AddOperationHandlers()`: register each handler interface with any lifetime, and `Use…Api` still refuses to start while one is missing. To change one handler, mark it as usual and register it again after `AddOperationHandlers()`; the last registration wins.

### Typed ids

A contract opts into Olve.Utilities' `Id<T>` with the emitter's `@id` decorator (`import "@olivervea/typespec-csharp"`, `using Olve.CSharp;`). Untagged uuids stay `Guid`. `Id<T>` binds from the path and query (`IParsable`) and is written as a plain uuid string:

```ts
// ../typespec-csharp/test/fixtures/widgets.tsp#L168-L178

/** A uuid on the wire. */
@format("uuid")
scalar Uuid extends string;

/** A widget's id: `Id<Widget>` in C#, a uuid string on the wire. */
@id(Widget)
scalar WidgetId extends Uuid;

/** A widget's id typed as the app's own record (`Id<WidgetRecord>`). */
@id(Widget, "Olve.TypeSpec.Conformance.WidgetRecord")
scalar StoredWidgetId extends Uuid;
```

The service references Olve.Utilities. See the emitter's README for the details.

### Paging

A list operation opts into offset paging with the emitter's `@paged` decorator, returning the emitter's `Slice<T>`. It gets the optional query parameters `offset` (default 0) and `limit` (default `defaultLimit`, at most `maxLimit`; 20 and 500 when not given):

```ts
// ../typespec-csharp/test/fixtures/widgets.tsp#L197-L203

@route("/widget-pages")
interface WidgetPages {
  /** Pages through the widgets, oldest first; `color` filters them. */
  @paged(#{ defaultLimit: 2, maxLimit: 5 })
  @get
  list(@query color?: Color): Slice<Widget> | BadRequest;
}
```

The request carries an `OffsetPagination Pagination`, already bound and checked by the generated endpoint (`OffsetPaging.Bind`, the same under Native AOT): a negative offset, a limit outside 1..maxLimit, a value that isn't one whole number (`limit=abc`, `1.5`, an overflow, `limit=1&limit=2`) is a 400 from the `IApiErrorWriter` naming the allowed range (`'limit' must be between 1 and 5, but was 6.`, `… but was 'abc'.`), and the handler doesn't run. Each problem is a `ParameterProblem` whose `Parameter` is `offset` or `limit`, so the writer can name the field. The limits are on the operation, `FixtureOperations.WidgetPagesList.Paging` (`PagingOptions(2, 5)`), for an app that needs them. `Slice<T>` is Olve.Utilities' own, so the handler orders its items and pages them with `Paginate`; the slice converts implicitly to `Ok` and is written as `{ items, offset, limit, totalCount }`:

```cs
// ../../tests/Olve.TypeSpec.Conformance/FixtureHandlers.cs#L223-L234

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

Order by a field that never changes and break ties by id: over any other order, pages skip and repeat items as the list changes. To answer contract items from domain records, map the slice after paging: `.Paginate(request.Pagination).Map(ToContract)` keeps offset, limit and totalCount. The service references Olve.Utilities. See the emitter's README for the details, and for `pageAll`, which reads every page from a TypeScript client.

### Server-sent events

An operation returning `SSEStream<Events>` of an `@events` union (every variant a JSON model whose `type` literal is its event name) gets a response union whose `Ok` carries `IAsyncEnumerable<ServerSentEvent<Events>>`:

```ts
// ../typespec-csharp/test/fixtures/widgets.tsp#L232-L247

/** The widget event stream. */
@TypeSpec.Events.events
union WidgetEvent {
  @TypeSpec.Events.contentType("application/json") ping: Ping,
  @TypeSpec.Events.contentType("application/json") `widget.changed`: WidgetChanged,
  @TypeSpec.Events.contentType("application/json") `widget.removed`: WidgetRemoved,
}

@route("/widget-events")
interface WidgetEvents {
  /** Streams widget events; `type` limits them to these event names. */
  @get stream(
    @query(#{ explode: false }) type?: string[],
    @header("Last-Event-ID") lastEventId?: string,
  ): SSEStream<WidgetEvent> | BadRequest;
}
```

The handler yields events; the runtime writes each one as a frame named by the variant's `type`, with the item's `Id` as the SSE id (`null` for heartbeats, so `Last-Event-ID` never points at one). Nothing is kept per connection: `Last-Event-ID` is an ordinary header parameter the handler reads to decide where to resume, reconnecting is the client's job, and the stream ends quietly when the client disconnects or the app stops.

```cs
// ../../tests/Olve.TypeSpec.Conformance/FixtureHandlers.cs#L165-L196

/// <summary>
/// A finite stream: a ping (no id), then <c>widget.changed</c> (id 1) and <c>widget.removed</c>
/// (id 2). <c>type</c> keeps only the named events (an unknown name is a 400 before streaming);
/// <c>Last-Event-ID</c> skips ids up to it.
/// </summary>
[OperationHandler]
internal sealed class StreamWidgetEvents : IWidgetEventsStreamHandler
{
    public static readonly Guid WidgetId = Guid.Parse("0b6f7f0e-4a52-4d0e-9d7a-5b1f0f6c2a11");

    public Task<WidgetEventsStreamResponse> HandleAsync(WidgetEventsStreamRequest request, CancellationToken cancellationToken)
    {
        if (request.Type?.FirstOrDefault(t => !WidgetEvent.EventTypes.Contains(t)) is { } unknown)
        {
            return Task.FromResult<WidgetEventsStreamResponse>(
                new WidgetEventsStreamResponse.BadRequest(FixtureError.Create("UNKNOWN_EVENT", $"Unknown event type '{unknown}'.")));
        }

        var after = long.TryParse(request.LastEventId, out var id) ? id : 0;
        var events = Events()
            .Where(e => request.Type is null || request.Type.Contains(e.Data.EventType))
            .Where(e => e.Id is null || long.Parse(e.Id, System.Globalization.CultureInfo.InvariantCulture) > after);
        return Task.FromResult<WidgetEventsStreamResponse>(new WidgetEventsStreamResponse.Ok(events.ToAsyncEnumerable()));
    }

    private static IEnumerable<ServerSentEvent<WidgetEvent>> Events()
    {
        yield return new(new Ping { At = DateTimeOffset.UnixEpoch });
        yield return new(new WidgetChanged { At = DateTimeOffset.UnixEpoch, WidgetId = WidgetId, Name = "sample", Shape = new Square { Side = 2 } }, "1");
        yield return new(new WidgetRemoved { At = DateTimeOffset.UnixEpoch, WidgetId = WidgetId }, "2");
    }
}
```

### Performance and AOT

The package is `IsAotCompatible` and `IsTrimmable`, and builds with the AOT analyzers as errors: no reflection, the middleware is registered with `app.Use`, JSON goes through the generated source-gen context, and every error body is written with a `JsonTypeInfo`. Per request, the generated endpoint allocates the request record and the response variant; the validation filter is one `IValidator<T>` instance per endpoint and a scan of the handful of bound arguments.

### What the emitter checks

The emitter's conformance suite (in the Olve.Utilities repo) compiles the fixture contract above with this runtime and proves over HTTP that every operation is routed, every response validates against the contract's schema for its status, declared statuses are honoured, parameters bind and binding failures are answered as the contract says. CI also publishes the fixture app with Native AOT and checks a few requests against the binary (`tests/Olve.TypeSpec.AotSmoke`), so reflection in the runtime or the emitted code fails the build. Services only test their own behaviour.

Shapes the emitter does not support are reported as `unsupported-*` warnings, never silently mistyped: untagged unions, enveloped discriminated unions, cookie parameters, multipart bodies, status code ranges, array parameters other than `explode: false` string lists in the query.
