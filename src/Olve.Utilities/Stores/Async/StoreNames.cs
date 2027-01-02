namespace Olve.Utilities.Stores.Async;

/// <summary>
/// The rules for store, segment and index names: lower-case ASCII letters, digits and single '_' between them,
/// starting with a letter. No "__" and no trailing '_', because <see cref="StoreNaming"/> joins names with "__" and
/// must be able to split them again. Names starting with <c>sqlite_</c> are refused: SQLite reserves them even when
/// quoted. Backends always quote identifiers, so SQL keywords such as <c>order</c> are allowed.
/// </summary>
internal static class StoreNames
{
    public static bool IsValid(string? name, int maxLength) =>
        name is { Length: > 0 } && name.Length <= maxLength && name[0] is >= 'a' and <= 'z' &&
        name[^1] != '_' && !name.Contains("__", StringComparison.Ordinal) &&
        !name.StartsWith("sqlite_", StringComparison.Ordinal) &&
        name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

    public static void Validate(string name, int maxLength, string what, string paramName)
    {
        if (!IsValid(name, maxLength))
            throw new ArgumentException(
                $"{what} name '{name}' must be 1-{maxLength} characters of lower-case letters, digits and single '_' " +
                "between them, starting with a letter, and must not start with 'sqlite_'.",
                paramName);
    }
}
