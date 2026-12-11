using System.IO;
using System.Net.Http;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;
using UltimateStudio.Providers;
using UltimateStudio.Providers.Adapters;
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
    public ISmartModelRouter SmartRouter { get; }
    public IGoogleDiscoveryAdapter GoogleDiscovery { get; }
    public IMediaEditorAdapter MediaEditor { get; }
    public IProductionEngine ProductionEngine { get; }
    public IProductionWorkflowOrchestrator WorkflowOrchestrator { get; }

    private StudioRuntime(
        string dataRoot,
        string catalogPath,
        HttpClient? httpClient = null,
        IMediaEditorAdapter? mediaEditor = null)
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
        FallbackRouter = new FallbackRouter(ProviderRegistry, AccountManager, CreditManager);
        SmartRouter = new SmartModelRouter(ProviderRegistry, AccountManager, CreditManager, Repository);
        GoogleDiscovery = new GoogleAccountDiscoveryService(HttpClient);
        MediaEditor = mediaEditor ?? new FfmpegMediaEditorAdapter();
        ProductionEngine = new ProductionEngine(
            Repository,
            ProviderRegistry,
            AccountManager,
            CreditManager,
            FallbackRouter,
            Logger,
            AssetsRoot,
            MediaEditor);
        WorkflowOrchestrator = new ProductionWorkflowOrchestrator(
            Repository,
            ProductionEngine,
            SmartRouter,
            CreditManager,
            MediaEditor,
            Logger);
    }

    public static async Task<StudioRuntime> CreateAndInitializeAsync(
        string? customDataRoot = null,
        string? customCatalogPath = null,
        HttpClient? httpClient = null,
        IMediaEditorAdapter? mediaEditor = null,
        CancellationToken ct = default)
    {
        var dataRoot = customDataRoot
            ?? Environment.GetEnvironmentVariable("ULTIMATE_STUDIO_DATA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UltimateStudio");

        var catalogPath = customCatalogPath
            ?? Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");

        var runtime = new StudioRuntime(dataRoot, catalogPath, httpClient, mediaEditor);
        await runtime.Repository.InitializeAsync(ct);
        await runtime.Repository.UpsertCatalogAsync(
            runtime.ProviderRegistry.GetProviders(),
            runtime.ProviderRegistry.GetModels(),
            ct);
        await runtime.WorkflowOrchestrator.EnsureDefaultTemplatesAsync(ct);

        // Hydrate user-customized models (added/toggled/defaulted) from SQLite.
        var storedModels = await runtime.Repository.ListStoredModelsAsync(ct);
        foreach (var model in storedModels)
        {
            runtime.ProviderRegistry.UpsertModel(model);
        }

        // Load optional custom FFmpeg path before checking local tool availability.
        var customFfmpeg = await runtime.Repository.GetSettingAsync("ffmpeg_custom_path", ct);
        if (!string.IsNullOrWhiteSpace(customFfmpeg))
        {
            runtime.MediaEditor.SetCustomFfmpegPath(customFfmpeg);
        }

        // Check local FFmpeg/FFprobe availability honestly on startup.
        var (ffmpegOk, _) = await runtime.MediaEditor.CheckAvailabilityAsync(ct);
        runtime.ProviderRegistry.UpdateModelStatus(
            "ffmpeg_local",
            "ffmpeg-cli",
            ffmpegOk ? ModelRuntimeStatus.Available : ModelRuntimeStatus.Unavailable);

        await runtime.RefreshModelAccountStatusesAsync(ct);

        var projects = await runtime.Repository.ListProjectsAsync(ct);
        if (projects.Count == 0)
        {
            var now = DateTimeOffset.UtcNow;
            var defaultProject = new Project(
                Id: "proj-default",
                Name: "Dự án đầu tiên",
                Description: "Không gian làm việc Ultimate Studio (P0 AI Integration).",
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

    public async Task RefreshModelAccountStatusesAsync(CancellationToken ct = default)
    {
        var accounts = await AccountManager.ListAccountsAsync(null, ct);
        foreach (var model in ProviderRegistry.GetModels())
        {
            if (model.RuntimeStatus == ModelRuntimeStatus.Deprecated ||
                model.TaskType == ModelTaskType.LocalEditing)
            {
                continue;
            }

            if (!model.AdapterSupported)
            {
                continue;
            }

            var provider = ProviderRegistry.FindProvider(model.ProviderId);
            if (provider?.IntegrationMode == IntegrationMode.HandoffOnly)
            {
                ProviderRegistry.UpdateModelStatus(model.ProviderId, model.Id, ModelRuntimeStatus.Available);
                continue;
            }

            var hasReady = accounts.Any(a =>
                string.Equals(a.ProviderId, model.ProviderId, StringComparison.OrdinalIgnoreCase) &&
                a.Status == AccountStatus.Ready);

            if (!hasReady)
            {
                ProviderRegistry.UpdateModelStatus(model.ProviderId, model.Id, ModelRuntimeStatus.Unconfigured);
            }
            else if (model.RuntimeStatus == ModelRuntimeStatus.Unconfigured)
            {
                ProviderRegistry.UpdateModelStatus(model.ProviderId, model.Id, ModelRuntimeStatus.NotRunLive);
            }
        }
    }

    public void Dispose()
    {
        (MediaEditor as IDisposable)?.Dispose();
        HttpClient.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }
}
