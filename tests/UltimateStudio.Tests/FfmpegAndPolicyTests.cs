using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using UltimateStudio.App;
using UltimateStudio.Core.Models;
using UltimateStudio.Providers;
using UltimateStudio.Providers.Adapters;
using Xunit;

namespace UltimateStudio.Tests;

public sealed class FfmpegAndPolicyTests : IDisposable
{
    private readonly string _tempRoot;

    public FfmpegAndPolicyTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "UltimateStudioRealFfmpeg_" + Guid.NewGuid().ToString("N")[..8]);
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
    public async Task RealFfmpegAndFfprobeConcatTrimMixAudioBurnSubtitlesAndVerifyOutput()
    {
        var adapter = new FfmpegMediaEditorAdapter();
        var status = await adapter.GetToolStatusAsync();
        Assert.True(status.FfmpegAvailable, status.VersionLine);
        Assert.True(status.FfprobeAvailable, "ffprobe.exe must be detected alongside ffmpeg.exe");
        Assert.Contains("libx264", status.Encoders);
        Assert.Contains("aac", status.Encoders);

        // Generate legitimate synthetic FFmpeg test fixtures (NOT AI video generation).
        var clip1 = Path.Combine(_tempRoot, "synth_clip1.mp4");
        var clip2 = Path.Combine(_tempRoot, "synth_clip2.mp4");
        var voiceWav = Path.Combine(_tempRoot, "synth_voice.wav");
        var bgmWav = Path.Combine(_tempRoot, "synth_bgm.wav");

        await RunFfmpegAsync(status.FfmpegPath!, $"-y -f lavfi -i testsrc=duration=2:size=720x1280:rate=24 -c:v libx264 -pix_fmt yuv420p \"{clip1}\"");
        await RunFfmpegAsync(status.FfmpegPath!, $"-y -f lavfi -i color=c=navy:size=720x1280:duration=2:rate=24 -c:v libx264 -pix_fmt yuv420p \"{clip2}\"");
        await RunFfmpegAsync(status.FfmpegPath!, $"-y -f lavfi -i sine=frequency=440:duration=3.5 -ar 24000 -ac 1 \"{voiceWav}\"");
        await RunFfmpegAsync(status.FfmpegPath!, $"-y -f lavfi -i sine=frequency=220:duration=2.0 -ar 24000 -ac 1 \"{bgmWav}\"");

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(Path.Combine(_tempRoot, "appdata"), catalogPath);

        var (_, vid1) = await rt.ProductionEngine.ImportRealVideoAsync("proj-default", clip1, OriginType.ImportedLocal, "synth 1");
        var (_, vid2) = await rt.ProductionEngine.ImportRealVideoAsync("proj-default", clip2, OriginType.ImportedLocal, "synth 2");

        // Import synthetic WAV fixtures into project asset store directly.
        var voiceAsset = new AssetRecord("ast-voice-1", "proj-default", null, OriginType.ImportedLocal, "voice.wav", voiceWav, "sha", new FileInfo(voiceWav).Length, "audio/wav", "{}", DateTimeOffset.UtcNow);
        var bgmAsset = new AssetRecord("ast-bgm-1", "proj-default", null, OriginType.ImportedLocal, "bgm.wav", bgmWav, "sha", new FileInfo(bgmWav).Length, "audio/wav", "{}", DateTimeOffset.UtcNow);
        await rt.Repository.SaveAssetAsync(voiceAsset);
        await rt.Repository.SaveAssetAsync(bgmAsset);

        var srt = """
            1
            00:00:00,000 --> 00:00:02,500
            Xin chào từ Ultimate Studio
            """;

        var result = await rt.ProductionEngine.RunAutoEditStageAsync(new MediaEditRequest(
            ProjectId: "proj-default",
            VideoAssetIds: [vid1.Id, vid2.Id],
            AudioAssetIds: [voiceAsset.Id],
            OutputFileName: "demo_out.mp4",
            SubtitleSrtContent: srt,
            BgmAudioAssetId: bgmAsset.Id,
            VoiceVolume: 1.0,
            BgmVolume: 0.2,
            TargetWidth: 720,
            TargetHeight: 1280,
            TrimStartSec: 0.5,
            TrimDurationSec: 3.0));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.NotNull(result.OutputAsset);
        Assert.NotNull(result.Probe);
        Assert.True(result.Probe.Success, result.Probe.ErrorMessage);
        Assert.Equal(720, result.Probe.Width);
        Assert.Equal(1280, result.Probe.Height);
        Assert.Equal("h264", result.Probe.VideoCodec);
        Assert.Equal("aac", result.Probe.AudioCodec);
        Assert.InRange(result.Probe.DurationSeconds, 2.5, 3.5);
    }

    [Fact]
    public async Task AuditFixes_DeprecatedFlashLiteDisabled_FluxDropsSeed_VertexEncodesFrames()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        string? capturedFluxBody = null;
        string? capturedVertexBody = null;

        using var http = new HttpClient(new DelegateHttpHandler(async req =>
        {
            var body = req.Content is not null ? await req.Content.ReadAsStringAsync() : "";
            var uri = req.RequestUri!.ToString();
            if (uri.Contains("flux-1-schnell"))
            {
                capturedFluxBody = body;
                var jpg = Convert.ToBase64String(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 });
                return JsonResponse(HttpStatusCode.OK, $"{{\"success\":true,\"result\":{{\"image\":\"{jpg}\"}}}}");
            }

            if (uri.Contains("predictLongRunning"))
            {
                capturedVertexBody = body;
                return JsonResponse(HttpStatusCode.OK, """{"name":"projects/p/locations/us-central1/publishers/google/models/veo-3.1-fast-generate-001/operations/op-1"}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var registry = ProviderRegistry.LoadFromFile(catalogPath, http);
        var retiredLite = registry.FindModel("google_ai_studio_text", "gemini-3.1-flash-lite-preview");
        Assert.NotNull(retiredLite);
        Assert.False(retiredLite.IsEnabled);
        Assert.Equal(ModelRuntimeStatus.Deprecated, retiredLite.RuntimeStatus);

        var fluxModel = registry.FindModel("cloudflare_workers_ai", "@cf/black-forest-labs/flux-1-schnell")!;
        Assert.False(fluxModel.SupportsSeed);

        var fluxAdapter = registry.FindImageAdapter("cloudflare_workers_ai")!;
        var cfAcc = new AccountReference("acc-cf", "cloudflare_workers_ai", "CF", "TOKEN", "dpapi:cf", AccountStatus.Ready, "acct-123", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        await fluxAdapter.GenerateImageAsync(new ImageGenerationRequest("proj-default", "cloudflare_workers_ai", fluxModel.Id, cfAcc.Id, "dog", 4, 42), fluxModel, cfAcc, "tok");
        Assert.NotNull(capturedFluxBody);
        Assert.DoesNotContain("\"seed\"", capturedFluxBody);

        // Verify VertexVeoAdapter encodes image, lastFrame, and referenceImages.
        var img1 = Path.Combine(_tempRoot, "f1.png");
        var img2 = Path.Combine(_tempRoot, "f2.png");
        await File.WriteAllBytesAsync(img1, [0x89, 0x50, 0x4E, 0x47]);
        await File.WriteAllBytesAsync(img2, [0x89, 0x50, 0x4E, 0x47]);

        var veoModel = registry.FindModel("vertex_veo", "veo-3.1-fast-generate-001")!;
        var veoAdapter = registry.FindAdapter("vertex_veo")!;
        var veoAcc = new AccountReference("acc-v", "vertex_veo", "Vertex", "OAUTH", "dpapi:v", AccountStatus.Ready, "gcp-proj", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        await veoAdapter.SubmitAsync(
            new VideoGenerationRequest("proj-default", "vertex_veo", veoModel.Id, veoAcc.Id, "two dogs", img1, 6, "9:16", "720p", true, img2, [img1]),
            veoModel, veoAcc, """{"projectId":"gcp-proj","location":"us-central1","accessToken":"tok"}""", "idem-v1");

        Assert.NotNull(capturedVertexBody);
        Assert.Contains("\"image\"", capturedVertexBody);
        Assert.Contains("\"lastFrame\"", capturedVertexBody);
        Assert.Contains("\"referenceImages\"", capturedVertexBody);
    }

    [Fact]
    public async Task SmartCreditPolicyNeverFallbacksFromFreeToPaidAtZeroBudgetAndHandlesCancelAndErrors()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "policy-data");

        using var http = new HttpClient(new DelegateHttpHandler(req =>
        {
            if (req.RequestUri!.ToString().Contains("404-model"))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.NotFound, """{"error":"model not found"}"""));
            }
            return Task.FromResult(JsonResponse(HttpStatusCode.ServiceUnavailable, """{"error":"temporary overload"}"""));
        }));

        using var rt = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath, http);
        await rt.AccountManager.AddOrUpdateAccountAsync(null, "gemini_omni", "Paid Gemini", "API_KEY", "AIzaSyPaid1", "");
        await rt.AccountManager.AddOrUpdateAccountAsync(null, "minimax_hailuo", "Paid MiniMax", "API_KEY", "mm-paid-1", "");

        // At $0 FREE budget, FallbackRouter MUST NOT suggest PaidApi Video providers; only HANDOFF_IMPORT is allowed!
        var recsAtZero = await rt.FallbackRouter.BuildRecommendationsAsync("proj-default", "gemini_omni", ErrorCategory.Quota, ModelTaskType.VideoGeneration);
        Assert.DoesNotContain(recsAtZero, r => r.ActionCode == "SWITCH_PROVIDER");
        Assert.Contains(recsAtZero, r => r.ActionCode == "HANDOFF_IMPORT");

        // Error classification coverage: 401/403, 404, 429, 503.
        Assert.Equal(ErrorCategory.Auth, rt.FallbackRouter.ClassifyHttpFailure(401, ""));
        Assert.Equal(ErrorCategory.Auth, rt.FallbackRouter.ClassifyHttpFailure(403, ""));
        Assert.Equal(ErrorCategory.Unsupported, rt.FallbackRouter.ClassifyHttpFailure(404, "model not found"));
        Assert.Equal(ErrorCategory.RateLimit, rt.FallbackRouter.ClassifyHttpFailure(429, "rate limit"));
        Assert.Equal(ErrorCategory.Transient, rt.FallbackRouter.ClassifyHttpFailure(503, "unavailable"));

        // Job cancellation releases reserved USD budget cleanly.
        await rt.CreditManager.UpdatePolicyAsync("proj-default", BudgetMode.Economy, 1.00m, false);
        var est = new CostEstimate(0.40m, "USD", EstimateConfidence.Estimated, "cancel test", CostSourceType.PaidApi);
        await rt.Repository.SaveJobAsync(new VideoJob(
            "job-cancel-1", "proj-default", "gemini_omni", "gemini-omni-1.2-flash", null,
            OriginType.ApiGenerated, JobStatus.Running, "idem-cancel-1", "fp-c", "prompt", null, "{}", null, 0.40m, null, "USD",
            ErrorCategory.None, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        await rt.CreditManager.TryReserveAsync("proj-default", "job-cancel-1", est);

        var cancelled = await rt.ProductionEngine.CancelJobAsync("job-cancel-1");
        Assert.Equal(JobStatus.Cancelled, cancelled.Status);
        var summaryAfterCancel = await rt.CreditManager.GetSummaryAsync("proj-default");
        Assert.Equal(0m, summaryAfterCancel.ReservedUsd);
        Assert.Equal(1.00m, summaryAfterCancel.AvailableUsd);
    }

    [Fact]
    public async Task ComedyDemoProjectCreatesConsistentCharactersScenesAndPersistsAcrossRestart()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "demo-data");

        using (var rt1 = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath))
        {
            var ipc = new IpcDispatcher(rt1, new DummyPicker());
            var res = await ipc.DispatchAsync("""{"requestId":"demo1","action":"project.create_comedy_demo","payload":{}}""");
            using var doc = JsonDocument.Parse(res);
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        }

        using var rt2 = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);
        var project = await rt2.Repository.GetProjectAsync("proj-demo-cho-que");
        Assert.NotNull(project);
        Assert.Equal("Ultimate Studio — Vietnamese AI Comedy Demo", project.Name);

        var chars = await rt2.Repository.ListCharactersAsync("proj-demo-cho-que");
        Assert.Equal(2, chars.Count);
        Assert.Contains(chars, c => c.Name == "Cậu Vàng");
        Assert.Contains(chars, c => c.Name == "Mực Lì");

        var scenes = await rt2.Repository.ListScenesAsync("proj-demo-cho-que");
        Assert.Equal(6, scenes.Count);
        Assert.Equal(36, scenes.Sum(s => s.DurationSec));
    }

    private static async Task RunFfmpegAsync(string ffmpegExe, string args)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = ffmpegExe,
            Arguments = args,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        var err = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        Assert.True(proc.ExitCode == 0, $"FFmpeg fixture failed: {err}");
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode code, string json)
        => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class DelegateHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _fn;
        public DelegateHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> fn) => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _fn(request);
    }

    private sealed class DummyPicker : INativeFilePicker
    {
        public string? PickVideoFile() => null;
        public string? PickImageFile() => null;
        public string? PickExecutableFile(string title, string filter) => null;
        public string? PickSaveMp4File(string suggestedName) => null;
        public void OpenExternalHttpsUrl(string url) { }
    }
}
