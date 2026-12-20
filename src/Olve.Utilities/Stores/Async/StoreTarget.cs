namespace Olve.Utilities.Stores.Async;

/// <summary>One store a schema manager manages: a schema in a segment.</summary>
/// <param name="Schema">The schema.</param>
/// <param name="Segment">The segment; the default segment unless named.</param>
public sealed record StoreTarget(IEntitySchema Schema, StoreSegment Segment = default);
