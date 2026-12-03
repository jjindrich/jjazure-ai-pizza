using System.Security.Claims;
using System.Text.RegularExpressions;

namespace PizzaKoordinator.Worker;

public sealed class KoordinatorOptions
{
    public const string SectionName = "Koordinator";
    public string? FoundryEndpoint { get; set; }
    public string FoundryAgentName { get; set; } = "pizza-koordinator-agent";
    public string AgentFoundryFeatures { get; set; } = "MicrosoftCopilot=V1Preview";
    public string PreferencesSkillName { get; set; } = "courier-preferences";
    public string? OrdersApiUrl { get; set; }
    public string AdminEmail { get; set; } = "jjadmin@jjazdev.org";
    public string AdminName { get; set; } = "JJ Admin";
    public string? AdminAadObjectId { get; set; }
    public string WorkIqTeamsUrl { get; set; } = "https://agent365.svc.cloud.microsoft/agents/servers/mcp_TeamsServer";
    public string WorkIqScope { get; set; } = "ce5029ee-c1d3-45c0-bdcc-efb5a4245687/.default";
    public string TimeZone { get; set; } = "Europe/Prague";
    public int PollSeconds { get; set; } = 30;
    public int UrgeAfterMinutes { get; set; } = 3;
    public int MaxUrges { get; set; } = 5;
    public string? AllowedTenantId { get; set; }
    public string? ToolAudience { get; set; }
    public string? GatewayClientId { get; set; }
    public bool AllowLocalAuthBypass { get; set; }
    public List<Courier> Couriers { get; set; } = [];

    public Courier? FindCourier(string? name) =>
        Couriers.FirstOrDefault(c => string.Equals(c.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    public Courier? FindSender(string? aadObjectId, string? displayName) =>
        Couriers.FirstOrDefault(c => !string.IsNullOrEmpty(aadObjectId) &&
            string.Equals(c.AadObjectId, aadObjectId, StringComparison.OrdinalIgnoreCase))
        ?? FindCourier(displayName);

    public bool IsAdmin(string? aadObjectId) =>
        !string.IsNullOrWhiteSpace(AdminAadObjectId) &&
        string.Equals(AdminAadObjectId, aadObjectId, StringComparison.OrdinalIgnoreCase);

    /// <summary>People the agent may @mention: couriers and the admin with a known Entra object ID.</summary>
    public IEnumerable<(string Name, string Id)> Mentionable()
    {
        foreach (var courier in Couriers.Where(c => !string.IsNullOrWhiteSpace(c.AadObjectId)))
            yield return (courier.Name, courier.AadObjectId!);
        if (!string.IsNullOrWhiteSpace(AdminAadObjectId)) yield return (AdminName, AdminAadObjectId);
    }

    /// <summary>Normalizes "@Name" to the configured spelling and returns the people mentioned in the text.</summary>
    public (string Text, List<(string Name, string Id)> People) FindMentions(string text)
    {
        var people = new List<(string Name, string Id)>();
        foreach (var person in Mentionable().OrderByDescending(p => p.Name.Length))
        {
            var pattern = new Regex("@" + Regex.Escape(person.Name) + @"(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!pattern.IsMatch(text)) continue;
            text = pattern.Replace(text, "@" + person.Name);
            people.Add(person);
        }
        return (text, people);
    }

    /// <summary>Only the DMZ Gateway's managed identity may call the Worker.</summary>
    public bool IsGatewayCaller(ClaimsPrincipal user) =>
        !string.IsNullOrWhiteSpace(AllowedTenantId) && !string.IsNullOrWhiteSpace(GatewayClientId) &&
        (user.FindFirst("tid") ?? user.FindFirst("http://schemas.microsoft.com/identity/claims/tenantid"))?.Value == AllowedTenantId &&
        (user.FindFirst("azp") ?? user.FindFirst("appid"))?.Value == GatewayClientId;
}

public sealed class Courier
{
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string? AadObjectId { get; set; }
}
