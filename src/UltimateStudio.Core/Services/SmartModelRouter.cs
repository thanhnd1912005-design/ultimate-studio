using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;

namespace UltimateStudio.Core.Services;

public sealed class SmartModelRouter : ISmartModelRouter
{
    private readonly IProviderRegistry _registry;
    private readonly IAccountManager _accounts;
    private readonly ICreditManager _credits;
    private readonly IStudioRepository _repo;

    public SmartModelRouter(
        IProviderRegistry registry,
        IAccountManager accounts,
        ICreditManager credits,
        IStudioRepository repo)
    {
        _registry = registry;
        _accounts = accounts;
        _credits = credits;
        _repo = repo;
    }

    public async Task<ModelRoutingDecision> SelectBestModelAsync(
        string projectId,
        ModelTaskType taskType,
        RoutingMode? overrideMode = null,
        bool requireVietnamese = true,
        ErrorCategory? previousError = null,
        string? failedProviderId = null,
        CancellationToken ct = default)
    {
        var summary = await _credits.GetSummaryAsync(projectId, ct);
        var effectiveMode = overrideMode ?? summary.RoutingMode;
        if (summary.Mode == BudgetMode.Free || summary.ApprovedLimitUsd <= 0m)
        {
            effectiveMode = RoutingMode.FreeMode;
        }

        var notes = new List<string>
        {
            $"Chế độ định tuyến: {effectiveMode} (Chính sách project: {summary.Mode}, khả dụng ${summary.AvailableUsd:F2})"
        };

        var matchingTasks = ExpandCompatibleTasks(taskType);
        var candidates = _registry.GetModels()
            .Where(m => matchingTasks.Contains(m.TaskType))
            .ToList();

        if (candidates.Count == 0)
        {
            return new ModelRoutingDecision(false, effectiveMode, null, null, null, CostSourceType.Unknown,
                ModelRuntimeStatus.Unavailable, $"Chưa có model nào đăng ký cho nhóm '{taskType}'.", notes);
        }

        var accounts = await _accounts.ListAccountsAsync(null, ct);
        var discoveredAll = await _repo.ListDiscoveredModelsAsync(null, ct);
        var routings = await _repo.ListStageRoutingsAsync(ct);
        var stagePref = routings.FirstOrDefault(r => matchingTasks.Contains(r.TaskType));

        var scored = new List<(ModelCapability Model, AccountReference? Account, int Score, string Reason)>();

        foreach (var model in candidates)
        {
            var provider = _registry.FindProvider(model.ProviderId);
            if (provider is null || !provider.IsEnabled)
            {
                notes.Add($"{model.Id}: bỏ qua (provider '{model.ProviderId}' đang tắt).");
                continue;
            }

            if (!model.AdapterSupported)
            {
                notes.Add($"{model.Id}: chưa được adapter hỗ trợ trong phiên bản hiện tại (ADAPTER_NOT_IMPLEMENTED).");
                continue;
            }

            if (model.RuntimeStatus == ModelRuntimeStatus.Deprecated)
            {
                notes.Add($"{model.Id}: đã ngừng hoạt động (DEPRECATED).");
                continue;
            }

            if (!model.IsEnabled)
            {
                notes.Add($"{model.Id}: đang tắt (IsEnabled=false).");
                continue;
            }

            if (model.RuntimeStatus is ModelRuntimeStatus.QuotaExhausted or ModelRuntimeStatus.Blocked)
            {
                notes.Add($"{model.Id}: không khả dụng ({model.RuntimeStatus}).");
                continue;
            }

            if (!string.IsNullOrWhiteSpace(failedProviderId) &&
                string.Equals(model.ProviderId, failedProviderId, StringComparison.OrdinalIgnoreCase))
            {
                notes.Add($"{model.Id}: tránh provider vừa lỗi ({failedProviderId}, {previousError}).");
                continue;
            }

            var isFreeEligible = model.CostSource is CostSourceType.FreeQuota or CostSourceType.Local or CostSourceType.Handoff;
            if (effectiveMode == RoutingMode.FreeMode && !isFreeEligible)
            {
                notes.Add($"{model.Id}: bị chặn ở FREE_MODE vì nguồn là {model.CostSource} (không tự chuyển sang trả phí).");
                continue;
            }

            if (!isFreeEligible && summary.AvailableUsd <= 0m)
            {
                notes.Add($"{model.Id}: bị chặn vì ngân sách khả dụng ${summary.AvailableUsd:F2}.");
                continue;
            }

            if (model.CostSource == CostSourceType.Unknown && !summary.AllowUnknownCost)
            {
                notes.Add($"{model.Id}: chi phí UNKNOWN và chính sách chưa bật AllowUnknownCost.");
                continue;
            }

            if (requireVietnamese && !model.SupportsVietnamese)
            {
                notes.Add($"{model.Id}: không tối ưu cho tiếng Việt.");
                continue;
            }

            AccountReference? matchedAccount = null;
            if (provider.IntegrationMode == IntegrationMode.DirectApi)
            {
                matchedAccount = accounts.FirstOrDefault(a =>
                    string.Equals(a.ProviderId, provider.Id, StringComparison.OrdinalIgnoreCase) &&
                    a.Status == AccountStatus.Ready);

                if (matchedAccount is null)
                {
                    notes.Add($"{model.Id}: thiếu tài khoản DirectApi sẵn sàng cho '{provider.DisplayName}'.");
                    continue;
                }

                // Check discovery entitlement if sync exists for this account.
                var accountDiscovered = discoveredAll.Where(d => string.Equals(d.AccountId, matchedAccount.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                if (accountDiscovered.Count > 0)
                {
                    var match = accountDiscovered.FirstOrDefault(d => string.Equals(d.ModelId, model.Id, StringComparison.OrdinalIgnoreCase));
                    if (match is not null && match.EntitledForUse == false)
                    {
                        notes.Add($"{model.Id}: không có quyền sử dụng (entitlement=false) trên tài khoản '{matchedAccount.Label}'.");
                        continue;
                    }
                    if (match is null)
                    {
                        notes.Add($"{model.Id}: chưa xuất hiện trong danh sách đồng bộ mới nhất của '{matchedAccount.Label}'.");
                        continue;
                    }
                }
            }

            int score = 0;
            if (stagePref is not null &&
                string.Equals(stagePref.PrimaryProviderId, model.ProviderId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(stagePref.PrimaryModelId, model.Id, StringComparison.OrdinalIgnoreCase))
            {
                score += 120;
            }
            else if (model.IsDefaultForTask)
            {
                score += 70;
            }

            if (model.RuntimeStatus == ModelRuntimeStatus.Available) score += 60;
            else if (model.RuntimeStatus == ModelRuntimeStatus.NotRunLive) score += 20;

            if (effectiveMode == RoutingMode.FreeMode)
            {
                if (model.CostSource == CostSourceType.FreeQuota) score += 100;
                else if (model.CostSource == CostSourceType.Local) score += 90;
                else if (model.CostSource == CostSourceType.Handoff) score += 40;
            }
            else if (effectiveMode == RoutingMode.BalancedMode)
            {
                if (model.CostSource == CostSourceType.FreeQuota) score += 80;
                else if (model.CostSource == CostSourceType.Local) score += 70;
                else if ((model.EstimatedUnitPrice ?? 0.5m) <= 0.15m) score += 50;
            }
            else // QualityMode
            {
                if (model.CostSource == CostSourceType.PaidApi) score += 85;
                if (model.Id.Contains("pro", StringComparison.OrdinalIgnoreCase) ||
                    model.Id.Contains("quality", StringComparison.OrdinalIgnoreCase) ||
                    model.Id.Contains("omni", StringComparison.OrdinalIgnoreCase))
                {
                    score += 40;
                }
            }

            if (model.SupportsVietnamese) score += 15;
            scored.Add((model, matchedAccount, score, $"Phù hợp {effectiveMode}: {model.CostSource}, status={model.RuntimeStatus}"));
        }

        if (scored.Count == 0)
        {
            var blockedReason = effectiveMode == RoutingMode.FreeMode
                ? $"Không có nguồn miễn phí / local / handoff khả dụng cho '{taskType}' (chế độ FREE_MODE không tự động chuyển sang model trả phí)."
                : $"Không có model hợp lệ và đủ quyền/ngân sách cho '{taskType}'.";
            return new ModelRoutingDecision(
                Allowed: false,
                Mode: effectiveMode,
                ProviderId: null,
                ModelId: null,
                AccountId: null,
                CostSource: CostSourceType.Unknown,
                Status: ModelRuntimeStatus.Blocked,
                Reason: blockedReason,
                ConsideredNotes: notes);
        }

        var winner = scored.OrderByDescending(x => x.Score).First();
        var noteSummary = winner.Model.CostSource == CostSourceType.Handoff
            ? $"{winner.Model.DisplayName} (Assisted Handoff — không phải API tự động)"
            : $"Đã chọn {winner.Model.DisplayName} ({winner.Model.Id}) từ {winner.Model.ProviderId} [{winner.Model.CostSource}]";

        return new ModelRoutingDecision(
            Allowed: true,
            Mode: effectiveMode,
            ProviderId: winner.Model.ProviderId,
            ModelId: winner.Model.Id,
            AccountId: winner.Account?.Id,
            CostSource: winner.Model.CostSource,
            Status: winner.Model.RuntimeStatus,
            Reason: noteSummary,
            ConsideredNotes: notes);
    }

    public static HashSet<ModelTaskType> ExpandCompatibleTasks(ModelTaskType taskType) => taskType switch
    {
        ModelTaskType.AiDirector or ModelTaskType.ScriptPrompt => [ModelTaskType.ScriptPrompt, ModelTaskType.AiDirector],
        ModelTaskType.CharacterDesign or ModelTaskType.ImageStoryboard or ModelTaskType.ImageGeneration => [ModelTaskType.ImageStoryboard, ModelTaskType.ImageGeneration, ModelTaskType.CharacterDesign],
        ModelTaskType.VoiceGeneration or ModelTaskType.VoiceTts => [ModelTaskType.VoiceTts, ModelTaskType.VoiceGeneration],
        ModelTaskType.PostProduction or ModelTaskType.LocalEditing => [ModelTaskType.LocalEditing, ModelTaskType.PostProduction],
        _ => [taskType]
    };
}
