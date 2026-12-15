using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UltimateStudio.App;

public sealed record CodexMcpInspectionResult(
    bool CodexInstalled,
    string? CodexExecutablePath,
    bool CodexLoggedIn,
    string LoginStatusText,
    bool ConfigExists,
    string ConfigPath,
    bool McpServerConfigured,
    IReadOnlyList<string> ExistingMcpServers,
    bool McpExecutableFound,
    string McpExecutablePath,
    string TomlSnippet,
    string SamplePrompt,
    bool Connected,
    string ConnectionStatusLabel,
    string? HandshakeDetail,
    IReadOnlyList<string> DiscoveredTools,
    double? McpWorkingSetMb);

/// <summary>
/// Kiểm tra trạng thái Codex CLI, cấu hình TOML (không ghi đè cấu hình khác),
/// và kiểm thử STDIO MCP handshake thật tới UltimateStudio.Mcp.exe.
/// Tuyệt đối không trích xuất auth.json, cookie hay access token.
/// </summary>
public sealed partial class CodexMcpStatusService
{
    public const string SampleComedyPrompt =
        "Hãy sử dụng Ultimate Studio để tạo một project video hài về Cậu Vàng vay tiền Mực Lì. " +
        "Sử dụng template Hài chó quê, tỷ lệ 9:16, thời lượng 45 giây. Giữ nguyên ngoại hình nhân vật, " +
        "viết kịch bản tiếng Việt có cú twist, phân cảnh và tạo prompt chi tiết. Ngân sách 0 USD. Kiểm tra nguồn media trước khi generation.";

    private bool _lastHandshakeOk;
    private string? _lastHandshakeDetail;
    private IReadOnlyList<string> _lastTools = [];
    private double? _lastRamMb;
    private (bool Installed, string? ExePath, bool LoggedIn, string LoginText)? _cachedCli;

    public string ResolveMcpExecutablePath()
    {
        var adjacent = Path.Combine(AppContext.BaseDirectory, "UltimateStudio.Mcp.exe");
        if (File.Exists(adjacent))
        {
            return adjacent;
        }

        var releaseCandidate = @"D:\Ultimate Studio\release\p0-ai-integration\UltimateStudio.Mcp.exe";
        if (File.Exists(releaseCandidate))
        {
            return releaseCandidate;
        }

        var debugCandidate = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "UltimateStudio.Mcp", "bin", "Debug", "net9.0-windows", "UltimateStudio.Mcp.exe"));
        return File.Exists(debugCandidate) ? debugCandidate : adjacent;
    }

    public string GetCodexConfigPath()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "config.toml");

    public string BuildTomlSnippet(string mcpExePath)
    {
        var escaped = mcpExePath.Replace("\\", "/");
        return $"""
            [mcp_servers.ultimate_studio]
            command = "{escaped}"
            """;
    }

    public async Task<CodexMcpInspectionResult> InspectAsync(bool refreshCli = true, CancellationToken ct = default)
    {
        var mcpExe = ResolveMcpExecutablePath();
        var mcpFound = File.Exists(mcpExe);
        var snippet = BuildTomlSnippet(mcpExe);

        if (refreshCli)
        {
            var codexExe = await DetectCodexExecutableAsync(ct);
            var installed = !string.IsNullOrWhiteSpace(codexExe);
            var (loggedIn, loginText) = installed
                ? await CheckCodexLoginStatusAsync(codexExe!, ct)
                : (false, "Chưa cài đặt Codex CLI (hoặc chưa có trong PATH).");
            _cachedCli = (installed, codexExe, loggedIn, loginText);
        }

        var (cliInstalled, cliExe, cliLoggedIn, cliLoginText) = _cachedCli
            ?? (false, null, false, "Tùy chọn: bấm 'Kiểm tra Codex CLI' nếu muốn kiểm tra.");

        var configPath = GetCodexConfigPath();
        var configExists = false;
        var existingServers = new List<string>();
        var configured = false;

        try
        {
            configExists = File.Exists(configPath);
            if (configExists)
            {
                var toml = await File.ReadAllTextAsync(configPath, ct);
                foreach (Match m in McpServerSectionRegex().Matches(toml))
                {
                    var name = m.Groups["name"].Value.Trim();
                    if (!string.IsNullOrEmpty(name) && !existingServers.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        existingServers.Add(name);
                    }
                }

                configured = existingServers.Contains("ultimate_studio", StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            // Codex config là tùy chọn; không làm gián đoạn khởi động Ultimate Studio nếu bị hạn chế quyền đọc.
            configExists = false;
        }

        var connected = _lastHandshakeOk && mcpFound;
        var statusLabel = connected
            ? "Connected (STDIO Handshake & Discovery PASS)"
            : mcpFound
                ? "NOT_RUN_LIVE (Chưa kiểm thử handshake)"
                : "UNAVAILABLE (Thiếu UltimateStudio.Mcp.exe)";

        return new CodexMcpInspectionResult(
            CodexInstalled: cliInstalled,
            CodexExecutablePath: cliExe,
            CodexLoggedIn: cliLoggedIn,
            LoginStatusText: cliLoginText,
            ConfigExists: configExists,
            ConfigPath: configPath,
            McpServerConfigured: configured,
            ExistingMcpServers: existingServers,
            McpExecutableFound: mcpFound,
            McpExecutablePath: mcpExe,
            TomlSnippet: snippet,
            SamplePrompt: SampleComedyPrompt,
            Connected: connected,
            ConnectionStatusLabel: statusLabel,
            HandshakeDetail: _lastHandshakeDetail,
            DiscoveredTools: _lastTools,
            McpWorkingSetMb: _lastRamMb);
    }

    public async Task<CodexMcpInspectionResult> TestMcpStdioHandshakeAsync(string dataRoot, CancellationToken ct = default)
    {
        var mcpExe = ResolveMcpExecutablePath();
        if (!File.Exists(mcpExe))
        {
            _lastHandshakeOk = false;
            _lastHandshakeDetail = $"Không tìm thấy '{mcpExe}'. Hãy build/publish UltimateStudio.Mcp.";
            _lastTools = [];
            return await InspectAsync(false, ct);
        }

        try
        {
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

            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Không thể khởi chạy UltimateStudio.Mcp.exe.");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            await proc.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"ultimate-studio-ui\",\"version\":\"0.2.5-p0\"}}}".AsMemory(), timeoutCts.Token);
            await proc.StandardInput.FlushAsync(timeoutCts.Token);
            var initRespLine = await proc.StandardOutput.ReadLineAsync(timeoutCts.Token);

            await proc.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\",\"params\":{}}".AsMemory(), timeoutCts.Token);
            await proc.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\",\"params\":{}}".AsMemory(), timeoutCts.Token);
            await proc.StandardInput.FlushAsync(timeoutCts.Token);
            var toolsRespLine = await proc.StandardOutput.ReadLineAsync(timeoutCts.Token);

            proc.Refresh();
            var ramMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);

            proc.StandardInput.Close();
            await proc.WaitForExitAsync(timeoutCts.Token);

            if (string.IsNullOrWhiteSpace(initRespLine) || string.IsNullOrWhiteSpace(toolsRespLine))
            {
                _lastHandshakeOk = false;
                _lastHandshakeDetail = "MCP server không trả về JSON-RPC response hợp lệ qua STDIO.";
                _lastTools = [];
                _lastRamMb = ramMb;
                return await InspectAsync(false, ct);
            }

            using var initDoc = JsonDocument.Parse(initRespLine);
            using var toolsDoc = JsonDocument.Parse(toolsRespLine);
            var toolNames = new List<string>();
            if (toolsDoc.RootElement.TryGetProperty("result", out var res) &&
                res.TryGetProperty("tools", out var arr) &&
                arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.TryGetProperty("name", out var nEl) && nEl.GetString() is { } name)
                    {
                        toolNames.Add(name);
                    }
                }
            }

            var hasResult = initDoc.RootElement.TryGetProperty("result", out _);
            _lastHandshakeOk = hasResult && toolNames.Count > 0;
            _lastTools = toolNames;
            _lastRamMb = ramMb;
            _lastHandshakeDetail = _lastHandshakeOk
                ? $"STDIO MCP Handshake thành công ({toolNames.Count} tools, RAM {ramMb:F1} MB)."
                : "Handshake phản hồi thiếu danh sách tool.";
        }
        catch (Exception ex)
        {
            _lastHandshakeOk = false;
            _lastTools = [];
            _lastHandshakeDetail = $"Lỗi STDIO handshake: {ex.Message}";
        }

        return await InspectAsync(false, ct);
    }

    public async Task<CodexMcpInspectionResult> SaveMcpConfigSafelyAsync(CancellationToken ct = default)
    {
        var configPath = GetCodexConfigPath();
        var dir = Path.GetDirectoryName(configPath)!;
        Directory.CreateDirectory(dir);

        var snippet = BuildTomlSnippet(ResolveMcpExecutablePath());
        var existing = File.Exists(configPath)
            ? await File.ReadAllTextAsync(configPath, new UTF8Encoding(false), ct)
            : string.Empty;

        string updated;
        var sectionMatch = UltimateStudioSectionBlockRegex().Match(existing);
        if (sectionMatch.Success)
        {
            updated = existing[..sectionMatch.Index] + snippet + Environment.NewLine + existing[(sectionMatch.Index + sectionMatch.Length)..];
        }
        else
        {
            var sb = new StringBuilder(existing.TrimEnd());
            if (sb.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine();
            }

            sb.AppendLine(snippet);
            updated = sb.ToString();
        }

        await File.WriteAllTextAsync(configPath, updated, new UTF8Encoding(false), ct);
        return await InspectAsync(false, ct);
    }

    private static async Task<string?> DetectCodexExecutableAsync(CancellationToken ct)
    {
        var appDataNpm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "codex.cmd");
        if (File.Exists(appDataNpm))
        {
            return appDataNpm;
        }

        try
        {
            var psi = new ProcessStartInfo("where.exe", "codex")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(2500);
            var outText = await proc.StandardOutput.ReadToEndAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token);
            if (proc.ExitCode == 0)
            {
                var first = outText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(first))
                {
                    return first;
                }
            }
        }
        catch
        {
            // Codex not installed or blocked from PATH.
        }

        return null;
    }

    private static async Task<(bool LoggedIn, string StatusText)> CheckCodexLoginStatusAsync(string codexExe, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c \"\"{codexExe}\" login status\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc is null) return (false, "Không chạy được codex login status.");

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(4000);
            var stdout = await proc.StandardOutput.ReadToEndAsync(cts.Token);
            var stderr = await proc.StandardError.ReadToEndAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token);

            var combined = $"{stdout} {stderr}".Trim();
            var logged = proc.ExitCode == 0 && !combined.Contains("not logged in", StringComparison.OrdinalIgnoreCase);
            return (logged, string.IsNullOrWhiteSpace(combined)
                ? (logged ? "Đã đăng nhập Codex." : "Chưa đăng nhập Codex (`codex login`).")
                : combined);
        }
        catch (Exception ex)
        {
            return (false, $"Không kiểm tra được trạng thái đăng nhập: {ex.Message}");
        }
    }

    [GeneratedRegex(@"^\s*\[mcp_servers\.(?<name>[^\]]+)\]", RegexOptions.Multiline)]
    private static partial Regex McpServerSectionRegex();

    [GeneratedRegex(@"(?ms)^\s*\[mcp_servers\.ultimate_studio\][^\[]*")]
    private static partial Regex UltimateStudioSectionBlockRegex();
}
