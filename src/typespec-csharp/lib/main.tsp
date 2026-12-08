import "../src/index.js";

using TypeSpec.Reflection;

/** Decorators of @olivervea/typespec-csharp: hints the C# emitter reads and other emitters ignore. */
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
