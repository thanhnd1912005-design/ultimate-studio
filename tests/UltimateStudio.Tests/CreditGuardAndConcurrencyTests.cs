using System.Net;
using UltimateStudio.App;
using UltimateStudio.Core.Models;
using Xunit;

namespace UltimateStudio.Tests;

public sealed class CreditGuardAndConcurrencyTests : IDisposable
{
    private readonly string _tempRoot;

    public CreditGuardAndConcurrencyTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "UltimateStudioBudget_" + Guid.NewGuid().ToString("N")[..8]);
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
    public async Task ZeroBudgetBlocksDirectApiSubmissionBeforeNetwork()
    {
        var networkCalled = false;
        using var http = new HttpClient(new StubHttpHandler(_ =>
        {
            networkCalled = true;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath, http);
        var acc = await rt.AccountManager.AddOrUpdateAccountAsync(null, "gemini_omni", "Key1", "API_KEY", "AIzaSyFakeKey00001", "");

        var job = await rt.ProductionEngine.SubmitDirectJobAsync(new VideoGenerationRequest(
            "proj-default", "gemini_omni", "gemini-omni-1.2-flash", acc.Id,
            "Hai chú chó quê", null, 4, "16:9", "720p", true));

        Assert.False(networkCalled);
        Assert.Equal(JobStatus.Blocked, job.Status);
        Assert.Equal(ErrorCategory.Quota, job.ErrorCategory);
    }

    [Fact]
    public async Task ParallelBudgetReservationPreventsOverspend()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath);
        await rt.CreditManager.UpdatePolicyAsync("proj-default", BudgetMode.Economy, 0.50m, false);

        var estimate = new CostEstimate(0.40m, "USD", EstimateConfidence.Estimated, "4s clip");
        var t1 = rt.CreditManager.TryReserveAsync("proj-default", "job-a", estimate);
        var t2 = rt.CreditManager.TryReserveAsync("proj-default", "job-b", estimate);
        var results = await Task.WhenAll(t1, t2);

        Assert.Single(results, r => r.Allowed);
        Assert.Single(results, r => !r.Allowed);

        var summary = await rt.CreditManager.GetSummaryAsync("proj-default");
        Assert.Equal(0.40m, summary.ReservedUsd);
        Assert.Equal(0.10m, summary.AvailableUsd);

        await rt.CreditManager.ReleaseReservationAsync("proj-default", "job-a", 0.40m, "TEST_RELEASE");
        var afterRelease = await rt.CreditManager.GetSummaryAsync("proj-default");
        Assert.Equal(0m, afterRelease.ReservedUsd);
        Assert.Equal(0.50m, afterRelease.AvailableUsd);
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_handler(request));
    }
}
