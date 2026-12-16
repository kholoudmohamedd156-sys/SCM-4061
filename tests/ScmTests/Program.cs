using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

var baseUrl = Environment.GetEnvironmentVariable("BASE_URL") ?? "http://localhost:5001";
var key = Environment.GetEnvironmentVariable("Jwt__Key") ?? throw new Exception("Set Jwt__Key first");
var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(30) };
var passed = 0;
var failed = 0;

var admin = Token("admin");
var user = Token("user");

await Send(HttpMethod.Post, "/api/admin/reset", admin);

if (args.Contains("grpc-down")) await GrpcFailure();
else
{
    await Security();
    await RestAndRules();
    await Soap();
    await Sockets();
}

Console.WriteLine($"\nPassed: {passed}  Failed: {failed}");
return failed == 0 ? 0 : 1;

async Task Security()
{
    Console.WriteLine("\n== JWT and roles ==");
    Check("Missing token -> 401", (await Send(HttpMethod.Get, "/api/orders", null)).Code == 401);
    Check("Valid token -> 200", (await Send(HttpMethod.Get, "/api/orders", user)).Code == 200);
    Check("Bad signature -> 401", (await Send(HttpMethod.Get, "/api/orders", Token("user", signKey: key + "x"))).Code == 401);
    Check("Expired token -> 401", (await Send(HttpMethod.Get, "/api/orders", Token("user", minutes: -5))).Code == 401);
    Check("Wrong issuer -> 401", (await Send(HttpMethod.Get, "/api/orders", Token("user", issuer: "other"))).Code == 401);
    Check("Wrong audience -> 401", (await Send(HttpMethod.Get, "/api/orders", Token("user", audience: "other"))).Code == 401);
    Check("User PUT -> 403", (await Send(HttpMethod.Put, "/api/orders/1", user, new { quantity = 1 })).Code == 403);
    Check("User DELETE -> 403", (await Send(HttpMethod.Delete, "/api/orders/1", user)).Code == 403);
}

async Task RestAndRules()
{
    Console.WriteLine("\n== REST CRUD, business rule, capacity ==");
    await Send(HttpMethod.Post, "/api/admin/reset", admin);

    var r = await Create("4061-R1", 4080);
    Check("R1 leaving 1 unit -> 409", r.Code == 409);
    Check("State unchanged (4081)", await Available("4061-R1") == 4081);
    Check("R2 over capacity -> 409", (await Create("4061-R2", 4087)).Code == 409);
    Check("State unchanged (4086)", await Available("4061-R2") == 4086);
    Check("Quantity 0 -> 400", (await Create("4061-R1", 0)).Code == 400);
    Check("Unknown resource -> 400", (await Create("WRONG", 1)).Code == 400);

    r = await Create("4061-R1", 4079);
    Check("R1 leaving exactly 2 -> 201", r.Code == 201);
    var id = Id(r.Body);
    Check("Remaining is 2", await Available("4061-R1") == 2);
    Check("GET by id -> 200", (await Send(HttpMethod.Get, $"/api/orders/{id}", user)).Code == 200);
    Check("PUT breaking rule -> 409", (await Send(HttpMethod.Put, $"/api/orders/{id}", admin, new { quantity = 4080 })).Code == 409);
    Check("State unchanged (2)", await Available("4061-R1") == 2);
    Check("PUT valid -> 200", (await Send(HttpMethod.Put, $"/api/orders/{id}", admin, new { quantity = 5 })).Code == 200);
    Check("Remaining is 4076", await Available("4061-R1") == 4076);
    Check("DELETE -> 204", (await Send(HttpMethod.Delete, $"/api/orders/{id}", admin)).Code == 204);
    Check("Capacity released (4081)", await Available("4061-R1") == 4081);
    Check("Second DELETE -> 409", (await Send(HttpMethod.Delete, $"/api/orders/{id}", admin)).Code == 409);
    Check("No double release (4081)", await Available("4061-R1") == 4081);
    Check("Unknown order -> 404", (await Send(HttpMethod.Get, "/api/orders/999", user)).Code == 404);
}

async Task Soap()
{
    Console.WriteLine("\n== SOAP ==");
    await Send(HttpMethod.Post, "/api/admin/reset", admin);
    await Create("4061-R1", 3);
    var ok = await SoapCall("4061-R1");
    Console.WriteLine(ok.Body);
    Check("Response reflects REST order (4078)", ok.Code == 200 && ok.Body.Contains(">4078<"));
    var fault = await SoapCall("WRONG");
    Console.WriteLine(fault.Body);
    Check("Invalid resource -> SOAP Fault", fault.Body.Contains("Fault") && fault.Body.Contains("Unknown resource"));
}

async Task Sockets()
{
    Console.WriteLine("\n== WebSocket ==");
    await Send(HttpMethod.Post, "/api/admin/reset", admin);

    var rejected = false;
    try { using var anonymous = await Connect(null); }
    catch (WebSocketException) { rejected = true; }
    Check("Handshake without token rejected", rejected);

    using var ws = await Connect(user);
    await WsSend(ws, "{\"action\":\"subscribe\",\"resourceId\":\"WRONG\"}");
    Check("Invalid subscription -> error", (await Receive(ws)).Contains("\"error\""));
    await WsSend(ws, "{\"action\":\"subscribe\",\"resourceId\":\"4061-R1\"}");
    Check("Subscription acknowledged", (await Receive(ws)).Contains("subscribed"));

    var id = Id((await Create("4061-R1", 3)).Body);
    await Event(ws, "OrderCreated", 4078);
    await Send(HttpMethod.Put, $"/api/orders/{id}", admin, new { quantity = 5 });
    await Event(ws, "OrderUpdated", 4076);
    await Send(HttpMethod.Delete, $"/api/orders/{id}", admin);
    await Event(ws, "OrderCancelled", 4081);
}

async Task GrpcFailure()
{
    Console.WriteLine("\n== gRPC failure ==");
    var id = Id((await Create("4061-R1", 3)).Body);
    var before = (await Send(HttpMethod.Get, "/api/orders", user)).Body;

    Console.WriteLine("Stop InventoryService (Ctrl+C), then press Enter...");
    Console.ReadLine();

    Check("POST -> 503", (await Create("4061-R1", 1)).Code == 503);
    Check("PUT -> 503", (await Send(HttpMethod.Put, $"/api/orders/{id}", admin, new { quantity = 9 })).Code == 503);
    Check("DELETE -> 503", (await Send(HttpMethod.Delete, $"/api/orders/{id}", admin)).Code == 503);
    Check("Orders unchanged", (await Send(HttpMethod.Get, "/api/orders", user)).Body == before);
}

void Check(string name, bool ok)
{
    if (ok) passed++; else failed++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
}

async Task<(int Code, string Body)> Send(HttpMethod method, string path, string? token, object? body = null)
{
    using var request = new HttpRequestMessage(method, path);
    if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    if (body is not null) request.Content = JsonContent.Create(body);
    using var response = await http.SendAsync(request);
    return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
}

Task<(int Code, string Body)> Create(string resourceId, int quantity) =>
    Send(HttpMethod.Post, "/api/orders", user, new { resourceId, quantity, customer = "Test" });

string Id(string json)
{
    using var doc = JsonDocument.Parse(json);
    return doc.RootElement.GetProperty("id").GetString()!;
}

async Task<(int Code, string Body)> SoapCall(string resourceId)
{
    var xml = "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body>" +
              "<GetAvailability xmlns=\"http://scm4061/availability\">" +
              $"<resourceId>{resourceId}</resourceId></GetAvailability></s:Body></s:Envelope>";
    using var request = new HttpRequestMessage(HttpMethod.Post, "/soap/availability");
    request.Content = new StringContent(xml, Encoding.UTF8, "text/xml");
    request.Headers.Add("SOAPAction", "\"http://scm4061/availability/IAvailabilityService/GetAvailability\"");
    using var response = await http.SendAsync(request);
    return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
}

async Task<int> Available(string resourceId)
{
    var match = Regex.Match((await SoapCall(resourceId)).Body, @"Available>(\d+)<");
    return match.Success ? int.Parse(match.Groups[1].Value) : -1;
}

async Task<ClientWebSocket> Connect(string? token)
{
    var ws = new ClientWebSocket();
    if (token is not null) ws.Options.SetRequestHeader("Authorization", $"Bearer {token}");
    var url = baseUrl.Replace("http://", "ws://") + "/ws";
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    await ws.ConnectAsync(new Uri(url), timeout.Token);
    return ws;
}

Task WsSend(ClientWebSocket ws, string text) =>
    ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

async Task<string> Receive(ClientWebSocket ws)
{
    var buffer = new byte[4096];
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var result = await ws.ReceiveAsync(buffer, timeout.Token);
    return Encoding.UTF8.GetString(buffer, 0, result.Count);
}

async Task Event(ClientWebSocket ws, string type, int remaining)
{
    var message = await Receive(ws);
    Console.WriteLine(message);
    Check($"{type} event, remaining {remaining}",
        message.Contains($"\"{type}\"") && message.Contains($"\"remaining\":{remaining}") &&
        message.Contains("transactionId") && message.Contains("resourceId"));
}

string Token(string role, int minutes = 30, string issuer = "scm-4061-auth",
    string audience = "scm-4061-api", string? signKey = null)
{
    static string Encode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    var exp = DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeSeconds();
    var header = Encode(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
    var payload = Encode(JsonSerializer.SerializeToUtf8Bytes(
        new { sub = "tester", role, iss = issuer, aud = audience, exp }));
    var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(signKey ?? key),
        Encoding.UTF8.GetBytes($"{header}.{payload}"));
    return $"{header}.{payload}.{Encode(signature)}";
}