using System.Diagnostics;
using System.Net;
using System.Text;
using UltimateStudio.App;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Providers.Adapters;
using Xunit;

namespace UltimateStudio.Tests;

public sealed class GeminiFirstArchitectureTests : IDisposable
{
    private readonly string _tempRoot;

    public GeminiFirstArchitectureTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "UltimateStudioGeminiFirst_" + Guid.NewGuid().ToString("N")[..8]);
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
    public async Task SingleGeminiKey_EnablesTextAndTts_TracksCacheAndUsageStats_AndSupportsToggle()
    {
        var calls = 0;
        var scriptJson = """
            {
              "usageMetadata": { "promptTokenCount": 120, "candidatesTokenCount": 85 },
              "candidates": [
                {
                  "content": {
                    "parts": [
                      {
                        "text": "```json\n{\"scenes\":[{\"sceneIndex\":1,\"title\":\"Cảnh 1\",\"visualPrompt\":\"Two dogs chatting\",\"dialogue\":\"Xin chào Mực!\",\"speaker\":\"Cậu Vàng\",\"durationSec\":5,}],}\n```"
                      }
                    ]
                  }
                }
              ]
            }
            """;

        using var http = new HttpClient(new StubHandler(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(scriptJson, Encoding.UTF8, "application/json")
            };
        }));

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath, http);

        // 1 key -> kích hoạt đồng thời google_ai_studio_text + google_ai_studio_tts
        var created = await rt.AccountManager.SaveGeminiUnifiedKeyAsync("Gemini Chính", "AIzaSyUnifiedKey99999");
        Assert.Equal(2, created.Count);
        Assert.Contains(created, a => a.ProviderId == "google_ai_studio_text" && a.Status == AccountStatus.Ready);
        Assert.Contains(created, a => a.ProviderId == "google_ai_studio_tts" && a.Status == AccountStatus.Ready);

        var textAcc = created.First(a => a.ProviderId == "google_ai_studio_text");

        // Call 1: live API + trailing comma JSON recovery + usageMetadata
        var res1 = await rt.ProductionEngine.RunScriptStageAsync(new ScriptGenerationRequest(
            "proj-default", "google_ai_studio_text", "gemini-3.8-flash", textAcc.Id,
            "Chủ đề test cache", "Hài", 1));
        Assert.True(res1.Success, res1.ErrorMessage);
        Assert.False(res1.FromCache);
        Assert.Equal(120, res1.PromptTokens);
        Assert.Equal(85, res1.OutputTokens);
        Assert.Equal(1, calls);

        // Call 2 (cùng tham số): trúng SHA-256 cache -> 0 API call
        var res2 = await rt.ProductionEngine.RunScriptStageAsync(new ScriptGenerationRequest(
            "proj-default", "google_ai_studio_text", "gemini-3.8-flash", textAcc.Id,
            "Chủ đề test cache", "Hài", 1));
        Assert.True(res2.Success);
        Assert.True(res2.FromCache);
        Assert.Equal(1, calls);

        var stats = await rt.Repository.ListUsageStatsAsync();
        Assert.Contains(stats, s => s.ModelId == "gemini-3.8-flash" && s.RequestCount == 1 && s.CacheHitCount == 1 && s.PromptTokens == 120 && s.OutputTokens == 85);

        // Toggle Disable -> Ready
        var disabled = await rt.AccountManager.SetAccountStatusAsync(textAcc.Id, AccountStatus.Disabled);
        Assert.Equal(AccountStatus.Disabled, disabled.Status);
        var enabled = await rt.AccountManager.SetAccountStatusAsync(textAcc.Id, AccountStatus.Ready);
        Assert.Equal(AccountStatus.Ready, enabled.Status);
    }

    [Fact]
    public async Task GeminiTextAdapter_RetriesTransient503_AndFallsBackWithinFreeTierOn429WithoutPaid()
    {
        var seenModels = new List<string>();
        var okJson = """
            {
              "usageMetadata": { "promptTokenCount": 50, "candidatesTokenCount": 40 },
              "candidates": [
                { "content": { "parts": [ { "text": "{\"scenes\":[{\"sceneIndex\":1,\"title\":\"Cảnh OK\",\"visualPrompt\":\"prompt\",\"dialogue\":\"thoại\",\"speaker\":\"Cậu Vàng\",\"durationSec\":6}]}" } ] } }
              ]
            }
            """;

        var callIdx = 0;
        using var http = new HttpClient(new StubHandler(req =>
        {
            callIdx++;
            var path = req.RequestUri!.AbsolutePath;
            seenModels.Add(path);

            // Call 1: 503 transient on gemini-3.8-flash -> adapter retries once -> Call 2: 429 quota -> engine falls back to next FreeQuota model (gemini-3.5-flash-lite)
            if (path.Contains("gemini-3.8-flash", StringComparison.Ordinal))
            {
                var status = callIdx == 1 ? HttpStatusCode.ServiceUnavailable : (HttpStatusCode)429;
                return new HttpResponseMessage(status)
                {
                    Content = new StringContent("{\"error\":{\"message\":\"quota / busy\"}}", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(okJson, Encoding.UTF8, "application/json")
            };
        }));

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath, http);
        var created = await rt.AccountManager.SaveGeminiUnifiedKeyAsync("Gemini Fallback Test", "AIzaSyFallbackTest000");
        var textAcc = created.First(a => a.ProviderId == "google_ai_studio_text");

        var res = await rt.ProductionEngine.RunScriptStageAsync(new ScriptGenerationRequest(
            "proj-default", "google_ai_studio_text", "gemini-3.8-flash", textAcc.Id,
            "Kiểm tra retry và fallback Free Tier", "Hài", 1));

        Assert.True(res.Success, res.ErrorMessage);
        Assert.Equal("Cảnh OK", res.Scenes[0].Title);
        Assert.Contains(seenModels, p => p.Contains("gemini-3.5-flash-lite"));
        Assert.DoesNotContain(seenModels, p => p.Contains("gemini-3.8-pro"));
    }

    [Fact]
    public async Task GeminiFirstPipeline_RunsWithoutCodexOrCloudflare_CreatesMultiVoiceWavAndSidecarSrt()
    {
        var ffmpeg = new FfmpegMediaEditorAdapter();
        var (okFfmpeg, ffMsg) = await ffmpeg.CheckAvailabilityAsync();
        Assert.True(okFfmpeg, $"Cần FFmpeg cho kiểm thử pipeline Gemini-first: {ffMsg}");
        var (exe, _) = ffmpeg.ResolveExecutables();

        var clip = Path.Combine(_tempRoot, "motion_clip.mp4");
        var p = Process.Start(new ProcessStartInfo(exe!, $"-y -f lavfi -i testsrc=size=360x640:rate=24 -t 4 -c:v libx264 -pix_fmt yuv420p \"{clip}\"")
        { UseShellExecute = false, CreateNoWindow = true })!;
        await p.WaitForExitAsync();

        var pcm = new byte[4800]; // 0.1s 24kHz PCM16
        var scriptResp = """
            {
              "usageMetadata": { "promptTokenCount": 90, "candidatesTokenCount": 140 },
              "candidates": [
                {
                  "content": {
                    "parts": [
                      {
                        "text": "{\"scenes\":[{\"sceneIndex\":1,\"title\":\"Mở lời\",\"visualPrompt\":\"Cau Vang at gate\",\"dialogue\":\"Mực ơi mở cổng!\",\"speaker\":\"Cậu Vàng\",\"durationSec\":2},{\"sceneIndex\":2,\"title\":\"Đáp lời\",\"visualPrompt\":\"Muc Li smirks\",\"dialogue\":\"Khoan đã huynh!\",\"speaker\":\"Mực Lì\",\"durationSec\":2}]}"
                      }
                    ]
                  }
                }
              ]
            }
            """;
        var ttsResp = $$"""
            {
              "usageMetadata": { "promptTokenCount": 15, "candidatesTokenCount": 60 },
              "candidates": [
                { "content": { "parts": [ { "inlineData": { "mimeType": "audio/L16;codec=pcm;rate=24000", "data": "{{Convert.ToBase64String(pcm)}}" } } ] } }
              ]
            }
            """;

        var ttsCount = 0;
        using var http = new HttpClient(new StubHandler(req =>
        {
            var body = req.RequestUri!.AbsolutePath.Contains("tts", StringComparison.OrdinalIgnoreCase)
                ? ttsResp
                : scriptResp;
            if (req.RequestUri!.AbsolutePath.Contains("tts", StringComparison.OrdinalIgnoreCase))
            {
                ttsCount++;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }));

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath, http);

        // Chỉ cấu hình 1 Gemini API Key — KHÔNG Cloudflare, KHÔNG Codex/MCP!
        await rt.AccountManager.SaveGeminiUnifiedKeyAsync("Chỉ 1 Key Gemini", "AIzaSyGeminiOnly123");

        var run1 = await rt.WorkflowOrchestrator.StartOrRunAsync(new StartCreatorWorkflowRequest(
            ExistingProjectId: null,
            ProjectName: "Gemini-First 0-Codex 0-Cloudflare",
            TemplateId: "tpl-hai-cho-que",
            ExecutionMode: WorkflowExecutionMode.Auto,
            Idea: "Cậu Vàng sang nhà Mực Lì vay tiền gặp cú twist",
            PrewrittenScript: null,
            AspectRatio: "9:16",
            TargetDurationSec: 12,
            TargetSceneCount: 2,
            VoiceName: "Fenrir",
            ScriptSource: ScriptSourceMode.GeminiApi));

        // Script, Characters, Storyboard (tự bỏ qua Cloudflare tùy chọn), Voice (2 giọng Fenrir + Puck) đều Completed!
        Assert.Equal(WorkflowStageStatus.Completed, run1.Stages.First(s => s.Stage == WorkflowStageKind.Script).Status);
        Assert.Equal(WorkflowStageStatus.Completed, run1.Stages.First(s => s.Stage == WorkflowStageKind.Characters).Status);
        Assert.Equal(WorkflowStageStatus.Completed, run1.Stages.First(s => s.Stage == WorkflowStageKind.Storyboard).Status);
        Assert.Equal(WorkflowStageStatus.Completed, run1.Stages.First(s => s.Stage == WorkflowStageKind.Voice).Status);
        Assert.Equal(2, ttsCount);

        // Nạp 1 clip chuyển động thật -> AutoEditor + Export MP4 + sidecar SRT!
        var (finalRun, _) = await rt.WorkflowOrchestrator.ImportExternalMediaAssetAsync(run1.Id, WorkflowStageKind.Video, clip);
        Assert.Equal(WorkflowStageStatus.Completed, finalRun.Stages.First(s => s.Stage == WorkflowStageKind.AutoEditor).Status);
        Assert.Equal(WorkflowStageStatus.Completed, finalRun.Stages.First(s => s.Stage == WorkflowStageKind.Export).Status);
        Assert.NotNull(finalRun.FinalMp4AssetId);

        var outMp4 = Path.Combine(_tempRoot, "final_gemini_first.mp4");
        await rt.ProductionEngine.ExportAssetAsync(finalRun.FinalMp4AssetId!, outMp4);
        Assert.True(File.Exists(outMp4));
        Assert.True(File.Exists(Path.ChangeExtension(outMp4, ".srt")));
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _fn;
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_fn(request));
    }
}
