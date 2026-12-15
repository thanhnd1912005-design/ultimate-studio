using UltimateStudio.Core.Models;

namespace UltimateStudio.Core.Contracts;

public interface IVideoProviderAdapter
{
    string ProviderId { get; }
    ProviderCapabilities Capabilities();
    Task<ProviderHealthResult> HealthAsync(CancellationToken ct = default);
    IReadOnlyList<ModelCapability> ListModels();
    CostEstimate Estimate(VideoGenerationRequest request, ModelCapability model);
    Task<ProviderQuotaResult> QuotaAsync(AccountReference account, string? secret, CancellationToken ct = default);
    Task<ProviderSubmissionResult> SubmitAsync(
        VideoGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        string idempotencyKey,
        CancellationToken ct = default);
    Task<ProviderJobStatusResult> GetStatusAsync(
        string providerJobId,
        AccountReference account,
        string secret,
        CancellationToken ct = default);
    Task DownloadResultAsync(
        ProviderJobStatusResult statusResult,
        string targetFilePath,
        AccountReference account,
        string secret,
        CancellationToken ct = default);
    Task<bool> CancelAsync(
        string providerJobId,
        AccountReference account,
        string secret,
        CancellationToken ct = default);
}

public interface ITextGenerationAdapter
{
    string ProviderId { get; }
    Task<ProviderHealthResult> CheckAccountAccessAsync(ModelCapability model, AccountReference account, string secret, CancellationToken ct = default);
    Task<ScriptGenerationResult> GenerateScriptAsync(
        ScriptGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        CancellationToken ct = default);
}

public interface ITtsProviderAdapter
{
    string ProviderId { get; }
    Task<ProviderHealthResult> CheckAccountAccessAsync(ModelCapability model, AccountReference account, string secret, CancellationToken ct = default);
    Task<(bool Success, byte[]? WavBytes, ErrorCategory ErrorCategory, string? ErrorMessage)> SynthesizeWavAsync(
        TtsGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        CancellationToken ct = default);

    async Task<(bool Success, byte[]? WavBytes, ErrorCategory ErrorCategory, string? ErrorMessage, int PromptTokens, int OutputTokens)> SynthesizeWavDetailedAsync(
        TtsGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        CancellationToken ct = default)
    {
        var (ok, wav, cat, msg) = await SynthesizeWavAsync(request, model, account, secret, ct);
        return (ok, wav, cat, msg, 0, 0);
    }
}

public interface IImageProviderAdapter
{
    string ProviderId { get; }
    Task<ProviderHealthResult> CheckAccountAccessAsync(ModelCapability model, AccountReference account, string secret, CancellationToken ct = default);
    Task<(bool Success, byte[]? ImageBytes, string MimeType, ErrorCategory ErrorCategory, string? ErrorMessage)> GenerateImageAsync(
        ImageGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        CancellationToken ct = default);
}

public sealed record FfmpegToolStatus(
    bool FfmpegAvailable,
    bool FfprobeAvailable,
    string? FfmpegPath,
    string? FfprobePath,
    string VersionLine,
    IReadOnlyList<string> Encoders,
    string InstallGuide);

public interface IMediaEditorAdapter
{
    void SetCustomFfmpegPath(string? ffmpegExePath);
    Task<FfmpegToolStatus> GetToolStatusAsync(CancellationToken ct = default);
    Task<(bool Available, string VersionOrReason)> CheckAvailabilityAsync(CancellationToken ct = default);
    Task<MediaProbeResult> ProbeMediaAsync(string filePath, CancellationToken ct = default);
    Task<(bool Success, string CommandSummary, string? ErrorMessage)> RenderVideoAsync(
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
        CancellationToken ct = default);
}

public interface IProviderRegistry
{
    string CatalogVersion { get; }
    IReadOnlyList<ProviderConfig> GetProviders();
    IReadOnlyList<ModelCapability> GetModels(string? providerId = null, ModelTaskType? taskType = null);
    ProviderConfig? FindProvider(string providerId);
    ModelCapability? FindModel(string providerId, string modelId);
    IVideoProviderAdapter? FindAdapter(string providerId);
    ITextGenerationAdapter? FindTextAdapter(string providerId);
    ITtsProviderAdapter? FindTtsAdapter(string providerId);
    IImageProviderAdapter? FindImageAdapter(string providerId);
    void UpsertModel(ModelCapability model);
    bool RemoveModel(string providerId, string modelId);
    void UpdateModelStatus(string providerId, string modelId, ModelRuntimeStatus status);
}

public interface ISecretStore
{
    Task SaveSecretAsync(string secretRef, string secretValue, CancellationToken ct = default);
    Task<string?> GetSecretAsync(string secretRef, CancellationToken ct = default);
    Task DeleteSecretAsync(string secretRef, CancellationToken ct = default);
    Task<bool> ExistsAsync(string secretRef, CancellationToken ct = default);
}

public interface IAccountManager
{
    Task<IReadOnlyList<AccountReference>> ListAccountsAsync(string? providerId = null, CancellationToken ct = default);
    Task<AccountReference?> GetAccountAsync(string accountId, CancellationToken ct = default);
    Task<AccountReference> AddOrUpdateAccountAsync(
        string? accountId,
        string providerId,
        string label,
        string authType,
        string? rawSecret,
        string scopeNote,
        CancellationToken ct = default,
        GoogleAccessChannel? channelType = null,
        string? externalProjectId = null);
    Task MarkAccountSyncedAsync(string accountId, DateTimeOffset syncedAt, CancellationToken ct = default);
    Task<IReadOnlyList<AccountReference>> SaveGeminiUnifiedKeyAsync(
        string label,
        string apiKey,
        string scopeNote = "Free Tier (Gemini-First: Script + AI Director + TTS)",
        CancellationToken ct = default);
    Task<AccountReference> SetAccountStatusAsync(string accountId, AccountStatus status, string? scopeNote = null, CancellationToken ct = default);
    Task DeleteAccountAsync(string accountId, CancellationToken ct = default);
    Task<string?> ResolveSecretAsync(string accountId, CancellationToken ct = default);
}

public interface IGoogleDiscoveryAdapter
{
    Task<GoogleDiscoveryResult> DiscoverModelsAsync(
        AccountReference account,
        string secret,
        IProviderRegistry registry,
        CancellationToken ct = default);
}

public interface ICreditManager
{
    Task<BudgetPolicy> GetOrCreatePolicyAsync(string projectId, CancellationToken ct = default);
    Task<BudgetPolicy> UpdatePolicyAsync(string projectId, BudgetMode mode, decimal approvedLimitUsd, bool allowUnknownCost, CancellationToken ct = default, RoutingMode? routingMode = null);
    Task<BudgetSummary> GetSummaryAsync(string projectId, CancellationToken ct = default);
    Task<IReadOnlyList<BudgetLedgerEntry>> GetLedgerAsync(string projectId, CancellationToken ct = default);
    Task<ProjectCostEstimateResult> EstimateProjectCostAsync(ProjectCostEstimateRequest request, CancellationToken ct = default);
    Task<(bool Allowed, string? BlockReason)> TryReserveAsync(string projectId, string jobId, CostEstimate estimate, CancellationToken ct = default);
    Task CommitActualCostAsync(string projectId, string jobId, decimal reservedAmount, decimal? actualAmount, string unit, CancellationToken ct = default);
    Task ReleaseReservationAsync(string projectId, string jobId, decimal reservedAmount, string reason, CancellationToken ct = default);
    Task RecordFreeUsageAsync(string projectId, string? jobId, string unit, decimal amount, string note, CancellationToken ct = default);
}

public interface ISmartModelRouter
{
    Task<ModelRoutingDecision> SelectBestModelAsync(
        string projectId,
        ModelTaskType taskType,
        RoutingMode? overrideMode = null,
        bool requireVietnamese = true,
        ErrorCategory? previousError = null,
        string? failedProviderId = null,
        CancellationToken ct = default);
}

public interface IFallbackRouter
{
    ErrorCategory ClassifyHttpFailure(int statusCode, string? responseBody);
    (bool ShouldRetry, TimeSpan Delay) ShouldRetrySameAccount(ErrorCategory category, int attemptNumber, int? retryAfterSeconds);
    Task<IReadOnlyList<FallbackRecommendation>> BuildRecommendationsAsync(
        string projectId,
        string failedProviderId,
        ErrorCategory errorCategory,
        ModelTaskType taskType = ModelTaskType.VideoGeneration,
        CancellationToken ct = default);
}

public interface IProductionEngine
{
    Task<VideoJob> SubmitDirectJobAsync(VideoGenerationRequest request, CancellationToken ct = default);
    Task<VideoJob> ReconcileJobAsync(string jobId, CancellationToken ct = default);
    Task<int> ReconcilePendingJobsOnStartupAsync(CancellationToken ct = default);
    Task<VideoJob> CancelJobAsync(string jobId, CancellationToken ct = default);
    HandoffPackage PrepareHandoffPackage(string providerId, string prompt, string aspectRatio, int durationSec, string resolution);
    Task<(VideoJob Job, AssetRecord Asset)> ImportRealVideoAsync(
        string projectId,
        string sourceFilePath,
        OriginType originType,
        string promptNote,
        string? providerId = null,
        CancellationToken ct = default);
    Task<string> ExportAssetAsync(string assetId, string destinationPath, CancellationToken ct = default);

    Task<ScriptGenerationResult> RunScriptStageAsync(ScriptGenerationRequest request, CancellationToken ct = default);
    Task<ImageGenerationResult> RunImageStageAsync(ImageGenerationRequest request, CancellationToken ct = default);
    Task<TtsGenerationResult> RunVoiceStageAsync(TtsGenerationRequest request, CancellationToken ct = default);
    Task<MediaEditResult> RunAutoEditStageAsync(MediaEditRequest request, CancellationToken ct = default);
    Task<ProductionHandoffBundle> BuildProductionHandoffBundleAsync(string projectId, string providerId = "google_flow_handoff", CancellationToken ct = default);
    Task<(VideoJob Job, AssetRecord Asset, MediaProbeResult? Probe, string? Warning)> ImportSceneVideoHandoffAsync(
        string projectId,
        string sceneId,
        string sourceFilePath,
        OriginType originType = OriginType.ImportedHandoff,
        string providerId = "google_flow_handoff",
        CancellationToken ct = default);
    Task<AssetRecord> ImportRealImageAsync(string projectId, string sourceFilePath, string note = "", CancellationToken ct = default);
    Task<AssetRecord> ImportRealAudioAsync(string projectId, string sourceFilePath, string note = "", CancellationToken ct = default);
}

public interface IProductionWorkflowOrchestrator
{
    Task EnsureDefaultTemplatesAsync(CancellationToken ct = default);
    Task<ProductionTemplate> DuplicateTemplateAsync(string sourceTemplateId, string newName, CancellationToken ct = default);
    Task<Project> CreateProjectFromTemplateAsync(
        string templateId,
        string projectName,
        int? customDurationSec = null,
        string? customAspectRatio = null,
        CancellationToken ct = default);
    Task<ProductionWorkflowRun> StartOrRunAsync(StartCreatorWorkflowRequest request, CancellationToken ct = default);
    Task<ProductionWorkflowRun> ResumeRunAsync(string runId, bool approveWaitingStage = true, CancellationToken ct = default);
    Task<ProductionWorkflowRun> RetryStageAsync(string runId, WorkflowStageKind stage, CancellationToken ct = default);
    Task<ProductionWorkflowRun> CancelRunAsync(string runId, CancellationToken ct = default);
    Task<ProductionWorkflowRun> ImportExternalScriptAsync(string runId, string rawScriptOrJson, CancellationToken ct = default);
    Task<ProductionWorkflowRun> SetScriptSourceAsync(string runId, ScriptSourceMode sourceMode, CancellationToken ct = default);
    Task<ProductionPlanSaveResult> SaveStructuredProductionPlanAsync(SaveProductionPlanRequest request, CancellationToken ct = default);
    Task<(ProductionWorkflowRun Run, AssetRecord Asset)> ImportExternalMediaAssetAsync(
        string runId,
        WorkflowStageKind targetStage,
        string filePath,
        string? targetSceneId = null,
        CancellationToken ct = default);
}

public interface IStudioRepository
{
    Task InitializeAsync(CancellationToken ct = default);
    Task<IReadOnlyList<Project>> ListProjectsAsync(CancellationToken ct = default);
    Task<Project?> GetProjectAsync(string projectId, CancellationToken ct = default);
    Task SaveProjectAsync(Project project, CancellationToken ct = default);
    Task UpsertCatalogAsync(IReadOnlyList<ProviderConfig> providers, IReadOnlyList<ModelCapability> models, CancellationToken ct = default);
    Task<IReadOnlyList<ModelCapability>> ListStoredModelsAsync(CancellationToken ct = default);
    Task SaveModelCapabilityAsync(ModelCapability model, CancellationToken ct = default);
    Task DeleteModelCapabilityAsync(string providerId, string modelId, CancellationToken ct = default);

    Task<IReadOnlyList<StageRoutingConfig>> ListStageRoutingsAsync(CancellationToken ct = default);
    Task SaveStageRoutingAsync(StageRoutingConfig routing, CancellationToken ct = default);

    Task<IReadOnlyList<SceneDraft>> ListScenesAsync(string projectId, CancellationToken ct = default);
    Task SaveScenesAsync(string projectId, IReadOnlyList<SceneDraft> scenes, CancellationToken ct = default);

    Task<IReadOnlyList<CharacterProfile>> ListCharactersAsync(string projectId, CancellationToken ct = default);
    Task SaveCharacterAsync(CharacterProfile character, CancellationToken ct = default);
    Task DeleteCharacterAsync(string characterId, CancellationToken ct = default);

    Task<string?> GetSettingAsync(string key, CancellationToken ct = default);
    Task SetSettingAsync(string key, string? value, CancellationToken ct = default);

    Task<IReadOnlyList<AccountReference>> ListAccountsAsync(string? providerId = null, CancellationToken ct = default);
    Task<AccountReference?> GetAccountAsync(string accountId, CancellationToken ct = default);
    Task SaveAccountAsync(AccountReference account, CancellationToken ct = default);
    Task DeleteAccountAsync(string accountId, CancellationToken ct = default);

    Task<BudgetPolicy?> GetBudgetPolicyAsync(string projectId, CancellationToken ct = default);
    Task SaveBudgetPolicyAsync(BudgetPolicy policy, CancellationToken ct = default);
    Task<IReadOnlyList<BudgetLedgerEntry>> ListLedgerAsync(string projectId, CancellationToken ct = default);
    Task<(bool Success, string? Reason)> TryReserveBudgetAtomicAsync(BudgetPolicy policy, BudgetLedgerEntry reserveEntry, CancellationToken ct = default);
    Task AppendLedgerEntryAsync(BudgetLedgerEntry entry, CancellationToken ct = default);

    Task<IReadOnlyList<VideoJob>> ListJobsAsync(string projectId, CancellationToken ct = default);
    Task<IReadOnlyList<VideoJob>> ListPendingJobsAsync(CancellationToken ct = default);
    Task<VideoJob?> GetJobAsync(string jobId, CancellationToken ct = default);
    Task SaveJobAsync(VideoJob job, CancellationToken ct = default);

    Task<IReadOnlyList<AssetRecord>> ListAssetsAsync(string projectId, CancellationToken ct = default);
    Task<AssetRecord?> GetAssetAsync(string assetId, CancellationToken ct = default);
    Task SaveAssetAsync(AssetRecord asset, CancellationToken ct = default);

    Task SaveCheckpointAsync(CheckpointRecord checkpoint, CancellationToken ct = default);
    Task SaveDiscoveredModelsAsync(string accountId, IReadOnlyList<DiscoveredModelRecord> models, CancellationToken ct = default);
    Task<IReadOnlyList<DiscoveredModelRecord>> ListDiscoveredModelsAsync(string? accountId = null, CancellationToken ct = default);

    Task<IReadOnlyList<ProductionTemplate>> ListTemplatesAsync(CancellationToken ct = default);
    Task<ProductionTemplate?> GetTemplateAsync(string templateId, CancellationToken ct = default);
    Task SaveTemplateAsync(ProductionTemplate template, CancellationToken ct = default);
    Task DeleteTemplateAsync(string templateId, CancellationToken ct = default);

    Task<ProductionWorkflowRun?> GetLatestWorkflowRunAsync(string projectId, CancellationToken ct = default);
    Task<ProductionWorkflowRun?> GetWorkflowRunAsync(string runId, CancellationToken ct = default);
    Task SaveWorkflowRunAsync(ProductionWorkflowRun run, CancellationToken ct = default);

    Task<AiCacheEntry?> GetAiCacheAsync(string cacheKey, CancellationToken ct = default);
    Task SaveAiCacheAsync(AiCacheEntry entry, CancellationToken ct = default);
    Task IncrementUsageStatAsync(
        string providerId,
        string modelId,
        string accountId,
        int requestCount,
        int cacheHitCount,
        int failureCount,
        long promptTokens,
        long outputTokens,
        CancellationToken ct = default);
    Task<IReadOnlyList<ProviderUsageStat>> ListUsageStatsAsync(string? usageDateUtc = null, CancellationToken ct = default);
}

public interface IStudioLogger
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? ex = null);
    IReadOnlyList<string> GetRecentLines(int maxLines = 100);
}
