using System.Collections.Immutable;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// What to read from an <see cref="IAsyncEntityStore{T,TId}"/>: an index, the keys to match, a sort-key range and a
/// direction, all already encoded. Built from an index (<see cref="EntityIndex{T,TKey}.Equal"/>,
/// <see cref="OrderedIndex{T,TKey,TSort}.Equal"/>, <see cref="OrderedView{T,TSort}.Query"/>); there is no way to
/// build one that a backend can't answer from an index. A store refuses, with <see cref="ArgumentException"/>, a query
/// whose index is not in its schema and <see langword="default"/>(<see cref="EntityQuery{T}"/>). To read every
/// entity, use <see cref="IAsyncEntityStore{T,TId}.StreamAllAsync"/>.
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
public readonly record struct EntityQuery<T>
{
    internal EntityQuery(EntityIndex<T> index, ImmutableArray<IndexKey> keys)
    {
        Index = index;
        Keys = keys;
    }

    /// <summary>
    /// The most keys one query may match (<c>In(...)</c>), so a query stays one bounded statement on every backend
    /// (SQLite's default limit is 32766 bound parameters). Building a query with more throws
    /// <see cref="ArgumentOutOfRangeException"/>; split the keys and run several queries.
    /// </summary>
    public const int MaxKeys = 1000;

    /// <summary>The index to read; <see langword="null"/> only in <see langword="default"/>, which stores refuse.</summary>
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
