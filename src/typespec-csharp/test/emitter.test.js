// Snapshot tests: compile test/fixtures/<name>.tsp with the emitter and compare every emitted
// file with test/snapshots/<name>/. A missing or different snapshot fails; to accept new output,
// run `npm run test:update` (UPDATE_SNAPSHOTS=1) and review the diff.
//
// The widgets fixture and its output are also the olve-typespec skill's examples
// (olve-packages/skills/olve-typespec/references/, built by skill-examples.js): the same run keeps
// them current.

import assert from "node:assert/strict";
import { mkdtemp, mkdir, readdir, readFile, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { compile, NodeHost } from "@typespec/compiler";
import { buildExamples } from "./skill-examples.js";

const here = dirname(fileURLToPath(import.meta.url));
const emitterDir = join(here, "..");
const skillReferences = join(emitterDir, "..", "..", "olve-packages", "skills", "olve-typespec", "references");
const update = process.env.UPDATE_SNAPSHOTS === "1";
const ERROR_ENVELOPE = { "external-types": { ErrorEnvelope: "FixtureErrorEnvelope" } };

async function emit(fixture, options = {}) {
  const outputDir = await mkdtemp(join(tmpdir(), "typespec-csharp-"));
  try {
    const program = await compile(NodeHost, join(here, "fixtures", `${fixture}.tsp`), {
      emit: [emitterDir],
      options: { "@olivervea/typespec-csharp": { "emitter-output-dir": outputDir, ...options } },
    });
    const files = {};
    for (const name of (await readdir(outputDir)).sort()) files[name] = await readFile(join(outputDir, name), "utf8");
    return { diagnostics: program.diagnostics, files };
  } finally {
    await rm(outputDir, { recursive: true, force: true });
  }
}

/** Compares `files` with the snapshot directory (or rewrites it under UPDATE_SNAPSHOTS=1). */
async function matchDirectory(dir, files, label) {
  if (update) {
    await rm(dir, { recursive: true, force: true });
    await mkdir(dir, { recursive: true });
    for (const [name, content] of Object.entries(files)) await writeFile(join(dir, name), content);
    return;
  }
  const expected = (await readdir(dir).catch(() => [])).sort();
  assert.deepEqual(
    Object.keys(files).sort(),
    expected,
    `emitted files differ from ${label} (UPDATE_SNAPSHOTS=1 to accept)`,
  );
  for (const name of expected) {
    assert.equal(files[name], await readFile(join(dir, name), "utf8"), `${label}/${name} differs from its snapshot`);
  }
}

const diagnosticCodes = (diagnostics) => diagnostics.map((d) => `${d.severity} ${d.code}: ${d.message}`);

test("widgets fixture matches its snapshots", async () => {
  const { diagnostics, files } = await emit("widgets", { namespace: "Fixture.Api", ...ERROR_ENVELOPE });
  assert.deepEqual(diagnosticCodes(diagnostics), []);
  await matchDirectory(join(here, "snapshots", "widgets"), files, "test/snapshots/widgets");
});

test("messages fixture (@emitTypes, no operations) matches its snapshots", async () => {
  const { diagnostics, files } = await emit("messages", { namespace: "Fixture.Messages" });
  assert.deepEqual(diagnosticCodes(diagnostics), []);
  await matchDirectory(join(here, "snapshots", "messages"), files, "test/snapshots/messages");
});

test("@emitTypes emits a namespace's types and marked types without an operation", async () => {
  const { files } = await emit("messages");
  // No operations, no API surface; the prefix is the marked namespace's name.
  assert.deepEqual(Object.keys(files).sort(), ["MessagesJsonContext.g.cs", "MessagesModels.g.cs"]);
  const models = files["MessagesModels.g.cs"];
  const context = files["MessagesJsonContext.g.cs"];
  // Discriminated unions: polymorphic records whose variants lose the discriminator to the polymorphism.
  assert.match(
    models,
    /\[JsonPolymorphic\(TypeDiscriminatorPropertyName = "type"\)\]\n\[JsonDerivedType\(typeof\(Hello\), "hello"\)\]/,
  );
  assert.match(models, /public abstract record ClientMessage;/);
  assert.match(models, /public abstract record ServerMessage;/);
  assert.doesNotMatch(record(models, "Hello : ClientMessage"), /"type"/);
  assert.match(record(models, "State : ClientMessage"), /required Power Power /);
  assert.match(record(models, "State : ClientMessage"), /required int\? Input /);
  // Declared in the namespace (a sub-namespace too) or marked on its own: emitted, unions or not.
  for (const name of ["Health", "Note", "Marked", "Line"]) assert.match(models, new RegExp(`record ${name}\\n`));
  assert.match(models, /public enum CloseCode\n\{[\s\S]*?Refused = 4001,/);
  // Used by nothing and unmarked, or a template declaration: not emitted.
  assert.doesNotMatch(models, /Unused|Envelope/);
  // Every root is in the source-generation context, the variants through their union.
  for (const name of ["ClientMessage", "ServerMessage", "Health", "Note", "Marked", "Power", "CloseCode"])
    assert.match(context, new RegExp(`\\[JsonSerializable\\(typeof\\(${name}\\)\\)\\]`));
  assert.doesNotMatch(context, /typeof\(Hello\)/);
});

test("the skill's examples are built from the widgets fixture and its output", async () => {
  const { files } = await emit("widgets", { namespace: "Fixture.Api", ...ERROR_ENVELOPE });
  const fixture = await readFile(join(here, "fixtures", "widgets.tsp"), "utf8");
  await matchDirectory(
    join(skillReferences, "contract"),
    { "widgets.tsp": fixture },
    "olve-typespec/references/contract",
  );
  await matchDirectory(
    join(skillReferences, "examples"),
    await buildExamples(files),
    "olve-typespec/references/examples",
  );
});

test("output is deterministic", async () => {
  const [a, b] = [await emit("widgets", ERROR_ENVELOPE), await emit("widgets", ERROR_ENVELOPE)];
  assert.deepEqual(a.files, b.files);
});

test("the prefix defaults to the service namespace's name", async () => {
  const { files } = await emit("widgets", ERROR_ENVELOPE);
  assert.deepEqual(Object.keys(files).sort(), ["FixtureApi.g.cs", "FixtureJsonContext.g.cs", "FixtureModels.g.cs"]);
  const api = files["FixtureApi.g.cs"];
  assert.match(api, /public static class FixtureOperations/);
  assert.match(
    api,
    /public static IServiceCollection AddFixtureApi\(this IServiceCollection services\) => services\.AddTypeSpecApi\(FixtureJsonContext\.Default\);/,
  );
  assert.match(
    api,
    /public static FixtureEndpoints UseFixtureApi\(this WebApplication app\) => app\.UseTypeSpecApi\(HandlerTypes\)\.MapFixtureApi\(\);/,
  );
  assert.match(api, /public static FixtureEndpoints MapFixtureApi\(this IEndpointRouteBuilder app\)/);

  const custom = await emit("widgets", { prefix: "Shop", ...ERROR_ENVELOPE });
  assert.deepEqual(Object.keys(custom.files).sort(), ["ShopApi.g.cs", "ShopJsonContext.g.cs", "ShopModels.g.cs"]);
  assert.match(custom.files["ShopApi.g.cs"], /UseShopApi/);
});

const record = (source, name) =>
  source.match(new RegExp(`public sealed record ${name}\\n\\{[\\s\\S]*?\\n\\}`))?.[0] ?? "";

test("read-only properties are split into per-visibility request shapes", async () => {
  const models = (await emit("widgets")).files["FixtureModels.g.cs"];
  // Response: id, no update-only note. POST (Create): serial, no id/note. PUT (Create|Update): serial and note.
  assert.match(record(models, "Widget"), /Guid Id/);
  assert.doesNotMatch(record(models, "Widget"), / Note /);
  assert.match(record(models, "WidgetCreate"), / Serial /);
  assert.doesNotMatch(record(models, "WidgetCreate"), / Note | Id /);
  assert.match(record(models, "WidgetWritable"), / Serial /);
  assert.match(record(models, "WidgetWritable"), / Note /);
  assert.doesNotMatch(record(models, "WidgetWritable"), / Id /);
});

// Every shape the olve-typespec skill lists as reported, one diagnostic each, nothing mistyped.
test("unsupported shapes are reported, not silently mistyped", async () => {
  const { diagnostics, files } = await emit("unsupported");
  assert.deepEqual(diagnosticCodes(diagnostics).sort(), [
    "warning @olivervea/typespec-csharp/unsupported-operation: Operation 'ids': array parameter 'id' must be a string list in the query with explode: false.",
    "warning @olivervea/typespec-csharp/unsupported-operation: Operation 'meta': a {+…} path parameter must be the route's only one, and its last segment.",
    "warning @olivervea/typespec-csharp/unsupported-operation: Operation 'note': a text/plain body must be JSON, or bytes (read raw).",
    "warning @olivervea/typespec-csharp/unsupported-operation: Operation 'range': status code ranges and default responses are not supported.",
    "warning @olivervea/typespec-csharp/unsupported-operation: Operation 'session': cookie parameter 'sid' is not supported.",
    "warning @olivervea/typespec-csharp/unsupported-operation: Operation 'stamped': response header 'Last-Modified' must be a string, an integer or a string literal.",
    "warning @olivervea/typespec-csharp/unsupported-operation: Operation 'tags': array parameter 'tag' must be a string list in the query with explode: false.",
    "warning @olivervea/typespec-csharp/unsupported-operation: Operation 'things': array parameter 'id' must be a string list in the query with explode: false.",
    "warning @olivervea/typespec-csharp/unsupported-operation: Operation 'ticks': event 'tick' of 'Ticks' must be a model with `type: \"tick\"`.",
    "warning @olivervea/typespec-csharp/unsupported-operation: Operation 'upload': multipart bodies are not supported.",
    "warning @olivervea/typespec-csharp/unsupported-operation: Operation 'xml': a application/xml response must be JSON, text/* string or bytes.",
    "warning @olivervea/typespec-csharp/unsupported-type: Unsupported type shape (discriminated union with an envelope); emitted as System.Text.Json.JsonElement.",
    "warning @olivervea/typespec-csharp/unsupported-type: Unsupported type shape (union without a discriminator); emitted as System.Text.Json.JsonElement.",
    "warning @olivervea/typespec-csharp/unsupported-type: Unsupported type shape (union without a discriminator); emitted as System.Text.Json.JsonElement.",
  ]);
  // The mistyped shapes land as JsonElement, so a reader can't mistake them for a typed model.
  const models = files["UnsupportedModels.g.cs"];
  assert.match(record(models, "A"), /System\.Text\.Json\.JsonElement X/);
  assert.match(files["UnsupportedApi.g.cs"], /record PetRequest;[\s\S]*?Ok\(System\.Text\.Json\.JsonElement Body\)/);
});

test("SSE operations stream their @events union with ids; explode:false lists bind from one string", async () => {
  const { files } = await emit("widgets", ERROR_ENVELOPE);
  const api = files["FixtureApi.g.cs"];
  const models = files["FixtureModels.g.cs"];
  assert.match(
    api,
    /IWidgetEventsStreamHandler : IOperationHandler<WidgetEventsStreamRequest, WidgetEventsStreamResponse>/,
  );
  assert.match(api, /record Ok\(IAsyncEnumerable<ServerSentEvent<WidgetEvent>> Events\) : WidgetEventsStreamResponse/);
  assert.match(api, /ToHttpResult\(\) => new ServerSentEventsResult<WidgetEvent>\(Events\)/);
  assert.match(
    api,
    /await handler\.HandleAsync\(new WidgetEventsStreamRequest\(QueryParameters\.List\(type\), lastEventId\), ct\)\)\.ToHttpResult\(\)/,
  );
  assert.match(api, /\.Produces<WidgetEvent>\(200, "text\/event-stream"\)/);
  assert.match(
    models,
    /\[JsonPolymorphic\(TypeDiscriminatorPropertyName = "type"\)\]\n\[JsonDerivedType\(typeof\(Ping\), "ping"\)\]/,
  );
  assert.match(models, /public abstract record WidgetEvent : IServerSentEvent/);
  assert.match(record(models, "WidgetChanged : WidgetEvent"), /override string EventType => "widget\.changed"/);
  // The discriminator is written by the polymorphism, not a property of its own.
  assert.doesNotMatch(record(models, "WidgetChanged : WidgetEvent"), /"type"/);
});

test("every declared response is a variant of the operation's response union", async () => {
  const { files } = await emit("widgets", ERROR_ENVELOPE);
  const api = files["FixtureApi.g.cs"];
  // 201 | 202 | 400: one variant each, named by status, each writing its own status.
  assert.match(api, /public abstract record WidgetsCreateResponse : IOperationResponse/);
  assert.match(api, /public sealed record Created\(Widget Body\) : WidgetsCreateResponse[\s\S]*?Status => 201;/);
  assert.match(api, /public sealed record Accepted\(Widget Body\) : WidgetsCreateResponse[\s\S]*?Status => 202;/);
  assert.match(api, /public sealed record BadRequest\(FixtureErrorEnvelope Body\) : WidgetsCreateResponse/);
  assert.match(api, /new\("Widgets_create", \[201, 202\], \[400\]\)/);
  // A success body only one variant carries converts implicitly; Widget is carried twice here.
  assert.doesNotMatch(api, /implicit operator WidgetsCreateResponse/);
  assert.match(api, /implicit operator WidgetsUpdateResponse\(Widget body\) => new Ok\(body\)/);
  // Errors never convert implicitly; interfaces can't.
  assert.doesNotMatch(api, /implicit operator \w+\(FixtureErrorEnvelope/);
  assert.doesNotMatch(api, /implicit operator \w+\(IReadOnlyList/);
  // A bodyless response.
  assert.match(
    api,
    /public sealed record NoContent\(\) : WidgetsDeleteResponse[\s\S]*?TypedResults\.StatusCode\(204\)/,
  );
});

test("@id types ids as Id<T>; untagged uuids stay Guid", async () => {
  const { diagnostics, files } = await emit("ids-csharp");
  assert.deepEqual(diagnosticCodes(diagnostics), []);
  const models = files["IdsModels.g.cs"];
  const api = files["IdsApi.g.cs"];
  const id = (t) => `Olve.Utilities.Ids.Id<${t}>`;
  for (const [source, member] of [
    // the @@id augment on a scalar: the model's own id, and an array of them
    [record(models, "Character"), `required ${id("Character")} Id `],
    [record(models, "Sighting"), `required IReadOnlyList<${id("Character")}> By `],
    // a tag on a property, and its `csharp` override (nullable as declared)
    [record(models, "Sighting"), `required ${id("Character")} Seen `],
    [record(models, "Sighting"), `public ${id("App.CharacterRecord")}? Witness `],
    // untagged
    [record(models, "Sighting"), "required Guid Plain "],
    // a tagged path parameter, and a query parameter of a tagged scalar
    [api, `record GetRequest(${id("Character")} Id, ${id("Character")}? By)`],
  ])
    assert.ok(source.includes(member), `expected '${member}' in:\n${source}`);
  // Id<T> is a struct: required ids get no `is null` rule, and no JSON context root of their own.
  assert.doesNotMatch(files["IdsJsonContext.g.cs"], /Olve\.Utilities\.Ids/);
});

test("@id on anything but a uuid-format string is an error", async () => {
  const { diagnostics } = await emit("ids-invalid");
  const message =
    'error @olivervea/typespec-csharp/id-not-uuid: @id needs a uuid-format string (`@format("uuid") scalar … extends string`): Id<T> is backed by a Guid.';
  assert.deepEqual(
    diagnostics.map((d) => [d.target.name, `${d.severity} ${d.code}: ${d.message}`]).sort(),
    ["NotUuid", "count", "email", "many"].map((name) => [name, message]),
  );
});

test("@paged binds offset and limit into a validated OffsetPagination and answers Olve.Utilities' Slice<T>", async () => {
  const { files } = await emit("widgets", ERROR_ENVELOPE);
  const api = files["FixtureApi.g.cs"];
  const slice = "Olve.Utilities.Paginations.Slice<Widget>";
  // The request carries one pagination instead of offset and limit parameters.
  assert.ok(
    api.includes(
      "record WidgetPagesListRequest(Color? Color, Olve.Utilities.Paginations.OffsetPagination Pagination);",
    ),
  );
  // offset and limit bind raw, so a non-number is OffsetPaging's 400 naming the parameter, even under Native AOT;
  // the defaults and the range come from the operation's Paging, and the handler never runs on a bad value.
  assert.ok(api.includes('[FromQuery(Name = "limit")] string[]? limit'));
  assert.ok(
    api.includes(
      "if (OffsetPaging.Bind(offset, limit, FixtureOperations.WidgetPagesList, errors, out var boundOffset, out var boundLimit) is { } invalid)",
    ),
  );
  assert.ok(api.includes('new("WidgetPages_list", [200], [400]) { Paging = new(2, 5) };'));
  // Slice<T> is Olve.Utilities' own (what .Paginate answers), converting implicitly to Ok; it isn't generated.
  assert.ok(api.includes(`public sealed record Ok(${slice} Body) : WidgetPagesListResponse`));
  assert.ok(api.includes(`implicit operator WidgetPagesListResponse(${slice} body) => new Ok(body);`));
  assert.doesNotMatch(files["FixtureModels.g.cs"], /record \w*Slice/);
  assert.ok(files["FixtureJsonContext.g.cs"].includes(`[JsonSerializable(typeof(${slice}))]`));
});

test("@paged misuse is an error", async () => {
  const { diagnostics } = await emit("paged-invalid");
  const lib = "error @olivervea/typespec-csharp";
  assert.deepEqual(diagnosticCodes(diagnostics).sort(), [
    `${lib}/paged-limits: @paged needs 1 <= defaultLimit <= maxLimit; got defaultLimit 0, maxLimit 500.`,
    `${lib}/paged-limits: @paged needs 1 <= defaultLimit <= maxLimit; got defaultLimit 50, maxLimit 10.`,
    `${lib}/paged-no-id: The items of a @paged operation have an \`id\` (clients drop items they have already seen by it); 'Note' has none. Add one, or set \`noId: true\`.`,
    `${lib}/paged-parameter: A @paged operation gets its 'limit' parameter from @paged; remove its own.`,
    `${lib}/paged-return-type: A @paged operation returns Slice<T>, or a union holding it.`,
  ]);
});
