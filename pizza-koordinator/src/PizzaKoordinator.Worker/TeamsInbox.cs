using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PizzaKoordinator.Worker;

/// <summary>
/// One Teams turn relayed by the DMZ Gateway: runs the agent and returns the reply activity,
/// which the Gateway (the Teams-facing bot) sends back into the same conversation.
/// </summary>
public sealed partial class TeamsInbox(Coordinator coordinator, CoordinatorState state, KoordinatorOptions options)
{
    /// <summary>Returns the reply activity JSON, or null when there is nothing to answer.</summary>
    public async Task<string?> HandleAsync(JsonElement activity, CancellationToken ct)
    {
        if (!activity.TryGetProperty("type", out var type) || type.GetString() != "message") return null;
        var inbound = coordinator.Capture(activity);
        var text = Mention().Replace(inbound.Text ?? "", "").Trim();
        if (text.Length == 0) return null;

        if (Decision().Match(text) is { Success: true } match)
        {
            var approve = match.Groups[1].Value.StartsWith("schval", StringComparison.OrdinalIgnoreCase)
                || match.Groups[1].Value.StartsWith("approve", StringComparison.OrdinalIgnoreCase);
            return ReplyActivity(await coordinator.DecideAsync(inbound.Sender, approve, match.Groups[2].Value, ct), options, state.TeamsUserIds);
        }

        var sender = inbound.Sender;
        var courier = options.FindSender(sender.AadObjectId, sender.Name);
        if (courier is not null) state.CourierActivity();
        var role = courier is not null ? $"kuryr {courier.Name}" : options.IsAdmin(sender.AadObjectId) ? "admin" : "jiny uzivatel";
        var reply = await coordinator.AskAsync($"""
            ZPRAVA_Z_TEAMS
            Odesilatel: {sender.Name} (role: {role})
            Text: {text}
            """, ct);
        return string.IsNullOrWhiteSpace(reply) ? null : ReplyActivity(reply, options, state.TeamsUserIds);
    }

    /// <summary>Message activity whose "@Name" tokens become real Teams mentions.</summary>
    internal static string ReplyActivity(string text, KoordinatorOptions options, IReadOnlyDictionary<string, string>? teamsUserIds = null)
    {
        var (normalized, people) = options.FindMentions(text.Trim());
        var entities = new JsonArray();
        foreach (var (name, id) in people)
        {
            normalized = Regex.Replace(normalized, "@" + Regex.Escape(name) + @"(?!\w)", $"<at>{name}</at>");
            entities.Add(new JsonObject
            {
                ["type"] = "mention",
                ["text"] = $"<at>{name}</at>",
                ["mentioned"] = new JsonObject { ["id"] = teamsUserIds?.GetValueOrDefault(id) ?? id, ["name"] = name }
            });
        }
        var activity = new JsonObject { ["type"] = "message", ["text"] = normalized };
        if (entities.Count > 0) activity["entities"] = entities;
        return activity.ToJsonString();
    }

    [GeneratedRegex(@"\b(schval\w*|approve\w*|zamit\w*|reject\w*)\s+([0-9a-f]{6})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Decision();

    [GeneratedRegex("<at>.*?</at>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Mention();
}
