using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using UltimateStudio.App;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;
using UltimateStudio.Providers;
using UltimateStudio.Providers.Adapters;
using Xunit;

namespace UltimateStudio.Tests;

public sealed class GoogleEcosystemTests : IDisposable
{
    private readonly string _tempRoot;

    public GoogleEcosystemTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "UltimateStudioGoogleEco_" + Guid.NewGuid().ToString("N")[..8]);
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
    public async Task GoogleDiscovery_SyncsModels_DetectsNewAndDeprecated_PersistsAcrossRestart()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "appdata");
        int callCount = 0;

        var handler = new EcoMockHandler(req =>
        {
            callCount++;
            Assert.Equal(HttpMethod.Get, req.Method);
            Assert.Contains("/v1beta/models", req.RequestUri!.ToString());
            Assert.True(req.Headers.Contains("x-goog-api-key"));
            Assert.DoesNotContain("AIzaSecret", req.RequestUri.ToString());

            var payload = """
                {
                  "models": [
                    {
                      "name": "models/gemini-3.8-flash",
                      "displayName": "Gemini 3.8 Flash",
                      "inputTokenLimit": 1048576,
                      "outputTokenLimit": 65536,
                      "supportedGenerationMethods": ["generateContent", "countTokens"]
                    },
                    {
                      "name": "models/gemini-nano-banana-3",
                      "displayName": "Nano Banana 3",
                      "inputTokenLimit": 65536,
                      "outputTokenLimit": 8192,
                      "supportedGenerationMethods": ["generateContent"]
                    },
                    {
                      "name": "models/gemini-4.0-brand-new",
                      "displayName": "Gemini 4.0 Future Preview",
                      "inputTokenLimit": 2097152,
                      "outputTokenLimit": 65536,
                      "supportedGenerationMethods": ["generateContent"]
                    },
                    {
                      "name": "models/gemini-3.1-flash-lite-preview",
                      "displayName": "Gemini 3.1 Flash-Lite Preview",
                      "description": "Deprecated on May 25, 2026",
                      "supportedGenerationMethods": ["generateContent"]
                    }
                  ]
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        });

        string accId;
        using (var rt1 = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath, new HttpClient(handler)))
        {
            var acc = await rt1.AccountManager.AddOrUpdateAccountAsync(
                null, "google_ai_studio_text", "AI Studio Chính", "API_KEY", "AIzaSecret1234567890",
                "Free Tier", default, GoogleAccessChannel.GoogleAiStudioApi, null);
            accId = acc.Id;

            var ipc = new IpcDispatcher(rt1, new EcoDummyPicker());
            var raw = await ipc.DispatchAsync(JsonSerializer.Serialize(new
            {
                requestId = "disc-1",
                action = "account.discover_google_models",
                payload = new { accountId = acc.Id }
            }));

            using var doc = JsonDocument.Parse(raw);
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            var disc = doc.RootElement.GetProperty("data").GetProperty("discovery");
            Assert.True(disc.GetProperty("success").GetBoolean());
            Assert.Equal(1, disc.GetProperty("newModelsCount").GetInt32());
            Assert.Equal(1, disc.GetProperty("deprecatedCount").GetInt32());
            Assert.Equal(1, callCount); // Only GET /v1beta/models; zero generation probes.
        }

        // Verify persistence after app restart
        using var rt2 = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);
        var savedAcc = await rt2.AccountManager.GetAccountAsync(accId);
        Assert.NotNull(savedAcc);
        Assert.NotNull(savedAcc.LastSyncedAt);
        Assert.Equal(GoogleAccessChannel.GoogleAiStudioApi, savedAcc.ChannelType);

        var storedDisc = await rt2.Repository.ListDiscoveredModelsAsync(accId);
        Assert.Equal(4, storedDisc.Count);
        Assert.Contains(storedDisc, d => d.ModelId == "gemini-3.8-flash" && d.EffectiveStatus == ModelRuntimeStatus.AdapterSupported);
        Assert.Contains(storedDisc, d => d.ModelId == "gemini-nano-banana-3" && !d.IsAdapterSupported && d.EffectiveStatus == ModelRuntimeStatus.Discovered);
        Assert.Contains(storedDisc, d => d.ModelId == "gemini-4.0-brand-new" && !d.IsCatalogMatch && d.EffectiveStatus == ModelRuntimeStatus.Discovered);
        Assert.Contains(storedDisc, d => d.ModelId == "gemini-3.1-flash-lite-preview" && d.IsDeprecated && d.EffectiveStatus == ModelRuntimeStatus.Deprecated);
    }

    [Fact]
    public async Task GoogleDiscovery_InvalidApiKey401_FailsSafelyAndRedactsSecret()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "appdata401");

        var handler = new EcoMockHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("""{"error":{"code":401,"message":"API key AIzaSuperSecretKey999 not valid"}}""", Encoding.UTF8, "application/json")
        });

        using var rt = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath, new HttpClient(handler));
        var acc = await rt.AccountManager.AddOrUpdateAccountAsync(
            null, "google_ai_studio_text", "Key Sai", "API_KEY", "AIzaSuperSecretKey999", "Free Tier");

        var res = await rt.GoogleDiscovery.DiscoverModelsAsync(acc, "AIzaSuperSecretKey999", rt.ProviderRegistry);
        Assert.False(res.Success);
        Assert.Contains("401", res.Message);
        Assert.DoesNotContain("AIzaSuperSecretKey999", res.Message);
    }

    [Fact]
    public async Task ProductionEngine_RejectsUnsupportedAdapterAndDeprecatedModels()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath);
        var acc = await rt.AccountManager.AddOrUpdateAccountAsync(
            null, "google_ai_studio_text", "Key Test", "API_KEY", "AIzaDummy123456", "Free");

        var deprecatedRes = await rt.ProductionEngine.RunScriptStageAsync(new ScriptGenerationRequest(
            "proj-default", "google_ai_studio_text", "gemini-3.1-flash-lite-preview", acc.Id, "test", "comedy", 2));
        Assert.False(deprecatedRes.Success);
        Assert.Equal(ErrorCategory.Unsupported, deprecatedRes.ErrorCategory);

        var unsupportedImg = await rt.ProductionEngine.RunImageStageAsync(new ImageGenerationRequest(
            "proj-default", "google_ai_studio_ecosystem", "gemini-nano-banana-3", acc.Id, "a dog"));
        Assert.False(unsupportedImg.Success);
        Assert.Equal(ErrorCategory.Unsupported, unsupportedImg.ErrorCategory);
    }

    [Fact]
    public async Task SmartRouter_EnforcesFreeModeAtZeroBudget_HandlesQuotaAndEntitlement_NoPaidFallback()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "router");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);

        var acc = await rt.AccountManager.AddOrUpdateAccountAsync(
            null, "google_ai_studio_text", "Google Free Key", "API_KEY", "AIzaRouterTestKey123", "Free Tier");

        // 1. Even if QualityMode is requested while project budget is $0 FREE, router MUST force FreeMode and pick FreeQuota.
        var decFree = await rt.SmartRouter.SelectBestModelAsync("proj-default", ModelTaskType.ScriptPrompt, RoutingMode.QualityMode);
        Assert.True(decFree.Allowed);
        Assert.Equal(RoutingMode.FreeMode, decFree.Mode);
        Assert.Equal(CostSourceType.FreeQuota, decFree.CostSource);
        Assert.Equal("gemini-3.8-flash", decFree.ModelId);

        // 2. If only PaidApi models exist in stage & budget = $0 -> BLOCKED, never escalates Free -> Paid.
        var decVideoPaidBlock = await rt.SmartRouter.SelectBestModelAsync("proj-default", ModelTaskType.VideoGeneration, RoutingMode.BalancedMode);
        // Either picks Google Flow (Handoff, never PaidApi) or blocks paid APIs cleanly.
        Assert.NotEqual(CostSourceType.PaidApi, decVideoPaidBlock.CostSource);

        // 3. Simulate QuotaExhausted on all FreeQuota text models -> must BLOCK instead of choosing PaidApi (gemini-3.8-pro).
        foreach (var m in rt.ProviderRegistry.GetModels("google_ai_studio_text").Where(x => x.CostSource == CostSourceType.FreeQuota))
        {
            rt.ProviderRegistry.UpdateModelStatus(m.ProviderId, m.Id, ModelRuntimeStatus.QuotaExhausted);
        }

        var decNoFree = await rt.SmartRouter.SelectBestModelAsync("proj-default", ModelTaskType.ScriptPrompt, RoutingMode.FreeMode);
        Assert.False(decNoFree.Allowed);
        Assert.Equal(ModelRuntimeStatus.Blocked, decNoFree.Status);
        Assert.DoesNotContain("gemini-3.8-pro", decNoFree.ModelId ?? "");

        // 4. Test entitlement filtering when discovery list says EntitledForUse=false or model absent.
        rt.ProviderRegistry.UpdateModelStatus("google_ai_studio_text", "gemini-3.5-flash-lite", ModelRuntimeStatus.Available);
        await rt.Repository.SaveDiscoveredModelsAsync(acc.Id,
        [
            new DiscoveredModelRecord(acc.Id, "google_ai_studio_text", "gemini-3.5-flash-lite", "Flash-Lite", ["generateContent"], 1000, 1000, true, true, false, false, ModelRuntimeStatus.Blocked, DateTimeOffset.UtcNow)
        ]);
        var decNoEntitle = await rt.SmartRouter.SelectBestModelAsync("proj-default", ModelTaskType.ScriptPrompt, RoutingMode.FreeMode);
        Assert.False(decNoEntitle.Allowed);
    }

    [Fact]
    public async Task SmartCreditEstimator_AndThreeGoogleChannels_WorkIndependentlyWithoutArbitraryConversion()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "credit_est");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);

        // Save 3 distinct Google channels independently
        var a1 = await rt.AccountManager.AddOrUpdateAccountAsync(null, "google_ai_studio_text", "Google AI Studio Key", "API_KEY", "AIzaKeyChannel1111", "Free Tier");
        var a2 = await rt.AccountManager.AddOrUpdateAccountAsync(null, "google_flow_handoff", "Google AI Pro Flow", "WEB_HANDOFF", null, "Pro 1000 Flow credits", default, GoogleAccessChannel.GoogleFlowSubscription, "AI Pro");
        var a3 = await rt.AccountManager.AddOrUpdateAccountAsync(null, "vertex_veo", "GCP Vertex Billing", "GCP_TOKEN", "{\"projectId\":\"p1\",\"accessToken\":\"tok1\"}", "Vertex Billing", default, GoogleAccessChannel.GoogleCloudVertexAi, "p1");

        Assert.Equal(GoogleAccessChannel.GoogleAiStudioApi, a1.ChannelType);
        Assert.Equal(GoogleAccessChannel.GoogleFlowSubscription, a2.ChannelType);
        Assert.Equal(GoogleAccessChannel.GoogleCloudVertexAi, a3.ChannelType);

        // Routing persistence test across BalancedMode -> $5 USD limit -> reload
        await rt.CreditManager.UpdatePolicyAsync("proj-default", BudgetMode.Balanced, 5.00m, false, default, RoutingMode.BalancedMode);
        var reloaded = await rt.CreditManager.GetSummaryAsync("proj-default");
        Assert.Equal(RoutingMode.BalancedMode, reloaded.RoutingMode);
        Assert.Equal(5.00m, reloaded.ApprovedLimitUsd);

        // Reset to FREE $0 and verify estimator warnings + 4 plans
        await rt.CreditManager.UpdatePolicyAsync("proj-default", BudgetMode.Free, 0m, false, default, RoutingMode.FreeMode);
        var est = await rt.CreditManager.EstimateProjectCostAsync(new ProjectCostEstimateRequest("proj-default", 60, 10, 2, true));
        Assert.False(est.HasFreeVideoApiAvailable);
        Assert.Equal(4, est.Options.Count);
        Assert.True(est.Options[0].IsAllowedUnderCurrentBudget);
        Assert.NotNull(est.Options[0].FlowCreditsEstimate);
        Assert.All(est.Options.Skip(1), opt => Assert.False(opt.IsAllowedUnderCurrentBudget));
    }

    [Fact]
    public async Task FlowHandoffBundle_AndPerSceneMp4Import_DetectsRatioMismatchAndSupportsRegen()
    {
        var adapter = new FfmpegMediaEditorAdapter();
        var status = await adapter.GetToolStatusAsync();
        Assert.True(status.FfmpegAvailable && status.FfprobeAvailable, "FFmpeg & FFprobe required for ratio check test");

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "handoff_e2e");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);
        var ipc = new IpcDispatcher(rt, new EcoDummyPicker());

        // Create Comedy Demo (6 scenes in 9:16 + 2 Character Profiles)
        var demoRes = await ipc.DispatchAsync("""{"requestId":"d1","action":"project.create_comedy_demo","payload":{}}""");
        using var demoDoc = JsonDocument.Parse(demoRes);
        Assert.True(demoDoc.RootElement.GetProperty("ok").GetBoolean());

        var bundle = await rt.ProductionEngine.BuildProductionHandoffBundleAsync("proj-demo-cho-que");
        Assert.Contains("Cậu Vàng", bundle.CharacterBible);
        Assert.Contains("Mực Lì", bundle.CharacterBible);
        Assert.Equal(6, bundle.Scenes.Count);
        Assert.All(bundle.Scenes, s => Assert.Equal("MISSING", s.VideoStatus));

        // Import wrong aspect ratio (16:9 landscape) into Scene 1 (9:16 vertical) -> warning MUST trigger
        var wrongClip = Path.Combine(_tempRoot, "landscape_16_9.mp4");
        await RunFfmpegAsync(status.FfmpegPath!, $"-y -f lavfi -i testsrc=duration=2:size=1280x720:rate=24 -c:v libx264 -pix_fmt yuv420p \"{wrongClip}\"");
        var (job1, _, probe1, warn1) = await rt.ProductionEngine.ImportSceneVideoHandoffAsync(
            "proj-demo-cho-que", bundle.Scenes[0].SceneId, wrongClip);
        Assert.NotNull(probe1);
        Assert.Equal(1280, probe1.Width);
        Assert.NotNull(warn1);
        Assert.Contains("Sai tỉ lệ", warn1);
        Assert.Equal(OriginType.ImportedHandoff, job1.OriginType);

        // Replace Scene 1 only with correct 9:16 portrait clip -> warning disappears cleanly
        var rightClip = Path.Combine(_tempRoot, "portrait_9_16.mp4");
        await RunFfmpegAsync(status.FfmpegPath!, $"-y -f lavfi -i testsrc=duration=2:size=720x1280:rate=24 -c:v libx264 -pix_fmt yuv420p \"{rightClip}\"");
        var (job2, _, probe2, warn2) = await rt.ProductionEngine.ImportSceneVideoHandoffAsync(
            "proj-demo-cho-que", bundle.Scenes[0].SceneId, rightClip);
        Assert.NotNull(probe2);
        Assert.Equal(720, probe2.Width);
        Assert.Equal(1280, probe2.Height);
        Assert.Null(warn2);

        var refreshedBundle = await rt.ProductionEngine.BuildProductionHandoffBundleAsync("proj-demo-cho-que");
        Assert.Equal("IMPORTED_READY", refreshedBundle.Scenes[0].VideoStatus);
        Assert.Null(refreshedBundle.Scenes[0].ValidationWarning);
        Assert.Equal("MISSING", refreshedBundle.Scenes[1].VideoStatus);
    }

    private static async Task RunFfmpegAsync(string exePath, string args)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        })!;
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        _ = await outTask;
        var err = await errTask;
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"FFmpeg failed: {err}");
        }
    }

    private sealed class EcoMockHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _fn;
        public EcoMockHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_fn(request));
    }

    private sealed class EcoDummyPicker : INativeFilePicker
    {
        public string? PickVideoFile() => null;
        public string? PickImageFile() => null;
        public string? PickExecutableFile(string title, string filter) => null;
        public string? PickSaveMp4File(string suggestedName) => null;
        public void OpenExternalHttpsUrl(string url) { }
    }
}
