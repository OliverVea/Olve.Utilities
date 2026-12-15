using Microsoft.AspNetCore.Http;

namespace Olve.TypeSpec;

/// <summary>
/// A request parameter the generated code could not bind (a string-enum parameter with an unknown value). It is a
/// <see cref="BadHttpRequestException"/>, so <see cref="BindingFailureMiddleware"/> answers it, and it carries a
/// <see cref="ParameterProblem"/>, so the app's <see cref="IApiErrorWriter"/> learns which parameter is wrong.
/// </summary>
public sealed class ParameterBindingException : BadHttpRequestException
{
    /// <summary>Initializes a new instance of the <see cref="ParameterBindingException"/> class.</summary>
    /// <param name="problem">What is wrong with which parameter.</param>
    public ParameterBindingException(ParameterProblem problem)
        : base(problem.FormattedMessage, StatusCodes.Status400BadRequest)
    {
        Problem = problem;
    }

    /// <summary>What is wrong with which parameter.</summary>
    public ParameterProblem Problem { get; }

    /// <summary>
    /// A string-enum parameter whose value is none of the contract's: "'view' must be one of a, b, but was 'c'."
    /// </summary>
    /// <param name="parameter">The parameter's name on the wire.</param>
    /// <param name="value">The value the request sent.</param>
    /// <param name="allowed">The contract's values, in contract order.</param>
    public static ParameterBindingException NotOneOf(string parameter, string value, IReadOnlyList<string> allowed) =>
        new(new ParameterProblem(parameter, "'{0}' must be one of {1}, but was '{2}'.", parameter, string.Join(", ", allowed), value));
}
