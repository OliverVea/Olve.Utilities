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
        string keyCodecIdentity,
        string? sortCodecIdentity,
        bool isPartial,
        string keyExpression,
        string? sortExpression,
        string? filterExpression)
    {
        StoreNames.Validate(name, 32, "Index", nameof(name));
        if (manualVersion is < 1)
            throw new ArgumentOutOfRangeException(nameof(manualVersion), manualVersion, "A manual version must be at least 1.");
        if (manualVersion is null)
        {
            RequireLambda(name, keyExpression, "key");
            RequireLambda(name, sortExpression, "sort");
            RequireLambda(name, filterExpression, "includeWhen");
        }

        Name = name;
        ManualVersion = manualVersion;
        IsUnique = isUnique;
        KeyKinds = keyKinds;
        SortKinds = sortKinds;
        KeyCodecIdentity = keyCodecIdentity;
        SortCodecIdentity = sortCodecIdentity;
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
    /// Identifies what this index computes, as 8 hex characters: a SHA-256 over the column kinds, the codec
    /// identities (<see cref="IndexKeyCodec{TKey}.Identity"/>), uniqueness and either the
    /// <see cref="ManualVersion"/> or the selector and filter source text. The source text is captured at compile
    /// time and normalised by collapsing whitespace outside string and character literals.
    /// <para>
    /// The fingerprint is part of every physical name of the index (<see cref="StoreNaming"/>), so two versions
    /// of an index are two sets of columns: old and new code can run side by side during a deploy without
    /// overwriting each other.
    /// </para>
    /// <para>
    /// What it can't see: a change inside a member the selector calls (<c>r =&gt; r.IsActive</c> when the body of
    /// <c>IsActive</c> changes), or a change in what a custom codec does without a change of its identity. The
    /// schema manager's sampled verification checks for those; it is a check, not a guarantee. What changes it
    /// without a change of meaning: renaming a lambda parameter, which costs a rebuild and nothing else.
    /// </para>
    /// </summary>
    public string Fingerprint { get; }

    /// <summary>
    /// The prefix of this index version's columns: <c>ix_&lt;name&gt;_&lt;fingerprint&gt;</c>, at most 44 characters.
    /// Columns are scoped to their table, so the store is not part of it; the database index name is
    /// (<see cref="StoreNaming.IndexName"/>).
    /// </summary>
    public string ColumnPrefix => $"ix_{Name}_{Fingerprint}";

    /// <summary>Whether no two included entities may share a key (key and sort key together, when ordered).</summary>
    public bool IsUnique { get; }

    /// <summary>The column kinds of the equality key; empty for an <see cref="OrderedView{T,TSort}"/>.</summary>
    public ImmutableArray<IndexValueKind> KeyKinds { get; }

    /// <summary>The column kinds of the sort key; empty for an unordered <see cref="EntityIndex{T,TKey}"/>.</summary>
    public ImmutableArray<IndexValueKind> SortKinds { get; }

    /// <summary>The identity of the key codec; empty for an ordered view.</summary>
    public string KeyCodecIdentity { get; }

    /// <summary>The identity of the sort codec, or <see langword="null"/> for an unordered index.</summary>
    public string? SortCodecIdentity { get; }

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

    // A selector passed as a variable or method group is captured as its name, so editing its body would never
    // change the fingerprint. Refuse it unless a manual version takes responsibility.
    private static void RequireLambda(string index, string? expression, string what)
    {
        if (string.IsNullOrEmpty(expression)) return;
        if (expression.Contains("=>", StringComparison.Ordinal) ||
            expression.TrimStart().StartsWith("delegate", StringComparison.Ordinal)) return;

        throw new ArgumentException(
            $"The {what} selector of index '{index}' is '{expression}', a variable or method group: its source is not " +
            "visible, so the index cannot fingerprint it. Pass a lambda, or pass 'version:' and raise it whenever " +
            "the selector changes.", what);
    }

    private string ComputeFingerprint()
    {
        var text = new StringBuilder()
            .Append(string.Join(',', KeyKinds)).Append('|')
            .Append(string.Join(',', SortKinds)).Append('|')
            .Append(KeyCodecIdentity).Append('|')
            .Append(SortCodecIdentity).Append('|')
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

    // Formatting must not make a new index, but a literal's content must: collapse each run of whitespace to one
    // space outside string and character literals, and copy literals as they are. Handles regular ("…" with \
    // escapes), verbatim (@"…" with "" escapes), raw ("""…""") and character ('…') literals; interpolation holes
    // are copied verbatim with their literal, which is conservative (a reformatted hole changes the fingerprint).
    internal static string Normalize(string? expression)
    {
        if (string.IsNullOrEmpty(expression)) return "";

        var result = new StringBuilder(expression.Length);
        var pendingSpace = false;
        var i = 0;
        while (i < expression.Length)
        {
            var c = expression[i];
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = result.Length > 0;
                i++;
                continue;
            }

            if (pendingSpace)
            {
                result.Append(' ');
                pendingSpace = false;
            }

            var literalEnd = LiteralEnd(expression, i);
            result.Append(expression, i, literalEnd - i);
            i = literalEnd;
        }

        return result.ToString();
    }

    // Returns the index after the literal starting at start, or start + 1 when no literal starts there.
    private static int LiteralEnd(string s, int start)
    {
        var i = start;
        while (i < s.Length && s[i] is '$' or '@') i++; // prefixes: $, @, $@, @$, $$…
        if (i >= s.Length || s[i] is not ('"' or '\'')) return start + 1;

        var verbatim = s.AsSpan(start, i - start).Contains('@');
        var quote = s[i];

        if (quote == '"' && s.AsSpan(i).StartsWith("\"\"\""))
        {
            var quotes = 0;
            while (i + quotes < s.Length && s[i + quotes] == '"') quotes++;
            var close = s.IndexOf(new string('"', quotes), i + quotes, StringComparison.Ordinal);
            return close < 0 ? s.Length : close + quotes;
        }

        i++;
        while (i < s.Length)
        {
            if (!verbatim && s[i] == '\\') { i += 2; continue; }
            if (s[i] == quote)
            {
                if (verbatim && i + 1 < s.Length && s[i + 1] == quote) { i += 2; continue; }
                return i + 1;
            }
            i++;
        }

        return s.Length;
    }
}
