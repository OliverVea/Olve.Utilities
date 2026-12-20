namespace Olve.Utilities.Stores.Async;

/// <summary>
/// One entity's committed change, reported by <see cref="IAsyncEntityStore{T,TId}.Changed"/>.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="Id">The entity's id.</param>
/// <param name="Before">The value this write replaced or removed; <see langword="null"/> when added.</param>
/// <param name="After">The value committed; <see langword="null"/> when deleted.</param>
/// <param name="Version">
/// A number from one sequence per store and segment, drawn after the read the write is based on, anew for every
/// attempt, by every committed change, deletes included (the in-memory store's counter; in SQLite a counter row
/// bumped inside the write transaction). For one entity it increases with every change, across a delete and a
/// re-add, so a consumer that receives changes out of order keeps the highest version per id and never mistakes an
/// old value for a new one. It is not dense. Across entities it is commit order on the in-memory and SQLite
/// backends; other backends define what they guarantee across entities.
/// </param>
/// <typeparam name="T">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
public readonly record struct EntityChange<T, TId>(EntityChangeKind Kind, TId Id, T? Before, T? After, long Version)
    where T : class;
