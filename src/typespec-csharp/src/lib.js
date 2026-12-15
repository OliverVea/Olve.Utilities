import { createTypeSpecLibrary, paramMessage } from "@typespec/compiler";

/**
 * Library definition: emitter options (validated by tsp) and the diagnostics this emitter reports.
 *
 * The `unsupported-*` diagnostics are the contract with authors: a shape the emitter can't type is
 * reported and emitted as JsonElement (or the operation is skipped), never silently mistyped. The
 * list of such shapes, and what is supported, is kept in the olve-typespec skill
 * (olve-packages/skills/olve-typespec/SKILL.md); test/fixtures/unsupported.tsp covers every entry.
 */
export const $lib = createTypeSpecLibrary({
  name: "@olivervea/typespec-csharp",
  diagnostics: {
    "unsupported-type": {
      severity: "warning",
      messages: {
        default: paramMessage`Unsupported type shape (${"shape"}); emitted as System.Text.Json.JsonElement.`,
      },
    },
    "id-not-uuid": {
      severity: "error",
      messages: {
        default:
          '@id needs a uuid-format string (`@format("uuid") scalar … extends string`): Id<T> is backed by a Guid.',
      },
    },
    "paged-return-type": {
      severity: "error",
      messages: {
        default: "A @paged operation returns Slice<T>, or a union holding it.",
      },
    },
    "paged-no-id": {
      severity: "error",
      messages: {
        default: paramMessage`The items of a @paged operation have an \`id\` (clients drop items they have already seen by it); '${"type"}' has none. Add one, or set \`noId: true\`.`,
      },
    },
    "paged-limits": {
      severity: "error",
      messages: {
        default: paramMessage`@paged needs 1 <= defaultLimit <= maxLimit; got defaultLimit ${"defaultLimit"}, maxLimit ${"maxLimit"}.`,
      },
    },
    "paged-parameter": {
      severity: "error",
      messages: {
        default: paramMessage`A @paged operation gets its '${"name"}' parameter from @paged; remove its own.`,
      },
    },
    "unpaged-reason": {
      severity: "error",
      messages: {
        default:
          '@unpaged needs a reason: say why the operation answers its whole list (e.g. "at most one per stage").',
      },
    },
    "paged-and-unpaged": {
      severity: "error",
      messages: {
        default: "An operation is @paged or @unpaged, not both.",
      },
    },
    "unsupported-operation": {
      severity: "warning",
      messages: {
        default: paramMessage`Operation '${"operation"}': ${"reason"}.`,
      },
    },
  },
  state: {
    id: { description: "@id tags: scalar or property → { of: Model, csharp?: string }" },
    paged: {
      description: "@paged operations → { defaultLimit, maxLimit, noId, offset, limit } (the added parameters)",
    },
    unpaged: { description: "@unpaged operations → { reason, at }" },
    emitTypes: { description: "@emitTypes targets: namespaces, models, unions and enums emitted without an operation" },
  },
  emitter: {
    options: {
      type: "object",
      additionalProperties: false,
      properties: {
        namespace: {
          type: "string",
          nullable: true,
          description: "C# namespace of the generated code. Default: Generated.Api.",
        },
        prefix: {
          type: "string",
          nullable: true,
          description:
            "Prefix of the generated file and type names (<prefix>Models.g.cs, <prefix>Api, <prefix>Operations, <prefix>JsonContext, Add<prefix>Api/Use<prefix>Api). Default: the service namespace's name.",
        },
        "external-types": {
          type: "object",
          nullable: true,
          additionalProperties: { type: "string" },
          description:
            "Spec models that map onto existing C# types instead of being generated (spec model name → C# type).",
        },
      },
      required: [],
    },
  },
});

export const { reportDiagnostic } = $lib;
