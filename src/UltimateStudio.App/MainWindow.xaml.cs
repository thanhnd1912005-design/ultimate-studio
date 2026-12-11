using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace UltimateStudio.App;

public partial class MainWindow : Window
{
    private StudioRuntime? _runtime;
    private IpcDispatcher? _dispatcher;
    private DispatcherTimer? _idleMemoryTimer;
    private DateTimeOffset _lastInteractionUtc = DateTimeOffset.UtcNow;
    private bool _isLowMemoryMode;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
        StateChanged += MainWindow_StateChanged;
        Activated += MainWindow_Activated;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _runtime = await StudioRuntime.CreateAndInitializeAsync();
            _dispatcher = new IpcDispatcher(_runtime, new WpfNativeFilePicker());

            var userDataFolder = Path.Combine(_runtime.DataRoot, "webview2");
            Directory.CreateDirectory(userDataFolder);
            var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await StudioWebView.EnsureCoreWebView2Async(env);

            var core = StudioWebView.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsScriptEnabled = true;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.Settings.IsPinchZoomEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
#if !DEBUG
            core.Settings.AreDevToolsEnabled = false;
#endif

            _idleMemoryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _idleMemoryTimer.Tick += IdleMemoryTimer_Tick;
            _idleMemoryTimer.Start();

            var wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
            core.SetVirtualHostNameToFolderMapping(
                "app.ultimate.local",
                wwwroot,
                CoreWebView2HostResourceAccessKind.DenyCors);

            core.SetVirtualHostNameToFolderMapping(
                "assets.ultimate.local",
                _runtime.AssetsRoot,
                CoreWebView2HostResourceAccessKind.Allow);

            // Prevent arbitrary external navigation inside WebView2.
            core.NavigationStarting += (_, args) =>
            {
                _runtime.Logger.Info($"NavigationStarting: {args.Uri}");
                if (!args.Uri.StartsWith("https://app.ultimate.local/", StringComparison.OrdinalIgnoreCase))
                {
                    args.Cancel = true;
                }
            };

            core.NewWindowRequested += (_, args) => { args.Handled = true; };

            core.WebMessageReceived += async (_, args) =>
            {
                if (_dispatcher is null)
                {
                    return;
                }

                _lastInteractionUtc = DateTimeOffset.UtcNow;
                SetWebViewMemoryLevel(CoreWebView2MemoryUsageTargetLevel.Normal);
                var responseJson = await _dispatcher.DispatchAsync(args.WebMessageAsJson);
                core.PostWebMessageAsJson(responseJson);
            };

            core.NavigationCompleted += async (_, args) =>
            {
                _runtime.Logger.Info($"NavigationCompleted: IsSuccess={args.IsSuccess}, Status={args.WebErrorStatus}");
                if (!args.IsSuccess)
                {
                    return;
                }

                var benchArg = Environment.GetCommandLineArgs()
                    .FirstOrDefault(a => a.StartsWith("--benchmark=", StringComparison.OrdinalIgnoreCase));
                if (benchArg is not null)
                {
                    var benchPath = benchArg["--benchmark=".Length..].Trim('"');
                    await RunBenchmarkAsync(core, benchPath);
                    return;
                }

                var verifyArg = Environment.GetCommandLineArgs()
                    .FirstOrDefault(a => a.StartsWith("--verify-ui=", StringComparison.OrdinalIgnoreCase));
                if (verifyArg is not null)
                {
                    var reportPath = verifyArg["--verify-ui=".Length..].Trim('"');
                    var shotsArg = Environment.GetCommandLineArgs()
                        .FirstOrDefault(a => a.StartsWith("--screenshots-dir=", StringComparison.OrdinalIgnoreCase));
                    var shotsDir = shotsArg?["--screenshots-dir=".Length..].Trim('"');
                    await RunUiSelfVerificationAsync(core, reportPath, shotsDir);
                }
            };

            core.Navigate("https://app.ultimate.local/index.html");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Không thể khởi tạo Ultimate Studio: {ex.Message}",
                "Lỗi khởi động",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Close();
        }
    }

    private async Task RunUiSelfVerificationAsync(CoreWebView2 core, string reportPath, string? screenshotsDir = null)
    {
        try
        {
            string? readyJson = null;
            for (var i = 0; i < 30; i++)
            {
                await Task.Delay(150);
                var probeRaw = await core.ExecuteScriptAsync(
                    "JSON.stringify({ ready: !!(window.__studioState && document.getElementById('provider-select')?.options?.length) })");
                var probeStr = JsonSerializer.Deserialize<string>(probeRaw);
                if (probeStr is not null && probeStr.Contains("true", StringComparison.OrdinalIgnoreCase))
                {
                    readyJson = probeStr;
                    break;
                }
            }

            if (readyJson is null)
            {
                throw new TimeoutException("WebView2 UI did not finish bootstrap in time.");
            }

            var initialRaw = await core.ExecuteScriptAsync("""
                (() => {
                  const sidebarItems = Array.from(document.querySelectorAll('.nav-item')).map(x => ({
                    id: x.dataset.view || x.textContent.trim(),
                    disabled: x.classList.contains('disabled')
                  }));
                  const providers = Array.from(document.getElementById('provider-select').options).map(o => o.value);
                  return JSON.stringify({
                    title: document.title,
                    activeProjectId: window.__studioState?.activeProjectId || null,
                    totalModelsInCatalog: (window.__studioState?.models || []).length,
                    ffmpegAvailable: !!window.__studioState?.ffmpeg?.available,
                    ffprobeAvailable: !!window.__studioState?.ffmpeg?.ffprobeAvailable,
                    videoProviderCount: providers.length,
                    videoProviders: providers,
                    initialSubmitDisabled: !!document.getElementById('btn-submit-api')?.disabled,
                    initialBlockReason: document.getElementById('api-block-reason')?.textContent?.trim() || '',
                    handoffEnabled: !document.getElementById('btn-open-flow')?.disabled,
                    importEnabled: !document.getElementById('btn-import-mp4')?.disabled,
                    initialBudgetBadge: document.getElementById('budget-summary-badge')?.textContent?.trim() || '',
                    sidebarItems
                  });
                })()
                """);
            var initialStr = JsonSerializer.Deserialize<string>(initialRaw) ?? "{}";

            // Create the Vietnamese Comedy Demo project via real UI button.
            await core.ExecuteScriptAsync("""
                (() => {
                  document.querySelector('.nav-item[data-view="projects"]').click();
                  document.getElementById('btn-create-comedy-demo').click();
                })()
                """);
            await Task.Delay(450);

            await core.ExecuteScriptAsync("""
                (() => {
                  document.querySelector('.nav-item[data-view="model-center"]').click();
                  document.getElementById('mc-model-id').value = 'gemini-3.1-ui-check';
                  document.getElementById('mc-display-name').value = 'UI Check Flash-Lite';
                  document.getElementById('btn-save-model').click();
                  document.getElementById('btn-test-smart-router')?.click();
                })()
                """);
            await Task.Delay(350);

            await core.ExecuteScriptAsync("""
                (() => {
                  document.querySelector('.nav-item[data-view="accounts"]').click();
                  const accProv = document.getElementById('acc-provider');
                  accProv.value = 'minimax_hailuo';
                  accProv.dispatchEvent(new Event('change'));
                  document.getElementById('acc-label').value = 'UI Test MiniMax';
                  document.getElementById('acc-secret').value = 'mm-ui-verify-secret';
                  document.getElementById('btn-save-account').click();
                  document.getElementById('btn-estimate-project')?.click();
                })()
                """);
            await Task.Delay(350);

            await core.ExecuteScriptAsync("""
                (() => {
                  document.getElementById('budget-mode').value = 'Economy';
                  document.getElementById('budget-limit').value = '1.00';
                  document.getElementById('btn-save-budget').click();
                })()
                """);
            await Task.Delay(350);

            await core.ExecuteScriptAsync("""
                (() => {
                  document.querySelector('.nav-item[data-view="video-pro"]').click();
                  const prov = document.getElementById('provider-select');
                  prov.value = 'minimax_hailuo';
                  prov.dispatchEvent(new Event('change'));
                  document.getElementById('btn-build-handoff-bundle')?.click();
                })()
                """);
            await Task.Delay(450);

            var capturedScreenshots = new List<string>();
            if (!string.IsNullOrWhiteSpace(screenshotsDir))
            {
                Directory.CreateDirectory(screenshotsDir);
            }

            var viewsToCapture = new[] { "creator", "video-pro", "model-center", "ai-director", "image-studio", "voice-studio", "auto-editor", "accounts" };
            foreach (var view in viewsToCapture)
            {
                await core.ExecuteScriptAsync($"document.querySelector('.nav-item[data-view=\"{view}\"]')?.click();");
                await Task.Delay(250);
                if (!string.IsNullOrWhiteSpace(screenshotsDir))
                {
                    var shotPath = Path.Combine(screenshotsDir, $"{view}.png");
                    await using var fs = File.Create(shotPath);
                    await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
                    capturedScreenshots.Add(shotPath);
                }
            }

            var afterRaw = await core.ExecuteScriptAsync("""
                (() => JSON.stringify({
                  activeProjectIdAfterDemo: window.__studioState?.activeProjectId || null,
                  projectCount: (window.__studioState?.projects || []).length,
                  demoCharacterCount: (window.__studioState?.characters || []).length,
                  demoSceneCount: (window.__studioState?.scenes || []).length,
                  totalModelsAfterAdd: (window.__studioState?.models || []).length,
                  accountCount: (window.__studioState?.accounts || []).length,
                  budgetBadgeAfterUpdate: document.getElementById('budget-summary-badge')?.textContent?.trim() || '',
                  selectedProvider: document.getElementById('provider-select').value,
                  submitDisabledAfterBudgetAndKey: !!document.getElementById('btn-submit-api')?.disabled,
                  secretInputCleared: document.getElementById('acc-secret').value === '',
                  estimateText: document.getElementById('estimate-badge')?.textContent?.trim() || '',
                  aiDirectorModelCount: document.getElementById('dir-model').options.length,
                  imageStudioModelCount: document.getElementById('img-model').options.length,
                  voiceStudioModelCount: document.getElementById('tts-model').options.length,
                  costOptionsRenderedCount: document.querySelectorAll('#project-cost-options .list-item').length,
                  handoffBundleScenesCount: document.querySelectorAll('#handoff-bundle-scenes .list-item').length,
                  smartRouterOutput: document.getElementById('rt-decision-box')?.textContent?.trim() || '',
                  scriptSourceOptionsCount: document.getElementById('uc-script-source')?.options?.length || 0,
                  codexPanelRendered: !!document.getElementById('btn-codex-test-mcp'),
                  codexTomlLength: (document.getElementById('codex-toml-preview')?.value || '').length
                }))()
                """);
            var afterStr = JsonSerializer.Deserialize<string>(afterRaw) ?? "{}";

            var combined = JsonSerializer.Serialize(new
            {
                initial = JsonDocument.Parse(initialStr).RootElement,
                afterInteractions = JsonDocument.Parse(afterStr).RootElement,
                screenshots = capturedScreenshots
            }, new JsonSerializerOptions { WriteIndented = true });

            var dir = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await File.WriteAllTextAsync(reportPath, combined);
            _runtime?.Logger.Info($"UI self-verification completed and wrote {reportPath}");
        }
        catch (Exception ex)
        {
            _runtime?.Logger.Error($"UI self-verification failed: {ex.Message}", ex);
        }
        finally
        {
            Dispatcher.Invoke(Close);
        }
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            SetWebViewMemoryLevel(CoreWebView2MemoryUsageTargetLevel.Low);
        }
        else
        {
            _lastInteractionUtc = DateTimeOffset.UtcNow;
            SetWebViewMemoryLevel(CoreWebView2MemoryUsageTargetLevel.Normal);
        }
    }

    private void MainWindow_Activated(object? sender, EventArgs e)
    {
        _lastInteractionUtc = DateTimeOffset.UtcNow;
        SetWebViewMemoryLevel(CoreWebView2MemoryUsageTargetLevel.Normal);
    }

    private void IdleMemoryTimer_Tick(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized ||
            DateTimeOffset.UtcNow - _lastInteractionUtc >= TimeSpan.FromSeconds(45))
        {
            if (!_isLowMemoryMode)
            {
                SetWebViewMemoryLevel(CoreWebView2MemoryUsageTargetLevel.Low);
                GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
            }
        }
    }

    private void SetWebViewMemoryLevel(CoreWebView2MemoryUsageTargetLevel level)
    {
        try
        {
            var core = StudioWebView?.CoreWebView2;
            if (core is null)
            {
                return;
            }

            var wantLow = level == CoreWebView2MemoryUsageTargetLevel.Low;
            if (_isLowMemoryMode != wantLow)
            {
                core.MemoryUsageTargetLevel = level;
                _isLowMemoryMode = wantLow;
            }
        }
        catch
        {
            // Control already disposing.
        }
    }

    private async Task RunBenchmarkAsync(CoreWebView2 core, string reportPath)
    {
        try
        {
            for (var i = 0; i < 30; i++)
            {
                await Task.Delay(150);
                var readyRaw = await core.ExecuteScriptAsync("JSON.stringify({ ready: !!window.__studioState })");
                if (readyRaw.Contains("true", StringComparison.OrdinalIgnoreCase)) break;
            }

            var results = new Dictionary<string, object?>();
            results["startup"] = CaptureSelfProcessSnapshot();

            // 1. Open 6-scene Comedy Demo
            await core.ExecuteScriptAsync("""
                (() => {
                  document.querySelector('.nav-item[data-view="projects"]').click();
                  document.getElementById('btn-create-comedy-demo').click();
                })()
                """);
            await Task.Delay(450);
            results["afterOpen6SceneDemo"] = CaptureSelfProcessSnapshot();

            // 2. Repeatedly cycle across all 10 views (30 switches)
            var allViews = new[] { "overview", "projects", "model-center", "ai-director", "image-studio", "video-pro", "voice-studio", "auto-editor", "accounts", "settings" };
            for (var cycle = 0; cycle < 3; cycle++)
            {
                foreach (var v in allViews)
                {
                    await core.ExecuteScriptAsync($"document.querySelector('.nav-item[data-view=\"{v}\"]')?.click();");
                    await Task.Delay(60);
                }
            }
            results["after30ViewSwitches"] = CaptureSelfProcessSnapshot();

            // 3. Synthetic FFmpeg 6-clip media preview + real H.264/AAC export + release check
            var status = _runtime is not null ? await _runtime.MediaEditor.GetToolStatusAsync() : null;
            if (status is { FfmpegAvailable: true } && _runtime is not null)
            {
                var synthDir = Path.Combine(_runtime.DataRoot, "bench_synth");
                Directory.CreateDirectory(synthDir);
                var clip1 = Path.Combine(synthDir, "c1.mp4");
                var clip2 = Path.Combine(synthDir, "c2.mp4");
                var wav1 = Path.Combine(synthDir, "v1.wav");
                await RunBenchProcessAsync(status.FfmpegPath!, $"-y -f lavfi -i testsrc=duration=3:size=720x1280:rate=24 -c:v libx264 -pix_fmt yuv420p \"{clip1}\"");
                await RunBenchProcessAsync(status.FfmpegPath!, $"-y -f lavfi -i color=c=blue:size=720x1280:duration=3:rate=24 -c:v libx264 -pix_fmt yuv420p \"{clip2}\"");
                await RunBenchProcessAsync(status.FfmpegPath!, $"-y -f lavfi -i sine=frequency=440:duration=4 -ar 24000 -ac 1 \"{wav1}\"");

                var (_, v1) = await _runtime.ProductionEngine.ImportRealVideoAsync("proj-demo-cho-que", clip1, Core.Models.OriginType.ImportedHandoff, "bench 1");
                var (_, v2) = await _runtime.ProductionEngine.ImportRealVideoAsync("proj-demo-cho-que", clip2, Core.Models.OriginType.ImportedHandoff, "bench 2");
                var aud = new Core.Models.AssetRecord("ast-b-aud", "proj-demo-cho-que", null, Core.Models.OriginType.ImportedLocal, "v1.wav", wav1, "sha", new FileInfo(wav1).Length, "audio/wav", "{}", DateTimeOffset.UtcNow);
                await _runtime.Repository.SaveAssetAsync(aud);

                await core.ExecuteScriptAsync("document.querySelector('.nav-item[data-view=\"auto-editor\"]').click();");
                await Task.Delay(250);
                var exportResult = await _runtime.ProductionEngine.RunAutoEditStageAsync(new Core.Models.MediaEditRequest(
                    "proj-demo-cho-que", [v1.Id, v2.Id], [aud.Id], "bench_out.mp4", null, null, 1.0, 0.2, 720, 1280));
                results["ffmpegExportSuccess"] = exportResult.Success;
                results["duringOrAfterFfmpegExport"] = CaptureSelfProcessSnapshot();

                await core.ExecuteScriptAsync("window.__studioRefresh && window.__studioRefresh();");
                await Task.Delay(400);
                results["afterMediaPreviewLoad"] = CaptureSelfProcessSnapshot();

                // Switch away to trigger media release + low memory trim
                await core.ExecuteScriptAsync("document.querySelector('.nav-item[data-view=\"overview\"]').click();");
                SetWebViewMemoryLevel(CoreWebView2MemoryUsageTargetLevel.Low);
                await Task.Delay(500);
                results["afterReleaseAndTrim"] = CaptureSelfProcessSnapshot();
            }

            var outDir = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrWhiteSpace(outDir)) Directory.CreateDirectory(outDir);
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            Dispatcher.Invoke(Close);
        }
    }

    private static object CaptureSelfProcessSnapshot()
    {
        var self = Process.GetCurrentProcess();
        self.Refresh();
        return new
        {
            pid = self.Id,
            appWsMB = Math.Round(self.WorkingSet64 / 1048576.0, 1),
            appPrivMB = Math.Round(self.PrivateMemorySize64 / 1048576.0, 1),
            gcHeapMB = Math.Round(GC.GetTotalMemory(false) / 1048576.0, 1)
        };
    }

    private static async Task RunBenchProcessAsync(string exe, string args)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        var o = proc.StandardOutput.ReadToEndAsync();
        var e = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        _ = await o;
        _ = await e;
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        if (_idleMemoryTimer is not null)
        {
            _idleMemoryTimer.Stop();
            _idleMemoryTimer.Tick -= IdleMemoryTimer_Tick;
            _idleMemoryTimer = null;
        }
        StateChanged -= MainWindow_StateChanged;
        Activated -= MainWindow_Activated;

        try { StudioWebView?.Dispose(); } catch { }
        _runtime?.Dispose();
    }
}
