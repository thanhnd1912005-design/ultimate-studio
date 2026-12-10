using System.Net;
using System.Text;
using System.Text.Json;
using UltimateStudio.App;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Providers.Adapters;
using Xunit;

namespace UltimateStudio.Tests;

public sealed class AiModelIntegrationTests : IDisposable
{
    private readonly string _tempRoot;

    public AiModelIntegrationTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "UltimateStudioP0Tests_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task SmartCreditManagerAllowsFreeQuotaAtZeroBudgetButBlocksPaidApi()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath);

        var freeEst = new CostEstimate(0m, "USD", EstimateConfidence.Exact, "Gemini Flash-Lite Free", CostSourceType.FreeQuota);
        var paidEst = new CostEstimate(0.40m, "USD", EstimateConfidence.Estimated, "Veo Paid", CostSourceType.PaidApi);

        var (freeOk, freeReason) = await rt.CreditManager.TryReserveAsync("proj-default", "job-free", freeEst);
        var (paidOk, paidReason) = await rt.CreditManager.TryReserveAsync("proj-default", "job-paid", paidEst);

        Assert.True(freeOk, freeReason);
        Assert.False(paidOk);
        Assert.NotNull(paidReason);
    }

    [Fact]
    public async Task ModelCenterPersistsCustomModelsAndStageRoutingAcrossRestart()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "appdata");

        using (var rt1 = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath))
        {
            var ipc = new IpcDispatcher(rt1, new DummyPicker());
            var saveRes = await ipc.DispatchAsync("""
                {
                  "requestId": "m1",
                  "action": "model.save",
                  "payload": {
                    "providerId": "google_ai_studio_text",
                    "id": "gemini-3.1-custom-lite",
                    "displayName": "Custom Flash-Lite",
                    "taskType": "ScriptPrompt",
                    "costSource": "FreeQuota",
                    "pricingUnit": "USD",
                    "estimatedUnitPrice": 0,
                    "isDefaultForTask": true
                  }
                }
                """);
            using var doc = JsonDocument.Parse(saveRes);
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());

            var routeRes = await ipc.DispatchAsync("""
                {
                  "requestId": "r1",
                  "action": "routing.save",
                  "payload": {
                    "taskType": "ScriptPrompt",
                    "primaryProviderId": "google_ai_studio_text",
                    "primaryModelId": "gemini-3.1-custom-lite",
                    "fallbackProviderId": "google_ai_studio_text",
                    "fallbackModelId": "gemini-3.1-flash-lite"
                  }
                }
                """);
            using var rDoc = JsonDocument.Parse(routeRes);
            Assert.True(rDoc.RootElement.GetProperty("ok").GetBoolean());
        }

        using var rt2 = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);
        var customModel = rt2.ProviderRegistry.FindModel("google_ai_studio_text", "gemini-3.1-custom-lite");
        Assert.NotNull(customModel);
        Assert.True(customModel.IsDefaultForTask);

        var routings = await rt2.Repository.ListStageRoutingsAsync();
        Assert.Contains(routings, r => r.TaskType == ModelTaskType.ScriptPrompt && r.PrimaryModelId == "gemini-3.1-custom-lite");
    }

    [Fact]
    public async Task GeminiFlashLiteGeneratesStructuredScenesAtZeroUsdBudget()
    {
        var scriptJson = """
            {
              "candidates": [
                {
                  "content": {
                    "parts": [
                      {
                        "text": "{\"scenes\":[{\"sceneIndex\":1,\"title\":\"Cảnh 1\",\"visualPrompt\":\"Two dogs drinking tea\",\"dialogue\":\"Chào buổi sáng!\",\"speaker\":\"Cậu Vàng\",\"durationSec\":6}]}"
                      }
                    ]
                  }
                }
              ]
            }
            """;

        using var http = new HttpClient(new DelegateHttpHandler(_ => JsonResponse(HttpStatusCode.OK, scriptJson)));
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath, http);
        var acc = await rt.AccountManager.AddOrUpdateAccountAsync(null, "google_ai_studio_text", "AI Studio Free", "API_KEY", "AIzaSyFreeTestKey123", "Free Tier");

        var res = await rt.ProductionEngine.RunScriptStageAsync(new ScriptGenerationRequest(
            "proj-default", "google_ai_studio_text", "gemini-3.1-flash-lite", acc.Id,
            "Hai chú chó quê uống trà", "Hài hước", 1));

        Assert.True(res.Success, res.ErrorMessage);
        Assert.Single(res.Scenes);
        Assert.Equal("Cảnh 1", res.Scenes[0].Title);

        var storedScenes = await rt.Repository.ListScenesAsync("proj-default");
        Assert.Single(storedScenes);
    }

    [Fact]
    public async Task GeminiTtsWrapsPcmIntoValidWavAndRejectsDeprecatedLegacyModel()
    {
        var pcmBytes = new byte[480];
        var ttsResponseJson = $$"""
            {
              "candidates": [
                {
                  "content": {
                    "parts": [
                      {
                        "inlineData": {
                          "mimeType": "audio/L16;codec=pcm;rate=24000",
                          "data": "{{Convert.ToBase64String(pcmBytes)}}"
                        }
                      }
                    ]
                  }
                }
              ]
            }
            """;

        using var http = new HttpClient(new DelegateHttpHandler(_ => JsonResponse(HttpStatusCode.OK, ttsResponseJson)));
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath, http);
        var acc = await rt.AccountManager.AddOrUpdateAccountAsync(null, "google_ai_studio_tts", "AI Studio TTS", "API_KEY", "AIzaSyFreeTtsKey123", "Free Tier");

        // Deprecated legacy preview must be rejected.
        var deprecatedRes = await rt.ProductionEngine.RunVoiceStageAsync(new TtsGenerationRequest(
            "proj-default", "google_ai_studio_tts", "gemini-3.1-flash-tts-preview", acc.Id, "Xin chào", "Kore"));
        Assert.False(deprecatedRes.Success);
        Assert.Equal(ErrorCategory.Unsupported, deprecatedRes.ErrorCategory);

        // Active recommended gemini-3.8-flash-tts succeeds at $0 Free Tier and writes RIFF WAV.
        var okRes = await rt.ProductionEngine.RunVoiceStageAsync(new TtsGenerationRequest(
            "proj-default", "google_ai_studio_tts", "gemini-3.8-flash-tts", acc.Id, "Xin chào Việt Nam", "Kore"));
        Assert.True(okRes.Success, okRes.ErrorMessage);
        Assert.NotNull(okRes.Asset);

        var wavBytes = await File.ReadAllBytesAsync(okRes.Asset.FullPath);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wavBytes, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wavBytes, 8, 4));
    }

    [Fact]
    public async Task CloudflareFluxGeneratesImageAssetAtZeroUsdBudget()
    {
        var fakeJpg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
        var cfJson = $$"""
            {
              "success": true,
              "result": {
                "image": "{{Convert.ToBase64String(fakeJpg)}}"
              }
            }
            """;

        Uri? capturedUri = null;
        using var http = new HttpClient(new DelegateHttpHandler(req =>
        {
            capturedUri = req.RequestUri;
            return JsonResponse(HttpStatusCode.OK, cfJson);
        }));

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath, http);
        var acc = await rt.AccountManager.AddOrUpdateAccountAsync(
            null, "cloudflare_workers_ai", "Cloudflare Free", "API_TOKEN", "cf-token-abc", "cf-account-999");

        var res = await rt.ProductionEngine.RunImageStageAsync(new ImageGenerationRequest(
            "proj-default", "cloudflare_workers_ai", "@cf/black-forest-labs/flux-1-schnell", acc.Id,
            "Vietnamese village dog", 4, 42));

        Assert.True(res.Success, res.ErrorMessage);
        Assert.NotNull(res.Asset);
        Assert.Contains("/accounts/cf-account-999/ai/run/@cf/black-forest-labs/flux-1-schnell", capturedUri!.ToString());
        Assert.True(File.Exists(res.Asset.FullPath));
    }

    [Fact]
    public async Task AutoEditorStageValidatesFfmpegAndCreatesLocalEditedMp4Asset()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var stubEditor = new StubMediaEditor();
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath, null, stubEditor);

        var sampleMp4 = Path.Combine(_tempRoot, "clip1.mp4");
        await File.WriteAllBytesAsync(sampleMp4, [0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70]);
        var (_, vidAsset) = await rt.ProductionEngine.ImportRealVideoAsync("proj-default", sampleMp4, OriginType.ImportedLocal, "clip 1");

        var res = await rt.ProductionEngine.RunAutoEditStageAsync(new MediaEditRequest(
            "proj-default", [vidAsset.Id], [], "merged.mp4", "1\n00:00:00,000 --> 00:00:02,000\nHello"));

        Assert.True(res.Success, res.ErrorMessage);
        Assert.NotNull(res.OutputAsset);
        Assert.Equal(OriginType.LocalEdited, res.OutputAsset.OriginType);
        Assert.True(File.Exists(res.OutputAsset.FullPath));
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode code, string json)
        => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class DelegateHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _fn;
        public DelegateHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_fn(request));
    }

    private sealed class DummyPicker : INativeFilePicker
    {
        public string? PickVideoFile() => null;
        public string? PickImageFile() => null;
        public string? PickExecutableFile(string title, string filter) => null;
        public string? PickSaveMp4File(string suggestedName) => null;
        public void OpenExternalHttpsUrl(string url) { }
    }

    private sealed class StubMediaEditor : IMediaEditorAdapter
    {
        public void SetCustomFfmpegPath(string? ffmpegExePath) { }

        public Task<FfmpegToolStatus> GetToolStatusAsync(CancellationToken ct = default)
            => Task.FromResult(new FfmpegToolStatus(true, true, "ffmpeg", "ffprobe", "ffmpeg version test-stub", ["libx264", "aac"], ""));

        public Task<(bool Available, string VersionOrReason)> CheckAvailabilityAsync(CancellationToken ct = default)
            => Task.FromResult((true, "ffmpeg version test-stub"));

        public Task<MediaProbeResult> ProbeMediaAsync(string filePath, CancellationToken ct = default)
            => Task.FromResult(new MediaProbeResult(true, filePath, 4.0, 720, 1280, "h264", "aac", new FileInfo(filePath).Length));

        public async Task<(bool Success, string CommandSummary, string? ErrorMessage)> RenderVideoAsync(
            IReadOnlyList<string> videoFilePaths,
            IReadOnlyList<string> audioFilePaths,
            string outputFilePath,
            string? subtitleSrtPath = null,
            string? bgmAudioPath = null,
            double voiceVolume = 1.0,
            double bgmVolume = 0.25,
            int? targetWidth = null,
            int? targetHeight = null,
            double? trimStartSec = null,
            double? trimDurationSec = null,
            CancellationToken ct = default)
        {
            await File.WriteAllBytesAsync(outputFilePath, [0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70], ct);
            return (true, "ffmpeg stub render", null);
        }
    }
}
