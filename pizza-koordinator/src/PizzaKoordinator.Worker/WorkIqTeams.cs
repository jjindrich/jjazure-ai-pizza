using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Teams.Core.Hosting;
using Microsoft.Teams.Core.Schema;

namespace PizzaKoordinator.Worker;

/// <summary>
/// Proactive channel posts as the agent user through the Agent 365 Work IQ Teams MCP server (real @mentions),
/// exposed to the Foundry agent as the one-tool MCP server <c>workiq_teams</c>.
/// </summary>
public sealed partial class WorkIqTeams(
    KoordinatorOptions options,
    CoordinatorState state,
    [FromKeyedServices("AzureAd")] BotTokenProvider tokens,
    IHttpClientFactory httpClientFactory,
    ILogger<WorkIqTeams> logger)
{
    public const string ToolName = "SendMessageToChannel";

    public async Task<string> PostAsync(string text, CancellationToken ct)
    {
        var channel = state.Channel;
        if (channel?.TeamId is null || channel.ChannelId is null)
            throw new InvalidOperationException("Pizza Koordinator jeste neni navazany na Teams kanal; zminte ho v kanalu.");
        var token = await tokens.GetAgenticUserTokenAsync(JsonSerializer.Deserialize<AgenticIdentity>(channel.AgenticIdentity)!, options.WorkIqScope, ct)
            ?? throw new InvalidOperationException("Agentic user token for Work IQ is unavailable.");
        var (html, people) = Format(text);
        var http = httpClientFactory.CreateClient();
        string? session = null;

        async Task<JsonNode?> RpcAsync(string method, JsonObject? parameters, int? id)
        {
            var body = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
            if (id is not null) body["id"] = id;
            if (parameters is not null) body["params"] = parameters;
            using var request = new HttpRequestMessage(HttpMethod.Post, options.WorkIqTeamsUrl)
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = new("Bearer", token);
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.Accept.ParseAdd("text/event-stream");
            if (session is not null) request.Headers.Add("Mcp-Session-Id", session);
            using var response = await http.SendAsync(request, ct);
            var payload = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Work IQ {method} failed: {(int)response.StatusCode} {payload}", null, response.StatusCode);
            if (response.Headers.TryGetValues("Mcp-Session-Id", out var values)) session ??= values.FirstOrDefault();
            var reply = ParseRpc(payload);
            if (reply?["error"] is { } error) throw new InvalidOperationException($"Work IQ {method} error: {error.ToJsonString()}");
            return reply?["result"];
        }

        await RpcAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "PizzaKoordinator", ["version"] = "1.0.0" }
        }, 1);
        await RpcAsync("notifications/initialized", null, null);
        var arguments = new JsonObject
        {
            ["teamId"] = channel.TeamId,
            ["channelId"] = channel.ChannelId,
            ["content"] = html,
            ["contentType"] = "html"
        };
        if (people.Count > 0)
            arguments["mentions"] = new JsonArray([.. people.Select(p => (JsonNode)new JsonObject
            {
                ["displayName"] = p.Name, ["id"] = p.Id, ["type"] = "user"
            })]).ToJsonString();
        var result = await RpcAsync("tools/call", new JsonObject { ["name"] = ToolName, ["arguments"] = arguments }, 2);
        var resultText = result?["content"]?[0]?["text"]?.ToString() ?? "";
        if (result?["isError"]?.GetValue<bool>() == true)
            throw new InvalidOperationException($"Work IQ refused the channel post: {resultText}");
        state.ChannelPosted();
        logger.LogInformation("Posted to the Teams channel via Work IQ with {Mentions} mention(s)", people.Count);
        return resultText;
    }

    /// <summary>Text to Teams HTML: ``` fences become &lt;pre&gt;, "@Name" stays for Work IQ to turn into a mention.</summary>
    internal (string Html, List<(string Name, string Id)> People) Format(string text)
    {
        var (normalized, people) = options.FindMentions(text.Trim().Replace("\r\n", "\n"));
        var parts = CodeFence().Split(normalized);
        var html = new StringBuilder();
        for (var i = 0; i < parts.Length; i++)
            html.Append(i % 2 == 1
                ? $"<pre>{WebUtility.HtmlEncode(parts[i].TrimEnd('\n'))}</pre>"
                : WebUtility.HtmlEncode(parts[i]).Replace("\n", "<br>"));
        return (html.ToString(), people);
    }

    /// <summary>Minimal stateless MCP server (JSON responses) for the Foundry agent.</summary>
    public async Task<IResult> McpAsync(JsonObject rpc, CancellationToken ct)
    {
        var id = rpc["id"]?.DeepClone();
        if (id is null) return Results.Accepted();
        var method = rpc["method"]?.ToString();
        JsonNode result;
        switch (method)
        {
            case "initialize":
                result = new JsonObject
                {
                    ["protocolVersion"] = rpc["params"]?["protocolVersion"]?.ToString() ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "workiq_teams", ["version"] = "1.0.0" }
                };
                break;
            case "ping":
                result = new JsonObject();
                break;
            case "tools/list":
                result = new JsonObject { ["tools"] = new JsonArray(Tool()) };
                break;
            case "tools/call":
                result = await CallToolAsync(rpc["params"] as JsonObject, ct);
                break;
            default:
                return Results.Json(new JsonObject
                {
                    ["jsonrpc"] = "2.0", ["id"] = id,
                    ["error"] = new JsonObject { ["code"] = -32601, ["message"] = $"Unsupported method or tool: {method}" }
                });
        }
        return Results.Json(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result });
    }

    private async Task<JsonObject> CallToolAsync(JsonObject? parameters, CancellationToken ct)
    {
        var content = parameters?["arguments"]?["content"]?.ToString();
        var (text, isError) = ("Zprava byla odeslana do Teams kanalu.", false);
        if (parameters?["name"]?.ToString() != ToolName) (text, isError) = ($"Neznamy nastroj; pouzij {ToolName}.", true);
        else if (string.IsNullOrWhiteSpace(content)) (text, isError) = ("Chybi content.", true);
        else
            try { await PostAsync(content, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Work IQ channel post requested by the agent failed");
                (text, isError) = ($"Odeslani do Teams selhalo: {ex.Message}", true);
            }
        return new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
            ["isError"] = isError
        };
    }

    private JsonObject Tool() => new()
    {
        ["name"] = ToolName,
        ["description"] = "Posle proaktivni zpravu do Teams kanalu koordinace jako Pizza Koordinator (Work IQ). " +
            $"Lide se oznaci zapisem @Jmeno: {string.Join(", ", options.Mentionable().Select(p => "@" + p.Name))}. " +
            "Blok ```diff ... ``` se zobrazi jako kod. Nepouzivej pro odpoved na prave prijatou zpravu.",
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["content"] = new JsonObject { ["type"] = "string", ["description"] = "Text zpravy cesky, vcetne @zminek" }
            },
            ["required"] = new JsonArray("content")
        }
    };

    /// <summary>Streamable HTTP replies are plain JSON or SSE; the JSON-RPC reply is the last data line.</summary>
    internal static JsonNode? ParseRpc(string payload)
    {
        payload = payload.Trim();
        if (payload.Length == 0) return null;
        if (payload.StartsWith('{')) return JsonNode.Parse(payload);
        return payload.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("data:"))
            .Select(l => l[5..].Trim()).Where(l => l.StartsWith('{')).Select(l => JsonNode.Parse(l)).LastOrDefault();
    }

    [GeneratedRegex(@"```[^\n]*\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex CodeFence();
}
