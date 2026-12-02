using System.Text.Json;
using YamlDotNet.RepresentationModel;

namespace PizzaKoordinator.Tests;

public sealed class FoundryManifestTests
{
    [Fact]
    public void Agent_operations_and_worker_use_the_same_two_couriers()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Worker", "appsettings.json")));
        var couriers = settings.RootElement.GetProperty("Koordinator").GetProperty("Couriers")
            .EnumerateArray().ToArray();
        Assert.Equal(new[] { "Kuryr1", "Kuryr2" }, couriers.Select(c => c.GetProperty("Name").GetString()));
        Assert.Equal(new[] { "kuryr1@jjazdev.org", "kuryr2@jjazdev.org" },
            couriers.Select(c => c.GetProperty("Email").GetString()));

        using var reader = File.OpenText(Path.Combine(AppContext.BaseDirectory, "Foundry", "azure.yaml"));
        var document = new YamlStream();
        document.Load(reader);
        var service = Get(Get(document.Documents[0].RootNode, "services"), "pizza-koordinator-agent");
        var tools = Assert.IsType<YamlSequenceNode>(Get(service, "tools"));
        var openApi = Assert.Single(tools.Children, tool =>
            Get(tool, "type") is YamlScalarNode { Value: "openapi" });
        var paths = Get(Get(Get(openApi, "openapi"), "spec"), "paths");
        foreach (var path in new[] { "/v1/deliveries/assign", "/v1/deliveries/complete", "/v1/preference-changes" })
        {
            var post = Get(Get(paths, path), "post");
            var schema = Get(Get(Get(Get(post, "requestBody"), "content"), "application/json"), "schema");
            var allowed = Assert.IsType<YamlSequenceNode>(Get(Get(Get(schema, "properties"), "courier"), "enum"));
            Assert.Equal(new[] { "Kuryr1", "Kuryr2" }, allowed.Children.Cast<YamlScalarNode>().Select(c => c.Value));
        }
    }

    [Fact]
    public void Meeting_location_schema_has_no_unexpected_yaml_keys()
    {
        using var reader = File.OpenText(Path.Combine(AppContext.BaseDirectory, "Foundry", "azure.yaml"));
        var document = new YamlStream();
        document.Load(reader);

        var service = Get(Get(document.Documents[0].RootNode, "services"), "pizza-koordinator-agent");
        var tools = Assert.IsType<YamlSequenceNode>(Get(service, "tools"));
        var openApi = Assert.Single(tools.Children, tool =>
            Get(tool, "type") is YamlScalarNode { Value: "openapi" });
        var spec = Get(Get(openApi, "openapi"), "spec");
        var meeting = Get(Get(Get(spec, "paths"), "/v1/meetings"), "post");
        var schema = Get(Get(Get(Get(meeting, "requestBody"), "content"), "application/json"), "schema");
        var location = Assert.IsType<YamlMappingNode>(Get(Get(schema, "properties"), "location"));

        Assert.Equal(["description", "type"], location.Children.Keys
            .Cast<YamlScalarNode>()
            .Select(key => key.Value)
            .OrderBy(key => key, StringComparer.Ordinal));
    }

    private static YamlNode Get(YamlNode node, string key) =>
        Assert.IsType<YamlMappingNode>(node).Children[new YamlScalarNode(key)];
}
