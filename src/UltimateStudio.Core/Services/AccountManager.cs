using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;

namespace UltimateStudio.Core.Services;

public sealed class AccountManager : IAccountManager
{
    private readonly IStudioRepository _repo;
    private readonly ISecretStore _secrets;
    private readonly IProviderRegistry _registry;

    public AccountManager(IStudioRepository repo, ISecretStore secrets, IProviderRegistry registry)
    {
        _repo = repo;
        _secrets = secrets;
        _registry = registry;
    }

    public async Task<IReadOnlyList<AccountReference>> ListAccountsAsync(string? providerId = null, CancellationToken ct = default)
    {
        var accounts = await _repo.ListAccountsAsync(providerId, ct);
        var updated = new List<AccountReference>(accounts.Count);
        foreach (var account in accounts)
        {
            var provider = _registry.FindProvider(account.ProviderId);
            if (provider?.IntegrationMode == IntegrationMode.HandoffOnly)
            {
                updated.Add(account);
                continue;
            }

            var hasSecret = !string.IsNullOrWhiteSpace(account.SecretRef) && await _secrets.ExistsAsync(account.SecretRef, ct);
            var effectiveStatus = account.Status == AccountStatus.Disabled
                ? AccountStatus.Disabled
                : (hasSecret ? (account.Status == AccountStatus.NoSecret ? AccountStatus.Ready : account.Status) : AccountStatus.NoSecret);
            updated.Add(account with { Status = effectiveStatus });
        }

        return updated;
    }

    public async Task<AccountReference?> GetAccountAsync(string accountId, CancellationToken ct = default)
    {
        var account = await _repo.GetAccountAsync(accountId, ct);
        if (account is null)
        {
            return null;
        }

        var provider = _registry.FindProvider(account.ProviderId);
        if (provider?.IntegrationMode == IntegrationMode.HandoffOnly)
        {
            return account;
        }

        var hasSecret = !string.IsNullOrWhiteSpace(account.SecretRef) && await _secrets.ExistsAsync(account.SecretRef, ct);
        var effectiveStatus = account.Status == AccountStatus.Disabled
            ? AccountStatus.Disabled
            : (hasSecret ? (account.Status == AccountStatus.NoSecret ? AccountStatus.Ready : account.Status) : AccountStatus.NoSecret);
        return account with { Status = effectiveStatus };
    }

    public async Task<AccountReference> AddOrUpdateAccountAsync(
        string? accountId,
        string providerId,
        string label,
        string authType,
        string? rawSecret,
        string scopeNote,
        CancellationToken ct = default,
        GoogleAccessChannel? channelType = null,
        string? externalProjectId = null)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            throw new ArgumentException("Tên tài khoản không được để trống.", nameof(label));
        }

        var provider = _registry.FindProvider(providerId)
            ?? throw new InvalidOperationException($"Provider '{providerId}' không tồn tại trong registry.");

        var id = string.IsNullOrWhiteSpace(accountId) ? $"acc-{Guid.NewGuid():N}"[..16] : accountId.Trim();
        var existing = await _repo.GetAccountAsync(id, ct);
        var secretRef = existing?.SecretRef;
        if (string.IsNullOrWhiteSpace(secretRef))
        {
            secretRef = $"dpapi:{id}";
        }

        if (!string.IsNullOrWhiteSpace(rawSecret))
        {
            await _secrets.SaveSecretAsync(secretRef, rawSecret.Trim(), ct);
        }

        var hasSecret = provider.IntegrationMode == IntegrationMode.HandoffOnly || await _secrets.ExistsAsync(secretRef, ct);
        var status = hasSecret ? AccountStatus.Ready : AccountStatus.NoSecret;
        var inferred = InferChannelFromProvider(providerId, provider.IntegrationMode);
        var resolvedChannel = inferred == GoogleAccessChannel.OtherProvider
            ? GoogleAccessChannel.OtherProvider
            : (channelType ?? existing?.ChannelType ?? inferred);
        var resolvedExtProj = externalProjectId is null ? existing?.ExternalProjectId : (string.IsNullOrWhiteSpace(externalProjectId) ? null : externalProjectId.Trim());
        var now = DateTimeOffset.UtcNow;
        var record = new AccountReference(
            Id: id,
            ProviderId: providerId,
            Label: label.Trim(),
            AuthType: authType.Trim(),
            SecretRef: secretRef,
            Status: status,
            ScopeNote: scopeNote.Trim(),
            CreatedAt: existing?.CreatedAt ?? now,
            UpdatedAt: now,
            ChannelType: resolvedChannel,
            ExternalProjectId: resolvedExtProj,
            LastSyncedAt: existing?.LastSyncedAt);

        await _repo.SaveAccountAsync(record, ct);
        return record;
    }

    public async Task MarkAccountSyncedAsync(string accountId, DateTimeOffset syncedAt, CancellationToken ct = default)
    {
        var existing = await _repo.GetAccountAsync(accountId, ct);
        if (existing is null)
        {
            return;
        }

        await _repo.SaveAccountAsync(existing with { LastSyncedAt = syncedAt, UpdatedAt = DateTimeOffset.UtcNow }, ct);
    }

    /// <summary>
    /// Kết nối 1 Gemini API Key duy nhất cho toàn bộ quy trình Gemini-first
    /// (Kịch bản + AI Director + Giọng AI TTS), mã hóa bằng Windows DPAPI.
    /// </summary>
    public async Task<IReadOnlyList<AccountReference>> SaveGeminiUnifiedKeyAsync(
        string label,
        string apiKey,
        string scopeNote = "Free Tier (Gemini-First: Script + AI Director + TTS)",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("Gemini API Key không được để trống.", nameof(apiKey));
        }

        var cleanLabel = string.IsNullOrWhiteSpace(label) ? "Gemini API Chính" : label.Trim();
        var textAcc = await AddOrUpdateAccountAsync(
            null,
            "google_ai_studio_text",
            $"{cleanLabel} (Script & Director)",
            "API_KEY",
            apiKey.Trim(),
            scopeNote,
            ct,
            GoogleAccessChannel.GoogleAiStudioApi);

        var ttsAcc = await AddOrUpdateAccountAsync(
            null,
            "google_ai_studio_tts",
            $"{cleanLabel} (Voice TTS)",
            "API_KEY",
            apiKey.Trim(),
            scopeNote,
            ct,
            GoogleAccessChannel.GoogleAiStudioApi);

        return [textAcc, ttsAcc];
    }

    public async Task<AccountReference> SetAccountStatusAsync(
        string accountId,
        AccountStatus status,
        string? scopeNote = null,
        CancellationToken ct = default)
    {
        var existing = await _repo.GetAccountAsync(accountId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy tài khoản '{accountId}'.");

        var updated = existing with
        {
            Status = status,
            ScopeNote = string.IsNullOrWhiteSpace(scopeNote) ? existing.ScopeNote : scopeNote.Trim(),
            UpdatedAt = DateTimeOffset.UtcNow
        };
        await _repo.SaveAccountAsync(updated, ct);
        return updated;
    }

    public static GoogleAccessChannel InferChannelFromProvider(string providerId, IntegrationMode mode)
    {
        if (mode == IntegrationMode.LocalTool || providerId.Contains("ffmpeg", StringComparison.OrdinalIgnoreCase))
            return GoogleAccessChannel.LocalTool;
        if (providerId.Contains("flow", StringComparison.OrdinalIgnoreCase) || mode == IntegrationMode.HandoffOnly)
            return GoogleAccessChannel.GoogleFlowSubscription;
        if (providerId.Contains("vertex", StringComparison.OrdinalIgnoreCase))
            return GoogleAccessChannel.GoogleCloudVertexAi;
        if (providerId.Contains("google_ai_studio", StringComparison.OrdinalIgnoreCase) || providerId.Contains("gemini", StringComparison.OrdinalIgnoreCase))
            return GoogleAccessChannel.GoogleAiStudioApi;
        return GoogleAccessChannel.OtherProvider;
    }

    public async Task DeleteAccountAsync(string accountId, CancellationToken ct = default)
    {
        var existing = await _repo.GetAccountAsync(accountId, ct);
        if (existing is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(existing.SecretRef))
        {
            await _secrets.DeleteSecretAsync(existing.SecretRef, ct);
        }

        await _repo.DeleteAccountAsync(accountId, ct);
    }

    public async Task<string?> ResolveSecretAsync(string accountId, CancellationToken ct = default)
    {
        var account = await _repo.GetAccountAsync(accountId, ct);
        if (account is null || string.IsNullOrWhiteSpace(account.SecretRef))
        {
            return null;
        }

        return await _secrets.GetSecretAsync(account.SecretRef, ct);
    }
}
