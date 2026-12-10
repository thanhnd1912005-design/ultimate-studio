using System.Security.Cryptography;
using System.Text;
using UltimateStudio.Core.Contracts;

namespace UltimateStudio.Storage;

/// <summary>
/// Lưu bí mật bằng Windows DPAPI (CurrentUser), tách biệt hoàn toàn khỏi SQLite và Git.
/// </summary>
public sealed class DpapiSecretStore : ISecretStore
{
    private readonly string _secretsDir;

    public DpapiSecretStore(string secretsDir)
    {
        _secretsDir = secretsDir;
        Directory.CreateDirectory(_secretsDir);
    }

    public async Task SaveSecretAsync(string secretRef, string secretValue, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(secretRef))
        {
            throw new ArgumentException("secretRef không hợp lệ.", nameof(secretRef));
        }

        var path = ResolveFilePath(secretRef);
        var plainBytes = Encoding.UTF8.GetBytes(secretValue);
        var protectedBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
        await File.WriteAllBytesAsync(path, protectedBytes, ct);
    }

    public async Task<string?> GetSecretAsync(string secretRef, CancellationToken ct = default)
    {
        var path = ResolveFilePath(secretRef);
        if (!File.Exists(path))
        {
            return null;
        }

        var protectedBytes = await File.ReadAllBytesAsync(path, ct);
        var plainBytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(plainBytes);
    }

    public Task DeleteSecretAsync(string secretRef, CancellationToken ct = default)
    {
        var path = ResolveFilePath(secretRef);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string secretRef, CancellationToken ct = default)
        => Task.FromResult(File.Exists(ResolveFilePath(secretRef)));

    private string ResolveFilePath(string secretRef)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secretRef))).ToLowerInvariant();
        return Path.Combine(_secretsDir, $"{hash}.bin");
    }
}
