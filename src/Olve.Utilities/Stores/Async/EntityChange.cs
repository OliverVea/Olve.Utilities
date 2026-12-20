namespace Olve.Utilities.Stores.Async;

/// <summary>
/// One entity's committed change, reported by <see cref="IAsyncEntityStore{T,TId}.Changed"/>.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="Id">The entity's id.</param>
/// <param name="Before">The value this write replaced or removed; <see langword="null"/> when added.</param>
/// <param name="After">The value committed; <see langword="null"/> when deleted.</param>
/// <param name="Version">
/// A number from one sequence per store and segment, drawn by every committed change, deletes included: the
/// in-memory store's counter, a counter row in SQLite's write transaction, a PostgreSQL sequence, a counter
/// document in MongoDB from which each write call reserves a block of numbers. For one entity it increases with every change, across a delete and a re-add,
/// so a consumer that receives changes out of order keeps the highest version per id and never mistakes an old
/// value for a new one. It is not dense and, across entities, not commit order on PostgreSQL (two transactions can
/// commit in the opposite order of their sequence numbers).
/// </param>
/// <typeparam name="T">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
public readonly record struct EntityChange<T, TId>(EntityChangeKind Kind, TId Id, T? Before, T? After, long Version)
    where T : class;
