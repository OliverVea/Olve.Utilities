namespace Olve.Utilities.Stores.Async;

/// <summary>
/// The names that become table, column, collection and index names in a backend: lower-case ASCII letters, digits
/// and '_', starting with a letter, so every backend can use them unquoted.
/// </summary>
internal static class StoreNames
{
    public static bool IsValid(string? name, int maxLength) =>
        name is { Length: > 0 } && name.Length <= maxLength && name[0] is >= 'a' and <= 'z' &&
        name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');
}
