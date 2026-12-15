# @olivervea/typespec-csharp

[![npm](https://img.shields.io/npm/v/@olivervea/typespec-csharp?logo=npm)](https://www.npmjs.com/package/@olivervea/typespec-csharp)

A [TypeSpec](https://typespec.io) emitter: an HTTP contract → its C# minimal-API surface, on the [Olve.TypeSpec](https://www.nuget.org/packages/Olve.TypeSpec) runtime. The service compiles the generated files and hand-writes one handler class per operation; the contract is the only place the API is defined.

`tsp compile` writes three files, named after the service namespace (`namespace Widgets;` below; the `prefix` option overrides it):

| File                      | Contents                                                                                                                                                                                                                                                          |
| ------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `WidgetsModels.g.cs`      | Records (request shapes split by `@visibility`), enums, `@discriminated` unions, `@events` unions (`IServerSentEvent`), and an `IValidator<T>` per request body with constraints (`@minLength`, `@maxValue`, …).                                                  |
| `WidgetsApi.g.cs`         | Per operation: a request record, a response union with one variant per declared status, and `I…Handler : IOperationHandler<…>`. Plus `WidgetsOperations` (declared statuses), `WidgetsApi.HandlerTypes`, `AddWidgetsApi()`, `UseWidgetsApi()`, `MapWidgetsApi()`. |
| `WidgetsJsonContext.g.cs` | A System.Text.Json source-generation context for every DTO (Native AOT ready).                                                                                                                                                                                    |

## Install

```bash
npm install --save-dev @olivervea/typespec-csharp @typespec/compiler @typespec/http @typespec/openapi3
dotnet add package Olve.TypeSpec
```

## Configure

In `tspconfig.yaml`:

```yaml
emit:
  - "@typespec/openapi3"
  - "@olivervea/typespec-csharp"
options:
  "@olivervea/typespec-csharp":
    emitter-output-dir: "{project-root}/artifacts/generated"
    namespace: "MyService.Api" # default: Generated.Api
    prefix: "MyService" # default: the service namespace's name → MyServiceApi, AddMyServiceApi, …
    external-types: # spec models the app already has a C# type for
      ErrorEnvelope: "MyService.Api.ErrorEnvelope"
```

Generated files belong in a gitignored folder the service's project compiles; `Olve.TypeSpec`'s MSBuild targets run `tsp compile` before the build (`<TypeSpecContract Include="spec/main.tsp" GeneratedDir="…" />`, see its README).

## What the contract gives you

- **Response unions.** `op update(...): Widget | NotFound | Conflict` becomes `WidgetsUpdateResponse` with `Ok(Widget)`, `NotFound(ErrorEnvelope)` and `Conflict(ErrorEnvelope)` variants. A handler returns one; an undeclared status can't compile. A success body no other variant carries converts implicitly (`return widget;`).
- **Several success statuses.** `(CreatedResponse & { @body body: Widget }) | (AcceptedResponse & …)` is `Created` and `Accepted`, each writing its own status.
- **Visibility.** `@visibility(Lifecycle.Read)` properties leave the request shapes (`WidgetCreate`, `WidgetWritable`); the response keeps them.
- **Discriminated unions** (`@discriminated(#{ envelope: "none", discriminatorPropertyName: "kind" })`) become an abstract record with `[JsonPolymorphic]`/`[JsonDerivedType]`; the discriminator may appear anywhere in a request object.
- **Parameters** bind from path, query and header; string enums by wire value (`?color=red`); `@query(#{ explode: false })` string lists from one comma-separated value.
- **SSE.** `SSEStream<Events>` of an `@events` union streams `ServerSentEvent<Events>` items: the event name is the variant's `type` literal, and the emitter refuses a variant whose `type` disagrees with its name.
- **Files and text.** A `bytes` body with a non-JSON content type is a `Stream`, copied to the response as it is read (never buffered); a `text/*` `string` is written as is. A literal content type is a constant; for `bytes`, `@header contentType: string` makes it a `ContentType` member the handler sets.
- **Response headers.** Each `@header` of a response is a member of its variant (optional ones last, null = not sent); string literal headers are constants. `@head` operations answer headers only.
- **Catch-all paths.** `@route("{+path}")` as the last segment maps to `{**path}`. OpenAPI can't express reserved expansion (suppress `@typespec/openapi3/path-reserved-expansion`), so generated clients send `a%2Fb`; the binding accepts it as `a/b` and refuses a `.` or `..` segment (a binding failure).
- **Raw request bodies.** A `bytes` body with a non-JSON content type (`@header contentType: "*/*"` for any) is the request stream, unread, so a webhook signature over the exact bytes verifies. The handler reads it with its own size limit.
- **Typed ids (opt-in).** A uuid is `Guid` unless tagged. `@id(Model)` on a uuid-format string scalar makes every property and path/query parameter of that scalar Olve.Utilities' `Id<T>` (nullable and arrays included); `T` is the model's generated record, or the C# type given as the second argument. See [Typed ids](#typed-ids).
- **Paging.** `@paged` on a list operation adds the optional `offset` and `limit` query parameters; it returns `Slice<T>`, which is Olve.Utilities' `Slice<T>` in C# and `{ items, offset, limit, totalCount }` on the wire. The request carries a checked `OffsetPagination`. The `olve` lint ruleset asks every GET list to be `@paged` or `@unpaged("<reason>")`. See [Paging](#paging).
- **Validation.** Constraints on a request body become a validator that runs before the handler; failures and binding failures are answered by the app's `IApiErrorWriter`, in the contract's terms (the matched operation's declared statuses are at hand).
- **Types no operation reaches (opt-in).** `@emitTypes` on a namespace emits every model, enum and named union declared in it, on a model, union or enum just that one: the messages of a WebSocket or a queue, a file format. A contract of types alone gets no `…Api.g.cs`. See [Types without an operation](#types-without-an-operation).

Unsupported shapes are reported as `@olivervea/typespec-csharp/unsupported-type` or `unsupported-operation` warnings and emitted as `JsonElement` or skipped, never silently mistyped: untagged unions, enveloped discriminated unions, cookie parameters, multipart bodies, status code ranges, array parameters other than `explode: false` string lists in the query, non-JSON request bodies other than `bytes`, non-JSON responses other than `bytes` and `text/*` `string`, response headers other than strings, integers and string literals. `test/fixtures/unsupported.tsp` holds one operation per shape and the snapshot test asserts each diagnostic; none of them is blocked by the design, they are simply not needed yet. Validation covers the top-level request body only.

## Typed ids

The emitter's decorators live in its own TypeSpec library; other emitters ignore them. Tag a uuid-format string scalar once:

```tsp
import "@olivervea/typespec-csharp";

using Olve.CSharp;

@format("uuid")
scalar Uuid extends string;

@id(Character) scalar CharacterId extends Uuid; // Id<Character>
@id(Place, "MyApp.Persistence.PlaceRecord") scalar PlaceId extends Uuid; // Id<MyApp.Persistence.PlaceRecord>
```

- Every property and path/query parameter of `CharacterId` emits as `Olve.Utilities.Ids.Id<Character>`, `?` and arrays included. The app references [Olve.Utilities](https://www.nuget.org/packages/Olve.Utilities).
- `@id` can also tag one property or parameter. To keep the main spec free of C# hints, apply it from a separate file: `@@id(CharacterId, Character);`.
- The wire is unchanged: a uuid string. `@id` doesn't imply the format, so keep `@format("uuid")` (on a base scalar, as above) for OpenAPI and other clients. A value that isn't a uuid is a binding failure.
- `@id` on anything but a uuid-format string is an error (`id-not-uuid`): `Id<T>` is backed by a `Guid`. `explode: false` query lists of ids are reported as unsupported.

## Paging

`@paged` pages a list operation by offset and limit:

```tsp
import "@olivervea/typespec-csharp";

using Olve.CSharp;

@paged(#{ defaultLimit: 20, maxLimit: 500 })
@get
@route("runs")
op list(@query status?: RunStatus): Slice<Run> | BadRequest;
```

- It adds the optional query parameters `offset` (default 0, at least 0) and `limit` (default `defaultLimit`, 1..`maxLimit`), with their range in OpenAPI. Both options are optional; the library defaults are 20 and 500. Contracts don't declare `offset` or `limit` themselves.
- The operation returns `Slice<T>` (from this library), or a union holding it: `{ items: T[], offset, limit, totalCount }`. OpenAPI names it after its item type (`RunSlice`). `totalCount` is always there.
- `T` has an `id`, so a client fetching page after page can drop an item it has already seen. Items without one need `@paged(#{ noId: true })`.
- Errors: `paged-return-type` (the operation doesn't return `Slice<T>`), `paged-no-id`, `paged-limits` (`defaultLimit` not in 1..`maxLimit`) and `paged-parameter` (the operation declares `offset` or `limit` itself).
- In C#, `Slice<T>` is Olve.Utilities' `Olve.Utilities.Paginations.Slice<T>` (the app references [Olve.Utilities](https://www.nuget.org/packages/Olve.Utilities)), and the request record carries `OffsetPagination Pagination`, with the default limit applied. The generated endpoint binds `offset` and `limit` itself (Olve.TypeSpec's `OffsetPaging.Bind`), so before the handler runs every bad value is a 400 from the app's `IApiErrorWriter` naming the parameter and its allowed range: out of range (`'limit' must be between 1 and 500, but was 900.`), not a whole number (`limit=abc`, `1.5`, `0x10`, an overflow: `'limit' must be between 1 and 500, but was 'abc'.`) or given twice. Each is an Olve.TypeSpec `ParameterProblem` whose `Parameter` (`offset` or `limit`) the writer can give as the field. This is the same with and without Native AOT. An empty value (`limit=`) is the default. Declare a 400 (`| BadRequest`) so the error body reaches the client; a typical error writer answers an undeclared status with the bare status.
- The operation's limits are on its generated `ApiOperation`: `RunsOperations.RunsList.Paging` is `PagingOptions(DefaultLimit: 20, MaxLimit: 500)`, so an app's own text or checks read them there instead of repeating the numbers.
- The handler orders the items and pages them: `return items.OrderBy(r => r.StartedAt).ThenBy(r => r.Id).Paginate(request.Pagination);` (an `IQueryable` is counted and paged by its provider). The `Slice<T>` converts implicitly to `Ok`. To answer contract items from domain records, page the records and map the slice: `.Paginate(request.Pagination).Map(ToContract)` keeps offset, limit and totalCount. Returning the unpaged `IEnumerable<T>` itself isn't possible: C# allows no implicit conversion from an interface, so it would take a second, named response variant that the endpoint pages, which is no shorter than `.Paginate(request.Pagination)` and hides the count query.
- OpenAPI marks the operation `x-olve-paged: { defaultLimit, maxLimit }` (this needs `@typespec/openapi`, which `@typespec/openapi3` brings).
- **Order by a field that never changes, and break ties by id.** Over any other order, items move between pages as the list changes, and pages skip or repeat them. The emitter can't check this.
- The options are an object, so later ones (such as a cursor mode) add to it without breaking contracts.

### Lists are paged by default: the `olve` ruleset

The `paged-lists` lint rule makes `@paged` the default. Turn on the `olve` ruleset in `tspconfig.yaml`:

```yaml
linter:
  extends:
    - "@olivervea/typespec-csharp/olve"
```

Then a GET operation whose success body is an array, or a model with a property holding a bare array of resources (models with an `id`, such as `runs: Run[]`), is a warning unless it is `@paged` or says why not with `@unpaged`:

```
warning @olivervea/typespec-csharp/paged-lists: GET operation 'Runs.list' returns a list (Run[]) without paging. Mark it @paged and return Slice<Run>, or say why it isn't paged with @unpaged("<reason>").
```

```tsp
@unpaged("At most one per pipeline stage.")
@get
@route("stages")
op stages(): Stage[];
```

- Arrays of values without an `id` inside a model (`tags: string[]`, `labels: Label[]`) don't count; a top-level array of anything does. Error responses, non-GET operations and `Slice<T>` don't count.
- `@unpaged` needs a non-empty reason (`unpaged-reason`), and an operation isn't both `@paged` and `@unpaged` (`paged-and-unpaged`); both are errors.
- Operation templates are checked where they're used: `op runs is listOf<Run>` and `interface Runs extends Crud<Run>` are linted, `listOf<T>` itself is not.
- Turn on only the rule with `linter: { enable: { "@olivervea/typespec-csharp/paged-lists": true } }`. A service with existing bare lists sees warnings; turning one into a `Slice` changes its response shape, so do that when the endpoint is next touched (`tsp compile --warn-as-error` makes them fail a build).

### Reading every page from TypeScript: `pageAll`

The package also ships `pageAll` (`@olivervea/typespec-csharp/paging`, with types) for TypeScript and JavaScript clients, such as one generated by [Hey API](https://heyapi.dev) from the OpenAPI document. It is an async iterator: it fetches page after page from offset 0, until a page comes back empty or the offset reaches `totalCount` (read again from each page, so a list that grows is read to its new end), and drops an item whose `id` it has already yielded:

```ts
import { pageAll } from "@olivervea/typespec-csharp/paging";
import { runsList } from "./client/sdk.gen"; // Hey API

for await (const run of pageAll((page) => runsList({ query: { ...page, status: "failed" } }))) {
  console.log(run.id);
}
```

- `fetchPage` gets `{ offset }` (and `limit` when the `limit` option is set) and answers the slice, or a Hey API result `{ data, error }` holding it; an `error` is thrown.
- Options: `limit`, the page size to ask for (else the operation's default); `key`, an item's identity when items have no `id` (`noId: true`).
- Why drop by id: a list that changes while it is read shifts items between pages. An item added before the current offset pushes the next page's first item back into view, so it comes again; pageAll drops it. An item removed before the current offset pulls one item back past the next page's start, and offset paging misses it. Read again if that matters, or page a list that grows only at its end. A list that gains a whole page or more at its head between every two fetches is never read to its end; stop iterating (`break`) when you have enough.

## Types without an operation

The emitter otherwise generates what an HTTP operation reaches. A contract whose messages travel some other way (a WebSocket, a queue, a file) marks them with `@emitTypes`:

```tsp
import "@olivervea/typespec-csharp";

@Olve.CSharp.emitTypes
namespace DeviceLink;

model Hello {
  type: "hello";
  id: uint32;
  firmware: string;
}
model Press {
  type: "press";
  id: uint32;
  input: int32;
}

@discriminated(#{ envelope: "none", discriminatorPropertyName: "type" })
union Message {
  hello: Hello,
  press: Press,
}
```

- On a namespace: every model, enum and named union declared in it and in its sub-namespaces, plus whatever they reference (a model from a shared namespace, say). On a model, union or enum: that one type. Templates and their instances, arrays and records aren't emitted on their own.
- Types are emitted in their read shape (no `@visibility` request split). A union is a `@discriminated(#{ envelope: "none" })` one: `Message` becomes an abstract record with `[JsonPolymorphic]`, `Hello` and `Press` its variants, and the JSON context gets `Message` (the variants serialize through it: `JsonSerializer.Serialize<Message>(hello, context.Message)`). Any other union is reported as unsupported, as in an operation.
- A contract with no operations gets `<prefix>Models.g.cs` and `<prefix>JsonContext.g.cs` only, and its prefix defaults to the first marked namespace's name (`DeviceLink` above). With operations as well, the marked types join the service's files.
- The decorator is the emitter's own; other emitters (JSON Schema, OpenAPI) ignore it.

## Conformance

The emitter is proven once, in this repository: `test/emitter.test.js` snapshots the output of `test/fixtures/widgets.tsp` and `test/fixtures/messages.tsp` (types only, `@emitTypes`) and checks the errors of `test/fixtures/ids-invalid.tsp` and `test/fixtures/paged-invalid.tsp`, and `tests/Olve.TypeSpec.Conformance` (.NET) compiles that output with the runtime, hosts it with trivial handlers and checks every operation and response over HTTP against the fixture's OpenAPI document; `tests/Olve.TypeSpec.AotSmoke` publishes the same app with Native AOT and checks a few requests and the messages' round trips against the binary. Services built on it test only their own behaviour.

```bash
npm test                                   # snapshots; UPDATE_SNAPSHOTS=1 npm test to accept new output
dotnet test --project tests/Olve.TypeSpec.Conformance   # from the repo root
dotnet publish tests/Olve.TypeSpec.AotSmoke -c Release -r linux-x64 -o artifacts/aot-smoke/publish && artifacts/aot-smoke/publish/Olve.TypeSpec.AotSmoke
```
