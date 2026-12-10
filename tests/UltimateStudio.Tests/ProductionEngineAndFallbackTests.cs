using System.Net;
using System.Text;
using UltimateStudio.App;
using UltimateStudio.Core.Models;
using Xunit;

namespace UltimateStudio.Tests;

public sealed class ProductionEngineAndFallbackTests : IDisposable
{
    private readonly string _tempRoot;

    public ProductionEngineAndFallbackTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "UltimateStudioEngine_" + Guid.NewGuid().ToString("N")[..8]);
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
    public async Task FaultInjection_SimulatedApiSuccessCommitsCostAndSavesAsset()
    {
        // Mock/fault-injection HTTP handler (no real paid API call).
        var fakeMp4 = Encoding.ASCII.GetBytes("FAKE_MP4_HEADER_BYTES_FOR_UNIT_TEST_ONLY");
        using var http = new HttpClient(new DelegateHttpHandler(req =>
        {
            var uri = req.RequestUri!.ToString();
            if (req.Method == HttpMethod.Post && uri.Contains("/v1beta/interactions"))
            {
                return JsonResponse(HttpStatusCode.OK, """{"id":"inter-123","status":"in_progress"}""");
            }
            if (req.Method == HttpMethod.Get && uri.Contains("/v1beta/interactions/inter-123"))
            {
                var b64 = Convert.ToBase64String(fakeMp4);
                return JsonResponse(HttpStatusCode.OK, $$"""{"id":"inter-123","status":"completed","outputs":[{"data":"{{b64}}"}]}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath, http);
        var acc = await rt.AccountManager.AddOrUpdateAccountAsync(null, "gemini_omni", "TestKey", "API_KEY", "AIzaSyTest1234", "");
        await rt.CreditManager.UpdatePolicyAsync("proj-default", BudgetMode.Balanced, 2.00m, false);

        var job = await rt.ProductionEngine.SubmitDirectJobAsync(new VideoGenerationRequest(
            "proj-default", "gemini_omni", "gemini-omni-1.2-flash", acc.Id,
            "Chú chó quê chạy trên bờ đê", null, 4, "16:9", "720p", true));

        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Equal(OriginType.ApiGenerated, job.OriginType);
        Assert.NotNull(job.AssetId);

        var summary = await rt.CreditManager.GetSummaryAsync("proj-default");
        Assert.Equal(0m, summary.ReservedUsd);
        Assert.Equal(0.40m, summary.SpentUsd);
    }

    [Fact]
    public async Task FaultInjection_TimeoutMovesToUnknownSubmissionWithoutDuplicateAndAllowsReconcile()
    {
        var submitCount = 0;
        using var http = new HttpClient(new DelegateHttpHandler(req =>
        {
            var uri = req.RequestUri!.ToString();
            if (req.Method == HttpMethod.Post && uri.Contains("/v1/video_generation"))
            {
                submitCount++;
                throw new TaskCanceledException("Simulated timeout after submit");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath, http);
        var acc = await rt.AccountManager.AddOrUpdateAccountAsync(null, "minimax_hailuo", "MM1", "API_KEY", "mm-secret-1", "");
        await rt.CreditManager.UpdatePolicyAsync("proj-default", BudgetMode.Economy, 1.00m, false);

        var job = await rt.ProductionEngine.SubmitDirectJobAsync(new VideoGenerationRequest(
            "proj-default", "minimax_hailuo", "MiniMax-H3-Highspeed", acc.Id,
            "Test timeout", null, 4, "16:9", "768p", true));

        Assert.Equal(1, submitCount);
        Assert.Equal(JobStatus.UnknownSubmission, job.Status);
        Assert.Equal(ErrorCategory.UnknownSubmission, job.ErrorCategory);

        var recs = await rt.FallbackRouter.BuildRecommendationsAsync("proj-default", "minimax_hailuo", ErrorCategory.UnknownSubmission);
        Assert.Contains(recs, r => r.ActionCode == "RECONCILE_JOB");
    }

    [Fact]
    public async Task FaultInjection_PolicyOrAuthErrorNeverRetriesAndBuildsFallbackRecommendations()
    {
        var calls = 0;
        using var http = new HttpClient(new DelegateHttpHandler(_ =>
        {
            calls++;
            return JsonResponse(HttpStatusCode.BadRequest, """{"error":"blocked by safety policy"}""");
        }));

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath, http);
        var geminiAcc = await rt.AccountManager.AddOrUpdateAccountAsync(null, "gemini_omni", "G1", "API_KEY", "AIzaSyTest1", "");
        await rt.AccountManager.AddOrUpdateAccountAsync(null, "minimax_hailuo", "MM1", "API_KEY", "mm-test-1", "");
        await rt.CreditManager.UpdatePolicyAsync("proj-default", BudgetMode.Economy, 2.00m, false);

        var job = await rt.ProductionEngine.SubmitDirectJobAsync(new VideoGenerationRequest(
            "proj-default", "gemini_omni", "gemini-omni-1.2-flash", geminiAcc.Id,
            "Unsafe prompt test", null, 4, "16:9", "720p", true));

        Assert.Equal(1, calls);
        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Equal(ErrorCategory.Policy, job.ErrorCategory);

        // Reservation must be released on failure.
        var summary = await rt.CreditManager.GetSummaryAsync("proj-default");
        Assert.Equal(0m, summary.ReservedUsd);
        Assert.Equal(0m, summary.SpentUsd);

        var recs = await rt.FallbackRouter.BuildRecommendationsAsync("proj-default", "gemini_omni", ErrorCategory.Policy);
        Assert.Contains(recs, r => r.ActionCode == "SWITCH_PROVIDER" && r.TargetProviderId == "minimax_hailuo");
        Assert.Contains(recs, r => r.ActionCode == "HANDOFF_IMPORT");
    }

    [Fact]
    public async Task ImportRealVideoRejectsInvalidFilesAndDistinguishesOriginFromApi()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath);

        var emptyMp4 = Path.Combine(_tempRoot, "empty.mp4");
        await File.WriteAllBytesAsync(emptyMp4, []);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            rt.ProductionEngine.ImportRealVideoAsync("proj-default", emptyMp4, OriginType.ImportedHandoff, "empty"));

        var badExt = Path.Combine(_tempRoot, "notes.txt");
        await File.WriteAllTextAsync(badExt, "not a video");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            rt.ProductionEngine.ImportRealVideoAsync("proj-default", badExt, OriginType.ImportedLocal, "bad"));

        var realSample = Path.Combine(_tempRoot, "sample_flow.mp4");
        await File.WriteAllBytesAsync(realSample, [0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70, 0x6D, 0x70, 0x34, 0x32]);

        var (job, asset) = await rt.ProductionEngine.ImportRealVideoAsync(
            "proj-default", realSample, OriginType.ImportedHandoff, "Flow manual clip");

        Assert.Equal(OriginType.ImportedHandoff, job.OriginType);
        Assert.Equal(OriginType.ImportedHandoff, asset.OriginType);
        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.True(File.Exists(asset.FullPath));

        var exportTarget = Path.Combine(_tempRoot, "exported", "final.mp4");
        var exported = await rt.ProductionEngine.ExportAssetAsync(asset.Id, exportTarget);
        Assert.True(File.Exists(exported));
        Assert.Equal(asset.SizeBytes, new FileInfo(exported).Length);
    }

    [Fact]
    public async Task StartupReconcileHandlesCrashedRunningJobWithoutResubmitting()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using (var rt1 = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath))
        {
            await rt1.Repository.SaveJobAsync(new VideoJob(
                Id: "job-crashed-1",
                ProjectId: "proj-default",
                ProviderId: "gemini_omni",
                ModelId: "gemini-omni-1.2-flash",
                AccountId: null,
                OriginType: OriginType.ApiGenerated,
                Status: JobStatus.Running,
                IdempotencyKey: "idem-crash-1",
                RequestFingerprint: "fp-1",
                Prompt: "Crashed mid-run",
                InputImagePath: null,
                ParamsJson: "{}",
                ProviderJobId: null,
                EstimatedCost: 0.40m,
                ActualCost: null,
                CostUnit: "USD",
                ErrorCategory: ErrorCategory.None,
                ErrorMessage: null,
                AssetId: null,
                CreatedAt: DateTimeOffset.UtcNow,
                UpdatedAt: DateTimeOffset.UtcNow));
        }

        using var rt2 = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath);
        var reconciledJob = await rt2.Repository.GetJobAsync("job-crashed-1");
        Assert.NotNull(reconciledJob);
        Assert.Equal(JobStatus.UnknownSubmission, reconciledJob.Status);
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
}
