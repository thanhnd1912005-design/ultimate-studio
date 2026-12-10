using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;

namespace UltimateStudio.Providers.Adapters;

/// <summary>
/// Adapter cho Gemini Developer API (gemini-omni-1.2-flash qua /v1beta/interactions).
/// </summary>
public sealed class GeminiOmniAdapter : IVideoProviderAdapter
{
    private readonly HttpClient _http;
    private readonly ProviderConfig _config;
    private readonly IReadOnlyList<ModelCapability> _models;

    public GeminiOmniAdapter(
        HttpClient http,
        ProviderConfig config,
        IReadOnlyList<ModelCapability> models)
    {
        _http = http;
        _config = config;
        _models = models;
    }

    public string ProviderId => _config.Id;

    public ProviderCapabilities Capabilities() => new(
        ProviderId,
        IntegrationMode.DirectApi,
        SupportsDirectSubmission: true,
        SupportsStatusPolling: true,
        SupportsCancellation: false,
        SupportsQuotaQuery: false);

    public Task<ProviderHealthResult> HealthAsync(CancellationToken ct = default)
        => HttpProviderHelper.CheckEndpointReachableAsync(_http, ProviderId, $"{_config.BaseUrl.TrimEnd('/')}/v1beta/models", ct);

    public IReadOnlyList<ModelCapability> ListModels() => _models;

    public CostEstimate Estimate(VideoGenerationRequest request, ModelCapability model)
        => HttpProviderHelper.EstimatePerSecond(request, model);

    public Task<ProviderQuotaResult> QuotaAsync(AccountReference account, string? secret, CancellationToken ct = default)
        => Task.FromResult(new ProviderQuotaResult(ProviderId, account.Id, false, "UNKNOWN (Gemini Developer API không cung cấp endpoint truy vấn số dư trực tiếp)"));

    public async Task<ProviderSubmissionResult> SubmitAsync(
        VideoGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        var baseUrl = _config.BaseUrl.TrimEnd('/');
        var url = $"{baseUrl}/v1beta/interactions";
        var promptText = $"Tạo video {request.DurationSec}s, tỉ lệ {request.AspectRatio}, độ phân giải {request.Resolution}. {request.Prompt}";

        var inputParts = new List<object>
        {
            new { type = "text", text = promptText }
        };

        if (!string.IsNullOrWhiteSpace(request.InputImagePath) && File.Exists(request.InputImagePath))
        {
            inputParts.Add(await BuildInlineImagePartAsync(request.InputImagePath, ct));
        }

        if (model.SupportsFirstLastFrame && !string.IsNullOrWhiteSpace(request.LastFrameImagePath) && File.Exists(request.LastFrameImagePath))
        {
            inputParts.Add(await BuildInlineImagePartAsync(request.LastFrameImagePath, ct));
        }

        if (model.SupportsReferenceToVideo && request.ReferenceImagePaths is { Count: > 0 })
        {
            foreach (var refPath in request.ReferenceImagePaths.Take(3))
            {
                if (!File.Exists(refPath)) continue;
                inputParts.Add(await BuildInlineImagePartAsync(refPath, ct));
            }
        }

        var payload = new
        {
            model = model.Id,
            input = inputParts,
            background = true,
            response_modalities = new[] { "video" }
        };

        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Post, url);
            msg.Headers.Add("x-goog-api-key", secret);
            msg.Headers.Add("X-Client-Request-Id", idempotencyKey);
            msg.Content = HttpProviderHelper.JsonBody(payload);

            using var resp = await _http.SendAsync(msg, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return HttpProviderHelper.ClassifySubmitFailure((int)resp.StatusCode, body, resp.Headers);
            }

            using var doc = JsonDocument.Parse(body);
            var interactionId = doc.RootElement.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(interactionId))
            {
                return new ProviderSubmissionResult(false, null, JobStatus.UnknownSubmission, ErrorCategory.UnknownSubmission, "Không nhận được interaction id từ Gemini Interactions API.");
            }

            return new ProviderSubmissionResult(true, interactionId, JobStatus.Running, ErrorCategory.None, null);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ProviderSubmissionResult(false, null, JobStatus.UnknownSubmission, ErrorCategory.UnknownSubmission, "Timeout sau khi gọi Gemini Interactions API.");
        }
    }

    public async Task<ProviderJobStatusResult> GetStatusAsync(
        string providerJobId,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        var baseUrl = _config.BaseUrl.TrimEnd('/');
        var url = $"{baseUrl}/v1beta/interactions/{Uri.EscapeDataString(providerJobId)}";

        using var msg = new HttpRequestMessage(HttpMethod.Get, url);
        msg.Headers.Add("x-goog-api-key", secret);
        using var resp = await _http.SendAsync(msg, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            var cat = HttpFailureClassifier.Classify((int)resp.StatusCode, body);
            return new ProviderJobStatusResult(JobStatus.Failed, 0, null, null, null, cat, LogRedactor.Redact(body));
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var state = root.TryGetProperty("status", out var statusEl) ? statusEl.GetString() ?? "" : "";

        if (state.Equals("completed", StringComparison.OrdinalIgnoreCase) || state.Equals("SUCCEEDED", StringComparison.OrdinalIgnoreCase))
        {
            string? videoUrl = null;
            if (root.TryGetProperty("outputs", out var outputs) && outputs.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in outputs.EnumerateArray())
                {
                    if (item.TryGetProperty("uri", out var uriProp))
                    {
                        videoUrl = uriProp.GetString();
                        break;
                    }
                    if (item.TryGetProperty("data", out var dataProp) && dataProp.ValueKind == JsonValueKind.String)
                    {
                        videoUrl = "data:video/mp4;base64," + dataProp.GetString();
                        break;
                    }
                }
            }

            return new ProviderJobStatusResult(JobStatus.Completed, 100, videoUrl, null, "USD", ErrorCategory.None, null);
        }

        if (state.Equals("failed", StringComparison.OrdinalIgnoreCase) || state.Equals("cancelled", StringComparison.OrdinalIgnoreCase))
        {
            return new ProviderJobStatusResult(JobStatus.Failed, 0, null, null, null, ErrorCategory.Fatal, LogRedactor.Redact(body));
        }

        return new ProviderJobStatusResult(JobStatus.Running, 50, null, null, null, ErrorCategory.None, null);
    }

    public async Task DownloadResultAsync(
        ProviderJobStatusResult statusResult,
        string targetFilePath,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(statusResult.DownloadUrl))
        {
            throw new InvalidOperationException("Gemini response không có đường dẫn video.");
        }

        if (statusResult.DownloadUrl.StartsWith("data:video/mp4;base64,", StringComparison.Ordinal))
        {
            var raw = Convert.FromBase64String(statusResult.DownloadUrl["data:video/mp4;base64,".Length..]);
            await File.WriteAllBytesAsync(targetFilePath, raw, ct);
            return;
        }

        await HttpProviderHelper.DownloadFileWithHeadersAsync(
            _http,
            statusResult.DownloadUrl,
            targetFilePath,
            req => req.Headers.Add("x-goog-api-key", secret),
            ct);
    }

    public Task<bool> CancelAsync(string providerJobId, AccountReference account, string secret, CancellationToken ct = default)
        => Task.FromResult(false);

    private static async Task<object> BuildInlineImagePartAsync(string path, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(path, ct);
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        var mime = ext == "png" ? "image/png" : "image/jpeg";
        return new
        {
            type = "image",
            data = Convert.ToBase64String(bytes),
            mime_type = mime
        };
    }
}
