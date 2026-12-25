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
    /// A GUID, stored by the SQLite backend as BLOB(16) of <c>ToByteArray(bigEndian: true)</c>, whose byte order
    /// equals <see cref="System.Guid.CompareTo(System.Guid)"/>, the in-memory order. Ids and tie-breaks order the
    /// same way on both; later backends must keep that order.
    /// </summary>
    Guid,

    /// <summary>A boolean, false before true.</summary>
    Boolean,
}
