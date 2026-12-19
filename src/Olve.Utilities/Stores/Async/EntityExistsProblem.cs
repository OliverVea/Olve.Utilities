using System.Diagnostics.CodeAnalysis;
using Olve.Results;

namespace Olve.Utilities.Stores.Async;

/// <summary><see cref="IAsyncEntityStore{T,TId}.AddAsync"/> found an entity with the same id.</summary>
public sealed class EntityExistsProblem : ResultProblem
{
    /// <summary>Creates the problem.</summary>
    public EntityExistsProblem([StringSyntax(StringSyntaxAttribute.CompositeFormat)] string message, params object[] args)
        : base(message, args)
    {
    }
}
