namespace Olve.Utilities.Stores.Async;

/// <summary>One step an <see cref="IEntityStoreSchemaManager"/> would take or took.</summary>
/// <param name="Target">The store.</param>
/// <param name="Kind">The step.</param>
/// <param name="Index">The index name, or <see langword="null"/> for a store-level step.</param>
/// <param name="Description">The step in words, e.g. the statement it runs.</param>
public sealed record SchemaChange(StoreTarget Target, SchemaChangeKind Kind, string? Index, string Description);
