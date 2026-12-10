using System.Net.Http.Headers;
using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;

namespace UltimateStudio.Providers.Adapters;

/// <summary>
/// Adapter cho Cloudflare Workers AI (@cf/black-forest-labs/flux-1-schnell).
/// Free Tier: 10,000 Neurons/ngày. Secret hỗ trợ JSON {"accountId","apiToken"} hoặc token kèm scopeNote là Account ID.
/// </summary>
public sealed class CloudflareFluxAdapter : IImageProviderAdapter
{
    private readonly HttpClient _http;
    private readonly ProviderConfig _config;

    public CloudflareFluxAdapter(HttpClient http, ProviderConfig config)
    {
        _http = http;
        _config = config;
    }

    public string ProviderId => _config.Id;

    public async Task<ProviderHealthResult> CheckAccountAccessAsync(
        ModelCapability model,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        var (accountId, token) = ParseCloudflareAuth(secret, account.ScopeNote);
        if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(token))
        {
            return new ProviderHealthResult(ProviderId, false, "UNCONFIGURED",
                "Cloudflare Workers AI cần Account ID (trong ScopeNote hoặc JSON) và API Token.", ModelRuntimeStatus.Unconfigured);
        }

        var url = $"{_config.BaseUrl.TrimEnd('/')}/accounts/{Uri.EscapeDataString(accountId)}/ai/models/search?search=flux-1-schnell";
        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Get, url);
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await _http.SendAsync(msg, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);

            if (resp.IsSuccessStatusCode)
            {
                return new ProviderHealthResult(ProviderId, true, "AVAILABLE",
                    "Xác thực Cloudflare Workers AI thành công (Free Tier: 10,000 Neurons/ngày).", ModelRuntimeStatus.Available);
            }

            var cat = HttpFailureClassifier.Classify((int)resp.StatusCode, body);
            var st = cat == ErrorCategory.Quota ? ModelRuntimeStatus.QuotaExhausted
                : cat == ErrorCategory.Auth ? ModelRuntimeStatus.Blocked
                : ModelRuntimeStatus.Unavailable;
            return new ProviderHealthResult(ProviderId, false, $"HTTP {(int)resp.StatusCode}", LogRedactor.Redact(HttpProviderHelper.Truncate(body, 220)), st);
        }
        catch (Exception ex)
        {
            return new ProviderHealthResult(ProviderId, false, "UNAVAILABLE", LogRedactor.Redact(ex.Message), ModelRuntimeStatus.Unavailable);
        }
    }

    public async Task<(bool Success, byte[]? ImageBytes, string MimeType, ErrorCategory ErrorCategory, string? ErrorMessage)> GenerateImageAsync(
        ImageGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        var (accountId, token) = ParseCloudflareAuth(secret, account.ScopeNote);
        if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(token))
        {
            return (false, null, "image/jpeg", ErrorCategory.Auth,
                "Thiếu Cloudflare Account ID hoặc API Token. Nhập JSON {\"accountId\":\"...\",\"apiToken\":\"...\"} hoặc điền Account ID vào ScopeNote.");
        }

        var url = $"{_config.BaseUrl.TrimEnd('/')}/accounts/{Uri.EscapeDataString(accountId)}/ai/run/{model.Id}";
        var steps = Math.Clamp(request.Steps, 1, 8);
        var promptText = request.Prompt.Length > 2048 ? request.Prompt[..2048] : request.Prompt;
        // Cloudflare @cf/black-forest-labs/flux-1-schnell only accepts prompt and steps (1-8);
        // width/height/seed are unsupported per official Workers AI schema.
        object payload = model.SupportsSeed && request.Seed is int seed
            ? new { prompt = promptText, steps, seed }
            : new { prompt = promptText, steps };

        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Post, url);
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            msg.Content = HttpProviderHelper.JsonBody(payload);

            using var resp = await _http.SendAsync(msg, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                var cat = HttpFailureClassifier.Classify((int)resp.StatusCode, body);
                return (false, null, "image/jpeg", cat, $"HTTP {(int)resp.StatusCode}: {LogRedactor.Redact(HttpProviderHelper.Truncate(body, 300))}");
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("result", out var resEl) &&
                resEl.TryGetProperty("image", out var imgEl))
            {
                var b64 = imgEl.GetString();
                if (!string.IsNullOrWhiteSpace(b64))
                {
                    var bytes = Convert.FromBase64String(b64);
                    var isPng = bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50;
                    return (true, bytes, isPng ? "image/png" : "image/jpeg", ErrorCategory.None, null);
                }
            }

            return (false, null, "image/jpeg", ErrorCategory.Fatal, "Cloudflare response không có result.image.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, null, "image/jpeg", ErrorCategory.Transient, "Timeout khi gọi Cloudflare FLUX.1 Schnell.");
        }
        catch (Exception ex)
        {
            return (false, null, "image/jpeg", ErrorCategory.Fatal, LogRedactor.Redact(ex.Message));
        }
    }

    public static (string AccountId, string ApiToken) ParseCloudflareAuth(string secret, string scopeNote)
    {
        var trimmed = secret.Trim();
        if (trimmed.StartsWith("{", StringComparison.Ordinal))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                var root = doc.RootElement;
                var id = root.TryGetProperty("accountId", out var a) ? a.GetString() ?? "" : "";
                var tok = root.TryGetProperty("apiToken", out var t) ? t.GetString() ?? "" : "";
                return (id.Trim(), tok.Trim());
            }
            catch
            {
                return (string.Empty, string.Empty);
            }
        }

        return (scopeNote.Trim(), trimmed);
    }
}
