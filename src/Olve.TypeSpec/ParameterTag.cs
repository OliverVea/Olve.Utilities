using System.Diagnostics.CodeAnalysis;
using Olve.Results;

namespace Olve.TypeSpec;

/// <summary>A problem with one request parameter carries the tag <c>parameter:&lt;wire name&gt;</c>.</summary>
internal static class ParameterTag
{
    internal const string Prefix = "parameter:";

    internal static ResultProblem Problem(string parameter,
        [StringSyntax(StringSyntaxAttribute.CompositeFormat)] string message, params object[] args) =>
        new(message, args) { Tags = [Prefix + parameter] };
}
