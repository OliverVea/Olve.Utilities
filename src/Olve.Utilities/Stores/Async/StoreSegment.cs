using Olve.Utilities.Lookup;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// Names one segment of a store: separate storage under the same schema, e.g. per tenant. The default segment
/// has no name and is the store itself.
/// </summary>
public readonly record struct StoreSegment
{
    /// <summary>Names a segment: lower-case letters, digits and '_', starting with a letter, at most 32 characters.</summary>
    public StoreSegment(string name)
    {
        if (!StoreNames.IsValid(name, 32))
            throw new ArgumentException(
                $"Segment name '{name}' must be 1-32 characters of lower-case letters, digits and '_', starting with a letter.", nameof(name));
        Name = name;
    }

    /// <summary>The segment name, or <see langword="null"/> for the default segment.</summary>
    public string? Name { get; }
}
