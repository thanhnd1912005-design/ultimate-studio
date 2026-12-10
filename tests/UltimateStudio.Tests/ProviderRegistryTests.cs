using UltimateStudio.Core.Models;
using UltimateStudio.Providers;
using Xunit;

namespace UltimateStudio.Tests;

public sealed class ProviderRegistryTests
{
    [Fact]
    public void CatalogLoadsMultiProviderWithoutHardcoding()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var http = new HttpClient();
        var registry = ProviderRegistry.LoadFromFile(catalogPath, http);

        var providers = registry.GetProviders();
        Assert.Contains(providers, p => p.Id == "gemini_omni" && p.IntegrationMode == IntegrationMode.DirectApi);
        Assert.Contains(providers, p => p.Id == "vertex_veo" && p.IntegrationMode == IntegrationMode.DirectApi);
        Assert.Contains(providers, p => p.Id == "minimax_hailuo" && p.IntegrationMode == IntegrationMode.DirectApi);
        Assert.Contains(providers, p => p.Id == "kling_ai" && p.IntegrationMode == IntegrationMode.DirectApi);
        Assert.Contains(providers, p => p.Id == "google_flow_handoff" && p.IntegrationMode == IntegrationMode.HandoffOnly);
    }

    [Fact]
    public void DynamicJsonCatalogSupportsAddingNewProviderConfig()
    {
        var customJson = """
            {
              "catalogVersion": "test-1.0",
              "providers": [
                {
                  "id": "minimax_custom_eu",
                  "displayName": "MiniMax EU",
                  "adapterKind": "minimax_hailuo",
                  "integrationMode": "DirectApi",
                  "baseUrl": "https://api.minimax.io",
                  "isEnabled": true,
                  "models": [
                    {
                      "id": "MiniMax-H3-Highspeed",
                      "displayName": "H3 Fast",
                      "supportsT2V": true,
                      "supportsI2V": false,
                      "supportedDurationsSec": [4],
                      "supportedRatios": ["16:9"],
                      "supportedResolutions": ["768p"],
                      "supportsAudio": true,
                      "pricingUnit": "USD",
                      "estimatedUnitPrice": 0.06
                    }
                  ]
                }
              ]
            }
            """;

        using var http = new HttpClient();
        var registry = ProviderRegistry.LoadFromJson(customJson, http);
        Assert.NotNull(registry.FindProvider("minimax_custom_eu"));
        Assert.NotNull(registry.FindModel("minimax_custom_eu", "MiniMax-H3-Highspeed"));
    }

    [Fact]
    public async Task GoogleFlowHandoffBlocksDirectApiSubmission()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var http = new HttpClient();
        var registry = ProviderRegistry.LoadFromFile(catalogPath, http);
        var adapter = registry.FindAdapter("google_flow_handoff")!;
        var model = registry.FindModel("google_flow_handoff", "google-flow-web")!;
        var acc = new AccountReference("acc-1", "google_flow_handoff", "Flow", "WEB", "dpapi:acc-1", AccountStatus.Ready, "", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        var req = new VideoGenerationRequest("proj-default", "google_flow_handoff", model.Id, acc.Id, "test", null, 4, "16:9", "720p", true);

        var res = await adapter.SubmitAsync(req, model, acc, "", "idem-1");
        Assert.False(res.Accepted);
        Assert.Equal(ErrorCategory.Unsupported, res.ErrorCategory);
    }
}
