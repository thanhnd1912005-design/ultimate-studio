using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;

namespace UltimateStudio.Providers.Adapters;

/// <summary>
/// Dự phòng thủ công cho Google Flow: không gọi API ẩn, không trích xuất cookie.
/// </summary>
public sealed class GoogleFlowHandoffAdapter : IVideoProviderAdapter
{
    private readonly ProviderConfig _config;
    private readonly IReadOnlyList<ModelCapability> _models;

    public GoogleFlowHandoffAdapter(ProviderConfig config, IReadOnlyList<ModelCapability> models)
    {
        _config = config;
        _models = models;
    }

    public string ProviderId => _config.Id;

    public ProviderCapabilities Capabilities() => new(
        ProviderId,
        IntegrationMode.HandoffOnly,
        SupportsDirectSubmission: false,
        SupportsStatusPolling: false,
        SupportsCancellation: false,
        SupportsQuotaQuery: false);

    public Task<ProviderHealthResult> HealthAsync(CancellationToken ct = default)
        => Task.FromResult(new ProviderHealthResult(ProviderId, true, "HANDOFF_ONLY",
            "Google Flow không có public API; chỉ dùng luồng mở trình duyệt + Import MP4 dự phòng."));

    public IReadOnlyList<ModelCapability> ListModels() => _models;

    public CostEstimate Estimate(VideoGenerationRequest request, ModelCapability model)
        => new(null, "FLOW_CREDITS", EstimateConfidence.Unknown,
            "Flow credit tiêu hao trực tiếp trên web Google Flow (không trừ qua API của app).",
            CostSourceType.Handoff);

    public Task<ProviderQuotaResult> QuotaAsync(AccountReference account, string? secret, CancellationToken ct = default)
        => Task.FromResult(new ProviderQuotaResult(ProviderId, account.Id, false, "UNKNOWN (Xem số dư Flow credits trên labs.google/fx)"));

    public Task<ProviderSubmissionResult> SubmitAsync(
        VideoGenerationRequest request,
        ModelCapability model,
        AccountReference account,
        string secret,
        string idempotencyKey,
        CancellationToken ct = default)
        => Task.FromResult(new ProviderSubmissionResult(
            Accepted: false,
            ProviderJobId: null,
            ResultingStatus: JobStatus.Blocked,
            ErrorCategory: ErrorCategory.Unsupported,
            ErrorMessage: "Google Flow không hỗ trợ tạo tự động qua API. Vui lòng dùng nút Mở Google Flow + Nhập file MP4 thật."));

    public Task<ProviderJobStatusResult> GetStatusAsync(string providerJobId, AccountReference account, string secret, CancellationToken ct = default)
        => Task.FromResult(new ProviderJobStatusResult(JobStatus.Blocked, 0, null, null, null, ErrorCategory.Unsupported, "Google Flow không hỗ trợ poll API."));

    public Task DownloadResultAsync(ProviderJobStatusResult statusResult, string targetFilePath, AccountReference account, string secret, CancellationToken ct = default)
        => throw new NotSupportedException("Google Flow chỉ hỗ trợ import MP4 do người dùng tải về.");

    public Task<bool> CancelAsync(string providerJobId, AccountReference account, string secret, CancellationToken ct = default)
        => Task.FromResult(false);
}
