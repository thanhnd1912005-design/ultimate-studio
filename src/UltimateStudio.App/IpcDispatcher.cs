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
                "account.save" => await SaveAccountAsync(payload, ct),
                "account.delete" => await DeleteAccountAsync(payload, ct),
                "provider.health" => await CheckProviderHealthAsync(payload, ct),
                "budget.update" => await UpdateBudgetAsync(payload, ct),
                "job.estimate" => EstimateJob(payload),
                "job.submit_direct" => await SubmitDirectJobAsync(payload, ct),
                "job.reconcile" => await ReconcileJobAsync(payload, ct),
                "job.cancel" => await CancelJobAsync(payload, ct),
                "job.fallback_recommendations" => await GetFallbackRecommendationsAsync(payload, ct),
                "handoff.prepare" => PrepareHandoff(payload),
                "handoff.open_url" => OpenAllowedProviderUrl(payload),
                "video.pick_import" => await PickAndImportVideoAsync(payload, ct),
                "image.pick_reference" => PickReferenceImage(),
                "asset.export" => await ExportAssetAsync(payload, ct),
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
        var projects = await _runtime.Repository.ListProjectsAsync(ct);
        if (projects.All(p => p.Id != _activeProjectId) && projects.Count > 0)
        {
            _activeProjectId = projects[0].Id;
        }

        var providers = _runtime.ProviderRegistry.GetProviders();
        var models = _runtime.ProviderRegistry.GetModels();
        var accounts = await _runtime.AccountManager.ListAccountsAsync(null, ct);
        var budget = await _runtime.CreditManager.GetSummaryAsync(_activeProjectId, ct);
        var ledger = await _runtime.CreditManager.GetLedgerAsync(_activeProjectId, ct);
        var jobs = await _runtime.Repository.ListJobsAsync(_activeProjectId, ct);
        var assets = await _runtime.Repository.ListAssetsAsync(_activeProjectId, ct);

        return new
        {
            appVersion = "0.1.0-r1",
            activeProjectId = _activeProjectId,
            dataRoot = _runtime.DataRoot,
            catalogVersion = _runtime.ProviderRegistry.CatalogVersion,
            projects,
            providers,
            models,
            accounts,
            budget,
            ledger,
            jobs,
            assets,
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

    private async Task<object> SaveAccountAsync(JsonElement payload, CancellationToken ct)
    {
        var accountId = GetOptionalString(payload, "id");
        var providerId = GetRequiredString(payload, "providerId");
        var label = GetRequiredString(payload, "label");
        var authType = GetOptionalString(payload, "authType") ?? "API_KEY";
        var rawSecret = GetOptionalString(payload, "secret");
        var scopeNote = GetOptionalString(payload, "scopeNote") ?? string.Empty;

        await _runtime.AccountManager.AddOrUpdateAccountAsync(
            accountId, providerId, label, authType, rawSecret, scopeNote, ct);
        return await GetBootstrapStateAsync(ct);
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
        var adapter = _runtime.ProviderRegistry.FindAdapter(providerId)
            ?? throw new InvalidOperationException($"Provider '{providerId}' chưa đăng ký.");
        return await adapter.HealthAsync(ct);
    }

    private async Task<object> UpdateBudgetAsync(JsonElement payload, CancellationToken ct)
    {
        var projectId = GetOptionalString(payload, "projectId") ?? _activeProjectId;
        var modeStr = GetRequiredString(payload, "mode");
        var mode = Enum.Parse<BudgetMode>(modeStr, ignoreCase: true);
        var limit = payload.GetProperty("approvedLimitUsd").GetDecimal();
        var allowUnknown = payload.TryGetProperty("allowUnknownCost", out var u) && u.GetBoolean();

        await _runtime.CreditManager.UpdatePolicyAsync(projectId, mode, limit, allowUnknown, ct);
        return await GetBootstrapStateAsync(ct);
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
        return new
        {
            job,
            state = await GetBootstrapStateAsync(ct)
        };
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
        return await _runtime.FallbackRouter.BuildRecommendationsAsync(_activeProjectId, failedProviderId, cat, ct);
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
        return new
        {
            cancelled = false,
            job,
            asset,
            state = await GetBootstrapStateAsync(ct)
        };
    }

    private object PickReferenceImage()
    {
        var path = _picker.PickImageFile();
        return new { cancelled = string.IsNullOrWhiteSpace(path), path };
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
            IncludeAudio: !payload.TryGetProperty("includeAudio", out var a) || a.GetBoolean());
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
            Title = "Chọn ảnh tham chiếu đầu vào (I2V)",
            Filter = "Image files (*.png;*.jpg;*.jpeg;*.webp)|*.png;*.jpg;*.jpeg;*.webp",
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
