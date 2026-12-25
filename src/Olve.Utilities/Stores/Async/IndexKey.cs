namespace Olve.Utilities.Stores.Async;

/// <summary>
/// An encoded index key: one <see cref="IndexValue"/> per column, in column order. A single-column key is held
/// inline; a composite key holds an array.
/// </summary>
public readonly struct IndexKey : IEquatable<IndexKey>, IComparable<IndexKey>
{
    private readonly IndexValue _single;
    private readonly IndexValue[]? _values;

    /// <summary>Creates a single-column key.</summary>
    public IndexKey(IndexValue value)
    {
        _single = value;
        _values = null;
        Count = 1;
    }

    /// <summary>Creates a key of <paramref name="values"/>, one per column; empty for an index without a key.</summary>
    public IndexKey(params ReadOnlySpan<IndexValue> values)
    {
        if (values.Length == 1)
        {
            _single = values[0];
            _values = null;
        }
        else
        {
            _single = default;
            _values = values.ToArray();
        }

        Count = values.Length;
    }

    /// <summary>The key of an index without key columns, such as an <see cref="OrderedView{T,TSort}"/>.</summary>
    public static IndexKey Empty => new([]);

    /// <summary>The number of columns.</summary>
    public int Count { get; }

    /// <summary>The value of column <paramref name="index"/>.</summary>
    public IndexValue this[int index] =>
        _values is null
            ? index == 0 && Count == 1 ? _single : throw new ArgumentOutOfRangeException(nameof(index))
            : _values[index];

    /// <summary>Compares column by column in <see cref="IndexValue"/> order; a shorter key sorts first.</summary>
    public int CompareTo(IndexKey other)
    {
        var length = Math.Min(Count, other.Count);
        for (var i = 0; i < length; i++)
        {
            var c = this[i].CompareTo(other[i]);
            if (c != 0) return c;
        }

        return Count.CompareTo(other.Count);
    }

    /// <inheritdoc />
    public bool Equals(IndexKey other)
    {
        if (Count != other.Count) return false;
        for (var i = 0; i < Count; i++)
        {
            if (this[i] != other[i]) return false;
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is IndexKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        for (var i = 0; i < Count; i++) hash.Add(this[i]);
        return hash.ToHashCode();
    }

    /// <summary>Compares two keys for equality.</summary>
    public static bool operator ==(IndexKey left, IndexKey right) => left.Equals(right);

    /// <summary>Compares two keys for inequality.</summary>
    public static bool operator !=(IndexKey left, IndexKey right) => !left.Equals(right);

    /// <summary>Whether <paramref name="left"/> sorts before <paramref name="right"/>.</summary>
    public static bool operator <(IndexKey left, IndexKey right) => left.CompareTo(right) < 0;

    /// <summary>Whether <paramref name="left"/> sorts after <paramref name="right"/>.</summary>
    public static bool operator >(IndexKey left, IndexKey right) => left.CompareTo(right) > 0;

    /// <summary>Whether <paramref name="left"/> sorts before or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(IndexKey left, IndexKey right) => left.CompareTo(right) <= 0;

    /// <summary>Whether <paramref name="left"/> sorts after or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(IndexKey left, IndexKey right) => left.CompareTo(right) >= 0;
}
