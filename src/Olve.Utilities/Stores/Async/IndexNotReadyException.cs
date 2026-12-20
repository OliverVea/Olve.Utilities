namespace Olve.Utilities.Stores.Async;

/// <summary>
/// A query used an index that is not <see cref="IndexState.Ready"/>, so its answer could be incomplete or stale. A deployment state, not a domain outcome, so it is thrown rather than
/// returned: e.g. "Index 'runs.active' (version 3fa2c1d0) is building: backfill 40% done."
/// </summary>
public sealed class IndexNotReadyException : Exception
{
    /// <summary>Creates the exception.</summary>
    public IndexNotReadyException(string message) : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public IndexNotReadyException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public IndexNotReadyException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
