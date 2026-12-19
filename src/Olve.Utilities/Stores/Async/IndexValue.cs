namespace Olve.Utilities.Stores.Async;

/// <summary>
/// One encoded index column value: what a <see cref="IndexKeyCodec{TKey}"/> turns a typed key into, and all a
/// backend ever sees of it. An unboxed struct, so encoding a key allocates nothing.
/// </summary>
public readonly struct IndexValue : IEquatable<IndexValue>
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

    /// <summary>Creates an <see cref="IndexValueKind.Double"/> value.</summary>
    public static IndexValue FromDouble(double value) =>
        new(IndexValueKind.Double, BitConverter.DoubleToInt64Bits(value), default, null);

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
}
