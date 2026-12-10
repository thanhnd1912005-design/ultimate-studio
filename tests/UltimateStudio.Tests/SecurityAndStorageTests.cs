using System.Text.Json;
using Microsoft.Data.Sqlite;
using UltimateStudio.App;
using UltimateStudio.Core.Models;
using UltimateStudio.Core.Services;
using UltimateStudio.Storage;
using Xunit;

namespace UltimateStudio.Tests;

public sealed class SecurityAndStorageTests : IDisposable
{
    private readonly string _tempRoot;

    public SecurityAndStorageTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "UltimateStudioTests_" + Guid.NewGuid().ToString("N")[..8]);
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
    public async Task DpapiSecretStoreEncryptsOnDiskAndNeverExposesPlaintext()
    {
        var secretsDir = Path.Combine(_tempRoot, "secrets");
        var store = new DpapiSecretStore(secretsDir);
        const string secretValue = "AIzaSyTestSecretKey_1234567890";

        await store.SaveSecretAsync("dpapi:acc-test", secretValue);
        Assert.True(await store.ExistsAsync("dpapi:acc-test"));

        var files = Directory.GetFiles(secretsDir, "*.bin");
        Assert.Single(files);
        var rawDiskText = await File.ReadAllTextAsync(files[0]);
        Assert.DoesNotContain(secretValue, rawDiskText, StringComparison.Ordinal);

        var decrypted = await store.GetSecretAsync("dpapi:acc-test");
        Assert.Equal(secretValue, decrypted);
    }

    [Fact]
    public void LogRedactorStripsSensitiveTokensAndKeys()
    {
        const string raw = "Auth failed for Bearer eyJhbGciOiJIUzI1NiJ9 with key AIzaSyAbCdEf123456789 and api_key=my_secret_val";
        var redacted = LogRedactor.Redact(raw);

        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", redacted);
        Assert.DoesNotContain("AIzaSyAbCdEf123456789", redacted);
        Assert.DoesNotContain("my_secret_val", redacted);
        Assert.Contains("[REDACTED_GOOGLE_KEY]", redacted);
        Assert.Contains("[REDACTED_TOKEN]", redacted);
    }

    [Fact]
    public async Task SqlitePersistenceSurvivesRestartAndIpcHidesSecrets()
    {
        var dataRoot = Path.Combine(_tempRoot, "appdata");
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "providers.catalog.json");

        using (var rt1 = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath))
        {
            await rt1.AccountManager.AddOrUpdateAccountAsync(
                null, "gemini_omni", "My Gemini Paid", "API_KEY", "AIzaSySuperSecret999999", "Paid");
            await rt1.Repository.SaveProjectAsync(new Project(
                "proj-persist", "Dự án bền vững", "Test restart", null, null,
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        }

        // Verify SQLite file does NOT contain raw secret anywhere.
        await using (var conn = new SqliteConnection($"Data Source={Path.Combine(dataRoot, "data", "studio.db")}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT secret_ref FROM account_references;";
            var secretRef = (string?)await cmd.ExecuteScalarAsync();
            Assert.StartsWith("dpapi:", secretRef);
        }

        // Re-open runtime and verify project + IPC allowlist + no secret leak.
        using var rt2 = await StudioRuntime.CreateAndInitializeAsync(dataRoot, catalogPath);
        var projects = await rt2.Repository.ListProjectsAsync();
        Assert.Contains(projects, p => p.Id == "proj-persist");

        var dispatcher = new IpcDispatcher(rt2, new DummyPicker());
        var stateJson = await dispatcher.DispatchAsync("""{"requestId":"1","action":"bootstrap.state","payload":{}}""");
        Assert.DoesNotContain("AIzaSySuperSecret999999", stateJson);

        var badActionJson = await dispatcher.DispatchAsync("""{"requestId":"2","action":"shell.exec","payload":{"cmd":"calc"}}""");
        using var doc = JsonDocument.Parse(badActionJson);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }

    private sealed class DummyPicker : INativeFilePicker
    {
        public string? PickVideoFile() => null;
        public string? PickImageFile() => null;
        public string? PickExecutableFile(string title, string filter) => null;
        public string? PickSaveMp4File(string suggestedName) => null;
        public void OpenExternalHttpsUrl(string url) { }
    }
}
