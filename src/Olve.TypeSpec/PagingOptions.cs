namespace Olve.TypeSpec;

/// <summary>
/// The limits of a <c>@paged</c> operation, as its contract sets them: the <c>limit</c> used when a request leaves
/// it out, and the largest one allowed. The generated code puts them on the operation's <see cref="ApiOperation.Paging"/>,
/// so an app reads them there rather than repeating the numbers.
/// </summary>
/// <param name="DefaultLimit">The <c>limit</c> when the request leaves it out.</param>
/// <param name="MaxLimit">The largest <c>limit</c> allowed.</param>
public sealed record PagingOptions(int DefaultLimit, int MaxLimit);
