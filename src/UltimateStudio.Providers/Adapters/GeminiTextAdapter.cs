using System.Text.Json;
using System.Text.RegularExpressions;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;

namespace UltimateStudio.Providers.Adapters;

/// <summary>
/// Adapter cho Google AI Studio (Gemini Flash / Flash-Lite / Gemma) — sinh kịch bản, prompt và phân cảnh.
/// Tích hợp retry transient có backoff, trích xuất usageMetadata và phục hồi JSON chịu lỗi.
/// </summary>
public sealed partial class GeminiTextAdapter : ITextGenerationAdapter
{
    private readonly HttpClient _http;
    private readonly ProviderConfig _config;

    public GeminiTextAdapter(HttpClient http, ProviderConfig config)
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
        if (string.IsNullOrWhiteSpace(secret))
        {
            return new ProviderHealthResult(ProviderId, false, "UNCONFIGURED", "Thiếu Google AI Studio API Key.", ModelRuntimeStatus.Unconfigured);
        }

        var url = $"{_config.BaseUrl.TrimEnd('/')}/v1beta/models/{Uri.EscapeDataString(model.Id)}";
        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Get, url);
            msg.Headers.Add("x-goog-api-key", secret.Trim());
            using var resp = await _http.SendAsync(msg, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);

            if (resp.IsSuccessStatusCode)
            {
                return new ProviderHealthResult(ProviderId, true, "AVAILABLE", $"Xác thực thành công model {model.Id} ({model.CostSource}).", ModelRuntimeStatus.Available);
            }

            var cat = HttpFailureClassifier.Classify((int)resp.StatusCode, body);
            var status = cat == ErrorCategory.Quota ? ModelRuntimeStatus.QuotaExhausted
                : cat == ErrorCategory.Auth ? ModelRuntimeStatus.Blocked
                : ModelRuntimeStatus.Unavailable;
            return new ProviderHealthResult(ProviderId, false, $"HTTP {(int)resp.StatusCode}", LogRedactor.Redact(HttpProviderHelper.Truncate(body, 220)), status);
        }
        catch (Exception ex)
        {
            return new ProviderHealthResult(ProviderId, false, "UNAVAILABLE", LogRedactor.Redact(ex.Message), ModelRuntimeStatus.Unavailable);
        }
    }

    public async Task<ScriptGenerationResult> GenerateScriptAsync(
        ScriptGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        var url = $"{_config.BaseUrl.TrimEnd('/')}/v1beta/models/{Uri.EscapeDataString(model.Id)}:generateContent";
        var sceneCount = Math.Clamp(request.TargetSceneCount, 1, 12);
        var instruction = $$"""
            Bạn là AI Director. Hãy tạo kịch bản video ngắn gồm {{sceneCount}} cảnh bằng ngôn ngữ '{{request.Language}}' theo ý tưởng sau:
            Ý tưởng: {{request.Idea}}
            Phong cách: {{request.Style}}

            Trả về JSON hợp lệ theo đúng schema sau (không kèm markdown):
            {
              "scenes": [
                {
                  "sceneIndex": 1,
                  "title": "Tên cảnh ngắn",
                  "visualPrompt": "Mô tả hình ảnh/chuyển động chi tiết bằng tiếng Anh để tạo ảnh/video AI",
                  "cameraMovement": "Góc máy và chuyển động camera (ví dụ: Slow push-in, eye-level tracking)",
                  "actionDescription": "Hành động chính của nhân vật trong cảnh",
                  "negativePrompt": "Những chi tiết cần tránh (ví dụ: blurry, deformed, text watermark)",
                  "audioInstruction": "Âm thanh môi trường / SFX gợi ý",
                  "dialogue": "Lời thoại hoặc lời bình ngắn gọn khớp thời lượng",
                  "speaker": "Người dẫn chuyện hoặc tên nhân vật",
                  "durationSec": 6
                }
              ]
            }
            """;

        object genConfig = model.Id.StartsWith("gemma-", StringComparison.OrdinalIgnoreCase)
            ? new { temperature = 0.7 }
            : new { temperature = 0.7, responseMimeType = "application/json" };

        var payload = new
        {
            contents = new[]
            {
                new { role = "user", parts = new[] { new { text = instruction } } }
            },
            generationConfig = genConfig
        };

        int[] backoffMs = [500, 1500];
        ScriptGenerationResult? lastErrorResult = null;

        for (var attempt = 0; attempt <= backoffMs.Length; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var msg = new HttpRequestMessage(HttpMethod.Post, url);
                msg.Headers.Add("x-goog-api-key", secret.Trim());
                msg.Content = HttpProviderHelper.JsonBody(payload);

                using var resp = await _http.SendAsync(msg, ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                {
                    var cat = HttpFailureClassifier.Classify((int)resp.StatusCode, body);
                    lastErrorResult = new ScriptGenerationResult(false, "", [], cat, $"HTTP {(int)resp.StatusCode}: {LogRedactor.Redact(HttpProviderHelper.Truncate(body, 300))}");

                    // Chỉ retry cho lỗi tạm thời 5xx hoặc 408/network; không retry Auth 401/403 hoặc 404.
                    var shouldRetry = (int)resp.StatusCode is 408 or >= 500;
                    if (!shouldRetry || attempt == backoffMs.Length)
                    {
                        return lastErrorResult;
                    }

                    await Task.Delay(backoffMs[attempt], ct);
                    continue;
                }

                var rawText = ExtractCandidateText(body);
                var (promptToks, outputToks) = ExtractUsageTokens(body);
                var scenes = ParseScenes(request.ProjectId, rawText, request.Idea, sceneCount);
                return new ScriptGenerationResult(true, rawText, scenes, ErrorCategory.None, null, promptToks, outputToks);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                lastErrorResult = new ScriptGenerationResult(false, "", [], ErrorCategory.Transient, $"Timeout khi gọi {model.Id}.");
                if (attempt == backoffMs.Length)
                {
                    return lastErrorResult;
                }

                await Task.Delay(backoffMs[attempt], ct);
            }
            catch (HttpRequestException ex)
            {
                lastErrorResult = new ScriptGenerationResult(false, "", [], ErrorCategory.Transient, LogRedactor.Redact(ex.Message));
                if (attempt == backoffMs.Length)
                {
                    return lastErrorResult;
                }

                await Task.Delay(backoffMs[attempt], ct);
            }
            catch (Exception ex)
            {
                return new ScriptGenerationResult(false, "", [], ErrorCategory.Fatal, LogRedactor.Redact(ex.Message));
            }
        }

        return lastErrorResult ?? new ScriptGenerationResult(false, "", [], ErrorCategory.Fatal, "Không thể tạo kịch bản.");
    }

    private static (int PromptTokens, int OutputTokens) ExtractUsageTokens(string jsonBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonBody);
            if (doc.RootElement.TryGetProperty("usageMetadata", out var usage))
            {
                var p = usage.TryGetProperty("promptTokenCount", out var pEl) ? pEl.GetInt32() : 0;
                var o = usage.TryGetProperty("candidatesTokenCount", out var oEl) ? oEl.GetInt32() : 0;
                return (p, o);
            }
        }
        catch
        {
            // Optional metadata field.
        }

        return (0, 0);
    }

    private static string ExtractCandidateText(string jsonBody)
    {
        using var doc = JsonDocument.Parse(jsonBody);
        if (doc.RootElement.TryGetProperty("candidates", out var cands) && cands.GetArrayLength() > 0)
        {
            var first = cands[0];
            if (first.TryGetProperty("content", out var content) &&
                content.TryGetProperty("parts", out var parts) &&
                parts.GetArrayLength() > 0 &&
                parts[0].TryGetProperty("text", out var textEl))
            {
                return textEl.GetString() ?? string.Empty;
            }
        }

        return jsonBody;
    }

    private static IReadOnlyList<SceneDraft> ParseScenes(string projectId, string rawText, string fallbackIdea, int targetCount)
    {
        var now = DateTimeOffset.UtcNow;
        var clean = CleanJsonEnvelope(rawText);

        try
        {
            using var doc = JsonDocument.Parse(clean);
            if (doc.RootElement.TryGetProperty("scenes", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                var list = new List<SceneDraft>();
                var idx = 1;
                foreach (var item in arr.EnumerateArray())
                {
                    var visualPrompt = item.TryGetProperty("visualPrompt", out var vp) ? vp.GetString()
                        : item.TryGetProperty("videoPrompt", out var vidp) ? vidp.GetString()
                        : item.TryGetProperty("imagePrompt", out var imgp) ? imgp.GetString()
                        : fallbackIdea;
                    list.Add(new SceneDraft(
                        Id: $"scn-{Guid.NewGuid():N}"[..14],
                        ProjectId: projectId,
                        SceneIndex: item.TryGetProperty("sceneIndex", out var si) ? si.GetInt32() : idx,
                        Title: item.TryGetProperty("title", out var t) ? t.GetString() ?? $"Cảnh {idx}" : $"Cảnh {idx}",
                        VisualPrompt: string.IsNullOrWhiteSpace(visualPrompt) ? fallbackIdea : visualPrompt,
                        Dialogue: item.TryGetProperty("dialogue", out var dl) ? dl.GetString() ?? "" : "",
                        Speaker: item.TryGetProperty("speaker", out var sp) ? sp.GetString() ?? "Narrator" : "Narrator",
                        DurationSec: item.TryGetProperty("durationSec", out var dur) ? Math.Clamp(dur.GetInt32(), 2, 15) : 6,
                        StoryboardAssetId: null,
                        VideoJobId: null,
                        AudioAssetId: null,
                        UpdatedAt: now,
                        CameraMovement: item.TryGetProperty("cameraMovement", out var cm) ? cm.GetString() : null,
                        ActionDescription: item.TryGetProperty("actionDescription", out var ad) ? ad.GetString() : null,
                        NegativePrompt: item.TryGetProperty("negativePrompt", out var np) ? np.GetString() : null,
                        AudioInstruction: item.TryGetProperty("audioInstruction", out var ai) ? ai.GetString() : null));
                    idx++;
                }

                if (list.Count > 0)
                {
                    return list;
                }
            }
        }
        catch
        {
            // Fallback: wrap raw text as single scene so user never loses AI output.
        }

        return
        [
            new SceneDraft(
                Id: $"scn-{Guid.NewGuid():N}"[..14],
                ProjectId: projectId,
                SceneIndex: 1,
                Title: "Cảnh 1",
                VisualPrompt: string.IsNullOrWhiteSpace(rawText) ? fallbackIdea : rawText,
                Dialogue: fallbackIdea,
                Speaker: "Narrator",
                DurationSec: Math.Max(4, targetCount * 2),
                StoryboardAssetId: null,
                VideoJobId: null,
                AudioAssetId: null,
                UpdatedAt: now)
        ];
    }

    private static string CleanJsonEnvelope(string rawText)
    {
        var text = (rawText ?? string.Empty).Trim();
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            text = text[start..(end + 1)];
        }

        // Loại bỏ trailing commas trước } hoặc ] theo kỹ thuật phục hồi JSON từ video-ai-tools.
        return TrailingCommaRegex().Replace(text, "$1");
    }

    [GeneratedRegex(@",\s*([\}\]])")]
    private static partial Regex TrailingCommaRegex();
}
