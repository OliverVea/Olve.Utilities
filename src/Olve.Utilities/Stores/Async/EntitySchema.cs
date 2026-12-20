using System.Collections.Immutable;
using System.Text.Json.Serialization.Metadata;
using Olve.Utilities.Lookup;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// Everything a backend needs to store <typeparamref name="T"/>: a name (the table or collection), how to
/// serialize it (a source-generated <see cref="JsonTypeInfo{T}"/>, so Native AOT works), how to encode its id,
/// and the indexes it can be queried by. Declared once, typically as static fields next to the entity, and passed
/// to <see cref="IAsyncEntityStoreProvider.OpenAsync{T,TId}"/>.
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
public sealed class EntitySchema<T, TId> : IEntitySchema
    where T : class, IHasId<TId>
    where TId : notnull
{
    /// <summary>Declares a schema whose id type has a <see cref="IndexKeyCodec{TKey}.Default"/>.</summary>
    /// <param name="name">The store name; see the other constructor.</param>
    /// <param name="json">The source-generated serialization contract of <typeparamref name="T"/>.</param>
    /// <param name="indexes">The indexes, each with a name unique in this schema.</param>
    public EntitySchema(string name, JsonTypeInfo<T> json, params ReadOnlySpan<EntityIndex<T>> indexes)
        : this(name, json, IndexKeyCodec<TId>.Default, indexes)
    {
    }

    /// <summary>Declares a schema.</summary>
    /// <param name="name">
    /// The store name: lower-case letters, digits and '_', starting with a letter, at most 48 characters. It names
    /// the table or collection, so renaming it starts an empty store.
    /// </param>
    /// <param name="json">The source-generated serialization contract of <typeparamref name="T"/>.</param>
    /// <param name="idCodec">Encodes the id as the primary key.</param>
    /// <param name="indexes">The indexes, each with a name unique in this schema.</param>
    public EntitySchema(
        string name,
        JsonTypeInfo<T> json,
        IndexKeyCodec<TId> idCodec,
        params ReadOnlySpan<EntityIndex<T>> indexes)
    {
        if (!StoreNames.IsValid(name, 48))
            throw new ArgumentException(
                $"Store name '{name}' must be 1-48 characters of lower-case letters, digits and '_', starting with a letter.",
                nameof(name));
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(idCodec);

        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (var index in indexes)
        {
            if (!names.Add(index.Name))
                throw new ArgumentException($"Index name '{index.Name}' is declared twice in store '{name}'.", nameof(indexes));
        }

        Name = name;
        Json = json;
        IdCodec = idCodec;
        Indexes = [.. indexes];
    }

    /// <summary>The store name.</summary>
    public string Name { get; }

    /// <summary>The serialization contract.</summary>
    public JsonTypeInfo<T> Json { get; }

    /// <summary>Encodes the id as the primary key.</summary>
    public IndexKeyCodec<TId> IdCodec { get; }

    /// <summary>The declared indexes.</summary>
    public ImmutableArray<EntityIndex<T>> Indexes { get; }

    /// <inheritdoc />
    ImmutableArray<EntityIndex> IEntitySchema.Indexes => [.. Indexes];

    /// <inheritdoc />
    public ImmutableArray<IndexValueKind> IdKinds => IdCodec.Kinds;

    /// <inheritdoc />
    public TResult Accept<TResult>(IEntitySchemaVisitor<TResult> visitor) => visitor.Visit(this);
}
