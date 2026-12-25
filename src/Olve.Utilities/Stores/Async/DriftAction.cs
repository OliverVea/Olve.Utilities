namespace Olve.Utilities.Stores.Async;

/// <summary>What a schema manager does when sampled verification finds stored index values that differ from the selector.</summary>
public enum DriftAction : byte
{
    /// <summary>Report the mismatch in the result and change nothing.</summary>
    Report,

    /// <summary>Recompute the index for every row.</summary>
    Rebuild,

    /// <summary>Fail the apply, naming the index and example ids.</summary>
    Fail,
}
