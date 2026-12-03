using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Channels;
using Azure.Core;
using Azure.Identity;
using Microsoft.Identity.Web;
using Microsoft.Teams.Core.Hosting;
using Microsoft.Teams.Core.Http;
using Microsoft.Teams.Core.Schema;
using PizzaKoordinator.Gateway;

// DMZ Gateway: the only public component. It authenticates Teams (Agent 365) and Foundry tool callers,
// relays each Teams turn to the internal Worker and delivers the reply to Teams as the agentic user
// (blueprint credential via its own managed identity, no secret). No Graph/Foundry access or business logic.
var builder = WebApplication.CreateBuilder(args);

var options = builder.Configuration.GetSection(GatewayOptions.SectionName).Get<GatewayOptions>() ?? new();
var localBypass = builder.Environment.IsDevelopment() && options.AllowLocalAuthBypass;
if (!localBypass)
{
    var missing = new[] { (nameof(options.WorkerUrl), options.WorkerUrl), (nameof(options.AllowedTenantId), options.AllowedTenantId),
            (nameof(options.ToolAudience), options.ToolAudience), (nameof(options.FoundryClientId), options.FoundryClientId),
            ("AzureAd:ClientId", builder.Configuration["AzureAd:ClientId"]),
            ("AzureAd:ClientCredentials:0:SourceType", builder.Configuration["AzureAd:ClientCredentials:0:SourceType"]) }
        .Where(x => string.IsNullOrWhiteSpace(x.Item2)).Select(x => x.Item1).ToArray();
    if (missing.Length > 0)
        throw new InvalidOperationException($"Gateway configuration is incomplete: {string.Join(", ", missing)}.");
}
builder.Configuration["ToolApi:Instance"] = "https://login.microsoftonline.com/";
builder.Configuration["ToolApi:ClientId"] = options.ToolAudience;
builder.Configuration["ToolApi:TenantId"] = options.AllowedTenantId;

// A Worker turn includes the Foundry agent run, so it may take minutes.
builder.Services.AddHttpClient("worker", http =>
{
    http.BaseAddress = new Uri((options.WorkerUrl ?? "http://localhost:5080").TrimEnd('/') + "/");
    http.Timeout = TimeSpan.FromMinutes(5);
});
builder.Services.AddHealthChecks();
// Inbound Teams validation plus outbound replies, typing and reactions as the agentic user (managed identity FIC).
builder.Services.AddBotApplication("AzureAd");
builder.Services.AddAuthentication().AddMicrosoftIdentityWebApi(builder.Configuration.GetSection("ToolApi"), "Tools");
builder.Services.AddAuthorization(auth => auth.AddPolicy("foundry", policy =>
{
    if (localBypass) { policy.RequireAssertion(_ => true); return; }
    policy.AddAuthenticationSchemes("Tools").RequireAuthenticatedUser()
        .RequireAssertion(ctx => options.IsFoundryCaller(ctx.User));
}));

var app = builder.Build();
TokenCredential credential = new DefaultAzureCredential();
var workerScope = new TokenRequestContext([$"api://{options.ToolAudience}/.default"]);
var workers = app.Services.GetRequiredService<IHttpClientFactory>();

async Task<HttpResponseMessage> ForwardAsync(HttpRequestMessage request, CancellationToken ct)
{
    if (!localBypass)
        request.Headers.Authorization = new("Bearer", (await credential.GetTokenAsync(workerScope, ct)).Token);
    return await workers.CreateClient("worker").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
}

app.MapHealthChecks("/health");
app.MapGet("/health/ready", async (CancellationToken ct) =>
{
    using var request = new HttpRequestMessage(HttpMethod.Get, "v1/deliveries");
    using var response = await ForwardAsync(request, ct);
    response.EnsureSuccessStatusCode();
    return Results.Text("Healthy");
});

// Teams -> queue: acknowledge within Teams' timeout and mark the message as seen (eyes); the turn runs in the background.
var logger = app.Services.GetRequiredService<ILogger<Program>>();
var turns = Channel.CreateBounded<CoreActivity>(100);
var bot = app.UseBotApplication("api/messages");
bot.OnActivity = async (activity, ct) =>
{
    if (!string.Equals(activity.Type, "message", StringComparison.OrdinalIgnoreCase)) return;
    if (!turns.Writer.TryWrite(activity)) throw new InvalidOperationException("Gateway turn queue is full.");
    try
    {
        await bot.ConversationClient.AddReactionAsync(activity.Conversation!.Id, activity.Id!, "1f440_eyes", activity.ServiceUrl!,
            BotRequestContext.FromInboundActivity(activity), cancellationToken: ct);
    }
    catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogWarning(ex, "Seen reaction failed"); }
};

// Queue -> Worker turn -> Teams reply sent by the Gateway, with a typing indicator while the agent works.
async Task RelayAsync(CoreActivity activity, CancellationToken ct)
{
    var identity = AgenticIdentity.FromAccount(activity.Recipient);
    Task SendAsync(string json, CancellationToken token) =>
        bot.SendActivityAsync(activity.Conversation!.Id, CoreActivityInput.FromJsonString(json), activity.ServiceUrl!, identity, cancellationToken: token);
    var conversationType = activity.Conversation?.Properties.TryGetValue("conversationType", out var type) == true ? type?.ToString() : null;
    using var typing = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var typingLoop = conversationType is "personal" or "groupChat" ? Task.Run(async () =>
    {
        for (; !typing.IsCancellationRequested; await Task.Delay(TimeSpan.FromSeconds(4), typing.Token))
            await SendAsync("""{"type":"typing"}""", typing.Token);
    }, typing.Token) : Task.CompletedTask;
    string? reply;
    try
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "internal/teams/turn")
        {
            Content = new StringContent(activity.ToJson(), Encoding.UTF8, "application/json")
        };
        using var response = await ForwardAsync(request, ct);
        response.EnsureSuccessStatusCode();
        reply = response.StatusCode == HttpStatusCode.NoContent ? null : await response.Content.ReadAsStringAsync(ct);
    }
    catch (Exception ex) when (!ct.IsCancellationRequested)
    {
        logger.LogError(ex, "Worker turn failed");
        reply = """{"type":"message","text":"Omlouvám se, zprávu se teď nepodařilo zpracovat. Zkuste to prosím znovu."}""";
    }
    finally
    {
        await typing.CancelAsync();
        try { await typingLoop; }
        catch (OperationCanceledException) { }
        catch (Exception ex) { logger.LogDebug(ex, "Typing indicator failed"); }
    }
    if (!string.IsNullOrWhiteSpace(reply)) await SendAsync(reply, ct);
}

var stopping = app.Lifetime.ApplicationStopping;
_ = Task.Run(async () =>
{
    await foreach (var activity in turns.Reader.ReadAllAsync(stopping))
        try { await RelayAsync(activity, stopping); }
        catch (Exception ex) when (!stopping.IsCancellationRequested) { logger.LogError(ex, "Teams reply failed"); }
});

// Foundry OpenAPI tools -> Worker: authenticated reverse proxy for /v1 only.
app.Map("/v1/{**path}", async (HttpContext context, string? path) =>
{
    using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), $"v1/{path}{context.Request.QueryString}");
    if (context.Request.ContentLength > 0 || context.Request.Headers.TransferEncoding.Count > 0)
    {
        request.Content = new StreamContent(context.Request.Body);
        if (context.Request.ContentType is { } contentType) request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
    }
    using var response = await ForwardAsync(request, context.RequestAborted);
    context.Response.StatusCode = (int)response.StatusCode;
    if (response.Content.Headers.ContentType is { } responseType) context.Response.ContentType = responseType.ToString();
    await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
}).RequireAuthorization("foundry");

await app.RunAsync();
