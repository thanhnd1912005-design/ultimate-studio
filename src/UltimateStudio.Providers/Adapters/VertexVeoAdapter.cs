using System.Net.Http.Headers;
using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;

namespace UltimateStudio.Providers.Adapters;

/// <summary>
/// Adapter cho Google Cloud Vertex AI Veo 3.1 (secret dạng JSON {"projectId","location","accessToken"} hoặc accessToken kèm scopeNote projectId).
/// </summary>
public sealed class VertexVeoAdapter : IVideoProviderAdapter
{
    private readonly HttpClient _http;
    private readonly ProviderConfig _config;
    private readonly IReadOnlyList<ModelCapability> _models;

    public VertexVeoAdapter(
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
        var price = model.EstimatedUnitPrice ?? 0.40m;
        if (model.Id.Contains("fast", StringComparison.OrdinalIgnoreCase))
        {
            price = request.Resolution switch
            {
                "4K" => 0.30m,
                "1080p" => 0.12m,
                _ => 0.10m
            };
        }
        else if (model.Id.Contains("lite", StringComparison.OrdinalIgnoreCase))
        {
            price = request.Resolution == "1080p" ? 0.08m : 0.05m;
        }
        else if (request.Resolution == "4K")
        {
            price = 0.60m;
        }
        else if (!request.IncludeAudio)
        {
            price = 0.20m;
        }

        return HttpProviderHelper.EstimatePerSecond(request, model, price);
    }

    public Task<ProviderQuotaResult> QuotaAsync(AccountReference account, string? secret, CancellationToken ct = default)
        => Task.FromResult(new ProviderQuotaResult(ProviderId, account.Id, false, "UNKNOWN (Xem quota trong Google Cloud Console / Vertex AI)"));

    public async Task<ProviderSubmissionResult> SubmitAsync(
        VideoGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        var (projectId, location, accessToken) = ParseVertexAuth(secret, account.ScopeNote);
        if (string.IsNullOrWhiteSpace(projectId) || string.IsNullOrWhiteSpace(accessToken))
        {
            return new ProviderSubmissionResult(false, null, JobStatus.Blocked, ErrorCategory.Auth,
                "Vertex AI cần JSON {\"projectId\":\"...\",\"location\":\"us-central1\",\"accessToken\":\"...\"} trong secret tài khoản.");
        }

        var url = $"https://{location}-aiplatform.googleapis.com/v1/projects/{projectId}/locations/{location}/publishers/google/models/{model.Id}:predictLongRunning";
        var instance = new Dictionary<string, object> { ["prompt"] = request.Prompt };

        if (!string.IsNullOrWhiteSpace(request.InputImagePath) && File.Exists(request.InputImagePath))
        {
            instance["image"] = await EncodeInlineImageAsync(request.InputImagePath, ct);
        }

        if (model.SupportsFirstLastFrame && !string.IsNullOrWhiteSpace(request.LastFrameImagePath) && File.Exists(request.LastFrameImagePath))
        {
            instance["lastFrame"] = await EncodeInlineImageAsync(request.LastFrameImagePath, ct);
        }

        if (model.SupportsReferenceToVideo && request.ReferenceImagePaths is { Count: > 0 })
        {
            var refs = new List<object>();
            foreach (var path in request.ReferenceImagePaths.Take(3))
            {
                if (!File.Exists(path)) continue;
                refs.Add(new
                {
                    image = await EncodeInlineImageAsync(path, ct),
                    referenceType = "asset"
                });
            }

            if (refs.Count > 0)
            {
                instance["referenceImages"] = refs;
            }
        }

        var payload = new
        {
            instances = new[] { instance },
            parameters = new
            {
                aspectRatio = request.AspectRatio,
                durationSeconds = request.DurationSec,
                resolution = request.Resolution,
                generateAudio = request.IncludeAudio
            }
        };

        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Post, url);
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            msg.Content = HttpProviderHelper.JsonBody(payload);

            using var resp = await _http.SendAsync(msg, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return HttpProviderHelper.ClassifySubmitFailure((int)resp.StatusCode, body, resp.Headers);
            }

            using var doc = JsonDocument.Parse(body);
            var opName = doc.RootElement.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(opName))
            {
                return new ProviderSubmissionResult(false, null, JobStatus.UnknownSubmission, ErrorCategory.UnknownSubmission, "Không nhận được operation name từ Vertex AI.");
            }

            return new ProviderSubmissionResult(true, opName, JobStatus.Running, ErrorCategory.None, null);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ProviderSubmissionResult(false, null, JobStatus.UnknownSubmission, ErrorCategory.UnknownSubmission, "Timeout sau khi gọi Vertex AI predictLongRunning.");
        }
    }

    public async Task<ProviderJobStatusResult> GetStatusAsync(
        string providerJobId,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        var (projectId, location, accessToken) = ParseVertexAuth(secret, account.ScopeNote);
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return new ProviderJobStatusResult(JobStatus.Blocked, 0, null, null, null, ErrorCategory.Auth, "Thiếu accessToken để đối soát Vertex AI.");
        }

        // providerJobId is full operation resource name: projects/.../locations/.../publishers/google/models/.../operations/...
        var marker = "/operations/";
        var idx = providerJobId.IndexOf(marker, StringComparison.Ordinal);
        if (idx <= 0)
        {
            return new ProviderJobStatusResult(JobStatus.UnknownSubmission, 0, null, null, null, ErrorCategory.UnknownSubmission, "Định dạng operation name Vertex AI không hợp lệ.");
        }

        var modelPath = providerJobId[..idx];
        var url = $"https://{location}-aiplatform.googleapis.com/v1/{modelPath}:fetchPredictOperation";
        using var msg = new HttpRequestMessage(HttpMethod.Post, url);
        msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        msg.Content = HttpProviderHelper.JsonBody(new { operationName = providerJobId });

        using var resp = await _http.SendAsync(msg, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            var cat = HttpFailureClassifier.Classify((int)resp.StatusCode, body);
            return new ProviderJobStatusResult(JobStatus.Failed, 0, null, null, null, cat, LogRedactor.Redact(body));
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var done = root.TryGetProperty("done", out var doneEl) && doneEl.GetBoolean();
        if (!done)
        {
            return new ProviderJobStatusResult(JobStatus.Running, 50, null, null, null, ErrorCategory.None, null);
        }

        if (root.TryGetProperty("error", out var errEl))
        {
            return new ProviderJobStatusResult(JobStatus.Failed, 0, null, null, null, ErrorCategory.Fatal, LogRedactor.Redact(errEl.GetRawText()));
        }

        string? encodedOrUri = null;
        if (root.TryGetProperty("response", out var respEl) &&
            respEl.TryGetProperty("videos", out var vidsEl) &&
            vidsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var v in vidsEl.EnumerateArray())
            {
                if (v.TryGetProperty("bytesBase64Encoded", out var b64))
                {
                    encodedOrUri = "data:video/mp4;base64," + b64.GetString();
                    break;
                }
                if (v.TryGetProperty("gcsUri", out var uri))
                {
                    encodedOrUri = uri.GetString();
                    break;
                }
            }
        }

        return new ProviderJobStatusResult(JobStatus.Completed, 100, encodedOrUri, null, "USD", ErrorCategory.None, null);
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
            throw new InvalidOperationException("Vertex AI không trả về video payload.");
        }

        if (statusResult.DownloadUrl.StartsWith("data:video/mp4;base64,", StringComparison.Ordinal))
        {
            var raw = Convert.FromBase64String(statusResult.DownloadUrl["data:video/mp4;base64,".Length..]);
            await File.WriteAllBytesAsync(targetFilePath, raw, ct);
            return;
        }

        throw new NotSupportedException($"Video được lưu tại GCS ({statusResult.DownloadUrl}); cần download GCS hoặc cấu hình trả bytesBase64Encoded.");
    }

    public Task<bool> CancelAsync(string providerJobId, AccountReference account, string secret, CancellationToken ct = default)
        => Task.FromResult(false);

    private static (string ProjectId, string Location, string AccessToken) ParseVertexAuth(string secret, string scopeNote)
    {
        if (secret.TrimStart().StartsWith("{", StringComparison.Ordinal))
        {
            try
            {
                using var doc = JsonDocument.Parse(secret);
                var root = doc.RootElement;
                var proj = root.TryGetProperty("projectId", out var p) ? p.GetString() ?? "" : "";
                var loc = root.TryGetProperty("location", out var l) ? l.GetString() ?? "us-central1" : "us-central1";
                var tok = root.TryGetProperty("accessToken", out var t) ? t.GetString() ?? "" : "";
                return (proj, loc, tok);
            }
            catch
            {
                return (string.Empty, "us-central1", string.Empty);
            }
        }

        return (scopeNote.Trim(), "us-central1", secret.Trim());
    }

    private static async Task<object> EncodeInlineImageAsync(string path, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(path, ct);
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        var mime = ext == "png" ? "image/png" : "image/jpeg";
        return new
        {
            bytesBase64Encoded = Convert.ToBase64String(bytes),
            mimeType = mime
        };
    }
}
