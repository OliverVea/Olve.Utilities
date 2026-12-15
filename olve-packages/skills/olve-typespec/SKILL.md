---
name: olve-typespec
description: Reference for Olve.TypeSpec and the @olivervea/typespec-csharp emitter — spec-first HTTP APIs where a TypeSpec contract generates the C# minimal-API surface (records, response unions, handler interfaces, routes, validators, JSON context) and the app hand-writes handlers. Use when writing or reading a .tsp contract, a generated I…Handler, an IApiErrorWriter, or tspconfig.yaml for a C# service.
user-invocable: false
---

# Olve.TypeSpec + @olivervea/typespec-csharp

Spec-first HTTP APIs for C# services. Source: `Olve.Utilities/src/Olve.TypeSpec/` (runtime, NuGet) and `Olve.Utilities/src/typespec-csharp/` (emitter, npm). READMEs: [runtime](../../../src/Olve.TypeSpec/README.md), [emitter](../../../src/typespec-csharp/README.md).

## Shape

```
spec/main.tsp ── tsp compile ──► artifacts/generated/<Prefix>{Models,Api,JsonContext}.g.cs ──► compiled into the service
                            └──► openapi.json ──► clients (Hey API, …)
```

`<Prefix>` is the service namespace's name (`namespace Widgets;` → `WidgetsApi`, `AddWidgetsApi`, …) unless `prefix` is set. The generated code relies on `Olve.TypeSpec`: `IOperationHandler<TRequest, TResponse>`, `IOperationResponse`, `ApiOperation` (with a paged operation's `PagingOptions`), `IApiErrorWriter`, `ParameterProblem` / `ParameterBindingException`, `OffsetPaging`, `RequestValidation`, the binding-failure middleware, `JsonResponse<T>`, `TextResponse`, `StreamResponse`, `ResponseHeaders`, `PathParameters`, `IServerSentEvent` / `ServerSentEvent<T>` / `ServerSentEventsResult<T>`, `TypeSpecApiExtensions`.

## Examples

One short file per topic in [references/examples/](references/examples/), each pairing a region of a contract with the C# the emitter generates for it and the hand-written code that goes with it. Read only the one you need:

| Read | When |
| --- | --- |
| [response-unions.md](references/examples/response-unions.md) | writing a handler: what it receives, what it may return, several success statuses, implicit `Ok` |
| [visibility.md](references/examples/visibility.md) | a model's properties differ between request and response (`@visibility`) |
| [discriminated-union.md](references/examples/discriminated-union.md) | a `kind`-style union in a request, response or model |
| [enums-and-parameters.md](references/examples/enums-and-parameters.md) | query/header/path parameters, string enums, `explode: false` lists |
| [paging.md](references/examples/paging.md) | a list endpoint: `@paged` and `Slice<T>`, the checked `OffsetPagination`, the handler's stable order, `.Paginate(...)` and `.Map(...)`, the operation's `Paging` limits, and `pageAll` for TypeScript clients |
| [typed-ids.md](references/examples/typed-ids.md) | `Id<T>` instead of `Guid` for ids: `@id(Model)` on a uuid scalar (opt-in) |
| [validation-and-errors.md](references/examples/validation-and-errors.md) | constraints on a request body, the error envelope, the `IApiErrorWriter` |
| [content.md](references/examples/content.md) | a file download, plain text, response headers, `{+path}`, `@head`, or a raw request body (webhook signatures) |
| [sse.md](references/examples/sse.md) | an event stream: the `@events` union, the handler, what the runtime does and doesn't do |
| [wiring.md](references/examples/wiring.md) | `Add…Api` / `AddOperationHandlers` / `Use…Api` |

The complete contract they come from is [references/contract/widgets.tsp](references/contract/widgets.tsp). All of it is built by the emitter's snapshot test (`src/typespec-csharp/test/skill-examples.js`) from the fixture and the emitter's current output, so the examples fail the build when they drift; `UPDATE_SNAPSHOTS=1 npm test` refreshes them.

## Rules

1. **The contract holds only what's built.** Add a field, status or operation in the change that implements it.
2. **One handler class per operation**, marked `[OperationHandler]` and implementing the generated `I<Group><Op>Handler` (a second one fails the build, and so does an operation without one when the app calls `AddOperationHandlers`); it returns a variant of the generated response union (`new XResponse.NotFound(error)`, or the success body itself for an implicit `Ok`). Expected failures are declared responses, never exceptions.
3. **The app owns its error body**: a spec model mapped with `external-types`, plus one `IApiErrorWriter` registration that answers binding and validation failures (typically the body when `operation.Declares(status)`, else the bare status).
4. **Wire it with the generated methods**: `services.Add<Prefix>Api().AddOperationHandlers()` (generated into the app by `Olve.TypeSpec`'s source generator: every `[OperationHandler]` class, transient), register the error writer, then `app.Use<Prefix>Api()` (fails fast on a missing handler) which returns the route builders for app-side conventions (`endpoints.WidgetsGet.RequireAuthorization("read")`).
5. **Generated files are not source**: a gitignored `artifacts/` folder, never edited. The package's MSBuild targets regenerate them: `<TypeSpecContract Include="spec/main.tsp" GeneratedDir="…" />` in the service's csproj, `GeneratedDir` = the C# emitter's `emitter-output-dir`; `Root="…"` when the contract sits in a subfolder of the folder that holds the packages; `-p:SkipSpecGen=true` compiles already-emitted files without node.
6. **New list endpoints are `@paged`**, returning `Slice<T>` of items with an `id` and declaring a 400 (so a bad `offset` or `limit` gets the error body); the handler orders by a field that never changes, breaks ties by id, and calls `.Paginate(request.Pagination)` (then `.Map(...)` to contract items). Read the limits from `<Prefix>Operations.<Op>.Paging`, never repeat them; don't hand-write rules for `offset`/`limit` (the runtime answers every bad value, naming the parameter). TypeScript clients read every page with `pageAll` from `@olivervea/typespec-csharp/paging`. A GET list that stays whole says why: `@unpaged("<reason>")`. The `olve` lint ruleset (`linter: extends: ["@olivervea/typespec-csharp/olve"]` in `tspconfig.yaml`; new services have it on) warns on a GET whose success body is an array, or a model with a property holding a bare array of models with an `id`, that is neither (`paged-lists`). Turning an existing array response into a `Slice` changes the wire shape: ask the owner first.
7. **Don't re-test the generator.** Route coverage, schema conformance and status rules are proven by the conformance suite in Olve.Utilities; a service tests its own behaviour over HTTP.

## Emitter options (`tspconfig.yaml`)

| Option | Meaning |
| --- | --- |
| `namespace` | C# namespace of the generated code (default `Generated.Api`). |
| `prefix` | Prefix of generated file and type names: `<prefix>Models.g.cs`, `<prefix>Api`, `<prefix>Operations`, `<prefix>Endpoints`, `<prefix>JsonContext`, `Add<prefix>Api`, `Use<prefix>Api`, `Map<prefix>Api` (default: the service namespace's name). |
| `external-types` | Spec model name → existing C# type, not generated (the error envelope, shared models). |

## Supported / reported

Supported (all exercised by the example contract above): models with `@visibility` splits, enums (string by wire value, numeric), `@discriminated(#{ envelope: "none" })` unions, arrays, `Record<T>`, nullables and optionals, path/query/header parameters, `@query(#{ explode: false })` string lists, several success statuses, SSE streams of an `@events` union whose variants carry `type: "<event name>"`, request-body constraints (`@minLength`, `@maxLength`, `@minItems`, `@maxItems`, `@minValue`, `@maxValue`), streamed `bytes` and `text/*` `string` responses with a literal or handler-set content type, response `@header`s (strings, integers, string literals), `{+path}` catch-all path parameters, `@head` operations, raw `bytes` request bodies of any non-JSON content type, `@id(Model)` typed ids (`Id<T>`, opt-in; untagged uuids are `Guid`), `@paged(#{ defaultLimit?, maxLimit?, noId? })` offset paging returning `Slice<T>` (Olve.Utilities' `Slice<T>` in C#, `{ items, offset, limit, totalCount }` on the wire; defaults 20 and 500; `x-olve-paged: { defaultLimit, maxLimit }` in OpenAPI; the limits on the operation's `ApiOperation.Paging`; `offset`/`limit` bound by the runtime, so a non-number, overflow or repeat is a 400 `ParameterProblem` like an out-of-range value, with or without Native AOT), and `@Olve.CSharp.emitTypes` on a namespace, model, union or enum for types no operation reaches (WebSocket or queue messages; read shape; a contract of types alone gets `<prefix>Models.g.cs` and `<prefix>JsonContext.g.cs` only, prefix = the first marked namespace's name; exercised by `src/typespec-csharp/test/fixtures/messages.tsp`).

Reported as `unsupported-*` warnings, emitted as `JsonElement` or skipped, never silently mistyped: untagged unions, enveloped discriminated unions, cookie parameters, multipart bodies, status code ranges, array parameters other than `explode: false` string lists in the query, non-JSON request bodies other than `bytes`, non-JSON responses other than `bytes` and `text/*` `string`, response headers of other types (dates, booleans). `src/typespec-csharp/test/fixtures/unsupported.tsp` holds one operation per shape and the snapshot test asserts each diagnostic. None is blocked by the design; each can be added when a contract needs it. Validation covers the top-level request body only; `@pattern` is not enforced. `@id` on anything but a uuid-format string is an `id-not-uuid` error. `@paged` misuse is an error: `paged-return-type` (not `Slice<T>` or a union holding it), `paged-no-id` (items without an `id` and no `noId: true`), `paged-limits` (`defaultLimit` not in 1..`maxLimit`), `paged-parameter` (the operation declares `offset` or `limit` itself); `src/typespec-csharp/test/fixtures/paged-invalid.tsp` covers each. `@unpaged` with an empty reason (`unpaged-reason`) or on a `@paged` operation (`paged-and-unpaged`) is an error; `test/fixtures/unpaged-invalid.tsp` covers both, and `test/fixtures/paged-lists.tsp` what the `paged-lists` rule warns on.
