using System.IO;
using System.Net.Http;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;
using UltimateStudio.Providers;
using UltimateStudio.Providers.Adapters;
using UltimateStudio.Storage;

namespace UltimateStudio.Mcp;

/// <summary>
/// Headless application runtime cho UltimateStudio.Mcp.
/// Không khởi tạo WPF hoặc WebView2, dùng chung SQLite WAL, DPAPI, Smart Credit và Orchestrator với Desktop App.
/// </summary>
public sealed class McpStudioRuntime : IDisposable
{
    public string DataRoot { get; }
    public string AssetsRoot { get; }
    public string ExportsRoot { get; }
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
    public IMediaEditorAdapter MediaEditor { get; }
    public IProductionEngine ProductionEngine { get; }
    public IProductionWorkflowOrchestrator WorkflowOrchestrator { get; }

    private McpStudioRuntime(
        string dataRoot,
        string catalogPath,
        HttpClient? httpClient = null,
        IMediaEditorAdapter? mediaEditor = null)
    {
        DataRoot = Path.GetFullPath(dataRoot);
        AssetsRoot = Path.Combine(DataRoot, "assets");
        ExportsRoot = Path.Combine(DataRoot, "exports");
        DbPath = Path.Combine(DataRoot, "data", "studio.db");
        Directory.CreateDirectory(AssetsRoot);
        Directory.CreateDirectory(ExportsRoot);

        HttpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        Logger = new RedactedStudioLogger(Path.Combine(DataRoot, "logs"));
        Repository = new SqliteStudioRepository(DbPath);
        SecretStore = new DpapiSecretStore(Path.Combine(DataRoot, "secrets"));
        ProviderRegistry = Providers.ProviderRegistry.LoadFromFile(catalogPath, HttpClient);
        AccountManager = new AccountManager(Repository, SecretStore, ProviderRegistry);
        CreditManager = new CreditManager(Repository);
        FallbackRouter = new FallbackRouter(ProviderRegistry, AccountManager, CreditManager);
        SmartRouter = new SmartModelRouter(ProviderRegistry, AccountManager, CreditManager, Repository);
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

    public static async Task<McpStudioRuntime> CreateAndInitializeAsync(
        string? customDataRoot = null,
        string? customCatalogPath = null,
        HttpClient? httpClient = null,
        IMediaEditorAdapter? mediaEditor = null,
        CancellationToken ct = default)
    {
        var dataRoot = !string.IsNullOrWhiteSpace(customDataRoot)
            ? customDataRoot
            : Environment.GetEnvironmentVariable("ULTIMATE_STUDIO_DATA_DIR")
              ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UltimateStudio");

        var catalogPath = !string.IsNullOrWhiteSpace(customCatalogPath)
            ? customCatalogPath
            : Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");

        var runtime = new McpStudioRuntime(dataRoot, catalogPath, httpClient, mediaEditor);
        await runtime.Repository.InitializeAsync(ct);
        await runtime.Repository.UpsertCatalogAsync(
            runtime.ProviderRegistry.GetProviders(),
            runtime.ProviderRegistry.GetModels(),
            ct);
        await runtime.WorkflowOrchestrator.EnsureDefaultTemplatesAsync(ct);

        var storedModels = await runtime.Repository.ListStoredModelsAsync(ct);
        foreach (var model in storedModels)
        {
            runtime.ProviderRegistry.UpsertModel(model);
        }

        var customFfmpeg = await runtime.Repository.GetSettingAsync("ffmpeg_custom_path", ct);
        if (!string.IsNullOrWhiteSpace(customFfmpeg))
        {
            runtime.MediaEditor.SetCustomFfmpegPath(customFfmpeg);
        }

        var (ffmpegOk, _) = await runtime.MediaEditor.CheckAvailabilityAsync(ct);
        runtime.ProviderRegistry.UpdateModelStatus(
            "ffmpeg_local",
            "ffmpeg-cli",
            ffmpegOk ? ModelRuntimeStatus.Available : ModelRuntimeStatus.Unavailable);

        return runtime;
    }

    public void Dispose()
    {
        HttpClient.Dispose();
    }
}
