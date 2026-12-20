using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// What every index is, independent of the entity type: the metadata a schema manager tracks in the database.
/// See <see cref="EntityIndex{T}"/> for how indexes are declared and used.
/// </summary>
public abstract class EntityIndex
{
    private protected EntityIndex(
        string name,
        int? manualVersion,
        bool isUnique,
        ImmutableArray<IndexValueKind> keyKinds,
        ImmutableArray<IndexValueKind> sortKinds,
        bool isPartial,
        string keyExpression,
        string? sortExpression,
        string? filterExpression)
    {
        if (!StoreNames.IsValid(name, 32))
            throw new ArgumentException(
                $"Index name '{name}' must be 1-32 characters of lower-case letters, digits and '_', starting with a letter.",
                nameof(name));
        if (manualVersion is < 1)
            throw new ArgumentOutOfRangeException(nameof(manualVersion), manualVersion, "A manual version must be at least 1.");

        Name = name;
        ManualVersion = manualVersion;
        IsUnique = isUnique;
        KeyKinds = keyKinds;
        SortKinds = sortKinds;
        IsPartial = isPartial;
        KeyExpression = keyExpression;
        SortExpression = sortExpression;
        FilterExpression = filterExpression;
        Fingerprint = ComputeFingerprint();
    }

    /// <summary>The index name, unique within its schema.</summary>
    public string Name { get; }

    /// <summary>
    /// The version given by hand, or <see langword="null"/> when <see cref="Fingerprint"/> comes from the
    /// selectors' source. A manual version pins the fingerprint: editing the selectors then changes nothing stored
    /// until the version is raised.
    /// </summary>
    public int? ManualVersion { get; }

    /// <summary>
    /// Identifies what this index computes, as 8 hex characters. Without a <see cref="ManualVersion"/> it is a hash
    /// of the selector and filter source text (captured at compile time, whitespace-normalised), the column kinds
    /// and uniqueness, so editing a selector makes a new index automatically. With one, it is a hash of the
    /// version, kinds and uniqueness.
    /// <para>
    /// The fingerprint is part of the storage names (<see cref="StorageName"/>), so two versions of an index are two
    /// sets of columns: old and new code can run side by side during a deploy without overwriting each other.
    /// It only sees the selector's own text: a change inside a member the selector calls is caught by the schema
    /// manager's sampled verification, not here.
    /// </para>
    /// </summary>
    public string Fingerprint { get; }

    /// <summary>
    /// The prefix of this index version's columns and database index: <c>ix_&lt;name&gt;_&lt;fingerprint&gt;</c>, at
    /// most 44 characters, so a column (<c>…_k0</c>, <c>…_s0</c>) stays well under PostgreSQL's 63-byte limit.
    /// Backends and schema managers take names from here and nowhere else.
    /// </summary>
    public string StorageName => $"ix_{Name}_{Fingerprint}";

    /// <summary>Whether no two included entities may share a key (key and sort key together, when ordered).</summary>
    public bool IsUnique { get; }

    /// <summary>The column kinds of the equality key; empty for an <see cref="OrderedView{T,TSort}"/>.</summary>
    public ImmutableArray<IndexValueKind> KeyKinds { get; }

    /// <summary>The column kinds of the sort key; empty for an unordered <see cref="EntityIndex{T,TKey}"/>.</summary>
    public ImmutableArray<IndexValueKind> SortKinds { get; }

    /// <summary>Whether the index orders its entries by a sort key.</summary>
    public bool IsOrdered => SortKinds.Length > 0;

    /// <summary>Whether the index leaves out entities its filter rejects (a partial index).</summary>
    public bool IsPartial { get; }

    /// <summary>The source text of the key selector, as the compiler captured it; empty for an ordered view.</summary>
    public string KeyExpression { get; }

    /// <summary>The source text of the sort selector, or <see langword="null"/> for an unordered index.</summary>
    public string? SortExpression { get; }

    /// <summary>The source text of the filter, or <see langword="null"/> without one.</summary>
    public string? FilterExpression { get; }

    private string ComputeFingerprint()
    {
        var text = new StringBuilder()
            .Append(string.Join(',', KeyKinds)).Append('|')
            .Append(string.Join(',', SortKinds)).Append('|')
            .Append(IsUnique ? 'u' : '-').Append('|');

        if (ManualVersion is { } version)
            text.Append('v').Append(version);
        else
            text.Append(Normalize(KeyExpression)).Append('|')
                .Append(Normalize(SortExpression)).Append('|')
                .Append(Normalize(FilterExpression));

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
        return Convert.ToHexStringLower(hash.AsSpan(0, 4));
    }

    // Formatting must not make a new index: collapse every run of whitespace to one space.
    private static string Normalize(string? expression) =>
        expression is null ? "" : string.Join(' ', expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
