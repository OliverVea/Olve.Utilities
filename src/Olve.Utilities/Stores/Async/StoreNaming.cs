using System.Security.Cryptography;
using System.Text;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// The physical names every backend and schema manager uses, from one place so they cannot disagree; no backend
/// builds a physical name any other way (a PostgreSQL backend adds its sequence names here). Every name fits
/// PostgreSQL's 63-byte identifier limit (the tightest of the four backends) without truncation.
/// <para>
/// Short names map one to one. Long ones end in a truncated SHA-256, so two logical names can, with tiny
/// probability, share a physical name. That is never silent: the schema manager records every table's logical
/// store and segment in its meta records and refuses to create or open a table, or to adopt an index, whose
/// record names a different logical owner.
/// </para>
/// </summary>
public static class StoreNaming
{
    /// <summary>The longest physical identifier produced: PostgreSQL's limit.</summary>
    public const int MaxIdentifierLength = 63;

    /// <summary>
    /// The table (or collection) of <paramref name="store"/> in <paramref name="segment"/>: the store name for the
    /// default segment, <c>&lt;store&gt;__&lt;segment&gt;</c> when that fits in 63 characters, and otherwise
    /// <c>&lt;store&gt;__&lt;segment prefix&gt;__h&lt;10 hex&gt;</c>, 40 bits of a hash of the full pair. Names contain no
    /// "__" of their own, so the short form has exactly one "__" and the hashed form two, and the two forms can't
    /// collide with each other. Two hashed forms collide with probability about n²/2⁴¹ for n long segments of one
    /// store (about 0.27% at 77,000); the meta record check turns that into a refusal, not shared data.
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
    /// <c>ix_&lt;index&gt;_&lt;16 hex of SHA-256(table/fingerprint)&gt;</c>, at most 52 characters. SQLite and
    /// PostgreSQL scope index names to the database or schema, so the table must be part of it. 64 bits make a
    /// collision negligible (about n²/2⁶⁵), and the manager still checks that an existing index of this name
    /// belongs to <paramref name="table"/> and to this index version before treating it as built.
    /// </summary>
    public static string IndexName(string table, EntityIndex index) =>
        $"ix_{index.Name}_{Hash($"{table}/{index.Fingerprint}", 8)}";

    /// <summary>
    /// A column (or document field) of <paramref name="index"/>: <c>ix_&lt;index&gt;_&lt;fingerprint&gt;_k&lt;n&gt;</c> for
    /// key column <paramref name="position"/>, <c>…_s&lt;n&gt;</c> for a sort column. At most 56 characters (with a
    /// 16-hex fingerprint and fewer than 100 columns).
    /// </summary>
    public static string ColumnName(EntityIndex index, bool sortColumn, int position) =>
        $"{index.ColumnPrefix}_{(sortColumn ? 's' : 'k')}{position}";

    private static string Hash(string text, int bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, bytes));
}
