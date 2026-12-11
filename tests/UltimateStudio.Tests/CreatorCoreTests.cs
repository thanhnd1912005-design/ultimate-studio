using System.Diagnostics;
using System.Text.Json;
using UltimateStudio.App;
using UltimateStudio.Core.Models;
using UltimateStudio.Providers.Adapters;
using Xunit;

namespace UltimateStudio.Tests;

public sealed class CreatorCoreTests : IDisposable
{
    private readonly string _tempRoot;

    public CreatorCoreTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "UltimateStudioCreatorCore_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ProductionTemplates_DefaultSeedDuplicateEditDeleteAndCustomDurationOver30sWork()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "tpl_data");

        string cloneId;
        using (var rt = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath))
        {
            var tpls = await rt.Repository.ListTemplatesAsync();
            Assert.Contains(tpls, t => t.Id == "tpl-hai-cho-que" && t.AspectRatio == "9:16" && t.ProductionMethod == MediaProductionMethod.RealMotionPreferred);
            Assert.Contains(tpls, t => t.Id == "tpl-giai-thich-kien-thuc" && t.TargetDurationSec == 90 && t.ProductionMethod == MediaProductionMethod.HybridGraphicsAllowed);

            // Duplicate, customize duration > 30s (e.g., 150s), save, create project
            var clone = await rt.WorkflowOrchestrator.DuplicateTemplateAsync("tpl-hai-cho-que", "Hài Chó Quê Bản Dài");
            cloneId = clone.Id;
            var edited = clone with { TargetDurationSec = 150, AspectRatio = "16:9", ContentStyle = "Hài sitcom 2.5 phút" };
            await rt.Repository.SaveTemplateAsync(edited);

            var proj = await rt.WorkflowOrchestrator.CreateProjectFromTemplateAsync(clone.Id, "Tập Sitcom Dài 150s");
            Assert.Contains("150s", proj.Description);
            var chars = await rt.Repository.ListCharactersAsync(proj.Id);
            Assert.Equal(2, chars.Count);
            Assert.Contains(chars, c => c.Name == "Cậu Vàng");
            Assert.Contains(chars, c => c.Name == "Mực Lì");
        }

        // Verify persistence after restart + custom template delete
        using (var rt2 = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath))
        {
            var loaded = await rt2.Repository.GetTemplateAsync(cloneId);
            Assert.NotNull(loaded);
            Assert.Equal(150, loaded.TargetDurationSec);

            var ipc = new IpcDispatcher(rt2, new CreatorDummyPicker());
            var builtInDel = await ipc.DispatchAsync(JsonSerializer.Serialize(new
            {
                requestId = "del-builtin",
                action = "template.delete",
                payload = new { templateId = "tpl-hai-cho-que" }
            }));
            using var biDoc = JsonDocument.Parse(builtInDel);
            Assert.False(biDoc.RootElement.GetProperty("ok").GetBoolean());

            var customDel = await ipc.DispatchAsync(JsonSerializer.Serialize(new
            {
                requestId = "del-custom",
                action = "template.delete",
                payload = new { templateId = cloneId }
            }));
            using var cdDoc = JsonDocument.Parse(customDel);
            Assert.True(cdDoc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Null(await rt2.Repository.GetTemplateAsync(cloneId));
        }
    }

    [Fact]
    public async Task WorkflowOrchestrator_ReviewModeCheckpoints_ResumeAcrossRestart_HandlesMissingProvidersWithoutFakeAi()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "wf_review");
        string runId;
        string projectId;

        using (var rt1 = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath))
        {
            var prewrittenScript = """
                Cậu Vàng ngồi bàn trà rót nước nghiêm nghị | Sáng nay trời se lạnh, bàn chuyện đại sự đi Mực! | Cậu Vàng
                Mực Lì nheo mắt cầm chén trà | Đại sự gì? Hôm qua ông canh cổng ngủ quên mất dép bà Hai! | Mực Lì
                Cậu Vàng vỗ bàn giải thích | Đó là chiến thuật thả mồi nhử! | Cậu Vàng
                """;

            var run = await rt1.WorkflowOrchestrator.StartOrRunAsync(new StartCreatorWorkflowRequest(
                ExistingProjectId: null,
                ProjectName: "Demo Review Persist",
                TemplateId: "tpl-hai-cho-que",
                ExecutionMode: WorkflowExecutionMode.Review,
                Idea: "Hai chú chó quê bàn chuyện giữ xóm",
                PrewrittenScript: prewrittenScript,
                AspectRatio: "9:16",
                TargetDurationSec: 36,
                TargetSceneCount: 3,
                VoiceName: "Fenrir"));

            runId = run.Id;
            projectId = run.ProjectId;
            Assert.True(run.IsPaused);
            Assert.Equal(WorkflowStageStatus.WaitingApproval, run.Stages.First(s => s.Stage == WorkflowStageKind.Script).Status);
        }

        // Simulate app restart and resume from checkpoint
        using (var rt2 = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath))
        {
            var restored = await rt2.Repository.GetWorkflowRunAsync(runId);
            Assert.NotNull(restored);
            Assert.Equal(WorkflowStageStatus.WaitingApproval, restored.Stages.First(s => s.Stage == WorkflowStageKind.Script).Status);

            var resumed = await rt2.WorkflowOrchestrator.ResumeRunAsync(runId, approveWaitingStage: true);
            Assert.Equal(WorkflowStageStatus.Completed, resumed.Stages.First(s => s.Stage == WorkflowStageKind.Script).Status);
            Assert.Equal(WorkflowStageStatus.Completed, resumed.Stages.First(s => s.Stage == WorkflowStageKind.Characters).Status);

            // Without API keys, Storyboard/Voice/Video report WaitingInput & AutoEditor reports Blocked (mandatory video clip missing)
            Assert.Equal(WorkflowStageStatus.WaitingInput, resumed.Stages.First(s => s.Stage == WorkflowStageKind.Storyboard).Status);
            Assert.Equal(WorkflowStageStatus.WaitingInput, resumed.Stages.First(s => s.Stage == WorkflowStageKind.Voice).Status);
            Assert.Equal(WorkflowStageStatus.WaitingInput, resumed.Stages.First(s => s.Stage == WorkflowStageKind.Video).Status);
            Assert.Equal(WorkflowStageStatus.Blocked, resumed.Stages.First(s => s.Stage == WorkflowStageKind.AutoEditor).Status);

            // Budget stayed $0
            var budget = await rt2.CreditManager.GetSummaryAsync(projectId);
            Assert.Equal(0m, budget.SpentUsd);
            Assert.Equal(0m, budget.ApprovedLimitUsd);
        }
    }

    [Fact]
    public async Task CreatorCore_HaiChoQueDemo_ImportsExternalAssets_RunsAutoMode_ExportsRealMp4ViaFfprobe()
    {
        var editor = new FfmpegMediaEditorAdapter();
        var ffStatus = await editor.GetToolStatusAsync();
        Assert.True(ffStatus.FfmpegAvailable && ffStatus.FfprobeAvailable, "Cần FFmpeg & FFprobe thực tế trên máy để kiểm thử E2E Creator Core");

        // Create legitimate synthetic fixtures (NOT AI-generated) to simulate user-imported WAV + real motion MP4 clips + PNG storyboard
        var clip1 = Path.Combine(_tempRoot, "dog_scene1.mp4");
        var clip2 = Path.Combine(_tempRoot, "dog_scene2.mp4");
        var voiceWav = Path.Combine(_tempRoot, "dog_dialogue.wav");
        var boardPng = Path.Combine(_tempRoot, "dog_storyboard.png");

        await RunFfmpegAsync(ffStatus.FfmpegPath!, $"-y -f lavfi -i testsrc=duration=2:size=720x1280:rate=24 -c:v libx264 -pix_fmt yuv420p \"{clip1}\"");
        await RunFfmpegAsync(ffStatus.FfmpegPath!, $"-y -f lavfi -i color=c=darkgreen:size=720x1280:duration=2:rate=24 -c:v libx264 -pix_fmt yuv420p \"{clip2}\"");
        await RunFfmpegAsync(ffStatus.FfmpegPath!, $"-y -f lavfi -i sine=frequency=520:duration=3.5 -ar 24000 -ac 1 \"{voiceWav}\"");
        await RunFfmpegAsync(ffStatus.FfmpegPath!, $"-y -f lavfi -i color=c=orange:size=512x512 -frames:v 1 \"{boardPng}\"");

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "e2e_creator");

        using var rt = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);
        var scriptJson = """
            {
              "scenes": [
                { "sceneIndex": 1, "title": "Bàn trà đầu ngõ", "visualPrompt": "Cau Vang sipping tea", "dialogue": "Làm ngụm trà nóng tính đại sự đi Mực!", "speaker": "Cậu Vàng", "durationSec": 2 },
                { "sceneIndex": 2, "title": "Mực Lì phản biện", "visualPrompt": "Muc Li squinting", "dialogue": "Hôm qua ông canh cổng ngủ quên mất dép bà Hai!", "speaker": "Mực Lì", "durationSec": 2 }
              ]
            }
            """;

        // Start in Auto Mode without any cloud API keys -> pauses cleanly awaiting external assets or keys
        var run1 = await rt.WorkflowOrchestrator.StartOrRunAsync(new StartCreatorWorkflowRequest(
            ExistingProjectId: null,
            ProjectName: "Hài Chó Quê E2E Real FFmpeg",
            TemplateId: "tpl-hai-cho-que",
            ExecutionMode: WorkflowExecutionMode.Auto,
            Idea: "Hai chó quê bàn đại sự",
            PrewrittenScript: scriptJson,
            AspectRatio: "9:16",
            TargetDurationSec: 4,
            TargetSceneCount: 2,
            VoiceName: "Fenrir"));

        Assert.Equal(WorkflowStageStatus.Completed, run1.Stages.First(s => s.Stage == WorkflowStageKind.Script).Status);
        Assert.Equal(WorkflowStageStatus.Blocked, run1.Stages.First(s => s.Stage == WorkflowStageKind.AutoEditor).Status);

        var scenes = await rt.Repository.ListScenesAsync(run1.ProjectId);
        Assert.Equal(2, scenes.Count);

        // Import external PNG, WAV, and real MP4 clips for Scene 1 & Scene 2 (still ZERO API keys)
        var (rImg, imgAsset) = await rt.WorkflowOrchestrator.ImportExternalMediaAssetAsync(run1.Id, WorkflowStageKind.Storyboard, boardPng, scenes[0].Id);
        Assert.Equal(OriginType.ImportedLocal, imgAsset.OriginType);

        var (rWav, wavAsset) = await rt.WorkflowOrchestrator.ImportExternalMediaAssetAsync(rImg.Id, WorkflowStageKind.Voice, voiceWav, scenes[0].Id);
        Assert.Equal(OriginType.ImportedLocal, wavAsset.OriginType);

        var (rVid1, clipAsset1) = await rt.WorkflowOrchestrator.ImportExternalMediaAssetAsync(rWav.Id, WorkflowStageKind.Video, clip1, scenes[0].Id);
        var (rVid2, clipAsset2) = await rt.WorkflowOrchestrator.ImportExternalMediaAssetAsync(rVid1.Id, WorkflowStageKind.Video, clip2, scenes[1].Id);
        Assert.Equal(OriginType.ImportedLocal, clipAsset1.OriginType);
        Assert.Equal(OriginType.ImportedLocal, clipAsset2.OriginType);

        // AutoEditor & Export now succeeded automatically on real imported clips + WAV + SRT!
        Assert.False(rVid2.IsPaused);
        Assert.Equal(WorkflowStageStatus.Completed, rVid2.Stages.First(s => s.Stage == WorkflowStageKind.Video).Status);
        Assert.Contains("KHÔNG phải Automated AI Video API", rVid2.Stages.First(s => s.Stage == WorkflowStageKind.Video).Message);
        Assert.Equal(WorkflowStageStatus.Completed, rVid2.Stages.First(s => s.Stage == WorkflowStageKind.AutoEditor).Status);
        Assert.Equal(WorkflowStageStatus.Completed, rVid2.Stages.First(s => s.Stage == WorkflowStageKind.Export).Status);
        Assert.NotNull(rVid2.FinalMp4AssetId);

        var finalAsset = await rt.Repository.GetAssetAsync(rVid2.FinalMp4AssetId!);
        Assert.NotNull(finalAsset);
        Assert.True(File.Exists(finalAsset.FullPath));
        Assert.Equal(OriginType.LocalEdited, finalAsset.OriginType);

        var probe = await rt.MediaEditor.ProbeMediaAsync(finalAsset.FullPath);
        Assert.True(probe.Success, probe.ErrorMessage);
        Assert.Equal(720, probe.Width);
        Assert.Equal(1280, probe.Height);
        Assert.Equal("h264", probe.VideoCodec);
        Assert.Equal("aac", probe.AudioCodec);
        Assert.True(probe.DurationSeconds >= 3.5);
    }

    [Fact]
    public async Task WorkflowOrchestrator_CancelAndRetry_RespectZeroUsdBudget()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        using var rt = await StudioRuntime.CreateAndInitializeAsync(_tempRoot, catalogPath);

        var run = await rt.WorkflowOrchestrator.StartOrRunAsync(new StartCreatorWorkflowRequest(
            null, "Cancel Test", "tpl-giai-thich-kien-thuc", WorkflowExecutionMode.Review,
            "Giải thích AI cho người mới", null, "16:9", 120, 6, "Aoede"));

        Assert.Equal(WorkflowStageStatus.WaitingInput, run.Stages.First(s => s.Stage == WorkflowStageKind.Script).Status);

        var cancelled = await rt.WorkflowOrchestrator.CancelRunAsync(run.Id);
        Assert.Equal(WorkflowStageStatus.Cancelled, cancelled.Stages.First(s => s.Stage == WorkflowStageKind.Script).Status);

        var imported = await rt.WorkflowOrchestrator.ImportExternalScriptAsync(run.Id, "Cảnh 1 | AI là gì? | Minh Anh\nCảnh 2 | Ứng dụng thực tế | Minh Anh");
        Assert.Equal(WorkflowStageStatus.WaitingApproval, imported.Stages.First(s => s.Stage == WorkflowStageKind.Script).Status);
    }

    private static async Task RunFfmpegAsync(string exePath, string args)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        })!;
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        _ = await outTask;
        var err = await errTask;
        Assert.True(proc.ExitCode == 0, $"FFmpeg fixture failed: {err}");
    }

    private sealed class CreatorDummyPicker : INativeFilePicker
    {
        public string? PickVideoFile() => null;
        public string? PickImageFile() => null;
        public string? PickAudioFile() => null;
        public string? PickExecutableFile(string title, string filter) => null;
        public string? PickSaveMp4File(string suggestedName) => null;
        public void OpenExternalHttpsUrl(string url) { }
    }
}
