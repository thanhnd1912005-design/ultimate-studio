using System.Net.Http.Headers;
using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;

namespace UltimateStudio.Providers.Adapters;

/// <summary>
/// Adapter HTTP cấu hình ngoài cho Kling AI Developer API.
/// </summary>
public sealed class KlingVideoAdapter : IVideoProviderAdapter
{
    private readonly HttpClient _http;
    private readonly ProviderConfig _config;
    private readonly IReadOnlyList<ModelCapability> _models;

    public KlingVideoAdapter(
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
        => HttpProviderHelper.EstimatePerSecond(request, model);

    public Task<ProviderQuotaResult> QuotaAsync(AccountReference account, string? secret, CancellationToken ct = default)
        => Task.FromResult(new ProviderQuotaResult(ProviderId, account.Id, false, "UNKNOWN (Xem Resource Pack tại kling.ai/dev)"));

    public async Task<ProviderSubmissionResult> SubmitAsync(
        VideoGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        var url = $"{_config.BaseUrl.TrimEnd('/')}/v1/videos/text2video";
        var payload = new
        {
            model_name = model.Id,
            prompt = request.Prompt,
            duration = request.DurationSec.ToString(),
            aspect_ratio = request.AspectRatio
        };

        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Post, url);
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            msg.Content = HttpProviderHelper.JsonBody(payload);

            using var resp = await _http.SendAsync(msg, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return HttpProviderHelper.ClassifySubmitFailure((int)resp.StatusCode, body, resp.Headers);
            }

            using var doc = JsonDocument.Parse(body);
            string? taskId = null;
            if (doc.RootElement.TryGetProperty("data", out var dataEl) && dataEl.TryGetProperty("task_id", out var idEl))
            {
                taskId = idEl.GetString();
            }

            return string.IsNullOrWhiteSpace(taskId)
                ? new ProviderSubmissionResult(false, null, JobStatus.UnknownSubmission, ErrorCategory.UnknownSubmission, "Không nhận được task_id từ Kling AI.")
                : new ProviderSubmissionResult(true, taskId, JobStatus.Running, ErrorCategory.None, null);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ProviderSubmissionResult(false, null, JobStatus.UnknownSubmission, ErrorCategory.UnknownSubmission, "Timeout sau khi gọi Kling AI.");
        }
    }

    public async Task<ProviderJobStatusResult> GetStatusAsync(
        string providerJobId,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        var url = $"{_config.BaseUrl.TrimEnd('/')}/v1/videos/text2video/{Uri.EscapeDataString(providerJobId)}";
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
        if (!doc.RootElement.TryGetProperty("data", out var dataEl))
        {
            return new ProviderJobStatusResult(JobStatus.Running, 50, null, null, null, ErrorCategory.None, null);
        }

        var status = dataEl.TryGetProperty("task_status", out var sEl) ? sEl.GetString() ?? "" : "";
        if (status.Equals("succeed", StringComparison.OrdinalIgnoreCase))
        {
            string? videoUrl = null;
            if (dataEl.TryGetProperty("task_result", out var resEl) &&
                resEl.TryGetProperty("videos", out var vidsEl) &&
                vidsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var v in vidsEl.EnumerateArray())
                {
                    if (v.TryGetProperty("url", out var urlEl))
                    {
                        videoUrl = urlEl.GetString();
                        break;
                    }
                }
            }

            return new ProviderJobStatusResult(JobStatus.Completed, 100, videoUrl, null, "UNKNOWN", ErrorCategory.None, null);
        }

        if (status.Equals("failed", StringComparison.OrdinalIgnoreCase))
        {
            return new ProviderJobStatusResult(JobStatus.Failed, 0, null, null, null, ErrorCategory.Fatal, LogRedactor.Redact(body));
        }

        return new ProviderJobStatusResult(JobStatus.Running, 50, null, null, null, ErrorCategory.None, null);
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
            throw new InvalidOperationException("Kling response không có URL tải video.");
        }

        return HttpProviderHelper.DownloadFileWithHeadersAsync(_http, statusResult.DownloadUrl, targetFilePath, null, ct);
    }

    public Task<bool> CancelAsync(string providerJobId, AccountReference account, string secret, CancellationToken ct = default)
        => Task.FromResult(false);
}
