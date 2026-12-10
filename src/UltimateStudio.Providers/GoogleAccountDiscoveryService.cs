using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;

namespace UltimateStudio.Providers;

public sealed class GoogleAccountDiscoveryService : IGoogleDiscoveryAdapter
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public GoogleAccountDiscoveryService(HttpClient http, string baseUrl = "https://generativelanguage.googleapis.com")
    {
        _http = http;
        _baseUrl = baseUrl.TrimEnd('/');
    }

    public async Task<GoogleDiscoveryResult> DiscoverModelsAsync(
        AccountReference account,
        string secret,
        IProviderRegistry registry,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        if (string.IsNullOrWhiteSpace(secret))
        {
            return new GoogleDiscoveryResult(account.Id, account.ProviderId, false,
                "Tài khoản chưa có Google AI Studio API key trong DPAPI store.", [], 0, 0, now);
        }

        var discovered = new List<DiscoveredModelRecord>();
        var catalogModels = registry.GetModels().ToList();
        var catalogById = catalogModels
            .GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        string? pageToken = null;
        int safetyPages = 0;

        try
        {
            do
            {
                safetyPages++;
                var url = string.IsNullOrWhiteSpace(pageToken)
                    ? $"{_baseUrl}/v1beta/models?pageSize=200"
                    : $"{_baseUrl}/v1beta/models?pageSize=200&pageToken={Uri.EscapeDataString(pageToken)}";

                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Add("x-goog-api-key", secret.Trim());

                using var resp = await _http.SendAsync(req, ct);
                var body = await resp.Content.ReadAsStringAsync(ct);

                if (!resp.IsSuccessStatusCode)
                {
                    var cat = HttpFailureClassifier.Classify((int)resp.StatusCode, body);
                    var msg = cat switch
                    {
                        ErrorCategory.Auth => $"Xác thực API key thất bại (HTTP {(int)resp.StatusCode}). Hãy kiểm tra key tại aistudio.google.com.",
                        ErrorCategory.Quota or ErrorCategory.RateLimit => $"Tài khoản bị giới hạn quota/rate-limit khi đồng bộ (HTTP {(int)resp.StatusCode}).",
                        _ => $"Đồng bộ /v1beta/models thất bại (HTTP {(int)resp.StatusCode}): {LogRedactor.Redact(body)}"
                    };
                    return new GoogleDiscoveryResult(account.Id, account.ProviderId, false, msg, [], 0, 0, now);
                }

                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                pageToken = root.TryGetProperty("nextPageToken", out var ptEl) && ptEl.ValueKind == JsonValueKind.String
                    ? ptEl.GetString()
                    : null;

                if (!root.TryGetProperty("models", out var modelsEl) || modelsEl.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var item in modelsEl.EnumerateArray())
                {
                    var fullName = item.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                    var modelId = fullName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                        ? fullName["models/".Length..]
                        : (item.TryGetProperty("baseModelId", out var bEl) ? bEl.GetString() ?? fullName : fullName);
                    if (string.IsNullOrWhiteSpace(modelId))
                    {
                        continue;
                    }

                    var displayName = item.TryGetProperty("displayName", out var dnEl) ? dnEl.GetString() ?? modelId : modelId;
                    var description = item.TryGetProperty("description", out var descEl) ? descEl.GetString() ?? "" : "";
                    var inLimit = item.TryGetProperty("inputTokenLimit", out var inEl) && inEl.ValueKind == JsonValueKind.Number ? inEl.GetInt32() : 0;
                    var outLimit = item.TryGetProperty("outputTokenLimit", out var outEl) && outEl.ValueKind == JsonValueKind.Number ? outEl.GetInt32() : 0;
                    var methods = ReadMethods(item);

                    var hasCatalog = catalogById.TryGetValue(modelId, out var catModel);
                    var isDeprecated = (hasCatalog && catModel!.RuntimeStatus == ModelRuntimeStatus.Deprecated)
                        || description.Contains("deprecated", StringComparison.OrdinalIgnoreCase)
                        || description.Contains("discontinued", StringComparison.OrdinalIgnoreCase)
                        || modelId.EndsWith("-exp", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(modelId, "gemini-3.1-flash-lite-preview", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(modelId, "gemini-3.1-flash-tts-preview", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(modelId, "lyria-realtime-exp", StringComparison.OrdinalIgnoreCase);

                    var adapterSupported = hasCatalog && catModel!.AdapterSupported;
                    var effectiveStatus = isDeprecated
                        ? ModelRuntimeStatus.Deprecated
                        : (adapterSupported ? ModelRuntimeStatus.AdapterSupported : ModelRuntimeStatus.Discovered);

                    // API list proves endpoint visibility, NOT paid billing or Free Tier entitlement.
                    // We set EntitledForUse=true for visible active endpoints unless known deprecated.
                    bool? entitled = !isDeprecated && methods.Count > 0;

                    discovered.Add(new DiscoveredModelRecord(
                        AccountId: account.Id,
                        ProviderId: account.ProviderId,
                        ModelId: modelId,
                        DisplayName: displayName,
                        SupportedMethods: methods,
                        InputTokenLimit: inLimit,
                        OutputTokenLimit: outLimit,
                        IsCatalogMatch: hasCatalog,
                        IsAdapterSupported: adapterSupported,
                        IsDeprecated: isDeprecated,
                        EntitledForUse: entitled,
                        EffectiveStatus: effectiveStatus,
                        DiscoveredAt: now));
                }
            }
            while (!string.IsNullOrWhiteSpace(pageToken) && safetyPages < 10);

            var newCount = discovered.Count(d => !d.IsCatalogMatch && !d.IsDeprecated);
            var deprecatedCount = discovered.Count(d => d.IsDeprecated);
            var summaryMsg = $"Đã đồng bộ {discovered.Count} models từ /v1beta/models (0 token tiêu tốn): {discovered.Count(d => d.IsAdapterSupported)} khớp adapter, {newCount} mới phát hiện, {deprecatedCount} deprecated.";
            return new GoogleDiscoveryResult(account.Id, account.ProviderId, true, summaryMsg, discovered, newCount, deprecatedCount, now);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new GoogleDiscoveryResult(account.Id, account.ProviderId, false,
                $"Lỗi mạng/phân tích phản hồi khi đồng bộ Google API: {LogRedactor.Redact(ex.Message)}", [], 0, 0, now);
        }
    }

    private static IReadOnlyList<string> ReadMethods(JsonElement item)
    {
        if (!item.TryGetProperty("supportedGenerationMethods", out var el) || el.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<string>();
        foreach (var m in el.EnumerateArray())
        {
            var s = m.GetString();
            if (!string.IsNullOrWhiteSpace(s))
            {
                list.Add(s);
            }
        }

        return list;
    }
}
