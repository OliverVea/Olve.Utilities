using System.Collections.Immutable;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// What to read from an <see cref="IAsyncEntityStore{T,TId}"/>: an index, the keys to match, a sort-key range and a
/// direction, all already encoded. Built from an index (<see cref="EntityIndex{T,TKey}.Equal"/>,
/// <see cref="OrderedIndex{T,TKey,TSort}.Equal"/>, <see cref="OrderedView{T,TSort}.Query"/>) or
/// <see cref="All"/>; there is no way to build one that a backend can't answer from an index.
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
public readonly record struct EntityQuery<T>
{
    internal EntityQuery(EntityIndex<T> index, ImmutableArray<IndexKey> keys)
    {
        Index = index;
        Keys = keys;
    }

    /// <summary>Every entity, in id order. Meant for <see cref="IAsyncEntityStore{T,TId}.StreamAsync"/> and counts.</summary>
    public static EntityQuery<T> All => default;

    /// <summary>The index to read, or <see langword="null"/> for every entity by id.</summary>
    public EntityIndex<T>? Index { get; }

    /// <summary>The encoded equality keys to match, any of them; empty to match the whole index.</summary>
    public ImmutableArray<IndexKey> Keys { get; }

    /// <summary>The lower end of the sort-key range, if any. Only on ordered indexes.</summary>
    public IndexBound? Lower { get; internal init; }

    /// <summary>The upper end of the sort-key range, if any. Only on ordered indexes.</summary>
    public IndexBound? Upper { get; internal init; }

    /// <summary>Whether to read in descending order (of sort key, or of id for an unordered index).</summary>
    public bool Descending { get; internal init; }
}
