namespace Olve.Utilities.Stores.Async;

/// <summary>The scalar types an index column can hold. Every backend stores each one natively.</summary>
public enum IndexValueKind : byte
{
    /// <summary>A 64-bit integer (SQLite INTEGER, PostgreSQL bigint, BSON int64). Ordered numerically.</summary>
    Int64 = 1,

    /// <summary>A 64-bit float (SQLite REAL, PostgreSQL double precision, BSON double). Ordered numerically.</summary>
    Double,

    /// <summary>
    /// A string, ordered by Unicode code point (SQLite BINARY collation, PostgreSQL <c>COLLATE "C"</c>, MongoDB's
    /// default simple collation), the same on every backend.
    /// </summary>
    String,

    /// <summary>
    /// A GUID (SQLite BLOB(16), PostgreSQL uuid, BSON binary subtype 4). Equality is the same everywhere; the
    /// order is consistent within a backend but differs between backends, so use it as a key, not to sort by.
    /// </summary>
    Guid,

    /// <summary>A boolean, false before true.</summary>
    Boolean,
}
