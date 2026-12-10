using UltimateStudio.Core.Models;

namespace UltimateStudio.Core.Services;

public static class HttpFailureClassifier
{
    public static ErrorCategory Classify(int statusCode, string? responseBody)
    {
        var body = responseBody ?? string.Empty;
        return statusCode switch
        {
            401 or 403 => ErrorCategory.Auth,
            402 => ErrorCategory.Quota,
            429 => body.Contains("insufficient", StringComparison.OrdinalIgnoreCase)
                || body.Contains("balance", StringComparison.OrdinalIgnoreCase)
                || body.Contains("billing", StringComparison.OrdinalIgnoreCase)
                ? ErrorCategory.Quota
                : ErrorCategory.RateLimit,
            400 or 422 => body.Contains("safety", StringComparison.OrdinalIgnoreCase)
                || body.Contains("policy", StringComparison.OrdinalIgnoreCase)
                || body.Contains("blocked", StringComparison.OrdinalIgnoreCase)
                ? ErrorCategory.Policy
                : ErrorCategory.InvalidInput,
            404 or 405 or 501 => ErrorCategory.Unsupported,
            408 or 504 => ErrorCategory.UnknownSubmission,
            >= 500 => ErrorCategory.Transient,
            _ => ErrorCategory.Fatal
        };
    }
}
