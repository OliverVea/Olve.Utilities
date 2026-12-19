using System.Collections.Immutable;
using Olve.Utilities.Ids;

namespace Olve.Utilities.Stores.Async;

/// <summary>Built-in <see cref="IndexKeyCodec{TKey}"/>s for common key types, and composites of them.</summary>
public static class IndexKeyCodecs
{
    /// <summary>Strings, ordered by code point.</summary>
    public static IndexKeyCodec<string> String { get; } =
        Single(IndexValueKind.String, IndexValue.FromString, v => v.AsString);

    /// <summary>32-bit integers, stored as <see cref="IndexValueKind.Int64"/>.</summary>
    public static IndexKeyCodec<int> Int32 { get; } =
        Single(IndexValueKind.Int64, v => IndexValue.FromInt64(v), v => checked((int)v.AsInt64));

    /// <summary>64-bit integers.</summary>
    public static IndexKeyCodec<long> Int64 { get; } =
        Single(IndexValueKind.Int64, IndexValue.FromInt64, v => v.AsInt64);

    /// <summary>Doubles.</summary>
    public static IndexKeyCodec<double> Double { get; } =
        Single(IndexValueKind.Double, IndexValue.FromDouble, v => v.AsDouble);

    /// <summary>Booleans.</summary>
    public static IndexKeyCodec<bool> Boolean { get; } =
        Single(IndexValueKind.Boolean, IndexValue.FromBoolean, v => v.AsBoolean);

    /// <summary>GUIDs. Keys only: their order differs between backends.</summary>
    public static IndexKeyCodec<Guid> Guid { get; } =
        Single(IndexValueKind.Guid, IndexValue.FromGuid, v => v.AsGuid);

    /// <summary>
    /// Points in time as UTC ticks (<see cref="IndexValueKind.Int64"/>), ordered chronologically. The offset is
    /// not kept: a decoded value is in UTC.
    /// </summary>
    public static IndexKeyCodec<DateTimeOffset> DateTimeOffset { get; } =
        Single(IndexValueKind.Int64, v => IndexValue.FromInt64(v.UtcTicks),
            v => new DateTimeOffset(v.AsInt64, TimeSpan.Zero));

    /// <summary><see cref="Id"/>s, as their GUID.</summary>
    public static IndexKeyCodec<Id> Id { get; } =
        Single(IndexValueKind.Guid, v => IndexValue.FromGuid(v.Value), v => new Id(v.AsGuid));

    /// <summary><see cref="Id{T}"/>s, as their GUID.</summary>
    public static IndexKeyCodec<Id<T>> IdOf<T>() =>
        Single(IndexValueKind.Guid, v => IndexValue.FromGuid(v.Value.Value), v => new Id<T>(new Id(v.AsGuid)));

    /// <summary>
    /// Enum values, stored by name (<see cref="IndexValueKind.String"/>) so reordering or renumbering members does
    /// not silently change stored keys. Renaming a member does: bump the index version.
    /// </summary>
    public static IndexKeyCodec<TEnum> Enum<TEnum>()
        where TEnum : struct, Enum =>
        Single(IndexValueKind.String, v => IndexValue.FromString(v.ToString()),
            v => System.Enum.Parse<TEnum>(v.AsString));

    /// <summary>A two-column key, compared column by column.</summary>
    public static IndexKeyCodec<(T1, T2)> Composite<T1, T2>(IndexKeyCodec<T1> first, IndexKeyCodec<T2> second) =>
        new CompositeCodec<T1, T2>(first, second);

    /// <summary>
    /// A single-column codec from an encode and a decode function, for an app's own key type (e.g. a typed
    /// string id).
    /// </summary>
    public static IndexKeyCodec<TKey> Single<TKey>(
        IndexValueKind kind, Func<TKey, IndexValue> encode, Func<IndexValue, TKey> decode) =>
        new SingleCodec<TKey>(kind, encode, decode);

    private sealed class SingleCodec<TKey>(
        IndexValueKind kind, Func<TKey, IndexValue> encode, Func<IndexValue, TKey> decode) : IndexKeyCodec<TKey>
    {
        public override ImmutableArray<IndexValueKind> Kinds { get; } = [kind];

        public override IndexKey Encode(TKey key) => new(encode(key));

        public override TKey Decode(IndexKey key) => decode(key[0]);
    }

    private sealed class CompositeCodec<T1, T2>(IndexKeyCodec<T1> first, IndexKeyCodec<T2> second)
        : IndexKeyCodec<(T1, T2)>
    {
        public override ImmutableArray<IndexValueKind> Kinds { get; } = [.. first.Kinds, .. second.Kinds];

        public override IndexKey Encode((T1, T2) key)
        {
            var a = first.Encode(key.Item1);
            var b = second.Encode(key.Item2);
            Span<IndexValue> values = new IndexValue[a.Count + b.Count];
            for (var i = 0; i < a.Count; i++) values[i] = a[i];
            for (var i = 0; i < b.Count; i++) values[a.Count + i] = b[i];
            return new IndexKey(values);
        }

        public override (T1, T2) Decode(IndexKey key)
        {
            var split = first.Kinds.Length;
            Span<IndexValue> a = new IndexValue[split];
            Span<IndexValue> b = new IndexValue[key.Count - split];
            for (var i = 0; i < a.Length; i++) a[i] = key[i];
            for (var i = 0; i < b.Length; i++) b[i] = key[split + i];
            return (first.Decode(new IndexKey(a)), second.Decode(new IndexKey(b)));
        }
    }
}
