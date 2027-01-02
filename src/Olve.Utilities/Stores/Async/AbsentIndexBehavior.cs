namespace Olve.Utilities.Stores.Async;

/// <summary>What <see cref="IAsyncEntityStoreProvider.OpenAsync{T,TId}"/> does when the store or a declared index is absent.</summary>
public enum AbsentIndexBehavior : byte
{
    /// <summary>Throw <see cref="StoreSchemaNotReadyException"/> at once, naming what is missing.</summary>
    Fail,

    /// <summary>
    /// Wait until a schema manager has created it, up to <see cref="StoreOpenOptions.WaitTimeout"/>, then throw.
    /// For deployments where the manager runs as a separate job.
    /// </summary>
    Wait,
}
