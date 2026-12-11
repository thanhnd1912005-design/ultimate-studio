using System.ComponentModel;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;

namespace UltimateStudio.Mcp;

/// <summary>
/// MCP Tools phơi bày các thao tác sản xuất video an toàn của Ultimate Studio cho Codex và MCP clients.
/// Không bao giờ trả secrets/API keys, không thực thi shell hay SQL tùy ý.
/// </summary>
[McpServerToolType]
public sealed partial class StudioMcpTools
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly McpStudioRuntime _runtime;

    public StudioMcpTools(McpStudioRuntime runtime)
    {
        _runtime = runtime;
    }

    [McpServerTool(Name = "list_templates", ReadOnly = true, Idempotent = true)]
    [Description("Lấy danh sách Production Template sẵn có trong Ultimate Studio (ví dụ: tpl-hai-cho-que, tpl-giai-thich-kien-thuc).")]
    public async Task<string> ListTemplates(CancellationToken ct = default)
    {
        await _runtime.WorkflowOrchestrator.EnsureDefaultTemplatesAsync(ct);
        var templates = await _runtime.Repository.ListTemplatesAsync(ct);
        var payload = new
        {
            success = true,
            count = templates.Count,
            templates = templates.Select(t => new
            {
                t.Id,
                t.Name,
                t.Description,
                t.ContentStyle,
                t.ScriptStructure,
                t.Language,
                t.AspectRatio,
                t.TargetDurationSec,
                t.DefaultSceneCount,
                productionMethod = t.ProductionMethod.ToString(),
                routingMode = t.RoutingMode.ToString(),
                budgetMode = t.BudgetMode.ToString(),
                t.ApprovedBudgetUsd,
                characters = t.Characters.Select(c => new
                {
                    c.Name,
                    c.Role,
                    c.AppearanceDescription,
                    c.OutfitDescription,
                    c.VoiceName
                })
            })
        };
        return SerializeSafe(payload);
    }

    [McpServerTool(Name = "create_project", ReadOnly = false, Idempotent = false)]
    [Description("Tạo project video mới (có thể áp dụng templateId, aspectRatio, targetDurationSec) và khởi tạo workflow ở chế độ nguồn CODEX.")]
    public async Task<string> CreateProject(
        [Description("Tên project, ví dụ: 'Cậu Vàng vay tiền Mực Lì'.")] string projectName,
        [Description("ID template tùy chọn, ví dụ: 'tpl-hai-cho-que'.")] string? templateId = null,
        [Description("Ý tưởng ngắn cho video.")] string? idea = null,
        [Description("Tỷ lệ khung hình: '9:16', '16:9', hoặc '1:1'.")] string aspectRatio = "9:16",
        [Description("Thời lượng mục tiêu (giây), ví dụ: 45.")] int targetDurationSec = 45,
        [Description("Số cảnh dự kiến (1-20).")] int targetSceneCount = 6,
        [Description("Chế độ thực thi: 'Review' hoặc 'Auto'. Mặc định 'Review'.")] string executionMode = "Review",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(projectName) || projectName.Trim().Length > 120)
        {
            return ErrorJson("Tên project không hợp lệ (1-120 ký tự).");
        }

        if (targetDurationSec is < 5 or > 600)
        {
            return ErrorJson("targetDurationSec phải nằm trong khoảng 5..600 giây.");
        }

        var normalizedRatio = NormalizeAspectRatio(aspectRatio);
        if (normalizedRatio is null)
        {
            return ErrorJson("aspectRatio chỉ hỗ trợ '9:16', '16:9', hoặc '1:1'.");
        }

        var mode = executionMode.Equals("Auto", StringComparison.OrdinalIgnoreCase)
            ? WorkflowExecutionMode.Auto
            : WorkflowExecutionMode.Review;

        var run = await _runtime.WorkflowOrchestrator.StartOrRunAsync(new StartCreatorWorkflowRequest(
            ExistingProjectId: null,
            ProjectName: projectName.Trim(),
            TemplateId: string.IsNullOrWhiteSpace(templateId) ? null : templateId.Trim(),
            ExecutionMode: mode,
            Idea: idea?.Trim() ?? string.Empty,
            PrewrittenScript: null,
            AspectRatio: normalizedRatio,
            TargetDurationSec: targetDurationSec,
            TargetSceneCount: Math.Clamp(targetSceneCount, 1, 20),
            VoiceName: "Fenrir",
            ScriptSource: ScriptSourceMode.Codex), ct);

        var project = await _runtime.Repository.GetProjectAsync(run.ProjectId, ct);
        var characters = await _runtime.Repository.ListCharactersAsync(run.ProjectId, ct);
        _runtime.Logger.Info($"MCP create_project đã tạo {run.ProjectId} ({projectName.Trim()}).");

        return SerializeSafe(new
        {
            success = true,
            projectId = run.ProjectId,
            runId = run.Id,
            projectName = project?.Name ?? projectName.Trim(),
            templateId = run.TemplateId,
            aspectRatio = run.AspectRatio,
            targetDurationSec = run.TargetDurationSec,
            scriptSource = run.ScriptSource.ToString(),
            charactersCount = characters.Count,
            budgetPolicy = (await _runtime.CreditManager.GetSummaryAsync(run.ProjectId, ct)).Mode.ToString()
        });
    }

    [McpServerTool(Name = "save_production_plan", ReadOnly = false, Idempotent = true)]
    [Description("Lưu kịch bản tiếng Việt, hồ sơ nhân vật cố định (Character Bible) và danh sách phân cảnh có prompt chi tiết vào project.")]
    public async Task<string> SaveProductionPlan(
        [Description("ID project đã tạo trước đó (ví dụ: proj-...).")] string projectId,
        [Description("Danh sách nhân vật (name, role, appearanceDescription, outfitDescription, voiceName).")] IReadOnlyList<ProductionPlanCharacterInput> characters,
        [Description("Danh sách các cảnh chi tiết (sceneIndex, title, visualPrompt, dialogue, speaker, durationSec, cameraMovement, actionDescription, negativePrompt, audioInstruction).")] IReadOnlyList<ProductionPlanSceneInput> scenes,
        [Description("Tóm tắt ý tưởng câu chuyện.")] string? ideaSummary = null,
        [Description("Tỷ lệ khung hình ('9:16', '16:9', '1:1').")] string? aspectRatio = null,
        [Description("Thời lượng mục tiêu (giây).")] int? targetDurationSec = null,
        [Description("Bảo toàn các asset media đã tạo trước đó nếu khớp cảnh. Mặc định true.")] bool preserveCompletedAssets = true,
        CancellationToken ct = default)
    {
        if (!IsValidIdentifier(projectId))
        {
            return ErrorJson("projectId không hợp lệ.");
        }

        if (!string.IsNullOrWhiteSpace(aspectRatio) && NormalizeAspectRatio(aspectRatio) is null)
        {
            return ErrorJson("aspectRatio chỉ hỗ trợ '9:16', '16:9', hoặc '1:1'.");
        }

        var result = await _runtime.WorkflowOrchestrator.SaveStructuredProductionPlanAsync(new SaveProductionPlanRequest(
            ProjectId: projectId.Trim(),
            SourceTag: "CODEX",
            IdeaSummary: ideaSummary,
            AspectRatio: string.IsNullOrWhiteSpace(aspectRatio) ? null : NormalizeAspectRatio(aspectRatio),
            TargetDurationSec: targetDurationSec,
            Characters: characters ?? [],
            Scenes: scenes ?? [],
            PreserveCompletedAssets: preserveCompletedAssets), ct);

        if (!result.Success)
        {
            return ErrorJson(result.ErrorMessage ?? "Không thể lưu production plan.");
        }

        return SerializeSafe(new
        {
            success = true,
            projectId = result.ProjectId,
            planVersion = result.PlanVersion,
            charactersSaved = result.CharactersSaved,
            scenesSaved = result.ScenesSaved,
            totalDurationSec = result.TotalDurationSec,
            currentStage = result.Run?.CurrentStage.ToString(),
            nextHint = "Có thể gọi get_project_status hoặc estimate_cost trước khi chạy run_stage."
        });
    }

    [McpServerTool(Name = "get_project_status", ReadOnly = true, Idempotent = true)]
    [Description("Kiểm tra tiến độ, phụ thuộc công đoạn, danh sách nhân vật, cảnh, tài nguyên media và khả năng AI hiện có của project.")]
    public async Task<string> GetProjectStatus(
        [Description("ID project cần kiểm tra.")] string projectId,
        CancellationToken ct = default)
    {
        if (!IsValidIdentifier(projectId))
        {
            return ErrorJson("projectId không hợp lệ.");
        }

        var project = await _runtime.Repository.GetProjectAsync(projectId.Trim(), ct);
        if (project is null)
        {
            return ErrorJson($"Không tìm thấy project '{projectId}'.");
        }

        var run = await _runtime.Repository.GetLatestWorkflowRunAsync(project.Id, ct);
        var characters = await _runtime.Repository.ListCharactersAsync(project.Id, ct);
        var scenes = await _runtime.Repository.ListScenesAsync(project.Id, ct);
        var assets = await _runtime.Repository.ListAssetsAsync(project.Id, ct);
        var jobs = await _runtime.Repository.ListJobsAsync(project.Id, ct);
        var budget = await _runtime.CreditManager.GetSummaryAsync(project.Id, ct);
        var ffmpeg = await _runtime.MediaEditor.GetToolStatusAsync(ct);

        var imageDecision = await _runtime.SmartRouter.SelectBestModelAsync(project.Id, ModelTaskType.ImageStoryboard, ct: ct);
        var voiceDecision = await _runtime.SmartRouter.SelectBestModelAsync(project.Id, ModelTaskType.VoiceTts, ct: ct);
        var videoDecision = await _runtime.SmartRouter.SelectBestModelAsync(project.Id, ModelTaskType.VideoGeneration, ct: ct);

        return SerializeSafe(new
        {
            success = true,
            project = new
            {
                project.Id,
                project.Name,
                project.Description,
                project.CreatedAt,
                project.UpdatedAt
            },
            workflow = run is null ? null : new
            {
                run.Id,
                mode = run.Mode.ToString(),
                scriptSource = run.ScriptSource.ToString(),
                run.PlanVersion,
                currentStage = run.CurrentStage.ToString(),
                run.IsPaused,
                run.AspectRatio,
                run.TargetDurationSec,
                run.FinalMp4AssetId,
                stages = run.Stages.Select(s => new
                {
                    stage = s.Stage.ToString(),
                    status = s.Status.ToString(),
                    s.Message,
                    s.BlockerReason,
                    s.SuggestedAction,
                    s.OutputAssetIds
                })
            },
            charactersCount = characters.Count,
            scenes = scenes.OrderBy(s => s.SceneIndex).Select(s => new
            {
                s.Id,
                s.SceneIndex,
                s.Title,
                s.Speaker,
                s.DurationSec,
                hasStoryboard = !string.IsNullOrWhiteSpace(s.StoryboardAssetId),
                hasAudio = !string.IsNullOrWhiteSpace(s.AudioAssetId),
                hasVideoJob = !string.IsNullOrWhiteSpace(s.VideoJobId)
            }),
            assets = assets.Select(a => new
            {
                a.Id,
                originType = a.OriginType.ToString(),
                a.MimeType,
                a.RelativePath,
                a.SizeBytes
            }),
            jobsCount = jobs.Count,
            pendingJobsCount = jobs.Count(j => j.Status is JobStatus.Queued or JobStatus.Running or JobStatus.Waiting or JobStatus.Retrying or JobStatus.Recovering),
            budget = new
            {
                mode = budget.Mode.ToString(),
                routingMode = budget.RoutingMode.ToString(),
                budget.ApprovedLimitUsd,
                budget.ReservedUsd,
                budget.SpentUsd,
                budget.AvailableUsd
            },
            mediaReadiness = new
            {
                ffmpegAvailable = ffmpeg.FfmpegAvailable,
                ffprobeAvailable = ffmpeg.FfprobeAvailable,
                imageSource = new { imageDecision.Allowed, imageDecision.ProviderId, imageDecision.ModelId, imageDecision.Reason },
                voiceSource = new { voiceDecision.Allowed, voiceDecision.ProviderId, voiceDecision.ModelId, voiceDecision.Reason },
                videoSource = new { videoDecision.Allowed, videoDecision.ProviderId, videoDecision.ModelId, costSource = videoDecision.CostSource.ToString(), videoDecision.Reason }
            }
        });
    }

    [McpServerTool(Name = "estimate_cost", ReadOnly = true, Idempotent = true)]
    [Description("Ước tính chi phí dự án và kiểm tra Smart Credit Policy trước khi gửi tác vụ tạo media.")]
    public async Task<string> EstimateCost(
        [Description("ID project.")] string projectId,
        [Description("Số cảnh (tùy chọn, mặc định đọc từ project).")] int? sceneCount = null,
        [Description("Thời lượng video giây (tùy chọn).")] int? durationSec = null,
        [Description("Số lần dự phòng render lại cảnh.")] int regenerationBufferCount = 1,
        CancellationToken ct = default)
    {
        if (!IsValidIdentifier(projectId))
        {
            return ErrorJson("projectId không hợp lệ.");
        }

        var project = await _runtime.Repository.GetProjectAsync(projectId.Trim(), ct);
        if (project is null)
        {
            return ErrorJson($"Không tìm thấy project '{projectId}'.");
        }

        var scenes = await _runtime.Repository.ListScenesAsync(project.Id, ct);
        var count = Math.Clamp(sceneCount ?? Math.Max(1, scenes.Count), 1, 30);
        var totalDur = Math.Clamp(durationSec ?? (scenes.Count > 0 ? scenes.Sum(s => s.DurationSec) : 45), 5, 600);
        var result = await _runtime.CreditManager.EstimateProjectCostAsync(new ProjectCostEstimateRequest(
            project.Id, totalDur, count, Math.Clamp(regenerationBufferCount, 0, 5)), ct);

        return SerializeSafe(new
        {
            success = true,
            projectId = result.ProjectId,
            sceneCount = count,
            totalDurationSec = totalDur,
            hasFreeVideoApiAvailable = result.HasFreeVideoApiAvailable,
            warningMessage = result.WarningMessage,
            options = result.Options.Select(o => new
            {
                o.TierName,
                o.Description,
                o.ScriptEstimate,
                o.ImageEstimate,
                o.VoiceEstimate,
                o.VideoEstimate,
                o.EstimatedApiUsd,
                o.FlowCreditsEstimate,
                o.UnitBreakdown,
                o.IsAllowedUnderCurrentBudget,
                o.BlockOrWarningNote
            })
        });
    }

    [McpServerTool(Name = "run_stage", ReadOnly = false, Idempotent = false)]
    [Description("Thực thi hoặc nối lại một công đoạn trong workflow ('Resume', 'Characters', 'Storyboard', 'Voice', 'Video', 'AutoEditor'). Mọi yêu cầu AI đều qua Smart Credit Manager ($0 guard).")]
    public async Task<string> RunStage(
        [Description("ID project.")] string projectId,
        [Description("Công đoạn: 'Resume', 'Script', 'Characters', 'Storyboard', 'Voice', 'Video', hoặc 'AutoEditor'.")] string stage,
        [Description("Cho phép tiếp tục nếu công đoạn đang chờ duyệt (Review). Mặc định true.")] bool approveWaitingStage = true,
        CancellationToken ct = default)
    {
        if (!IsValidIdentifier(projectId))
        {
            return ErrorJson("projectId không hợp lệ.");
        }

        var project = await _runtime.Repository.GetProjectAsync(projectId.Trim(), ct);
        if (project is null)
        {
            return ErrorJson($"Không tìm thấy project '{projectId}'.");
        }

        var run = await _runtime.Repository.GetLatestWorkflowRunAsync(project.Id, ct);
        if (run is null)
        {
            return ErrorJson("Project chưa có workflow run. Hãy gọi create_project hoặc save_production_plan trước.");
        }

        // Duplicate active job guard across app & MCP host.
        var activeJobs = (await _runtime.Repository.ListJobsAsync(project.Id, ct))
            .Where(j => j.Status is JobStatus.Queued or JobStatus.Running or JobStatus.Waiting or JobStatus.Retrying or JobStatus.Recovering)
            .ToList();
        if (activeJobs.Count > 0 && stage.Equals("Video", StringComparison.OrdinalIgnoreCase))
        {
            return ErrorJson($"Đang có {activeJobs.Count} tác vụ đang chạy cho project này (job '{activeJobs[0].Id}'). Hãy dùng get_job_status thay vì gửi trùng.");
        }

        ProductionWorkflowRun updatedRun;
        if (stage.Equals("Resume", StringComparison.OrdinalIgnoreCase))
        {
            updatedRun = await _runtime.WorkflowOrchestrator.ResumeRunAsync(run.Id, approveWaitingStage, ct);
        }
        else if (Enum.TryParse<WorkflowStageKind>(stage.Trim(), true, out var targetStage))
        {
            if (targetStage == WorkflowStageKind.Export)
            {
                return ErrorJson("Để xuất file MP4 ra ngoài, hãy gọi tool export_video sau khi AutoEditor hoàn tất.");
            }

            updatedRun = await _runtime.WorkflowOrchestrator.RetryStageAsync(run.Id, targetStage, ct);
        }
        else
        {
            return ErrorJson($"Công đoạn '{stage}' không hợp lệ. Chỉ chấp nhận: Resume, Script, Characters, Storyboard, Voice, Video, AutoEditor.");
        }

        return SerializeSafe(new
        {
            success = true,
            projectId = updatedRun.ProjectId,
            runId = updatedRun.Id,
            currentStage = updatedRun.CurrentStage.ToString(),
            isPaused = updatedRun.IsPaused,
            finalMp4AssetId = updatedRun.FinalMp4AssetId,
            stages = updatedRun.Stages.Select(s => new
            {
                stage = s.Stage.ToString(),
                status = s.Status.ToString(),
                s.Message,
                s.BlockerReason,
                s.SuggestedAction,
                s.OutputAssetIds
            })
        });
    }

    [McpServerTool(Name = "get_job_status", ReadOnly = true, Idempotent = true)]
    [Description("Kiểm tra trạng thái một job tạo media theo jobId (và đối chiếu provider nếu reconcile=true).")]
    public async Task<string> GetJobStatus(
        [Description("ID job cần kiểm tra.")] string jobId,
        [Description("ID project để xác thực phạm vi (tùy chọn).")] string? projectId = null,
        [Description("Nếu true và job đang pending/running sẽ thử reconcile an toàn.")] bool reconcile = false,
        CancellationToken ct = default)
    {
        if (!IsValidIdentifier(jobId))
        {
            return ErrorJson("jobId không hợp lệ.");
        }

        var job = await _runtime.Repository.GetJobAsync(jobId.Trim(), ct);
        if (job is null)
        {
            return ErrorJson($"Không tìm thấy job '{jobId}'.");
        }

        if (!string.IsNullOrWhiteSpace(projectId) && !job.ProjectId.Equals(projectId.Trim(), StringComparison.Ordinal))
        {
            return ErrorJson($"Job '{jobId}' không thuộc project '{projectId}'.");
        }

        if (reconcile && job.Status is JobStatus.Queued or JobStatus.Running or JobStatus.Waiting or JobStatus.Retrying or JobStatus.UnknownSubmission)
        {
            job = await _runtime.ProductionEngine.ReconcileJobAsync(job.Id, ct);
        }

        return SerializeSafe(new
        {
            success = true,
            job = new
            {
                job.Id,
                job.ProjectId,
                job.ProviderId,
                job.ModelId,
                status = job.Status.ToString(),
                errorCategory = job.ErrorCategory.ToString(),
                errorMessage = job.ErrorMessage is null ? null : LogRedactor.Redact(job.ErrorMessage),
                job.AssetId,
                job.EstimatedCost,
                job.ActualCost,
                job.CostUnit,
                job.UpdatedAt
            }
        });
    }

    [McpServerTool(Name = "cancel_job", ReadOnly = false, Idempotent = true)]
    [Description("Hủy một job đang chờ/đang chạy và hoàn trả ngân sách đã giữ (nếu có).")]
    public async Task<string> CancelJob(
        [Description("ID job cần hủy.")] string jobId,
        [Description("ID project để xác thực phạm vi (tùy chọn).")] string? projectId = null,
        CancellationToken ct = default)
    {
        if (!IsValidIdentifier(jobId))
        {
            return ErrorJson("jobId không hợp lệ.");
        }

        var existing = await _runtime.Repository.GetJobAsync(jobId.Trim(), ct);
        if (existing is null)
        {
            return ErrorJson($"Không tìm thấy job '{jobId}'.");
        }

        if (!string.IsNullOrWhiteSpace(projectId) && !existing.ProjectId.Equals(projectId.Trim(), StringComparison.Ordinal))
        {
            return ErrorJson($"Job '{jobId}' không thuộc project '{projectId}'.");
        }

        var cancelled = await _runtime.ProductionEngine.CancelJobAsync(existing.Id, ct);
        return SerializeSafe(new
        {
            success = true,
            jobId = cancelled.Id,
            projectId = cancelled.ProjectId,
            status = cancelled.Status.ToString(),
            message = cancelled.ErrorMessage
        });
    }

    [McpServerTool(Name = "export_video", ReadOnly = false, Idempotent = true)]
    [Description("Xuất file MP4 thành phẩm của project sang đường dẫn đích an toàn và kiểm tra metadata bằng FFprobe.")]
    public async Task<string> ExportVideo(
        [Description("ID project.")] string projectId,
        [Description("ID asset MP4 (tùy chọn — mặc định lấy thành phẩm FinalMp4 mới nhất của project).")] string? assetId = null,
        [Description("Đường dẫn đích .mp4 (tùy chọn — mặc định lưu vào thư mục exports của Ultimate Studio).")] string? destinationPath = null,
        CancellationToken ct = default)
    {
        if (!IsValidIdentifier(projectId))
        {
            return ErrorJson("projectId không hợp lệ.");
        }

        var project = await _runtime.Repository.GetProjectAsync(projectId.Trim(), ct);
        if (project is null)
        {
            return ErrorJson($"Không tìm thấy project '{projectId}'.");
        }

        var run = await _runtime.Repository.GetLatestWorkflowRunAsync(project.Id, ct);
        var targetAssetId = !string.IsNullOrWhiteSpace(assetId)
            ? assetId.Trim()
            : run?.FinalMp4AssetId;

        if (string.IsNullOrWhiteSpace(targetAssetId))
        {
            var assets = await _runtime.Repository.ListAssetsAsync(project.Id, ct);
            targetAssetId = assets
                .Where(a => a.MimeType.Equals("video/mp4", StringComparison.OrdinalIgnoreCase) && a.OriginType == OriginType.LocalEdited)
                .OrderByDescending(a => a.CreatedAt)
                .FirstOrDefault()?.Id;
        }

        if (string.IsNullOrWhiteSpace(targetAssetId))
        {
            return ErrorJson("Project chưa có thành phẩm MP4 nào từ Auto Editor. Hãy chạy AutoEditor (cần có clip chuyển động thật) trước khi export_video.");
        }

        var asset = await _runtime.Repository.GetAssetAsync(targetAssetId, ct);
        if (asset is null || !asset.ProjectId.Equals(project.Id, StringComparison.Ordinal))
        {
            return ErrorJson($"Asset '{targetAssetId}' không tồn tại hoặc không thuộc project '{project.Id}'.");
        }

        string safeDest;
        try
        {
            safeDest = ResolveSafeExportPath(project.Id, destinationPath);
        }
        catch (Exception ex)
        {
            return ErrorJson(ex.Message);
        }

        var exportedPath = await _runtime.ProductionEngine.ExportAssetAsync(asset.Id, safeDest, ct);
        var probe = await _runtime.MediaEditor.ProbeMediaAsync(exportedPath, ct);

        return SerializeSafe(new
        {
            success = true,
            projectId = project.Id,
            assetId = asset.Id,
            exportedPath,
            ffprobe = new
            {
                probe.Success,
                probe.DurationSeconds,
                probe.Width,
                probe.Height,
                probe.VideoCodec,
                probe.AudioCodec,
                probe.SizeBytes,
                probe.ErrorMessage
            }
        });
    }

    private string ResolveSafeExportPath(string projectId, string? requestedPath)
    {
        if (string.IsNullOrWhiteSpace(requestedPath))
        {
            return Path.Combine(_runtime.ExportsRoot, $"{projectId}_final.mp4");
        }

        if (requestedPath.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Đường dẫn export không được chứa '..'.");
        }

        var full = Path.GetFullPath(requestedPath.Trim());
        if (!full.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("File export phải có phần mở rộng .mp4.");
        }

        // Strict allowlist for MCP clients: must remain under UltimateStudio data/exports or User Documents/Videos/Workspace tmp.
        var allowedRoots = new[]
        {
            Path.GetFullPath(_runtime.DataRoot),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };

        if (!allowedRoots.Any(root => !string.IsNullOrWhiteSpace(root) && IsSubPathOf(full, root)))
        {
            throw new UnauthorizedAccessException(
                $"MCP export_video chỉ cho phép xuất vào thư mục Ultimate Studio ({_runtime.ExportsRoot}), Videos hoặc Documents.");
        }

        return full;
    }

    private static bool IsSubPathOf(string candidate, string root)
    {
        var normRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var normCandidate = Path.GetFullPath(candidate);
        return normCandidate.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeAspectRatio(string? ratio)
    {
        var r = ratio?.Trim();
        return r is "9:16" or "16:9" or "1:1" ? r : null;
    }

    private static bool IsValidIdentifier(string? id)
        => !string.IsNullOrWhiteSpace(id) && IdentifierRegex().IsMatch(id.Trim());

    private static string ErrorJson(string message)
        => SerializeSafe(new { success = false, error = LogRedactor.Redact(message) });

    private static string SerializeSafe(object payload)
        => LogRedactor.Redact(JsonSerializer.Serialize(payload, JsonOpts));

    [GeneratedRegex(@"^[a-zA-Z0-9_-]{3,64}$")]
    private static partial Regex IdentifierRegex();
}
