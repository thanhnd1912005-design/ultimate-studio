using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;

namespace UltimateStudio.Core.Services;

public sealed class CreditManager : ICreditManager
{
    private readonly IStudioRepository _repo;

    public CreditManager(IStudioRepository repo)
    {
        _repo = repo;
    }

    public async Task<BudgetPolicy> GetOrCreatePolicyAsync(string projectId, CancellationToken ct = default)
    {
        var existing = await _repo.GetBudgetPolicyAsync(projectId, ct);
        if (existing is not null)
        {
            return existing;
        }

        // Safe default: FREE mode with 0 approved spend and FREE_MODE routing.
        var defaultPolicy = new BudgetPolicy(
            ProjectId: projectId,
            Mode: BudgetMode.Free,
            ApprovedLimitUsd: 0m,
            AllowUnknownCost: false,
            UpdatedAt: DateTimeOffset.UtcNow,
            RoutingMode: RoutingMode.FreeMode);
        await _repo.SaveBudgetPolicyAsync(defaultPolicy, ct);
        return defaultPolicy;
    }

    public async Task<BudgetPolicy> UpdatePolicyAsync(
        string projectId,
        BudgetMode mode,
        decimal approvedLimitUsd,
        bool allowUnknownCost,
        CancellationToken ct = default,
        RoutingMode? routingMode = null)
    {
        if (approvedLimitUsd < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(approvedLimitUsd), "Ngân sách duyệt không được âm.");
        }

        var sanitizedLimit = mode == BudgetMode.Free ? 0m : approvedLimitUsd;
        var existing = await _repo.GetBudgetPolicyAsync(projectId, ct);
        var resolvedRouting = routingMode
            ?? (sanitizedLimit <= 0m ? RoutingMode.FreeMode : existing?.RoutingMode ?? RoutingMode.BalancedMode);
        if (sanitizedLimit <= 0m || mode == BudgetMode.Free)
        {
            resolvedRouting = RoutingMode.FreeMode;
        }

        var policy = new BudgetPolicy(projectId, mode, sanitizedLimit, allowUnknownCost, DateTimeOffset.UtcNow, resolvedRouting);
        await _repo.SaveBudgetPolicyAsync(policy, ct);
        await _repo.AppendLedgerEntryAsync(new BudgetLedgerEntry(
            Id: Guid.NewGuid().ToString("N"),
            ProjectId: projectId,
            JobId: null,
            EntryType: LedgerEntryType.LimitChange,
            Amount: sanitizedLimit,
            Unit: "USD",
            Note: $"Cập nhật chính sách: {mode} / Router {resolvedRouting}, giới hạn ${sanitizedLimit:F2}",
            CreatedAt: DateTimeOffset.UtcNow), ct);
        return policy;
    }

    public async Task<BudgetSummary> GetSummaryAsync(string projectId, CancellationToken ct = default)
    {
        var policy = await GetOrCreatePolicyAsync(projectId, ct);
        var ledger = await _repo.ListLedgerAsync(projectId, ct);
        decimal reserved = 0m;
        decimal spent = 0m;

        foreach (var entry in ledger)
        {
            if (!string.Equals(entry.Unit, "USD", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            switch (entry.EntryType)
            {
                case LedgerEntryType.Reserve:
                    reserved += entry.Amount;
                    break;
                case LedgerEntryType.Release:
                    reserved -= entry.Amount;
                    break;
                case LedgerEntryType.Commit:
                    spent += entry.Amount;
                    break;
            }
        }

        reserved = Math.Max(0m, reserved);
        var available = Math.Max(0m, policy.ApprovedLimitUsd - reserved - spent);
        return new BudgetSummary(
            ProjectId: projectId,
            Mode: policy.Mode,
            ApprovedLimitUsd: policy.ApprovedLimitUsd,
            ReservedUsd: reserved,
            SpentUsd: spent,
            AvailableUsd: available,
            AllowUnknownCost: policy.AllowUnknownCost,
            RoutingMode: policy.RoutingMode);
    }

    public async Task<ProjectCostEstimateResult> EstimateProjectCostAsync(
        ProjectCostEstimateRequest request,
        CancellationToken ct = default)
    {
        var summary = await GetSummaryAsync(request.ProjectId, ct);
        var totalClips = request.SceneCount + Math.Max(0, request.RetryBufferCount);
        var perClipSec = Math.Max(3, (int)Math.Ceiling((double)request.DurationSec / Math.Max(1, request.SceneCount)));
        var totalBillableVideoSec = totalClips * perClipSec;

        const bool hasFreeVideoApi = false; // Đã xác minh 2026-12-10: Gemini Omni 1.2 Flash & Vertex Veo 3.1 đều yêu cầu Paid Tier / GCP Billing; Flow là Handoff.
        var freeWarning = "Chưa có nguồn Video Generation AI miễn phí hoàn toàn qua API trực tiếp (Gemini Omni 1.2 Flash & Veo 3.1 yêu cầu trả phí/billing). Phương án $0 API chỉ hỗ trợ Kịch bản + Giọng nói (Gemini Free Quota), Storyboard (Cloudflare FLUX Free Neurons) + Assisted Google Flow Handoff / FFmpeg Local.";

        var econVideoUsd = Math.Round(totalBillableVideoSec * 0.06m, 2); // Veo 3.1 Lite ~$0.05-0.08/s tham chiếu
        var balVideoUsd = Math.Round(totalBillableVideoSec * 0.12m, 2); // Veo 3.1 Fast / Omni 1.2 Flash (~$0.10-0.15/s) + ~$0.04/ảnh
        var balImageUsd = Math.Round(totalClips * 0.04m, 2);
        var balTotal = econVideoUsd > 0 ? balVideoUsd + balImageUsd : balImageUsd;
        var qualVideoUsd = Math.Round(totalBillableVideoSec * 0.40m, 2); // Veo 3.1 Quality / Omni high-res
        var qualImageUsd = Math.Round(totalClips * 0.08m, 2);
        var qualTotal = qualVideoUsd + qualImageUsd + 0.05m; // + Gemini text/TTS paid headroom

        var canSpendUsd = summary.Mode != BudgetMode.Free && summary.AvailableUsd > 0m;
        var flowCreditEst = $"{totalClips * 10}–{totalClips * 20} Flow credits (ESTIMATED, không quy đổi sang USD)";

        var options = new List<ProjectCostPlanOption>
        {
            new(
                TierName: "Miễn phí (Free Assisted)",
                Description: "Ưu tiên 100% Free Quota / Local + Google Flow Handoff thủ công cho video chuyển động",
                ScriptEstimate: "Gemini 3.8 Flash / 3.5 Flash-Lite (~15 API requests, Free Tier)",
                ImageEstimate: $"FLUX.1 Schnell (~{totalClips * 24} Neurons / 10,000 ngày miễn phí)",
                VoiceEstimate: $"Gemini 3.8 Flash TTS ({request.SceneCount} câu thoại; lưu ý Free Tier giới hạn ~10 RPD)",
                VideoEstimate: request.RequireMotionVideo
                    ? $"Google Flow Handoff ({flowCreditEst}) — KHÔNG chạy API tự động"
                    : "Không gọi video API",
                EstimatedApiUsd: 0m,
                FlowCreditsEstimate: flowCreditEst,
                UnitBreakdown: $"{totalClips} lần tạo ảnh + {request.SceneCount} lần TTS + FFmpeg Local Compute ($0 USD)",
                IsAllowedUnderCurrentBudget: true,
                BlockOrWarningNote: "Video chuyển động không tự động qua API; cần người dùng thao tác trên Google Flow và Import MP4."),
            new(
                TierName: "Tiết kiệm credit (Economy)",
                Description: "Tận dụng tối đa Free Tier cho Kịch bản/Ảnh/Giọng và dùng API Video chi phí thấp (Veo 3.1 Lite)",
                ScriptEstimate: "Gemini 3.5 Flash-Lite (Free Tier: 0 USD)",
                ImageEstimate: "FLUX.1 Schnell (Free Neurons: 0 USD)",
                VoiceEstimate: "Gemini 3.8 Flash TTS (Free Tier hoặc ~$0.01/video)",
                VideoEstimate: $"Vertex Veo 3.1 Lite ({totalClips} clips x {perClipSec}s = {totalBillableVideoSec}s) ~${econVideoUsd:F2}",
                EstimatedApiUsd: econVideoUsd,
                FlowCreditsEstimate: null,
                UnitBreakdown: $"USD API (${econVideoUsd:F2}) + Free Token/Neurons",
                IsAllowedUnderCurrentBudget: canSpendUsd && summary.AvailableUsd >= econVideoUsd,
                BlockOrWarningNote: canSpendUsd && summary.AvailableUsd >= econVideoUsd
                    ? null
                    : $"Đang bị chặn: ngân sách khả dụng ${summary.AvailableUsd:F2} < ${econVideoUsd:F2} hoặc đang ở FREE MODE."),
            new(
                TierName: "Cân bằng (Balanced)",
                Description: "Gemini 3.8 Flash + Nano Banana 2 (khi trả phí) + Veo 3.1 Fast / Omni 1.2 Flash",
                ScriptEstimate: "Gemini 3.8 Flash (Free Tier hoặc ~$0.01)",
                ImageEstimate: $"Nano Banana 2 ({totalClips} ảnh) ~${balImageUsd:F2} (Paid Tier)",
                VoiceEstimate: "Gemini 3.8 Flash TTS (~$0.01)",
                VideoEstimate: $"Gemini Omni 1.2 Flash / Veo 3.1 Fast ({totalBillableVideoSec}s) ~${balVideoUsd:F2}",
                EstimatedApiUsd: balTotal,
                FlowCreditsEstimate: null,
                UnitBreakdown: $"USD API (~${balTotal:F2} gồm Image + Video + Token)",
                IsAllowedUnderCurrentBudget: canSpendUsd && summary.AvailableUsd >= balTotal,
                BlockOrWarningNote: canSpendUsd && summary.AvailableUsd >= balTotal
                    ? null
                    : $"Đang bị chặn: ngân sách khả dụng ${summary.AvailableUsd:F2} < ${balTotal:F2} hoặc đang ở FREE MODE."),
            new(
                TierName: "Chất lượng cao (Quality)",
                Description: "Gemini 3.8 Pro + Nano Banana 3 / Imagen 4 + Veo 3.1 Quality",
                ScriptEstimate: "Gemini 3.8 Pro (~$0.03 Paid Tier)",
                ImageEstimate: $"Imagen 4 / Nano Banana 3 ({totalClips} ảnh) ~${qualImageUsd:F2}",
                VoiceEstimate: "Gemini 3.8 Flash TTS (~$0.02)",
                VideoEstimate: $"Veo 3.1 Quality ({totalBillableVideoSec}s) ~${qualVideoUsd:F2}",
                EstimatedApiUsd: qualTotal,
                FlowCreditsEstimate: null,
                UnitBreakdown: $"USD API (~${qualTotal:F2}, chất lượng cao nhất)",
                IsAllowedUnderCurrentBudget: canSpendUsd && summary.AvailableUsd >= qualTotal,
                BlockOrWarningNote: canSpendUsd && summary.AvailableUsd >= qualTotal
                    ? null
                    : $"Đang bị chặn: ngân sách khả dụng ${summary.AvailableUsd:F2} < ${qualTotal:F2} hoặc đang ở FREE MODE.")
        };

        return new ProjectCostEstimateResult(
            ProjectId: request.ProjectId,
            CurrentBudget: summary,
            HasFreeVideoApiAvailable: hasFreeVideoApi,
            WarningMessage: freeWarning,
            Options: options);
    }

    public Task<IReadOnlyList<BudgetLedgerEntry>> GetLedgerAsync(string projectId, CancellationToken ct = default)
        => _repo.ListLedgerAsync(projectId, ct);

    public async Task<(bool Allowed, string? BlockReason)> TryReserveAsync(
        string projectId,
        string jobId,
        CostEstimate estimate,
        CancellationToken ct = default)
    {
        // Free quota, local tools, and manual handoff are allowed even when USD budget is $0.
        if (estimate.CostSource is CostSourceType.FreeQuota or CostSourceType.Local or CostSourceType.Handoff)
        {
            return (true, null);
        }

        var policy = await GetOrCreatePolicyAsync(projectId, ct);
        if (policy.Mode == BudgetMode.Free || policy.ApprovedLimitUsd <= 0m)
        {
            return (false, "Ngân sách dự án đang ở mức 0 USD (chế độ FREE). Chỉ các nguồn FREE_QUOTA / LOCAL / HANDOFF được phép chạy; vui lòng duyệt hạn mức trước khi gửi job trả phí.");
        }

        if (estimate.CostSource == CostSourceType.Unknown || estimate.Confidence == EstimateConfidence.Unknown || estimate.Amount is null)
        {
            if (!policy.AllowUnknownCost)
            {
                return (false, "Chi phí ước tính là UNKNOWN và chính sách chưa cho phép chạy khi chưa rõ chi phí.");
            }

            return (true, null);
        }

        if (!string.Equals(estimate.Unit, "USD", StringComparison.OrdinalIgnoreCase))
        {
            if (!policy.AllowUnknownCost)
            {
                return (false, $"Đơn vị chi phí '{estimate.Unit}' chưa quy đổi được sang USD và chưa cho phép chạy ngoài USD.");
            }

            return (true, null);
        }

        var reserveEntry = new BudgetLedgerEntry(
            Id: Guid.NewGuid().ToString("N"),
            ProjectId: projectId,
            JobId: jobId,
            EntryType: LedgerEntryType.Reserve,
            Amount: estimate.Amount.Value,
            Unit: "USD",
            Note: $"Giữ chỗ cho job {jobId} ({estimate.CostSource}): {estimate.Note}",
            CreatedAt: DateTimeOffset.UtcNow);

        return await _repo.TryReserveBudgetAtomicAsync(policy, reserveEntry, ct);
    }

    public Task RecordFreeUsageAsync(
        string projectId,
        string? jobId,
        string unit,
        decimal amount,
        string note,
        CancellationToken ct = default)
    {
        return _repo.AppendLedgerEntryAsync(new BudgetLedgerEntry(
            Id: Guid.NewGuid().ToString("N"),
            ProjectId: projectId,
            JobId: jobId,
            EntryType: LedgerEntryType.FreeUsage,
            Amount: amount,
            Unit: unit,
            Note: note,
            CreatedAt: DateTimeOffset.UtcNow), ct);
    }

    public async Task CommitActualCostAsync(
        string projectId,
        string jobId,
        decimal reservedAmount,
        decimal? actualAmount,
        string unit,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        if (reservedAmount > 0m)
        {
            await _repo.AppendLedgerEntryAsync(new BudgetLedgerEntry(
                Id: Guid.NewGuid().ToString("N"),
                ProjectId: projectId,
                JobId: jobId,
                EntryType: LedgerEntryType.Release,
                Amount: reservedAmount,
                Unit: "USD",
                Note: $"Giải phóng giữ chỗ sau khi job {jobId} hoàn tất",
                CreatedAt: now), ct);
        }

        if (actualAmount is > 0m)
        {
            await _repo.AppendLedgerEntryAsync(new BudgetLedgerEntry(
                Id: Guid.NewGuid().ToString("N"),
                ProjectId: projectId,
                JobId: jobId,
                EntryType: LedgerEntryType.Commit,
                Amount: actualAmount.Value,
                Unit: unit,
                Note: $"Ghi nhận chi phí thực tế cho job {jobId}",
                CreatedAt: now), ct);
        }
    }

    public async Task ReleaseReservationAsync(
        string projectId,
        string jobId,
        decimal reservedAmount,
        string reason,
        CancellationToken ct = default)
    {
        if (reservedAmount <= 0m)
        {
            return;
        }

        await _repo.AppendLedgerEntryAsync(new BudgetLedgerEntry(
            Id: Guid.NewGuid().ToString("N"),
            ProjectId: projectId,
            JobId: jobId,
            EntryType: LedgerEntryType.Release,
            Amount: reservedAmount,
            Unit: "USD",
            Note: $"Hoàn giữ chỗ ({reason}) cho job {jobId}",
            CreatedAt: DateTimeOffset.UtcNow), ct);
    }
}
