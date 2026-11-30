// Samples of the Zelvo .NET SDK (task X2). Settings come from the environment:
//   ZELVO_URL       the installation's address, for example https://servicedesk.example.ae
//   ZELVO_TENANT    the tenant's slug (optional)
//   ZELVO_API_KEY   an API key of Settings → Integrations
//
//   ZELVO_REQUESTER_EMAIL=sara@example.ae dotnet run -- raise-incident "The printer on floor 3 is jammed"
//   dotnet run -- follow-request <service request id>
//   ZELVO_WEBHOOK_SECRET=whsec_... dotnet run -- receive-webhooks 8090
using System.Net;
using Zelvo.Sdk;
using Zelvo.Sdk.Generated.Models;

var command = args.FirstOrDefault();
if (command == "receive-webhooks")
{
    await ReceiveWebhooksAsync(args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 8090);
    return;
}

using var zelvo = ZelvoClient.Create(new ZelvoClientOptions
{
    BaseUrl = new Uri(Environment.GetEnvironmentVariable("ZELVO_URL") ?? throw new InvalidOperationException("Set ZELVO_URL.")),
    Tenant = Environment.GetEnvironmentVariable("ZELVO_TENANT"),
    ApiKey = Environment.GetEnvironmentVariable("ZELVO_API_KEY") ?? throw new InvalidOperationException("Set ZELVO_API_KEY."),
});

try
{
    switch (command)
    {
        case "raise-incident":
            // Integrations raise incidents through the MCP server's create_incident tool (the
            // integration is made an AI agent in Settings → AI → MCP server; the change may wait
            // for a person's approval there). People raise them in the portal.
            var answer = await zelvo.Mcp.CallToolAsync("create_incident", new()
            {
                ["title"] = args.Length > 1 ? args[1] : "Raised with the Zelvo SDK",
                ["description"] = "Sent by the .NET sample.",
                ["requesterEmail"] = Environment.GetEnvironmentVariable("ZELVO_REQUESTER_EMAIL") ?? throw new InvalidOperationException("Set ZELVO_REQUESTER_EMAIL."),
                ["impact"] = 2,
                ["urgency"] = 2,
            });
            Console.WriteLine(answer["content"]?[0]?["text"]?.ToString() ?? answer.ToJsonString());
            break;
        case "follow-request" when args.Length > 1 && Guid.TryParse(args[1], out var id):
            // Follow a service request until it is resolved or closed.
            while (true)
            {
                var request = await zelvo.V1.ServiceRequests[id].GetAsync();
                var step = request?.CurrentStep is { } current && request.Steps is { Count: > 0 } steps && current < steps.Count ? steps[current].Name?.En : null;
                Console.WriteLine($"{request?.Number}: {request?.State}{(step is null ? "" : $", step {step}")}");
                if (request?.State is TicketState.Resolved or TicketState.Closed)
                {
                    break;
                }

                await Task.Delay(TimeSpan.FromSeconds(30));
            }

            break;
        default:
            Console.WriteLine("Commands: raise-incident <title> | follow-request <id> | receive-webhooks [port]");
            break;
    }
}
catch (ZelvoApiException refused)
{
    // Every refusal carries Zelvo's code, for example validation-failed or module-not-licensed.
    Console.Error.WriteLine($"Refused: {refused.Code} {refused.Title}");
    foreach (var (field, messages) in refused.Errors)
    {
        Console.Error.WriteLine($"  {field}: {string.Join(" ", messages)}");
    }

    Environment.ExitCode = 1;
}

// Receive webhooks (Settings → Integrations → Webhooks), checking each signature first.
static async Task ReceiveWebhooksAsync(int port)
{
    var secret = Environment.GetEnvironmentVariable("ZELVO_WEBHOOK_SECRET") ?? throw new InvalidOperationException("Set ZELVO_WEBHOOK_SECRET.");
    using var listener = new HttpListener();
    listener.Prefixes.Add($"http://localhost:{port}/");
    listener.Start();
    Console.WriteLine($"Waiting for webhooks on http://localhost:{port}/ (put HTTPS in front of it for a real installation).");
    while (true)
    {
        var context = await listener.GetContextAsync();
        using var reader = new StreamReader(context.Request.InputStream);
        var body = await reader.ReadToEndAsync();
        var genuine = ZelvoWebhooks.Verify(secret, h => context.Request.Headers[h], body);
        context.Response.StatusCode = genuine ? (int)HttpStatusCode.OK : (int)HttpStatusCode.Unauthorized;
        context.Response.Close();
        // Only the event's name and size, with line breaks removed: a sender must not be able to forge log lines.
        var name = (context.Request.Headers["Zelvo-Event"] ?? "").Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal);
        Console.WriteLine(genuine ? $"{name}: {body.Length} characters" : "Refused a delivery whose signature does not match.");
    }
}
