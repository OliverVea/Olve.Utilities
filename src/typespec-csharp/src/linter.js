// The Olve linter rules. A contract turns them on with the `olve` ruleset in its tspconfig.yaml:
//
//   linter:
//     extends:
//       - "@olivervea/typespec-csharp/olve"

import {
  createRule,
  defineLinter,
  isArrayModelType,
  isNullType,
  isTemplateDeclarationOrInstance,
  paramMessage,
} from "@typespec/compiler";
import { getHttpOperation } from "@typespec/http";
import { getPaged, getSliceItem, getUnpaged } from "./decorators.js";

/**
 * `paged-lists`: a GET operation that answers a list pages it. A success body that is an array, or a model with a
 * property holding a bare array of resources (models with an `id`), needs `@paged` (and `Slice<T>`) or
 * `@unpaged("<reason>")`.
 */
export const pagedListsRule = createRule({
  name: "paged-lists",
  severity: "warning",
  description: 'A GET operation that returns a list is @paged, or says why not with @unpaged("<reason>").',
  messages: {
    default: paramMessage`GET operation '${"operation"}' returns a list (${"type"}[]) without paging. Mark it @paged and return Slice<${"type"}>, or say why it isn't paged with @unpaged("<reason>").`,
    property: paramMessage`GET operation '${"operation"}' returns '${"model"}', whose '${"property"}' is a bare list of ${"type"}. Page the list (@paged, Slice<${"type"}>), or say why it isn't paged with @unpaged("<reason>").`,
  },
  create(context) {
    const { program } = context;
    return {
      operation(operation) {
        if (isTemplated(operation)) return;
        if (getPaged(program, operation) || getUnpaged(program, operation) !== undefined) return;
        const [http] = getHttpOperation(program, operation);
        if (http.verb !== "get") return;
        const name = operation.interface ? `${operation.interface.name}.${operation.name}` : operation.name;
        for (const body of successBodies(http)) {
          const list = bareList(body);
          if (list) {
            const format = { operation: name, type: typeName(list.item) };
            if (list.property) {
              Object.assign(format, { model: typeName(body), property: list.property.name });
              context.reportDiagnostic({ messageId: "property", format, target: operation });
            } else context.reportDiagnostic({ format, target: operation });
            return;
          }
        }
      },
    };
  },
});

export const $linter = defineLinter({
  rules: [pagedListsRule],
  ruleSets: {
    olve: { enable: { [`@olivervea/typespec-csharp/${pagedListsRule.name}`]: true } },
  },
});

/** The body types of an operation's 2xx responses. */
function* successBodies(http) {
  for (const response of http.responses) {
    const code = response.statusCodes;
    const success =
      typeof code === "number" ? code >= 200 && code < 300 : code !== "*" && code.start >= 200 && code.end < 300;
    if (!success) continue;
    for (const content of response.responses) if (content.body?.type) yield nonNull(content.body.type);
  }
}

/**
 * The list a body answers: the body itself when it is an array (`{ item }`), or its first property holding a bare
 * array of resources (`{ item, property }`). A `Slice<T>` is already paged.
 */
function bareList(body) {
  if (body.kind !== "Model" || getSliceItem(body)) return undefined;
  if (isArrayModelType(body)) return { item: body.indexer.value };
  for (let m = body; m; m = m.baseModel) {
    for (const property of m.properties.values()) {
      const type = nonNull(property.type);
      if (type.kind !== "Model" || !isArrayModelType(type)) continue;
      const item = nonNull(type.indexer.value);
      if (isResource(item)) return { item, property };
    }
  }
  return undefined;
}

/** A model with an `id` (its own or a base model's): something a client lists and tells apart. */
function isResource(type) {
  for (let m = type; m?.kind === "Model"; m = m.baseModel) if (m.properties.has("id")) return true;
  return false;
}

/** A template or its instance (`op list<T>`, `list<Run>`, an op of `interface Crud<T>`); an operation declared from one (`op runs is list<Run>`, `interface Runs extends Crud<Run>`) is checked instead. */
function isTemplated(operation) {
  if (isTemplateDeclarationOrInstance(operation)) return true;
  const iface = operation.interface;
  return iface ? isTemplateDeclarationOrInstance(iface) : false;
}

function typeName(type) {
  if (type.kind === "Model" && isArrayModelType(type)) return `${typeName(type.indexer.value)}[]`;
  return type.name || type.kind;
}

/** `T | null` → T; anything else as is. */
function nonNull(type) {
  if (type.kind !== "Union") return type;
  const variants = [...type.variants.values()].map((v) => v.type).filter((t) => !isNullType(t));
  return variants.length === 1 ? variants[0] : type;
}
