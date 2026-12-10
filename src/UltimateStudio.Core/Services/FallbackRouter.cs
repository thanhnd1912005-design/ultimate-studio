using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;

namespace UltimateStudio.Core.Services;

public sealed class FallbackRouter : IFallbackRouter
{
    private readonly IProviderRegistry _registry;
    private readonly IAccountManager _accounts;
    private readonly ICreditManager? _credits;

    public FallbackRouter(IProviderRegistry registry, IAccountManager accounts, ICreditManager? credits = null)
    {
        _registry = registry;
        _accounts = accounts;
        _credits = credits;
    }

    public ErrorCategory ClassifyHttpFailure(int statusCode, string? responseBody)
        => HttpFailureClassifier.Classify(statusCode, responseBody);

    public (bool ShouldRetry, TimeSpan Delay) ShouldRetrySameAccount(
        ErrorCategory category,
        int attemptNumber,
        int? retryAfterSeconds)
    {
        if (attemptNumber >= 3)
        {
            return (false, TimeSpan.Zero);
        }

        if (category is not (ErrorCategory.RateLimit or ErrorCategory.Transient))
        {
            return (false, TimeSpan.Zero);
        }

        var seconds = retryAfterSeconds is > 0 and <= 60
            ? retryAfterSeconds.Value
            : (int)Math.Pow(2, attemptNumber + 1);
        return (true, TimeSpan.FromSeconds(seconds));
    }

    public async Task<IReadOnlyList<FallbackRecommendation>> BuildRecommendationsAsync(
        string projectId,
        string failedProviderId,
        ErrorCategory errorCategory,
        ModelTaskType taskType = ModelTaskType.VideoGeneration,
        CancellationToken ct = default)
    {
        var list = new List<FallbackRecommendation>();

        if (errorCategory == ErrorCategory.UnknownSubmission)
        {
            list.Add(new FallbackRecommendation(
                ActionCode: "RECONCILE_JOB",
                Title: "Đối soát trạng thái job trước",
                Description: "Timeout sau khi gửi. Không tự gửi lại để tránh trùng chi phí; hãy bấm Đối soát trạng thái."));
            return list;
        }

        if (errorCategory == ErrorCategory.Auth)
        {
            list.Add(new FallbackRecommendation(
                ActionCode: "REAUTH_ACCOUNT",
                Title: "Kiểm tra lại API key / tài khoản",
                Description: "Xác thực thất bại. Vui lòng cập nhật key hợp lệ trong mục Tài khoản & Credit."));
        }

        // Suggest independent configured providers matching the same taskType (never auto-rotate same provider accounts,
        // and never recommend paid models when project budget is $0 FREE).
        var budgetSummary = _credits is not null ? await _credits.GetSummaryAsync(projectId, ct) : null;
        var paidAllowed = budgetSummary is null || (budgetSummary.Mode != BudgetMode.Free && budgetSummary.AvailableUsd > 0m);

        var allProviders = _registry.GetProviders();
        var allAccounts = await _accounts.ListAccountsAsync(null, ct);
        foreach (var provider in allProviders)
        {
            if (!provider.IsEnabled || string.Equals(provider.Id, failedProviderId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (provider.IntegrationMode == IntegrationMode.DirectApi)
            {
                var readyAccount = allAccounts.FirstOrDefault(a =>
                    string.Equals(a.ProviderId, provider.Id, StringComparison.OrdinalIgnoreCase) &&
                    a.Status == AccountStatus.Ready);
                var matchingModel = _registry.GetModels(provider.Id, taskType)
                    .FirstOrDefault(m =>
                        m.IsEnabled &&
                        m.RuntimeStatus != ModelRuntimeStatus.Deprecated &&
                        (m.CostSource is CostSourceType.FreeQuota or CostSourceType.Local or CostSourceType.Handoff || paidAllowed));
                if (readyAccount is not null && matchingModel is not null)
                {
                    list.Add(new FallbackRecommendation(
                        ActionCode: "SWITCH_PROVIDER",
                        Title: $"Chuyển sang {provider.DisplayName} ({matchingModel.DisplayName})",
                        Description: $"Nguồn độc lập ({matchingModel.CostSource}) đã có tài khoản '{readyAccount.Label}' sẵn sàng.",
                        TargetProviderId: provider.Id,
                        TargetModelId: matchingModel.Id,
                        TargetAccountId: readyAccount.Id));
                }
            }
        }

        if (taskType == ModelTaskType.VideoGeneration)
        {
            var handoffProvider = allProviders.FirstOrDefault(p => p.IntegrationMode == IntegrationMode.HandoffOnly && p.IsEnabled);
            if (handoffProvider is not null)
            {
                list.Add(new FallbackRecommendation(
                    ActionCode: "HANDOFF_IMPORT",
                    Title: $"Dự phòng thủ công: {handoffProvider.DisplayName} + Import MP4",
                    Description: "Mở Google Flow để bạn tự tạo clip bằng credit cá nhân rồi nhập file MP4 thật vào dự án.",
                    TargetProviderId: handoffProvider.Id));
            }
        }

        return list;
    }
}
