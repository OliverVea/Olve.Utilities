using Olve.Results;

namespace Olve.Utilities.Stores.Async;

/// <summary>One entity a bulk write could not write, and why.</summary>
/// <param name="Id">The entity's id.</param>
/// <param name="Problem">
/// The problem the same single write would have returned, e.g. <see cref="UniqueIndexViolationProblem"/> or
/// <see cref="ConcurrencyConflictProblem"/>.
/// </param>
/// <typeparam name="TId">The identifier type.</typeparam>
public readonly record struct EntityFailure<TId>(TId Id, ResultProblem Problem)
    where TId : notnull;
