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

        // Safe default: FREE mode with 0 approved spend.
        var defaultPolicy = new BudgetPolicy(
            ProjectId: projectId,
            Mode: BudgetMode.Free,
            ApprovedLimitUsd: 0m,
            AllowUnknownCost: false,
            UpdatedAt: DateTimeOffset.UtcNow);
        await _repo.SaveBudgetPolicyAsync(defaultPolicy, ct);
        return defaultPolicy;
    }

    public async Task<BudgetPolicy> UpdatePolicyAsync(
        string projectId,
        BudgetMode mode,
        decimal approvedLimitUsd,
        bool allowUnknownCost,
        CancellationToken ct = default)
    {
        if (approvedLimitUsd < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(approvedLimitUsd), "Ngân sách duyệt không được âm.");
        }

        var sanitizedLimit = mode == BudgetMode.Free ? 0m : approvedLimitUsd;
        var policy = new BudgetPolicy(projectId, mode, sanitizedLimit, allowUnknownCost, DateTimeOffset.UtcNow);
        await _repo.SaveBudgetPolicyAsync(policy, ct);
        await _repo.AppendLedgerEntryAsync(new BudgetLedgerEntry(
            Id: Guid.NewGuid().ToString("N"),
            ProjectId: projectId,
            JobId: null,
            EntryType: LedgerEntryType.LimitChange,
            Amount: sanitizedLimit,
            Unit: "USD",
            Note: $"Cập nhật chính sách: {mode}, giới hạn ${sanitizedLimit:F2}",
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
            AllowUnknownCost: policy.AllowUnknownCost);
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
