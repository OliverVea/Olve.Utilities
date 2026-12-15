using System.Text;
using System.Text.Json;
using Olve.TypeSpec;
using Olve.TypeSpec.Conformance;

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Services.AddFixtureApi().AddOperationHandlers();
builder.Services.AddSingleton<IApiErrorWriter, FixtureErrorWriter>();

await using var app = builder.Build();
app.UseFixtureApi();
await app.StartAsync();

// After start, the bound address (port 0 picks a free one).
var address = app.Urls.First();
using var client = new HttpClient { BaseAddress = new Uri(address) };

const string widget = """{"serial":"SN-1","name":"w","priority":2,"description":"d","createdAt":"2026-01-01T00:00:00Z","shape":{"kind":"square","side":3}}""";
const string IdA = "0b5c1d36-0f5e-4a8e-9b1a-6f3a2c1d0e01";
const string IdB = "0b5c1d36-0f5e-4a8e-9b1a-6f3a2c1d0e02";
const string link = $$"""{"from":"{{IdA}}","to":["{{IdA}}"],"stored":"{{IdB}}","label":"l"}""";
var tooLong = widget.Replace("\"name\":\"w\"", $"\"name\":\"{new string('x', 51)}\"");

// Request and response bodies, a union in both, the validator and error writer, an event stream, typed ids and paging.
var checks = new (string Name, Func<Task<HttpResponseMessage>> Send, int Status, string Contains)[]
{
    ("create a widget", () => client.PostAsync("/api/widgets", Json(widget)), 201, "\"kind\":\"square\""),
    ("validator failure", () => client.PostAsync("/api/widgets", Json(tooLong)), 400, FixtureErrors.InvalidRequest),
    ("get a shape", () => client.GetAsync("/api/shapes/c-1"), 200, "\"radius\":1.5"),
    ("stream events", () => client.GetAsync("/api/widget-events"), 200, "event: widget.changed"),
    ("typed ids", () => client.PostAsync($"/api/widget-links/{IdA}?after={IdB}", Json(link)), 200, $"\"to\":[\"{IdB}\",\"{IdA}\"]"),
    ("a page", () => client.GetAsync("/api/widget-pages?offset=1&limit=3"), 200, "\"offset\":1,\"limit\":3,\"totalCount\":7}"),
    ("a limit over the maximum", () => client.GetAsync("/api/widget-pages?limit=6"), 400, "between 1 and 5"),
    // Under Native AOT the request delegate generator answers a failed int parse with a bare 400; @paged binds
    // offset and limit itself, so these name the parameter and the range like an out-of-range value.
    ("a limit that is not a number", () => client.GetAsync("/api/widget-pages?limit=abc"), 400, "\"field\":\"limit\""),
    ("a fractional limit", () => client.GetAsync("/api/widget-pages?limit=1.5"), 400, "between 1 and 5, but was \\u00271.5\\u0027"),
    ("an overflowing limit", () => client.GetAsync("/api/widget-pages?limit=99999999999"), 400, "between 1 and 5, but was \\u002799999999999\\u0027"),
    ("a repeated limit", () => client.GetAsync("/api/widget-pages?limit=1&limit=2"), 400, "between 1 and 5, but was \\u00271,2\\u0027"),
    ("an offset that is not a number", () => client.GetAsync("/api/widget-pages?offset=abc"), 400, "\"field\":\"offset\""),
    ("an empty limit is the default", () => client.GetAsync("/api/widget-pages?limit="), 200, "\"limit\":2,"),
    ("a string enum outside the contract", () => client.GetAsync("/api/widget-pages?color=blue"), 400, "\"field\":\"color\""),
};

var failures = 0;
foreach (var (name, send, status, contains) in checks)
{
    using var response = await send();
    var body = await response.Content.ReadAsStringAsync();
    var ok = (int)response.StatusCode == status && body.Contains(contains, StringComparison.Ordinal);
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}: {(int)response.StatusCode} {body}");
    failures += ok ? 0 : 1;
}

// The messages fixture (@emitTypes, no operations): both unions round-trip through the generated context, and
// the discriminator is found when it isn't the first member.
var messages = Fixture.Messages.MessagesJsonContext.Default;
var hello = JsonSerializer.Serialize<Fixture.Messages.ClientMessage>(
    new Fixture.Messages.Hello { Id = 1, Firmware = "0.1.0" }, messages.ClientMessage);
var press = JsonSerializer.Deserialize("""{"id":7,"input":3,"type":"press"}""", messages.ServerMessage);
var state = JsonSerializer.Deserialize("""{"type":"state","id":2,"power":"off","input":null}""", messages.ClientMessage);
var messageChecks = new (string Name, bool Ok, string Detail)[]
{
    ("write a client message", hello == """{"type":"hello","id":1,"firmware":"0.1.0"}""", hello),
    ("read a server message, type last", press is Fixture.Messages.Press { Id: 7, Input: 3 }, $"{press}"),
    ("read a client message", state is Fixture.Messages.State { Power: Fixture.Messages.Power.Off, Input: null }, $"{state}"),
};
foreach (var (name, ok, detail) in messageChecks)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}: {detail}");
    failures += ok ? 0 : 1;
}

await app.StopAsync();
return failures == 0 ? 0 : 1;

static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");
