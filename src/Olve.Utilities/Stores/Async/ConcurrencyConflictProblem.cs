using System.Diagnostics.CodeAnalysis;
using Olve.Results;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// A mutation kept losing to concurrent writes and could not commit within the store's retry budget. The caller
/// may retry; it signals heavy contention on one entity or an impure mutation.
/// </summary>
public sealed class ConcurrencyConflictProblem : ResultProblem
{
    /// <summary>Creates the problem.</summary>
    public ConcurrencyConflictProblem([StringSyntax(StringSyntaxAttribute.CompositeFormat)] string message, params object[] args)
        : base(message, args)
    {
    }
}
