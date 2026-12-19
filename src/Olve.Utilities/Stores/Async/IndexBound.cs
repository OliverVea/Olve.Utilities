using System.Collections.Immutable;

namespace Olve.Utilities.Stores.Async;

/// <summary>One end of a sort-key range.</summary>
/// <param name="Value">The encoded sort key at the bound.</param>
/// <param name="Inclusive">Whether entities whose sort key equals <paramref name="Value"/> match.</param>
public readonly record struct IndexBound(IndexKey Value, bool Inclusive);
