namespace Olve.Utilities.Stores.Async;

/// <summary>
/// One entity's committed change, reported by <see cref="IAsyncEntityStore{T,TId}.Changed"/>.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="Id">The entity's id.</param>
/// <param name="Before">The value replaced or removed; <see langword="null"/> when added.</param>
/// <param name="After">The value committed; <see langword="null"/> when deleted.</param>
/// <param name="Version">
/// The entity's version after the write (for a delete, the version it had plus one). It increases with every
/// committed change of the entity, so a consumer that receives changes out of order keeps the highest version per
/// id. It restarts when an entity is deleted and added again.
/// </param>
/// <typeparam name="T">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
public readonly record struct EntityChange<T, TId>(EntityChangeKind Kind, TId Id, T? Before, T? After, long Version)
    where T : class;
