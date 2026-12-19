namespace Olve.Utilities.Stores.Async;

/// <summary>What a committed write did to one entity.</summary>
public enum EntityChangeKind : byte
{
    /// <summary>The entity was not present and now is.</summary>
    Added,

    /// <summary>The entity was present and now has a different value.</summary>
    Updated,

    /// <summary>The entity was present and now is not.</summary>
    Deleted,
}
