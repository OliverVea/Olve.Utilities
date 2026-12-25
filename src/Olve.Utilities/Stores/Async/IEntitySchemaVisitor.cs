using Olve.Utilities.Lookup;

namespace Olve.Utilities.Stores.Async;

/// <summary>Receives the typed schema behind an <see cref="IEntitySchema"/>.</summary>
/// <typeparam name="TResult">What the visit returns.</typeparam>
public interface IEntitySchemaVisitor<out TResult>
{
    /// <summary>Visits <paramref name="schema"/>.</summary>
    TResult Visit<T, TId>(EntitySchema<T, TId> schema)
        where T : class, IHasId<TId>
        where TId : notnull;
}
