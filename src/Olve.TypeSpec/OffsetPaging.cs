using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Olve.Results;

namespace Olve.TypeSpec;

/// <summary>
/// Binds and checks the <c>offset</c> and <c>limit</c> of a <c>@paged</c> operation before its handler runs. A bad
/// value (out of range, not a whole number, or given twice) is a 400 written by the API's <see cref="IApiErrorWriter"/>,
/// like a failed request validation, naming the allowed range; each problem is tagged <c>parameter:offset</c> or
/// <c>parameter:limit</c>, so the writer can say which parameter is wrong.
/// </summary>
public static class OffsetPaging
{
    /// <summary>
    /// Binds the raw <c>offset</c> and <c>limit</c> query values of a paged <paramref name="operation"/> (the generated
    /// endpoint passes them unparsed, so a non-number is answered here, the same with or without Native AOT). A missing
    /// or empty value is the default: offset 0, limit <see cref="PagingOptions.DefaultLimit"/>.
    /// </summary>
    /// <param name="offset">The request's <c>offset</c> values.</param>
    /// <param name="limit">The request's <c>limit</c> values.</param>
    /// <param name="operation">The paged operation; its <see cref="ApiOperation.Paging"/> holds the limits.</param>
    /// <param name="errors">The API's error writer.</param>
    /// <param name="boundOffset">The bound offset, when valid (the generated code makes it an <c>OffsetPagination</c>).</param>
    /// <param name="boundLimit">The bound limit, when valid.</param>
    /// <returns>The 400 answer listing every problem; <c>null</c> when both values are valid.</returns>
    public static IResult? Bind(
        StringValues offset,
        StringValues limit,
        ApiOperation operation,
        IApiErrorWriter errors,
        out int boundOffset,
        out int boundLimit)
    {
        var options = operation.Paging
            ?? throw new ArgumentException($"Operation '{operation.OperationId}' is not paged.", nameof(operation));

        List<ResultProblem> problems = [];
        if (!TryRead(offset, 0, out var offsetValue))
        {
            problems.Add(ParameterTag.Problem("offset", "'offset' must be at least 0, but was '{0}'.", offset.ToString()));
        }
        else if (offsetValue < 0)
        {
            problems.Add(OffsetProblem(offsetValue));
        }

        if (!TryRead(limit, options.DefaultLimit, out var limitValue))
        {
            problems.Add(ParameterTag.Problem("limit", "'limit' must be between 1 and {0}, but was '{1}'.", options.MaxLimit, limit.ToString()));
        }
        else if (limitValue < 1 || limitValue > options.MaxLimit)
        {
            problems.Add(LimitProblem(limitValue, options.MaxLimit));
        }

        boundOffset = offsetValue;
        boundLimit = limitValue;
        return problems.Count == 0 ? null : errors.InvalidRequest(problems, StatusCodes.Status400BadRequest, operation);
    }

    /// <summary>
    /// The 400 answer when <paramref name="offset"/> is negative or <paramref name="limit"/> is outside
    /// 1..<paramref name="maxLimit"/>, listing every problem tagged with its parameter; <c>null</c> when both
    /// are valid. Code generated before <see cref="Bind"/> calls this; new code calls <see cref="Bind"/>.
    /// </summary>
    /// <param name="offset">The <c>offset</c> query parameter (0 when left out).</param>
    /// <param name="limit">The <c>limit</c> query parameter (the operation's default limit when left out).</param>
    /// <param name="maxLimit">The operation's largest allowed limit.</param>
    /// <param name="errors">The API's error writer.</param>
    /// <param name="operation">The paged operation.</param>
    public static IResult? Invalid(int offset, int limit, int maxLimit, IApiErrorWriter errors, ApiOperation operation)
    {
        List<ResultProblem> problems = [];
        if (offset < 0)
        {
            problems.Add(OffsetProblem(offset));
        }

        if (limit < 1 || limit > maxLimit)
        {
            problems.Add(LimitProblem(limit, maxLimit));
        }

        return problems.Count == 0 ? null : errors.InvalidRequest(problems, StatusCodes.Status400BadRequest, operation);
    }

    private static ResultProblem OffsetProblem(int offset) =>
        ParameterTag.Problem("offset", "'offset' must be at least 0, but was {0}.", offset);

    private static ResultProblem LimitProblem(int limit, int maxLimit) =>
        ParameterTag.Problem("limit", "'limit' must be between 1 and {0}, but was {1}.", maxLimit, limit);

    /// <summary>
    /// One whole number (surrounding spaces and a sign allowed), or <paramref name="fallback"/> when the value is
    /// missing or empty; false for anything else, a repeated parameter included.
    /// </summary>
    private static bool TryRead(StringValues values, int fallback, out int value)
    {
        value = fallback;
        return values.Count switch
        {
            0 => true,
            1 when string.IsNullOrWhiteSpace(values[0]) => true,
            1 => int.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out value),
            _ => false,
        };
    }
}
