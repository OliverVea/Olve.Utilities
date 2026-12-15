import "@typespec/http";
import "../src/index.js";

using TypeSpec.Reflection;

/**
 * Decorators and types of @olivervea/typespec-csharp: hints the C# emitter reads and other emitters ignore (`@id`,
 * `@emitTypes`), and offset paging (`@paged`, `Slice<T>`), which shapes the HTTP contract itself.
 */
namespace Olve.CSharp;

/**
 * Emits ids of `of` as Olve.Utilities' typed `Id<T>` instead of `Guid`. The wire is unchanged (a
 * plain uuid string), so OpenAPI and other clients still see `format: uuid`.
 *
 * Tag a uuid-format string scalar once and every property and parameter of that scalar becomes
 * `Id<T>`; tag a single property (or parameter) for a one-off.
 *
 * @param of The model the id identifies; `T` is that model's generated C# type.
 * @param csharp A C# type to use as `T` instead, such as the app's own record type.
 *
 * @example
 * ```typespec
 * @format("uuid") scalar Uuid extends string;
 *
 * @id(Character) scalar CharacterId extends Uuid;                                // Id<Character>
 * @id(Place, "Olve.AiRpg.Persistence.PlaceRecord") scalar PlaceId extends Uuid;  // Id<Olve.AiRpg.Persistence.PlaceRecord>
 * ```
 */
extern dec id(target: Scalar | ModelProperty, of: Model, csharp?: valueof string);

/**
 * Emits types whether or not an operation reaches them: on a namespace, every model, enum and named union
 * declared in it (and in its sub-namespaces); on a model, union or enum, that one type. For contracts whose types
 * travel outside HTTP operations, such as the messages of a WebSocket: they get records, enums, polymorphic
 * unions and entries in the JSON source-generation context, like any operation's types.
 *
 * Types are emitted in their read shape. A union must be `@discriminated(#{ envelope: "none" })` to be typed;
 * otherwise it is reported as `unsupported-type` and emitted as `JsonElement`, as anywhere else. A contract with
 * no operations gets no `<prefix>Api.g.cs`, and its prefix defaults to the first marked namespace's name.
 *
 * @example
 * ```typespec
 * @Olve.CSharp.emitTypes
 * namespace DeviceLink;
 *
 * @discriminated(#{ envelope: "none", discriminatorPropertyName: "type" })
 * union DeviceMessage { hello: Hello, state: StateReport }
 * ```
 */
extern dec emitTypes(target: Namespace | Model | Union | Enum);

// The response of a `@paged` operation. The C# emitter maps it onto Olve.Utilities' `Slice<T>`, which serializes
// to exactly these four properties; OpenAPI names it after its item type (`Slice<Run>` is `RunSlice`).
/**
 * One slice of a list: up to `limit` items, starting `offset` items in, out of `totalCount`.
 *
 * @template T The item type; it has an `id` (a `@paged` operation checks this, unless it sets `noId`).
 */
@friendlyName("{name}Slice", T)
model Slice<T> {
  /** The items, in the list's order, starting at `offset`. */
  items: T[];

  /** How many items of the list come before `items[0]`. */
  offset: int32;

  /** The most items the slice could hold (the request's `limit`, or the operation's default). */
  limit: int32;

  /** How many items the whole list holds. */
  totalCount: int32;
}

/** The query parameters `@paged` adds to an operation; contracts don't use it themselves. */
model PagedQuery {
  /** How many items of the list to skip. Default 0. */
  @TypeSpec.Http.query @minValue(0) offset?: int32;

  /** How many items to return. */
  @TypeSpec.Http.query @minValue(1) limit?: int32;
}

/**
 * Pages a list operation by offset and limit. It adds the optional query parameters `offset` (default 0) and
 * `limit` (default `defaultLimit`, at most `maxLimit`), and the operation returns `Slice<T>` (or a union holding
 * it) of items that have an `id`, so a client fetching page after page can drop an item it has already seen.
 *
 * In C#, the request carries an `OffsetPagination Pagination`, already validated: a bad `offset` or `limit` is a
 * 400 from the app's `IApiErrorWriter` (declare a 400 so its body reaches the client). The handler answers a
 * `Slice<T>`, typically `items.OrderBy(...).ThenBy(x => x.Id).Paginate(request.Pagination)`. Order by a field that
 * never changes and break ties by id, or pages skip and repeat items as the list changes.
 *
 * @param options `defaultLimit` (default 20) and `maxLimit` (default 500); `noId: true` allows items without an `id`.
 *
 * @example
 * ```typespec
 * @paged(#{ defaultLimit: 20, maxLimit: 500 })
 * @get @route("runs") list(@query status?: RunStatus): Slice<Run> | BadRequest;
 * ```
 */
extern dec paged(
  target: Operation,
  options?: valueof {
    defaultLimit?: int32;
    maxLimit?: int32;
    noId?: boolean;
  }
);

/**
 * Says why a list operation answers its whole list instead of paging it, such as a list bounded by design ("at most
 * one per stage") or one a client always needs whole. The `paged-lists` lint rule (in the `olve` ruleset) asks every
 * GET operation that returns a list to be `@paged` or `@unpaged`. The reason can't be empty, and an operation is not
 * both.
 *
 * @param reason Why the list isn't paged.
 *
 * @example
 * ```typespec
 * @unpaged("At most one per pipeline stage.")
 * @get @route("stages") stages(): Stage[];
 * ```
 */
extern dec unpaged(target: Operation, reason: valueof string);
