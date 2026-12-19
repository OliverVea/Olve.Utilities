using System.Diagnostics.CodeAnalysis;
using Olve.Results;

namespace Olve.Utilities.Stores.Async;

/// <summary>A write would give two entities the same key in a unique index.</summary>
public sealed class UniqueIndexViolationProblem : ResultProblem
{
    /// <summary>Creates the problem.</summary>
    public UniqueIndexViolationProblem([StringSyntax(StringSyntaxAttribute.CompositeFormat)] string message, params object[] args)
        : base(message, args)
    {
    }
}
