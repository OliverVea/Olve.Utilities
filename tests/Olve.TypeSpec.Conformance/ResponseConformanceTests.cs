using System.Text;

namespace Olve.TypeSpec.Conformance;

/// <summary>
/// One exercised response: an operation, the scenario, the status it must produce, and how to
/// produce it over raw HTTP.
/// </summary>
public sealed record ConformanceCase(
    string OperationId,
    string Scenario,
    int ExpectedStatus,
    Func<HttpClient, Task<HttpResponseMessage>> Send)
{
    public override string ToString() => $"{OperationId} {ExpectedStatus} ({Scenario})";
}

/// <summary>
/// Drives every declared response of every fixture operation (each response variant a handler can
/// answer with, validator and binding failures) and checks the status is declared and the body
/// validates against the contract's schema for it.
/// </summary>
[ClassDataSource<FixtureApp>(Shared = SharedType.PerAssembly)]
public class ResponseConformanceTests(FixtureApp fixture)
{
    public static IEnumerable<Func<ConformanceCase>> Cases()
    {
        // GET /api/widgets (declares no error)
        yield return () => new("Widgets_list", "no parameters", 200, c => c.GetAsync("/api/widgets"));
        yield return () => new("Widgets_list", "query + header parameters", 200, c =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/widgets?color=red&limit=5");
            request.Headers.Add("x-request-id", "abc");
            return c.SendAsync(request);
        });

        // POST /api/widgets (201 | 202 | 400)
        yield return () => new("Widgets_create", "valid body", 201, c => c.PostAsync("/api/widgets", Json(WidgetBody())));
        yield return () => new("Widgets_create", "accepted for later (a second success status)", 202, c => c.PostAsync("/api/widgets", Json(WidgetBody(serial: FixtureHandlers.Queued))));
        yield return () => new("Widgets_create", "all optional properties", 201, c => c.PostAsync("/api/widgets", Json(
            WidgetBody(extra: """ "color":"green","parent":null,"tags":["a"],"labels":{"k":"v"},"weight":7, """))));
        yield return () => new("Widgets_create", "discriminator not first", 201, c => c.PostAsync("/api/widgets", Json(
            WidgetBody(shape: """{"side":3,"kind":"square"}"""))));
        yield return () => new("Widgets_create", "validator failure (name too long)", 400, c => c.PostAsync("/api/widgets", Json(
            WidgetBody(name: new string('x', 51)))));
        yield return () => new("Widgets_create", "validator failures (several problems)", 400, c => c.PostAsync("/api/widgets", Json(
            WidgetBody(name: new string('x', 51), extra: """ "weight":101, """))));
        yield return () => new("Widgets_create", "handler answers 400", 400, c => c.PostAsync("/api/widgets", Json(
            WidgetBody(serial: FixtureHandlers.Invalid))));
        yield return () => new("Widgets_create", "malformed JSON (binding failure)", 400, c => c.PostAsync("/api/widgets", Json("{")));
        yield return () => new("Widgets_create", "missing required property (binding failure)", 400, c => c.PostAsync("/api/widgets", Json("""{"name":"w"}""")));

        // PUT /api/widgets/{id}
        yield return () => new("Widgets_update", "valid body", 200, c => c.PutAsync("/api/widgets/w1?dryRun=true", Json(WidgetBody(extra: """ "note":"n", """))));
        yield return () => new("Widgets_update", "handler answers 404", 404, c => c.PutAsync($"/api/widgets/{FixtureHandlers.Missing}", Json(WidgetBody())));
        yield return () => new("Widgets_update", "handler answers 409", 409, c => c.PutAsync($"/api/widgets/{FixtureHandlers.Conflict}", Json(WidgetBody())));
        yield return () => new("Widgets_update", "handler answers 400", 400, c => c.PutAsync($"/api/widgets/{FixtureHandlers.Invalid}", Json(WidgetBody())));
        yield return () => new("Widgets_update", "validator failure (weight over 100)", 400, c => c.PutAsync("/api/widgets/w1", Json(WidgetBody(extra: """ "weight":101, """))));
        yield return () => new("Widgets_update", "bad query value (binding failure)", 400, c => c.PutAsync("/api/widgets/w1?dryRun=maybe", Json(WidgetBody())));

        // DELETE /api/widgets/{id} (204 | 404)
        yield return () => new("Widgets_delete", "success", 204, c => c.DeleteAsync("/api/widgets/w1"));
        yield return () => new("Widgets_delete", "handler answers 404", 404, c => c.DeleteAsync($"/api/widgets/{FixtureHandlers.Missing}"));

        // GET /api/shapes/{id} (a discriminated union response)
        yield return () => new("Shapes_get", "a circle", 200, c => c.GetAsync("/api/shapes/c-1"));
        yield return () => new("Shapes_get", "a square", 200, c => c.GetAsync("/api/shapes/s-1"));
        yield return () => new("Shapes_get", "handler answers 404", 404, c => c.GetAsync($"/api/shapes/{FixtureHandlers.Missing}"));

        // POST /api/shapes/area (a discriminated union in the request body)
        yield return () => new("Shapes_area", "circle", 200, c => c.PostAsync("/api/shapes/area", Json("""{"kind":"circle","radius":2}""")));
        yield return () => new("Shapes_area", "square, discriminator last", 200, c => c.PostAsync("/api/shapes/area", Json("""{"side":3,"kind":"square"}""")));

        // GET /api/tags (a required explode:false list)
        yield return () => new("Tags_echo", "a comma list", 200, c => c.GetAsync("/api/tags?names=a,b"));

        // POST /api/widget-links/{from} (typed ids: Id<T> in the path, query and body)
        yield return () => new("WidgetLinks_create", "every id", 200, c => c.PostAsync($"/api/widget-links/{Ids.A}?after={Ids.B}", Json(
            LinkBody(extra: $$""" "replaces":null,"stored":"{{Ids.C}}", """))));
        yield return () => new("WidgetLinks_create", "validator failure (empty label)", 400, c => c.PostAsync($"/api/widget-links/{Ids.A}", Json(LinkBody(label: ""))));
        yield return () => new("WidgetLinks_create", "id not a uuid in the body (binding failure)", 400, c => c.PostAsync($"/api/widget-links/{Ids.A}", Json(LinkBody(to: "\"w1\""))));
        yield return () => new("WidgetLinks_create", "id not a uuid in the path (binding failure)", 400, c => c.PostAsync("/api/widget-links/w1", Json(LinkBody())));

        // GET /api/widget-pages (@paged: a Slice, offset and limit checked before the handler)
        yield return () => new("WidgetPages_list", "the default limit", 200, c => c.GetAsync("/api/widget-pages"));
        yield return () => new("WidgetPages_list", "offset, limit and a filter", 200, c => c.GetAsync("/api/widget-pages?color=red&offset=1&limit=5"));
        yield return () => new("WidgetPages_list", "past the end", 200, c => c.GetAsync("/api/widget-pages?offset=10"));
        yield return () => new("WidgetPages_list", "limit over the maximum", 400, c => c.GetAsync("/api/widget-pages?limit=6"));
        yield return () => new("WidgetPages_list", "negative offset and zero limit", 400, c => c.GetAsync("/api/widget-pages?offset=-1&limit=0"));
        yield return () => new("WidgetPages_list", "limit not a number (binding failure)", 400, c => c.GetAsync("/api/widget-pages?limit=abc"));

        // GET /api/widget-events (an SSE stream: every event's data against its event's schema)
        yield return () => new("WidgetEvents_stream", "every event", 200, c => c.GetAsync("/api/widget-events"));
        yield return () => new("WidgetEvents_stream", "filtered by an explode:false list", 200, c => c.GetAsync("/api/widget-events?type=widget.changed,ping"));
        yield return () => new("WidgetEvents_stream", "resumed after Last-Event-ID", 200, c =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/widget-events");
            request.Headers.Add("Last-Event-ID", "1");
            return c.SendAsync(request);
        });
        yield return () => new("WidgetEvents_stream", "handler failure before streaming", 400, c => c.GetAsync("/api/widget-events?type=widget.exploded"));

        // GET /api/files/{+path} (a streamed binary body with declared headers) and HEAD (headers only)
        yield return () => new("Files_get", "a nested path", 200, c => c.GetAsync("/api/files/docs/a/readme.txt"));
        yield return () => new("Files_get", "an encoded slash (as generated clients send it)", 200, c => c.GetAsync("/api/files/docs%2Freadme.txt"));
        yield return () => new("Files_get", "handler answers 404 (a JSON error)", 404, c => c.GetAsync($"/api/files/docs/{FixtureHandlers.Missing}"));
        yield return () => new("Files_head", "headers only", 200, c => c.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/files/docs/readme.txt")));
        yield return () => new("Files_head", "handler answers 404 (no body)", 404, c => c.SendAsync(new HttpRequestMessage(HttpMethod.Head, $"/api/files/{FixtureHandlers.Missing}")));

        // GET /api/notice (text/plain, on a success and an error with a header)
        yield return () => new("Notices_get", "text", 200, c => c.GetAsync("/api/notice"));
        yield return () => new("Notices_get", "text with Retry-After", 503, c => c.GetAsync("/api/notice?busy=true"));

        // POST /api/deliveries (the raw body, any content type)
        yield return () => new("Deliveries_receive", "JSON as sent", 200, c => c.PostAsync("/api/deliveries", Json("""{ "a" :1 }""")));
        yield return () => new("Deliveries_receive", "bytes without a content type", 200, c => c.PostAsync("/api/deliveries", new ByteArrayContent([0, 1, 2])));
        yield return () => new("Deliveries_receive", "over the handler's limit", 413, c => c.PostAsync("/api/deliveries",
            new ByteArrayContent(new byte[FixtureHandlers.MaxDeliveryBytes + 1])));
    }

    [Test]
    [MethodDataSource(nameof(Cases))]
    public async Task Response_MatchesContract(ConformanceCase conformanceCase)
    {
        var operation = OpenApiContract.Operation(conformanceCase.OperationId);

        using var response = await conformanceCase.Send(fixture.CreateClient());
        var status = (int)response.StatusCode;
        var body = await response.Content.ReadAsStringAsync();

        await Assert.That(status).IsEqualTo(conformanceCase.ExpectedStatus).Because(body);
        await Assert.That(operation.DeclaredStatuses).Contains(status);
        await Assert.That(OpenApiContract.Validate(operation, status, body)).IsEmpty();
        await Assert.That(OpenApiContract.ValidateEnvelope(operation, status, response)).IsEmpty();
    }

    /// <summary>Every status the fixture contract declares is exercised by at least one case above.</summary>
    [Test]
    public async Task EveryDeclaredResponse_IsExercised()
    {
        var exercised = Cases().Select(c => c()).Select(c => $"{c.OperationId} {c.ExpectedStatus}").ToHashSet();
        var declared = OpenApiContract.Operations
            .SelectMany(o => o.DeclaredStatuses.Select(s => $"{o.OperationId} {s}"))
            .ToHashSet();

        await Assert.That(declared).IsNotEmpty();
        await Assert.That(declared.Except(exercised).Order().ToList()).IsEmpty();
    }

    /// <summary>A request body for Widgets_create/update; <paramref name="extra"/> is spliced in verbatim.</summary>
    public static string WidgetBody(
        string serial = "SN-1",
        string name = "w",
        string shape = """{"kind":"circle","radius":1}""",
        string extra = "") =>
        $$"""{"serial":"{{serial}}","name":"{{name}}","priority":2,"description":"d",{{extra}}"createdAt":"2026-01-01T00:00:00Z","shape":{{shape}}}""";

    /// <summary>Fixed uuids for typed-id requests.</summary>
    public static class Ids
    {
        public const string A = "0b5c1d36-0f5e-4a8e-9b1a-6f3a2c1d0e01";
        public const string B = "0b5c1d36-0f5e-4a8e-9b1a-6f3a2c1d0e02";
        public const string C = "0b5c1d36-0f5e-4a8e-9b1a-6f3a2c1d0e03";
    }

    /// <summary>A request body for WidgetLinks_create; <paramref name="to"/> is the JSON inside the array, <paramref name="extra"/> is spliced in verbatim.</summary>
    public static string LinkBody(string label = "l", string? to = null, string extra = "") =>
        $$"""{"from":"{{Ids.C}}","to":[{{to ?? $"\"{Ids.C}\""}}],{{extra}}"label":"{{label}}"}""";

    public static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");
}
