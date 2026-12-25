using Olve.Results;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// A write failed because one of the entity's index keys can't be stored: the selector threw, or the codec refused
/// the value (e.g. a NaN double). Nothing was written.
/// </summary>
public sealed class InvalidIndexKeyProblem : ResultProblem
{
    /// <summary>Creates the problem for <paramref name="indexName"/> in <paramref name="storeName"/>.</summary>
    public InvalidIndexKeyProblem(string storeName, string indexName, string reason)
        : base("Index '{1}' of store '{0}' can't store this entity's key: {2}", storeName, indexName, reason)
    {
        StoreName = storeName;
        IndexName = indexName;
    }

    /// <summary>The store.</summary>
    public string StoreName { get; }

    /// <summary>The index whose key could not be stored.</summary>
    public string IndexName { get; }
}
