using System.Collections.Immutable;
using System.Runtime.CompilerServices;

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
    /// <param name="name">The index name; see <see cref="EntityIndex.Name"/>.</param>
    /// <param name="sort">Selects the sort key. Pure and cheap.</param>
    /// <param name="sortCodec">Encodes the sort key; <see langword="null"/> uses the built-in default.</param>
    /// <param name="unique">Whether sort keys are unique.</param>
    /// <param name="includeWhen">
    /// Leaves out entities it rejects (e.g. only previews that are failing, so a nullable retry time is always set).
    /// </param>
    /// <param name="version">A manual version that pins the fingerprint; see <see cref="EntityIndex.Fingerprint"/>.</param>
    /// <param name="sortExpression">Filled in by the compiler; do not pass.</param>
    /// <param name="filterExpression">Filled in by the compiler; do not pass.</param>
    public OrderedView(
        string name,
        Func<T, TSort> sort,
        IndexKeyCodec<TSort>? sortCodec = null,
        bool unique = false,
        Func<T, bool>? includeWhen = null,
        int? version = null,
        [CallerArgumentExpression(nameof(sort))] string sortExpression = "",
        [CallerArgumentExpression(nameof(includeWhen))] string? filterExpression = null)
        : base(name, version, unique, [], (sortCodec ?? IndexKeyCodec<TSort>.Default).Kinds, includeWhen, "",
            sortExpression, filterExpression)
    {
        _sort = sort;
        SortCodec = sortCodec ?? IndexKeyCodec<TSort>.Default;
    }

    /// <summary>Encodes and decodes the sort key.</summary>
    public IndexKeyCodec<TSort> SortCodec { get; }

    /// <summary>Matches every entity in the view, in sort-key order.</summary>
    public OrderedQuery<T, TSort> Query() => new(new EntityQuery<T>(this, []), SortCodec);

    /// <inheritdoc />
    private protected override (IndexKey Key, IndexKey Sort) Compute(T entity) =>
        (IndexKey.Empty, SortCodec.Encode(_sort(entity)));
}
