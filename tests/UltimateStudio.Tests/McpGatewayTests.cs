using System.Diagnostics;
using System.Text;
using System.Text.Json;
using UltimateStudio.App;
using UltimateStudio.Core.Models;
using UltimateStudio.Mcp;
using UltimateStudio.Providers.Adapters;
using Xunit;

namespace UltimateStudio.Tests;

public sealed class McpGatewayTests : IDisposable
{
    private readonly string _tempRoot;

    public McpGatewayTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "UltimateStudioMcpTests_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    private static string ResolveMcpExe()
    {
        var adjacent = Path.Combine(AppContext.BaseDirectory, "UltimateStudio.Mcp.exe");
        if (File.Exists(adjacent)) return adjacent;

        var sibling = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "UltimateStudio.Mcp", "bin", "Debug", "net9.0-windows", "UltimateStudio.Mcp.exe"));
        return sibling;
    }

    [Fact]
    public async Task McpStdioProcess_HandshakeDiscover9Tools_Create45sComedyAndPersistAcrossRestart()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "mcp_e2e_data");
        const string secretSentinel = "AIzaSyFakeSecretDoNotLeak999888";

        // Seed a DPAPI encrypted secret via Desktop runtime to guarantee MCP never leaks it.
        using (var desktopPre = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath))
        {
            await desktopPre.AccountManager.AddOrUpdateAccountAsync(
                null,
                "google_ai_studio_text",
                "Gemini Secret Test",
                "API_KEY",
                secretSentinel,
                "Free Tier",
                channelType: GoogleAccessChannel.GoogleAiStudioApi);
        }

        var mcpExe = ResolveMcpExe();
        Assert.True(File.Exists(mcpExe), $"Thiếu UltimateStudio.Mcp.exe tại '{mcpExe}'.");

        var psi = new ProcessStartInfo
        {
            FileName = mcpExe,
            Arguments = $"--data-dir \"{dataRoot}\"",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false)
        };

        using var proc = Process.Start(psi)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        // 1. Initialize + tools/list
        await proc.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"xunit-codex\",\"version\":\"1.0\"}}}");
        await proc.StandardInput.FlushAsync();
        var initLine = await proc.StandardOutput.ReadLineAsync(timeout.Token);
        Assert.False(string.IsNullOrWhiteSpace(initLine));
        using (var initDoc = JsonDocument.Parse(initLine!))
        {
            Assert.Equal("ultimate_studio", initDoc.RootElement.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString());
        }

        await proc.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\",\"params\":{}}");
        await proc.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\",\"params\":{}}");
        await proc.StandardInput.FlushAsync();
        var toolsLine = await proc.StandardOutput.ReadLineAsync(timeout.Token);
        Assert.DoesNotContain(secretSentinel, toolsLine ?? string.Empty);

        using (var toolsDoc = JsonDocument.Parse(toolsLine!))
        {
            var names = toolsDoc.RootElement.GetProperty("result").GetProperty("tools")
                .EnumerateArray()
                .Select(t => t.GetProperty("name").GetString()!)
                .ToList();
            Assert.Contains("list_templates", names);
            Assert.Contains("create_project", names);
            Assert.Contains("save_production_plan", names);
            Assert.Contains("get_project_status", names);
            Assert.Contains("estimate_cost", names);
            Assert.Contains("run_stage", names);
            Assert.Contains("get_job_status", names);
            Assert.Contains("cancel_job", names);
            Assert.Contains("export_video", names);
            Assert.Equal(9, names.Count);
        }

        // 2. Unauthorized / unknown tool rejection
        await proc.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"run_shell_command\",\"arguments\":{\"cmd\":\"whoami\"}}}");
        await proc.StandardInput.FlushAsync();
        var unknownToolResp = await proc.StandardOutput.ReadLineAsync(timeout.Token);
        Assert.NotNull(unknownToolResp);
        Assert.Contains("error", unknownToolResp!, StringComparison.OrdinalIgnoreCase);

        // 3. Call create_project -> 45s Cậu Vàng vay tiền Mực Lì
        var createCall = new
        {
            jsonrpc = "2.0",
            id = 4,
            method = "tools/call",
            @params = new
            {
                name = "create_project",
                arguments = new
                {
                    projectName = "Cậu Vàng vay tiền Mực Lì (Codex 45s)",
                    templateId = "tpl-hai-cho-que",
                    idea = "Cậu Vàng sang nhà Mực Lì hỏi vay tiền ăn giỗ nhưng cuối cùng lại thành Mực Lì đòi nợ cũ",
                    aspectRatio = "9:16",
                    targetDurationSec = 45,
                    targetSceneCount = 6,
                    executionMode = "Review"
                }
            }
        };
        await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(createCall));
        await proc.StandardInput.FlushAsync();
        var createResp = await proc.StandardOutput.ReadLineAsync(timeout.Token);
        Assert.NotNull(createResp);
        var createdText = ExtractToolCallText(createResp!);
        using var createdJson = JsonDocument.Parse(createdText);
        Assert.True(createdJson.RootElement.GetProperty("success").GetBoolean());
        var projectId = createdJson.RootElement.GetProperty("projectId").GetString()!;

        // 4. Call save_production_plan (6 scenes totaling 45s with twist + 2 consistent characters)
        var planCall = new
        {
            jsonrpc = "2.0",
            id = 5,
            method = "tools/call",
            @params = new
            {
                name = "save_production_plan",
                arguments = new
                {
                    projectId,
                    ideaSummary = "Cậu Vàng trịnh trọng qua vay tiền Mực Lì nhưng bị Mực Lì rút sổ nợ cũ bẻ kèo phút chót.",
                    aspectRatio = "9:16",
                    targetDurationSec = 45,
                    characters = new[]
                    {
                        new { name = "Cậu Vàng", role = "Chú chó vàng trịnh trọng", appearanceDescription = "Golden country dog, wise eyebrows", outfitDescription = "Áo bà ba nâu", voiceName = "Fenrir" },
                        new { name = "Mực Lì", role = "Chú chó đen tinh quái", appearanceDescription = "Black country dog, white chest patch", outfitDescription = "Khăn rằn cổ", voiceName = "Puck" }
                    },
                    scenes = new[]
                    {
                        new { sceneIndex = 1, title = "Mở màn bàn trà", visualPrompt = "Cau Vang in brown ba ba shirt pouring tea for Muc Li in countryside yard, 9:16", dialogue = "Chú Mực này, huynh đệ cốt nhục, nay huynh kẹt chút đỉnh...", speaker = "Cậu Vàng", durationSec = 8, cameraMovement = "Slow push-in", actionDescription = "Rót trà từ tốn", negativePrompt = "blurry", audioInstruction = "Tiếng rót trà" },
                        new { sceneIndex = 2, title = "Mực Lì nghe phong thanh", visualPrompt = "Muc Li dog squinting suspiciously while sipping tea", dialogue = "Ấy khoan, huynh nói kẹt là kẹt bao nhiêu?", speaker = "Mực Lì", durationSec = 7, cameraMovement = "Close-up", actionDescription = "Đặt chén trà xuống", negativePrompt = "blurry", audioInstruction = "Cạch chén trà" },
                        new { sceneIndex = 3, title = "Cậu Vàng ra giá", visualPrompt = "Cau Vang counting paws seriously", dialogue = "Nhẹ thôi, năm trăm ngàn mua khúc xương bò ăn giỗ!", speaker = "Cậu Vàng", durationSec = 8, cameraMovement = "Medium two-shot", actionDescription = "Giơ 5 ngón chân", negativePrompt = "blurry", audioInstruction = "Tiếng gà gáy xa" },
                        new { sceneIndex = 4, title = "Mực Lì lật sổ", visualPrompt = "Muc Li pulls out tiny red notebook from bandana pocket", dialogue = "Được thôi, mà huynh trả giùm đệ sáu trăm tiền trà đá tháng trước trước đã!", speaker = "Mực Lì", durationSec = 8, cameraMovement = "Whip pan", actionDescription = "Mở sổ ghi nợ", negativePrompt = "blurry", audioInstruction = "Sột soạt giấy" },
                        new { sceneIndex = 5, title = "Đứng hình mất 5 giây", visualPrompt = "Cau Vang frozen shocked face, dramatic comedic zoom", dialogue = "Ơ... hóa ra đệ chờ ngày huynh mở miệng à?", speaker = "Cậu Vàng", durationSec = 7, cameraMovement = "Dramatic crash zoom", actionDescription = "Mắt chữ A mồm chữ O", negativePrompt = "blurry", audioInstruction = "SFX đứng hình" },
                        new { sceneIndex = 6, title = "Twist chốt hạ", visualPrompt = "Cau Vang sneaking away holding empty teapot while Muc Li smiles", dialogue = "Thôi huynh nhớ có việc gấp, chén trà này coi như huynh... khuyến mãi!", speaker = "Cậu Vàng", durationSec = 7, cameraMovement = "Wide static comedy shot", actionDescription = "Chạy lẹ khỏi sân", negativePrompt = "blurry", audioInstruction = "Nhạc hài kết" }
                    }
                }
            }
        };
        await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(planCall));
        await proc.StandardInput.FlushAsync();
        var planResp = await proc.StandardOutput.ReadLineAsync(timeout.Token);
        Assert.NotNull(planResp);
        var planText = ExtractToolCallText(planResp!);
        using var planJson = JsonDocument.Parse(planText);
        Assert.True(planJson.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(6, planJson.RootElement.GetProperty("scenesSaved").GetInt32());
        Assert.Equal(45, planJson.RootElement.GetProperty("totalDurationSec").GetInt32());

        // Check get_project_status & confirm NO secrets leaked
        var statusCall = new { jsonrpc = "2.0", id = 6, method = "tools/call", @params = new { name = "get_project_status", arguments = new { projectId } } };
        await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(statusCall));
        await proc.StandardInput.FlushAsync();
        var statusResp = await proc.StandardOutput.ReadLineAsync(timeout.Token);
        Assert.NotNull(statusResp);
        Assert.DoesNotContain(secretSentinel, statusResp!);

        proc.Refresh();
        var mcpRamMb = proc.WorkingSet64 / (1024.0 * 1024.0);
        Assert.InRange(mcpRamMb, 5.0, 200.0);

        proc.StandardInput.Close();
        await proc.WaitForExitAsync(timeout.Token);
        Assert.Equal(0, proc.ExitCode);

        // Verify Desktop StudioRuntime sees the exact Codex-created project & 6 scenes after MCP exit!
        using var desktopVerify = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);
        var proj = await desktopVerify.Repository.GetProjectAsync(projectId);
        Assert.NotNull(proj);
        var scenes = await desktopVerify.Repository.ListScenesAsync(projectId);
        Assert.Equal(6, scenes.Count);
        Assert.Equal(45, scenes.Sum(s => s.DurationSec));
        var run = await desktopVerify.Repository.GetLatestWorkflowRunAsync(projectId);
        Assert.NotNull(run);
        Assert.Equal(ScriptSourceMode.Codex, run!.ScriptSource);
        Assert.Equal(WorkflowStageStatus.Completed, run.Stages.First(s => s.Stage == WorkflowStageKind.Script).Status);
    }

    [Fact]
    public async Task McpTools_ValidateInputs_GuardPathTraversal_DuplicateJobs_AndFreeMode()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "mcp_guards");
        using var runtime = await McpStudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);
        var tools = new StudioMcpTools(runtime);

        // 1. Invalid inputs
        var badProj = await tools.CreateProject("", "tpl-hai-cho-que");
        Assert.Contains("\"success\": false", badProj);

        var createOk = JsonDocument.Parse(await tools.CreateProject("Guard Test", "tpl-hai-cho-que", "Test twist", "9:16", 45, 6));
        var projId = createOk.RootElement.GetProperty("projectId").GetString()!;

        var badPlan = await tools.SaveProductionPlan(projId, [], []);
        Assert.Contains("ít nhất 1 cảnh", badPlan);

        // Save 1 valid scene
        var goodPlan = await tools.SaveProductionPlan(
            projId,
            [new ProductionPlanCharacterInput("Cậu Vàng", "Main", "Golden dog", "Áo nâu")],
            [new ProductionPlanSceneInput(1, "Cảnh 1", "Cau Vang comedy prompt", "Xin chào!", "Cậu Vàng", 6)]);
        Assert.Contains("\"success\": true", goodPlan);

        // 2. Estimate cost respects FreeMode $0
        var estJson = JsonDocument.Parse(await tools.EstimateCost(projId));
        Assert.True(estJson.RootElement.GetProperty("success").GetBoolean());
        Assert.False(estJson.RootElement.GetProperty("hasFreeVideoApiAvailable").GetBoolean());

        // 3. Export without AutoEditor MP4 must fail dependency check
        var exportMissing = await tools.ExportVideo(projId);
        Assert.Contains("\"success\": false", exportMissing);

        // 4. Seed fake asset to test path traversal rejection on export_video
        var dummyMp4 = Path.Combine(runtime.AssetsRoot, projId, "dummy.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(dummyMp4)!);
        await File.WriteAllBytesAsync(dummyMp4, [0x00, 0x00, 0x00, 0x20]);
        var ast = new AssetRecord("ast-trav-1", projId, null, OriginType.LocalEdited, $"{projId}/dummy.mp4", dummyMp4, "abc", 4, "video/mp4", "{}", DateTimeOffset.UtcNow);
        await runtime.Repository.SaveAssetAsync(ast);

        var traversalRes = await tools.ExportVideo(projId, ast.Id, @"..\..\Windows\System32\evil.mp4");
        Assert.Contains("không được chứa '..'", traversalRes);

        var outsideRes = await tools.ExportVideo(projId, ast.Id, @"C:\Windows\Temp\outside.mp4");
        Assert.Contains("chỉ cho phép xuất vào thư mục Ultimate Studio", outsideRes);

        // 5. Duplicate active job guard
        var runningJob = new VideoJob(
            "job-active-1", projId, "minimax_hailuo", "MiniMax-Hailuo-02", null, OriginType.ApiGenerated,
            JobStatus.Running, "idem-1", "fp-1", "test", null, "{}", null, 0m, null, "USD", ErrorCategory.None, null, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        await runtime.Repository.SaveJobAsync(runningJob);

        var dupRun = await tools.RunStage(projId, "Video");
        Assert.Contains("Đang có 1 tác vụ đang chạy", dupRun);
    }

    [Fact]
    public async Task UnifiedScriptSourceSwitching_PreservesCompletedAssets_AndConcurrentSqliteWorks()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "source_switch");

        using var desktop = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);
        using var mcp = await McpStudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);

        var run = await desktop.WorkflowOrchestrator.StartOrRunAsync(new StartCreatorWorkflowRequest(
            null, "Switch Source Test", "tpl-hai-cho-que", WorkflowExecutionMode.Review,
            "Test chuyển nguồn", null, "9:16", 45, 6, "Fenrir", ScriptSource: ScriptSourceMode.Auto));

        // Add completed image asset manually before switching source
        var samplePng = Path.Combine(_tempRoot, "sample.png");
        await File.WriteAllBytesAsync(samplePng, [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13]);
        var imgAsset = await desktop.ProductionEngine.ImportRealImageAsync(run.ProjectId, samplePng, "Character art");

        // Switch Auto -> Codex -> Manual -> GeminiApi cleanly
        var rCodex = await desktop.WorkflowOrchestrator.SetScriptSourceAsync(run.Id, ScriptSourceMode.Codex);
        Assert.Equal(ScriptSourceMode.Codex, rCodex.ScriptSource);
        Assert.Equal(WorkflowStageStatus.WaitingInput, rCodex.Stages.First(s => s.Stage == WorkflowStageKind.Script).Status);

        var rManual = await desktop.WorkflowOrchestrator.SetScriptSourceAsync(run.Id, ScriptSourceMode.Manual);
        Assert.Equal(ScriptSourceMode.Manual, rManual.ScriptSource);

        var rGemini = await desktop.WorkflowOrchestrator.SetScriptSourceAsync(run.Id, ScriptSourceMode.GeminiApi);
        Assert.Equal(ScriptSourceMode.GeminiApi, rGemini.ScriptSource);

        // Existing asset must still be intact and visible concurrently from MCP runtime!
        var mcpTools = new StudioMcpTools(mcp);
        var mcpStatus = await mcpTools.GetProjectStatus(run.ProjectId);
        Assert.Contains(imgAsset.Id, mcpStatus);
    }

    [Fact]
    public async Task CodexPlan_WithRealFfmpegClip_RunsAutoEditorAndExportViaMcp()
    {
        var ffmpeg = new FfmpegMediaEditorAdapter();
        var (okFfmpeg, msgFfmpeg) = await ffmpeg.CheckAvailabilityAsync();
        Assert.True(okFfmpeg, $"Chưa phát hiện FFmpeg cho test MCP export: {msgFfmpeg}");

        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");
        var dataRoot = Path.Combine(_tempRoot, "mcp_real_render");
        var (exe, _) = ffmpeg.ResolveExecutables();
        var sampleClip = Path.Combine(_tempRoot, "motion.mp4");
        var sampleWav = Path.Combine(_tempRoot, "voice.wav");

        var genClip = Process.Start(new ProcessStartInfo(exe!, $"-y -f lavfi -i testsrc=size=360x640:rate=24 -t 2 -c:v libx264 -pix_fmt yuv420p \"{sampleClip}\"")
        { UseShellExecute = false, CreateNoWindow = true })!;
        await genClip.WaitForExitAsync();
        var genWav = Process.Start(new ProcessStartInfo(exe!, $"-y -f lavfi -i sine=frequency=440:duration=2 \"{sampleWav}\"")
        { UseShellExecute = false, CreateNoWindow = true })!;
        await genWav.WaitForExitAsync();

        using var runtime = await McpStudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);
        var tools = new StudioMcpTools(runtime);
        var projId = JsonDocument.Parse(await tools.CreateProject("MCP FFmpeg Export", "tpl-hai-cho-que", "Test export", "9:16", 45, 2))
            .RootElement.GetProperty("projectId").GetString()!;

        await tools.SaveProductionPlan(
            projId,
            [new ProductionPlanCharacterInput("Cậu Vàng", "Chính", "Chó vàng", "Áo nâu")],
            [new ProductionPlanSceneInput(1, "Cảnh 1", "Cau Vang at tea table", "Alo Mực ơi!", "Cậu Vàng", 2)]);

        var run = (await runtime.Repository.GetLatestWorkflowRunAsync(projId))!;
        await runtime.WorkflowOrchestrator.ImportExternalMediaAssetAsync(run.Id, WorkflowStageKind.Voice, sampleWav);
        await runtime.WorkflowOrchestrator.ImportExternalMediaAssetAsync(run.Id, WorkflowStageKind.Video, sampleClip);

        var outPath = Path.Combine(runtime.ExportsRoot, "codex_export_verified.mp4");
        var exportJson = JsonDocument.Parse(await tools.ExportVideo(projId, null, outPath));
        Assert.True(exportJson.RootElement.GetProperty("success").GetBoolean());
        Assert.True(File.Exists(outPath));
        var probeEl = exportJson.RootElement.GetProperty("ffprobe");
        Assert.True(probeEl.GetProperty("success").GetBoolean());
        Assert.Equal(720, probeEl.GetProperty("width").GetInt32());
        Assert.Equal(1280, probeEl.GetProperty("height").GetInt32());
        Assert.Equal("h264", probeEl.GetProperty("videoCodec").GetString());
    }

    private static string ExtractToolCallText(string jsonRpcLine)
    {
        using var doc = JsonDocument.Parse(jsonRpcLine);
        var content = doc.RootElement.GetProperty("result").GetProperty("content");
        return content[0].GetProperty("text").GetString()!;
    }
}
