using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// An ordered index without an equality prefix: every included entity, ordered by a sort key (e.g. previews by
/// retry time, runs by creation time for retention). Ties are broken by id.
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
/// <typeparam name="TSort">The typed sort key.</typeparam>
public sealed class OrderedView<T, TSort> : EntityIndex<T>
{
    private readonly Func<T, TSort> _sort;

    /// <summary>Declares an ordered view.</summary>
    /// <param name="name">The index name; see <see cref="EntityIndex{T}.Name"/>.</param>
    /// <param name="sort">Selects the sort key. Pure and cheap.</param>
    /// <param name="sortCodec">Encodes the sort key.</param>
    /// <param name="version">The selector version; see <see cref="EntityIndex{T}.Version"/>.</param>
    /// <param name="unique">Whether sort keys are unique.</param>
    /// <param name="includeWhen">
    /// Leaves out entities it rejects (e.g. only previews that are failing, so a nullable retry time is always set).
    /// </param>
    public OrderedView(
        string name,
        Func<T, TSort> sort,
        IndexKeyCodec<TSort> sortCodec,
        int version = 1,
        bool unique = false,
        Func<T, bool>? includeWhen = null)
        : base(name, version, unique, [], sortCodec.Kinds, includeWhen)
    {
        _sort = sort;
        SortCodec = sortCodec;
    }

    /// <summary>Encodes and decodes the sort key.</summary>
    public IndexKeyCodec<TSort> SortCodec { get; }

    /// <summary>Matches every entity in the view, in sort-key order.</summary>
    public OrderedQuery<T, TSort> Query() => new(new EntityQuery<T>(this, []), SortCodec);

    /// <inheritdoc />
    private protected override (IndexKey Key, IndexKey Sort) Compute(T entity) =>
        (IndexKey.Empty, SortCodec.Encode(_sort(entity)));
}
