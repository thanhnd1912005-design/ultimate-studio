using System.IO;
using System.Net.Http;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;
using UltimateStudio.Providers;
using UltimateStudio.Storage;

namespace UltimateStudio.App;

public sealed class StudioRuntime : IDisposable
{
    public string DataRoot { get; }
    public string AssetsRoot { get; }
    public string DbPath { get; }
    public HttpClient HttpClient { get; }
    public IStudioLogger Logger { get; }
    public IStudioRepository Repository { get; }
    public ISecretStore SecretStore { get; }
    public IProviderRegistry ProviderRegistry { get; }
    public IAccountManager AccountManager { get; }
    public ICreditManager CreditManager { get; }
    public IFallbackRouter FallbackRouter { get; }
    public IProductionEngine ProductionEngine { get; }

    private StudioRuntime(
        string dataRoot,
        string catalogPath,
        HttpClient? httpClient = null)
    {
        DataRoot = dataRoot;
        AssetsRoot = Path.Combine(dataRoot, "assets");
        DbPath = Path.Combine(dataRoot, "data", "studio.db");
        Directory.CreateDirectory(AssetsRoot);

        HttpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        Logger = new RedactedStudioLogger(Path.Combine(dataRoot, "logs"));
        Repository = new SqliteStudioRepository(DbPath);
        SecretStore = new DpapiSecretStore(Path.Combine(dataRoot, "secrets"));
        ProviderRegistry = Providers.ProviderRegistry.LoadFromFile(catalogPath, HttpClient);
        AccountManager = new AccountManager(Repository, SecretStore, ProviderRegistry);
        CreditManager = new CreditManager(Repository);
        FallbackRouter = new FallbackRouter(ProviderRegistry, AccountManager);
        ProductionEngine = new ProductionEngine(
            Repository,
            ProviderRegistry,
            AccountManager,
            CreditManager,
            FallbackRouter,
            Logger,
            AssetsRoot);
    }

    public static async Task<StudioRuntime> CreateAndInitializeAsync(
        string? customDataRoot = null,
        string? customCatalogPath = null,
        HttpClient? httpClient = null,
        CancellationToken ct = default)
    {
        var dataRoot = customDataRoot
            ?? Environment.GetEnvironmentVariable("ULTIMATE_STUDIO_DATA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UltimateStudio");

        var catalogPath = customCatalogPath
            ?? Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");

        var runtime = new StudioRuntime(dataRoot, catalogPath, httpClient);
        await runtime.Repository.InitializeAsync(ct);
        await runtime.Repository.UpsertCatalogAsync(
            runtime.ProviderRegistry.GetProviders(),
            runtime.ProviderRegistry.GetModels(),
            ct);

        var projects = await runtime.Repository.ListProjectsAsync(ct);
        if (projects.Count == 0)
        {
            var now = DateTimeOffset.UtcNow;
            var defaultProject = new Project(
                Id: "proj-default",
                Name: "Dự án đầu tiên",
                Description: "Không gian làm việc MVP R1 (tạo API hoặc dự phòng Google Flow + Import MP4).",
                DefaultProviderId: null,
                DefaultAccountId: null,
                CreatedAt: now,
                UpdatedAt: now);
            await runtime.Repository.SaveProjectAsync(defaultProject, ct);
            await runtime.CreditManager.GetOrCreatePolicyAsync(defaultProject.Id, ct);
        }

        var reconciled = await runtime.ProductionEngine.ReconcilePendingJobsOnStartupAsync(ct);
        if (reconciled > 0)
        {
            runtime.Logger.Info($"Đã đối soát {reconciled} tác vụ còn dang dở khi khởi động.");
        }

        return runtime;
    }

    public void Dispose()
    {
        HttpClient.Dispose();
    }
}
