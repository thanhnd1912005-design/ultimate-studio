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
    string DocUrl);

public sealed record AccountReference(
    string Id,
    string ProviderId,
    string Label,
    string AuthType,
    string SecretRef,
    AccountStatus Status,
    string ScopeNote,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record BudgetPolicy(
    string ProjectId,
    BudgetMode Mode,
    decimal ApprovedLimitUsd,
    bool AllowUnknownCost,
    DateTimeOffset UpdatedAt);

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
    bool AllowUnknownCost);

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
    bool IncludeAudio);

public sealed record CostEstimate(
    decimal? Amount,
    string Unit,
    EstimateConfidence Confidence,
    string Note);

public sealed record ProviderHealthResult(
    string ProviderId,
    bool IsReachable,
    string StatusLabel,
    string Detail);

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
