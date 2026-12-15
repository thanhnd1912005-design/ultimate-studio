using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;

namespace UltimateStudio.Core.Services;

public sealed partial class ProductionWorkflowOrchestrator : IProductionWorkflowOrchestrator
{
    private static readonly WorkflowStageKind[] AllStages =
    [
        WorkflowStageKind.Input,
        WorkflowStageKind.Script,
        WorkflowStageKind.Characters,
        WorkflowStageKind.Storyboard,
        WorkflowStageKind.Voice,
        WorkflowStageKind.Video,
        WorkflowStageKind.AutoEditor,
        WorkflowStageKind.Export
    ];

    private readonly IStudioRepository _repo;
    private readonly IProductionEngine _engine;
    private readonly ISmartModelRouter _router;
    private readonly ICreditManager _credits;
    private readonly IMediaEditorAdapter _mediaEditor;
    private readonly IStudioLogger _logger;

    public ProductionWorkflowOrchestrator(
        IStudioRepository repo,
        IProductionEngine engine,
        ISmartModelRouter router,
        ICreditManager credits,
        IMediaEditorAdapter mediaEditor,
        IStudioLogger logger)
    {
        _repo = repo;
        _engine = engine;
        _router = router;
        _credits = credits;
        _mediaEditor = mediaEditor;
        _logger = logger;
    }

    public async Task EnsureDefaultTemplatesAsync(CancellationToken ct = default)
    {
        var existing = await _repo.ListTemplatesAsync(ct);
        var byId = existing.ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
        var now = DateTimeOffset.UtcNow;

        if (!byId.ContainsKey("tpl-hai-cho-que"))
        {
            await _repo.SaveTemplateAsync(new ProductionTemplate(
                Id: "tpl-hai-cho-que",
                Name: "Hài chó quê",
                Description: "Video hài ngắn về 2 chú chó quê Việt Nam hành xử như người; nhân vật cố định, ưu tiên clip chuyển động thật (Video API / Flow Handoff / Import MP4).",
                ContentStyle: "Hài hước dân dã, biểu cảm nhân hóa, nhịp thoại nhanh, điện ảnh ấm áp",
                ScriptStructure: "Hook gây tò mò (4s) → Tình huống hiểu lầm → Đối đáp cao trào → Cú chốt bất ngờ",
                Language: "vi",
                AspectRatio: "9:16",
                TargetDurationSec: 36,
                DefaultSceneCount: 6,
                Characters:
                [
                    new("Cậu Vàng", "Chú chó vàng quê triết lý, nghiêm túc thái quá", "Vietnamese yellow village dog, expressive eyebrows, upright posture", "Áo bà ba nâu đất sờn vai, khăn rằn vắt cổ", "Fenrir"),
                    new("Mực Lì", "Chú chó đen lém lỉnh, chuyên phản biện tấu hài", "Black Vietnamese village dog with white paws and floppy ears, mischievous grin", "Áo sơ mi hoa cúc cũ, mũ cói nhỏ lệch một bên", "Puck")
                ],
                VisualStyle: "9:16 vertical cinematic warm village sunlight, expressive dog acting",
                VoiceSettings: "Fenrir / Puck — giọng Việt tự nhiên, nhấn nhá hài hước",
                BurnSubtitles: true,
                SubtitleStyle: "SRT viền đen rõ nét giữa dưới 9:16",
                ProductionMethod: MediaProductionMethod.RealMotionPreferred,
                BudgetMode: BudgetMode.Free,
                RoutingMode: RoutingMode.FreeMode,
                ApprovedBudgetUsd: 0m,
                IsBuiltIn: true,
                UpdatedAt: now), ct);
        }

        if (!byId.ContainsKey("tpl-giai-thich-kien-thuc"))
        {
            await _repo.SaveTemplateAsync(new ProductionTemplate(
                Id: "tpl-giai-thich-kien-thuc",
                Name: "Video giải thích kiến thức",
                Description: "Video giải thích kiến thức rõ ràng, hỗ trợ thời lượng dài tùy chỉnh; cho phép ảnh minh họa và đồ họa local tiết kiệm credit.",
                ContentStyle: "Giáo dục trực quan, súc tích, dễ hiểu, dẫn dắt logic",
                ScriptStructure: "Hook câu hỏi mở → Bối cảnh vấn đề → 3 luận điểm minh họa → Tóm tắt & CTA",
                Language: "vi",
                AspectRatio: "16:9",
                TargetDurationSec: 90,
                DefaultSceneCount: 6,
                Characters:
                [
                    new("Minh Anh (Host)", "Người dẫn chuyện / minh họa kiến thức", "Friendly young Vietnamese presenter / minimalist clean illustration character", "Áo sơ mi hoặc blazer tối giản gọn gàng", "Aoede")
                ],
                VisualStyle: "Clean editorial illustration / motion-ready visual diagram",
                VoiceSettings: "Aoede / Kore — giọng đọc chuẩn, tốc độ vừa phải",
                BurnSubtitles: true,
                SubtitleStyle: "SRT phụ đề dễ đọc",
                ProductionMethod: MediaProductionMethod.HybridGraphicsAllowed,
                BudgetMode: BudgetMode.Free,
                RoutingMode: RoutingMode.FreeMode,
                ApprovedBudgetUsd: 0m,
                IsBuiltIn: true,
                UpdatedAt: now), ct);
        }
    }

    public async Task<ProductionTemplate> DuplicateTemplateAsync(string sourceTemplateId, string newName, CancellationToken ct = default)
    {
        var src = await _repo.GetTemplateAsync(sourceTemplateId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy template '{sourceTemplateId}'.");
        if (string.IsNullOrWhiteSpace(newName))
        {
            throw new ArgumentException("Tên template mới không được để trống.", nameof(newName));
        }

        var clone = src with
        {
            Id = $"tpl-{Guid.NewGuid():N}"[..14],
            Name = newName.Trim(),
            IsBuiltIn = false,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        await _repo.SaveTemplateAsync(clone, ct);
        return clone;
    }

    public async Task<Project> CreateProjectFromTemplateAsync(
        string templateId,
        string projectName,
        int? customDurationSec = null,
        string? customAspectRatio = null,
        CancellationToken ct = default)
    {
        await EnsureDefaultTemplatesAsync(ct);
        var template = await _repo.GetTemplateAsync(templateId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy template '{templateId}'.");

        var now = DateTimeOffset.UtcNow;
        var ratio = string.IsNullOrWhiteSpace(customAspectRatio) ? template.AspectRatio : customAspectRatio.Trim();
        var dur = customDurationSec is > 0 ? customDurationSec.Value : template.TargetDurationSec;

        var project = new Project(
            Id: $"proj-{Guid.NewGuid():N}"[..14],
            Name: string.IsNullOrWhiteSpace(projectName) ? $"{template.Name} ({now:dd/MM HH:mm})" : projectName.Trim(),
            Description: $"Template: {template.Name} | {ratio} | {dur}s | {template.ProductionMethod}",
            DefaultProviderId: null,
            DefaultAccountId: null,
            CreatedAt: now,
            UpdatedAt: now);
        await _repo.SaveProjectAsync(project, ct);

        await _credits.UpdatePolicyAsync(
            project.Id,
            template.BudgetMode,
            template.ApprovedBudgetUsd,
            allowUnknownCost: false,
            ct,
            template.RoutingMode);

        foreach (var ch in template.Characters)
        {
            await _repo.SaveCharacterAsync(new CharacterProfile(
                Id: $"chr-{Guid.NewGuid():N}"[..14],
                ProjectId: project.Id,
                Name: ch.Name,
                Role: ch.Role,
                AppearanceDescription: ch.AppearanceDescription,
                OutfitDescription: ch.OutfitDescription,
                VoiceName: ch.VoiceName,
                ReferenceImageAssetId: null,
                UpdatedAt: now), ct);
        }

        return project;
    }

    public async Task<ProductionWorkflowRun> StartOrRunAsync(StartCreatorWorkflowRequest request, CancellationToken ct = default)
    {
        await EnsureDefaultTemplatesAsync(ct);
        ProductionTemplate? template = !string.IsNullOrWhiteSpace(request.TemplateId)
            ? await _repo.GetTemplateAsync(request.TemplateId, ct)
            : null;

        string projectId;
        if (!string.IsNullOrWhiteSpace(request.ExistingProjectId) &&
            await _repo.GetProjectAsync(request.ExistingProjectId, ct) is { } existingProj)
        {
            projectId = existingProj.Id;
        }
        else if (template is not null)
        {
            var proj = await CreateProjectFromTemplateAsync(template.Id, request.ProjectName, request.TargetDurationSec, request.AspectRatio, ct);
            projectId = proj.Id;
        }
        else
        {
            var nowProj = DateTimeOffset.UtcNow;
            var proj = new Project(
                $"proj-{Guid.NewGuid():N}"[..14],
                string.IsNullOrWhiteSpace(request.ProjectName) ? $"Video {nowProj:dd/MM HH:mm}" : request.ProjectName.Trim(),
                $"Creator Workflow | {request.AspectRatio} | {request.TargetDurationSec}s",
                null, null, nowProj, nowProj);
            await _repo.SaveProjectAsync(proj, ct);
            await _credits.GetOrCreatePolicyAsync(proj.Id, ct);
            projectId = proj.Id;
        }

        // Filter characters if caller specified a subset from template/project.
        if (request.SelectedCharacterNames is { Count: > 0 })
        {
            var existingChars = await _repo.ListCharactersAsync(projectId, ct);
            var keep = new HashSet<string>(request.SelectedCharacterNames, StringComparer.OrdinalIgnoreCase);
            foreach (var c in existingChars)
            {
                if (!keep.Contains(c.Name))
                {
                    await _repo.DeleteCharacterAsync(c.Id, ct);
                }
            }
        }

        var now = DateTimeOffset.UtcNow;
        var hasInput = !string.IsNullOrWhiteSpace(request.Idea) || !string.IsNullOrWhiteSpace(request.PrewrittenScript);
        var initialStages = AllStages.Select(s => new WorkflowStageState(
            Stage: s,
            Status: s == WorkflowStageKind.Input
                ? (hasInput ? WorkflowStageStatus.Completed : WorkflowStageStatus.WaitingInput)
                : WorkflowStageStatus.NotStarted,
            Message: s == WorkflowStageKind.Input
                ? (hasInput ? "Đã tiếp nhận ý tưởng / kịch bản đầu vào." : "Chờ nhập ý tưởng hoặc kịch bản.")
                : "Chưa thực thi.",
            BlockerReason: s == WorkflowStageKind.Input && !hasInput ? "Cần ý tưởng hoặc kịch bản sẵn để bắt đầu." : null,
            SuggestedAction: s == WorkflowStageKind.Input && !hasInput ? "Nhập ý tưởng hoặc dán kịch bản từ ChatGPT/Codex." : null,
            OutputAssetIds: [],
            UpdatedAt: now)).ToList();

        var run = new ProductionWorkflowRun(
            Id: $"run-{Guid.NewGuid():N}"[..14],
            ProjectId: projectId,
            TemplateId: template?.Id,
            Mode: request.ExecutionMode,
            Idea: request.Idea?.Trim() ?? string.Empty,
            ExternalScriptText: string.IsNullOrWhiteSpace(request.PrewrittenScript) ? null : request.PrewrittenScript.Trim(),
            ReferenceLink: string.IsNullOrWhiteSpace(request.ReferenceLink) ? null : request.ReferenceLink.Trim(),
            ReferenceAudioPath: string.IsNullOrWhiteSpace(request.ReferenceAudioPath) ? null : request.ReferenceAudioPath.Trim(),
            AspectRatio: string.IsNullOrWhiteSpace(request.AspectRatio) ? (template?.AspectRatio ?? "9:16") : request.AspectRatio.Trim(),
            TargetDurationSec: request.TargetDurationSec > 0 ? request.TargetDurationSec : (template?.TargetDurationSec ?? 36),
            PreferredVoice: string.IsNullOrWhiteSpace(request.VoiceName) ? "Fenrir" : request.VoiceName.Trim(),
            ProductionMethod: request.ProductionMethod ?? template?.ProductionMethod ?? MediaProductionMethod.RealMotionPreferred,
            CurrentStage: WorkflowStageKind.Script,
            IsPaused: !hasInput,
            Stages: initialStages,
            FinalMp4AssetId: null,
            CreatedAt: now,
            UpdatedAt: now,
            ScriptSource: request.ScriptSource,
            PlanVersion: 1);

        if (!string.IsNullOrWhiteSpace(run.ReferenceAudioPath) && File.Exists(run.ReferenceAudioPath))
        {
            await _engine.ImportRealAudioAsync(projectId, run.ReferenceAudioPath, "Reference audio track", ct);
        }

        await _repo.SaveWorkflowRunAsync(run, ct);
        if (!hasInput)
        {
            return run;
        }

        return await AdvanceWorkflowAsync(run, approveWaitingStage: false, ct);
    }

    public async Task<ProductionWorkflowRun> ResumeRunAsync(string runId, bool approveWaitingStage = true, CancellationToken ct = default)
    {
        var run = await _repo.GetWorkflowRunAsync(runId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy workflow run '{runId}'.");

        if (run.Stages.Any(s => s.Status == WorkflowStageStatus.Cancelled))
        {
            throw new InvalidOperationException("Workflow đã bị hủy; hãy tạo lượt chạy mới hoặc Retry công đoạn.");
        }

        return await AdvanceWorkflowAsync(run, approveWaitingStage, ct);
    }

    public async Task<ProductionWorkflowRun> RetryStageAsync(string runId, WorkflowStageKind stage, CancellationToken ct = default)
    {
        var run = await _repo.GetWorkflowRunAsync(runId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy workflow run '{runId}'.");

        var stages = run.Stages.ToList();
        var idx = stages.FindIndex(s => s.Stage == stage);
        if (idx >= 0)
        {
            stages[idx] = stages[idx] with
            {
                Status = WorkflowStageStatus.Ready,
                Message = $"Đang chuẩn bị thử lại công đoạn {stage}.",
                BlockerReason = null,
                UpdatedAt = DateTimeOffset.UtcNow
            };
        }

        run = run with { Stages = stages, CurrentStage = stage, IsPaused = false, UpdatedAt = DateTimeOffset.UtcNow };
        await _repo.SaveWorkflowRunAsync(run, ct);
        return await AdvanceWorkflowAsync(run, approveWaitingStage: true, ct);
    }

    public async Task<ProductionWorkflowRun> CancelRunAsync(string runId, CancellationToken ct = default)
    {
        var run = await _repo.GetWorkflowRunAsync(runId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy workflow run '{runId}'.");

        var now = DateTimeOffset.UtcNow;
        var stages = run.Stages.Select(s =>
            s.Status is WorkflowStageStatus.Running or WorkflowStageStatus.WaitingApproval or WorkflowStageStatus.WaitingInput or WorkflowStageStatus.Ready
                ? s with { Status = WorkflowStageStatus.Cancelled, Message = "Đã hủy bởi người dùng.", UpdatedAt = now }
                : s).ToList();

        run = run with { Stages = stages, IsPaused = true, UpdatedAt = now };
        await _repo.SaveWorkflowRunAsync(run, ct);
        return run;
    }

    public async Task<ProductionWorkflowRun> ImportExternalScriptAsync(string runId, string rawScriptOrJson, CancellationToken ct = default)
    {
        var run = await _repo.GetWorkflowRunAsync(runId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy workflow run '{runId}'.");
        if (string.IsNullOrWhiteSpace(rawScriptOrJson))
        {
            throw new ArgumentException("Nội dung kịch bản không được để trống.", nameof(rawScriptOrJson));
        }

        run = run with { ExternalScriptText = rawScriptOrJson.Trim(), UpdatedAt = DateTimeOffset.UtcNow };
        await _repo.SaveWorkflowRunAsync(run, ct);
        return await RetryStageAsync(runId, WorkflowStageKind.Script, ct);
    }

    public async Task<ProductionWorkflowRun> SetScriptSourceAsync(string runId, ScriptSourceMode sourceMode, CancellationToken ct = default)
    {
        var run = await _repo.GetWorkflowRunAsync(runId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy workflow run '{runId}'.");

        var stages = run.Stages.ToList();
        var scriptStage = GetStage(stages, WorkflowStageKind.Script);
        if (scriptStage.Status != WorkflowStageStatus.Completed)
        {
            var hint = sourceMode switch
            {
                ScriptSourceMode.Codex => "Mở Codex CLI đã kết nối MCP để tạo kịch bản & lưu qua save_production_plan.",
                ScriptSourceMode.Manual => "Dán kịch bản hoặc JSON phân cảnh vào ô nhập thủ công rồi chạy lại công đoạn Script.",
                ScriptSourceMode.GeminiApi => "Kết nối Google AI Studio API Key (Free Tier) rồi bấm Tiếp tục.",
                _ => "Dùng Gemini Free Tier nếu sẵn sàng, hoặc Codex (MCP) / nhập thủ công."
            };
            SetStage(stages, WorkflowStageKind.Script, WorkflowStageStatus.WaitingInput,
                $"Đã chuyển nguồn kịch bản sang {sourceMode} (giữ nguyên toàn bộ tài nguyên đã có).",
                null, hint);
        }

        var updated = run with
        {
            ScriptSource = sourceMode,
            Stages = stages,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        await _repo.SaveWorkflowRunAsync(updated, ct);
        return updated;
    }

    public async Task<ProductionPlanSaveResult> SaveStructuredProductionPlanAsync(
        SaveProductionPlanRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.ProjectId))
        {
            return new ProductionPlanSaveResult(false, "", 0, 0, 0, 0, null, "Thiếu ProjectId.");
        }

        var project = await _repo.GetProjectAsync(request.ProjectId, ct);
        if (project is null)
        {
            return new ProductionPlanSaveResult(false, request.ProjectId, 0, 0, 0, 0, null, $"Không tìm thấy project '{request.ProjectId}'.");
        }

        if (request.Scenes is null || request.Scenes.Count == 0)
        {
            return new ProductionPlanSaveResult(false, project.Id, 0, 0, 0, 0, null, "Production plan phải có ít nhất 1 cảnh.");
        }

        foreach (var s in request.Scenes)
        {
            if (string.IsNullOrWhiteSpace(s.Title) && string.IsNullOrWhiteSpace(s.VisualPrompt) && string.IsNullOrWhiteSpace(s.Dialogue))
            {
                return new ProductionPlanSaveResult(false, project.Id, 0, 0, 0, 0, null, $"Cảnh #{s.SceneIndex} bị trống toàn bộ nội dung.");
            }
        }

        var now = DateTimeOffset.UtcNow;
        var existingChars = (await _repo.ListCharactersAsync(project.Id, ct)).ToList();
        var charCount = 0;
        if (request.Characters is { Count: > 0 })
        {
            foreach (var ch in request.Characters)
            {
                if (string.IsNullOrWhiteSpace(ch.Name))
                {
                    continue;
                }

                var match = existingChars.FirstOrDefault(e => e.Name.Equals(ch.Name.Trim(), StringComparison.OrdinalIgnoreCase));
                var saved = new CharacterProfile(
                    Id: match?.Id ?? $"chr-{Guid.NewGuid():N}"[..14],
                    ProjectId: project.Id,
                    Name: ch.Name.Trim(),
                    Role: string.IsNullOrWhiteSpace(ch.Role) ? (match?.Role ?? "Nhân vật chính") : ch.Role.Trim(),
                    AppearanceDescription: string.IsNullOrWhiteSpace(ch.AppearanceDescription) ? (match?.AppearanceDescription ?? "") : ch.AppearanceDescription.Trim(),
                    OutfitDescription: string.IsNullOrWhiteSpace(ch.OutfitDescription) ? (match?.OutfitDescription ?? "") : ch.OutfitDescription.Trim(),
                    VoiceName: string.IsNullOrWhiteSpace(ch.VoiceName) ? (match?.VoiceName ?? "Fenrir") : ch.VoiceName.Trim(),
                    ReferenceImageAssetId: match?.ReferenceImageAssetId,
                    UpdatedAt: now);
                await _repo.SaveCharacterAsync(saved, ct);
                charCount++;
            }
        }
        else
        {
            charCount = existingChars.Count;
        }

        var existingScenes = (await _repo.ListScenesAsync(project.Id, ct)).OrderBy(s => s.SceneIndex).ToList();
        var newScenes = new List<SceneDraft>(request.Scenes.Count);
        var orderIdx = 1;
        foreach (var input in request.Scenes.OrderBy(s => s.SceneIndex))
        {
            var matched = request.PreserveCompletedAssets
                ? existingScenes.FirstOrDefault(e => e.SceneIndex == (input.SceneIndex > 0 ? input.SceneIndex : orderIdx))
                : null;
            var dur = Math.Clamp(input.DurationSec <= 0 ? 6 : input.DurationSec, 2, 120);
            newScenes.Add(new SceneDraft(
                Id: matched?.Id ?? $"scn-{Guid.NewGuid():N}"[..14],
                ProjectId: project.Id,
                SceneIndex: input.SceneIndex > 0 ? input.SceneIndex : orderIdx,
                Title: string.IsNullOrWhiteSpace(input.Title) ? $"Cảnh {orderIdx}" : input.Title.Trim(),
                VisualPrompt: string.IsNullOrWhiteSpace(input.VisualPrompt) ? (input.Dialogue?.Trim() ?? string.Empty) : input.VisualPrompt.Trim(),
                Dialogue: input.Dialogue?.Trim() ?? string.Empty,
                Speaker: string.IsNullOrWhiteSpace(input.Speaker) ? "Narrator" : input.Speaker.Trim(),
                DurationSec: dur,
                StoryboardAssetId: matched?.StoryboardAssetId,
                VideoJobId: matched?.VideoJobId,
                AudioAssetId: matched?.AudioAssetId,
                UpdatedAt: now,
                CameraMovement: input.CameraMovement?.Trim(),
                ActionDescription: input.ActionDescription?.Trim(),
                NegativePrompt: input.NegativePrompt?.Trim(),
                AudioInstruction: input.AudioInstruction?.Trim(),
                AspectRatio: string.IsNullOrWhiteSpace(request.AspectRatio) ? (matched?.AspectRatio ?? "9:16") : request.AspectRatio.Trim()));
            orderIdx++;
        }

        await _repo.SaveScenesAsync(project.Id, newScenes, ct);
        var totalDur = request.TargetDurationSec is > 0 ? request.TargetDurationSec.Value : newScenes.Sum(s => s.DurationSec);

        var run = await _repo.GetLatestWorkflowRunAsync(project.Id, ct);
        var nextVersion = (run?.PlanVersion ?? 0) + 1;
        var srcMode = string.Equals(request.SourceTag, "CODEX", StringComparison.OrdinalIgnoreCase)
            ? ScriptSourceMode.Codex
            : string.Equals(request.SourceTag, "GEMINI_API", StringComparison.OrdinalIgnoreCase)
                ? ScriptSourceMode.GeminiApi
                : ScriptSourceMode.Manual;

        var stages = run?.Stages.ToList() ?? AllStages.Select(s => new WorkflowStageState(
            s, WorkflowStageStatus.NotStarted, "Chưa thực thi.", null, null, [], now)).ToList();

        SetStage(stages, WorkflowStageKind.Input, WorkflowStageStatus.Completed,
            $"Đã nhận ý tưởng & kế hoạch từ {request.SourceTag}.", null, null);
        SetStage(stages, WorkflowStageKind.Script, WorkflowStageStatus.Completed,
            $"Đã lưu {newScenes.Count} cảnh ({newScenes.Sum(s => s.DurationSec)}s) từ {request.SourceTag}.", null, null);
        SetStage(stages, WorkflowStageKind.Characters, WorkflowStageStatus.Completed,
            $"Đã lưu {charCount} hồ sơ nhân vật.", null, null);

        var updatedRun = run is not null
            ? run with
            {
                Idea = string.IsNullOrWhiteSpace(request.IdeaSummary) ? run.Idea : request.IdeaSummary.Trim(),
                AspectRatio = string.IsNullOrWhiteSpace(request.AspectRatio) ? run.AspectRatio : request.AspectRatio.Trim(),
                TargetDurationSec = totalDur,
                ScriptSource = srcMode,
                PlanVersion = nextVersion,
                CurrentStage = WorkflowStageKind.Storyboard,
                IsPaused = true,
                Stages = stages,
                UpdatedAt = now
            }
            : new ProductionWorkflowRun(
                Id: $"run-{Guid.NewGuid():N}"[..14],
                ProjectId: project.Id,
                TemplateId: null,
                Mode: WorkflowExecutionMode.Review,
                Idea: request.IdeaSummary?.Trim() ?? project.Description,
                ExternalScriptText: null,
                ReferenceLink: null,
                ReferenceAudioPath: null,
                AspectRatio: string.IsNullOrWhiteSpace(request.AspectRatio) ? "9:16" : request.AspectRatio.Trim(),
                TargetDurationSec: totalDur,
                PreferredVoice: "Fenrir",
                ProductionMethod: MediaProductionMethod.RealMotionPreferred,
                CurrentStage: WorkflowStageKind.Storyboard,
                IsPaused: true,
                Stages: stages,
                FinalMp4AssetId: null,
                CreatedAt: now,
                UpdatedAt: now,
                ScriptSource: srcMode,
                PlanVersion: nextVersion);

        await _repo.SaveWorkflowRunAsync(updatedRun, ct);
        _logger.Info($"Đã lưu production plan v{nextVersion} ({newScenes.Count} cảnh, {charCount} nhân vật) cho project {project.Id} từ {request.SourceTag}.");
        return new ProductionPlanSaveResult(true, project.Id, nextVersion, charCount, newScenes.Count, newScenes.Sum(s => s.DurationSec), updatedRun);
    }

    public async Task<(ProductionWorkflowRun Run, AssetRecord Asset)> ImportExternalMediaAssetAsync(
        string runId,
        WorkflowStageKind targetStage,
        string filePath,
        string? targetSceneId = null,
        CancellationToken ct = default)
    {
        var run = await _repo.GetWorkflowRunAsync(runId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy workflow run '{runId}'.");

        AssetRecord asset;
        var scenes = (await _repo.ListScenesAsync(run.ProjectId, ct)).ToList();

        switch (targetStage)
        {
            case WorkflowStageKind.Storyboard:
                asset = await _engine.ImportRealImageAsync(run.ProjectId, filePath, $"External storyboard ({targetSceneId ?? "general"})", ct);
                if (!string.IsNullOrWhiteSpace(targetSceneId))
                {
                    var sIdx = scenes.FindIndex(s => s.Id == targetSceneId);
                    if (sIdx >= 0)
                    {
                        scenes[sIdx] = scenes[sIdx] with { StoryboardAssetId = asset.Id, UpdatedAt = DateTimeOffset.UtcNow };
                        await _repo.SaveScenesAsync(run.ProjectId, scenes, ct);
                    }
                }
                break;

            case WorkflowStageKind.Voice:
                asset = await _engine.ImportRealAudioAsync(run.ProjectId, filePath, $"External audio ({targetSceneId ?? "voice"})", ct);
                if (!string.IsNullOrWhiteSpace(targetSceneId))
                {
                    var sIdx = scenes.FindIndex(s => s.Id == targetSceneId);
                    if (sIdx >= 0)
                    {
                        scenes[sIdx] = scenes[sIdx] with { AudioAssetId = asset.Id, UpdatedAt = DateTimeOffset.UtcNow };
                        await _repo.SaveScenesAsync(run.ProjectId, scenes, ct);
                    }
                }
                break;

            case WorkflowStageKind.Video:
                if (!string.IsNullOrWhiteSpace(targetSceneId))
                {
                    var (_, vAsset, _, _) = await _engine.ImportSceneVideoHandoffAsync(
                        run.ProjectId, targetSceneId, filePath, OriginType.ImportedLocal, "local_import", ct);
                    asset = vAsset;
                }
                else
                {
                    var (_, vAsset) = await _engine.ImportRealVideoAsync(
                        run.ProjectId, filePath, OriginType.ImportedLocal, "External motion clip", "local_import", ct);
                    asset = vAsset;
                }
                break;

            default:
                throw new InvalidOperationException($"Không hỗ trợ import file cho công đoạn {targetStage}.");
        }

        // Mark imported stage ready/re-evaluate pipeline from that stage.
        var updatedRun = await RetryStageAsync(runId, targetStage, ct);
        return (updatedRun, asset);
    }

    private async Task<ProductionWorkflowRun> AdvanceWorkflowAsync(
        ProductionWorkflowRun run,
        bool approveWaitingStage,
        CancellationToken ct)
    {
        var stages = run.Stages.ToList();
        var template = !string.IsNullOrWhiteSpace(run.TemplateId) ? await _repo.GetTemplateAsync(run.TemplateId, ct) : null;

        // 1. SCRIPT STAGE
        if (NeedExecution(stages, WorkflowStageKind.Script, approveWaitingStage))
        {
            run = await ExecuteScriptStageAsync(run, stages, template, ct);
            await _repo.SaveWorkflowRunAsync(run, ct);
            if (ShouldStopBeforeNext(stages, WorkflowStageKind.Script, run.Mode))
            {
                return await SavePausedAsync(run, WorkflowStageKind.Script, ct);
            }
        }
        else if (GetStatus(stages, WorkflowStageKind.Script) is WorkflowStageStatus.WaitingApproval && approveWaitingStage)
        {
            SetStage(stages, WorkflowStageKind.Script, WorkflowStageStatus.Completed, "Người dùng đã duyệt kịch bản & phân cảnh.", null, null);
        }

        // Script is a mandatory dependency for downstream stages.
        if (GetStatus(stages, WorkflowStageKind.Script) != WorkflowStageStatus.Completed)
        {
            return await SavePausedAsync(run, WorkflowStageKind.Script, ct);
        }

        // 2. CHARACTERS STAGE
        if (NeedExecution(stages, WorkflowStageKind.Characters, approveWaitingStage))
        {
            await ExecuteCharactersStageAsync(run, stages, template, ct);
        }

        // 3. STORYBOARD STAGE (Independent of Voice/Video; reuses existing images if present)
        if (NeedExecution(stages, WorkflowStageKind.Storyboard, approveWaitingStage))
        {
            await ExecuteStoryboardStageAsync(run, stages, ct);
        }

        // 4. VOICE STAGE (Independent of Storyboard/Video; reuses existing WAV/MP3 if present)
        if (NeedExecution(stages, WorkflowStageKind.Voice, approveWaitingStage))
        {
            await ExecuteVoiceStageAsync(run, stages, ct);
        }

        // 5. VIDEO STAGE (Requires real motion clips — either API-generated or Imported/Flow Handoff; NEVER fake static image as motion!)
        if (NeedExecution(stages, WorkflowStageKind.Video, approveWaitingStage))
        {
            await ExecuteVideoStageAsync(run, stages, ct);
        }

        if (run.Mode == WorkflowExecutionMode.Review && !approveWaitingStage &&
            GetStatus(stages, WorkflowStageKind.Video) == WorkflowStageStatus.Completed &&
            GetStatus(stages, WorkflowStageKind.AutoEditor) == WorkflowStageStatus.NotStarted)
        {
            SetStage(stages, WorkflowStageKind.AutoEditor, WorkflowStageStatus.WaitingApproval,
                "Sẵn sàng dựng MP4 (Chế độ Review: kiểm tra lại clip/audio rồi bấm Tiếp tục).",
                null, "Bấm Tiếp tục (Resume) để FFmpeg ghép và xuất MP4.");
            return await SavePausedAsync(run with { Stages = stages }, WorkflowStageKind.AutoEditor, ct);
        }

        // 6 & 7. AUTO EDITOR & EXPORT (Mandatory dependency: real video clip(s) + FFmpeg)
        if (GetStatus(stages, WorkflowStageKind.Video) == WorkflowStageStatus.Completed)
        {
            run = await ExecuteAutoEditorAndExportAsync(run, stages, template, ct);
        }
        else
        {
            SetStage(stages, WorkflowStageKind.AutoEditor, WorkflowStageStatus.Blocked,
                "Chưa thể dựng timeline vì công đoạn Video chưa có clip chuyển động hợp lệ.",
                GetStage(stages, WorkflowStageKind.Video).BlockerReason ?? "Thiếu clip video nguồn.",
                "Nhập file MP4 thật / hoàn thành Google Flow Handoff rồi bấm Tiếp tục.");
            SetStage(stages, WorkflowStageKind.Export, WorkflowStageStatus.NotStarted, "Chờ Auto Editor hoàn tất.", null, null);
        }

        var nextPending = stages.FirstOrDefault(s => s.Status != WorkflowStageStatus.Completed)?.Stage ?? WorkflowStageKind.Export;
        var paused = stages.Any(s => s.Status is WorkflowStageStatus.WaitingApproval or WorkflowStageStatus.WaitingInput or WorkflowStageStatus.Blocked or WorkflowStageStatus.Failed);
        run = run with
        {
            Stages = stages,
            CurrentStage = nextPending,
            IsPaused = paused,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        await _repo.SaveWorkflowRunAsync(run, ct);
        return run;
    }

    private async Task<ProductionWorkflowRun> ExecuteScriptStageAsync(
        ProductionWorkflowRun run,
        List<WorkflowStageState> stages,
        ProductionTemplate? template,
        CancellationToken ct)
    {
        SetStage(stages, WorkflowStageKind.Script, WorkflowStageStatus.Running, "Đang xử lý kịch bản & phân cảnh...", null, null);
        await _repo.SaveWorkflowRunAsync(run with { Stages = stages }, ct);

        // A. Use prewritten / externally imported script (ChatGPT, Codex, or manual text) — works with ZERO API key!
        if (!string.IsNullOrWhiteSpace(run.ExternalScriptText))
        {
            var scenes = ParseExternalScriptToScenes(run.ProjectId, run.ExternalScriptText, run.AspectRatio, run.TargetDurationSec);
            await _repo.SaveScenesAsync(run.ProjectId, scenes, ct);
            var status = run.Mode == WorkflowExecutionMode.Review ? WorkflowStageStatus.WaitingApproval : WorkflowStageStatus.Completed;
            SetStage(stages, WorkflowStageKind.Script, status,
                $"Đã nạp {scenes.Count} cảnh từ kịch bản nhập sẵn ({scenes.Sum(s => s.DurationSec)}s).",
                null,
                run.Mode == WorkflowExecutionMode.Review ? "Kiểm tra phân cảnh và bấm Duyệt & Tiếp tục." : null);
            return run with { Stages = stages };
        }

        // B. Reuse existing scenes if already stored in project (e.g., Codex MCP save_production_plan or resume).
        var existingScenes = await _repo.ListScenesAsync(run.ProjectId, ct);
        if (existingScenes.Count > 0)
        {
            var status = run.Mode == WorkflowExecutionMode.Review ? WorkflowStageStatus.WaitingApproval : WorkflowStageStatus.Completed;
            SetStage(stages, WorkflowStageKind.Script, status,
                $"Tái sử dụng {existingScenes.Count} phân cảnh đã lưu trong dự án ({run.ScriptSource}).",
                null,
                run.Mode == WorkflowExecutionMode.Review ? "Duyệt phân cảnh và bấm Tiếp tục." : null);
            return run with { Stages = stages };
        }

        // C. Explicit Codex or Manual mode without pre-saved plan -> return WAITING_INPUT cleanly (no infinite wait).
        if (run.ScriptSource == ScriptSourceMode.Codex)
        {
            SetStage(stages, WorkflowStageKind.Script, WorkflowStageStatus.WaitingInput,
                "Đang chờ Codex (ChatGPT Account qua MCP) gửi kịch bản & phân cảnh.",
                "Chưa có production plan từ Codex.",
                "Mở Codex CLI đã kết nối MCP server `ultimate_studio` và yêu cầu Codex lưu kịch bản bằng `save_production_plan`.");
            return run with { Stages = stages };
        }

        if (run.ScriptSource == ScriptSourceMode.Manual)
        {
            SetStage(stages, WorkflowStageKind.Script, WorkflowStageStatus.WaitingInput,
                "Đang chờ nhập kịch bản thủ công (MANUAL).",
                "Chưa nhập kịch bản.",
                "Dán kịch bản hoặc JSON phân cảnh vào Creator rồi bấm Nạp kịch bản.");
            return run with { Stages = stages };
        }

        // D. AUTO or GEMINI_API -> query SmartModelRouter (strictly respects $0 budget & FREE_MODE).
        var decision = await _router.SelectBestModelAsync(run.ProjectId, ModelTaskType.ScriptPrompt, ct: ct);
        if (!decision.Allowed || string.IsNullOrWhiteSpace(decision.ProviderId) || string.IsNullOrWhiteSpace(decision.ModelId) || string.IsNullOrWhiteSpace(decision.AccountId))
        {
            var hint = run.ScriptSource == ScriptSourceMode.Auto
                ? "Kết nối Google AI Studio API Key (1 key miễn phí) trong Tài khoản & Credit, hoặc dán kịch bản thủ công."
                : "Kết nối Google AI Studio API Key (Free Tier) trong Tài khoản & Credit để sinh kịch bản tự động.";
            SetStage(stages, WorkflowStageKind.Script, WorkflowStageStatus.WaitingInput,
                "Thiếu Google AI Studio API Key (giữ an toàn ở ngân sách $0).",
                decision.Reason,
                hint);
            return run with { Stages = stages };
        }

        var sceneCount = Math.Clamp((int)Math.Round(run.TargetDurationSec / 6.0), 2, 20);
        var scriptRes = await _engine.RunScriptStageAsync(new ScriptGenerationRequest(
            run.ProjectId, decision.ProviderId, decision.ModelId, decision.AccountId,
            run.Idea, template?.ContentStyle ?? "Sinh động, ngắn gọn", sceneCount, template?.Language ?? "vi"), ct);

        if (!scriptRes.Success)
        {
            SetStage(stages, WorkflowStageKind.Script, WorkflowStageStatus.Failed,
                "Sinh kịch bản AI thất bại.", scriptRes.ErrorMessage,
                "Kiểm tra API key/quota hoặc nhập kịch bản thủ công từ ChatGPT/Codex.");
            return run with { Stages = stages };
        }

        var nextSt = run.Mode == WorkflowExecutionMode.Review ? WorkflowStageStatus.WaitingApproval : WorkflowStageStatus.Completed;
        SetStage(stages, WorkflowStageKind.Script, nextSt,
            $"AI ({decision.ModelId}) đã tạo {scriptRes.Scenes.Count} cảnh.",
            null,
            run.Mode == WorkflowExecutionMode.Review ? "Duyệt phân cảnh và bấm Tiếp tục." : null);
        return run with { Stages = stages };
    }

    private async Task ExecuteCharactersStageAsync(
        ProductionWorkflowRun run,
        List<WorkflowStageState> stages,
        ProductionTemplate? template,
        CancellationToken ct)
    {
        var chars = await _repo.ListCharactersAsync(run.ProjectId, ct);
        if (chars.Count == 0 && template is { Characters.Count: > 0 })
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var c in template.Characters)
            {
                await _repo.SaveCharacterAsync(new CharacterProfile(
                    $"chr-{Guid.NewGuid():N}"[..14], run.ProjectId, c.Name, c.Role,
                    c.AppearanceDescription, c.OutfitDescription, c.VoiceName, null, now), ct);
            }

            chars = await _repo.ListCharactersAsync(run.ProjectId, ct);
        }

        SetStage(stages, WorkflowStageKind.Characters, WorkflowStageStatus.Completed,
            chars.Count > 0 ? $"Đã thiết lập {chars.Count} hồ sơ nhân vật cố định." : "Không yêu cầu nhân vật riêng (Narrator).",
            null, null);
    }

    private async Task ExecuteStoryboardStageAsync(
        ProductionWorkflowRun run,
        List<WorkflowStageState> stages,
        CancellationToken ct)
    {
        var assets = await _repo.ListAssetsAsync(run.ProjectId, ct);
        var images = assets.Where(a => a.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)).ToList();
        if (images.Count > 0)
        {
            SetStage(stages, WorkflowStageKind.Storyboard, WorkflowStageStatus.Completed,
                $"Tái sử dụng {images.Count} ảnh storyboard/nhân vật hiện có.",
                null, null, images.Select(i => i.Id).ToList());
            return;
        }

        var decision = await _router.SelectBestModelAsync(run.ProjectId, ModelTaskType.ImageStoryboard, ct: ct);
        if (!decision.Allowed || string.IsNullOrWhiteSpace(decision.ProviderId) || string.IsNullOrWhiteSpace(decision.ModelId) || string.IsNullOrWhiteSpace(decision.AccountId))
        {
            // Nếu đã cấu hình Gemini API (chế độ Gemini-first), Cloudflare chỉ là tùy chọn — không chặn hoặc bắt người dùng kết nối Cloudflare!
            var geminiDecision = await _router.SelectBestModelAsync(run.ProjectId, ModelTaskType.ScriptPrompt, ct: ct);
            if (geminiDecision.Allowed)
            {
                SetStage(stages, WorkflowStageKind.Storyboard, WorkflowStageStatus.Completed,
                    "Bỏ qua ảnh Storyboard Cloudflare (tùy chọn; tiếp tục quy trình Gemini-First).",
                    null, null);
                return;
            }

            SetStage(stages, WorkflowStageKind.Storyboard, WorkflowStageStatus.WaitingInput,
                "Tùy chọn: chưa cấu hình ảnh tham chiếu / Cloudflare FLUX (không bắt buộc khi dùng Gemini-First).",
                decision.Reason,
                "Kết nối Gemini API hoặc Cloudflare FLUX (tùy chọn), hay nhập ảnh PNG/JPG ngoài.");
            return;
        }

        // Generate 1 key storyboard/character image conservatively via Free Tier FLUX.
        var scenes = await _repo.ListScenesAsync(run.ProjectId, ct);
        var firstPrompt = scenes.FirstOrDefault()?.VisualPrompt ?? run.Idea;
        var res = await _engine.RunImageStageAsync(new ImageGenerationRequest(
            run.ProjectId, decision.ProviderId, decision.ModelId, decision.AccountId, firstPrompt, 4, null, scenes.FirstOrDefault()?.Id), ct);
        if (res.Success && res.Asset is not null)
        {
            SetStage(stages, WorkflowStageKind.Storyboard, WorkflowStageStatus.Completed,
                $"Đã tạo ảnh storyboard bằng {decision.ModelId}.",
                null, null, [res.Asset.Id]);
        }
        else
        {
            SetStage(stages, WorkflowStageKind.Storyboard, WorkflowStageStatus.Failed,
                "Tạo ảnh FLUX thất bại.", res.ErrorMessage, "Import ảnh ngoài hoặc kiểm tra tài khoản Cloudflare.");
        }
    }

    private async Task ExecuteVoiceStageAsync(
        ProductionWorkflowRun run,
        List<WorkflowStageState> stages,
        CancellationToken ct)
    {
        var assets = await _repo.ListAssetsAsync(run.ProjectId, ct);
        var audios = assets.Where(a => a.MimeType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)).ToList();
        if (audios.Count > 0)
        {
            SetStage(stages, WorkflowStageKind.Voice, WorkflowStageStatus.Completed,
                $"Tái sử dụng {audios.Count} file âm thanh/giọng nói hiện có.",
                null, null, audios.Select(a => a.Id).ToList());
            return;
        }

        var decision = await _router.SelectBestModelAsync(run.ProjectId, ModelTaskType.VoiceTts, ct: ct);
        if (!decision.Allowed || string.IsNullOrWhiteSpace(decision.ProviderId) || string.IsNullOrWhiteSpace(decision.ModelId) || string.IsNullOrWhiteSpace(decision.AccountId))
        {
            SetStage(stages, WorkflowStageKind.Voice, WorkflowStageStatus.WaitingInput,
                "Thiếu Google AI Studio TTS key cho lồng tiếng AI.",
                decision.Reason,
                "Import file WAV/MP3 có sẵn từ bên ngoài hoặc kết nối Google AI Studio Key.");
            return;
        }

        var scenes = (await _repo.ListScenesAsync(run.ProjectId, ct)).OrderBy(s => s.SceneIndex).ToList();
        var chars = await _repo.ListCharactersAsync(run.ProjectId, ct);
        var dialogueScenes = scenes.Where(s => !string.IsNullOrWhiteSpace(s.Dialogue)).ToList();

        string ResolveVoiceForSpeaker(string speaker)
        {
            var match = chars.FirstOrDefault(c => c.Name.Equals(speaker, StringComparison.OrdinalIgnoreCase));
            return !string.IsNullOrWhiteSpace(match?.VoiceName) ? match.VoiceName : run.PreferredVoice;
        }

        var distinctVoices = dialogueScenes
            .Select(s => ResolveVoiceForSpeaker(s.Speaker))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Nếu có nhiều giọng nhân vật khác nhau và <= 6 cảnh có thoại, tạo WAV riêng theo từng giọng (có SHA-256 cache từng câu) để hội thoại sinh động, phân biệt nhân vật!
        if (dialogueScenes.Count is > 1 and <= 6 && distinctVoices.Count > 1)
        {
            var generatedIds = new List<string>();
            for (var i = 0; i < scenes.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(scenes[i].Dialogue)) continue;
                var voice = ResolveVoiceForSpeaker(scenes[i].Speaker);
                var lineRes = await _engine.RunVoiceStageAsync(new TtsGenerationRequest(
                    run.ProjectId,
                    decision.ProviderId,
                    decision.ModelId,
                    decision.AccountId,
                    scenes[i].Dialogue,
                    voice,
                    scenes[i].AudioInstruction,
                    scenes[i].Id), ct);

                if (!lineRes.Success || lineRes.Asset is null)
                {
                    SetStage(stages, WorkflowStageKind.Voice, WorkflowStageStatus.Failed,
                        $"Tạo giọng AI cảnh #{scenes[i].SceneIndex} ({voice}) thất bại.",
                        lineRes.ErrorMessage,
                        "Kiểm tra hạn mức Gemini TTS (~10 RPD) hoặc import file WAV.");
                    return;
                }

                scenes[i] = scenes[i] with { AudioAssetId = lineRes.Asset.Id, UpdatedAt = DateTimeOffset.UtcNow };
                generatedIds.Add(lineRes.Asset.Id);
            }

            await _repo.SaveScenesAsync(run.ProjectId, scenes, ct);
            SetStage(stages, WorkflowStageKind.Voice, WorkflowStageStatus.Completed,
                $"Đã tạo {generatedIds.Count} đoạn giọng AI đa nhân vật ({string.Join(", ", distinctVoices)}) bằng {decision.ModelId}.",
                null, null, generatedIds);
            return;
        }

        var combinedDialogue = string.Join(" ", dialogueScenes.Select(s => s.Dialogue));
        if (string.IsNullOrWhiteSpace(combinedDialogue))
        {
            combinedDialogue = run.Idea;
        }

        var ttsRes = await _engine.RunVoiceStageAsync(new TtsGenerationRequest(
            run.ProjectId, decision.ProviderId, decision.ModelId, decision.AccountId, combinedDialogue, run.PreferredVoice), ct);
        if (ttsRes.Success && ttsRes.Asset is not null)
        {
            SetStage(stages, WorkflowStageKind.Voice, WorkflowStageStatus.Completed,
                $"Đã tạo giọng AI WAV bằng {decision.ModelId}{(ttsRes.FromCache ? " (Cache 0 RPD)" : "")}.",
                null, null, [ttsRes.Asset.Id]);
        }
        else
        {
            SetStage(stages, WorkflowStageKind.Voice, WorkflowStageStatus.Failed,
                "Tạo giọng AI thất bại.", ttsRes.ErrorMessage, "Import file WAV hoặc kiểm tra hạn mức Gemini TTS (~10 RPD).");
        }
    }

    private async Task ExecuteVideoStageAsync(
        ProductionWorkflowRun run,
        List<WorkflowStageState> stages,
        CancellationToken ct)
    {
        var assets = await _repo.ListAssetsAsync(run.ProjectId, ct);
        var realClips = assets.Where(a =>
            a.MimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) &&
            a.OriginType != OriginType.LocalEdited).ToList();

        if (realClips.Count > 0)
        {
            var hasApi = realClips.Any(c => c.OriginType == OriginType.ApiGenerated);
            var label = hasApi
                ? $"Đã có {realClips.Count} clip tạo qua Video API."
                : $"Sử dụng {realClips.Count} clip chuyển động thật đã nhập (Imported/Handoff — KHÔNG phải Automated AI Video API).";
            SetStage(stages, WorkflowStageKind.Video, WorkflowStageStatus.Completed,
                label, null, null, realClips.Select(c => c.Id).ToList());
            return;
        }

        var decision = await _router.SelectBestModelAsync(run.ProjectId, ModelTaskType.VideoGeneration, ct: ct);
        if (!decision.Allowed || decision.CostSource == CostSourceType.Handoff)
        {
            SetStage(stages, WorkflowStageKind.Video, WorkflowStageStatus.WaitingInput,
                "Chưa có nguồn Automated Video API khả dụng ở ngân sách $0.",
                decision.Reason,
                "Mở Google Flow (Assisted Handoff) hoặc bấm 'Import MP4 thật' cho từng cảnh.");
            return;
        }

        SetStage(stages, WorkflowStageKind.Video, WorkflowStageStatus.WaitingInput,
            $"Sẵn sàng Video API ({decision.ModelId}); hãy gửi từng cảnh hoặc Import MP4 thật.",
            null,
            "Gửi job trên Video PRO hoặc Import clip MP4 thật.");
    }

    private async Task<ProductionWorkflowRun> ExecuteAutoEditorAndExportAsync(
        ProductionWorkflowRun run,
        List<WorkflowStageState> stages,
        ProductionTemplate? template,
        CancellationToken ct)
    {
        SetStage(stages, WorkflowStageKind.AutoEditor, WorkflowStageStatus.Running, "Đang ghép timeline & phụ đề bằng FFmpeg...", null, null);
        var assets = await _repo.ListAssetsAsync(run.ProjectId, ct);
        var scenes = await _repo.ListScenesAsync(run.ProjectId, ct);

        var videoAssets = assets.Where(a =>
            a.MimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) &&
            a.OriginType != OriginType.LocalEdited).ToList();
        var audioAssets = assets.Where(a => a.MimeType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)).ToList();

        // Preserve scene order for clips assigned to scenes, then fallback to remaining clips.
        var jobsById = (await _repo.ListJobsAsync(run.ProjectId, ct)).ToDictionary(j => j.Id, StringComparer.OrdinalIgnoreCase);
        var orderedVideoIds = new List<string>();
        foreach (var s in scenes.OrderBy(x => x.SceneIndex))
        {
            if (!string.IsNullOrWhiteSpace(s.VideoJobId) &&
                jobsById.TryGetValue(s.VideoJobId, out var j) &&
                !string.IsNullOrWhiteSpace(j.AssetId) &&
                !orderedVideoIds.Contains(j.AssetId))
            {
                orderedVideoIds.Add(j.AssetId);
            }
        }
        foreach (var v in videoAssets)
        {
            if (!orderedVideoIds.Contains(v.Id))
            {
                orderedVideoIds.Add(v.Id);
            }
        }

        var orderedAudioIds = new List<string>();
        foreach (var s in scenes.OrderBy(x => x.SceneIndex))
        {
            if (!string.IsNullOrWhiteSpace(s.AudioAssetId) &&
                audioAssets.Any(a => a.Id == s.AudioAssetId) &&
                !orderedAudioIds.Contains(s.AudioAssetId))
            {
                orderedAudioIds.Add(s.AudioAssetId);
            }
        }
        foreach (var a in audioAssets)
        {
            if (!orderedAudioIds.Contains(a.Id))
            {
                orderedAudioIds.Add(a.Id);
            }
        }

        // Đo thời lượng audio thực tế bằng FFprobe để căn timing SRT chuẩn xác (học hỏi từ video-ai-tools).
        double totalAudioDurSec = 0;
        var assetsById = audioAssets.ToDictionary(a => a.Id);
        foreach (var aid in orderedAudioIds)
        {
            if (assetsById.TryGetValue(aid, out var audioAsset))
            {
                var probe = await _mediaEditor.ProbeMediaAsync(audioAsset.FullPath, ct);
                if (probe.Success && probe.DurationSeconds > 0)
                {
                    totalAudioDurSec += probe.DurationSeconds;
                }
            }
        }

        var srt = (template?.BurnSubtitles ?? true) ? BuildSrtFromScenes(scenes, totalAudioDurSec > 0 ? totalAudioDurSec : null) : null;
        var (tw, th) = run.AspectRatio switch
        {
            "16:9" => (1280, 720),
            "1:1" => (1080, 1080),
            _ => (720, 1280)
        };

        var editRes = await _engine.RunAutoEditStageAsync(new MediaEditRequest(
            ProjectId: run.ProjectId,
            VideoAssetIds: orderedVideoIds,
            AudioAssetIds: orderedAudioIds,
            OutputFileName: $"creator_{run.ProjectId}.mp4",
            SubtitleSrtContent: srt,
            BgmAudioAssetId: null,
            VoiceVolume: 1.0,
            BgmVolume: 0.25,
            TargetWidth: tw,
            TargetHeight: th), ct);

        if (!editRes.Success || editRes.OutputAsset is null)
        {
            SetStage(stages, WorkflowStageKind.AutoEditor, WorkflowStageStatus.Failed,
                "Dựng MP4 bằng FFmpeg thất bại.", editRes.ErrorMessage, "Kiểm tra FFmpeg tại Auto Editor hoặc thử lại.");
            SetStage(stages, WorkflowStageKind.Export, WorkflowStageStatus.Blocked, "Chờ Auto Editor thành công.", editRes.ErrorMessage, null);
            return run with { Stages = stages };
        }

        var probeInfo = editRes.Probe is { Success: true } p
            ? $"{p.Width}x{p.Height}, {p.DurationSeconds}s, {p.VideoCodec}/{p.AudioCodec}"
            : "Đã xuất MP4";

        SetStage(stages, WorkflowStageKind.AutoEditor, WorkflowStageStatus.Completed,
            $"FFmpeg đã dựng xong ({probeInfo}).", null, null, [editRes.OutputAsset.Id]);
        SetStage(stages, WorkflowStageKind.Export, WorkflowStageStatus.Completed,
            $"Thành phẩm MP4 sẵn sàng ({editRes.OutputAsset.RelativePath} • {probeInfo}).",
            null, null, [editRes.OutputAsset.Id]);

        _logger.Info($"Creator Orchestrator hoàn tất run {run.Id}: {editRes.OutputAsset.FullPath}");
        return run with { Stages = stages, FinalMp4AssetId = editRes.OutputAsset.Id, IsPaused = false };
    }

    public static IReadOnlyList<SceneDraft> ParseExternalScriptToScenes(
        string projectId,
        string rawScript,
        string aspectRatio,
        int targetDurationSec)
    {
        var now = DateTimeOffset.UtcNow;
        var clean = rawScript.Trim();

        // Try JSON schema first ({"scenes":[...]}).
        if (clean.Contains("\"scenes\"", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var start = clean.IndexOf('{');
                var end = clean.LastIndexOf('}');
                if (start >= 0 && end > start)
                {
                    using var doc = JsonDocument.Parse(clean[start..(end + 1)]);
                    if (doc.RootElement.TryGetProperty("scenes", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        var jsonScenes = new List<SceneDraft>();
                        var idx = 1;
                        foreach (var item in arr.EnumerateArray())
                        {
                            jsonScenes.Add(new SceneDraft(
                                Id: $"scn-{Guid.NewGuid():N}"[..14],
                                ProjectId: projectId,
                                SceneIndex: item.TryGetProperty("sceneIndex", out var si) ? si.GetInt32() : idx,
                                Title: item.TryGetProperty("title", out var t) ? t.GetString() ?? $"Cảnh {idx}" : $"Cảnh {idx}",
                                VisualPrompt: item.TryGetProperty("visualPrompt", out var vp) ? vp.GetString() ?? "" : "",
                                Dialogue: item.TryGetProperty("dialogue", out var dl) ? dl.GetString() ?? "" : "",
                                Speaker: item.TryGetProperty("speaker", out var sp) ? sp.GetString() ?? "Narrator" : "Narrator",
                                DurationSec: item.TryGetProperty("durationSec", out var dr) ? Math.Clamp(dr.GetInt32(), 2, 120) : 6,
                                StoryboardAssetId: null, VideoJobId: null, AudioAssetId: null, UpdatedAt: now,
                                AspectRatio: aspectRatio));
                            idx++;
                        }

                        if (jsonScenes.Count > 0) return jsonScenes;
                    }
                }
            }
            catch
            {
                // Fall through to plain-text line parsing.
            }
        }

        // Plain-text multi-line script parser (supports ChatGPT / Codex / manual scripts).
        var lines = clean.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var parsed = new List<SceneDraft>();
        var totalDur = Math.Max(6, targetDurationSec);
        var perScene = Math.Max(3, totalDur / Math.Max(1, lines.Length));

        for (var i = 0; i < lines.Length; i++)
        {
            var line = ScenePrefixRegex().Replace(lines[i], "").Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;

            var speaker = "Narrator";
            var title = $"Cảnh {parsed.Count + 1}";
            var visual = line;
            var dialogue = line;

            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length >= 2)
            {
                visual = parts[0];
                dialogue = parts[1];
                if (parts.Length >= 3) speaker = parts[2];
            }
            else if (line.Contains(':', StringComparison.Ordinal))
            {
                var colon = line.IndexOf(':');
                if (colon > 0 && colon <= 28)
                {
                    speaker = line[..colon].Trim();
                    dialogue = line[(colon + 1)..].Trim().Trim('"');
                    visual = $"{speaker}: {dialogue}";
                }
            }

            parsed.Add(new SceneDraft(
                Id: $"scn-{Guid.NewGuid():N}"[..14],
                ProjectId: projectId,
                SceneIndex: parsed.Count + 1,
                Title: title,
                VisualPrompt: visual,
                Dialogue: dialogue,
                Speaker: speaker,
                DurationSec: perScene,
                StoryboardAssetId: null,
                VideoJobId: null,
                AudioAssetId: null,
                UpdatedAt: now,
                AspectRatio: aspectRatio));
        }

        if (parsed.Count == 0)
        {
            parsed.Add(new SceneDraft(
                $"scn-{Guid.NewGuid():N}"[..14], projectId, 1, "Cảnh 1", clean, clean, "Narrator",
                Math.Max(4, targetDurationSec), null, null, null, now, AspectRatio: aspectRatio));
        }

        return parsed;
    }

    private static string? BuildSrtFromScenes(IReadOnlyList<SceneDraft> scenes, double? measuredAudioDurationSec = null)
    {
        if (scenes.Count == 0) return null;
        var ordered = scenes.OrderBy(x => x.SceneIndex).Where(s => !string.IsNullOrWhiteSpace(s.Dialogue)).ToList();
        if (ordered.Count == 0) return null;

        var totalNominalSec = ordered.Sum(s => Math.Max(1.0, s.DurationSec));
        var scale = measuredAudioDurationSec is > 1.0 && totalNominalSec > 0
            ? measuredAudioDurationSec.Value / totalNominalSec
            : 1.0;

        var sb = new StringBuilder();
        double cursor = 0;
        var idx = 1;
        foreach (var s in ordered)
        {
            var dur = Math.Max(0.8, s.DurationSec * scale);
            var start = TimeSpan.FromSeconds(cursor);
            var end = TimeSpan.FromSeconds(cursor + dur);
            sb.AppendLine(idx.ToString());
            sb.AppendLine($"{FormatSrt(start)} --> {FormatSrt(end)}");
            sb.AppendLine(s.Dialogue.Trim());
            sb.AppendLine();
            cursor += dur;
            idx++;
        }

        var outStr = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(outStr) ? null : outStr;
    }

    private static string FormatSrt(TimeSpan ts)
        => $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00},{ts.Milliseconds:000}";

    private async Task<ProductionWorkflowRun> SavePausedAsync(ProductionWorkflowRun run, WorkflowStageKind stage, CancellationToken ct)
    {
        var updated = run with { CurrentStage = stage, IsPaused = true, UpdatedAt = DateTimeOffset.UtcNow };
        await _repo.SaveWorkflowRunAsync(updated, ct);
        return updated;
    }

    private static bool NeedExecution(List<WorkflowStageState> stages, WorkflowStageKind kind, bool approveWaiting)
    {
        var st = GetStatus(stages, kind);
        if (st == WorkflowStageStatus.Completed || st == WorkflowStageStatus.Cancelled) return false;
        if (st == WorkflowStageStatus.WaitingApproval && approveWaiting) return false;
        return true;
    }

    private static bool ShouldStopBeforeNext(List<WorkflowStageState> stages, WorkflowStageKind kind, WorkflowExecutionMode mode)
    {
        var st = GetStatus(stages, kind);
        return st is WorkflowStageStatus.WaitingApproval or WorkflowStageStatus.WaitingInput or WorkflowStageStatus.Failed or WorkflowStageStatus.Blocked;
    }

    private static WorkflowStageStatus GetStatus(List<WorkflowStageState> stages, WorkflowStageKind kind)
        => stages.First(s => s.Stage == kind).Status;

    private static WorkflowStageState GetStage(List<WorkflowStageState> stages, WorkflowStageKind kind)
        => stages.First(s => s.Stage == kind);

    private static void SetStage(
        List<WorkflowStageState> stages,
        WorkflowStageKind kind,
        WorkflowStageStatus status,
        string msg,
        string? blocker,
        string? action,
        IReadOnlyList<string>? outputs = null)
    {
        var idx = stages.FindIndex(s => s.Stage == kind);
        var updated = new WorkflowStageState(
            kind, status, msg, blocker, action, outputs ?? [], DateTimeOffset.UtcNow);
        if (idx >= 0) stages[idx] = updated;
        else stages.Add(updated);
    }

    [GeneratedRegex(@"^(?:Cảnh\s*\d+\s*[:\.-]?|\d+[\.\)]\s*)", RegexOptions.IgnoreCase)]
    private static partial Regex ScenePrefixRegex();
}
