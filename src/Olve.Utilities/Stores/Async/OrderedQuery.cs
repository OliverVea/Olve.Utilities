using System.Collections.Immutable;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// An <see cref="EntityQuery{T}"/> on an ordered index, still open to a typed range and direction. Converts
/// implicitly to <see cref="EntityQuery{T}"/>.
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
/// <typeparam name="TSort">The typed sort key.</typeparam>
public readonly struct OrderedQuery<T, TSort>
{
    private readonly IndexKeyCodec<TSort> _sortCodec;

    internal OrderedQuery(EntityQuery<T> query, IndexKeyCodec<TSort> sortCodec)
    {
        Query = query;
        _sortCodec = sortCodec;
    }

    /// <summary>The query built so far.</summary>
    public EntityQuery<T> Query { get; }

    /// <summary>Reads highest sort key first.</summary>
    public OrderedQuery<T, TSort> Descending() => With(Query with { Descending = true });

    /// <summary>Matches sort keys greater than or equal to <paramref name="value"/>.</summary>
    public OrderedQuery<T, TSort> AtLeast(TSort value) => With(Query with { Lower = Bound(value, true) });

    /// <summary>Matches sort keys greater than <paramref name="value"/>.</summary>
    public OrderedQuery<T, TSort> Above(TSort value) => With(Query with { Lower = Bound(value, false) });

    /// <summary>Matches sort keys less than or equal to <paramref name="value"/>.</summary>
    public OrderedQuery<T, TSort> AtMost(TSort value) => With(Query with { Upper = Bound(value, true) });

    /// <summary>Matches sort keys less than <paramref name="value"/>.</summary>
    public OrderedQuery<T, TSort> Below(TSort value) => With(Query with { Upper = Bound(value, false) });

    /// <summary>Matches sort keys equal to <paramref name="value"/>: with a unique index, one entity.</summary>
    public OrderedQuery<T, TSort> Exactly(TSort value) =>
        With(Query with { Lower = Bound(value, true), Upper = Bound(value, true) });

    /// <summary>Uses the query built so far.</summary>
    public static implicit operator EntityQuery<T>(OrderedQuery<T, TSort> query) => query.Query;

    private IndexBound Bound(TSort value, bool inclusive) => new(_sortCodec.Encode(value), inclusive);

    private OrderedQuery<T, TSort> With(EntityQuery<T> query) => new(query, _sortCodec);
}
