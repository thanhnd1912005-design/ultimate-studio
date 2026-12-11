using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;

namespace UltimateStudio.Providers.Adapters;

/// <summary>
/// Local FFmpeg & FFprobe adapter: phát hiện tự động/thủ công, kiểm tra encoder,
/// probe media, cắt clip, ghép nhiều clip, trộn voice + nhạc nền, burn-in SRT và xuất MP4 H.264/AAC.
/// </summary>
public sealed class FfmpegMediaEditorAdapter : IMediaEditorAdapter, IDisposable
{
    private readonly SemaphoreSlim _renderSemaphore = new(1, 1);
    private readonly ConcurrentDictionary<int, Process> _activeProcesses = new();
    private string? _customFfmpegPath;

    public void Dispose()
    {
        foreach (var kv in _activeProcesses)
        {
            try
            {
                if (!kv.Value.HasExited)
                {
                    kv.Value.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Best effort on shutdown.
            }
        }

        _renderSemaphore.Dispose();
    }

    public FfmpegMediaEditorAdapter(string? explicitExecutablePath = null)
    {
        _customFfmpegPath = explicitExecutablePath;
    }

    public void SetCustomFfmpegPath(string? ffmpegExePath)
    {
        _customFfmpegPath = string.IsNullOrWhiteSpace(ffmpegExePath) ? null : ffmpegExePath.Trim();
    }

    public (string? FfmpegPath, string? FfprobePath) ResolveExecutables()
    {
        string? ffmpeg = ResolveOne("ffmpeg.exe", _customFfmpegPath);
        string? ffprobe = null;

        if (ffmpeg is not null)
        {
            var siblingProbe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, "ffprobe.exe");
            if (File.Exists(siblingProbe))
            {
                ffprobe = siblingProbe;
            }
        }

        ffprobe ??= ResolveOne("ffprobe.exe", null);
        return (ffmpeg, ffprobe);
    }

    private static string? ResolveOne(string exeName, string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
        {
            return explicitPath;
        }

        var localTool = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UltimateStudio", "tools", "ffmpeg", exeName);
        if (File.Exists(localTool))
        {
            return localTool;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), exeName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public async Task<FfmpegToolStatus> GetToolStatusAsync(CancellationToken ct = default)
    {
        var (ffmpeg, ffprobe) = ResolveExecutables();
        const string guide = "Đặt ffmpeg.exe và ffprobe.exe vào %LOCALAPPDATA%\\UltimateStudio\\tools\\ffmpeg\\ hoặc chọn đường dẫn thủ công (không cần quyền Admin).";

        if (ffmpeg is null)
        {
            return new FfmpegToolStatus(false, ffprobe is not null, null, ffprobe, "Chưa phát hiện ffmpeg.exe", [], guide);
        }

        var (code, stdout, stderr) = await RunProcessAsync(ffmpeg, "-version", ct);
        if (code != 0)
        {
            return new FfmpegToolStatus(false, ffprobe is not null, ffmpeg, ffprobe, $"Lỗi kiểm tra FFmpeg (code {code}): {stderr}", [], guide);
        }

        var versionLine = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "ffmpeg";
        var encoders = new List<string>();
        var (encCode, encOut, _) = await RunProcessAsync(ffmpeg, "-hide_banner -encoders", ct);
        if (encCode == 0)
        {
            if (encOut.Contains("libx264", StringComparison.OrdinalIgnoreCase)) encoders.Add("libx264");
            if (encOut.Contains(" aac ", StringComparison.OrdinalIgnoreCase)) encoders.Add("aac");
            if (encOut.Contains("libmp3lame", StringComparison.OrdinalIgnoreCase)) encoders.Add("libmp3lame");
        }

        var (filtCode, filtOut, _) = await RunProcessAsync(ffmpeg, "-hide_banner -filters", ct);
        if (filtCode == 0 && filtOut.Contains(" subtitles ", StringComparison.OrdinalIgnoreCase))
        {
            encoders.Add("filter:subtitles");
        }

        return new FfmpegToolStatus(true, ffprobe is not null, ffmpeg, ffprobe, versionLine, encoders, guide);
    }

    public async Task<(bool Available, string VersionOrReason)> CheckAvailabilityAsync(CancellationToken ct = default)
    {
        var status = await GetToolStatusAsync(ct);
        if (!status.FfmpegAvailable)
        {
            return (false, $"{status.VersionLine}. {status.InstallGuide}");
        }

        var encStr = status.Encoders.Count > 0 ? $" [{string.Join(", ", status.Encoders)}]" : "";
        var probeStr = status.FfprobeAvailable ? " + ffprobe" : " (thiếu ffprobe)";
        return (true, $"{status.VersionLine}{probeStr}{encStr}");
    }

    public async Task<MediaProbeResult> ProbeMediaAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new MediaProbeResult(false, filePath, 0, 0, 0, "", "", 0, "File không tồn tại.");
        }

        var sizeBytes = new FileInfo(filePath).Length;
        var (_, ffprobe) = ResolveExecutables();
        if (ffprobe is null)
        {
            return new MediaProbeResult(false, filePath, 0, 0, 0, "", "", sizeBytes, "Chưa có ffprobe.exe để đọc metadata.");
        }

        var args = $"-v quiet -print_format json -show_format -show_streams \"{filePath}\"";
        var (code, stdout, stderr) = await RunProcessAsync(ffprobe, args, ct);
        if (code != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            return new MediaProbeResult(false, filePath, 0, 0, 0, "", "", sizeBytes, $"ffprobe thất bại: {stderr}");
        }

        try
        {
            using var doc = JsonDocument.Parse(stdout);
            var root = doc.RootElement;
            double duration = 0;
            if (root.TryGetProperty("format", out var fmt) &&
                fmt.TryGetProperty("duration", out var durEl) &&
                double.TryParse(durEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDur))
            {
                duration = Math.Round(parsedDur, 3);
            }

            int width = 0, height = 0;
            string vCodec = "", aCodec = "";
            if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in streams.EnumerateArray())
                {
                    var codecType = s.TryGetProperty("codec_type", out var ctEl) ? ctEl.GetString() : "";
                    var codecName = s.TryGetProperty("codec_name", out var cnEl) ? cnEl.GetString() ?? "" : "";
                    if (codecType == "video" && string.IsNullOrEmpty(vCodec))
                    {
                        vCodec = codecName;
                        width = s.TryGetProperty("width", out var wEl) ? wEl.GetInt32() : 0;
                        height = s.TryGetProperty("height", out var hEl) ? hEl.GetInt32() : 0;
                    }
                    else if (codecType == "audio" && string.IsNullOrEmpty(aCodec))
                    {
                        aCodec = codecName;
                    }
                }
            }

            return new MediaProbeResult(true, filePath, duration, width, height, vCodec, aCodec, sizeBytes);
        }
        catch (Exception ex)
        {
            return new MediaProbeResult(false, filePath, 0, 0, 0, "", "", sizeBytes, ex.Message);
        }
    }

    public async Task<(bool Success, string CommandSummary, string? ErrorMessage)> RenderVideoAsync(
        IReadOnlyList<string> videoFilePaths,
        IReadOnlyList<string> audioFilePaths,
        string outputFilePath,
        string? subtitleSrtPath = null,
        string? bgmAudioPath = null,
        double voiceVolume = 1.0,
        double bgmVolume = 0.25,
        int? targetWidth = null,
        int? targetHeight = null,
        double? trimStartSec = null,
        double? trimDurationSec = null,
        CancellationToken ct = default)
    {
        var (exe, _) = ResolveExecutables();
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

        await _renderSemaphore.WaitAsync(ct);
        Mutex? crossProcessMutex = null;
        var hasCrossMutex = false;
        try
        {
            crossProcessMutex = new Mutex(false, "Local\\UltimateStudio_FfmpegRender_Lock");
            while (!hasCrossMutex)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    hasCrossMutex = crossProcessMutex.WaitOne(250);
                }
                catch (AbandonedMutexException)
                {
                    hasCrossMutex = true;
                }
            }

            // Normalize each clip to uniform H.264 yuv420p if concatenating multiple clips or resizing.
            string videoInputPath;
            if (videoFilePaths.Count == 1 && targetWidth is null && targetHeight is null)
            {
                videoInputPath = videoFilePaths[0];
            }
            else
            {
                var normalizedClips = new List<string>();
                var w = targetWidth ?? 720;
                var h = targetHeight ?? 1280;
                var scaleFilter = $"scale={w}:{h}:force_original_aspect_ratio=decrease,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2,setsar=1";

                for (var i = 0; i < videoFilePaths.Count; i++)
                {
                    var normPath = Path.Combine(tempDir, $"norm_{i}.mp4");
                    var normArgs = $"-y -i \"{videoFilePaths[i]}\" -vf \"{scaleFilter}\" -r 24 -c:v libx264 -preset veryfast -pix_fmt yuv420p -an \"{normPath}\"";
                    var (nCode, _, nErr) = await RunProcessAsync(exe, normArgs, ct);
                    if (nCode != 0)
                    {
                        return (false, $"ffmpeg {normArgs}", $"Lỗi chuẩn hóa clip #{i + 1}: {nErr}");
                    }

                    normalizedClips.Add(normPath);
                }

                if (normalizedClips.Count == 1)
                {
                    videoInputPath = normalizedClips[0];
                }
                else
                {
                    var listFile = Path.Combine(tempDir, "videos.txt");
                    var lines = normalizedClips.Select(p => $"file '{p.Replace("'", "'\\''")}'");
                    await File.WriteAllLinesAsync(listFile, lines, new UTF8Encoding(false), ct);

                    var concatPath = Path.Combine(tempDir, "concat.mp4");
                    var concatArgs = $"-y -f concat -safe 0 -i \"{listFile}\" -c copy \"{concatPath}\"";
                    var (cCode, _, cErr) = await RunProcessAsync(exe, concatArgs, ct);
                    if (cCode != 0)
                    {
                        return (false, $"ffmpeg {concatArgs}", $"Lỗi nối clip: {cErr}");
                    }

                    videoInputPath = concatPath;
                }
            }

            // Prepare voice audio track (concat if multiple files).
            string? voiceTrackPath = null;
            if (audioFilePaths.Count == 1)
            {
                voiceTrackPath = audioFilePaths[0];
            }
            else if (audioFilePaths.Count > 1)
            {
                var normAudios = new List<string>();
                for (var i = 0; i < audioFilePaths.Count; i++)
                {
                    var normWav = Path.Combine(tempDir, $"aud_{i}.wav");
                    var aNormArgs = $"-y -i \"{audioFilePaths[i]}\" -ar 24000 -ac 1 -c:a pcm_s16le \"{normWav}\"";
                    var (naCode, _, naErr) = await RunProcessAsync(exe, aNormArgs, ct);
                    if (naCode != 0)
                    {
                        return (false, $"ffmpeg {aNormArgs}", $"Lỗi chuẩn hóa audio #{i + 1}: {naErr}");
                    }

                    normAudios.Add(normWav);
                }

                var aListFile = Path.Combine(tempDir, "audios.txt");
                await File.WriteAllLinesAsync(aListFile, normAudios.Select(p => $"file '{p.Replace("'", "'\\''")}'"), new UTF8Encoding(false), ct);
                var mergedWav = Path.Combine(tempDir, "merged_voice.wav");
                var aArgs = $"-y -f concat -safe 0 -i \"{aListFile}\" -c copy \"{mergedWav}\"";
                var (aCode, _, aErr) = await RunProcessAsync(exe, aArgs, ct);
                if (aCode != 0)
                {
                    return (false, $"ffmpeg {aArgs}", $"Lỗi nối audio: {aErr}");
                }

                voiceTrackPath = mergedWav;
            }

            // Optional BGM + Voice mixing with volume controls.
            string? finalAudioPath = voiceTrackPath;
            var hasBgm = !string.IsNullOrWhiteSpace(bgmAudioPath) && File.Exists(bgmAudioPath);
            if (voiceTrackPath is not null && hasBgm)
            {
                var mixedWav = Path.Combine(tempDir, "mixed_audio.wav");
                var vVol = Math.Clamp(voiceVolume, 0.0, 3.0).ToString("F2", CultureInfo.InvariantCulture);
                var bVol = Math.Clamp(bgmVolume, 0.0, 2.0).ToString("F2", CultureInfo.InvariantCulture);
                var mixArgs = $"-y -i \"{voiceTrackPath}\" -stream_loop -1 -i \"{bgmAudioPath}\" -filter_complex \"[0:a]volume={vVol}[v];[1:a]volume={bVol}[b];[v][b]amix=inputs=2:duration=first:dropout_transition=2[aout]\" -map \"[aout]\" -c:a pcm_s16le \"{mixedWav}\"";
                var (mCode, _, mErr) = await RunProcessAsync(exe, mixArgs, ct);
                if (mCode != 0)
                {
                    return (false, $"ffmpeg {mixArgs}", $"Lỗi trộn voice và nhạc nền: {mErr}");
                }

                finalAudioPath = mixedWav;
            }
            else if (voiceTrackPath is not null && Math.Abs(voiceVolume - 1.0) > 0.01)
            {
                var adjWav = Path.Combine(tempDir, "voice_vol.wav");
                var vVol = Math.Clamp(voiceVolume, 0.0, 3.0).ToString("F2", CultureInfo.InvariantCulture);
                var vArgs = $"-y -i \"{voiceTrackPath}\" -af \"volume={vVol}\" -c:a pcm_s16le \"{adjWav}\"";
                var (vCode, _, vErr) = await RunProcessAsync(exe, vArgs, ct);
                if (vCode != 0)
                {
                    return (false, $"ffmpeg {vArgs}", $"Lỗi chỉnh âm lượng voice: {vErr}");
                }

                finalAudioPath = adjWav;
            }
            else if (voiceTrackPath is null && hasBgm)
            {
                var adjBgm = Path.Combine(tempDir, "bgm_vol.wav");
                var bVol = Math.Clamp(bgmVolume, 0.0, 2.0).ToString("F2", CultureInfo.InvariantCulture);
                var bArgs = $"-y -i \"{bgmAudioPath}\" -af \"volume={bVol}\" -c:a pcm_s16le \"{adjBgm}\"";
                var (bCode, _, bErr) = await RunProcessAsync(exe, bArgs, ct);
                if (bCode != 0)
                {
                    return (false, $"ffmpeg {bArgs}", $"Lỗi xử lý nhạc nền: {bErr}");
                }

                finalAudioPath = adjBgm;
            }

            // Final mux + trim + optional SRT burn-in -> H.264 / AAC MP4
            var argsBuilder = new StringBuilder("-y ");
            if (trimStartSec is > 0)
            {
                argsBuilder.Append($"-ss {trimStartSec.Value.ToString("F2", CultureInfo.InvariantCulture)} ");
            }

            argsBuilder.Append($"-i \"{videoInputPath}\" ");
            if (finalAudioPath is not null)
            {
                argsBuilder.Append($"-i \"{finalAudioPath}\" ");
            }

            if (trimDurationSec is > 0)
            {
                argsBuilder.Append($"-t {trimDurationSec.Value.ToString("F2", CultureInfo.InvariantCulture)} ");
            }

            if (!string.IsNullOrWhiteSpace(subtitleSrtPath) && File.Exists(subtitleSrtPath))
            {
                var escapedSrt = subtitleSrtPath.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'");
                argsBuilder.Append($"-vf \"subtitles='{escapedSrt}'\" ");
            }

            if (finalAudioPath is not null)
            {
                argsBuilder.Append("-map 0:v:0 -map 1:a:0 -c:v libx264 -preset veryfast -pix_fmt yuv420p -c:a aac -b:a 128k -shortest ");
            }
            else
            {
                argsBuilder.Append("-c:v libx264 -preset veryfast -pix_fmt yuv420p -an ");
            }

            argsBuilder.Append($"-movflags +faststart \"{outputFilePath}\"");
            var finalArgs = argsBuilder.ToString();
            var (code, _, err) = await RunProcessAsync(exe, finalArgs, ct);
            return code == 0
                ? (true, $"ffmpeg {finalArgs}", null)
                : (false, $"ffmpeg {finalArgs}", err);
        }
        finally
        {
            if (hasCrossMutex && crossProcessMutex is not null)
            {
                try { crossProcessMutex.ReleaseMutex(); } catch { }
            }

            crossProcessMutex?.Dispose();
            _renderSemaphore.Release();
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(string exe, string args, CancellationToken ct)
        => RunProcessCoreAsync(exe, args, _activeProcesses, ct);

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessCoreAsync(
        string exe,
        string args,
        ConcurrentDictionary<int, Process> activeProcesses,
        CancellationToken ct)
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
        activeProcesses[proc.Id] = proc;
        using var reg = ct.Register(() =>
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
            catch { }
        });

        try
        {
            var stdOutTask = proc.StandardOutput.ReadToEndAsync(ct);
            var stdErrTask = ReadTailLinesAsync(proc.StandardError, 200, ct);
            await proc.WaitForExitAsync(ct);
            return (proc.ExitCode, await stdOutTask, await stdErrTask);
        }
        finally
        {
            activeProcesses.TryRemove(proc.Id, out _);
        }
    }

    private static async Task<string> ReadTailLinesAsync(StreamReader reader, int maxLines, CancellationToken ct)
    {
        var tail = new Queue<string>(maxLines + 1);
        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null)
            {
                break;
            }

            tail.Enqueue(line);
            if (tail.Count > maxLines)
            {
                tail.Dequeue();
            }
        }

        return string.Join(Environment.NewLine, tail);
    }
}
