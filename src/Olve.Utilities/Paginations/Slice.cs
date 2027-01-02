using System.Text.Json.Serialization;

namespace Olve.Utilities.Paginations;

/// <summary>
///     A contiguous slice of items from a larger collection, addressed by offset and limit, with metadata
///     describing position within that collection.
/// </summary>
/// <param name="Items">The items in this slice.</param>
/// <param name="Offset">Zero-based index of the first item of this slice within the collection.</param>
/// <param name="Limit">Maximum number of items per slice.</param>
/// <param name="TotalCount">Total number of items in the collection.</param>
/// <remarks>
///     Serializes to <c>{ items, offset, limit, totalCount }</c> (web defaults): <see cref="HasMore" /> and
///     <see cref="Next" /> follow from those and are left out.
/// </remarks>
public sealed record Slice<T>(
    IReadOnlyList<T> Items,
    int Offset,
    int Limit,
    int TotalCount)
{
    /// <summary>
    ///     Whether more items exist after this slice.
    /// </summary>
    [JsonIgnore]
    public bool HasMore => Offset + Limit < TotalCount;

    /// <summary>
    ///     The <see cref="OffsetPagination" /> that would fetch the next slice, or
    ///     <c>null</c> when this is the last slice.
    /// </summary>
    [JsonIgnore]
    public OffsetPagination? Next => HasMore ? new OffsetPagination(Offset + Limit, Limit) : null;

    /// <summary>
    ///     Maps every item with <paramref name="selector" />, keeping <see cref="Offset" />, <see cref="Limit" /> and
    ///     <see cref="TotalCount" />: e.g. domain records to the contract's items.
    /// </summary>
    /// <param name="selector">Maps one item.</param>
    /// <typeparam name="TResult">The mapped item type.</typeparam>
    /// <returns>A slice of the mapped items, at the same position in the same list.</returns>
    public Slice<TResult> Map<TResult>(Func<T, TResult> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return new Slice<TResult>([.. Items.Select(selector)], Offset, Limit, TotalCount);
    }
}
