// The decorators of lib/main.tsp (namespace Olve.CSharp) and their validation.

import { $doc, $maxValue, getFormat, isNullType, isTemplateInstance, Numeric } from "@typespec/compiler";
import { setExtension } from "@typespec/openapi";
import { $lib, reportDiagnostic } from "./lib.js";

/** `@id(of, csharp?)`: stores the tag; `$onValidate` checks it once every decorator has run. */
function $id(context, target, of, csharp) {
  context.program.stateMap($lib.stateKeys.id).set(target, { of, csharp });
}

/** `@emitTypes`: marks a namespace, model, union or enum for emission whether or not an operation reaches it. */
function $emitTypes(context, target) {
  context.program.stateSet($lib.stateKeys.emitTypes).add(target);
}

/** The library defaults of `@paged`'s limits. */
export const PAGED_DEFAULTS = Object.freeze({ defaultLimit: 20, maxLimit: 500 });

/**
 * `@paged(options?)`: adds the optional `offset` and `limit` query parameters (copies of `PagedQuery`'s, `limit`
 * bounded by `maxLimit` so OpenAPI shows the range), marks the operation `x-olve-paged: { defaultLimit, maxLimit }` in
 * OpenAPI and stores the options. `$onValidate` reports what is wrong,
 * all of it at once (a diagnostic here would stop the compiler before validation). `options` is an object so
 * further options (a later `mode`) stay additive.
 */
function $paged(context, target, options) {
  const { program } = context;
  const defaultLimit = options?.defaultLimit ?? PAGED_DEFAULTS.defaultLimit;
  const maxLimit = options?.maxLimit ?? PAGED_DEFAULTS.maxLimit;
  const limitsOk = defaultLimit >= 1 && defaultLimit <= maxLimit;
  const own = []; // parameters the operation declares itself, in @paged's place
  const [query] = program.resolveTypeReference("Olve.CSharp.PagedQuery");
  const added = {};
  for (const prop of query.properties.values()) {
    const existing = target.parameters.properties.get(prop.name);
    // `op b is a` copies a's parameters, ours included (same declaration), then runs @paged again.
    if (existing && existing.node === prop.node) {
      added[prop.name] = existing;
      continue;
    }
    if (existing) {
      own.push(existing);
      continue;
    }
    const copy = program.checker.cloneType(prop, { model: target.parameters });
    if (prop.name === "limit" && limitsOk) {
      context.call($maxValue, copy, Numeric(String(maxLimit)));
      context.call($doc, copy, `How many items to return: ${defaultLimit} when left out, at most ${maxLimit}.`);
    }
    target.parameters.properties.set(prop.name, copy);
    added[prop.name] = copy;
  }
  // OpenAPI marks the operation, so clients know it pages and its limits (pageAll, generated clients).
  if (limitsOk) setExtension(program, target, "x-olve-paged", { defaultLimit, maxLimit });
  const paged = { defaultLimit, maxLimit, noId: !!options?.noId, limitsOk, own, at: context.decoratorTarget, ...added };
  program.stateMap($lib.stateKeys.paged).set(target, paged);
}

/** `@unpaged(reason)`: a list operation that answers its whole list on purpose; the `paged-lists` rule skips it. */
function $unpaged(context, target, reason) {
  context.program.stateMap($lib.stateKeys.unpaged).set(target, { reason, at: context.decoratorTarget });
}

export const $decorators = {
  "Olve.CSharp": { id: $id, emitTypes: $emitTypes, paged: $paged, unpaged: $unpaged },
};

/** The `@paged` options of an operation, with the parameters it added; undefined when not paged. */
export function getPaged(program, operation) {
  return program.stateMap($lib.stateKeys.paged).get(operation);
}

/** The reason an operation gave with `@unpaged`; undefined when it has none. */
export function getUnpaged(program, operation) {
  return program.stateMap($lib.stateKeys.unpaged).get(operation)?.reason;
}

/** The item type `T` of an instance of the library's `Slice<T>`; undefined for anything else. */
export function getSliceItem(type) {
  const ns = type?.kind === "Model" ? type.namespace : undefined;
  const ours = type?.name === "Slice" && ns?.name === "CSharp" && ns.namespace?.name === "Olve";
  return ours && isTemplateInstance(type) ? type.templateMapper.args[0] : undefined;
}

/** The `Slice<T>` item type an operation returns: directly, or as a variant of its (nested) union. */
function returnedSliceItem(type) {
  if (type.kind === "Union") {
    for (const variant of type.variants.values()) {
      const item = returnedSliceItem(variant.type);
      if (item) return item;
    }
    return undefined;
  }
  return getSliceItem(type);
}

function hasId(type) {
  for (let m = type; m?.kind === "Model"; m = m.baseModel) if (m.properties.has("id")) return true;
  return false;
}

/** The `@emitTypes` targets, in declaration order. */
export function getEmitTypeRoots(program) {
  return [...program.stateSet($lib.stateKeys.emitTypes)];
}

/**
 * The `@id` tag that applies to a property or parameter typed `type`: the property's own first,
 * then the nearest one along the scalar chain. Undefined when untagged.
 */
export function getIdTag(program, type, prop) {
  const tags = program.stateMap($lib.stateKeys.id);
  if (prop && tags.has(prop)) return tags.get(prop);
  for (let s = type; s?.kind === "Scalar"; s = s.baseScalar) if (tags.has(s)) return tags.get(s);
  return undefined;
}

/** Whether `type` is a string scalar in uuid format (`prop`'s own `@format` counts too). */
export function isUuid(program, type, prop) {
  if (type?.kind !== "Scalar") return false;
  let format = prop && getFormat(program, prop);
  for (let s = type; s; s = s.baseScalar) {
    format ??= getFormat(program, s);
    if (s.name === "string" && s.namespace?.name === "TypeSpec") return format === "uuid";
  }
  return false;
}

/**
 * `@id` only fits a uuid-format string: `Id<T>` is backed by a `Guid`. A `@paged` operation returns `Slice<T>`
 * (or a union holding it) of items with an `id`, unless it sets `noId`. `@unpaged` gives a reason and isn't on a
 * `@paged` operation.
 */
export function $onValidate(program) {
  for (const target of program.stateMap($lib.stateKeys.id).keys()) {
    const ok = target.kind === "Scalar" ? isUuid(program, target) : isUuid(program, nonNull(target.type), target);
    if (!ok) reportDiagnostic(program, { code: "id-not-uuid", target });
  }
  for (const [operation, unpaged] of program.stateMap($lib.stateKeys.unpaged)) {
    if (!unpaged.reason.trim()) reportDiagnostic(program, { code: "unpaged-reason", target: unpaged.at });
    if (getPaged(program, operation)) reportDiagnostic(program, { code: "paged-and-unpaged", target: unpaged.at });
  }
  for (const [operation, paged] of program.stateMap($lib.stateKeys.paged)) {
    if (!paged.limitsOk) {
      const format = { defaultLimit: String(paged.defaultLimit), maxLimit: String(paged.maxLimit) };
      reportDiagnostic(program, { code: "paged-limits", format, target: paged.at });
    }
    for (const prop of paged.own)
      reportDiagnostic(program, { code: "paged-parameter", format: { name: prop.name }, target: prop });
    const item = returnedSliceItem(operation.returnType);
    if (!item) reportDiagnostic(program, { code: "paged-return-type", target: operation });
    else if (!paged.noId && !hasId(item)) {
      const type = item.name ?? item.kind;
      reportDiagnostic(program, { code: "paged-no-id", format: { type }, target: operation });
    }
  }
}

/** `T | null` → T; anything else as is. */
function nonNull(type) {
  if (type.kind !== "Union") return type;
  const variants = [...type.variants.values()].map((v) => v.type).filter((t) => !isNullType(t));
  return variants.length === 1 ? variants[0] : type;
}
