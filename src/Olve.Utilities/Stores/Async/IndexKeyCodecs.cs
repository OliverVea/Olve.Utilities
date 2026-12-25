using System.Globalization;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Olve.Utilities.Ids;

namespace Olve.Utilities.Stores.Async;

/// <summary>Built-in <see cref="IndexKeyCodec{TKey}"/>s for common key types, and composites of them.</summary>
public static class IndexKeyCodecs
{
    /// <summary>Strings, ordered by Unicode code point on every backend.</summary>
    public static IndexKeyCodec<string> String { get; } =
        Single("string", IndexValueKind.String, IndexValue.FromString, v => v.AsString);

    /// <summary>32-bit integers, stored as <see cref="IndexValueKind.Int64"/>.</summary>
    public static IndexKeyCodec<int> Int32 { get; } =
        Single("int64", IndexValueKind.Int64, v => IndexValue.FromInt64(v), v => checked((int)v.AsInt64));

    /// <summary>Bytes, stored as <see cref="IndexValueKind.Int64"/>.</summary>
    public static IndexKeyCodec<byte> Byte { get; } =
        Single("int64", IndexValueKind.Int64, v => IndexValue.FromInt64(v), v => checked((byte)v.AsInt64));

    /// <summary>16-bit integers, stored as <see cref="IndexValueKind.Int64"/>.</summary>
    public static IndexKeyCodec<short> Int16 { get; } =
        Single("int64", IndexValueKind.Int64, v => IndexValue.FromInt64(v), v => checked((short)v.AsInt64));

    /// <summary>Unsigned 32-bit integers, stored as <see cref="IndexValueKind.Int64"/>.</summary>
    public static IndexKeyCodec<uint> UInt32 { get; } =
        Single("int64", IndexValueKind.Int64, v => IndexValue.FromInt64(v), v => checked((uint)v.AsInt64));

    /// <summary>64-bit integers.</summary>
    public static IndexKeyCodec<long> Int64 { get; } =
        Single("int64", IndexValueKind.Int64, IndexValue.FromInt64, v => v.AsInt64);

    /// <summary>Floats, stored as <see cref="IndexValueKind.Double"/>. NaN can't be indexed.</summary>
    public static IndexKeyCodec<float> Single32 { get; } =
        Single("double", IndexValueKind.Double, v => IndexValue.FromDouble(v), v => (float)v.AsDouble);

    /// <summary>Doubles. NaN can't be indexed, and -0.0 is stored as 0.0.</summary>
    public static IndexKeyCodec<double> Double { get; } =
        Single("double", IndexValueKind.Double, IndexValue.FromDouble, v => v.AsDouble);

    /// <summary>Booleans.</summary>
    public static IndexKeyCodec<bool> Boolean { get; } =
        Single("boolean", IndexValueKind.Boolean, IndexValue.FromBoolean, v => v.AsBoolean);

    /// <summary>GUIDs. Keys only: their order differs between backends.</summary>
    public static IndexKeyCodec<Guid> Guid { get; } =
        Single("guid", IndexValueKind.Guid, IndexValue.FromGuid, v => v.AsGuid);

    /// <summary>
    /// Points in time as UTC ticks (<see cref="IndexValueKind.Int64"/>), ordered chronologically. The offset is
    /// not kept: a decoded value is in UTC.
    /// </summary>
    public static IndexKeyCodec<DateTimeOffset> DateTimeOffset { get; } =
        Single("utc-ticks", IndexValueKind.Int64, v => IndexValue.FromInt64(v.UtcTicks),
            v => new DateTimeOffset(v.AsInt64, TimeSpan.Zero));

    /// <summary>
    /// <see cref="System.DateTime"/>s as UTC ticks. A local time is converted to UTC; an unspecified one is taken
    /// as UTC. A decoded value has <see cref="DateTimeKind.Utc"/>.
    /// </summary>
    public static IndexKeyCodec<DateTime> DateTime { get; } =
        Single("utc-ticks", IndexValueKind.Int64,
            v => IndexValue.FromInt64((v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v).Ticks),
            v => new DateTime(v.AsInt64, DateTimeKind.Utc));

    /// <summary><see cref="Id"/>s, as their GUID.</summary>
    public static IndexKeyCodec<Id> Id { get; } =
        Single("guid", IndexValueKind.Guid, v => IndexValue.FromGuid(v.Value), v => new Id(v.AsGuid));

    /// <summary><see cref="Id{T}"/>s, as their GUID.</summary>
    public static IndexKeyCodec<Id<T>> IdOf<T>() =>
        Single("guid", IndexValueKind.Guid, v => IndexValue.FromGuid(v.Value.Value), v => new Id<T>(new Id(v.AsGuid)));

    /// <summary>
    /// Enum values, stored by name (<see cref="IndexValueKind.String"/>) so reordering or renumbering members does
    /// not change stored keys. The identity lists the member names, so adding, removing or renaming a member gives
    /// every index on the enum a new fingerprint and a rebuild, instead of stale names in the columns.
    /// </summary>
    public static IndexKeyCodec<TEnum> Enum<TEnum>()
        where TEnum : struct, Enum => new EnumNameCodec<TEnum>();

    /// <summary>
    /// Enum values, stored by their numeric value (<see cref="IndexValueKind.Int64"/>), so they sort in declaration
    /// value order. Pass it as the sort codec of an ordered index on an enum: the default (by name) sorts
    /// alphabetically and is refused there. The identity lists every name and value, so renumbering a member gives
    /// the index a new fingerprint and a rebuild.
    /// </summary>
    public static IndexKeyCodec<TEnum> EnumByValue<TEnum>()
        where TEnum : struct, Enum => new EnumValueCodec<TEnum>();

    // The default sort codec of an ordered index or view: the built-in default, except that an enum's by-name
    // default would sort alphabetically, which no one means by "ordered", so it must be chosen explicitly.
    internal static IndexKeyCodec<TSort> SortCodecOrDefault<TSort>(IndexKeyCodec<TSort>? codec, string index)
    {
        if (codec is not null) return codec;
        var fallback = IndexKeyCodec<TSort>.Default;
        if (fallback.Identity.Contains("enum-name:", StringComparison.Ordinal))
            throw new ArgumentException(
                $"Index '{index}' sorts by an enum. The default enum codec stores names, which sort alphabetically. " +
                "Pass sortCodec: IndexKeyCodecs.EnumByValue<TEnum>() to sort by value, or IndexKeyCodecs.Enum<TEnum>() " +
                "if alphabetical order is what you want.", nameof(codec));
        return fallback;
    }

    /// <summary>A two-column key of two key types that have a <see cref="IndexKeyCodec{TKey}.Default"/>.</summary>
    public static IndexKeyCodec<(T1, T2)> Composite<T1, T2>() =>
        Composite(IndexKeyCodec<T1>.Default, IndexKeyCodec<T2>.Default);

    /// <summary>A two-column key, compared column by column.</summary>
    public static IndexKeyCodec<(T1, T2)> Composite<T1, T2>(IndexKeyCodec<T1> first, IndexKeyCodec<T2> second) =>
        new CompositeCodec<T1, T2>(first, second);

    /// <summary>
    /// A single-column codec from an encode and a decode function, for an app's own key type (e.g. a typed
    /// string id). <paramref name="identity"/> names the encoding; change it whenever the encoding changes.
    /// </summary>
    public static IndexKeyCodec<TKey> Single<TKey>(
        string identity, IndexValueKind kind, Func<TKey, IndexValue> encode, Func<IndexValue, TKey> decode) =>
        new SingleCodec<TKey>(identity, kind, encode, decode);

    /// <summary>
    /// Makes <paramref name="codec"/> the <see cref="IndexKeyCodec{TKey}.Default"/> for <typeparamref name="TKey"/>.
    /// Call it before declaring an index on that key type: in a module initializer, as the Stores source generator
    /// does for tuple keys.
    /// </summary>
    public static void Register<TKey>(IndexKeyCodec<TKey> codec)
    {
        ArgumentNullException.ThrowIfNull(codec);
        Registered<TKey>.Codec = codec;
    }

    internal static class Registered<TKey>
    {
        public static IndexKeyCodec<TKey>? Codec;
    }

    // One resolution per key type, by typeof comparisons the JIT and the AOT compiler fold per instantiation.
    // Enums, Id<T>, ShortId<T> and Nullable<T> are recognised by their Type, then handled without reflection over
    // members: by name for enums, by reinterpreting the same bytes for the id types.
    internal static class BuiltIn<TKey>
    {
        public static readonly IndexKeyCodec<TKey>? Codec = (IndexKeyCodec<TKey>?)Resolve();

        private static object? Resolve()
        {
            var type = typeof(TKey);
            if (Nullable.GetUnderlyingType(type) is { } inner) return ResolveNullable(inner);

            return
                type == typeof(string) ? String :
                type == typeof(bool) ? Boolean :
                type == typeof(Guid) ? Guid :
                type == typeof(byte) ? Byte :
                type == typeof(short) ? Int16 :
                type == typeof(int) ? Int32 :
                type == typeof(long) ? Int64 :
                type == typeof(uint) ? UInt32 :
                type == typeof(float) ? Single32 :
                type == typeof(double) ? Double :
                type == typeof(DateTimeOffset) ? DateTimeOffset :
                type == typeof(DateTime) ? DateTime :
                type == typeof(Id) ? Id :
                type.IsEnum ? new EnumNameCodec<TKey>() :
                IsGeneric(type, typeof(Id<>)) ? new LayoutCodec<TKey, Guid>(Guid) :
                IsGeneric(type, typeof(ShortId<>)) ? new LayoutCodec<TKey, uint>(UInt32) :
                null;
        }

        // TKey is Nullable<inner>. Nullable<X> has the same layout as Nullable<Y> when X and Y have the same size
        // and alignment, so Nullable<Id<T>> is handled as Nullable<Guid>, and so on.
        private static object? ResolveNullable(Type inner) =>
            inner == typeof(bool) ? new NullableLayoutCodec<TKey, bool>(Boolean) :
            inner == typeof(Guid) ? new NullableLayoutCodec<TKey, Guid>(Guid) :
            inner == typeof(byte) ? new NullableLayoutCodec<TKey, byte>(Byte) :
            inner == typeof(short) ? new NullableLayoutCodec<TKey, short>(Int16) :
            inner == typeof(int) ? new NullableLayoutCodec<TKey, int>(Int32) :
            inner == typeof(long) ? new NullableLayoutCodec<TKey, long>(Int64) :
            inner == typeof(uint) ? new NullableLayoutCodec<TKey, uint>(UInt32) :
            inner == typeof(float) ? new NullableLayoutCodec<TKey, float>(Single32) :
            inner == typeof(double) ? new NullableLayoutCodec<TKey, double>(Double) :
            inner == typeof(DateTimeOffset) ? new NullableLayoutCodec<TKey, DateTimeOffset>(DateTimeOffset) :
            inner == typeof(DateTime) ? new NullableLayoutCodec<TKey, DateTime>(DateTime) :
            inner == typeof(Id) || IsGeneric(inner, typeof(Id<>)) ? new NullableLayoutCodec<TKey, Guid>(Guid) :
            IsGeneric(inner, typeof(ShortId<>)) ? new NullableLayoutCodec<TKey, uint>(UInt32) :
            inner.IsEnum ? new NullableEnumNameCodec<TKey>(inner) :
            null;

        private static bool IsGeneric(Type type, Type definition) =>
            type.IsGenericType && type.GetGenericTypeDefinition() == definition;
    }

    private static string EnumIdentity(Type enumType) =>
        $"enum-name:{enumType.FullName}({string.Join(',', System.Enum.GetNames(enumType))})";

    // Enums by name, for an enum type known only as TKey.
    private sealed class EnumNameCodec<TKey> : IndexKeyCodec<TKey>
    {
        public override ImmutableArray<IndexValueKind> Kinds { get; } = [IndexValueKind.String];

        public override string Identity { get; } = EnumIdentity(typeof(TKey));

        public override IndexKey Encode(TKey key) => new(IndexValue.FromString(key!.ToString()!));

        public override TKey Decode(IndexKey key) => (TKey)System.Enum.Parse(typeof(TKey), key[0].AsString);
    }

    private sealed class EnumValueCodec<TEnum> : IndexKeyCodec<TEnum>
        where TEnum : struct, Enum
    {
        public override ImmutableArray<IndexValueKind> Kinds { get; } = [IndexValueKind.Int64];

        public override string Identity { get; } =
            $"enum-value:{typeof(TEnum).FullName}({string.Join(',', System.Enum.GetValues<TEnum>().Select(v => $"{v}={Convert.ToInt64(v, CultureInfo.InvariantCulture)}"))})";

        public override IndexKey Encode(TEnum key) =>
            new(IndexValue.FromInt64(Convert.ToInt64(key, CultureInfo.InvariantCulture)));

        public override TEnum Decode(IndexKey key) => (TEnum)System.Enum.ToObject(typeof(TEnum), key[0].AsInt64);
    }

    // Nullable enums by name: a non-null Nullable<TEnum> boxes to the enum, and unboxes back from it.
    private sealed class NullableEnumNameCodec<TKey>(Type enumType) : IndexKeyCodec<TKey>
    {
        public override ImmutableArray<IndexValueKind> Kinds { get; } = [IndexValueKind.String];

        public override string Identity { get; } = EnumIdentity(enumType);

        public override IndexKey Encode(TKey key) =>
            key is null
                ? throw new ArgumentException("A null key is never indexed; it can't be queried.", nameof(key))
                : new(IndexValue.FromString(key.ToString()!));

        public override TKey Decode(IndexKey key) => (TKey)System.Enum.Parse(enumType, key[0].AsString);
    }

    // A type laid out exactly as TRaw (Id<T> is a struct holding an Id holding a Guid; ShortId<T> holds a uint):
    // reinterpreted, not reflected. The size check guards against a layout change.
    private sealed class LayoutCodec<TKey, TRaw> : IndexKeyCodec<TKey>
        where TRaw : struct
    {
        private readonly IndexKeyCodec<TRaw> _raw;

        public LayoutCodec(IndexKeyCodec<TRaw> raw)
        {
            if (Unsafe.SizeOf<TKey>() != Unsafe.SizeOf<TRaw>())
                throw new NotSupportedException($"'{typeof(TKey)}' is not laid out as {typeof(TRaw)}.");
            _raw = raw;
        }

        public override ImmutableArray<IndexValueKind> Kinds => _raw.Kinds;

        public override string Identity => _raw.Identity;

        public override IndexKey Encode(TKey key) => _raw.Encode(Unsafe.As<TKey, TRaw>(ref key));

        public override TKey Decode(IndexKey key)
        {
            var raw = _raw.Decode(key);
            return Unsafe.As<TRaw, TKey>(ref raw);
        }
    }

    // TKey is Nullable<X> with X laid out as TRaw, so TKey is laid out as Nullable<TRaw>.
    private sealed class NullableLayoutCodec<TKey, TRaw> : IndexKeyCodec<TKey>
        where TRaw : struct
    {
        private readonly IndexKeyCodec<TRaw> _raw;

        public NullableLayoutCodec(IndexKeyCodec<TRaw> raw)
        {
            if (Unsafe.SizeOf<TKey>() != Unsafe.SizeOf<TRaw?>())
                throw new NotSupportedException($"'{typeof(TKey)}' is not laid out as {typeof(TRaw?)}.");
            _raw = raw;
        }

        public override ImmutableArray<IndexValueKind> Kinds => _raw.Kinds;

        public override string Identity => _raw.Identity;

        public override IndexKey Encode(TKey key)
        {
            var value = Unsafe.As<TKey, TRaw?>(ref key);
            return value is { } present
                ? _raw.Encode(present)
                : throw new ArgumentException("A null key is never indexed; it can't be queried.", nameof(key));
        }

        public override TKey Decode(IndexKey key)
        {
            TRaw? value = _raw.Decode(key);
            return Unsafe.As<TRaw?, TKey>(ref value);
        }
    }

    private sealed class SingleCodec<TKey>(
        string identity, IndexValueKind kind, Func<TKey, IndexValue> encode, Func<IndexValue, TKey> decode)
        : IndexKeyCodec<TKey>
    {
        public override ImmutableArray<IndexValueKind> Kinds { get; } = [kind];

        public override string Identity { get; } = identity;

        public override IndexKey Encode(TKey key) =>
            key is null
                ? throw new ArgumentException("A null key is never indexed; it can't be queried.", nameof(key))
                : new(encode(key));

        public override TKey Decode(IndexKey key) => decode(key[0]);
    }

    private sealed class CompositeCodec<T1, T2>(IndexKeyCodec<T1> first, IndexKeyCodec<T2> second)
        : IndexKeyCodec<(T1, T2)>
    {
        public override ImmutableArray<IndexValueKind> Kinds { get; } = [.. first.Kinds, .. second.Kinds];

        public override string Identity { get; } = $"({first.Identity},{second.Identity})";

        public override IndexKey Encode((T1, T2) key)
        {
            var a = first.Encode(key.Item1);
            var b = second.Encode(key.Item2);
            var values = new IndexValue[a.Count + b.Count];
            for (var i = 0; i < a.Count; i++) values[i] = a[i];
            for (var i = 0; i < b.Count; i++) values[a.Count + i] = b[i];
            return new IndexKey(values);
        }

        public override (T1, T2) Decode(IndexKey key)
        {
            var split = first.Kinds.Length;
            var a = new IndexValue[split];
            var b = new IndexValue[key.Count - split];
            for (var i = 0; i < a.Length; i++) a[i] = key[i];
            for (var i = 0; i < b.Length; i++) b[i] = key[split + i];
            return (first.Decode(new IndexKey(a)), second.Decode(new IndexKey(b)));
        }
    }
}
