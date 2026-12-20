using System.Security.Cryptography;
using System.Text;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// The physical names every backend and schema manager uses, from one place so they cannot disagree. Every name
/// fits PostgreSQL's 63-byte identifier limit (the tightest of the four backends) without truncation, and two
/// different logical names never map to the same physical name.
/// </summary>
public static class StoreNaming
{
    /// <summary>The longest physical identifier produced: PostgreSQL's limit.</summary>
    public const int MaxIdentifierLength = 63;

    /// <summary>
    /// The table (or collection) of <paramref name="store"/> in <paramref name="segment"/>: the store name for the
    /// default segment, <c>&lt;store&gt;__&lt;segment&gt;</c> when that fits in 63 characters, and otherwise
    /// <c>&lt;store&gt;__&lt;segment prefix&gt;__h&lt;10 hex&gt;</c>, a hash of the full pair. Names contain no "__"
    /// of their own, so the short form has exactly one "__" and the hashed form two: they can't collide with each
    /// other or within themselves.
    /// </summary>
    public static string TableName(string store, StoreSegment segment)
    {
        if (segment.Name is not { } name) return store;

        var full = $"{store}__{name}";
        if (full.Length <= MaxIdentifierLength) return full;

        var hash = Hash($"{store}/{name}", 5);
        var prefixLength = Math.Max(0, MaxIdentifierLength - store.Length - 2 - 3 - hash.Length);
        // Stores are at most 40 characters, so at least 8 characters of the segment remain; it starts with a
        // letter, so the prefix is never empty.
        var prefix = name[..Math.Min(prefixLength, name.Length)].TrimEnd('_');
        return $"{store}__{prefix}__h{hash}";
    }

    /// <summary>
    /// The database index of <paramref name="index"/> on <paramref name="table"/>:
    /// <c>ix_&lt;index&gt;_&lt;fingerprint&gt;_&lt;8 hex of the table&gt;</c>, at most 53 characters. SQLite and PostgreSQL
    /// scope index names to the database or schema, so the table must be part of it.
    /// </summary>
    public static string IndexName(string table, EntityIndex index) =>
        $"ix_{index.Name}_{index.Fingerprint}_{Hash(table, 4)}";

    /// <summary>
    /// A column (or document field) of <paramref name="index"/>: <c>ix_&lt;index&gt;_&lt;fingerprint&gt;_k&lt;n&gt;</c> for
    /// key column <paramref name="position"/>, <c>…_s&lt;n&gt;</c> for a sort column. At most 47 characters.
    /// </summary>
    public static string ColumnName(EntityIndex index, bool sortColumn, int position) =>
        $"{index.ColumnPrefix}_{(sortColumn ? 's' : 'k')}{position}";

    private static string Hash(string text, int bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, bytes));
}
