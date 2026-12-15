using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;

namespace UltimateStudio.App;

public interface INativeFilePicker
{
    string? PickVideoFile();
    string? PickImageFile();
    string? PickAudioFile() => null;
    string? PickExecutableFile(string title, string filter);
    string? PickSaveMp4File(string suggestedName);
    void OpenExternalHttpsUrl(string url);
}

public sealed class IpcDispatcher
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly StudioRuntime _runtime;
    private readonly INativeFilePicker _picker;
    private readonly CodexMcpStatusService _codexStatus = new();
    private string _activeProjectId = "proj-default";

    public IpcDispatcher(StudioRuntime runtime, INativeFilePicker picker)
    {
        _runtime = runtime;
        _picker = picker;
    }

    public async Task<string> DispatchAsync(string rawMessageJson, CancellationToken ct = default)
    {
        string requestId = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(rawMessageJson);
            var root = doc.RootElement;
            requestId = root.TryGetProperty("requestId", out var idEl) ? idEl.GetString() ?? "" : "";
            var action = root.TryGetProperty("action", out var actEl) ? actEl.GetString() ?? "" : "";
            var payload = root.TryGetProperty("payload", out var payEl) ? payEl : default;

            object? data = action switch
            {
                "bootstrap.state" => await GetBootstrapStateAsync(ct),
                "project.create" => await CreateProjectAsync(payload, ct),
                "project.select" => await SelectProjectAsync(payload, ct),
                "project.create_comedy_demo" => await CreateVietnameseComedyDemoAsync(ct),

                // Creator Core: Production Templates & Unified Workflow Orchestrator
                "template.save" => await SaveTemplateAsync(payload, ct),
                "template.duplicate" => await DuplicateTemplateAsync(payload, ct),
                "template.delete" => await DeleteTemplateAsync(payload, ct),
                "template.create_project" => await CreateProjectFromTemplateAsync(payload, ct),
                "creator.start" => await StartCreatorWorkflowAsync(payload, ct),
                "creator.resume" => await ResumeCreatorWorkflowAsync(payload, ct),
                "creator.retry_stage" => await RetryCreatorStageAsync(payload, ct),
                "creator.cancel" => await CancelCreatorWorkflowAsync(payload, ct),
                "creator.import_script" => await ImportCreatorScriptAsync(payload, ct),
                "creator.set_script_source" => await SetCreatorScriptSourceAsync(payload, ct),
                "creator.pick_import_media" => await PickAndImportCreatorMediaAsync(payload, ct),

                "codex.status" => await _codexStatus.InspectAsync(refreshCli: true, ct),
                "codex.test_mcp_handshake" => await _codexStatus.TestMcpStdioHandshakeAsync(_runtime.DataRoot, ct),
                "codex.save_mcp_config" => await _codexStatus.SaveMcpConfigSafelyAsync(ct),
                "codex.open_terminal" => OpenCodexTerminal(),

                "account.save" => await SaveAccountAsync(payload, ct),
                "account.save_gemini_suite" => await SaveGeminiSuiteAccountAsync(payload, ct),
                "account.toggle_status" => await ToggleAccountStatusAsync(payload, ct),
                "account.delete" => await DeleteAccountAsync(payload, ct),
                "account.discover_google_models" => await DiscoverGoogleModelsAsync(payload, ct),
                "account.open_console" => OpenOfficialAccountConsole(payload),
                "provider.health" => await CheckProviderHealthAsync(payload, ct),

                // AI Model Center & Smart Fallback Routing
                "model.save" => await SaveModelAsync(payload, ct),
                "model.delete" => await DeleteModelAsync(payload, ct),
                "model.toggle" => await ToggleModelAsync(payload, ct),
                "model.set_default" => await SetDefaultModelAsync(payload, ct),
                "model.test" => await TestModelAccessAsync(payload, ct),
                "routing.save" => await SaveStageRoutingAsync(payload, ct),
                "router.select_model" => await SelectSmartModelAsync(payload, ct),

                // Credit Guard
                "budget.update" => await UpdateBudgetAsync(payload, ct),
                "credit.estimate_project" => await EstimateProjectCostAsync(payload, ct),

                // AI Director & Character Profiles
                "script.generate" => await GenerateScriptAsync(payload, ct),
                "scenes.save" => await SaveScenesAsync(payload, ct),
                "character.save" => await SaveCharacterAsync(payload, ct),
                "character.delete" => await DeleteCharacterAsync(payload, ct),

                // Image & Voice Studios
                "image.generate" => await GenerateImageAsync(payload, ct),
                "voice.generate" => await GenerateVoiceAsync(payload, ct),

                // Video PRO & Assisted Production Handoff
                "job.estimate" => EstimateJob(payload),
                "job.submit_direct" => await SubmitDirectJobAsync(payload, ct),
                "job.reconcile" => await ReconcileJobAsync(payload, ct),
                "job.cancel" => await CancelJobAsync(payload, ct),
                "job.fallback_recommendations" => await GetFallbackRecommendationsAsync(payload, ct),
                "handoff.prepare" => PrepareHandoff(payload),
                "handoff.open_url" => OpenAllowedProviderUrl(payload),
                "handoff.build_production_package" => await BuildProductionHandoffBundleAsync(payload, ct),
                "handoff.assign_scene_video" => await PickAndImportSceneVideoAsync(payload, ct),
                "video.pick_import" => await PickAndImportVideoAsync(payload, ct),
                "image.pick_reference" => PickReferenceImage(),
                "asset.export" => await ExportAssetAsync(payload, ct),

                // Auto Editor (FFmpeg + FFprobe)
                "editor.check_ffmpeg" => await CheckFfmpegAsync(ct),
                "editor.pick_ffmpeg_path" => await PickFfmpegPathAsync(ct),
                "editor.set_ffmpeg_path" => await SetFfmpegPathAsync(payload, ct),
                "editor.probe_media" => await ProbeAssetAsync(payload, ct),
                "editor.render_mp4" => await RenderAutoEditorAsync(payload, ct),

                _ => throw new InvalidOperationException($"Hành động IPC '{action}' không nằm trong allowlist.")
            };

            return JsonSerializer.Serialize(new { requestId, ok = true, data }, JsonOptions);
        }
        catch (Exception ex)
        {
            _runtime.Logger.Warn($"IPC error: {ex.Message}");
            return JsonSerializer.Serialize(new
            {
                requestId,
                ok = false,
                error = LogRedactor.Redact(ex.Message)
            }, JsonOptions);
        }
    }

    private async Task<object> GetBootstrapStateAsync(CancellationToken ct)
    {
        await _runtime.RefreshModelAccountStatusesAsync(ct);

        var projects = await _runtime.Repository.ListProjectsAsync(ct);
        if (projects.All(p => p.Id != _activeProjectId) && projects.Count > 0)
        {
            _activeProjectId = projects[0].Id;
        }

        var providers = _runtime.ProviderRegistry.GetProviders();
        var models = _runtime.ProviderRegistry.GetModels();
        var accounts = await _runtime.AccountManager.ListAccountsAsync(null, ct);
        var routings = await _runtime.Repository.ListStageRoutingsAsync(ct);
        var budget = await _runtime.CreditManager.GetSummaryAsync(_activeProjectId, ct);
        var ledger = await _runtime.CreditManager.GetLedgerAsync(_activeProjectId, ct);
        var jobs = await _runtime.Repository.ListJobsAsync(_activeProjectId, ct);
        var assets = await _runtime.Repository.ListAssetsAsync(_activeProjectId, ct);
        var scenes = await _runtime.Repository.ListScenesAsync(_activeProjectId, ct);
        var characters = await _runtime.Repository.ListCharactersAsync(_activeProjectId, ct);
        var ffmpegStatus = await _runtime.MediaEditor.GetToolStatusAsync(ct);

        var discoveredModels = await _runtime.Repository.ListDiscoveredModelsAsync(null, ct);
        var defaultCostEstimate = await _runtime.CreditManager.EstimateProjectCostAsync(
            new ProjectCostEstimateRequest(_activeProjectId, 60, 10, 2, true), ct);
        var templates = await _runtime.Repository.ListTemplatesAsync(ct);
        var activeWorkflowRun = await _runtime.Repository.GetLatestWorkflowRunAsync(_activeProjectId, ct);
        var usageStats = await _runtime.Repository.ListUsageStatsAsync(null, ct);
        var codex = await _codexStatus.InspectAsync(refreshCli: false, ct);

        return new
        {
            appVersion = "0.2.6-p0",
            activeProjectId = _activeProjectId,
            dataRoot = _runtime.DataRoot,
            catalogVersion = _runtime.ProviderRegistry.CatalogVersion,
            projects,
            templates,
            activeWorkflowRun,
            providers,
            models,
            accounts,
            discoveredModels,
            routings,
            budget,
            costEstimate = defaultCostEstimate,
            ledger,
            jobs,
            assets,
            scenes,
            characters,
            ffmpeg = new
            {
                available = ffmpegStatus.FfmpegAvailable,
                ffprobeAvailable = ffmpegStatus.FfprobeAvailable,
                ffmpegPath = ffmpegStatus.FfmpegPath,
                ffprobePath = ffmpegStatus.FfprobePath,
                info = ffmpegStatus.VersionLine,
                encoders = ffmpegStatus.Encoders,
                installGuide = ffmpegStatus.InstallGuide
            },
            codex,
            usageStats,
            logs = _runtime.Logger.GetRecentLines(50)
        };
    }

    private async Task<object> CreateProjectAsync(JsonElement payload, CancellationToken ct)
    {
        var name = GetRequiredString(payload, "name");
        var desc = GetOptionalString(payload, "description") ?? string.Empty;
        var now = DateTimeOffset.UtcNow;
        var project = new Project(
            Id: $"proj-{Guid.NewGuid():N}"[..14],
            Name: name.Trim(),
            Description: desc.Trim(),
            DefaultProviderId: null,
            DefaultAccountId: null,
            CreatedAt: now,
            UpdatedAt: now);
        await _runtime.Repository.SaveProjectAsync(project, ct);
        await _runtime.CreditManager.GetOrCreatePolicyAsync(project.Id, ct);
        _activeProjectId = project.Id;
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> SelectProjectAsync(JsonElement payload, CancellationToken ct)
    {
        var projectId = GetRequiredString(payload, "projectId");
        var project = await _runtime.Repository.GetProjectAsync(projectId, ct)
            ?? throw new InvalidOperationException("Dự án không tồn tại.");
        _activeProjectId = project.Id;
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> CreateVietnameseComedyDemoAsync(CancellationToken ct)
    {
        const string demoId = "proj-demo-cho-que";
        var now = DateTimeOffset.UtcNow;
        var demoProject = new Project(
            Id: demoId,
            Name: "Ultimate Studio — Vietnamese AI Comedy Demo",
            Description: "Demo 9:16 (36s, 6 cảnh) hài hước về 2 chú chó quê Việt Nam hành xử như người.",
            DefaultProviderId: "google_ai_studio_text",
            DefaultAccountId: null,
            CreatedAt: now,
            UpdatedAt: now);
        await _runtime.Repository.SaveProjectAsync(demoProject, ct);
        await _runtime.CreditManager.GetOrCreatePolicyAsync(demoId, ct);

        // 2 consistent Character Profiles
        var char1 = new CharacterProfile(
            Id: "chr-cau-vang",
            ProjectId: demoId,
            Name: "Cậu Vàng",
            Role: "Chú chó vàng quê triết lý, nghiêm túc thái quá",
            AppearanceDescription: "Vietnamese yellow village dog (chó cỏ lông vàng mượt), expressive eyebrows, standing upright at tea table",
            OutfitDescription: "Áo bà ba nâu đất sờn vai, khăn rằn vắt cổ",
            VoiceName: "Fenrir",
            ReferenceImageAssetId: null,
            UpdatedAt: now);
        var char2 = new CharacterProfile(
            Id: "chr-muc-li",
            ProjectId: demoId,
            Name: "Mực Lì",
            Role: "Chú chó đen lém lỉnh, chuyên phản biện tấu hài",
            AppearanceDescription: "Black Vietnamese village dog with white paws and floppy ears, mischievous grin",
            OutfitDescription: "Áo sơ mi hoa cúc cũ, mũ cói nhỏ lệch một bên",
            VoiceName: "Puck",
            ReferenceImageAssetId: null,
            UpdatedAt: now);
        await _runtime.Repository.SaveCharacterAsync(char1, ct);
        await _runtime.Repository.SaveCharacterAsync(char2, ct);

        // 6 comedy scenes (6s x 6 = 36s, 9:16 vertical)
        var scenes = new List<SceneDraft>
        {
            new("scn-demo-1", demoId, 1, "Bàn trà đầu ngõ",
                "9:16 vertical cinematic shot, Vietnamese brick porch at sunrise, yellow dog in brown ao ba ba (Cau Vang) sipping hot tea seriously beside black dog in floral shirt (Muc Li).",
                "Sáng nay trời se lạnh, làm ngụm trà nóng tính chuyện đại sự đi Mực.",
                "Cậu Vàng", 6, null, null, null, now),
            new("scn-demo-2", demoId, 2, "Mực Lì phản biện",
                "9:16 vertical close-up, black dog Muc Li with crooked straw hat squinting suspiciously while holding a teacup, warm countryside light.",
                "Đại sự gì nữa? Hôm qua ông bảo canh cổng mà ngủ gật mất tiêu đôi dép của bà Hai!",
                "Mực Lì", 6, null, null, null, now),
            new("scn-demo-3", demoId, 3, "Chiến lược giữ thể diện",
                "9:16 vertical medium shot, yellow dog Cau Vang gesturing dramatically with one paw like a village elder explaining a grand plan.",
                "Đó là chiến thuật thả mồi nhử! Giờ ta phải chuyển sang sủa theo khung giờ vàng.",
                "Cậu Vàng", 6, null, null, null, now),
            new("scn-demo-4", demoId, 4, "Phát hiện xe bán cá",
                "9:16 vertical dynamic shot, both dogs ears perked up simultaneously looking toward the dusty village alley, comic anticipation.",
                "Khoan! Nghe tiếng xe cô Tư bán cá khô đầu xóm kìa!",
                "Mực Lì", 6, null, null, null, now),
            new("scn-demo-5", demoId, 5, "Quên hết triết lý",
                "9:16 vertical comic wide shot, both dogs tossing aside their serious tea posture and rushing happily down the sunlit village path.",
                "Đại sự để chiều tính! Chạy nhanh kẻo hết phần cá nục kho!",
                "Cậu Vàng", 6, null, null, null, now),
            new("scn-demo-6", demoId, 6, "Kết thúc hài hước",
                "9:16 vertical warm ending shot, two dogs sitting side by side satisfied on the porch step, teacup tipped slightly, gentle comedy vibe.",
                "Ăn no mới có sức làm triết gia cổng xóm chứ ông bạn!",
                "Mực Lì", 6, null, null, null, now)
        };
        await _runtime.Repository.SaveScenesAsync(demoId, scenes, ct);

        // Configure recommended P0 stage routing
        await _runtime.Repository.SaveStageRoutingAsync(new StageRoutingConfig(ModelTaskType.ScriptPrompt, "google_ai_studio_text", "gemini-3.1-flash-lite", null, null, now), ct);
        await _runtime.Repository.SaveStageRoutingAsync(new StageRoutingConfig(ModelTaskType.ImageStoryboard, "cloudflare_workers_ai", "@cf/black-forest-labs/flux-1-schnell", null, null, now), ct);
        await _runtime.Repository.SaveStageRoutingAsync(new StageRoutingConfig(ModelTaskType.VoiceTts, "google_ai_studio_tts", "gemini-3.8-flash-tts", "google_ai_studio_tts", "gemini-3.8-flash-lite-tts", now), ct);
        await _runtime.Repository.SaveStageRoutingAsync(new StageRoutingConfig(ModelTaskType.VideoGeneration, "gemini_omni", "gemini-omni-1.2-flash", "google_flow_handoff", "google-flow-web", now), ct);

        _activeProjectId = demoId;
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> SaveAccountAsync(JsonElement payload, CancellationToken ct)
    {
        var accountId = GetOptionalString(payload, "id");
        var providerId = GetRequiredString(payload, "providerId");
        var label = GetRequiredString(payload, "label");
        var authType = GetOptionalString(payload, "authType") ?? "API_KEY";
        var rawSecret = GetOptionalString(payload, "secret");
        var scopeNote = GetOptionalString(payload, "scopeNote") ?? string.Empty;
        var channelStr = GetOptionalString(payload, "channelType");
        GoogleAccessChannel? channelType = !string.IsNullOrWhiteSpace(channelStr) && Enum.TryParse<GoogleAccessChannel>(channelStr, true, out var parsedChannel)
            ? parsedChannel
            : null;
        var extProjectId = GetOptionalString(payload, "externalProjectId");

        await _runtime.AccountManager.AddOrUpdateAccountAsync(
            accountId, providerId, label, authType, rawSecret, scopeNote, ct, channelType, extProjectId);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> SaveGeminiSuiteAccountAsync(JsonElement payload, CancellationToken ct)
    {
        var label = GetOptionalString(payload, "label") ?? "Gemini API Chính";
        var apiKey = GetRequiredString(payload, "apiKey");
        var scopeNote = GetOptionalString(payload, "scopeNote") ?? "Free Tier (Gemini-First: Script + AI Director + TTS)";
        var verifyNow = payload.TryGetProperty("verifyAndSync", out var vs) && vs.GetBoolean();

        var created = await _runtime.AccountManager.SaveGeminiUnifiedKeyAsync(label, apiKey, scopeNote, ct);
        GoogleDiscoveryResult? discovery = null;
        if (verifyNow && created.Count > 0)
        {
            discovery = await _runtime.GoogleDiscovery.DiscoverModelsAsync(created[0], apiKey.Trim(), _runtime.ProviderRegistry, ct);
            if (discovery.Success)
            {
                await _runtime.Repository.SaveDiscoveredModelsAsync(created[0].Id, discovery.Models, ct);
                await _runtime.AccountManager.MarkAccountSyncedAsync(created[0].Id, discovery.SyncedAt, ct);
            }
        }

        return new { accounts = created, discovery, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> ToggleAccountStatusAsync(JsonElement payload, CancellationToken ct)
    {
        var accountId = GetRequiredString(payload, "accountId");
        var current = await _runtime.AccountManager.GetAccountAsync(accountId, ct)
            ?? throw new InvalidOperationException("Không tìm thấy tài khoản.");
        var nextStatus = current.Status == AccountStatus.Disabled ? AccountStatus.Ready : AccountStatus.Disabled;
        await _runtime.AccountManager.SetAccountStatusAsync(accountId, nextStatus, null, ct);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> DiscoverGoogleModelsAsync(JsonElement payload, CancellationToken ct)
    {
        var accountId = GetRequiredString(payload, "accountId");
        var account = await _runtime.AccountManager.GetAccountAsync(accountId, ct)
            ?? throw new InvalidOperationException("Không tìm thấy tài khoản.");
        var secret = await _runtime.AccountManager.ResolveSecretAsync(accountId, ct) ?? string.Empty;

        var discovery = await _runtime.GoogleDiscovery.DiscoverModelsAsync(
            account, secret, _runtime.ProviderRegistry, ct);
        if (discovery.Success)
        {
            await _runtime.Repository.SaveDiscoveredModelsAsync(accountId, discovery.Models, ct);
            await _runtime.AccountManager.MarkAccountSyncedAsync(accountId, discovery.SyncedAt, ct);
        }

        return new { discovery, state = await GetBootstrapStateAsync(ct) };
    }

    private object OpenOfficialAccountConsole(JsonElement payload)
    {
        var channelStr = GetOptionalString(payload, "channelType") ?? "GoogleAiStudioApi";
        var url = channelStr switch
        {
            nameof(GoogleAccessChannel.GoogleFlowSubscription) => "https://labs.google/fx/tools/flow",
            nameof(GoogleAccessChannel.GoogleCloudVertexAi) => "https://console.cloud.google.com/vertex-ai",
            "google_ai_studio" => "https://aistudio.google.com/",
            "cloudflare" => "https://dash.cloudflare.com/",
            "minimax" => "https://platform.minimax.io/",
            "kling" => "https://kling.ai/dev",
            "codex_mcp" => "https://developers.openai.com/codex/mcp",
            "codex_auth" => "https://developers.openai.com/codex/auth",
            _ => "https://aistudio.google.com/apikey"
        };
        _picker.OpenExternalHttpsUrl(url);
        return new { launchedUrl = url };
    }

    private async Task<object> DeleteAccountAsync(JsonElement payload, CancellationToken ct)
    {
        var accountId = GetRequiredString(payload, "accountId");
        await _runtime.AccountManager.DeleteAccountAsync(accountId, ct);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> CheckProviderHealthAsync(JsonElement payload, CancellationToken ct)
    {
        var providerId = GetRequiredString(payload, "providerId");
        var videoAdapter = _runtime.ProviderRegistry.FindAdapter(providerId);
        if (videoAdapter is not null)
        {
            return await videoAdapter.HealthAsync(ct);
        }

        var provider = _runtime.ProviderRegistry.FindProvider(providerId)
            ?? throw new InvalidOperationException($"Provider '{providerId}' chưa đăng ký.");
        if (provider.IntegrationMode == IntegrationMode.LocalTool)
        {
            var (ok, info) = await _runtime.MediaEditor.CheckAvailabilityAsync(ct);
            return new ProviderHealthResult(providerId, ok, ok ? "AVAILABLE" : "UNAVAILABLE", info,
                ok ? ModelRuntimeStatus.Available : ModelRuntimeStatus.Unavailable);
        }

        var models = _runtime.ProviderRegistry.GetModels(providerId);
        var accounts = await _runtime.AccountManager.ListAccountsAsync(providerId, ct);
        var acc = accounts.FirstOrDefault(a => a.Status == AccountStatus.Ready);
        if (models.Count > 0 && acc is not null)
        {
            var secret = await _runtime.AccountManager.ResolveSecretAsync(acc.Id, ct) ?? string.Empty;
            var textAdapter = _runtime.ProviderRegistry.FindTextAdapter(providerId);
            if (textAdapter is not null) return await textAdapter.CheckAccountAccessAsync(models[0], acc, secret, ct);
            var ttsAdapter = _runtime.ProviderRegistry.FindTtsAdapter(providerId);
            if (ttsAdapter is not null) return await ttsAdapter.CheckAccountAccessAsync(models[0], acc, secret, ct);
            var imgAdapter = _runtime.ProviderRegistry.FindImageAdapter(providerId);
            if (imgAdapter is not null) return await imgAdapter.CheckAccountAccessAsync(models[0], acc, secret, ct);
        }

        return new ProviderHealthResult(providerId, false, "UNCONFIGURED",
            "Chưa có tài khoản sẵn sàng cho provider này để kiểm tra kết nối.", ModelRuntimeStatus.Unconfigured);
    }

    private async Task<object> SaveModelAsync(JsonElement payload, CancellationToken ct)
    {
        var providerId = GetRequiredString(payload, "providerId");
        var modelId = GetRequiredString(payload, "id");
        var displayName = GetRequiredString(payload, "displayName");
        var taskType = Enum.Parse<ModelTaskType>(GetRequiredString(payload, "taskType"), true);
        var costSource = Enum.Parse<CostSourceType>(GetOptionalString(payload, "costSource") ?? "PaidApi", true);
        var pricingUnit = GetOptionalString(payload, "pricingUnit") ?? "USD";
        decimal? unitPrice = payload.TryGetProperty("estimatedUnitPrice", out var upEl) && upEl.ValueKind == JsonValueKind.Number
            ? upEl.GetDecimal()
            : null;
        var quotaScope = GetOptionalString(payload, "quotaScope") ?? string.Empty;
        var fallbackKey = GetOptionalString(payload, "fallbackModelKey");
        var isEnabled = !payload.TryGetProperty("isEnabled", out var enEl) || enEl.GetBoolean();
        var isDefault = payload.TryGetProperty("isDefaultForTask", out var defEl) && defEl.GetBoolean();

        var existing = _runtime.ProviderRegistry.FindModel(providerId, modelId);
        var model = existing is not null
            ? existing with
            {
                DisplayName = displayName.Trim(),
                TaskType = taskType,
                CostSource = costSource,
                PricingUnit = pricingUnit,
                EstimatedUnitPrice = unitPrice,
                QuotaScope = quotaScope,
                FallbackModelKey = fallbackKey,
                IsEnabled = isEnabled,
                IsDefaultForTask = isDefault
            }
            : new ModelCapability(
                Id: modelId.Trim(),
                ProviderId: providerId,
                DisplayName: displayName.Trim(),
                SupportsT2V: taskType == ModelTaskType.VideoGeneration,
                SupportsI2V: false,
                SupportedDurationsSec: taskType == ModelTaskType.VideoGeneration ? [4, 6, 8] : [],
                SupportedRatios: taskType == ModelTaskType.VideoGeneration ? ["16:9", "9:16"] : [],
                SupportedResolutions: taskType == ModelTaskType.VideoGeneration ? ["720p"] : [],
                SupportsAudio: taskType is ModelTaskType.VoiceTts or ModelTaskType.VideoGeneration,
                PricingUnit: pricingUnit,
                EstimatedUnitPrice: unitPrice,
                QuotaScope: quotaScope,
                LastVerified: DateTimeOffset.UtcNow.ToString("yyyy-MM-dd"),
                DocUrl: "",
                TaskType: taskType,
                CostSource: costSource,
                IsEnabled: isEnabled,
                IsDefaultForTask: isDefault,
                FallbackModelKey: fallbackKey,
                RuntimeStatus: ModelRuntimeStatus.Unconfigured);

        if (model.IsDefaultForTask)
        {
            await ClearOtherDefaultsForTaskAsync(model.TaskType, model.ProviderId, model.Id, ct);
        }

        _runtime.ProviderRegistry.UpsertModel(model);
        await _runtime.Repository.SaveModelCapabilityAsync(model, ct);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task ClearOtherDefaultsForTaskAsync(
        ModelTaskType taskType,
        string keepProviderId,
        string keepModelId,
        CancellationToken ct)
    {
        foreach (var item in _runtime.ProviderRegistry.GetModels(null, taskType))
        {
            if (item.IsDefaultForTask &&
                !(string.Equals(item.ProviderId, keepProviderId, StringComparison.OrdinalIgnoreCase) &&
                  string.Equals(item.Id, keepModelId, StringComparison.OrdinalIgnoreCase)))
            {
                var cleared = item with { IsDefaultForTask = false };
                _runtime.ProviderRegistry.UpsertModel(cleared);
                await _runtime.Repository.SaveModelCapabilityAsync(cleared, ct);
            }
        }
    }

    private async Task<object> DeleteModelAsync(JsonElement payload, CancellationToken ct)
    {
        var providerId = GetRequiredString(payload, "providerId");
        var modelId = GetRequiredString(payload, "modelId");
        _runtime.ProviderRegistry.RemoveModel(providerId, modelId);
        await _runtime.Repository.DeleteModelCapabilityAsync(providerId, modelId, ct);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> ToggleModelAsync(JsonElement payload, CancellationToken ct)
    {
        var providerId = GetRequiredString(payload, "providerId");
        var modelId = GetRequiredString(payload, "modelId");
        var isEnabled = payload.GetProperty("isEnabled").GetBoolean();
        var model = _runtime.ProviderRegistry.FindModel(providerId, modelId)
            ?? throw new InvalidOperationException("Model không tồn tại.");
        var updated = model with { IsEnabled = isEnabled };
        _runtime.ProviderRegistry.UpsertModel(updated);
        await _runtime.Repository.SaveModelCapabilityAsync(updated, ct);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> SetDefaultModelAsync(JsonElement payload, CancellationToken ct)
    {
        var providerId = GetRequiredString(payload, "providerId");
        var modelId = GetRequiredString(payload, "modelId");
        var target = _runtime.ProviderRegistry.FindModel(providerId, modelId)
            ?? throw new InvalidOperationException("Model không tồn tại.");

        foreach (var item in _runtime.ProviderRegistry.GetModels(null, target.TaskType))
        {
            var next = item with { IsDefaultForTask = item.ProviderId == providerId && item.Id == modelId };
            _runtime.ProviderRegistry.UpsertModel(next);
            await _runtime.Repository.SaveModelCapabilityAsync(next, ct);
        }

        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> TestModelAccessAsync(JsonElement payload, CancellationToken ct)
    {
        var providerId = GetRequiredString(payload, "providerId");
        var modelId = GetRequiredString(payload, "modelId");
        var accountId = GetOptionalString(payload, "accountId");
        var model = _runtime.ProviderRegistry.FindModel(providerId, modelId)
            ?? throw new InvalidOperationException("Model không tồn tại.");

        if (model.TaskType == ModelTaskType.LocalEditing)
        {
            var (ok, info) = await _runtime.MediaEditor.CheckAvailabilityAsync(ct);
            var st = ok ? ModelRuntimeStatus.Available : ModelRuntimeStatus.Unavailable;
            _runtime.ProviderRegistry.UpdateModelStatus(providerId, modelId, st);
            await _runtime.Repository.SaveModelCapabilityAsync(model with { RuntimeStatus = st }, ct);
            return new { result = new ProviderHealthResult(providerId, ok, st.ToString(), info, st), state = await GetBootstrapStateAsync(ct) };
        }

        if (model.RuntimeStatus == ModelRuntimeStatus.Deprecated)
        {
            return new
            {
                result = new ProviderHealthResult(providerId, false, "DEPRECATED", $"Model '{model.Id}' đã ngừng/legacy; hãy dùng model thay thế mới.", ModelRuntimeStatus.Deprecated),
                state = await GetBootstrapStateAsync(ct)
            };
        }

        var provider = _runtime.ProviderRegistry.FindProvider(providerId);
        if (provider?.IntegrationMode == IntegrationMode.HandoffOnly)
        {
            return new
            {
                result = new ProviderHealthResult(providerId, true, "AVAILABLE", "Handoff thủ công sẵn sàng (không phải API).", ModelRuntimeStatus.Available),
                state = await GetBootstrapStateAsync(ct)
            };
        }

        var accounts = await _runtime.AccountManager.ListAccountsAsync(providerId, ct);
        var acc = !string.IsNullOrWhiteSpace(accountId)
            ? accounts.FirstOrDefault(a => a.Id == accountId)
            : accounts.FirstOrDefault(a => a.Status == AccountStatus.Ready);

        if (acc is null || acc.Status != AccountStatus.Ready)
        {
            _runtime.ProviderRegistry.UpdateModelStatus(providerId, modelId, ModelRuntimeStatus.Unconfigured);
            await _runtime.Repository.SaveModelCapabilityAsync(model with { RuntimeStatus = ModelRuntimeStatus.Unconfigured }, ct);
            return new
            {
                result = new ProviderHealthResult(providerId, false, "UNCONFIGURED", "Chưa có tài khoản/API key cho provider này.", ModelRuntimeStatus.Unconfigured),
                state = await GetBootstrapStateAsync(ct)
            };
        }

        var secret = await _runtime.AccountManager.ResolveSecretAsync(acc.Id, ct) ?? string.Empty;
        ProviderHealthResult check;
        if (_runtime.ProviderRegistry.FindTextAdapter(providerId) is { } txt)
        {
            check = await txt.CheckAccountAccessAsync(model, acc, secret, ct);
        }
        else if (_runtime.ProviderRegistry.FindTtsAdapter(providerId) is { } tts)
        {
            check = await tts.CheckAccountAccessAsync(model, acc, secret, ct);
        }
        else if (_runtime.ProviderRegistry.FindImageAdapter(providerId) is { } img)
        {
            check = await img.CheckAccountAccessAsync(model, acc, secret, ct);
        }
        else if (_runtime.ProviderRegistry.FindAdapter(providerId) is { } vid)
        {
            check = await vid.HealthAsync(ct);
            check = check with { SuggestedStatus = check.IsReachable ? ModelRuntimeStatus.NotRunLive : ModelRuntimeStatus.Unavailable };
        }
        else
        {
            check = new ProviderHealthResult(providerId, false, "UNAVAILABLE", "Chưa có adapter.", ModelRuntimeStatus.Unavailable);
        }

        var finalStatus = check.SuggestedStatus ?? (check.IsReachable ? ModelRuntimeStatus.Available : ModelRuntimeStatus.Unavailable);
        _runtime.ProviderRegistry.UpdateModelStatus(providerId, modelId, finalStatus);
        await _runtime.Repository.SaveModelCapabilityAsync(model with { RuntimeStatus = finalStatus }, ct);

        return new { result = check, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> SaveStageRoutingAsync(JsonElement payload, CancellationToken ct)
    {
        var taskType = Enum.Parse<ModelTaskType>(GetRequiredString(payload, "taskType"), true);
        var primaryProvider = GetRequiredString(payload, "primaryProviderId");
        var primaryModel = GetRequiredString(payload, "primaryModelId");
        var fallbackProvider = GetOptionalString(payload, "fallbackProviderId");
        var fallbackModel = GetOptionalString(payload, "fallbackModelId");

        var routing = new StageRoutingConfig(
            taskType, primaryProvider, primaryModel, fallbackProvider, fallbackModel, DateTimeOffset.UtcNow);
        await _runtime.Repository.SaveStageRoutingAsync(routing, ct);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> UpdateBudgetAsync(JsonElement payload, CancellationToken ct)
    {
        var projectId = GetOptionalString(payload, "projectId") ?? _activeProjectId;
        var modeStr = GetRequiredString(payload, "mode");
        var mode = Enum.Parse<BudgetMode>(modeStr, ignoreCase: true);
        var limit = payload.GetProperty("approvedLimitUsd").GetDecimal();
        var allowUnknown = payload.TryGetProperty("allowUnknownCost", out var u) && u.GetBoolean();
        RoutingMode? routingMode = payload.TryGetProperty("routingMode", out var rmEl) &&
            rmEl.ValueKind == JsonValueKind.String &&
            Enum.TryParse<RoutingMode>(rmEl.GetString(), true, out var parsedRm)
            ? parsedRm
            : null;

        await _runtime.CreditManager.UpdatePolicyAsync(projectId, mode, limit, allowUnknown, ct, routingMode);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> EstimateProjectCostAsync(JsonElement payload, CancellationToken ct)
    {
        var projectId = GetOptionalString(payload, "projectId") ?? _activeProjectId;
        var durationSec = payload.TryGetProperty("durationSec", out var dEl) ? dEl.GetInt32() : 60;
        var sceneCount = payload.TryGetProperty("sceneCount", out var sEl) ? sEl.GetInt32() : 10;
        var retryBuffer = payload.TryGetProperty("retryBufferCount", out var rEl) ? rEl.GetInt32() : 2;
        var requireMotion = !payload.TryGetProperty("requireMotionVideo", out var mEl) || mEl.GetBoolean();

        return await _runtime.CreditManager.EstimateProjectCostAsync(
            new ProjectCostEstimateRequest(projectId, durationSec, sceneCount, retryBuffer, requireMotion), ct);
    }

    private async Task<object> SelectSmartModelAsync(JsonElement payload, CancellationToken ct)
    {
        var projectId = GetOptionalString(payload, "projectId") ?? _activeProjectId;
        var taskType = Enum.Parse<ModelTaskType>(GetRequiredString(payload, "taskType"), true);
        RoutingMode? mode = payload.TryGetProperty("routingMode", out var rmEl) &&
            rmEl.ValueKind == JsonValueKind.String &&
            Enum.TryParse<RoutingMode>(rmEl.GetString(), true, out var parsedRm)
            ? parsedRm
            : null;
        var requireVi = !payload.TryGetProperty("requireVietnamese", out var vEl) || vEl.GetBoolean();
        return await _runtime.SmartRouter.SelectBestModelAsync(projectId, taskType, mode, requireVi, null, null, ct);
    }

    private async Task<object> GenerateScriptAsync(JsonElement payload, CancellationToken ct)
    {
        var req = new ScriptGenerationRequest(
            ProjectId: GetOptionalString(payload, "projectId") ?? _activeProjectId,
            ProviderId: GetRequiredString(payload, "providerId"),
            ModelId: GetRequiredString(payload, "modelId"),
            AccountId: GetRequiredString(payload, "accountId"),
            Idea: GetRequiredString(payload, "idea"),
            Style: GetOptionalString(payload, "style") ?? "Hài hước, gần gũi",
            TargetSceneCount: payload.TryGetProperty("sceneCount", out var sc) ? sc.GetInt32() : 4,
            Language: GetOptionalString(payload, "language") ?? "vi");

        var res = await _runtime.ProductionEngine.RunScriptStageAsync(req, ct);
        return new { result = res, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> SaveScenesAsync(JsonElement payload, CancellationToken ct)
    {
        var scenesEl = payload.GetProperty("scenes");
        var list = new List<SceneDraft>();
        var idx = 1;
        foreach (var el in scenesEl.EnumerateArray())
        {
            list.Add(new SceneDraft(
                Id: GetOptionalString(el, "id") ?? $"scn-{Guid.NewGuid():N}"[..14],
                ProjectId: _activeProjectId,
                SceneIndex: el.TryGetProperty("sceneIndex", out var si) ? si.GetInt32() : idx,
                Title: GetOptionalString(el, "title") ?? $"Cảnh {idx}",
                VisualPrompt: GetOptionalString(el, "visualPrompt") ?? "",
                Dialogue: GetOptionalString(el, "dialogue") ?? "",
                Speaker: GetOptionalString(el, "speaker") ?? "Narrator",
                DurationSec: el.TryGetProperty("durationSec", out var dur) ? dur.GetInt32() : 6,
                StoryboardAssetId: GetOptionalString(el, "storyboardAssetId"),
                VideoJobId: GetOptionalString(el, "videoJobId"),
                AudioAssetId: GetOptionalString(el, "audioAssetId"),
                UpdatedAt: DateTimeOffset.UtcNow));
            idx++;
        }

        await _runtime.Repository.SaveScenesAsync(_activeProjectId, list, ct);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> SaveCharacterAsync(JsonElement payload, CancellationToken ct)
    {
        var id = GetOptionalString(payload, "id");
        var name = GetRequiredString(payload, "name");
        var role = GetOptionalString(payload, "role") ?? string.Empty;
        var appearance = GetRequiredString(payload, "appearanceDescription");
        var outfit = GetOptionalString(payload, "outfitDescription") ?? string.Empty;
        var voice = GetOptionalString(payload, "voiceName") ?? "Kore";
        var refImg = GetOptionalString(payload, "referenceImageAssetId");

        var character = new CharacterProfile(
            Id: string.IsNullOrWhiteSpace(id) ? $"chr-{Guid.NewGuid():N}"[..12] : id.Trim(),
            ProjectId: _activeProjectId,
            Name: name.Trim(),
            Role: role.Trim(),
            AppearanceDescription: appearance.Trim(),
            OutfitDescription: outfit.Trim(),
            VoiceName: voice.Trim(),
            ReferenceImageAssetId: refImg,
            UpdatedAt: DateTimeOffset.UtcNow);
        await _runtime.Repository.SaveCharacterAsync(character, ct);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> DeleteCharacterAsync(JsonElement payload, CancellationToken ct)
    {
        var id = GetRequiredString(payload, "characterId");
        await _runtime.Repository.DeleteCharacterAsync(id, ct);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> GenerateImageAsync(JsonElement payload, CancellationToken ct)
    {
        var req = new ImageGenerationRequest(
            ProjectId: GetOptionalString(payload, "projectId") ?? _activeProjectId,
            ProviderId: GetRequiredString(payload, "providerId"),
            ModelId: GetRequiredString(payload, "modelId"),
            AccountId: GetRequiredString(payload, "accountId"),
            Prompt: GetRequiredString(payload, "prompt"),
            Steps: payload.TryGetProperty("steps", out var st) ? st.GetInt32() : 4,
            Seed: payload.TryGetProperty("seed", out var sd) && sd.ValueKind == JsonValueKind.Number ? sd.GetInt32() : null,
            SceneId: GetOptionalString(payload, "sceneId"));

        var res = await _runtime.ProductionEngine.RunImageStageAsync(req, ct);
        return new { result = res, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> GenerateVoiceAsync(JsonElement payload, CancellationToken ct)
    {
        var req = new TtsGenerationRequest(
            ProjectId: GetOptionalString(payload, "projectId") ?? _activeProjectId,
            ProviderId: GetRequiredString(payload, "providerId"),
            ModelId: GetRequiredString(payload, "modelId"),
            AccountId: GetRequiredString(payload, "accountId"),
            Text: GetRequiredString(payload, "text"),
            VoiceName: GetOptionalString(payload, "voiceName") ?? "Kore",
            StyleInstruction: GetOptionalString(payload, "styleInstruction"),
            SceneId: GetOptionalString(payload, "sceneId"));

        var res = await _runtime.ProductionEngine.RunVoiceStageAsync(req, ct);
        return new { result = res, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> CheckFfmpegAsync(CancellationToken ct)
    {
        var st = await _runtime.MediaEditor.GetToolStatusAsync(ct);
        return new
        {
            available = st.FfmpegAvailable,
            ffprobeAvailable = st.FfprobeAvailable,
            ffmpegPath = st.FfmpegPath,
            ffprobePath = st.FfprobePath,
            info = st.VersionLine,
            encoders = st.Encoders,
            installGuide = st.InstallGuide
        };
    }

    private async Task<object> PickFfmpegPathAsync(CancellationToken ct)
    {
        var exe = _picker.PickExecutableFile("Chọn ffmpeg.exe", "FFmpeg Executable (ffmpeg.exe)|ffmpeg.exe|All Executables (*.exe)|*.exe");
        if (string.IsNullOrWhiteSpace(exe))
        {
            return new { cancelled = true };
        }

        _runtime.MediaEditor.SetCustomFfmpegPath(exe);
        await _runtime.Repository.SetSettingAsync("ffmpeg_custom_path", exe, ct);
        return new { cancelled = false, path = exe, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> SetFfmpegPathAsync(JsonElement payload, CancellationToken ct)
    {
        var exe = GetOptionalString(payload, "path");
        _runtime.MediaEditor.SetCustomFfmpegPath(exe);
        await _runtime.Repository.SetSettingAsync("ffmpeg_custom_path", exe, ct);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> ProbeAssetAsync(JsonElement payload, CancellationToken ct)
    {
        var assetId = GetRequiredString(payload, "assetId");
        var asset = await _runtime.Repository.GetAssetAsync(assetId, ct)
            ?? throw new InvalidOperationException("Không tìm thấy asset.");
        return await _runtime.MediaEditor.ProbeMediaAsync(asset.FullPath, ct);
    }

    private async Task<object> RenderAutoEditorAsync(JsonElement payload, CancellationToken ct)
    {
        var videoIds = new List<string>();
        if (payload.TryGetProperty("videoAssetIds", out var vidsEl) && vidsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var v in vidsEl.EnumerateArray())
            {
                if (v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()))
                {
                    videoIds.Add(v.GetString()!);
                }
            }
        }

        var audioIds = new List<string>();
        if (payload.TryGetProperty("audioAssetIds", out var audsEl) && audsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in audsEl.EnumerateArray())
            {
                if (a.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(a.GetString()))
                {
                    audioIds.Add(a.GetString()!);
                }
            }
        }

        var req = new MediaEditRequest(
            ProjectId: _activeProjectId,
            VideoAssetIds: videoIds,
            AudioAssetIds: audioIds,
            OutputFileName: GetOptionalString(payload, "outputFileName") ?? "final_export.mp4",
            SubtitleSrtContent: GetOptionalString(payload, "subtitleSrtContent"),
            BgmAudioAssetId: GetOptionalString(payload, "bgmAudioAssetId"),
            VoiceVolume: payload.TryGetProperty("voiceVolume", out var vv) ? vv.GetDouble() : 1.0,
            BgmVolume: payload.TryGetProperty("bgmVolume", out var bv) ? bv.GetDouble() : 0.25,
            TargetWidth: payload.TryGetProperty("targetWidth", out var tw) && tw.ValueKind == JsonValueKind.Number ? tw.GetInt32() : null,
            TargetHeight: payload.TryGetProperty("targetHeight", out var th) && th.ValueKind == JsonValueKind.Number ? th.GetInt32() : null,
            TrimStartSec: payload.TryGetProperty("trimStartSec", out var ts) && ts.ValueKind == JsonValueKind.Number ? ts.GetDouble() : null,
            TrimDurationSec: payload.TryGetProperty("trimDurationSec", out var td) && td.ValueKind == JsonValueKind.Number ? td.GetDouble() : null);

        var res = await _runtime.ProductionEngine.RunAutoEditStageAsync(req, ct);
        return new { result = res, state = await GetBootstrapStateAsync(ct) };
    }

    private object EstimateJob(JsonElement payload)
    {
        var request = ParseVideoRequest(payload);
        var adapter = _runtime.ProviderRegistry.FindAdapter(request.ProviderId)
            ?? throw new InvalidOperationException("Provider không tồn tại.");
        var model = _runtime.ProviderRegistry.FindModel(request.ProviderId, request.ModelId)
            ?? throw new InvalidOperationException("Model không tồn tại.");
        return adapter.Estimate(request, model);
    }

    private async Task<object> SubmitDirectJobAsync(JsonElement payload, CancellationToken ct)
    {
        var request = ParseVideoRequest(payload);
        var job = await _runtime.ProductionEngine.SubmitDirectJobAsync(request, ct);
        return new { job, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> ReconcileJobAsync(JsonElement payload, CancellationToken ct)
    {
        var jobId = GetRequiredString(payload, "jobId");
        var job = await _runtime.ProductionEngine.ReconcileJobAsync(jobId, ct);
        return new { job, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> CancelJobAsync(JsonElement payload, CancellationToken ct)
    {
        var jobId = GetRequiredString(payload, "jobId");
        var job = await _runtime.ProductionEngine.CancelJobAsync(jobId, ct);
        return new { job, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> GetFallbackRecommendationsAsync(JsonElement payload, CancellationToken ct)
    {
        var failedProviderId = GetRequiredString(payload, "providerId");
        var catStr = GetOptionalString(payload, "errorCategory") ?? "Fatal";
        var cat = Enum.TryParse<ErrorCategory>(catStr, true, out var parsed) ? parsed : ErrorCategory.Fatal;
        var taskType = Enum.TryParse<ModelTaskType>(GetOptionalString(payload, "taskType"), true, out var tt)
            ? tt : ModelTaskType.VideoGeneration;
        return await _runtime.FallbackRouter.BuildRecommendationsAsync(_activeProjectId, failedProviderId, cat, taskType, ct);
    }

    private object PrepareHandoff(JsonElement payload)
    {
        var providerId = GetOptionalString(payload, "providerId") ?? "google_flow_handoff";
        var prompt = GetOptionalString(payload, "prompt") ?? string.Empty;
        var ratio = GetOptionalString(payload, "aspectRatio") ?? "16:9";
        var duration = payload.TryGetProperty("durationSec", out var d) ? d.GetInt32() : 4;
        var resolution = GetOptionalString(payload, "resolution") ?? "720p";
        return _runtime.ProductionEngine.PrepareHandoffPackage(providerId, prompt, ratio, duration, resolution);
    }

    private object OpenAllowedProviderUrl(JsonElement payload)
    {
        var providerId = GetOptionalString(payload, "providerId") ?? "google_flow_handoff";
        var provider = _runtime.ProviderRegistry.FindProvider(providerId)
            ?? throw new InvalidOperationException("Provider không hợp lệ.");
        if (!Uri.TryCreate(provider.BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("URL provider không hợp lệ (yêu cầu HTTPS).");
        }

        _picker.OpenExternalHttpsUrl(uri.ToString());
        return new { launchedUrl = uri.ToString() };
    }

    private async Task<object> BuildProductionHandoffBundleAsync(JsonElement payload, CancellationToken ct)
    {
        var projectId = GetOptionalString(payload, "projectId") ?? _activeProjectId;
        var providerId = GetOptionalString(payload, "providerId") ?? "google_flow_handoff";
        return await _runtime.ProductionEngine.BuildProductionHandoffBundleAsync(projectId, providerId, ct);
    }

    private async Task<object> PickAndImportSceneVideoAsync(JsonElement payload, CancellationToken ct)
    {
        var sceneId = GetRequiredString(payload, "sceneId");
        var originStr = GetOptionalString(payload, "originType") ?? nameof(OriginType.ImportedHandoff);
        var originType = Enum.Parse<OriginType>(originStr, true);
        var providerId = GetOptionalString(payload, "providerId") ?? "google_flow_handoff";

        var picked = _picker.PickVideoFile();
        if (string.IsNullOrWhiteSpace(picked))
        {
            return new { cancelled = true };
        }

        var (job, asset, probe, warning) = await _runtime.ProductionEngine.ImportSceneVideoHandoffAsync(
            _activeProjectId, sceneId, picked, originType, providerId, ct);
        var bundle = await _runtime.ProductionEngine.BuildProductionHandoffBundleAsync(_activeProjectId, providerId, ct);
        return new { cancelled = false, job, asset, probe, warning, bundle, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> PickAndImportVideoAsync(JsonElement payload, CancellationToken ct)
    {
        var originStr = GetOptionalString(payload, "originType") ?? nameof(OriginType.ImportedHandoff);
        var originType = Enum.Parse<OriginType>(originStr, true);
        var promptNote = GetOptionalString(payload, "promptNote") ?? string.Empty;
        var providerId = GetOptionalString(payload, "providerId");

        var picked = _picker.PickVideoFile();
        if (string.IsNullOrWhiteSpace(picked))
        {
            return new { cancelled = true };
        }

        var (job, asset) = await _runtime.ProductionEngine.ImportRealVideoAsync(
            _activeProjectId, picked, originType, promptNote, providerId, ct);
        return new { cancelled = false, job, asset, state = await GetBootstrapStateAsync(ct) };
    }

    private object PickReferenceImage()
    {
        var path = _picker.PickImageFile();
        return new { cancelled = string.IsNullOrWhiteSpace(path), path };
    }

    private async Task<object> SaveTemplateAsync(JsonElement payload, CancellationToken ct)
    {
        var id = GetOptionalString(payload, "id");
        var name = GetRequiredString(payload, "name").Trim();
        var existing = !string.IsNullOrWhiteSpace(id) ? await _runtime.Repository.GetTemplateAsync(id, ct) : null;
        var chars = new List<TemplateCharacterBlueprint>();
        if (payload.TryGetProperty("characters", out var chArr) && chArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in chArr.EnumerateArray())
            {
                chars.Add(new TemplateCharacterBlueprint(
                    Name: GetOptionalString(c, "name") ?? "Nhân vật",
                    Role: GetOptionalString(c, "role") ?? "Chính",
                    AppearanceDescription: GetOptionalString(c, "appearanceDescription") ?? "",
                    OutfitDescription: GetOptionalString(c, "outfitDescription") ?? "",
                    VoiceName: GetOptionalString(c, "voiceName") ?? "Fenrir"));
            }
        }
        else if (existing is not null)
        {
            chars.AddRange(existing.Characters);
        }

        var methodStr = GetOptionalString(payload, "productionMethod") ?? existing?.ProductionMethod.ToString() ?? nameof(MediaProductionMethod.RealMotionPreferred);
        var bModeStr = GetOptionalString(payload, "budgetMode") ?? existing?.BudgetMode.ToString() ?? nameof(BudgetMode.Free);
        var rModeStr = GetOptionalString(payload, "routingMode") ?? existing?.RoutingMode.ToString() ?? nameof(RoutingMode.FreeMode);

        var tpl = new ProductionTemplate(
            Id: existing?.Id ?? $"tpl-{Guid.NewGuid():N}"[..14],
            Name: name,
            Description: GetOptionalString(payload, "description") ?? existing?.Description ?? "",
            ContentStyle: GetOptionalString(payload, "contentStyle") ?? existing?.ContentStyle ?? "",
            ScriptStructure: GetOptionalString(payload, "scriptStructure") ?? existing?.ScriptStructure ?? "",
            Language: GetOptionalString(payload, "language") ?? existing?.Language ?? "vi",
            AspectRatio: GetOptionalString(payload, "aspectRatio") ?? existing?.AspectRatio ?? "9:16",
            TargetDurationSec: payload.TryGetProperty("targetDurationSec", out var td) ? td.GetInt32() : (existing?.TargetDurationSec ?? 36),
            DefaultSceneCount: payload.TryGetProperty("defaultSceneCount", out var ds) ? ds.GetInt32() : (existing?.DefaultSceneCount ?? 6),
            Characters: chars,
            VisualStyle: GetOptionalString(payload, "visualStyle") ?? existing?.VisualStyle ?? "",
            VoiceSettings: GetOptionalString(payload, "voiceSettings") ?? existing?.VoiceSettings ?? "Fenrir / Puck",
            BurnSubtitles: payload.TryGetProperty("burnSubtitles", out var bs) ? bs.GetBoolean() : (existing?.BurnSubtitles ?? true),
            SubtitleStyle: GetOptionalString(payload, "subtitleStyle") ?? existing?.SubtitleStyle ?? "SRT mặc định",
            ProductionMethod: Enum.TryParse<MediaProductionMethod>(methodStr, true, out var pm) ? pm : MediaProductionMethod.RealMotionPreferred,
            BudgetMode: Enum.TryParse<BudgetMode>(bModeStr, true, out var bm) ? bm : BudgetMode.Free,
            RoutingMode: Enum.TryParse<RoutingMode>(rModeStr, true, out var rm) ? rm : RoutingMode.FreeMode,
            ApprovedBudgetUsd: payload.TryGetProperty("approvedBudgetUsd", out var ab) ? ab.GetDecimal() : (existing?.ApprovedBudgetUsd ?? 0m),
            IsBuiltIn: existing?.IsBuiltIn ?? false,
            UpdatedAt: DateTimeOffset.UtcNow);

        await _runtime.Repository.SaveTemplateAsync(tpl, ct);
        return new { template = tpl, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> DuplicateTemplateAsync(JsonElement payload, CancellationToken ct)
    {
        var sourceId = GetRequiredString(payload, "sourceTemplateId");
        var newName = GetRequiredString(payload, "newName");
        var clone = await _runtime.WorkflowOrchestrator.DuplicateTemplateAsync(sourceId, newName, ct);
        return new { template = clone, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> DeleteTemplateAsync(JsonElement payload, CancellationToken ct)
    {
        var templateId = GetRequiredString(payload, "templateId");
        var tpl = await _runtime.Repository.GetTemplateAsync(templateId, ct);
        if (tpl is { IsBuiltIn: true })
        {
            throw new InvalidOperationException("Không xóa template mặc định hệ thống; bạn có thể nhân bản hoặc chỉnh sửa bản sao.");
        }
        await _runtime.Repository.DeleteTemplateAsync(templateId, ct);
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> CreateProjectFromTemplateAsync(JsonElement payload, CancellationToken ct)
    {
        var templateId = GetRequiredString(payload, "templateId");
        var projName = GetOptionalString(payload, "projectName") ?? "";
        int? dur = payload.TryGetProperty("targetDurationSec", out var td) && td.ValueKind == JsonValueKind.Number ? td.GetInt32() : null;
        var ratio = GetOptionalString(payload, "aspectRatio");
        var proj = await _runtime.WorkflowOrchestrator.CreateProjectFromTemplateAsync(templateId, projName, dur, ratio, ct);
        _activeProjectId = proj.Id;
        return await GetBootstrapStateAsync(ct);
    }

    private async Task<object> StartCreatorWorkflowAsync(JsonElement payload, CancellationToken ct)
    {
        var modeStr = GetOptionalString(payload, "executionMode") ?? nameof(WorkflowExecutionMode.Review);
        var mode = Enum.TryParse<WorkflowExecutionMode>(modeStr, true, out var parsedMode) ? parsedMode : WorkflowExecutionMode.Review;
        var methodStr = GetOptionalString(payload, "productionMethod");
        MediaProductionMethod? prodMethod = !string.IsNullOrWhiteSpace(methodStr) && Enum.TryParse<MediaProductionMethod>(methodStr, true, out var parsedPm) ? parsedPm : null;

        List<string>? selectedChars = null;
        if (payload.TryGetProperty("selectedCharacterNames", out var scEl) && scEl.ValueKind == JsonValueKind.Array)
        {
            selectedChars = scEl.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        }

        var sourceStr = GetOptionalString(payload, "scriptSource") ?? nameof(ScriptSourceMode.Auto);
        var scriptSource = Enum.TryParse<ScriptSourceMode>(sourceStr, true, out var parsedSrc) ? parsedSrc : ScriptSourceMode.Auto;

        var req = new StartCreatorWorkflowRequest(
            ExistingProjectId: GetOptionalString(payload, "existingProjectId"),
            ProjectName: GetOptionalString(payload, "projectName") ?? "",
            TemplateId: GetOptionalString(payload, "templateId"),
            ExecutionMode: mode,
            Idea: GetOptionalString(payload, "idea") ?? "",
            PrewrittenScript: GetOptionalString(payload, "prewrittenScript"),
            AspectRatio: GetOptionalString(payload, "aspectRatio") ?? "9:16",
            TargetDurationSec: payload.TryGetProperty("targetDurationSec", out var dEl) ? dEl.GetInt32() : 36,
            TargetSceneCount: payload.TryGetProperty("targetSceneCount", out var sEl) ? sEl.GetInt32() : 6,
            VoiceName: GetOptionalString(payload, "voiceName") ?? "Fenrir",
            SelectedCharacterNames: selectedChars,
            ProductionMethod: prodMethod,
            ReferenceLink: GetOptionalString(payload, "referenceLink"),
            ReferenceAudioPath: GetOptionalString(payload, "referenceAudioPath"),
            ScriptSource: scriptSource);

        var run = await _runtime.WorkflowOrchestrator.StartOrRunAsync(req, ct);
        _activeProjectId = run.ProjectId;
        return new { run, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> ResumeCreatorWorkflowAsync(JsonElement payload, CancellationToken ct)
    {
        var runId = GetRequiredString(payload, "runId");
        var approve = !payload.TryGetProperty("approveWaitingStage", out var ap) || ap.GetBoolean();
        var run = await _runtime.WorkflowOrchestrator.ResumeRunAsync(runId, approve, ct);
        _activeProjectId = run.ProjectId;
        return new { run, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> RetryCreatorStageAsync(JsonElement payload, CancellationToken ct)
    {
        var runId = GetRequiredString(payload, "runId");
        var stage = Enum.Parse<WorkflowStageKind>(GetRequiredString(payload, "stage"), true);
        var run = await _runtime.WorkflowOrchestrator.RetryStageAsync(runId, stage, ct);
        _activeProjectId = run.ProjectId;
        return new { run, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> CancelCreatorWorkflowAsync(JsonElement payload, CancellationToken ct)
    {
        var runId = GetRequiredString(payload, "runId");
        var run = await _runtime.WorkflowOrchestrator.CancelRunAsync(runId, ct);
        return new { run, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> ImportCreatorScriptAsync(JsonElement payload, CancellationToken ct)
    {
        var runId = GetRequiredString(payload, "runId");
        var text = GetRequiredString(payload, "scriptText");
        var run = await _runtime.WorkflowOrchestrator.ImportExternalScriptAsync(runId, text, ct);
        return new { run, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> SetCreatorScriptSourceAsync(JsonElement payload, CancellationToken ct)
    {
        var runId = GetRequiredString(payload, "runId");
        var source = Enum.Parse<ScriptSourceMode>(GetRequiredString(payload, "scriptSource"), true);
        var run = await _runtime.WorkflowOrchestrator.SetScriptSourceAsync(runId, source, ct);
        return new { run, state = await GetBootstrapStateAsync(ct) };
    }

    private object OpenCodexTerminal()
    {
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", "/k echo Ultimate Studio MCP ready && codex --help")
            {
                UseShellExecute = true
            });
            return new { launched = true };
        }
        catch (Exception ex)
        {
            return new { launched = false, error = ex.Message };
        }
    }

    private async Task<object> PickAndImportCreatorMediaAsync(JsonElement payload, CancellationToken ct)
    {
        var runId = GetRequiredString(payload, "runId");
        var stage = Enum.Parse<WorkflowStageKind>(GetRequiredString(payload, "targetStage"), true);
        var targetSceneId = GetOptionalString(payload, "targetSceneId");

        string? picked = stage switch
        {
            WorkflowStageKind.Storyboard => _picker.PickImageFile(),
            WorkflowStageKind.Voice => _picker.PickAudioFile(),
            WorkflowStageKind.Video => _picker.PickVideoFile(),
            _ => throw new InvalidOperationException($"Không hỗ trợ chọn file cho {stage}.")
        };

        if (string.IsNullOrWhiteSpace(picked))
        {
            return new { cancelled = true };
        }

        var (run, asset) = await _runtime.WorkflowOrchestrator.ImportExternalMediaAssetAsync(runId, stage, picked, targetSceneId, ct);
        return new { cancelled = false, run, asset, state = await GetBootstrapStateAsync(ct) };
    }

    private async Task<object> ExportAssetAsync(JsonElement payload, CancellationToken ct)
    {
        var assetId = GetRequiredString(payload, "assetId");
        var dest = _picker.PickSaveMp4File($"{assetId}.mp4");
        if (string.IsNullOrWhiteSpace(dest))
        {
            return new { cancelled = true };
        }

        var exported = await _runtime.ProductionEngine.ExportAssetAsync(assetId, dest, ct);
        return new { cancelled = false, exportedPath = exported };
    }

    private VideoGenerationRequest ParseVideoRequest(JsonElement payload)
    {
        return new VideoGenerationRequest(
            ProjectId: GetOptionalString(payload, "projectId") ?? _activeProjectId,
            ProviderId: GetRequiredString(payload, "providerId"),
            ModelId: GetRequiredString(payload, "modelId"),
            AccountId: GetOptionalString(payload, "accountId") ?? string.Empty,
            Prompt: GetOptionalString(payload, "prompt") ?? string.Empty,
            InputImagePath: GetOptionalString(payload, "inputImagePath"),
            DurationSec: payload.TryGetProperty("durationSec", out var d) ? d.GetInt32() : 4,
            AspectRatio: GetOptionalString(payload, "aspectRatio") ?? "16:9",
            Resolution: GetOptionalString(payload, "resolution") ?? "720p",
            IncludeAudio: !payload.TryGetProperty("includeAudio", out var a) || a.GetBoolean(),
            LastFrameImagePath: GetOptionalString(payload, "lastFrameImagePath"));
    }

    private static string GetRequiredString(JsonElement payload, string prop)
    {
        if (payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty(prop, out var el) ||
            el.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(el.GetString()))
        {
            throw new ArgumentException($"Thiếu tham số bắt buộc '{prop}'.");
        }

        return el.GetString()!;
    }

    private static string? GetOptionalString(JsonElement payload, string prop)
    {
        if (payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty(prop, out var el) ||
            el.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return el.GetString();
    }
}

public sealed class WpfNativeFilePicker : INativeFilePicker
{
    public string? PickVideoFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Chọn file video MP4 thật để nhập vào dự án",
            Filter = "Video files (*.mp4;*.mov;*.webm)|*.mp4;*.mov;*.webm",
            CheckFileExists = true
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public string? PickImageFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Chọn ảnh tham chiếu đầu vào",
            Filter = "Image files (*.png;*.jpg;*.jpeg;*.webp)|*.png;*.jpg;*.jpeg;*.webp",
            CheckFileExists = true
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public string? PickAudioFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Chọn file âm thanh / giọng đọc (WAV, MP3, M4A)",
            Filter = "Audio files (*.wav;*.mp3;*.m4a;*.aac;*.ogg)|*.wav;*.mp3;*.m4a;*.aac;*.ogg",
            CheckFileExists = true
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public string? PickExecutableFile(string title, string filter)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Filter = filter,
            CheckFileExists = true
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public string? PickSaveMp4File(string suggestedName)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Lưu / Xuất clip MP4",
            FileName = suggestedName,
            DefaultExt = ".mp4",
            Filter = "MP4 Video (*.mp4)|*.mp4"
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public void OpenExternalHttpsUrl(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
}
