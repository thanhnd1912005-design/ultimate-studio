using System.Text.RegularExpressions;

namespace UltimateStudio.Core.Services;

public static partial class LogRedactor
{
    [GeneratedRegex(@"AIza[0-9A-Za-z\-_]{10,}", RegexOptions.Compiled)]
    private static partial Regex GoogleApiKeyRegex();

    [GeneratedRegex(@"(?i)(Bearer\s+)[A-Za-z0-9\-._~+/]+=*", RegexOptions.Compiled)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"(?i)((?:api_?key|access_?key|secret|token|password|x-goog-api-key)\s*[=:]\s*[""']?)([^\s""',;]+)", RegexOptions.Compiled)]
    private static partial Regex KeyValueRegex();

    [GeneratedRegex(@"sk-[A-Za-z0-9\-_]{12,}", RegexOptions.Compiled)]
    private static partial Regex PrefixKeyRegex();

    public static string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var result = GoogleApiKeyRegex().Replace(input, "[REDACTED_GOOGLE_KEY]");
        result = PrefixKeyRegex().Replace(result, "[REDACTED_KEY]");
        result = BearerRegex().Replace(result, "$1[REDACTED_TOKEN]");
        result = KeyValueRegex().Replace(result, "$1[REDACTED]");
        return result;
    }
}
