namespace Olve.Utilities.Stores.Async;

/// <summary>
/// One encoded index column value: what a <see cref="IndexKeyCodec{TKey}"/> turns a typed key into, and all a
/// backend ever sees of it. An unboxed struct, so encoding a key allocates nothing.
/// <para>
/// Its order (<see cref="CompareTo"/>) is the order every backend uses: numbers numerically, strings by Unicode
/// code point (not .NET's UTF-16 ordinal order, which differs for characters outside the Basic Multilingual Plane),
/// false before true. GUIDs compare by <see cref="System.Guid.CompareTo(System.Guid)"/>, which equals comparing
/// <c>ToByteArray(bigEndian: true)</c> byte by byte: the SQLite backend stores GUIDs as those 16 bytes, so in-memory
/// and SQLite agree (later backends must store GUIDs in a form with the same order). Values of different kinds
/// order by kind.
/// </para>
/// </summary>
public readonly struct IndexValue : IEquatable<IndexValue>, IComparable<IndexValue>
{
    private readonly long _bits;
    private readonly Guid _guid;
    private readonly string? _string;

    private IndexValue(IndexValueKind kind, long bits, Guid guid, string? text)
    {
        Kind = kind;
        _bits = bits;
        _guid = guid;
        _string = text;
    }

    /// <summary>The kind of value held.</summary>
    public IndexValueKind Kind { get; }

    /// <summary>Creates an <see cref="IndexValueKind.Int64"/> value.</summary>
    public static IndexValue FromInt64(long value) => new(IndexValueKind.Int64, value, default, null);

    /// <summary>
    /// Creates an <see cref="IndexValueKind.Double"/> value. -0.0 becomes 0.0, as SQL compares them equal. NaN is
    /// refused: SQLite stores it as NULL and the backends disagree on how it orders.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="value"/> is NaN.</exception>
    public static IndexValue FromDouble(double value)
    {
        if (double.IsNaN(value)) throw new ArgumentException("NaN can't be an index key.", nameof(value));
        if (value == 0) value = 0; // folds -0.0 into 0.0
        return new(IndexValueKind.Double, BitConverter.DoubleToInt64Bits(value), default, null);
    }

    /// <summary>Creates an <see cref="IndexValueKind.String"/> value.</summary>
    public static IndexValue FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new(IndexValueKind.String, 0, default, value);
    }

    /// <summary>Creates an <see cref="IndexValueKind.Guid"/> value.</summary>
    public static IndexValue FromGuid(Guid value) => new(IndexValueKind.Guid, 0, value, null);

    /// <summary>Creates an <see cref="IndexValueKind.Boolean"/> value.</summary>
    public static IndexValue FromBoolean(bool value) => new(IndexValueKind.Boolean, value ? 1 : 0, default, null);

    /// <summary>The value as a 64-bit integer; valid when <see cref="Kind"/> is <see cref="IndexValueKind.Int64"/>.</summary>
    public long AsInt64 => Kind == IndexValueKind.Int64 ? _bits : throw WrongKind(IndexValueKind.Int64);

    /// <summary>The value as a double; valid when <see cref="Kind"/> is <see cref="IndexValueKind.Double"/>.</summary>
    public double AsDouble =>
        Kind == IndexValueKind.Double ? BitConverter.Int64BitsToDouble(_bits) : throw WrongKind(IndexValueKind.Double);

    /// <summary>The value as a string; valid when <see cref="Kind"/> is <see cref="IndexValueKind.String"/>.</summary>
    public string AsString => Kind == IndexValueKind.String ? _string! : throw WrongKind(IndexValueKind.String);

    /// <summary>The value as a GUID; valid when <see cref="Kind"/> is <see cref="IndexValueKind.Guid"/>.</summary>
    public Guid AsGuid => Kind == IndexValueKind.Guid ? _guid : throw WrongKind(IndexValueKind.Guid);

    /// <summary>The value as a boolean; valid when <see cref="Kind"/> is <see cref="IndexValueKind.Boolean"/>.</summary>
    public bool AsBoolean => Kind == IndexValueKind.Boolean ? _bits != 0 : throw WrongKind(IndexValueKind.Boolean);

    /// <inheritdoc />
    public int CompareTo(IndexValue other)
    {
        if (Kind != other.Kind) return Kind.CompareTo(other.Kind);
        return Kind switch
        {
            IndexValueKind.Int64 or IndexValueKind.Boolean => _bits.CompareTo(other._bits),
            IndexValueKind.Double => AsDouble.CompareTo(other.AsDouble),
            IndexValueKind.String => CompareCodePoints(_string!, other._string!),
            IndexValueKind.Guid => _guid.CompareTo(other._guid),
            _ => 0,
        };
    }

    // Code point order: equal to ordinal order except where a surrogate pair meets a code unit at or above U+E000.
    private static int CompareCodePoints(string a, string b)
    {
        var length = Math.Min(a.Length, b.Length);
        for (var i = 0; i < length; i++)
        {
            var x = a[i];
            var y = b[i];
            if (x == y) continue;
            if (char.IsSurrogate(x) != char.IsSurrogate(y)) return char.IsSurrogate(x) ? 1 : -1;
            return x.CompareTo(y);
        }

        return a.Length.CompareTo(b.Length);
    }

    /// <inheritdoc />
    public bool Equals(IndexValue other) =>
        Kind == other.Kind && _bits == other._bits && _guid == other._guid &&
        string.Equals(_string, other._string, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is IndexValue other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Kind, _bits, _guid, _string);

    /// <summary>Compares two values for equality.</summary>
    public static bool operator ==(IndexValue left, IndexValue right) => left.Equals(right);

    /// <summary>Compares two values for inequality.</summary>
    public static bool operator !=(IndexValue left, IndexValue right) => !left.Equals(right);

    private InvalidOperationException WrongKind(IndexValueKind expected) =>
        new($"Index value is {Kind}, not {expected}.");

    /// <summary>Whether <paramref name="left"/> sorts before <paramref name="right"/>.</summary>
    public static bool operator <(IndexValue left, IndexValue right) => left.CompareTo(right) < 0;

    /// <summary>Whether <paramref name="left"/> sorts after <paramref name="right"/>.</summary>
    public static bool operator >(IndexValue left, IndexValue right) => left.CompareTo(right) > 0;

    /// <summary>Whether <paramref name="left"/> sorts before or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(IndexValue left, IndexValue right) => left.CompareTo(right) <= 0;

    /// <summary>Whether <paramref name="left"/> sorts after or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(IndexValue left, IndexValue right) => left.CompareTo(right) >= 0;
}
