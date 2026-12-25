namespace Olve.Utilities.Stores.Async;

/// <summary>The result of recomputing a sample of one index's rows and comparing them with the stored columns.</summary>
/// <param name="Target">The store.</param>
/// <param name="Index">The index name.</param>
/// <param name="Fingerprint">The index version checked.</param>
/// <param name="Sampled">How many rows were checked.</param>
/// <param name="Mismatched">How many rows' stored values differ from what the selector computes now.</param>
/// <param name="ExampleIds">A few ids of mismatched rows, encoded as text, for the report.</param>
public sealed record IndexVerification(
    StoreTarget Target,
    string Index,
    string Fingerprint,
    int Sampled,
    int Mismatched,
    IReadOnlyList<string> ExampleIds);
