namespace Olve.Utilities.Stores.Async;

/// <summary>
/// A store could not open because its table or collection, or a declared index, is not in place. The message names
/// the store, the segment and each missing index version, and says to run the backend's schema manager.
/// </summary>
public sealed class StoreSchemaNotReadyException : Exception
{
    /// <summary>Creates the exception.</summary>
    public StoreSchemaNotReadyException(string message) : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public StoreSchemaNotReadyException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public StoreSchemaNotReadyException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
