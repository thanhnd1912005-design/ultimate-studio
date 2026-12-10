using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;

namespace UltimateStudio.Providers;

public static class HttpProviderHelper
{
    public static CostEstimate EstimatePerSecond(VideoGenerationRequest request, ModelCapability model, decimal? multiplierOverride = null)
    {
        if (model.CostSource == CostSourceType.FreeQuota)
        {
            return new CostEstimate(0m, model.PricingUnit, EstimateConfidence.Exact, $"Miễn phí trong hạn mức ({model.QuotaScope})", CostSourceType.FreeQuota);
        }

        if (model.EstimatedUnitPrice is null || string.Equals(model.PricingUnit, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
        {
            return new CostEstimate(null, model.PricingUnit, EstimateConfidence.Unknown, "Chưa có bảng giá cố định theo giây trong catalog.", CostSourceType.Unknown);
        }

        var unitPrice = multiplierOverride ?? model.EstimatedUnitPrice.Value;
        var total = Math.Round(unitPrice * Math.Max(1, request.DurationSec), 4);
        return new CostEstimate(
            Amount: total,
            Unit: model.PricingUnit,
            Confidence: EstimateConfidence.Estimated,
            Note: $"Ước tính {request.DurationSec}s × ${unitPrice:F3}/s ({request.Resolution})",
            CostSource: model.CostSource);
    }

    public static async Task<ProviderHealthResult> CheckEndpointReachableAsync(
        HttpClient http,
        string providerId,
        string url,
        CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            var code = (int)resp.StatusCode;
            return new ProviderHealthResult(providerId, true, $"HTTP {code}", $"Endpoint phản hồi ({url}).");
        }
        catch (Exception ex)
        {
            return new ProviderHealthResult(providerId, false, "UNREACHABLE", LogRedactor.Redact(ex.Message));
        }
    }

    public static ProviderSubmissionResult ClassifySubmitFailure(
        int statusCode,
        string body,
        HttpResponseHeaders headers)
    {
        var category = HttpFailureClassifier.Classify(statusCode, body);
        int? retryAfter = null;
        if (headers.RetryAfter?.Delta is TimeSpan delta)
        {
            retryAfter = (int)Math.Ceiling(delta.TotalSeconds);
        }

        return new ProviderSubmissionResult(
            Accepted: false,
            ProviderJobId: null,
            ResultingStatus: category is ErrorCategory.Auth or ErrorCategory.Quota ? JobStatus.Blocked : JobStatus.Failed,
            ErrorCategory: category,
            ErrorMessage: $"HTTP {statusCode}: {LogRedactor.Redact(Truncate(body, 300))}",
            RetryAfterSeconds: retryAfter);
    }

    public static async Task DownloadFileWithHeadersAsync(
        HttpClient http,
        string downloadUrl,
        string targetPath,
        Action<HttpRequestMessage>? configureRequest,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
        configureRequest?.Invoke(req);
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await using var input = await resp.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(targetPath);
        await input.CopyToAsync(output, ct);
    }

    public static StringContent JsonBody(object payload)
        => new(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

    public static string Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLen)
        {
            return value ?? string.Empty;
        }

        return value[..maxLen] + "...";
    }
}
