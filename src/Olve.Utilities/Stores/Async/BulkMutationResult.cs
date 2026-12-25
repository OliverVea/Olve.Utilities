namespace Olve.Utilities.Stores.Async;

/// <summary>
/// What <see cref="IAsyncEntityStore{T,TId}.MutateWhereAsync"/> did, so a failure is never silent: how many
/// entities it changed, how many the delegate declined, how many failed in the store, and a bounded sample of the
/// failures with their problems.
/// </summary>
/// <param name="Committed">Changes that committed (an entity moved ahead of the cursor and changed again counts twice).</param>
/// <param name="Declined">Entities the delegate declined by returning a failed result; intentional, so not sampled.</param>
/// <param name="Failed">
/// Entities the store could not write: a unique violation, an invalid key, a key refused by a unique index that is
/// not ready, or a retry budget exhausted by concurrent writers. The pass continues past them.
/// </param>
/// <param name="FailureSample">
/// The first <see cref="MaxFailureSample"/> failures in pass order, each with its id and problem; <see cref="Failed"/>
/// gives the total.
/// </param>
/// <typeparam name="TId">The identifier type.</typeparam>
public sealed record BulkMutationResult<TId>(
    long Committed,
    long Declined,
    long Failed,
    IReadOnlyList<EntityFailure<TId>> FailureSample)
    where TId : notnull
{
    /// <summary>The most failures kept in <see cref="FailureSample"/>.</summary>
    public const int MaxFailureSample = 100;

    /// <summary>Whether any entity failed in the store; see <see cref="FailureSample"/>.</summary>
    public bool HasFailures => Failed > 0;
}
