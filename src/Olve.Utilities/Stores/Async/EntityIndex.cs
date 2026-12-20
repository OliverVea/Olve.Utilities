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
        IdentityHash = ComputeIdentityHash();
        Fingerprint = IdentityHash[..16];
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
    /// Identifies what this index computes, as 16 hex characters (64 bits): the start of <see cref="IdentityHash"/>,
    /// a SHA-256 over the column kinds, the codec identities (<see cref="IndexKeyCodec{TKey}.Identity"/>),
    /// uniqueness and either the <see cref="ManualVersion"/> or the selector and filter source text. The source text
    /// is captured at compile time and tokenized: comments and whitespace between tokens are dropped, literals
    /// (including literals inside interpolation holes) are kept as written.
    /// <para>
    /// The fingerprint is part of every physical name of the index (<see cref="StoreNaming"/>), so two versions
    /// of an index are two sets of columns: old and new code can run side by side during a deploy without
    /// overwriting each other.
    /// </para>
    /// <para>
    /// What it can't see: a change inside a member the selector calls (<c>r =&gt; r.IsActive</c> when the body of
    /// <c>IsActive</c> changes), the value of a captured variable or static field (<c>r =&gt; r.A &gt; cut</c> when
    /// <c>cut</c> changes), or a change in what a custom codec does without a change of its identity. The schema
    /// manager's sampled verification checks for those; it is a check, not a guarantee. Whitespace and comments
    /// don't change it. What changes it without a change of meaning: renaming a lambda parameter, or adding
    /// redundant parentheses, which cost a rebuild and nothing else.
    /// </para>
    /// </summary>
    public string Fingerprint { get; }

    /// <summary>
    /// The full SHA-256 (64 hex characters) the <see cref="Fingerprint"/> is cut from. The schema manager stores it
    /// with each index version and refuses a declared index whose fingerprint matches a stored version but whose
    /// identity hash doesn't, so even a 64-bit collision can't make two definitions share columns.
    /// </summary>
    public string IdentityHash { get; }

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

    // A selector passed as a variable, a method group or a call (Wrap(r => …)) is captured as text that hides the
    // logic, so editing it would never change the fingerprint. Accept only an expression that is itself a lambda or
    // an anonymous method, unless a manual version takes responsibility.
    private static void RequireLambda(string index, string? expression, string what)
    {
        if (string.IsNullOrEmpty(expression) || IsLambda(expression)) return;

        throw new ArgumentException(
            $"The {what} selector of index '{index}' is '{expression}', which is not a lambda: a variable, method " +
            "group or call hides the selector's logic, so the index cannot fingerprint it. Pass a lambda, or pass " +
            "'version:' and raise it whenever the selector changes.", what);
    }

    internal static bool IsLambda(string expression)
    {
        var s = expression.AsSpan().Trim();
        foreach (var modifier in (ReadOnlySpan<string>)["static ", "async "])
            if (s.StartsWith(modifier, StringComparison.Ordinal)) s = s[modifier.Length..].TrimStart();

        if (s.StartsWith("delegate", StringComparison.Ordinal)) return true;

        int end;
        if (s.Length > 0 && s[0] == '(')
        {
            var text = s.ToString();
            var depth = 0;
            end = -1;
            for (var i = 0; i < text.Length;)
            {
                if (text[i] == '(') depth++;
                else if (text[i] == ')' && --depth == 0) { end = i + 1; break; }
                i = LiteralEnd(text, i);
            }

            if (end < 0) return false;
        }
        else
        {
            end = 0;
            while (end < s.Length && IsWordChar(s[end])) end++;
            if (end == 0) return false;
        }

        return s[end..].TrimStart().StartsWith("=>", StringComparison.Ordinal);
    }

    private string ComputeIdentityHash()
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

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    // Formatting and comments must not make a new index, but a literal's content must. Outside literals, comments
    // are dropped and whitespace is removed, except that one space is kept where removing it would join two tokens
    // (two identifier characters, or two operator characters such as "> =" against ">="). Literals are copied as
    // they are: regular ("…" with \ escapes), verbatim (@"…" with "" escapes), raw ("""…""") and character ('…');
    // interpolation holes are copied with their literal, which is conservative.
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
                pendingSpace = true;
                i++;
                continue;
            }

            if (c == '/' && i + 1 < expression.Length && expression[i + 1] is '/' or '*')
            {
                i = expression[i + 1] == '/'
                    ? LineEnd(expression, i)
                    : BlockCommentEnd(expression, i);
                pendingSpace = true;
                continue;
            }

            if (pendingSpace && result.Length > 0 && WouldJoin(result[^1], c)) result.Append(' ');
            pendingSpace = false;

            var literalEnd = LiteralEnd(expression, i);
            result.Append(expression, i, literalEnd - i);
            i = literalEnd;
        }

        return result.ToString();
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '@';

    private static bool IsOperatorChar(char c) => "+-*/%<>=&|!^~?:.".Contains(c, StringComparison.Ordinal);

    private static bool WouldJoin(char before, char after) =>
        (IsWordChar(before) && IsWordChar(after)) || (IsOperatorChar(before) && IsOperatorChar(after));

    private static int LineEnd(string s, int start)
    {
        var end = s.IndexOf('\n', start);
        return end < 0 ? s.Length : end;
    }

    private static int BlockCommentEnd(string s, int start)
    {
        var end = s.IndexOf("*/", start + 2, StringComparison.Ordinal);
        return end < 0 ? s.Length : end + 2;
    }

    // Returns the index after the literal starting at start, or start + 1 when no literal starts there. In an
    // interpolated literal ($"…", $@"…"), a hole ({…}, not {{) is skipped as code: nested literals inside it are
    // skipped by recursion and braces are counted, so an inner '"' doesn't end the outer literal.
    private static int LiteralEnd(string s, int start)
    {
        var i = start;
        while (i < s.Length && s[i] is '$' or '@') i++; // prefixes: $, @, $@, @$, $$…
        if (i >= s.Length || s[i] is not ('"' or '\'')) return start + 1;

        var prefix = s.AsSpan(start, i - start);
        var verbatim = prefix.Contains('@');
        var interpolated = prefix.Contains('$');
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
            if (interpolated && quote == '"' && s[i] == '{')
            {
                if (i + 1 < s.Length && s[i + 1] == '{') { i += 2; continue; }
                i = HoleEnd(s, i);
                continue;
            }

            if (s[i] == quote)
            {
                if (verbatim && i + 1 < s.Length && s[i + 1] == quote) { i += 2; continue; }
                return i + 1;
            }
            i++;
        }

        return s.Length;
    }

    // Returns the index after the interpolation hole whose '{' is at start.
    private static int HoleEnd(string s, int start)
    {
        var depth = 0;
        var i = start;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '{') depth++;
            else if (c == '}' && --depth == 0) return i + 1;
            i = c is '{' or '}' ? i + 1 : LiteralEnd(s, i);
        }

        return s.Length;
    }
}
