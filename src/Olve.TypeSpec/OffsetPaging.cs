using Microsoft.AspNetCore.Http;
using Olve.Results;

namespace Olve.TypeSpec;

/// <summary>
/// Checks the <c>offset</c> and <c>limit</c> of a <c>@paged</c> operation before its handler runs (the generated
/// endpoint calls it with the default limit already applied). A bad value is a 400 written by the API's
/// <see cref="IApiErrorWriter"/>, like a failed request validation, naming the allowed range; each problem is a
/// <see cref="ParameterProblem"/>, so the writer can say which parameter is wrong.
/// </summary>
public static class OffsetPaging
{
    /// <summary>
    /// The 400 answer when <paramref name="offset"/> is negative or <paramref name="limit"/> is outside
    /// 1..<paramref name="maxLimit"/>, listing every problem as a <see cref="ParameterProblem"/>; <c>null</c> when both
    /// are valid.
    /// </summary>
    /// <param name="offset">The <c>offset</c> query parameter (0 when left out).</param>
    /// <param name="limit">The <c>limit</c> query parameter (the operation's default limit when left out).</param>
    /// <param name="maxLimit">The operation's largest allowed limit.</param>
    /// <param name="errors">The API's error writer.</param>
    /// <param name="operation">The paged operation.</param>
    public static IResult? Invalid(int offset, int limit, int maxLimit, IApiErrorWriter errors, ApiOperation operation)
    {
        var offsetValid = offset >= 0;
        var limitValid = limit >= 1 && limit <= maxLimit;
        if (offsetValid && limitValid)
        {
            return null;
        }

        List<ResultProblem> problems = [];
        if (!offsetValid)
        {
            problems.Add(new ParameterProblem("offset", "'offset' must be at least 0, but was {0}.", offset));
        }

        if (!limitValid)
        {
            problems.Add(new ParameterProblem("limit", "'limit' must be between 1 and {0}, but was {1}.", maxLimit, limit));
        }

        return errors.InvalidRequest(problems, StatusCodes.Status400BadRequest, operation);
    }
}
