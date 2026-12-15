using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Olve.Results;

namespace Olve.TypeSpec;

/// <summary>
/// A problem with one request parameter, such as a <c>@paged</c> operation's <c>offset</c> or <c>limit</c> out of
/// range. An <see cref="IApiErrorWriter"/> reads <see cref="Parameter"/> to say which field of the request is wrong.
/// </summary>
[DebuggerDisplay("{ToString()}")]
public sealed class ParameterProblem : ResultProblem
{
    /// <summary>Initializes a new instance of the <see cref="ParameterProblem"/> class.</summary>
    /// <param name="parameter">The parameter's name on the wire, e.g. <c>limit</c>.</param>
    /// <param name="message">The message describing the problem.</param>
    /// <param name="args">Optional arguments providing additional details about the problem.</param>
    [StackTraceHidden]
    public ParameterProblem(string parameter, [StringSyntax(StringSyntaxAttribute.CompositeFormat)] string message, params object[] args)
        : base(message, args)
    {
        Parameter = parameter;
    }

    /// <summary>The parameter's name on the wire, e.g. <c>limit</c>.</summary>
    public string Parameter { get; }
}
