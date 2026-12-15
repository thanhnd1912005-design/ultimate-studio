using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;

namespace UltimateStudio.Core.Services;

public sealed class ProductionEngine : IProductionEngine
{
    private static readonly HashSet<string> AllowedVideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".webm"
    };

    private readonly IStudioRepository _repo;
    private readonly IProviderRegistry _registry;
    private readonly IAccountManager _accounts;
    private readonly ICreditManager _credits;
    private readonly IFallbackRouter _fallback;
    private readonly IStudioLogger _logger;
    private readonly IMediaEditorAdapter? _mediaEditor;
    private readonly string _assetsRoot;

    public ProductionEngine(
        IStudioRepository repo,
        IProviderRegistry registry,
        IAccountManager accounts,
        ICreditManager credits,
        IFallbackRouter fallback,
        IStudioLogger logger,
        string assetsRoot,
        IMediaEditorAdapter? mediaEditor = null)
    {
        _repo = repo;
        _registry = registry;
        _accounts = accounts;
        _credits = credits;
        _fallback = fallback;
        _logger = logger;
        _assetsRoot = assetsRoot;
        _mediaEditor = mediaEditor;
    }

    public async Task<VideoJob> SubmitDirectJobAsync(VideoGenerationRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            throw new ArgumentException("Prompt không được để trống.", nameof(request));
        }

        var provider = _registry.FindProvider(request.ProviderId)
            ?? throw new InvalidOperationException($"Không tìm thấy provider '{request.ProviderId}'.");
        if (provider.IntegrationMode != IntegrationMode.DirectApi)
        {
            throw new InvalidOperationException($"'{provider.DisplayName}' chỉ hỗ trợ Handoff thủ công, không hỗ trợ gửi job API trực tiếp.");
        }

        var adapter = _registry.FindAdapter(request.ProviderId)
            ?? throw new InvalidOperationException($"Adapter cho '{request.ProviderId}' chưa được đăng ký.");
        var model = _registry.FindModel(request.ProviderId, request.ModelId)
            ?? throw new InvalidOperationException($"Không tìm thấy model '{request.ModelId}' thuộc '{request.ProviderId}'.");
        if (!model.AdapterSupported)
        {
            throw new InvalidOperationException($"Model '{model.DisplayName}' chưa có adapter triển khai (ADAPTER_NOT_IMPLEMENTED).");
        }
        if (!model.IsEnabled || model.RuntimeStatus == ModelRuntimeStatus.Deprecated)
        {
            throw new InvalidOperationException($"Model '{model.DisplayName}' đang bị tắt hoặc đã ngừng hỗ trợ ({model.RuntimeStatus}).");
        }

        if (!string.IsNullOrWhiteSpace(request.InputImagePath) && !model.SupportsI2V)
        {
            throw new InvalidOperationException($"Model '{model.DisplayName}' không hỗ trợ ảnh đầu vào (I2V).");
        }

        if (!string.IsNullOrWhiteSpace(request.LastFrameImagePath) && !model.SupportsFirstLastFrame)
        {
            throw new InvalidOperationException($"Model '{model.DisplayName}' không hỗ trợ First/Last Frame.");
        }

        if (request.ReferenceImagePaths is { Count: > 0 } && !model.SupportsReferenceToVideo)
        {
            throw new InvalidOperationException($"Model '{model.DisplayName}' không hỗ trợ Reference-to-Video.");
        }

        var account = await _accounts.GetAccountAsync(request.AccountId, ct)
            ?? throw new InvalidOperationException("Chưa chọn tài khoản hợp lệ cho provider này.");
        if (!string.Equals(account.ProviderId, provider.Id, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Tài khoản đã chọn không thuộc provider này.");
        }

        var secret = await _accounts.ResolveSecretAsync(account.Id, ct);
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException($"Tài khoản '{account.Label}' chưa có API key/credentials trong kho bảo mật.");
        }

        var estimate = adapter.Estimate(request, model);
        var now = DateTimeOffset.UtcNow;
        var jobId = $"job-{Guid.NewGuid():N}"[..16];
        var idempotencyKey = Guid.NewGuid().ToString("N");
        var paramsJson = JsonSerializer.Serialize(new
        {
            request.DurationSec,
            request.AspectRatio,
            request.Resolution,
            request.IncludeAudio
        });
        var fingerprint = ComputeSha256Text($"{request.ProviderId}|{request.ModelId}|{request.Prompt}|{paramsJson}|{request.InputImagePath}");

        // Persist job BEFORE budget reservation and network call.
        var job = new VideoJob(
            Id: jobId,
            ProjectId: request.ProjectId,
            ProviderId: provider.Id,
            ModelId: model.Id,
            AccountId: account.Id,
            OriginType: OriginType.ApiGenerated,
            Status: JobStatus.Ready,
            IdempotencyKey: idempotencyKey,
            RequestFingerprint: fingerprint,
            Prompt: request.Prompt.Trim(),
            InputImagePath: request.InputImagePath,
            ParamsJson: paramsJson,
            ProviderJobId: null,
            EstimatedCost: estimate.Amount,
            ActualCost: null,
            CostUnit: estimate.Unit,
            ErrorCategory: ErrorCategory.None,
            ErrorMessage: null,
            AssetId: null,
            CreatedAt: now,
            UpdatedAt: now);

        await _repo.SaveJobAsync(job, ct);
        await SaveCheckpointAsync(job, "PERSISTED_READY", ct);

        var (allowed, blockReason) = await _credits.TryReserveAsync(request.ProjectId, jobId, estimate, ct);
        if (!allowed)
        {
            job = job with
            {
                Status = JobStatus.Blocked,
                ErrorCategory = ErrorCategory.Quota,
                ErrorMessage = blockReason,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await _repo.SaveJobAsync(job, ct);
            await SaveCheckpointAsync(job, "BLOCKED_BUDGET", ct);
            return job;
        }

        var reservedUsd = string.Equals(estimate.Unit, "USD", StringComparison.OrdinalIgnoreCase)
            ? (estimate.Amount ?? 0m)
            : 0m;

        job = job with { Status = JobStatus.Queued, UpdatedAt = DateTimeOffset.UtcNow };
        await _repo.SaveJobAsync(job, ct);

        try
        {
            ProviderSubmissionResult submission = new(false, null, JobStatus.Failed, ErrorCategory.Fatal, "Chưa gửi");
            for (var attempt = 0; attempt < 3; attempt++)
            {
                submission = await adapter.SubmitAsync(request, model, account, secret, idempotencyKey, ct);
                if (submission.Accepted)
                {
                    break;
                }

                var (shouldRetry, delay) = _fallback.ShouldRetrySameAccount(submission.ErrorCategory, attempt, submission.RetryAfterSeconds);
                if (!shouldRetry)
                {
                    break;
                }

                job = job with { Status = JobStatus.Retrying, UpdatedAt = DateTimeOffset.UtcNow };
                await _repo.SaveJobAsync(job, ct);
                await Task.Delay(delay, ct);
            }

            if (!submission.Accepted)
            {
                if (submission.ErrorCategory == ErrorCategory.UnknownSubmission)
                {
                    job = job with
                    {
                        Status = JobStatus.UnknownSubmission,
                        ProviderJobId = submission.ProviderJobId,
                        ErrorCategory = ErrorCategory.UnknownSubmission,
                        ErrorMessage = submission.ErrorMessage ?? "Timeout khi gửi job; chưa rõ provider đã nhận hay chưa. Hãy bấm Đối soát trạng thái.",
                        UpdatedAt = DateTimeOffset.UtcNow
                    };
                    await _repo.SaveJobAsync(job, ct);
                    await SaveCheckpointAsync(job, "UNKNOWN_SUBMISSION", ct);
                    return job;
                }

                await _credits.ReleaseReservationAsync(request.ProjectId, jobId, reservedUsd, submission.ErrorCategory.ToString(), ct);
                job = job with
                {
                    Status = submission.ErrorCategory is ErrorCategory.Auth or ErrorCategory.Quota ? JobStatus.Blocked : JobStatus.Failed,
                    ErrorCategory = submission.ErrorCategory,
                    ErrorMessage = LogRedactor.Redact(submission.ErrorMessage),
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                await _repo.SaveJobAsync(job, ct);
                await SaveCheckpointAsync(job, "SUBMIT_FAILED", ct);
                return job;
            }

            job = job with
            {
                Status = submission.ResultingStatus == JobStatus.Completed ? JobStatus.Running : submission.ResultingStatus,
                ProviderJobId = submission.ProviderJobId,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await _repo.SaveJobAsync(job, ct);
            await SaveCheckpointAsync(job, "SUBMITTED", ct);

            return await PollAndFinalizeAsync(job, adapter, account, secret, reservedUsd, ct);
        }
        catch (OperationCanceledException)
        {
            await _credits.ReleaseReservationAsync(request.ProjectId, jobId, reservedUsd, "CANCELLED", CancellationToken.None);
            job = job with
            {
                Status = JobStatus.Cancelled,
                ErrorCategory = ErrorCategory.None,
                ErrorMessage = "Đã hủy tác vụ.",
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await _repo.SaveJobAsync(job, CancellationToken.None);
            return job;
        }
        catch (Exception ex)
        {
            _logger.Error($"Lỗi khi gửi job {jobId}: {ex.Message}", ex);
            job = job with
            {
                Status = JobStatus.UnknownSubmission,
                ErrorCategory = ErrorCategory.UnknownSubmission,
                ErrorMessage = $"Lỗi kết nối không xác định sau submit: {LogRedactor.Redact(ex.Message)}",
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await _repo.SaveJobAsync(job, CancellationToken.None);
            await SaveCheckpointAsync(job, "EXCEPTION_UNKNOWN_SUBMISSION", CancellationToken.None);
            return job;
        }
    }

    public async Task<VideoJob> ReconcileJobAsync(string jobId, CancellationToken ct = default)
    {
        var job = await _repo.GetJobAsync(jobId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy job '{jobId}'.");
        if (string.IsNullOrWhiteSpace(job.ProviderJobId) || string.IsNullOrWhiteSpace(job.AccountId))
        {
            job = job with
            {
                Status = JobStatus.UnknownSubmission,
                ErrorCategory = ErrorCategory.UnknownSubmission,
                ErrorMessage = "Không có ProviderJobId để đối soát tự động. Vui lòng kiểm tra trên console nhà cung cấp hoặc hủy thủ công.",
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await _repo.SaveJobAsync(job, ct);
            return job;
        }

        var adapter = _registry.FindAdapter(job.ProviderId)
            ?? throw new InvalidOperationException($"Adapter '{job.ProviderId}' không khả dụng.");
        var account = await _accounts.GetAccountAsync(job.AccountId, ct)
            ?? throw new InvalidOperationException("Không tìm thấy tài khoản của job.");
        var secret = await _accounts.ResolveSecretAsync(account.Id, ct)
            ?? throw new InvalidOperationException("Thiếu secret để đối soát job.");

        var reservedUsd = string.Equals(job.CostUnit, "USD", StringComparison.OrdinalIgnoreCase)
            ? (job.EstimatedCost ?? 0m)
            : 0m;

        return await PollAndFinalizeAsync(job, adapter, account, secret, reservedUsd, ct);
    }

    public async Task<int> ReconcilePendingJobsOnStartupAsync(CancellationToken ct = default)
    {
        var pending = await _repo.ListPendingJobsAsync(ct);
        var reconciled = 0;
        foreach (var job in pending)
        {
            if (string.IsNullOrWhiteSpace(job.ProviderJobId))
            {
                var updated = job with
                {
                    Status = job.Status == JobStatus.Running ? JobStatus.UnknownSubmission : JobStatus.Failed,
                    ErrorCategory = job.Status == JobStatus.Running ? ErrorCategory.UnknownSubmission : ErrorCategory.Transient,
                    ErrorMessage = "Ứng dụng khởi động lại trước khi hoàn tất tác vụ; cần đối soát trước khi gửi lại.",
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                await _repo.SaveJobAsync(updated, ct);
                reconciled++;
                continue;
            }

            try
            {
                var recovering = job with { Status = JobStatus.Recovering, UpdatedAt = DateTimeOffset.UtcNow };
                await _repo.SaveJobAsync(recovering, ct);
                await ReconcileJobAsync(job.Id, ct);
                reconciled++;
            }
            catch (Exception ex)
            {
                _logger.Warn($"Không thể tự đối soát job {job.Id} khi khởi động: {ex.Message}");
            }
        }

        return reconciled;
    }

    public async Task<VideoJob> CancelJobAsync(string jobId, CancellationToken ct = default)
    {
        var job = await _repo.GetJobAsync(jobId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy job '{jobId}'.");

        if (!string.IsNullOrWhiteSpace(job.ProviderJobId) && !string.IsNullOrWhiteSpace(job.AccountId))
        {
            var adapter = _registry.FindAdapter(job.ProviderId);
            var account = await _accounts.GetAccountAsync(job.AccountId, ct);
            var secret = account is not null ? await _accounts.ResolveSecretAsync(account.Id, ct) : null;
            if (adapter is not null && account is not null && !string.IsNullOrWhiteSpace(secret))
            {
                await adapter.CancelAsync(job.ProviderJobId, account, secret, ct);
            }
        }

        var reservedUsd = string.Equals(job.CostUnit, "USD", StringComparison.OrdinalIgnoreCase)
            ? (job.EstimatedCost ?? 0m)
            : 0m;
        await _credits.ReleaseReservationAsync(job.ProjectId, job.Id, reservedUsd, "USER_CANCEL", ct);

        var cancelled = job with
        {
            Status = JobStatus.Cancelled,
            ErrorMessage = "Đã hủy bởi người dùng.",
            UpdatedAt = DateTimeOffset.UtcNow
        };
        await _repo.SaveJobAsync(cancelled, ct);
        return cancelled;
    }

    public HandoffPackage PrepareHandoffPackage(
        string providerId,
        string prompt,
        string aspectRatio,
        int durationSec,
        string resolution)
    {
        var provider = _registry.FindProvider(providerId)
            ?? throw new InvalidOperationException($"Không tìm thấy provider '{providerId}'.");

        var launchUrl = string.IsNullOrWhiteSpace(provider.BaseUrl)
            ? "https://labs.google/fx/tools/flow"
            : provider.BaseUrl;

        var formattedPrompt = string.IsNullOrWhiteSpace(prompt)
            ? string.Empty
            : $"{prompt.Trim()}\n\n[Gợi ý thông số thủ công: Tỉ lệ {aspectRatio} | Thời lượng ~{durationSec}s | Độ phân giải {resolution}]";

        return new HandoffPackage(
            ProviderId: provider.Id,
            LaunchUrl: launchUrl,
            FormattedPrompt: formattedPrompt,
            AspectRatio: aspectRatio,
            DurationSec: durationSec,
            Resolution: resolution,
            Checklist:
            [
                "Đây là luồng dự phòng thủ công (không phải tạo video tự động qua API).",
                $"1. Mở {launchUrl} bằng tài khoản Google Flow của bạn.",
                "2. Dán prompt đã chuẩn bị và tạo clip trên web.",
                "3. Tải file MP4 về máy rồi bấm 'Nhập file MP4 thật' trong Ultimate Studio."
            ]);
    }

    public async Task<(VideoJob Job, AssetRecord Asset)> ImportRealVideoAsync(
        string projectId,
        string sourceFilePath,
        OriginType originType,
        string promptNote,
        string? providerId = null,
        CancellationToken ct = default)
    {
        if (originType == OriginType.ApiGenerated)
        {
            throw new ArgumentException("Import không được phép gán nhãn ApiGenerated.", nameof(originType));
        }

        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException("File video nguồn không tồn tại.", sourceFilePath);
        }

        var ext = Path.GetExtension(sourceFilePath);
        if (!AllowedVideoExtensions.Contains(ext))
        {
            throw new InvalidOperationException($"Định dạng '{ext}' không được hỗ trợ. Chỉ chấp nhận .mp4, .mov, .webm.");
        }

        var info = new FileInfo(sourceFilePath);
        if (info.Length <= 0)
        {
            throw new InvalidOperationException("File video rỗng (0 bytes).");
        }

        var projectAssetDir = Path.Combine(_assetsRoot, projectId);
        Directory.CreateDirectory(projectAssetDir);

        var assetId = $"ast-{Guid.NewGuid():N}"[..16];
        var jobId = $"job-{Guid.NewGuid():N}"[..16];
        var fileName = $"{assetId}{ext.ToLowerInvariant()}";
        var targetPath = Path.Combine(projectAssetDir, fileName);
        File.Copy(sourceFilePath, targetPath, overwrite: true);

        var sha256 = await ComputeFileSha256Async(targetPath, ct);
        var relPath = $"{projectId}/{fileName}";
        var mimeType = ext.ToLowerInvariant() switch
        {
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            _ => "video/mp4"
        };

        var now = DateTimeOffset.UtcNow;
        var asset = new AssetRecord(
            Id: assetId,
            ProjectId: projectId,
            JobId: jobId,
            OriginType: originType,
            RelativePath: relPath,
            FullPath: targetPath,
            Sha256: sha256,
            SizeBytes: info.Length,
            MimeType: mimeType,
            MetadataJson: JsonSerializer.Serialize(new { sourceFileName = Path.GetFileName(sourceFilePath), originType = originType.ToString() }),
            CreatedAt: now);

        var effectiveProvider = string.IsNullOrWhiteSpace(providerId)
            ? (originType == OriginType.ImportedHandoff ? "google_flow_handoff" : "local_import")
            : providerId;

        var job = new VideoJob(
            Id: jobId,
            ProjectId: projectId,
            ProviderId: effectiveProvider,
            ModelId: originType == OriginType.ImportedHandoff ? "manual-flow-import" : "manual-local-import",
            AccountId: null,
            OriginType: originType,
            Status: JobStatus.Completed,
            IdempotencyKey: Guid.NewGuid().ToString("N"),
            RequestFingerprint: sha256,
            Prompt: string.IsNullOrWhiteSpace(promptNote) ? $"Nhập thủ công: {Path.GetFileName(sourceFilePath)}" : promptNote.Trim(),
            InputImagePath: null,
            ParamsJson: "{}",
            ProviderJobId: null,
            EstimatedCost: 0m,
            ActualCost: 0m,
            CostUnit: "NONE",
            ErrorCategory: ErrorCategory.None,
            ErrorMessage: null,
            AssetId: assetId,
            CreatedAt: now,
            UpdatedAt: now);

        await _repo.SaveAssetAsync(asset, ct);
        await _repo.SaveJobAsync(job, ct);
        await SaveCheckpointAsync(job, "IMPORTED_REAL_VIDEO", ct);

        _logger.Info($"Đã nhập clip thật {fileName} ({info.Length} bytes) vào project {projectId} với nguồn {originType}.");
        return (job, asset);
    }

    public async Task<string> ExportAssetAsync(string assetId, string destinationPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(destinationPath) || destinationPath.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Đường dẫn xuất file không hợp lệ hoặc chứa '..'.", nameof(destinationPath));
        }

        var fullDest = Path.GetFullPath(destinationPath);
        if (string.IsNullOrWhiteSpace(Path.GetFileName(fullDest)))
        {
            throw new ArgumentException("Đường dẫn xuất phải chỉ định tên file cụ thể.", nameof(destinationPath));
        }

        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var progDir = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if ((!string.IsNullOrWhiteSpace(winDir) && fullDest.StartsWith(winDir, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(progDir) && fullDest.StartsWith(progDir, StringComparison.OrdinalIgnoreCase)))
        {
            throw new UnauthorizedAccessException("Không được phép xuất file vào thư mục hệ thống Windows/Program Files.");
        }

        var asset = await _repo.GetAssetAsync(assetId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy asset '{assetId}'.");
        if (File.Exists(asset.FullPath))
        {
            var dir = Path.GetDirectoryName(fullDest);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.Copy(asset.FullPath, fullDest, overwrite: true);

            // Tự động sao chép file phụ đề .srt đi kèm (sidecar SRT) nếu tồn tại cạnh asset gốc.
            var sourceSrt = Path.ChangeExtension(asset.FullPath, ".srt");
            if (File.Exists(sourceSrt))
            {
                var destSrt = Path.ChangeExtension(fullDest, ".srt");
                File.Copy(sourceSrt, destSrt, overwrite: true);
            }

            return fullDest;
        }

        throw new FileNotFoundException("File asset nội bộ không còn tồn tại.", asset.FullPath);
    }

    public Task<AssetRecord> ImportRealImageAsync(
        string projectId,
        string sourceFilePath,
        string note = "",
        CancellationToken ct = default)
        => ImportExternalBinaryAssetAsync(
            projectId,
            sourceFilePath,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp" },
            ext => ext.Equals(".png", StringComparison.OrdinalIgnoreCase) ? "image/png"
                 : ext.Equals(".webp", StringComparison.OrdinalIgnoreCase) ? "image/webp" : "image/jpeg",
            note,
            ct);

    public Task<AssetRecord> ImportRealAudioAsync(
        string projectId,
        string sourceFilePath,
        string note = "",
        CancellationToken ct = default)
        => ImportExternalBinaryAssetAsync(
            projectId,
            sourceFilePath,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".wav", ".mp3", ".m4a", ".aac", ".ogg" },
            ext => ext.Equals(".wav", StringComparison.OrdinalIgnoreCase) ? "audio/wav"
                 : ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ? "audio/mpeg" : "audio/mp4",
            note,
            ct);

    private async Task<AssetRecord> ImportExternalBinaryAssetAsync(
        string projectId,
        string sourceFilePath,
        HashSet<string> allowedExts,
        Func<string, string> mimeResolver,
        string note,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException("File tài nguyên nguồn không tồn tại.", sourceFilePath);
        }

        var ext = Path.GetExtension(sourceFilePath);
        if (!allowedExts.Contains(ext))
        {
            throw new InvalidOperationException($"Định dạng '{ext}' không được hỗ trợ.");
        }

        var info = new FileInfo(sourceFilePath);
        if (info.Length <= 0)
        {
            throw new InvalidOperationException("File nguồn rỗng (0 bytes).");
        }

        var projectAssetDir = Path.Combine(_assetsRoot, projectId);
        Directory.CreateDirectory(projectAssetDir);

        var assetId = $"ast-{Guid.NewGuid():N}"[..16];
        var fileName = $"{assetId}{ext.ToLowerInvariant()}";
        var targetPath = Path.Combine(projectAssetDir, fileName);
        File.Copy(sourceFilePath, targetPath, overwrite: true);

        var sha256 = await ComputeFileSha256Async(targetPath, ct);
        var asset = new AssetRecord(
            Id: assetId,
            ProjectId: projectId,
            JobId: null,
            OriginType: OriginType.ImportedLocal,
            RelativePath: $"{projectId}/{fileName}",
            FullPath: targetPath,
            Sha256: sha256,
            SizeBytes: info.Length,
            MimeType: mimeResolver(ext),
            MetadataJson: JsonSerializer.Serialize(new { sourceFileName = Path.GetFileName(sourceFilePath), note }),
            CreatedAt: DateTimeOffset.UtcNow);

        await _repo.SaveAssetAsync(asset, ct);
        _logger.Info($"Đã nhập tài nguyên cục bộ {fileName} ({info.Length} bytes) vào project {projectId}.");
        return asset;
    }

    public async Task<ScriptGenerationResult> RunScriptStageAsync(ScriptGenerationRequest request, CancellationToken ct = default)
    {
        var model = _registry.FindModel(request.ProviderId, request.ModelId)
            ?? throw new InvalidOperationException($"Không tìm thấy model '{request.ModelId}'.");
        if (!model.AdapterSupported || !model.IsEnabled || model.RuntimeStatus == ModelRuntimeStatus.Deprecated)
        {
            return new ScriptGenerationResult(false, "", [], ErrorCategory.Unsupported, $"Model '{model.DisplayName}' chưa hỗ trợ adapter, đang tắt hoặc đã ngừng hỗ trợ.");
        }

        var adapter = _registry.FindTextAdapter(request.ProviderId)
            ?? throw new InvalidOperationException($"Text adapter cho '{request.ProviderId}' chưa khả dụng.");
        var (account, secret) = await ResolveReadyAccountAsync(request.ProviderId, request.AccountId, ct);

        // 1. Kiểm tra Cache theo SHA-256 để tiết kiệm token & quota khi thử lại hoặc chạy trùng ý tưởng.
        var cacheKey = ComputeSha256Text($"script|{request.ProviderId}|{request.ModelId}|{request.Style}|{request.TargetSceneCount}|{request.Language}|{request.Idea.Trim()}");
        var cached = await _repo.GetAiCacheAsync(cacheKey, ct);
        if (cached is not null && !string.IsNullOrWhiteSpace(cached.PayloadJson))
        {
            try
            {
                var cachedScenes = JsonSerializer.Deserialize<List<SceneDraft>>(cached.PayloadJson);
                if (cachedScenes is { Count: > 0 })
                {
                    var now = DateTimeOffset.UtcNow;
                    var rebound = cachedScenes.Select(s => s with
                    {
                        Id = $"scn-{Guid.NewGuid():N}"[..14],
                        ProjectId = request.ProjectId,
                        UpdatedAt = now
                    }).ToList();
                    await _repo.SaveScenesAsync(request.ProjectId, rebound, ct);
                    await _repo.IncrementUsageStatAsync(request.ProviderId, request.ModelId, account.Id, 0, 1, 0, 0, 0, ct);
                    _logger.Info($"Cache HIT kịch bản ({request.ModelId}, 0 tokens, key={cacheKey[..10]}).");
                    return new ScriptGenerationResult(true, cached.PayloadJson, rebound, ErrorCategory.None, null, 0, 0, FromCache: true);
                }
            }
            catch
            {
                // Ignore corrupted cache entry and regenerate cleanly.
            }
        }

        var est = new CostEstimate(model.EstimatedUnitPrice ?? 0m, model.PricingUnit,
            model.CostSource == CostSourceType.FreeQuota ? EstimateConfidence.Exact : EstimateConfidence.Estimated,
            $"Sinh kịch bản ({model.DisplayName})", model.CostSource);
        var (allowed, reason) = await _credits.TryReserveAsync(request.ProjectId, $"script-{Guid.NewGuid():N}"[..14], est, ct);
        if (!allowed)
        {
            return new ScriptGenerationResult(false, "", [], ErrorCategory.Quota, reason);
        }

        var activeModel = model;
        var result = await adapter.GenerateScriptAsync(request, activeModel, account, secret, ct);

        // Intra-account Free Tier model fallback: nếu model chính FreeQuota gặp 429 (RateLimit/Quota), thử các model Free khác trong cùng tài khoản Gemini (không bao giờ nhảy sang Paid ở $0).
        if (!result.Success &&
            result.ErrorCategory is ErrorCategory.Quota or ErrorCategory.RateLimit &&
            activeModel.CostSource == CostSourceType.FreeQuota)
        {
            _registry.UpdateModelStatus(activeModel.ProviderId, activeModel.Id, ModelRuntimeStatus.QuotaExhausted);
            await _repo.IncrementUsageStatAsync(activeModel.ProviderId, activeModel.Id, account.Id, 1, 0, 1, 0, 0, ct);

            foreach (var alt in _registry.GetModels(request.ProviderId)
                         .Where(m => m.Id != activeModel.Id &&
                                     m.IsEnabled &&
                                     m.AdapterSupported &&
                                     m.RuntimeStatus != ModelRuntimeStatus.Deprecated &&
                                     m.RuntimeStatus != ModelRuntimeStatus.QuotaExhausted &&
                                     m.CostSource == CostSourceType.FreeQuota))
            {
                _logger.Warn($"Model {activeModel.Id} chạm quota → chuyển dự phòng nội bộ Free Tier sang {alt.Id}.");
                var altReq = request with { ModelId = alt.Id };
                var altRes = await adapter.GenerateScriptAsync(altReq, alt, account, secret, ct);
                if (altRes.Success)
                {
                    activeModel = alt;
                    result = altRes;
                    break;
                }

                if (altRes.ErrorCategory == ErrorCategory.Quota)
                {
                    _registry.UpdateModelStatus(alt.ProviderId, alt.Id, ModelRuntimeStatus.QuotaExhausted);
                }

                await _repo.IncrementUsageStatAsync(alt.ProviderId, alt.Id, account.Id, 1, 0, 1, 0, 0, ct);
                if (altRes.ErrorCategory == ErrorCategory.Auth)
                {
                    result = altRes;
                    break;
                }
            }
        }

        if (result.Success)
        {
            if (result.Scenes.Count == 0 || result.Scenes.All(s => string.IsNullOrWhiteSpace(s.VisualPrompt) && string.IsNullOrWhiteSpace(s.Dialogue)))
            {
                await _repo.IncrementUsageStatAsync(activeModel.ProviderId, activeModel.Id, account.Id, 1, 0, 1, result.PromptTokens, result.OutputTokens, ct);
                return new ScriptGenerationResult(false, result.RawText, [], ErrorCategory.Fatal, "AI Director trả về kế hoạch cảnh trống hoặc không hợp lệ trước khi lưu database.");
            }

            await _repo.SaveScenesAsync(request.ProjectId, result.Scenes, ct);
            await _repo.SaveAiCacheAsync(new AiCacheEntry(
                CacheKey: cacheKey,
                TaskType: nameof(ModelTaskType.ScriptPrompt),
                ProviderId: activeModel.ProviderId,
                ModelId: activeModel.Id,
                AssetId: null,
                PayloadJson: JsonSerializer.Serialize(result.Scenes),
                PromptTokens: result.PromptTokens,
                OutputTokens: result.OutputTokens,
                CreatedAt: DateTimeOffset.UtcNow), ct);

            await _repo.IncrementUsageStatAsync(activeModel.ProviderId, activeModel.Id, account.Id, 1, 0, 0, result.PromptTokens, result.OutputTokens, ct);
            if (activeModel.CostSource == CostSourceType.FreeQuota)
            {
                var totalToks = result.PromptTokens + result.OutputTokens;
                var unit = totalToks > 0 ? "API_TOKENS" : "FREE_QUOTA";
                await _credits.RecordFreeUsageAsync(request.ProjectId, null, unit, totalToks, $"AI Director: {activeModel.Id}", ct);
            }
            _registry.UpdateModelStatus(activeModel.ProviderId, activeModel.Id, ModelRuntimeStatus.Available);
        }
        else
        {
            await _repo.IncrementUsageStatAsync(activeModel.ProviderId, activeModel.Id, account.Id, 1, 0, 1, 0, 0, ct);
            if (result.ErrorCategory == ErrorCategory.Quota)
            {
                _registry.UpdateModelStatus(activeModel.ProviderId, activeModel.Id, ModelRuntimeStatus.QuotaExhausted);
            }
        }

        return result;
    }

    public async Task<ImageGenerationResult> RunImageStageAsync(ImageGenerationRequest request, CancellationToken ct = default)
    {
        var model = _registry.FindModel(request.ProviderId, request.ModelId)
            ?? throw new InvalidOperationException($"Không tìm thấy model '{request.ModelId}'.");
        if (!model.AdapterSupported || !model.IsEnabled || model.RuntimeStatus == ModelRuntimeStatus.Deprecated)
        {
            return new ImageGenerationResult(false, null, ErrorCategory.Unsupported, $"Model '{model.DisplayName}' chưa hỗ trợ adapter, đang tắt hoặc ngừng hỗ trợ.");
        }

        var adapter = _registry.FindImageAdapter(request.ProviderId)
            ?? throw new InvalidOperationException($"Image adapter cho '{request.ProviderId}' chưa khả dụng.");
        var (account, secret) = await ResolveReadyAccountAsync(request.ProviderId, request.AccountId, ct);

        var est = new CostEstimate(model.EstimatedUnitPrice ?? 0m, model.PricingUnit,
            model.CostSource == CostSourceType.FreeQuota ? EstimateConfidence.Exact : EstimateConfidence.Estimated,
            $"Tạo ảnh ({model.DisplayName})", model.CostSource);
        var (allowed, reason) = await _credits.TryReserveAsync(request.ProjectId, $"img-{Guid.NewGuid():N}"[..14], est, ct);
        if (!allowed)
        {
            return new ImageGenerationResult(false, null, ErrorCategory.Quota, reason);
        }

        var (ok, bytes, mime, errCat, errMsg) = await adapter.GenerateImageAsync(request, model, account, secret, ct);
        if (!ok || bytes is null || bytes.Length == 0)
        {
            if (errCat == ErrorCategory.Quota) _registry.UpdateModelStatus(model.ProviderId, model.Id, ModelRuntimeStatus.QuotaExhausted);
            return new ImageGenerationResult(false, null, errCat, errMsg);
        }

        var ext = mime.Contains("png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg";
        var asset = await SaveGeneratedBinaryAssetAsync(request.ProjectId, bytes, ext, mime,
            new { model.ProviderId, model.Id, request.SceneId, request.Prompt }, ct);
        if (model.CostSource == CostSourceType.FreeQuota)
        {
            await _credits.RecordFreeUsageAsync(request.ProjectId, null, model.PricingUnit, request.Steps * 9.6m + 4.8m, $"Image FLUX: {model.Id}", ct);
        }

        _registry.UpdateModelStatus(model.ProviderId, model.Id, ModelRuntimeStatus.Available);
        return new ImageGenerationResult(true, asset, ErrorCategory.None, null);
    }

    public async Task<TtsGenerationResult> RunVoiceStageAsync(TtsGenerationRequest request, CancellationToken ct = default)
    {
        var model = _registry.FindModel(request.ProviderId, request.ModelId)
            ?? throw new InvalidOperationException($"Không tìm thấy model '{request.ModelId}'.");
        if (!model.AdapterSupported || !model.IsEnabled || model.RuntimeStatus == ModelRuntimeStatus.Deprecated)
        {
            return new TtsGenerationResult(false, null, ErrorCategory.Unsupported, $"Model '{model.DisplayName}' chưa hỗ trợ adapter, đang tắt hoặc ngừng hỗ trợ.");
        }

        var adapter = _registry.FindTtsAdapter(request.ProviderId)
            ?? throw new InvalidOperationException($"TTS adapter cho '{request.ProviderId}' chưa khả dụng.");
        var (account, secret) = await ResolveReadyAccountAsync(request.ProviderId, request.AccountId, ct);

        // Kiểm tra cache WAV theo SHA-256 (voice + style + text) để bảo vệ hạn mức RPD.
        var cacheKey = ComputeSha256Text($"tts|{request.ProviderId}|{request.ModelId}|{request.VoiceName}|{request.StyleInstruction?.Trim()}|{request.Text.Trim()}");
        var cached = await _repo.GetAiCacheAsync(cacheKey, ct);
        if (cached is not null && !string.IsNullOrWhiteSpace(cached.AssetId))
        {
            var existingAsset = await _repo.GetAssetAsync(cached.AssetId, ct);
            if (existingAsset is not null && File.Exists(existingAsset.FullPath))
            {
                await _repo.IncrementUsageStatAsync(request.ProviderId, request.ModelId, account.Id, 0, 1, 0, 0, 0, ct);
                _logger.Info($"Cache HIT giọng AI ({request.VoiceName}, 0 RPD, key={cacheKey[..10]}).");
                return new TtsGenerationResult(true, existingAsset, ErrorCategory.None, null, 0, 0, FromCache: true);
            }
        }

        var est = new CostEstimate(model.EstimatedUnitPrice ?? 0m, model.PricingUnit,
            model.CostSource == CostSourceType.FreeQuota ? EstimateConfidence.Exact : EstimateConfidence.Estimated,
            $"Giọng AI ({model.DisplayName})", model.CostSource);
        var (allowed, reason) = await _credits.TryReserveAsync(request.ProjectId, $"tts-{Guid.NewGuid():N}"[..14], est, ct);
        if (!allowed)
        {
            return new TtsGenerationResult(false, null, ErrorCategory.Quota, reason);
        }

        var (ok, wavBytes, errCat, errMsg, pTok, oTok) = await adapter.SynthesizeWavDetailedAsync(request, model, account, secret, ct);
        if (!ok || wavBytes is null || wavBytes.Length == 0)
        {
            await _repo.IncrementUsageStatAsync(request.ProviderId, model.Id, account.Id, 1, 0, 1, pTok, oTok, ct);
            if (errCat == ErrorCategory.Quota) _registry.UpdateModelStatus(model.ProviderId, model.Id, ModelRuntimeStatus.QuotaExhausted);
            return new TtsGenerationResult(false, null, errCat, errMsg, pTok, oTok);
        }

        var asset = await SaveGeneratedBinaryAssetAsync(request.ProjectId, wavBytes, ".wav", "audio/wav",
            new { model.ProviderId, model.Id, request.VoiceName, request.SceneId }, ct);
        await _repo.SaveAiCacheAsync(new AiCacheEntry(
            CacheKey: cacheKey,
            TaskType: nameof(ModelTaskType.VoiceTts),
            ProviderId: model.ProviderId,
            ModelId: model.Id,
            AssetId: asset.Id,
            PayloadJson: null,
            PromptTokens: pTok,
            OutputTokens: oTok,
            CreatedAt: DateTimeOffset.UtcNow), ct);
        await _repo.IncrementUsageStatAsync(model.ProviderId, model.Id, account.Id, 1, 0, 0, pTok, oTok, ct);
        if (model.CostSource == CostSourceType.FreeQuota)
        {
            var totalToks = pTok + oTok;
            await _credits.RecordFreeUsageAsync(request.ProjectId, null, totalToks > 0 ? "API_TOKENS" : "FREE_QUOTA", totalToks, $"Voice TTS: {model.Id} ({request.VoiceName})", ct);
        }

        _registry.UpdateModelStatus(model.ProviderId, model.Id, ModelRuntimeStatus.Available);
        return new TtsGenerationResult(true, asset, ErrorCategory.None, null, pTok, oTok);
    }

    public async Task<MediaEditResult> RunAutoEditStageAsync(MediaEditRequest request, CancellationToken ct = default)
    {
        if (_mediaEditor is null)
        {
            return new MediaEditResult(false, null, "", ErrorCategory.Unsupported, "Media editor chưa được cấu hình.");
        }

        var (available, reasonOrVer) = await _mediaEditor.CheckAvailabilityAsync(ct);
        if (!available)
        {
            return new MediaEditResult(false, null, "", ErrorCategory.Unsupported, $"FFmpeg chưa khả dụng: {reasonOrVer}");
        }

        var videoPaths = new List<string>();
        foreach (var vid in request.VideoAssetIds)
        {
            var asset = await _repo.GetAssetAsync(vid, ct);
            if (asset is not null && File.Exists(asset.FullPath))
            {
                videoPaths.Add(asset.FullPath);
            }
        }

        if (videoPaths.Count == 0)
        {
            return new MediaEditResult(false, null, "", ErrorCategory.InvalidInput, "Cần ít nhất 1 clip video hợp lệ để dựng.");
        }

        var audioPaths = new List<string>();
        foreach (var aid in request.AudioAssetIds)
        {
            var asset = await _repo.GetAssetAsync(aid, ct);
            if (asset is not null && File.Exists(asset.FullPath))
            {
                audioPaths.Add(asset.FullPath);
            }
        }

        var projectAssetDir = Path.Combine(_assetsRoot, request.ProjectId);
        Directory.CreateDirectory(projectAssetDir);
        var assetId = $"ast-{Guid.NewGuid():N}"[..16];
        var safeFileName = $"{assetId}.mp4";
        var outputPath = Path.Combine(projectAssetDir, safeFileName);

        string? srtPath = null;
        if (!string.IsNullOrWhiteSpace(request.SubtitleSrtContent))
        {
            srtPath = Path.Combine(projectAssetDir, $"{assetId}.srt");
            await File.WriteAllTextAsync(srtPath, request.SubtitleSrtContent, new UTF8Encoding(false), ct);
        }

        string? bgmPath = null;
        if (!string.IsNullOrWhiteSpace(request.BgmAudioAssetId))
        {
            var bgmAsset = await _repo.GetAssetAsync(request.BgmAudioAssetId, ct);
            if (bgmAsset is not null && File.Exists(bgmAsset.FullPath))
            {
                bgmPath = bgmAsset.FullPath;
            }
        }

        var (ok, cmdSummary, err) = await _mediaEditor.RenderVideoAsync(
            videoPaths,
            audioPaths,
            outputPath,
            srtPath,
            bgmPath,
            request.VoiceVolume,
            request.BgmVolume,
            request.TargetWidth,
            request.TargetHeight,
            request.TrimStartSec,
            request.TrimDurationSec,
            ct);
        if (!ok || !File.Exists(outputPath))
        {
            return new MediaEditResult(false, null, cmdSummary, ErrorCategory.Fatal, err ?? "Xuất MP4 bằng FFmpeg thất bại.");
        }

        var probe = await _mediaEditor.ProbeMediaAsync(outputPath, ct);
        var info = new FileInfo(outputPath);
        var sha = await ComputeFileSha256Async(outputPath, ct);
        var outAsset = new AssetRecord(
            Id: assetId,
            ProjectId: request.ProjectId,
            JobId: null,
            OriginType: OriginType.LocalEdited,
            RelativePath: $"{request.ProjectId}/{safeFileName}",
            FullPath: outputPath,
            Sha256: sha,
            SizeBytes: info.Length,
            MimeType: "video/mp4",
            MetadataJson: JsonSerializer.Serialize(new
            {
                request.VideoAssetIds,
                request.AudioAssetIds,
                request.BgmAudioAssetId,
                hasSubtitles = srtPath is not null,
                width = probe.Width,
                height = probe.Height,
                durationSeconds = probe.DurationSeconds,
                videoCodec = probe.VideoCodec,
                audioCodec = probe.AudioCodec
            }),
            CreatedAt: DateTimeOffset.UtcNow);
        await _repo.SaveAssetAsync(outAsset, ct);
        await _credits.RecordFreeUsageAsync(request.ProjectId, null, "LOCAL", 0m, $"FFmpeg Auto Editor: {safeFileName}", ct);
        return new MediaEditResult(true, outAsset, cmdSummary, ErrorCategory.None, null, probe, srtPath);
    }

    private async Task<(AccountReference Account, string Secret)> ResolveReadyAccountAsync(string providerId, string accountId, CancellationToken ct)
    {
        var account = await _accounts.GetAccountAsync(accountId, ct)
            ?? throw new InvalidOperationException("Chưa chọn tài khoản hợp lệ cho công đoạn này.");
        if (!string.Equals(account.ProviderId, providerId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Tài khoản đã chọn không khớp với provider.");
        }

        var secret = await _accounts.ResolveSecretAsync(account.Id, ct);
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException($"Tài khoản '{account.Label}' chưa có API key/credentials.");
        }

        return (account, secret);
    }

    private async Task<AssetRecord> SaveGeneratedBinaryAssetAsync(
        string projectId,
        byte[] bytes,
        string ext,
        string mimeType,
        object metadata,
        CancellationToken ct)
    {
        var projectAssetDir = Path.Combine(_assetsRoot, projectId);
        Directory.CreateDirectory(projectAssetDir);
        var assetId = $"ast-{Guid.NewGuid():N}"[..16];
        var fileName = $"{assetId}{ext}";
        var targetPath = Path.Combine(projectAssetDir, fileName);
        await File.WriteAllBytesAsync(targetPath, bytes, ct);

        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var asset = new AssetRecord(
            Id: assetId,
            ProjectId: projectId,
            JobId: null,
            OriginType: OriginType.ApiGenerated,
            RelativePath: $"{projectId}/{fileName}",
            FullPath: targetPath,
            Sha256: sha256,
            SizeBytes: bytes.LongLength,
            MimeType: mimeType,
            MetadataJson: JsonSerializer.Serialize(metadata),
            CreatedAt: DateTimeOffset.UtcNow);
        await _repo.SaveAssetAsync(asset, ct);
        return asset;
    }

    private async Task<VideoJob> PollAndFinalizeAsync(
        VideoJob job,
        IVideoProviderAdapter adapter,
        AccountReference account,
        string secret,
        decimal reservedUsd,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(job.ProviderJobId))
        {
            return job;
        }

        const int maxPolls = 60;
        for (var i = 0; i < maxPolls; i++)
        {
            ct.ThrowIfCancellationRequested();
            var status = await adapter.GetStatusAsync(job.ProviderJobId, account, secret, ct);
            if (status.Status == JobStatus.Completed)
            {
                var projectAssetDir = Path.Combine(_assetsRoot, job.ProjectId);
                Directory.CreateDirectory(projectAssetDir);
                var assetId = $"ast-{Guid.NewGuid():N}"[..16];
                var fileName = $"{assetId}.mp4";
                var targetPath = Path.Combine(projectAssetDir, fileName);

                await adapter.DownloadResultAsync(status, targetPath, account, secret, ct);
                var fileInfo = new FileInfo(targetPath);
                if (!fileInfo.Exists || fileInfo.Length <= 0)
                {
                    throw new IOException("File tải về từ provider bị rỗng.");
                }

                var sha256 = await ComputeFileSha256Async(targetPath, ct);
                var relPath = $"{job.ProjectId}/{fileName}";
                var asset = new AssetRecord(
                    Id: assetId,
                    ProjectId: job.ProjectId,
                    JobId: job.Id,
                    OriginType: OriginType.ApiGenerated,
                    RelativePath: relPath,
                    FullPath: targetPath,
                    Sha256: sha256,
                    SizeBytes: fileInfo.Length,
                    MimeType: "video/mp4",
                    MetadataJson: JsonSerializer.Serialize(new { job.ProviderId, job.ModelId }),
                    CreatedAt: DateTimeOffset.UtcNow);

                await _repo.SaveAssetAsync(asset, ct);
                var finalCost = status.ActualCost ?? job.EstimatedCost;
                var finalUnit = status.CostUnit ?? job.CostUnit;
                await _credits.CommitActualCostAsync(job.ProjectId, job.Id, reservedUsd, finalCost, finalUnit, ct);

                job = job with
                {
                    Status = JobStatus.Completed,
                    ActualCost = finalCost,
                    CostUnit = finalUnit,
                    AssetId = assetId,
                    ErrorCategory = ErrorCategory.None,
                    ErrorMessage = null,
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                await _repo.SaveJobAsync(job, ct);
                await SaveCheckpointAsync(job, "COMPLETED_ASSET_SAVED", ct);
                return job;
            }

            if (status.Status is JobStatus.Failed or JobStatus.Blocked or JobStatus.Cancelled)
            {
                await _credits.ReleaseReservationAsync(job.ProjectId, job.Id, reservedUsd, status.ErrorCategory.ToString(), ct);
                job = job with
                {
                    Status = status.Status,
                    ErrorCategory = status.ErrorCategory,
                    ErrorMessage = LogRedactor.Redact(status.ErrorMessage),
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                await _repo.SaveJobAsync(job, ct);
                await SaveCheckpointAsync(job, "POLL_TERMINAL_ERROR", ct);
                return job;
            }

            job = job with { Status = JobStatus.Running, UpdatedAt = DateTimeOffset.UtcNow };
            await _repo.SaveJobAsync(job, ct);
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }

        job = job with
        {
            Status = JobStatus.Waiting,
            ErrorMessage = "Job vẫn đang xử lý trên cloud; bạn có thể bấm Đối soát trạng thái sau.",
            UpdatedAt = DateTimeOffset.UtcNow
        };
        await _repo.SaveJobAsync(job, ct);
        return job;
    }

    public async Task<ProductionHandoffBundle> BuildProductionHandoffBundleAsync(
        string projectId,
        string providerId = "google_flow_handoff",
        CancellationToken ct = default)
    {
        var project = await _repo.GetProjectAsync(projectId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy project '{projectId}'.");
        var provider = _registry.FindProvider(providerId)
            ?? _registry.FindProvider("google_flow_handoff")
            ?? throw new InvalidOperationException($"Không tìm thấy handoff provider '{providerId}'.");

        var launchUrl = string.IsNullOrWhiteSpace(provider.BaseUrl)
            ? "https://labs.google/fx/tools/flow"
            : provider.BaseUrl;

        var characters = await _repo.ListCharactersAsync(projectId, ct);
        var scenes = await _repo.ListScenesAsync(projectId, ct);
        var assets = await _repo.ListAssetsAsync(projectId, ct);
        var jobs = await _repo.ListJobsAsync(projectId, ct);

        var assetsById = assets.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
        var jobsById = jobs.ToDictionary(j => j.Id, StringComparer.OrdinalIgnoreCase);

        var charBibleLines = new List<string>();
        var refPaths = new List<string>();
        foreach (var c in characters)
        {
            var refPath = c.ReferenceImageAssetId is not null && assetsById.TryGetValue(c.ReferenceImageAssetId, out var refAsset)
                ? refAsset.FullPath
                : null;
            if (!string.IsNullOrWhiteSpace(refPath))
            {
                refPaths.Add(refPath);
            }

            charBibleLines.Add($"- **{c.Name}** ({c.Role}): {c.AppearanceDescription} | Trang phục: {c.OutfitDescription} | Giọng: {c.VoiceName}{(refPath is not null ? $" | Ref: `{Path.GetFileName(refPath)}`" : "")}");
        }

        var charBible = charBibleLines.Count > 0
            ? string.Join("\n", charBibleLines)
            : "(Chưa có Character Profile — bạn có thể thêm trong tab Nhân vật & Tạo ảnh)";

        var sceneItems = new List<SceneHandoffItem>();
        var md = new StringBuilder();
        md.AppendLine($"# GOOGLE FLOW ASSISTED PRODUCTION PACKAGE — {project.Name}");
        md.AppendLine($"- Launch URL: {launchUrl}");
        md.AppendLine($"- Lưu ý: Đây là quy trình Assisted Production (Handoff + Import MP4), KHÔNG phải API tự động.");
        md.AppendLine();
        md.AppendLine("## Character Bible");
        md.AppendLine(charBible);
        md.AppendLine();
        md.AppendLine("## Scene Prompts");

        foreach (var s in scenes.OrderBy(x => x.SceneIndex))
        {
            var ratio = string.IsNullOrWhiteSpace(s.AspectRatio) ? "9:16" : s.AspectRatio;
            var cam = string.IsNullOrWhiteSpace(s.CameraMovement) ? "Medium shot, natural handheld movement" : s.CameraMovement;
            var act = string.IsNullOrWhiteSpace(s.ActionDescription) ? s.Title : s.ActionDescription;
            var neg = string.IsNullOrWhiteSpace(s.NegativePrompt) ? "blurry, distorted anatomy, text overlay, watermark" : s.NegativePrompt;
            var aud = string.IsNullOrWhiteSpace(s.AudioInstruction) ? "Natural ambient + clear Vietnamese voice tone" : s.AudioInstruction;

            string? assignedAssetId = null;
            string videoStatus = "MISSING";
            string? validationWarning = null;

            if (!string.IsNullOrWhiteSpace(s.VideoJobId) && jobsById.TryGetValue(s.VideoJobId, out var job))
            {
                assignedAssetId = job.AssetId;
                videoStatus = job.Status == JobStatus.Completed && assignedAssetId is not null ? "IMPORTED_READY" : job.Status.ToString();
                if (assignedAssetId is not null && assetsById.TryGetValue(assignedAssetId, out var vAsset) && _mediaEditor is not null && File.Exists(vAsset.FullPath))
                {
                    var probe = await _mediaEditor.ProbeMediaAsync(vAsset.FullPath, ct);
                    validationWarning = ValidateAspectRatioWarning(probe, ratio);
                }
            }

            var formatted = $"""
                [Scene {s.SceneIndex}: {s.Title}]
                Visual: {s.VisualPrompt}
                Action: {act}
                Camera: {cam}
                Ratio: {ratio} | Duration: {s.DurationSec}s
                Dialogue ({s.Speaker}): "{s.Dialogue}"
                Audio: {aud}
                Negative: {neg}
                """.Trim();

            sceneItems.Add(new SceneHandoffItem(
                SceneId: s.Id,
                SceneIndex: s.SceneIndex,
                Title: s.Title,
                FormattedPrompt: formatted,
                NegativePrompt: neg,
                CameraMovement: cam,
                ActionDescription: act,
                Dialogue: s.Dialogue,
                Speaker: s.Speaker,
                AspectRatio: ratio,
                DurationSec: s.DurationSec,
                AudioInstructions: aud,
                StoryboardAssetId: s.StoryboardAssetId,
                AssignedVideoAssetId: assignedAssetId,
                VideoStatus: videoStatus,
                ValidationWarning: validationWarning));

            md.AppendLine($"### Cảnh {s.SceneIndex}: {s.Title} [{videoStatus}]");
            md.AppendLine(formatted);
            if (!string.IsNullOrWhiteSpace(validationWarning))
            {
                md.AppendLine($"> Cảnh báo: {validationWarning}");
            }
            md.AppendLine();
        }

        return new ProductionHandoffBundle(
            ProviderId: provider.Id,
            LaunchUrl: launchUrl,
            ProjectId: project.Id,
            ProjectName: project.Name,
            CharacterBible: charBible,
            ReferenceImagePaths: refPaths,
            Scenes: sceneItems,
            FullMarkdownPackage: md.ToString(),
            Checklist:
            [
                "Assisted Production: Tạo từng clip trên Google Flow bằng gói prompt bên dưới.",
                "Kiểm tra tỉ lệ (9:16 hoặc 16:9) trước khi tải MP4 về máy.",
                "Dùng nút 'Import MP4 cho cảnh' để gán clip vào đúng Scene và tự kiểm tra FFprobe.",
                "Có thể Import lại riêng từng cảnh bị sai tỉ lệ hoặc lỗi mà không mất các cảnh khác."
            ]);
    }

    public async Task<(VideoJob Job, AssetRecord Asset, MediaProbeResult? Probe, string? Warning)> ImportSceneVideoHandoffAsync(
        string projectId,
        string sceneId,
        string sourceFilePath,
        OriginType originType = OriginType.ImportedHandoff,
        string providerId = "google_flow_handoff",
        CancellationToken ct = default)
    {
        var scenes = (await _repo.ListScenesAsync(projectId, ct)).ToList();
        var targetIndex = scenes.FindIndex(s => string.Equals(s.Id, sceneId, StringComparison.OrdinalIgnoreCase));
        if (targetIndex < 0)
        {
            throw new InvalidOperationException($"Không tìm thấy scene '{sceneId}' trong project '{projectId}'.");
        }

        var scene = scenes[targetIndex];
        var (job, asset) = await ImportRealVideoAsync(
            projectId,
            sourceFilePath,
            originType,
            $"Handoff Cảnh {scene.SceneIndex}: {scene.Title}",
            providerId,
            ct);

        MediaProbeResult? probe = null;
        string? warning = null;
        if (_mediaEditor is not null)
        {
            probe = await _mediaEditor.ProbeMediaAsync(asset.FullPath, ct);
            warning = ValidateAspectRatioWarning(probe, scene.AspectRatio);
        }

        scenes[targetIndex] = scene with { VideoJobId = job.Id, UpdatedAt = DateTimeOffset.UtcNow };
        await _repo.SaveScenesAsync(projectId, scenes, ct);
        await SaveCheckpointAsync(job, $"SCENE_{scene.SceneIndex}_HANDOFF_ASSIGNED", ct);

        return (job, asset, probe, warning);
    }

    private static string? ValidateAspectRatioWarning(MediaProbeResult probe, string expectedRatio)
    {
        if (!probe.Success || probe.Width <= 0 || probe.Height <= 0)
        {
            return "Không đọc được metadata bằng FFprobe; cần kiểm tra lại định dạng clip.";
        }

        if (expectedRatio == "9:16" && probe.Width > probe.Height)
        {
            return $"Sai tỉ lệ: clip thực tế {probe.Width}x{probe.Height} (ngang) nhưng cảnh yêu cầu 9:16 (dọc).";
        }

        if (expectedRatio == "16:9" && probe.Height > probe.Width)
        {
            return $"Sai tỉ lệ: clip thực tế {probe.Width}x{probe.Height} (dọc) nhưng cảnh yêu cầu 16:9 (ngang).";
        }

        return null;
    }

    private Task SaveCheckpointAsync(VideoJob job, string step, CancellationToken ct)
    {
        var cp = new CheckpointRecord(
            Id: Guid.NewGuid().ToString("N"),
            ProjectId: job.ProjectId,
            JobId: job.Id,
            Step: step,
            PayloadJson: JsonSerializer.Serialize(new { job.Status, job.ProviderJobId, job.AssetId }),
            CreatedAt: DateTimeOffset.UtcNow);
        return _repo.SaveCheckpointAsync(cp, ct);
    }

    private static string ComputeSha256Text(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static async Task<string> ComputeFileSha256Async(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var bytes = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
