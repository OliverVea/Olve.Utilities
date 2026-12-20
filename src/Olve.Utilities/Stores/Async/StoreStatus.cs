namespace Olve.Utilities.Stores.Async;

/// <summary>One store's schema state.</summary>
/// <param name="Target">The store.</param>
/// <param name="Exists">Whether its table or collection exists.</param>
/// <param name="Indexes">Every index version the database tracks for it, declared or not.</param>
public sealed record StoreStatus(StoreTarget Target, bool Exists, IReadOnlyList<IndexStatus> Indexes)
{
    /// <summary>Whether the store exists and every declared index is <see cref="IndexState.Ready"/>.</summary>
    public bool IsReady => Exists && Indexes.All(i => !i.Declared || i.State == IndexState.Ready);
}
