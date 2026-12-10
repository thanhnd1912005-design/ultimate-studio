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

public interface IProviderRegistry
{
    string CatalogVersion { get; }
    IReadOnlyList<ProviderConfig> GetProviders();
    IReadOnlyList<ModelCapability> GetModels(string? providerId = null);
    ProviderConfig? FindProvider(string providerId);
    ModelCapability? FindModel(string providerId, string modelId);
    IVideoProviderAdapter? FindAdapter(string providerId);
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
        CancellationToken ct = default);
    Task DeleteAccountAsync(string accountId, CancellationToken ct = default);
    Task<string?> ResolveSecretAsync(string accountId, CancellationToken ct = default);
}

public interface ICreditManager
{
    Task<BudgetPolicy> GetOrCreatePolicyAsync(string projectId, CancellationToken ct = default);
    Task<BudgetPolicy> UpdatePolicyAsync(string projectId, BudgetMode mode, decimal approvedLimitUsd, bool allowUnknownCost, CancellationToken ct = default);
    Task<BudgetSummary> GetSummaryAsync(string projectId, CancellationToken ct = default);
    Task<IReadOnlyList<BudgetLedgerEntry>> GetLedgerAsync(string projectId, CancellationToken ct = default);
    Task<(bool Allowed, string? BlockReason)> TryReserveAsync(string projectId, string jobId, CostEstimate estimate, CancellationToken ct = default);
    Task CommitActualCostAsync(string projectId, string jobId, decimal reservedAmount, decimal? actualAmount, string unit, CancellationToken ct = default);
    Task ReleaseReservationAsync(string projectId, string jobId, decimal reservedAmount, string reason, CancellationToken ct = default);
}

public interface IFallbackRouter
{
    ErrorCategory ClassifyHttpFailure(int statusCode, string? responseBody);
    (bool ShouldRetry, TimeSpan Delay) ShouldRetrySameAccount(ErrorCategory category, int attemptNumber, int? retryAfterSeconds);
    Task<IReadOnlyList<FallbackRecommendation>> BuildRecommendationsAsync(
        string projectId,
        string failedProviderId,
        ErrorCategory errorCategory,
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
}

public interface IStudioRepository
{
    Task InitializeAsync(CancellationToken ct = default);
    Task<IReadOnlyList<Project>> ListProjectsAsync(CancellationToken ct = default);
    Task<Project?> GetProjectAsync(string projectId, CancellationToken ct = default);
    Task SaveProjectAsync(Project project, CancellationToken ct = default);
    Task UpsertCatalogAsync(IReadOnlyList<ProviderConfig> providers, IReadOnlyList<ModelCapability> models, CancellationToken ct = default);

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
}

public interface IStudioLogger
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? ex = null);
    IReadOnlyList<string> GetRecentLines(int maxLines = 100);
}
