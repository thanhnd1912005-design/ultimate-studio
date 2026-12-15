using System.Buffers.Binary;
using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;

namespace UltimateStudio.Providers.Adapters;

/// <summary>
/// Adapter cho Google AI Studio Gemini TTS (gemini-3.8-flash-tts / lite).
/// Chuyển đổi PCM L16 24kHz sang WAV chuẩn để nghe thử & ghép bằng FFmpeg.
/// </summary>
public sealed class GeminiTtsAdapter : ITtsProviderAdapter
{
    private readonly HttpClient _http;
    private readonly ProviderConfig _config;

    public GeminiTtsAdapter(HttpClient http, ProviderConfig config)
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

        if (model.RuntimeStatus == ModelRuntimeStatus.Deprecated)
        {
            return new ProviderHealthResult(ProviderId, false, "DEPRECATED", $"Model '{model.Id}' là preview cũ; dùng 'gemini-3.8-flash-tts'.", ModelRuntimeStatus.Deprecated);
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
                return new ProviderHealthResult(ProviderId, true, "AVAILABLE", $"Model TTS {model.Id} sẵn sàng ({model.CostSource}).", ModelRuntimeStatus.Available);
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

    public async Task<(bool Success, byte[]? WavBytes, ErrorCategory ErrorCategory, string? ErrorMessage)> SynthesizeWavAsync(
        TtsGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        var (ok, wav, cat, msg, _, _) = await SynthesizeWavDetailedAsync(request, model, account, secret, ct);
        return (ok, wav, cat, msg);
    }

    public async Task<(bool Success, byte[]? WavBytes, ErrorCategory ErrorCategory, string? ErrorMessage, int PromptTokens, int OutputTokens)> SynthesizeWavDetailedAsync(
        TtsGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        var url = $"{_config.BaseUrl.TrimEnd('/')}/v1beta/models/{Uri.EscapeDataString(model.Id)}:generateContent";
        var promptText = string.IsNullOrWhiteSpace(request.StyleInstruction)
            ? request.Text
            : $"[{request.StyleInstruction.Trim()}] {request.Text}";

        var payload = new
        {
            contents = new[]
            {
                new { parts = new[] { new { text = promptText } } }
            },
            generationConfig = new
            {
                responseModalities = new[] { "AUDIO" },
                speechConfig = new
                {
                    voiceConfig = new
                    {
                        prebuiltVoiceConfig = new
                        {
                            voiceName = string.IsNullOrWhiteSpace(request.VoiceName) ? "Kore" : request.VoiceName
                        }
                    }
                }
            }
        };

        int[] backoffMs = [500, 1500];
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
                    if ((int)resp.StatusCode is 408 or >= 500 && attempt < backoffMs.Length)
                    {
                        await Task.Delay(backoffMs[attempt], ct);
                        continue;
                    }

                    return (false, null, cat, $"HTTP {(int)resp.StatusCode}: {LogRedactor.Redact(HttpProviderHelper.Truncate(body, 300))}", 0, 0);
                }

                var (rawBytes, mime) = ExtractAudioPart(body);
                if (rawBytes is null || rawBytes.Length == 0)
                {
                    return (false, null, ErrorCategory.Fatal, "Phản hồi Gemini TTS không chứa dữ liệu âm thanh.", 0, 0);
                }

                var (pTok, oTok) = ExtractUsageTokens(body);
                var wavBytes = mime.Contains("wav", StringComparison.OrdinalIgnoreCase)
                    ? rawBytes
                    : WrapPcmAsWav(rawBytes, ParseSampleRate(mime, 24000));

                return (true, wavBytes, ErrorCategory.None, null, pTok, oTok);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                if (attempt < backoffMs.Length)
                {
                    await Task.Delay(backoffMs[attempt], ct);
                    continue;
                }

                return (false, null, ErrorCategory.Transient, "Timeout khi gọi Gemini TTS.", 0, 0);
            }
            catch (HttpRequestException ex)
            {
                if (attempt < backoffMs.Length)
                {
                    await Task.Delay(backoffMs[attempt], ct);
                    continue;
                }

                return (false, null, ErrorCategory.Transient, LogRedactor.Redact(ex.Message), 0, 0);
            }
            catch (Exception ex)
            {
                return (false, null, ErrorCategory.Fatal, LogRedactor.Redact(ex.Message), 0, 0);
            }
        }

        return (false, null, ErrorCategory.Fatal, "Không thể tạo giọng AI.", 0, 0);
    }

    private static (int PromptTokens, int OutputTokens) ExtractUsageTokens(string jsonBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonBody);
            if (doc.RootElement.TryGetProperty("usageMetadata", out var usage))
            {
                return (
                    usage.TryGetProperty("promptTokenCount", out var p) ? p.GetInt32() : 0,
                    usage.TryGetProperty("candidatesTokenCount", out var o) ? o.GetInt32() : 0);
            }
        }
        catch
        {
            // Optional metadata field.
        }

        return (0, 0);
    }

    public static byte[] WrapPcmAsWav(byte[] pcmData, int sampleRate = 24000, short channels = 1, short bitsPerSample = 16)
    {
        var byteRate = sampleRate * channels * (bitsPerSample / 8);
        var blockAlign = (short)(channels * (bitsPerSample / 8));
        var wav = new byte[44 + pcmData.Length];

        "RIFF"u8.CopyTo(wav.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + pcmData.Length);
        "WAVE"u8.CopyTo(wav.AsSpan(8, 4));
        "fmt "u8.CopyTo(wav.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), channels);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), byteRate);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), bitsPerSample);
        "data"u8.CopyTo(wav.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), pcmData.Length);
        pcmData.CopyTo(wav.AsSpan(44));
        return wav;
    }

    private static (byte[]? Data, string Mime) ExtractAudioPart(string jsonBody)
    {
        using var doc = JsonDocument.Parse(jsonBody);
        if (doc.RootElement.TryGetProperty("candidates", out var cands) && cands.GetArrayLength() > 0)
        {
            var first = cands[0];
            if (first.TryGetProperty("content", out var content) &&
                content.TryGetProperty("parts", out var parts))
            {
                foreach (var p in parts.EnumerateArray())
                {
                    if (p.TryGetProperty("inlineData", out var inlineData) &&
                        inlineData.TryGetProperty("data", out var dataEl))
                    {
                        var mime = inlineData.TryGetProperty("mimeType", out var mEl) ? mEl.GetString() ?? "audio/L16;rate=24000" : "audio/L16;rate=24000";
                        var b64 = dataEl.GetString();
                        if (!string.IsNullOrWhiteSpace(b64))
                        {
                            return (Convert.FromBase64String(b64), mime);
                        }
                    }
                }
            }
        }

        return (null, "");
    }

    private static int ParseSampleRate(string mime, int fallback)
    {
        const string marker = "rate=";
        var idx = mime.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return fallback;
        var tail = mime[(idx + marker.Length)..];
        var digits = new string(tail.TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, out var rate) && rate > 0 ? rate : fallback;
    }
}
