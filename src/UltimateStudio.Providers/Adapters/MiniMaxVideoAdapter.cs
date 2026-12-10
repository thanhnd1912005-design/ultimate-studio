using System.Net.Http.Headers;
using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;

namespace UltimateStudio.Providers.Adapters;

/// <summary>
/// Adapter cho MiniMax Hailuo API (POST /v1/video_generation).
/// </summary>
public sealed class MiniMaxVideoAdapter : IVideoProviderAdapter
{
    private readonly HttpClient _http;
    private readonly ProviderConfig _config;
    private readonly IReadOnlyList<ModelCapability> _models;

    public MiniMaxVideoAdapter(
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
        => HttpProviderHelper.CheckEndpointReachableAsync(_http, ProviderId, _config.BaseUrl, ct);

    public IReadOnlyList<ModelCapability> ListModels() => _models;

    public CostEstimate Estimate(VideoGenerationRequest request, ModelCapability model)
    {
        decimal? pricePerSec = model.EstimatedUnitPrice;
        if (string.Equals(model.Id, "MiniMax-H3", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(request.Resolution, "2K", StringComparison.OrdinalIgnoreCase))
        {
            pricePerSec = 0.13m;
        }

        return HttpProviderHelper.EstimatePerSecond(request, model, pricePerSec);
    }

    public Task<ProviderQuotaResult> QuotaAsync(AccountReference account, string? secret, CancellationToken ct = default)
        => Task.FromResult(new ProviderQuotaResult(ProviderId, account.Id, false, "UNKNOWN (Xem số dư Pay-As-You-Go trên platform.minimax.io)"));

    public async Task<ProviderSubmissionResult> SubmitAsync(
        VideoGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        var url = $"{_config.BaseUrl.TrimEnd('/')}/v1/video_generation";
        var contentList = new List<object>
        {
            new { type = "text", text = request.Prompt }
        };

        if (!string.IsNullOrWhiteSpace(request.InputImagePath) && File.Exists(request.InputImagePath))
        {
            var bytes = await File.ReadAllBytesAsync(request.InputImagePath, ct);
            var ext = Path.GetExtension(request.InputImagePath).TrimStart('.').ToLowerInvariant();
            var mime = ext == "png" ? "image/png" : "image/jpeg";
            contentList.Add(new
            {
                type = "image_url",
                role = "first_frame",
                image_url = new { url = $"data:{mime};base64,{Convert.ToBase64String(bytes)}" }
            });
        }

        if (model.SupportsFirstLastFrame && !string.IsNullOrWhiteSpace(request.LastFrameImagePath) && File.Exists(request.LastFrameImagePath))
        {
            var bytes = await File.ReadAllBytesAsync(request.LastFrameImagePath, ct);
            var ext = Path.GetExtension(request.LastFrameImagePath).TrimStart('.').ToLowerInvariant();
            var mime = ext == "png" ? "image/png" : "image/jpeg";
            contentList.Add(new
            {
                type = "image_url",
                role = "last_frame",
                image_url = new { url = $"data:{mime};base64,{Convert.ToBase64String(bytes)}" }
            });
        }

        if (model.SupportsReferenceToVideo && request.ReferenceImagePaths is { Count: > 0 })
        {
            foreach (var refPath in request.ReferenceImagePaths.Take(5))
            {
                if (!File.Exists(refPath)) continue;
                var bytes = await File.ReadAllBytesAsync(refPath, ct);
                var ext = Path.GetExtension(refPath).TrimStart('.').ToLowerInvariant();
                var mime = ext == "png" ? "image/png" : "image/jpeg";
                contentList.Add(new
                {
                    type = "image_url",
                    role = "reference",
                    image_url = new { url = $"data:{mime};base64,{Convert.ToBase64String(bytes)}" }
                });
            }
        }

        var payload = new
        {
            model = model.Id,
            prompt = request.Prompt,
            duration = request.DurationSec,
            resolution = request.Resolution,
            aspect_ratio = request.AspectRatio,
            generate_audio = request.IncludeAudio,
            content = contentList
        };

        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Post, url);
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            msg.Headers.Add("X-Idempotency-Key", idempotencyKey);
            msg.Content = HttpProviderHelper.JsonBody(payload);

            using var resp = await _http.SendAsync(msg, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return HttpProviderHelper.ClassifySubmitFailure((int)resp.StatusCode, body, resp.Headers);
            }

            using var doc = JsonDocument.Parse(body);
            var taskId = doc.RootElement.TryGetProperty("task_id", out var taskProp) ? taskProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(taskId))
            {
                return new ProviderSubmissionResult(false, null, JobStatus.UnknownSubmission, ErrorCategory.UnknownSubmission, "Không nhận được task_id từ MiniMax.");
            }

            return new ProviderSubmissionResult(true, taskId, JobStatus.Running, ErrorCategory.None, null);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ProviderSubmissionResult(false, null, JobStatus.UnknownSubmission, ErrorCategory.UnknownSubmission, "Timeout sau khi gọi MiniMax video_generation.");
        }
    }

    public async Task<ProviderJobStatusResult> GetStatusAsync(
        string providerJobId,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        var baseUrl = _config.BaseUrl.TrimEnd('/');
        var url = $"{baseUrl}/v1/query/video_generation?task_id={Uri.EscapeDataString(providerJobId)}";

        using var msg = new HttpRequestMessage(HttpMethod.Get, url);
        msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        using var resp = await _http.SendAsync(msg, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            var cat = HttpFailureClassifier.Classify((int)resp.StatusCode, body);
            return new ProviderJobStatusResult(JobStatus.Failed, 0, null, null, null, cat, LogRedactor.Redact(body));
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var statusStr = root.TryGetProperty("status", out var statusProp) ? statusProp.GetString() ?? "" : "";

        if (statusStr.Equals("Success", StringComparison.OrdinalIgnoreCase))
        {
            string? downloadUrl = null;
            if (root.TryGetProperty("content", out var contentProp) && contentProp.TryGetProperty("url", out var urlProp))
            {
                downloadUrl = urlProp.GetString();
            }
            else if (root.TryGetProperty("file_id", out var fileIdProp))
            {
                var fileId = fileIdProp.GetString();
                if (!string.IsNullOrWhiteSpace(fileId))
                {
                    downloadUrl = await ResolveMiniMaxFileUrlAsync(baseUrl, fileId, secret, ct);
                }
            }

            return new ProviderJobStatusResult(JobStatus.Completed, 100, downloadUrl, null, "USD", ErrorCategory.None, null);
        }

        if (statusStr.Equals("Fail", StringComparison.OrdinalIgnoreCase))
        {
            return new ProviderJobStatusResult(JobStatus.Failed, 0, null, null, null, ErrorCategory.Fatal, LogRedactor.Redact(body));
        }

        return new ProviderJobStatusResult(JobStatus.Running, 45, null, null, null, ErrorCategory.None, null);
    }

    private async Task<string?> ResolveMiniMaxFileUrlAsync(string baseUrl, string fileId, string secret, CancellationToken ct)
    {
        using var msg = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/v1/files/retrieve?file_id={Uri.EscapeDataString(fileId)}");
        msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        using var resp = await _http.SendAsync(msg, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("file", out var fileEl) && fileEl.TryGetProperty("download_url", out var dlEl))
        {
            return dlEl.GetString();
        }

        return null;
    }

    public Task DownloadResultAsync(
        ProviderJobStatusResult statusResult,
        string targetFilePath,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(statusResult.DownloadUrl))
        {
            throw new InvalidOperationException("Không có download URL từ MiniMax.");
        }

        return HttpProviderHelper.DownloadFileWithHeadersAsync(_http, statusResult.DownloadUrl, targetFilePath, null, ct);
    }

    public Task<bool> CancelAsync(string providerJobId, AccountReference account, string secret, CancellationToken ct = default)
        => Task.FromResult(false);
}
