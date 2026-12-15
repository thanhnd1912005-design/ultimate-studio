namespace UltimateStudio.Core.Models;

public sealed record Project(
    string Id,
    string Name,
    string Description,
    string? DefaultProviderId,
    string? DefaultAccountId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ProviderConfig(
    string Id,
    string DisplayName,
    IntegrationMode IntegrationMode,
    string BaseUrl,
    bool IsEnabled,
    string CatalogVersion,
    DateTimeOffset UpdatedAt);

public sealed record ModelCapability(
    string Id,
    string ProviderId,
    string DisplayName,
    bool SupportsT2V,
    bool SupportsI2V,
    IReadOnlyList<int> SupportedDurationsSec,
    IReadOnlyList<string> SupportedRatios,
    IReadOnlyList<string> SupportedResolutions,
    bool SupportsAudio,
    string PricingUnit,
    decimal? EstimatedUnitPrice,
    string QuotaScope,
    string LastVerified,
    string DocUrl,
    ModelTaskType TaskType = ModelTaskType.VideoGeneration,
    CostSourceType CostSource = CostSourceType.PaidApi,
    bool IsEnabled = true,
    bool IsDefaultForTask = false,
    string? FallbackModelKey = null,
    ModelRuntimeStatus RuntimeStatus = ModelRuntimeStatus.NotRunLive,
    bool SupportsFirstLastFrame = false,
    bool SupportsReferenceToVideo = false,
    IReadOnlyList<string>? AvailableVoices = null,
    bool SupportsSeed = false,
    GoogleAccessChannel RequiredChannel = GoogleAccessChannel.OtherProvider,
    bool AdapterSupported = true,
    bool SupportsVietnamese = true,
    string RateLimitSummary = "",
    int InputTokenLimit = 0,
    int OutputTokenLimit = 0,
    string Notes = "");

public sealed record StageRoutingConfig(
    ModelTaskType TaskType,
    string PrimaryProviderId,
    string PrimaryModelId,
    string? FallbackProviderId,
    string? FallbackModelId,
    DateTimeOffset UpdatedAt);

public sealed record AccountReference(
    string Id,
    string ProviderId,
    string Label,
    string AuthType,
    string SecretRef,
    AccountStatus Status,
    string ScopeNote,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    GoogleAccessChannel ChannelType = GoogleAccessChannel.OtherProvider,
    string? ExternalProjectId = null,
    DateTimeOffset? LastSyncedAt = null);

public sealed record BudgetPolicy(
    string ProjectId,
    BudgetMode Mode,
    decimal ApprovedLimitUsd,
    bool AllowUnknownCost,
    DateTimeOffset UpdatedAt,
    RoutingMode RoutingMode = RoutingMode.FreeMode);

public sealed record BudgetLedgerEntry(
    string Id,
    string ProjectId,
    string? JobId,
    LedgerEntryType EntryType,
    decimal Amount,
    string Unit,
    string Note,
    DateTimeOffset CreatedAt);

public sealed record BudgetSummary(
    string ProjectId,
    BudgetMode Mode,
    decimal ApprovedLimitUsd,
    decimal ReservedUsd,
    decimal SpentUsd,
    decimal AvailableUsd,
    bool AllowUnknownCost,
    RoutingMode RoutingMode = RoutingMode.FreeMode);

public sealed record VideoJob(
    string Id,
    string ProjectId,
    string ProviderId,
    string ModelId,
    string? AccountId,
    OriginType OriginType,
    JobStatus Status,
    string IdempotencyKey,
    string RequestFingerprint,
    string Prompt,
    string? InputImagePath,
    string ParamsJson,
    string? ProviderJobId,
    decimal? EstimatedCost,
    decimal? ActualCost,
    string CostUnit,
    ErrorCategory ErrorCategory,
    string? ErrorMessage,
    string? AssetId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record AssetRecord(
    string Id,
    string ProjectId,
    string? JobId,
    OriginType OriginType,
    string RelativePath,
    string FullPath,
    string Sha256,
    long SizeBytes,
    string MimeType,
    string MetadataJson,
    DateTimeOffset CreatedAt);

public sealed record CheckpointRecord(
    string Id,
    string ProjectId,
    string JobId,
    string Step,
    string PayloadJson,
    DateTimeOffset CreatedAt);

public sealed record SceneDraft(
    string Id,
    string ProjectId,
    int SceneIndex,
    string Title,
    string VisualPrompt,
    string Dialogue,
    string Speaker,
    int DurationSec,
    string? StoryboardAssetId,
    string? VideoJobId,
    string? AudioAssetId,
    DateTimeOffset UpdatedAt,
    string? CameraMovement = null,
    string? ActionDescription = null,
    string? NegativePrompt = null,
    string? AudioInstruction = null,
    string AspectRatio = "9:16");

public sealed record VideoGenerationRequest(
    string ProjectId,
    string ProviderId,
    string ModelId,
    string AccountId,
    string Prompt,
    string? InputImagePath,
    int DurationSec,
    string AspectRatio,
    string Resolution,
    bool IncludeAudio,
    string? LastFrameImagePath = null,
    IReadOnlyList<string>? ReferenceImagePaths = null);

public sealed record ScriptGenerationRequest(
    string ProjectId,
    string ProviderId,
    string ModelId,
    string AccountId,
    string Idea,
    string Style,
    int TargetSceneCount,
    string Language = "vi");

public sealed record ScriptGenerationResult(
    bool Success,
    string RawText,
    IReadOnlyList<SceneDraft> Scenes,
    ErrorCategory ErrorCategory,
    string? ErrorMessage,
    int PromptTokens = 0,
    int OutputTokens = 0,
    bool FromCache = false);

public sealed record ImageGenerationRequest(
    string ProjectId,
    string ProviderId,
    string ModelId,
    string AccountId,
    string Prompt,
    int Steps = 4,
    int? Seed = null,
    string? SceneId = null);

public sealed record ImageGenerationResult(
    bool Success,
    AssetRecord? Asset,
    ErrorCategory ErrorCategory,
    string? ErrorMessage);

public sealed record TtsGenerationRequest(
    string ProjectId,
    string ProviderId,
    string ModelId,
    string AccountId,
    string Text,
    string VoiceName,
    string? StyleInstruction = null,
    string? SceneId = null);

public sealed record TtsGenerationResult(
    bool Success,
    AssetRecord? Asset,
    ErrorCategory ErrorCategory,
    string? ErrorMessage,
    int PromptTokens = 0,
    int OutputTokens = 0,
    bool FromCache = false);

public sealed record CharacterProfile(
    string Id,
    string ProjectId,
    string Name,
    string Role,
    string AppearanceDescription,
    string OutfitDescription,
    string VoiceName,
    string? ReferenceImageAssetId,
    DateTimeOffset UpdatedAt);

public sealed record MediaProbeResult(
    bool Success,
    string FilePath,
    double DurationSeconds,
    int Width,
    int Height,
    string VideoCodec,
    string AudioCodec,
    long SizeBytes,
    string? ErrorMessage = null);

public sealed record MediaEditRequest(
    string ProjectId,
    IReadOnlyList<string> VideoAssetIds,
    IReadOnlyList<string> AudioAssetIds,
    string OutputFileName,
    string? SubtitleSrtContent = null,
    string? BgmAudioAssetId = null,
    double VoiceVolume = 1.0,
    double BgmVolume = 0.25,
    int? TargetWidth = null,
    int? TargetHeight = null,
    double? TrimStartSec = null,
    double? TrimDurationSec = null);

public sealed record MediaEditResult(
    bool Success,
    AssetRecord? OutputAsset,
    string CommandSummary,
    ErrorCategory ErrorCategory,
    string? ErrorMessage,
    MediaProbeResult? Probe = null,
    string? SidecarSrtPath = null);

public sealed record CostEstimate(
    decimal? Amount,
    string Unit,
    EstimateConfidence Confidence,
    string Note,
    CostSourceType CostSource = CostSourceType.PaidApi);

public sealed record ProviderHealthResult(
    string ProviderId,
    bool IsReachable,
    string StatusLabel,
    string Detail,
    ModelRuntimeStatus? SuggestedStatus = null);

public sealed record ProviderCapabilities(
    string ProviderId,
    IntegrationMode IntegrationMode,
    bool SupportsDirectSubmission,
    bool SupportsStatusPolling,
    bool SupportsCancellation,
    bool SupportsQuotaQuery);

public sealed record ProviderQuotaResult(
    string ProviderId,
    string AccountId,
    bool IsKnown,
    string DisplayText);

public sealed record ProviderSubmissionResult(
    bool Accepted,
    string? ProviderJobId,
    JobStatus ResultingStatus,
    ErrorCategory ErrorCategory,
    string? ErrorMessage,
    int? RetryAfterSeconds = null);

public sealed record ProviderJobStatusResult(
    JobStatus Status,
    int ProgressPercent,
    string? DownloadUrl,
    decimal? ActualCost,
    string? CostUnit,
    ErrorCategory ErrorCategory,
    string? ErrorMessage,
    int? RetryAfterSeconds = null);

public sealed record FallbackRecommendation(
    string ActionCode,
    string Title,
    string Description,
    string? TargetProviderId = null,
    string? TargetModelId = null,
    string? TargetAccountId = null);

public sealed record HandoffPackage(
    string ProviderId,
    string LaunchUrl,
    string FormattedPrompt,
    string AspectRatio,
    int DurationSec,
    string Resolution,
    IReadOnlyList<string> Checklist);

public sealed record DiscoveredModelRecord(
    string AccountId,
    string ProviderId,
    string ModelId,
    string DisplayName,
    IReadOnlyList<string> SupportedMethods,
    int InputTokenLimit,
    int OutputTokenLimit,
    bool IsCatalogMatch,
    bool IsAdapterSupported,
    bool IsDeprecated,
    bool? EntitledForUse,
    ModelRuntimeStatus EffectiveStatus,
    DateTimeOffset DiscoveredAt);

public sealed record GoogleDiscoveryResult(
    string AccountId,
    string ProviderId,
    bool Success,
    string Message,
    IReadOnlyList<DiscoveredModelRecord> Models,
    int NewModelsCount,
    int DeprecatedCount,
    DateTimeOffset SyncedAt);

public sealed record ProjectCostEstimateRequest(
    string ProjectId,
    int DurationSec = 60,
    int SceneCount = 10,
    int RetryBufferCount = 2,
    bool RequireMotionVideo = true);

public sealed record ProjectCostPlanOption(
    string TierName,
    string Description,
    string ScriptEstimate,
    string ImageEstimate,
    string VoiceEstimate,
    string VideoEstimate,
    decimal? EstimatedApiUsd,
    string? FlowCreditsEstimate,
    string UnitBreakdown,
    bool IsAllowedUnderCurrentBudget,
    string? BlockOrWarningNote);

public sealed record ProjectCostEstimateResult(
    string ProjectId,
    BudgetSummary CurrentBudget,
    bool HasFreeVideoApiAvailable,
    string WarningMessage,
    IReadOnlyList<ProjectCostPlanOption> Options);

public sealed record ModelRoutingDecision(
    bool Allowed,
    RoutingMode Mode,
    string? ProviderId,
    string? ModelId,
    string? AccountId,
    CostSourceType CostSource,
    ModelRuntimeStatus Status,
    string Reason,
    IReadOnlyList<string> ConsideredNotes);

public sealed record SceneHandoffItem(
    string SceneId,
    int SceneIndex,
    string Title,
    string FormattedPrompt,
    string? NegativePrompt,
    string CameraMovement,
    string ActionDescription,
    string Dialogue,
    string Speaker,
    string AspectRatio,
    int DurationSec,
    string? AudioInstructions,
    string? StoryboardAssetId,
    string? AssignedVideoAssetId,
    string VideoStatus,
    string? ValidationWarning);

public sealed record ProductionHandoffBundle(
    string ProviderId,
    string LaunchUrl,
    string ProjectId,
    string ProjectName,
    string CharacterBible,
    IReadOnlyList<string> ReferenceImagePaths,
    IReadOnlyList<SceneHandoffItem> Scenes,
    string FullMarkdownPackage,
    IReadOnlyList<string> Checklist);

public sealed record TemplateCharacterBlueprint(
    string Name,
    string Role,
    string AppearanceDescription,
    string OutfitDescription,
    string VoiceName);

public sealed record ProductionTemplate(
    string Id,
    string Name,
    string Description,
    string ContentStyle,
    string ScriptStructure,
    string Language,
    string AspectRatio,
    int TargetDurationSec,
    int DefaultSceneCount,
    IReadOnlyList<TemplateCharacterBlueprint> Characters,
    string VisualStyle,
    string VoiceSettings,
    bool BurnSubtitles,
    string SubtitleStyle,
    MediaProductionMethod ProductionMethod,
    BudgetMode BudgetMode,
    RoutingMode RoutingMode,
    decimal ApprovedBudgetUsd,
    bool IsBuiltIn,
    DateTimeOffset UpdatedAt);

public sealed record WorkflowStageState(
    WorkflowStageKind Stage,
    WorkflowStageStatus Status,
    string Message,
    string? BlockerReason,
    string? SuggestedAction,
    IReadOnlyList<string> OutputAssetIds,
    DateTimeOffset UpdatedAt);

public sealed record ProductionWorkflowRun(
    string Id,
    string ProjectId,
    string? TemplateId,
    WorkflowExecutionMode Mode,
    string Idea,
    string? ExternalScriptText,
    string? ReferenceLink,
    string? ReferenceAudioPath,
    string AspectRatio,
    int TargetDurationSec,
    string PreferredVoice,
    MediaProductionMethod ProductionMethod,
    WorkflowStageKind CurrentStage,
    bool IsPaused,
    IReadOnlyList<WorkflowStageState> Stages,
    string? FinalMp4AssetId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    ScriptSourceMode ScriptSource = ScriptSourceMode.Auto,
    int PlanVersion = 1);

public sealed record StartCreatorWorkflowRequest(
    string? ExistingProjectId,
    string ProjectName,
    string? TemplateId,
    WorkflowExecutionMode ExecutionMode,
    string Idea,
    string? PrewrittenScript,
    string AspectRatio,
    int TargetDurationSec,
    int TargetSceneCount,
    string VoiceName,
    IReadOnlyList<string>? SelectedCharacterNames = null,
    MediaProductionMethod? ProductionMethod = null,
    string? ReferenceLink = null,
    string? ReferenceAudioPath = null,
    ScriptSourceMode ScriptSource = ScriptSourceMode.Auto);

public sealed record ProductionPlanCharacterInput(
    string Name,
    string Role,
    string AppearanceDescription,
    string OutfitDescription,
    string VoiceName = "Fenrir");

public sealed record ProductionPlanSceneInput(
    int SceneIndex,
    string Title,
    string VisualPrompt,
    string Dialogue,
    string Speaker = "Narrator",
    int DurationSec = 6,
    string? CameraMovement = null,
    string? ActionDescription = null,
    string? NegativePrompt = null,
    string? AudioInstruction = null);

public sealed record SaveProductionPlanRequest(
    string ProjectId,
    string SourceTag,
    string? IdeaSummary,
    string? AspectRatio,
    int? TargetDurationSec,
    IReadOnlyList<ProductionPlanCharacterInput> Characters,
    IReadOnlyList<ProductionPlanSceneInput> Scenes,
    bool PreserveCompletedAssets = true);

public sealed record ProductionPlanSaveResult(
    bool Success,
    string ProjectId,
    int PlanVersion,
    int CharactersSaved,
    int ScenesSaved,
    int TotalDurationSec,
    ProductionWorkflowRun? Run,
    string? ErrorMessage = null);

public sealed record AiCacheEntry(
    string CacheKey,
    string TaskType,
    string ProviderId,
    string ModelId,
    string? AssetId,
    string? PayloadJson,
    int PromptTokens,
    int OutputTokens,
    DateTimeOffset CreatedAt);

public sealed record ProviderUsageStat(
    string ProviderId,
    string ModelId,
    string AccountId,
    string UsageDateUtc,
    int RequestCount,
    int CacheHitCount,
    int FailureCount,
    long PromptTokens,
    long OutputTokens,
    DateTimeOffset UpdatedAt);
