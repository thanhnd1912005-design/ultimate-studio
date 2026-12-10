using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;
using UltimateStudio.Providers.Adapters;

namespace UltimateStudio.Providers;

public sealed class ProviderRegistry : IProviderRegistry
{
    private readonly Dictionary<string, ProviderConfig> _providers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<ModelCapability>> _modelsByProvider = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IVideoProviderAdapter> _videoAdapters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ITextGenerationAdapter> _textAdapters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ITtsProviderAdapter> _ttsAdapters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IImageProviderAdapter> _imageAdapters = new(StringComparer.OrdinalIgnoreCase);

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
            RegisterAdapters(adapterKind, config, models, httpClient);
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

                        var taskType = m.TryGetProperty("taskType", out var ttEl) && Enum.TryParse<ModelTaskType>(ttEl.GetString(), true, out var parsedTt)
                            ? parsedTt : ModelTaskType.VideoGeneration;
                        var costSource = m.TryGetProperty("costSource", out var csEl) && Enum.TryParse<CostSourceType>(csEl.GetString(), true, out var parsedCs)
                            ? parsedCs : CostSourceType.PaidApi;
                        var mEnabled = !m.TryGetProperty("isEnabled", out var meEl) || meEl.GetBoolean();
                        var isDefault = m.TryGetProperty("isDefaultForTask", out var defEl) && defEl.GetBoolean();
                        var fallbackKey = m.TryGetProperty("fallbackModelKey", out var fbEl) ? fbEl.GetString() : null;
                        var runtimeStatus = m.TryGetProperty("runtimeStatus", out var rsEl) && Enum.TryParse<ModelRuntimeStatus>(rsEl.GetString(), true, out var parsedRs)
                            ? parsedRs : ModelRuntimeStatus.NotRunLive;
                        var flf = m.TryGetProperty("supportsFirstLastFrame", out var flfEl) && flfEl.GetBoolean();
                        var r2v = m.TryGetProperty("supportsReferenceToVideo", out var r2vEl) && r2vEl.GetBoolean();
                        var voices = ReadStringArray(m, "availableVoices");
                        var supportsSeed = m.TryGetProperty("supportsSeed", out var ssEl) && ssEl.GetBoolean();
                        var reqChan = m.TryGetProperty("requiredChannel", out var rcEl) && Enum.TryParse<GoogleAccessChannel>(rcEl.GetString(), true, out var parsedRc)
                            ? parsedRc
                            : AccountManager.InferChannelFromProvider(id, mode);
                        var adapterSupported = !m.TryGetProperty("adapterSupported", out var asEl) || asEl.GetBoolean();
                        var supportsVi = !m.TryGetProperty("supportsVietnamese", out var sviEl) || sviEl.GetBoolean();
                        var rateLimit = m.TryGetProperty("rateLimitSummary", out var rlEl) ? rlEl.GetString() ?? "" : "";
                        var inLimit = m.TryGetProperty("inputTokenLimit", out var itlEl) && itlEl.ValueKind == JsonValueKind.Number ? itlEl.GetInt32() : 0;
                        var outLimit = m.TryGetProperty("outputTokenLimit", out var otlEl) && otlEl.ValueKind == JsonValueKind.Number ? otlEl.GetInt32() : 0;
                        var notes = m.TryGetProperty("notes", out var ntEl) ? ntEl.GetString() ?? "" : "";

                        models.Add(new ModelCapability(
                            modelId, id, modelName, t2v, i2v,
                            durations, ratios, resolutions, audio,
                            pricingUnit, unitPrice, quotaScope, lastVerified, docUrl,
                            taskType, costSource, mEnabled, isDefault, fallbackKey,
                            runtimeStatus, flf, r2v, voices, supportsSeed,
                            reqChan, adapterSupported, supportsVi, rateLimit, inLimit, outLimit, notes));
                    }
                }

                entries.Add((config, adapterKind, models));
            }
        }

        return new ProviderRegistry(version, entries, httpClient);
    }

    private void RegisterAdapters(
        string adapterKind,
        ProviderConfig config,
        IReadOnlyList<ModelCapability> models,
        HttpClient httpClient)
    {
        switch (adapterKind.ToLowerInvariant())
        {
            case "gemini_text":
                _textAdapters[config.Id] = new GeminiTextAdapter(httpClient, config);
                break;
            case "gemini_tts":
                _ttsAdapters[config.Id] = new GeminiTtsAdapter(httpClient, config);
                break;
            case "cloudflare_flux":
                _imageAdapters[config.Id] = new CloudflareFluxAdapter(httpClient, config);
                break;
            case "gemini_omni":
                _videoAdapters[config.Id] = new GeminiOmniAdapter(httpClient, config, models);
                break;
            case "minimax_hailuo":
                _videoAdapters[config.Id] = new MiniMaxVideoAdapter(httpClient, config, models);
                break;
            case "vertex_veo":
                _videoAdapters[config.Id] = new VertexVeoAdapter(httpClient, config, models);
                break;
            case "kling_ai":
                _videoAdapters[config.Id] = new KlingVideoAdapter(httpClient, config, models);
                break;
            case "google_flow_handoff":
                _videoAdapters[config.Id] = new GoogleFlowHandoffAdapter(config, models);
                break;
            case "ffmpeg_local":
            case "catalog_reference":
                break;
            default:
                throw new NotSupportedException($"Adapter kind '{adapterKind}' chưa được hỗ trợ.");
        }
    }

    public IReadOnlyList<ProviderConfig> GetProviders() => _providers.Values.ToList();

    public IReadOnlyList<ModelCapability> GetModels(string? providerId = null, ModelTaskType? taskType = null)
    {
        IEnumerable<ModelCapability> seq = string.IsNullOrWhiteSpace(providerId)
            ? _modelsByProvider.Values.SelectMany(x => x)
            : (_modelsByProvider.TryGetValue(providerId, out var list) ? list : []);

        if (taskType.HasValue)
        {
            seq = seq.Where(m => m.TaskType == taskType.Value);
        }

        return seq.ToList();
    }

    public ProviderConfig? FindProvider(string providerId)
        => _providers.TryGetValue(providerId, out var p) ? p : null;

    public ModelCapability? FindModel(string providerId, string modelId)
        => GetModels(providerId).FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));

    public IVideoProviderAdapter? FindAdapter(string providerId)
        => _videoAdapters.TryGetValue(providerId, out var a) ? a : null;

    public ITextGenerationAdapter? FindTextAdapter(string providerId)
        => _textAdapters.TryGetValue(providerId, out var a) ? a : null;

    public ITtsProviderAdapter? FindTtsAdapter(string providerId)
        => _ttsAdapters.TryGetValue(providerId, out var a) ? a : null;

    public IImageProviderAdapter? FindImageAdapter(string providerId)
        => _imageAdapters.TryGetValue(providerId, out var a) ? a : null;

    public void UpsertModel(ModelCapability model)
    {
        if (!_modelsByProvider.TryGetValue(model.ProviderId, out var list))
        {
            list = [];
            _modelsByProvider[model.ProviderId] = list;
        }

        if (model.IsDefaultForTask)
        {
            foreach (var (pid, items) in _modelsByProvider)
            {
                for (var i = 0; i < items.Count; i++)
                {
                    if (items[i].TaskType == model.TaskType && items[i].IsDefaultForTask)
                    {
                        items[i] = items[i] with { IsDefaultForTask = false };
                    }
                }
            }
        }

        var idx = list.FindIndex(m => string.Equals(m.Id, model.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            list[idx] = model;
        }
        else
        {
            list.Add(model);
        }
    }

    public bool RemoveModel(string providerId, string modelId)
    {
        if (!_modelsByProvider.TryGetValue(providerId, out var list))
        {
            return false;
        }

        var removed = list.RemoveAll(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
        return removed > 0;
    }

    public void UpdateModelStatus(string providerId, string modelId, ModelRuntimeStatus status)
    {
        if (!_modelsByProvider.TryGetValue(providerId, out var list))
        {
            return;
        }

        var idx = list.FindIndex(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            list[idx] = list[idx] with { RuntimeStatus = status };
        }
    }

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
