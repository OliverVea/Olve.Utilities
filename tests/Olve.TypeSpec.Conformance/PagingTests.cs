using System.Text.Json;

namespace Olve.TypeSpec.Conformance;

/// <summary>
/// A <c>@paged</c> operation (<c>WidgetPages_list</c>): the response is Olve.Utilities' <c>Slice&lt;T&gt;</c> on the
/// wire as exactly <c>{ items, offset, limit, totalCount }</c>, a missing limit is the operation's default, and a
/// bad offset or limit (out of range, not a whole number, or repeated) is a 400 from the app's error writer that names
/// the parameter and the allowed range. The same checks run under Native AOT in <c>Olve.TypeSpec.AotSmoke</c>.
/// </summary>
[ClassDataSource<FixtureApp>(Shared = SharedType.PerAssembly)]
public class PagingTests(FixtureApp fixture)
{
    private async Task<(int Status, JsonElement Body)> Get(string query)
    {
        using var response = await fixture.CreateClient().GetAsync($"/api/widget-pages{query}");
        var text = await response.Content.ReadAsStringAsync();
        return ((int)response.StatusCode, JsonDocument.Parse(text).RootElement.Clone());
    }

    private static List<string> Names(JsonElement slice) =>
        [.. slice.GetProperty("items").EnumerateArray().Select(w => w.GetProperty("name").GetString()!)];

    [Test]
    public async Task Slice_IsItemsOffsetLimitTotalCount_OnTheWire()
    {
        var (status, slice) = await Get("?offset=1&limit=3");

        await Assert.That(status).IsEqualTo(200);
        await Assert.That(string.Join(",", slice.EnumerateObject().Select(p => p.Name)))
            .IsEqualTo("items,offset,limit,totalCount");
        await Assert.That(slice.GetProperty("offset").GetInt32()).IsEqualTo(1);
        await Assert.That(slice.GetProperty("limit").GetInt32()).IsEqualTo(3);
        await Assert.That(slice.GetProperty("totalCount").GetInt32()).IsEqualTo(7);
        await Assert.That(string.Join(",", Names(slice))).IsEqualTo("widget 1,widget 2,widget 3");
    }

    [Test]
    public async Task MissingOffsetAndLimit_AreZeroAndTheDefaultLimit()
    {
        var (_, slice) = await Get("");

        await Assert.That(slice.GetProperty("offset").GetInt32()).IsEqualTo(0);
        await Assert.That(slice.GetProperty("limit").GetInt32()).IsEqualTo(2);
        await Assert.That(string.Join(",", Names(slice))).IsEqualTo("widget 0,widget 1");
    }

    [Test]
    public async Task OtherParameters_BindAlongside_AndTotalCountCountsTheMatches()
    {
        var (_, slice) = await Get("?color=red&offset=1&limit=5");

        await Assert.That(slice.GetProperty("totalCount").GetInt32()).IsEqualTo(3);
        await Assert.That(string.Join(",", Names(slice))).IsEqualTo("widget 3,widget 6");
    }

    [Test]
    [Arguments("?limit=6", "'limit' must be between 1 and 5, but was 6.")]
    [Arguments("?limit=0", "'limit' must be between 1 and 5, but was 0.")]
    [Arguments("?offset=-1", "'offset' must be at least 0, but was -1.")]
    [Arguments("?offset=-1&limit=9", "'offset' must be at least 0, but was -1.\n'limit' must be between 1 and 5, but was 9.")]
    public async Task BadOffsetOrLimit_IsA400NamingTheAllowedRange(string query, string problems)
    {
        var (status, body) = await Get(query);
        var error = body.GetProperty("error");
        var messages = error.GetProperty("details").TryGetProperty("problems", out var list)
            ? list.EnumerateArray().Select(p => p.GetProperty("message").GetString()!)
            : [error.GetProperty("message").GetString()!];

        await Assert.That(status).IsEqualTo(400);
        await Assert.That(error.GetProperty("code").GetString()).IsEqualTo(FixtureErrors.InvalidRequest);
        await Assert.That(string.Join("\n", messages)).IsEqualTo(problems);
    }

    [Test]
    [Arguments("?limit=6", "limit")]
    [Arguments("?offset=-1", "offset")]
    [Arguments("?offset=-1&limit=9", "offset,limit")]
    public async Task BadOffsetOrLimit_NamesTheParameter_SoTheWriterCanSetTheField(string query, string fields)
    {
        var (_, body) = await Get(query);
        var error = body.GetProperty("error");
        var named = error.GetProperty("details").TryGetProperty("problems", out var list)
            ? list.EnumerateArray().Select(p => p.GetProperty("field").GetString()!)
            : [error.GetProperty("field").GetString()!];

        await Assert.That(string.Join(",", named)).IsEqualTo(fields);
    }

    [Test]
    [Arguments("?limit=abc", "limit", "'limit' must be between 1 and 5, but was 'abc'.")]
    [Arguments("?limit=1.5", "limit", "'limit' must be between 1 and 5, but was '1.5'.")]
    [Arguments("?limit=0x10", "limit", "'limit' must be between 1 and 5, but was '0x10'.")]
    [Arguments("?limit=99999999999", "limit", "'limit' must be between 1 and 5, but was '99999999999'.")]
    [Arguments("?limit=1&limit=2", "limit", "'limit' must be between 1 and 5, but was '1,2'.")]
    [Arguments("?offset=abc", "offset", "'offset' must be at least 0, but was 'abc'.")]
    [Arguments("?offset=1&offset=2", "offset", "'offset' must be at least 0, but was '1,2'.")]
    public async Task OffsetOrLimitNotOneWholeNumber_IsA400NamingTheParameterAndTheAllowedRange(string query, string field, string message)
    {
        var (status, body) = await Get(query);
        var error = body.GetProperty("error");

        await Assert.That(status).IsEqualTo(400);
        await Assert.That(error.GetProperty("code").GetString()).IsEqualTo(FixtureErrors.InvalidRequest);
        await Assert.That(error.GetProperty("field").GetString()).IsEqualTo(field);
        await Assert.That(error.GetProperty("message").GetString()).IsEqualTo(message);
    }

    [Test]
    [Arguments("?limit=&offset=", 0, 2)]
    [Arguments("?limit=%203%20", 0, 3)]
    [Arguments("?offset=%2B1", 1, 2)]
    public async Task EmptyOrSpacedValues_AreTheDefaultsOrTheNumber(string query, int offset, int limit)
    {
        var (status, slice) = await Get(query);

        await Assert.That(status).IsEqualTo(200);
        await Assert.That(slice.GetProperty("offset").GetInt32()).IsEqualTo(offset);
        await Assert.That(slice.GetProperty("limit").GetInt32()).IsEqualTo(limit);
    }

    [Test]
    public async Task AStringEnumParameterOutsideTheContract_IsA400NamingTheParameterAndItsValues()
    {
        var (status, body) = await Get("?color=blue");
        var error = body.GetProperty("error");

        await Assert.That(status).IsEqualTo(400);
        await Assert.That(error.GetProperty("field").GetString()).IsEqualTo("color");
        await Assert.That(error.GetProperty("message").GetString()).IsEqualTo("'color' must be one of red, green, but was 'blue'.");
    }

    [Test]
    public async Task TheOperationCarriesItsPagingOptions_ForTheApp()
    {
        await Assert.That(FixtureOperations.WidgetPagesList.Paging).IsEqualTo(new PagingOptions(DefaultLimit: 2, MaxLimit: 5));
        await Assert.That(FixtureOperations.WidgetsList.Paging).IsNull();
    }

    [Test]
    public async Task OpenApi_MarksThePagedOperation_WithItsLimits()
    {
        var paths = OpenApiContract.Document["paths"]!;

        await Assert.That(paths["/api/widget-pages"]!["get"]!["x-olve-paged"]!.ToJsonString())
            .IsEqualTo("""{"defaultLimit":2,"maxLimit":5}""");
        await Assert.That(paths["/api/widgets"]!["get"]!.AsObject().ContainsKey("x-olve-paged")).IsFalse();
    }
}
