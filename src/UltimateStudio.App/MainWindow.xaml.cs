using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace UltimateStudio.App;

public partial class MainWindow : Window
{
    private StudioRuntime? _runtime;
    private IpcDispatcher? _dispatcher;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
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
                var viewsToCapture = new[] { "video-pro", "model-center", "ai-director", "image-studio", "voice-studio", "auto-editor", "accounts" };
                foreach (var view in viewsToCapture)
                {
                    await core.ExecuteScriptAsync($"document.querySelector('.nav-item[data-view=\"{view}\"]')?.click();");
                    await Task.Delay(250);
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
                  smartRouterOutput: document.getElementById('rt-decision-box')?.textContent?.trim() || ''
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

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _runtime?.Dispose();
    }
}
