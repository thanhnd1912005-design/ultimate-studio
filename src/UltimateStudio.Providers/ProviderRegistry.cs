using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Providers.Adapters;

namespace UltimateStudio.Providers;

public sealed class ProviderRegistry : IProviderRegistry
{
    private readonly Dictionary<string, ProviderConfig> _providers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<ModelCapability>> _modelsByProvider = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IVideoProviderAdapter> _adapters = new(StringComparer.OrdinalIgnoreCase);

    public string CatalogVersion { get; }

    private ProviderRegistry(
        string catalogVersion,
        IEnumerable<(ProviderConfig Config, string AdapterKind, List<ModelCapability> Models)> entries,
        HttpClient httpClient)
    {
        CatalogVersion = catalogVersion;
        foreach (var (config, adapterKind, models) in entries)
        {
            _providers[config.Id] = config;
            _modelsByProvider[config.Id] = models;
            _adapters[config.Id] = CreateAdapter(adapterKind, config, models, httpClient);
        }
    }

    public static ProviderRegistry LoadFromFile(string catalogPath, HttpClient httpClient)
    {
        var json = File.ReadAllText(catalogPath);
        return LoadFromJson(json, httpClient);
    }

    public static ProviderRegistry LoadFromJson(string json, HttpClient httpClient)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var version = root.TryGetProperty("catalogVersion", out var vEl) ? vEl.GetString() ?? "1.0" : "1.0";
        var now = DateTimeOffset.UtcNow;
        var entries = new List<(ProviderConfig, string, List<ModelCapability>)>();

        if (root.TryGetProperty("providers", out var providersEl) && providersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in providersEl.EnumerateArray())
            {
                var id = p.GetProperty("id").GetString() ?? throw new InvalidDataException("Provider missing id");
                var displayName = p.GetProperty("displayName").GetString() ?? id;
                var adapterKind = p.TryGetProperty("adapterKind", out var ak) ? ak.GetString() ?? id : id;
                var modeStr = p.GetProperty("integrationMode").GetString() ?? "DirectApi";
                var mode = Enum.Parse<IntegrationMode>(modeStr, ignoreCase: true);
                var baseUrl = p.TryGetProperty("baseUrl", out var bu) ? bu.GetString() ?? "" : "";
                var isEnabled = !p.TryGetProperty("isEnabled", out var en) || en.GetBoolean();

                var config = new ProviderConfig(id, displayName, mode, baseUrl, isEnabled, version, now);
                var models = new List<ModelCapability>();
                if (p.TryGetProperty("models", out var modelsEl) && modelsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in modelsEl.EnumerateArray())
                    {
                        var modelId = m.GetProperty("id").GetString() ?? throw new InvalidDataException("Model missing id");
                        var modelName = m.GetProperty("displayName").GetString() ?? modelId;
                        var t2v = !m.TryGetProperty("supportsT2V", out var t2vEl) || t2vEl.GetBoolean();
                        var i2v = m.TryGetProperty("supportsI2V", out var i2vEl) && i2vEl.GetBoolean();
                        var durations = ReadIntArray(m, "supportedDurationsSec");
                        var ratios = ReadStringArray(m, "supportedRatios");
                        var resolutions = ReadStringArray(m, "supportedResolutions");
                        var audio = m.TryGetProperty("supportsAudio", out var audEl) && audEl.GetBoolean();
                        var pricingUnit = m.TryGetProperty("pricingUnit", out var puEl) ? puEl.GetString() ?? "UNKNOWN" : "UNKNOWN";
                        decimal? unitPrice = m.TryGetProperty("estimatedUnitPrice", out var upEl) && upEl.ValueKind == JsonValueKind.Number
                            ? upEl.GetDecimal()
                            : null;
                        var quotaScope = m.TryGetProperty("quotaScope", out var qsEl) ? qsEl.GetString() ?? "" : "";
                        var lastVerified = m.TryGetProperty("lastVerified", out var lvEl) ? lvEl.GetString() ?? "" : "";
                        var docUrl = m.TryGetProperty("docUrl", out var duEl) ? duEl.GetString() ?? "" : "";

                        models.Add(new ModelCapability(
                            modelId, id, modelName, t2v, i2v,
                            durations, ratios, resolutions, audio,
                            pricingUnit, unitPrice, quotaScope, lastVerified, docUrl));
                    }
                }

                entries.Add((config, adapterKind, models));
            }
        }

        return new ProviderRegistry(version, entries, httpClient);
    }

    private static IVideoProviderAdapter CreateAdapter(
        string adapterKind,
        ProviderConfig config,
        IReadOnlyList<ModelCapability> models,
        HttpClient httpClient) => adapterKind.ToLowerInvariant() switch
        {
            "gemini_omni" => new GeminiOmniAdapter(httpClient, config, models),
            "minimax_hailuo" => new MiniMaxVideoAdapter(httpClient, config, models),
            "vertex_veo" => new VertexVeoAdapter(httpClient, config, models),
            "kling_ai" => new KlingVideoAdapter(httpClient, config, models),
            "google_flow_handoff" => new GoogleFlowHandoffAdapter(config, models),
            _ => throw new NotSupportedException($"Adapter kind '{adapterKind}' chưa được hỗ trợ.")
        };

    public IReadOnlyList<ProviderConfig> GetProviders() => _providers.Values.ToList();

    public IReadOnlyList<ModelCapability> GetModels(string? providerId = null)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return _modelsByProvider.Values.SelectMany(x => x).ToList();
        }

        return _modelsByProvider.TryGetValue(providerId, out var list) ? list : [];
    }

    public ProviderConfig? FindProvider(string providerId)
        => _providers.TryGetValue(providerId, out var p) ? p : null;

    public ModelCapability? FindModel(string providerId, string modelId)
        => GetModels(providerId).FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));

    public IVideoProviderAdapter? FindAdapter(string providerId)
        => _adapters.TryGetValue(providerId, out var a) ? a : null;

    private static IReadOnlyList<int> ReadIntArray(JsonElement el, string propName)
    {
        if (!el.TryGetProperty(propName, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return arr.EnumerateArray().Select(x => x.GetInt32()).ToList();
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement el, string propName)
    {
        if (!el.TryGetProperty(propName, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return arr.EnumerateArray().Select(x => x.GetString() ?? "").Where(s => !string.IsNullOrEmpty(s)).ToList();
    }
}
