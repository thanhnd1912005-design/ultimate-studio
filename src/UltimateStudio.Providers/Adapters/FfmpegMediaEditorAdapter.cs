using System.Diagnostics;
using System.Text;
using UltimateStudio.Core.Contracts;

namespace UltimateStudio.Providers.Adapters;

/// <summary>
/// Local FFmpeg adapter cho ghép nhiều clip MP4, trộn âm thanh TTS và xuất MP4 thành phẩm.
/// </summary>
public sealed class FfmpegMediaEditorAdapter : IMediaEditorAdapter
{
    private readonly string? _explicitExecutablePath;

    public FfmpegMediaEditorAdapter(string? explicitExecutablePath = null)
    {
        _explicitExecutablePath = explicitExecutablePath;
    }

    public string? ResolveExecutablePath()
    {
        if (!string.IsNullOrWhiteSpace(_explicitExecutablePath) && File.Exists(_explicitExecutablePath))
        {
            return _explicitExecutablePath;
        }

        var localTool = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UltimateStudio", "tools", "ffmpeg", "ffmpeg.exe");
        if (File.Exists(localTool))
        {
            return localTool;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public async Task<(bool Available, string VersionOrReason)> CheckAvailabilityAsync(CancellationToken ct = default)
    {
        var exe = ResolveExecutablePath();
        if (exe is null)
        {
            return (false, "Chưa tìm thấy ffmpeg.exe trong PATH hoặc %LOCALAPPDATA%\\UltimateStudio\\tools\\ffmpeg\\ffmpeg.exe.");
        }

        var (code, stdout, stderr) = await RunProcessAsync(exe, "-version", ct);
        if (code != 0)
        {
            return (false, $"FFmpeg trả về mã lỗi {code}: {stderr}");
        }

        var firstLine = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "ffmpeg available";
        return (true, firstLine);
    }

    public async Task<(bool Success, string CommandSummary, string? ErrorMessage)> RenderVideoAsync(
        IReadOnlyList<string> videoFilePaths,
        IReadOnlyList<string> audioFilePaths,
        string outputFilePath,
        string? subtitleSrtPath = null,
        CancellationToken ct = default)
    {
        var exe = ResolveExecutablePath();
        if (exe is null)
        {
            return (false, "", "FFmpeg chưa được cài đặt trên máy.");
        }

        if (videoFilePaths.Count == 0)
        {
            return (false, "", "Không có file video đầu vào.");
        }

        var outDir = Path.GetDirectoryName(outputFilePath);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        var tempDir = Path.Combine(outDir ?? Path.GetTempPath(), ".ffmpeg_work_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(tempDir);

        try
        {
            string videoInputPath;
            if (videoFilePaths.Count == 1)
            {
                videoInputPath = videoFilePaths[0];
            }
            else
            {
                var listFile = Path.Combine(tempDir, "videos.txt");
                var lines = videoFilePaths.Select(p => $"file '{p.Replace("'", "'\\''")}'");
                await File.WriteAllLinesAsync(listFile, lines, Encoding.UTF8, ct);

                var concatPath = Path.Combine(tempDir, "concat.mp4");
                var concatArgs = $"-y -f concat -safe 0 -i \"{listFile}\" -c:v libx264 -preset veryfast -pix_fmt yuv420p -an \"{concatPath}\"";
                var (cCode, _, cErr) = await RunProcessAsync(exe, concatArgs, ct);
                if (cCode != 0)
                {
                    return (false, $"ffmpeg {concatArgs}", $"Lỗi nối clip: {cErr}");
                }

                videoInputPath = concatPath;
            }

            string? audioInputPath = null;
            if (audioFilePaths.Count == 1)
            {
                audioInputPath = audioFilePaths[0];
            }
            else if (audioFilePaths.Count > 1)
            {
                var aListFile = Path.Combine(tempDir, "audios.txt");
                var aLines = audioFilePaths.Select(p => $"file '{p.Replace("'", "'\\''")}'");
                await File.WriteAllLinesAsync(aListFile, aLines, Encoding.UTF8, ct);

                var mergedWav = Path.Combine(tempDir, "merged.wav");
                var aArgs = $"-y -f concat -safe 0 -i \"{aListFile}\" -c:a pcm_s16le \"{mergedWav}\"";
                var (aCode, _, aErr) = await RunProcessAsync(exe, aArgs, ct);
                if (aCode != 0)
                {
                    return (false, $"ffmpeg {aArgs}", $"Lỗi nối audio: {aErr}");
                }

                audioInputPath = mergedWav;
            }

            var argsBuilder = new StringBuilder($"-y -i \"{videoInputPath}\" ");
            if (audioInputPath is not null)
            {
                argsBuilder.Append($"-i \"{audioInputPath}\" ");
            }

            if (!string.IsNullOrWhiteSpace(subtitleSrtPath) && File.Exists(subtitleSrtPath))
            {
                var escapedSrt = subtitleSrtPath.Replace("\\", "/").Replace(":", "\\:");
                argsBuilder.Append($"-vf \"subtitles='{escapedSrt}'\" ");
            }

            if (audioInputPath is not null)
            {
                argsBuilder.Append("-map 0:v:0 -map 1:a:0 -c:v libx264 -preset veryfast -pix_fmt yuv420p -c:a aac -shortest ");
            }
            else
            {
                argsBuilder.Append("-c:v libx264 -preset veryfast -pix_fmt yuv420p ");
            }

            argsBuilder.Append($"\"{outputFilePath}\"");
            var finalArgs = argsBuilder.ToString();
            var (code, _, err) = await RunProcessAsync(exe, finalArgs, ct);
            return code == 0
                ? (true, $"ffmpeg {finalArgs}", null)
                : (false, $"ffmpeg {finalArgs}", err);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(string exe, string args, CancellationToken ct)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        proc.Start();
        var stdOutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stdErrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return (proc.ExitCode, await stdOutTask, await stdErrTask);
    }
}
