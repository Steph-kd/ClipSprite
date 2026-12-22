using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using ClipSprite.App.Services;
using ClipSprite.App.Themes;
using ClipSprite.App.ViewModels;
using ClipSprite.App.Views;
using ClipSprite.Capture;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.Diagnostics;
using ClipSprite.Core.History;
using ClipSprite.Core.Runtime;
using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Shell.App;
using ClipSprite.Shell.Bootstrap;
using ClipSprite.Shell.Popup;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites;
using ClipSprite.Sprites.Motion;
using ClipSprite.Shell.SingleInstance;
using ClipSprite.Shell.Startup;
using ClipSprite.Shell.Tray;
using ClipSprite.Storage;

namespace ClipSprite.App;

/// <summary>
/// The application shell: single instance, data root, settings, capture, tray,
/// history popup, and the one exit sequence.
/// </summary>
/// <remarks>
/// Startup order is fixed by the task book (§4.9): single instance, resolve the
/// data root (first-run dialog when there is none), create the layout, load
/// settings, open the history store, create the clipboard message window, start
/// capture, then show the tray. Capture starts last so the clipboard is not read
/// while the user is still choosing a folder.
/// </remarks>
public partial class App : Application
{
    private CommandLineOptions _options;
    private MutexSingleInstanceChannel? _instance;
    private FileLogger? _logger;
    private ClipboardMessageWindow? _messageWindow;
    private Thread? _messageThread;
    private ClipboardCaptureService? _capture;
    private HistoryStore? _writeStore;
    private HistoryStore? _readStore;
    private ShellNotifyIconTray? _tray;
    private ClipSprite.Shell.Settings.TrayHotKeyRegistry? _hotKeys;
    private JsonSettingsStore? _settingsStore;
    private readonly CustomSpriteStore _spriteStore = new() { Log = null };
    private Feedback.FeedbackHost? _feedback;

    /// <summary>S8 (R2 B-01): the start-up particle animation, if it plays.</summary>
    private Feedback.StartupAnimationPlayer? _startupAnimation;

    /// <summary>The accent the start-up animation and tray highlight use (amendment 1).</summary>
    private uint _startupAccent = ClipSprite.Sprites.Render.StartupParticleRenderer.DefaultAccentArgb;

    /// <summary>
    /// The copy-intent evidence source: a low-level keyboard hook that records
    /// when the user really pressed Ctrl+C / Ctrl+X. Null when the OS refused
    /// it, which the gate reads as "no intent" rather than "always".
    /// </summary>
    private ClipSprite.Platform.Windows.Input.KeyboardHook? _keyHook;

    /// <summary>
    /// The second intent evidence source: when the user last made a plain left
    /// click. It is what recognises a copy made with the mouse. Null when the
    /// OS refused it, in which case mouse-made copies stay silent.
    /// </summary>
    private ClipSprite.Platform.Windows.Input.MouseClickHook? _mouseHook;
    private AppShellController? _controller;
    private HistoryPopupWindow? _popup;
    private HistoryPopupViewModel? _popupModel;
    private MainWindow? _settingsWindow;
    private RuntimeLayout? _layout;
    private IStartupRegistration? _startup;
    private UiHeartbeat? _heartbeat;
    private UiStallWatchdog? _watchdog;
    private SupervisorClient? _supervisor;
    private DispatcherTimer? _supervisorHeartbeatTimer;

    /// <summary>Pulses the supervisor heartbeat during a diagnostic session.</summary>
    private SupervisorPulseTimer? _diagnosticPulse;
    private DiagnosticsCleanupService? _diagnosticsCleanup;
    private DiagnosticsTrayNotifier? _diagnosticsNotifier;
    private bool _shutdownStarted;

    /// <inheritdoc />
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // S9 (R2 B-05): a batch command runs before the single instance, the
        // tray and WPF, so it works while ClipSprite is already in the tray.
        // It exits the process with the command's code; nothing else starts.
        if (ClipSprite.Shell.App.MergeDataRootCommand.IsRequested(e.Args))
        {
            RunMergeDataRootCommand(e.Args);
            return;
        }

        _options = CommandLineOptions.Parse(e.Args);

        try
        {
            Start();
        }
        catch (Exception error)
        {
            Log("startup-failed:" + error.GetType().Name + ": " + error.Message);
            MessageBox.Show(
                "ClipSprite 启动失败：\n" + error.Message,
                "ClipSprite",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            EmergencyShutdown();
        }
    }

    private void Start()
    {
        // AppContext.BaseDirectory, not Assembly.Location: in a single-file
        // publish the managed assembly has no path on disk, so Assembly.Location
        // throws IL3000 at build time under the single-file analyser and returns
        // an empty string at run time. The base directory of a single-file app is
        // the directory the bundle was extracted to (or the bundle itself when it
        // runs in place), which is what the pointer file next to the executable
        // is resolved against either way.
        var executablePath = Environment.ProcessPath
            ?? Path.Combine(AppContext.BaseDirectory, "ClipSprite.exe");

        if (_options.ShowHelp)
        {
            // --help lists every --diagnose name, so a reader can find them
            // without the source tree.
            ConsoleBridge.EnsureConsole();
            Console.Out.WriteLine(CommandLineOptions.Usage);
            Console.Out.Flush();
            Shutdown(0);
            return;
        }

        if (_options.Diagnostic is not null)
        {
            // A diagnostic runs before the single-instance check: it must be
            // runnable while ClipSprite is already in the tray.
            if (string.Equals(_options.Diagnostic, DiagnosticCommands.UiStall, StringComparison.OrdinalIgnoreCase))
            {
                // D3 (task M2-4C): ui-stall assembles its own watchdog rig and
                // blocks the UI thread itself; it never reaches the normal
                // start-up below, and it returns through RunUiStallDiagnostic.
                var stallCode = RunUiStallDiagnostic(_options.DiagnosticOutputPath ?? string.Empty);
                Shutdown(stallCode);
                return;
            }

            var code = DiagnosticCommands.Run(
                _options.Diagnostic,
                _options.DiagnosticOutputPath ?? string.Empty,
                _options.DiagnosticArgument,
                _options.ExtraArguments);
            Shutdown(code);
            return;
        }

        if (_options.PrintStartupCommand)
        {
            // Dry run: print, write nothing, exit 0. This is the only startup
            // registration path a tester can exercise without a registry write.
            ConsoleBridge.EnsureConsole();
            Console.Out.WriteLine(StartupCommand.Build(executablePath));
            Console.Out.Flush();
            Shutdown(0);
            return;
        }

        // 1. Single instance.
        _instance = new MutexSingleInstanceChannel(executablePath, Log);
        if (!_instance.IsPrimary)
        {
            // A signal failure is logged and still exits 0: the user's second
            // double-click has done what it could, and an error dialog here
            // would be noise. The logger is created early for this branch only,
            // because "signal failed" is exactly the case a reader needs to find
            // in the log afterwards.
            TryCreateEarlyLogger(executablePath);
            var signalled = _instance.TrySignalPrimary();
            Log("secondary-instance: signal=" + (signalled ? "sent" : "failed"));
            QuitBeforeShellExists();
            return;
        }

        // S2: a second launch re-attaches the tray icon (explorer may have
        // wiped it) and opens the history popup. _tray may not exist yet for a
        // very early activation, so keep the access null-safe.
        _instance.Activated += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            _tray?.Reattach();
            ShowHistory();
        }));

        // 2. Resolve the data root.
        var executableDirectory = Path.GetDirectoryName(executablePath)
            ?? AppContext.BaseDirectory;
        var pointerFile = new PortablePointerFile(Path.Combine(executableDirectory, PointerFileName));
        var environmentValue = Environment.GetEnvironmentVariable(BootstrapResolver.EnvironmentVariable);
        var resolution = BootstrapResolver.Resolve(environmentValue, pointerFile.ReadText());
        Log("bootstrap: source=" + resolution.Source + " reason=" + resolution.Reason);

        string? dataRoot = resolution.DataRoot;

        if (resolution.Source == BootstrapSource.NeedsFirstRun)
        {
            if (_options.Autostart)
            {
                // Started by the Run key with no usable pointer: there is nobody
                // to ask, so leave quietly rather than open a dialog at logon.
                Log("autostart: no usable data root (" + resolution.Reason + "), exiting");
                QuitBeforeShellExists();
                return;
            }

            var installedExePath = executablePath;
            var installedDataRoot = string.Empty;
            var copiedToNewDirectory = false;

            var dialog = new FirstRunDialog(applyDataRoot: async chosenRoot =>
            {
                var installDir = Path.GetFullPath(chosenRoot);
                Directory.CreateDirectory(installDir);

                var exeName = Path.GetFileName(executablePath);
                var targetExe = Path.Combine(installDir, exeName);
                var sameFile = string.Equals(
                    Path.GetFullPath(targetExe),
                    Path.GetFullPath(executablePath),
                    StringComparison.OrdinalIgnoreCase);

                var dataDir = Path.Combine(installDir, "data");
                var targetPointer = new PortablePointerFile(Path.Combine(installDir, PointerFileName));

                await Task.Run(() =>
                {
                    if (!sameFile && File.Exists(executablePath))
                    {
                        var sourceDir = Path.GetDirectoryName(executablePath) ?? AppContext.BaseDirectory;
                        var isMultiFile = File.Exists(Path.Combine(sourceDir, "ClipSprite.dll"));
                        if (isMultiFile)
                        {
                            CopyDirectoryContents(sourceDir, installDir, PointerFileName);
                        }
                        else
                        {
                            File.Copy(executablePath, targetExe, overwrite: true);
                        }
                    }

                    targetPointer.Write(dataDir);
                    _ = RuntimePaths.EnsureCreated(dataDir);
                });

                installedExePath = targetExe;
                installedDataRoot = dataDir;
                copiedToNewDirectory = !sameFile;
                Log("first-run: installed exe=" + installedExePath + " data=" + installedDataRoot);
            });
            var accepted = dialog.ShowDialog() == true && dialog.InstallationCompleted && dialog.SelectedDataRoot is { Length: > 0 };
            if (!accepted || dialog.SelectedDataRoot is null)
            {
                // Nothing was written; the user cancelled before installation.
                Log("first-run: cancelled, nothing written");
                QuitBeforeShellExists();
                return;
            }

            if (dialog.ShouldCreateDesktopShortcut)
            {
                if (DesktopShortcutHelper.TryCreate(
                    installedExePath,
                    "ClipSprite",
                    "ClipSprite 剪贴板历史与光晕精灵",
                    out var shortcutError))
                {
                    Log("first-run: desktop shortcut created -> " + installedExePath);
                }
                else
                {
                    Log("first-run: desktop shortcut failed: " + shortcutError);
                }
            }

            if (!dialog.ShouldLaunchApp)
            {
                Log("first-run: completed, user chose not to launch now");
                QuitBeforeShellExists();
                return;
            }

            if (copiedToNewDirectory)
            {
                // Release the installer's mutex first, then launch the installed copy
                // so the running process lives inside the chosen folder.
                _instance?.Dispose();
                _instance = null;
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(installedExePath)
                    {
                        WorkingDirectory = Path.GetDirectoryName(installedExePath) ?? AppContext.BaseDirectory,
                        UseShellExecute = true,
                    });
                    Log("first-run: launched installed exe=" + installedExePath);
                }
                catch (Exception error)
                {
                    Log("first-run: failed to launch installed exe: " + error.Message);
                }

                QuitBeforeShellExists();
                return;
            }

            dataRoot = installedDataRoot;
        }

        if (string.IsNullOrEmpty(dataRoot))
        {
            throw new InvalidOperationException("data-root-unresolved");
        }

        // 3. Create the layout, then the logger that lives inside it.
        _layout = RuntimePaths.EnsureCreated(dataRoot);

        // The tray icon lives in the assembly (single-file publish ships no
        // loose files); unpack it where LoadImageW can read it.
        ShellNotifyIconTray.TrayIconPath = BrandIconInstaller.Ensure(_layout.DataRoot, Log);

        _logger = new FileLogger(_layout.LogsDirectory);
        Log("startup: data root " + _layout.DataRoot);

        // 4. Settings.
        _settingsStore = new JsonSettingsStore(_layout.ConfigPath) { Log = Log };
        var settings = _settingsStore.Load();
        ThemeManager.Apply(settings.App.ThemeStyle, settings.App.ThemeMode, settings.App.AccentColor);
        var outcome = _settingsStore.LastOutcome;
        Log("settings: status=" + outcome.Status + (outcome.BackupPath is null ? string.Empty : " backup=" + outcome.BackupPath));
        foreach (var warning in outcome.Warnings)
        {
            Log("settings-warning: " + warning);
        }

        // Amendment 1 (§3.4): the tray highlight is generated at run time from
        // the current accent, so it follows the theme colour instead of a
        // colour baked in at build time. A null path leaves FlashHighlight
        // logging a generate failure instead of pretending to highlight.
        _startupAccent = ClipSprite.Shell.Settings.AccentPalette.ParseOrDefault(settings.App.AccentColor);
        ShellNotifyIconTray.HighlightIconPath = BrandIconInstaller.EnsureHighlight(_layout.DataRoot, _startupAccent, Log);
        Log(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"accent: #{_startupAccent & 0xFFFFFF:X6} highlight={ShellNotifyIconTray.HighlightIconPath ?? "none"}"));

        // 5. History: two connections, because the capture service writes on
        //    one thread while the popup reads on another.
        var storageOptions = new StorageOptions();
        _writeStore = new HistoryStore(_layout.DatabasePath, storageOptions);
        _readStore = new HistoryStore(_layout.DatabasePath, storageOptions);

        // 6. Clipboard message window on its own STA thread.
        StartMessageThread();

        // 6b. Copy intent. The hook records real Ctrl+C/Ctrl+X; without it the
        //     strict gate cannot see a chord and answers "no intent" for every
        //     change, which is the deliberate failure direction (a missed halo,
        //     never a false one). Install must happen on this thread, the one
        //     that pumps messages.
        InstallIntentHook();
        InstallMouseIntentHook();

        // 7. Capture.
        _capture = new ClipboardCaptureService(
            _messageWindow!,
            new ClipboardReaderAdapter(isPrivacyProtectionEnabled: () => _controller?.Settings.Capture.PrivacyProtectionEnabled ?? settings.Capture.PrivacyProtectionEnabled),
            new ClipboardWriterAdapter(),
            _writeStore,
            new CaptureOptions(
                TimeSpan.FromMilliseconds(60),
                settings.History.RetentionCount,
                DiskQuotaBytes: settings.History.DiskQuotaMb * 1024L * 1024L,
                MaxItemBytes: settings.History.MaxItemMb * 1024L * 1024L),
            blobStore: new BlobStore(_layout.BlobsDirectory),
            dataRoot: _layout.DataRoot,
            timeProvider: null,
            onEvent: OnCaptureEvent,
            log: Log,
            intentObserver: ObserveCopyIntent,
            intentMode: CopyIntentMode.Strict,
            ownerProbe: OwnerTraceEnabled() ? new ClipboardOwnerProbe() : null);

        Log("intent: mode=chord-or-click");

        if (settings.Capture.Paused)
        {
            _capture.Pause();
        }

        // 8. Popup and settings window.
        _popupModel = new HistoryPopupViewModel(
            _readStore,
            CopyTextAsync,
            settings.History,
            Log,
            copyItemAsync: CopyItemAsync,
            isPaused: () => _capture?.IsPaused ?? false,
            resumeRequested: () => SetPaused(false),
            dataRoot: _layout.DataRoot);
        _popup = new HistoryPopupWindow(_popupModel)
        {
            Log = Log,
            DetailFontSize = settings.History.DetailFontSize,
        };

        // J-3: the feedback for a copy the user made from our own history
        // surface. Both hosts (tray popup and settings page) share this one
        // view model, so one subscription covers every surface. PresentUserCopy
        // runs while the clicked row is still on screen - the view model raises
        // CopySucceeded before it raises CloseRequested - and it inserts
        // nothing and touches no capture state.
        _popupModel.CopySucceeded += request =>
        {
            try
            {
                _feedback?.PresentUserCopy(request.Anchor, request.Source);
            }
            catch (Exception feedbackError)
            {
                Log("popup-copy: feedback failed " + feedbackError.GetType().Name);
            }
        };

        // 8a. Popup position (§2.6 R6 / U6): the window reads the saved spot when
        //     it opens and reports the new one after a drag. The shell stays the
        //     only writer of settings, so persistence lives here.
        _popup.SavedPosition = () =>
        {
            var history = _controller?.Settings.History ?? settings.History;
            return history.PopupPositionSaved
                ? new PopupSavedPosition(true, history.PopupLeftPx, history.PopupTopPx)
                : PopupSavedPosition.None;
        };
        _popup.PositionChanged = (left, top) =>
        {
            if (_controller is null)
            {
                return;
            }

            _ = SaveSettings(_controller.Settings with
            {
                History = _controller.Settings.History with
                {
                    PopupPositionSaved = true,
                    PopupLeftPx = left,
                    PopupTopPx = top,
                },
            });
        };

        // 8b. Create the popup's HWND now, not on the user's first click: the
        //     first Show() of a layered window costs far more than later ones
        //     (measured 364-376 ms cold against 15-36 ms warm, and an empty
        //     history cost the same, so it is handle creation, not the rows).
        //     See HistoryPopupWindow.WarmUp. Failure here is not fatal - the
        //     popup still works, its first open is just slower.
        try
        {
            _popup.WarmUp();
        }
        catch (Exception warmUpError)
        {
            Log("popup: warm-up failed " + warmUpError.GetType().Name);
        }

        // 9. Startup registration.
        // Task M2-4J F-12: the switch writes the real per-user Run value, so the
        // Run key - not config.json - is what this switch means. A file that
        // disagrees with the key (an older build wrote it, or the value was
        // removed by hand) is corrected to the registry before anything binds
        // to it, otherwise the page would show a switch that lies.
        _startup = new RunKeyStartupRegistration();
        var registeredStartup = SafeIsStartupEnabled(settings.App.RunAtStartup);
        if (registeredStartup != settings.App.RunAtStartup)
        {
            Log("startup: reconciled to the Run key enabled=" + registeredStartup);
            settings = settings with
            {
                App = settings.App with { RunAtStartup = registeredStartup },
            };
        }

        // 10. Tray.
        _tray = new ShellNotifyIconTray(
            isPaused: () => _capture?.IsPaused ?? false,
            isStartupEnabled: () => _startup?.IsEnabled() ?? false,
            tooltip: "ClipSprite",
            log: Log,
            isUiStalled: () => _heartbeat is null || _heartbeat.StalledForMs(Environment.TickCount64) >= UiStallPolicy.WarnThresholdMs);

        _tray.LeftClick += (_, _) => Dispatcher.BeginInvoke(new Action(ToggleHistory));
        _tray.SettingsRequested += (_, _) =>
        {
            Log("tray: settings-requested");
            Dispatcher.BeginInvoke(new Action(ShowSettings));
        };
        _tray.ExitRequested += (_, _) => Dispatcher.BeginInvoke(new Action(RequestExitFromTray));
        _tray.PauseToggled += (_, paused) => Dispatcher.BeginInvoke(new Action(() => SetPaused(paused)));
        _tray.StartupToggled += (_, enabled) => Dispatcher.BeginInvoke(new Action(() => SetStartup(enabled)));

        // S3: global hot key. The WM_HOTKEY fires on the tray thread; the event
        // is marshalled to the UI thread and reuses the left-click action.
        _hotKeys = new ClipSprite.Shell.Settings.TrayHotKeyRegistry(_tray);
        _tray.HotKeyTriggered += (_, _) => Dispatcher.BeginInvoke(new Action(ToggleHistory));
        var startupHotKey = settings.App.HotKey;
        if (!ApplyHotKey(startupHotKey, out var hotKeyError))
        {
            Log("hotkey: startup registration failed: " + hotKeyError);
        }

        // 11. The controller owns the exit sequence.
        _controller = new AppShellController(
            new CaptureShutdownAdapter(_capture),
            new StorePair(_writeStore, _readStore),
            _tray,
            _settingsStore,
            settings,
            _instance,
            Log);
        _controller.ExitCompleted += (_, _) => Dispatcher.BeginInvoke(new Action(() => Shutdown(0)));

        // 11b. Feedback layer. Built here rather than at start-up so the host
        //      reads settings through the controller, which is the single owner
        //      of the current settings snapshot.
        _feedback = new Feedback.FeedbackHost(
            () => _controller!.Settings,
            () => _controller!.Settings.Capture.Paused,
            _layout.DataRoot,
            Log);

        // 11c. Create the overlay windows now, not on the user's first copy.
        //      A layered window's first Show costs hundreds of milliseconds, and
        //      spent on the first copy it is spent inside that animation's own
        //      lifetime - so the first copy after a cold start showed nothing at
        //      all. Failure is not fatal: feedback still works, its first copy is
        //      just slow.
        try
        {
            var warmUpClock = System.Diagnostics.Stopwatch.StartNew();
            _feedback.WarmUp();
            warmUpClock.Stop();
            Log(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"feedback: warmed-up cost={warmUpClock.ElapsedMilliseconds}ms"));
        }
        catch (Exception warmUpError)
        {
            Log("feedback: warm-up failed " + warmUpError.GetType().Name);
        }

        // S8 (R2 B-01): the start-up particle animation. After the overlay
        // windows are warm (first Show is cheap by now) and before the tray is
        // shown, exactly as the task book orders it. It runs alongside the
        // balloon and never blocks it; every failure is only logged.
        PlayStartupAnimation(settings);

        SessionEnding += (_, _) => _controller?.RequestExit();

        // 12. Start capture, then show the tray. Capture failure is reported and
        //     survivable: the tray and the popup still work on existing history.
        try
        {
            _capture.Start();
            Log("capture: started");
        }
        catch (Exception error)
        {
            Log("capture-start-failed:" + error.GetType().Name + ": " + error.Message);
            MessageBox.Show(
                "剪贴板监听启动失败，历史记录将不会更新：\n" + error.Message,
                "ClipSprite",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        try
        {
            _tray.Show();
            Log("tray: shown");

            // S7 (R2 B-02): the balloon and the highlight need a live icon.
            // This used to run before Show(), where the icon did not exist yet,
            // and FlashHighlight returned without touching anything.
            AnnounceStartupIfEnabled(settings);

            // Amendment 1 §3.5: with no animation on screen the highlight has
            // no landing moment, so it fires here — the startup must always be
            // visible at least once, and only once.
            if (_startupAnimation is not { IsPlaying: true })
            {
                _tray.FlashHighlight(ClipSprite.Shell.Settings.StartupAnnouncementPolicy.HighlightMs);
                Log("tray: highlight on show (no animation)");
            }
        }
        catch (Exception error)
        {
            Log("tray-failed:" + error.GetType().Name + ": " + error.Message);
            MessageBox.Show(
                "无法创建托盘图标，ClipSprite 将退出：\n" + error.Message,
                "ClipSprite",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            RequestExitAndShutdown();
            return;
        }

        _popupModel.Refresh();
        UpdateTooltip();

        // 13. Heartbeat and watchdog (task M2-4C, P0-D1/D2): the UI thread
        //     pulses every 500 ms; a background thread watches for a 5 s stall,
        //     warns once, dumps once per session and arms the tray. Failure to
        //     start the watchdog is survivable and logged: the app works, only
        //     the self-diagnosis is blind.
        StartSupervisor(settings);
        StartUiWatchdog();

        // 14. Diagnostics retention (task M2-4D §3): one cleanup pass 30 s
        //     after startup, one after each successful dump write; the tray
        //     balloon tells the user about the first dump of the day. All of
        //     it runs on a background thread; every failure is only logged.
        StartDiagnosticsCleanup();
    }

    /// <summary>Builds the retention cleanup service and its two triggers.</summary>
    private void StartDiagnosticsCleanup()
    {
        try
        {
            var layout = _layout!;
            // Task M2-4D-R2 §3 (D-2): the once-per-day marker must live in the
            // data root's diagnostics directory — without it the marker was
            // never written and every dump of the day showed a balloon.
            _diagnosticsNotifier = new DiagnosticsTrayNotifier(
                _tray!, Log, Path.Combine(layout.DataRoot, "diagnostics"));
            _diagnosticsCleanup = new DiagnosticsCleanupService(
                Path.Combine(layout.DataRoot, "diagnostics"),
                layout.LogsDirectory,
                () => DiagnosticsRetentionOptionsFromSettings(),
                Log,
                dumpWrittenHook: (dumpPath, _) => _diagnosticsNotifier!.OnDumpWritten(dumpPath));

            // Trigger 1: one pass 30 seconds after startup, on a background
            // timer so the UI thread never waits on it.
            var startupTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(30),
            };
            startupTimer.Tick += (_, _) =>
            {
                startupTimer.Stop();
                _diagnosticsCleanup?.ScheduleStartupRun();
            };
            startupTimer.Start();

            // Trigger 2: the watchdog reports every dump write; the service
            // schedules the pass and the notifier raises the balloon.
            _watchdogDumpReport = (path, ok) => _diagnosticsCleanup?.NotifyDumpWritten(path, ok);
        }
        catch (Exception cleanupError)
        {
            Log("diagnostics-cleanup: start failed " + cleanupError.GetType().Name + ": " + cleanupError.Message);
        }
    }

    /// <summary>
    /// The retention options as the current settings say (task M2-4D §4.5):
    /// read fresh on every run, so a changed setting takes effect on the next
    /// cleanup without a restart.
    /// </summary>
    private DiagnosticsRetentionOptions DiagnosticsRetentionOptionsFromSettings()
    {
        var settings = _settingsStore?.Load() ?? SettingsDefaults.Current;
        var d = settings.Diagnostics;
        return new DiagnosticsRetentionOptions(
            Enabled: d.RetentionEnabled,
            DumpMaxAgeDays: d.DumpMaxAgeDays,
            DumpMaxCount: d.DumpMaxCount,
            LogMaxAgeDays: d.LogMaxAgeDays,
            LogMaxCount: d.LogMaxCount);
    }

    /// <summary>
    /// The watchdog's dump report hook, set by
    /// <see cref="StartDiagnosticsCleanup"/>: receives (path, success).
    /// </summary>
    private Action<string, bool>? _watchdogDumpReport;

    /// <summary>
    /// Starts the out-of-process supervisor (task M2-4H, H-2) and the UI
    /// thread's heartbeat timer. The supervisor is what can survive a frozen
    /// UI, so it must be a different process; this client only writes the
    /// heartbeat and the switches. Every failure is logged and survivable - an
    /// app that refused to start because its supervisor was missing would be
    /// worse than an unsupervised one.
    /// </summary>
    private void StartSupervisor(ClipSpriteSettings settings)
    {
        try
        {
            var executablePath = Environment.ProcessPath
                ?? Path.Combine(AppContext.BaseDirectory, "ClipSprite.exe");

            _supervisor = new SupervisorClient(_layout!.DataRoot, Log);

            // A marker or request left by the previous run would make the
            // supervisor act on its first tick; clear them and write the first
            // heartbeat before it can start.
            _supervisor.Prepare();

            // --supervisor-pid is set on the process the supervisor relaunched:
            // it must not spawn a second supervisor, and the one that
            // restarted it is already watching this pid.
            var alreadySupervised = _options.SupervisorPid is not null;
            _supervisor.Start(alreadySupervised, executablePath, settings.Supervisor.AutoRestart);

            StartSupervisorHeartbeat();
        }
        catch (Exception error)
        {
            Log("supervisor: start failed " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>
    /// Pulses the supervisor heartbeat once a second from the UI thread.
    /// </summary>
    /// <remarks>
    /// Every launch pulses, the diagnostic session included: the heartbeat is
    /// the supervisor's only evidence about the UI thread, so a session that
    /// never pulses would look stalled from its second second onwards and the
    /// 20 s threshold would be measured against the wrong zero.
    /// </remarks>
    private void StartSupervisorHeartbeat()
    {
        _supervisorHeartbeatTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(SupervisorClient.HeartbeatIntervalMs),
        };
        _supervisorHeartbeatTimer.Tick += (_, _) => _supervisor?.Pulse();
        _supervisorHeartbeatTimer.Start();
        _supervisor?.Pulse();
    }

    /// <summary>Builds the heartbeat, the watchdog and their timer; logs failures.</summary>
    private void StartUiWatchdog()
    {
        try
        {
            _heartbeat = new UiHeartbeat();
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(UiHeartbeat.PulseIntervalMs),
            };
            timer.Tick += (_, _) => _heartbeat!.Pulse();
            timer.Start();

            var diagnosticsDirectory = Path.Combine(_layout!.DataRoot, "diagnostics");
            _watchdog = new UiStallWatchdog(
                _heartbeat,
                diagnosticsDirectory,
                _tray!,
                Log,
                restartOffered: count => Log("watchdog: restart escape count=" + count),
                stallReported: (path, ok) => _watchdogDumpReport?.Invoke(path, ok));
            _watchdog.Start();

            // The tray's restart item (task M2-4H, H-10) now goes through the
            // supervisor, not the deleted in-process helper: ask for a manual
            // restart, then run the normal exit sequence. The supervisor waits
            // for this pid to go and relaunches it as a manual start.
            _tray!.RestartRequested += (_, _) => Dispatcher.BeginInvoke(new Action(RequestRestartFromTray));
        }
        catch (Exception watchdogError)
        {
            Log("watchdog: start failed " + watchdogError.GetType().Name + ": " + watchdogError.Message);
        }
    }

    /// <summary>
    /// Tray 「重启 ClipSprite」 (task M2-4H, H-10): unsaved settings first, then
    /// the manual-restart request plus the normal exit sequence. Every failure
    /// is logged; the app keeps running rather than dying on a restart attempt.
    /// </summary>
    private void RequestRestartFromTray()
    {
        Log("tray: restart-requested");

        if (_settingsWindow?.TryCloseForExit(UnsavedPromptPurpose.Restart) == false)
        {
            Log("tray-restart: cancelled by unsaved-settings prompt");
            return;
        }

        if (_supervisor is not null && !_supervisor.RequestManualRestart())
        {
            Log("tray-restart: supervisor refused, falling back to a plain restart");
            _supervisor.SignalExit();
            RestartWithoutSupervisor();
            return;
        }

        if (_supervisor is null)
        {
            RestartWithoutSupervisor();
            return;
        }

        RequestExitAndShutdown();
    }

    /// <summary>
    /// The fallback when no supervisor is running (it was not shipped, or the
    /// OS refused it): start a detached copy, then exit. The copy plays the
    /// opening animation like any manual start.
    /// </summary>
    private void RestartWithoutSupervisor()
    {
        try
        {
            var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ClipSprite.exe");
            _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
            });
            Log("tray-restart: fallback relaunch started");
        }
        catch (Exception error)
        {
            Log("tray-restart: fallback failed " + error.GetType().Name + ": " + error.Message);
            return;
        }

        RequestExitAndShutdown();
    }

    /// <summary>
    /// The restart helper (task M2-4C, D2 item 4) was deleted in task M2-4H
    /// H-2: it raced the out-of-process supervisor and produced two restarts
    /// for one stall. The supervisor owns restarting now.
    /// </summary>

    /// <summary>
    /// The D3 diagnostic: assembles heartbeat + watchdog + tray around this
    /// process, blocks the UI thread for the requested duration, and writes the
    /// observed report to <paramref name="outputPath"/>.
    /// </summary>
    private int RunUiStallDiagnostic(string outputPath)
    {
        var holdMs = DiagnosticCommands.ClampUiStallMs(_options.DiagnosticArgument);
        try
        {
            var dataRoot = ResolveDiagnosticDataRoot();
            var diagnosticsDirectory = Path.Combine(dataRoot, "diagnostics");
            Directory.CreateDirectory(diagnosticsDirectory);

            // The early logger only attaches when the log directory already
            // exists (a diagnostic must not create a data layout as a side
            // effect) - but the ui-stall run IS the diagnostic session, and its
            // whole point is the log evidence. Create the directory, then
            // attach.
            Directory.CreateDirectory(Path.Combine(dataRoot, "logs"));
            TryCreateEarlyLogger(Environment.ProcessPath
                ?? Path.Combine(AppContext.BaseDirectory, "ClipSprite.exe"));

            // H-4: the ui-stall session is also the acceptance rig for capture/
            // UI decoupling, so it assembles the same capture pipeline the
            // normal start does - same store, same message thread, same service
            // and the same 60 ms debounce. Writes made while the UI thread is
            // parked must still reach the database; that is what "capture never
            // goes through the Dispatcher" means in observable terms.
            StartDiagnosticCapture(dataRoot);

            var heartbeat = new UiHeartbeat();
            var tray = new ShellNotifyIconTray(
                tooltip: "ClipSprite",
                log: Log);
            tray.Show();

            var watchdog = new UiStallWatchdog(heartbeat, diagnosticsDirectory, tray, Log);

            // H-2/H-10: the ui-stall diagnostic is the acceptance rig for the
            // supervisor, so it starts one too. With supervisor.autoRestart on
            // (the default) the supervisor kills and relaunches this process
            // inside 20 s; with it off it only writes its detection report and
            // the process survives the 60 s block.
            StartDiagnosticSupervisor(dataRoot);

            // Tray-warning evidence is read mid-stall: the UI thread cannot be
            // running code then, so a background thread samples the tray state
            // while the block is on. The sample lands after the 5 s warn (and
            // its balloon) but before the block ends and the recovery clears
            // the warning - holdMs - 2 s sits inside that window whenever the
            // clamped range (1 s - 60 s) leaves room; below 7 s the sample
            // would race the warn, so it waits until mid-recovery instead and
            // the log lines carry the evidence there.
            bool? warningDuringStall = null;
            string? balloonDuringStall = null;
            var sampleDelay = holdMs >= 7_000 ? holdMs - 2_000 : holdMs + 1_000;
            var _ = Task.Run(async () =>
            {
                await Task.Delay(sampleDelay);
                warningDuringStall = tray.IsWarning;
                balloonDuringStall = tray.WarningBalloonForDiagnostics;
            });

            var report = DiagnosticCommands.RunUiStallWithWatchdog(
                heartbeat,
                watchdog,
                holdMs,
                onStallStart: () => _diagnosticPulse?.Stop());
            watchdog.Dispose();
            var warningAfterRecovery = tray.IsWarning;
            tray.Dispose();

            // H-4: drain capture before the report is written, so the JSON's
            // session is closed and the database holds every item the stall
            // did not stop.
            StopDiagnosticCapture();

            var fullOutput = Path.GetFullPath(outputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullOutput) ?? ".");
            var json = JsonSerializer.Serialize(
                new
                {
                    report,
                    tray = DiagnosticCommands.TrayWarningEvidence(warningDuringStall ?? false, balloonDuringStall, warningAfterRecovery),
                },
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(fullOutput, json + Environment.NewLine);
            ConsoleBridge.EnsureConsole();
            Console.Out.WriteLine("diagnose: ui-stall -> " + fullOutput);
            return 0;
        }
        catch (Exception error)
        {
            Log("diagnose: ui-stall failed " + error.GetType().Name + ": " + error.Message);
            return 1;
        }
    }

    /// <summary>
    /// Builds the real capture pipeline for a <c>--diagnose ui-stall</c> run
    /// (task M2-4H, H-4).
    /// </summary>
    /// <remarks>
    /// Same pieces as the normal start - the layout, the two stores, the
    /// clipboard message thread and <see cref="ClipboardCaptureService"/> with
    /// the same 60 ms debounce - because the H-4 criterion is about that
    /// pipeline surviving a frozen UI thread, and a stand-in would prove
    /// nothing about it. The keyboard hook is deliberately not installed: the
    /// intent gate only decides whether a capture is *celebrated*, never
    /// whether it is stored (see <see cref="ClipboardCaptureService"/>'s
    /// process order), so a diagnostic run does not need to own a global hook.
    /// </remarks>
    private void StartDiagnosticCapture(string dataRoot)
    {
        _layout = RuntimePaths.EnsureCreated(dataRoot);

        _settingsStore = new JsonSettingsStore(_layout.ConfigPath) { Log = Log };
        var settings = _settingsStore.Load();

        var storageOptions = new StorageOptions();
        _writeStore = new HistoryStore(_layout.DatabasePath, storageOptions);
        _readStore = new HistoryStore(_layout.DatabasePath, storageOptions);

        StartMessageThread();

        _capture = new ClipboardCaptureService(
            _messageWindow!,
            new ClipboardReaderAdapter(isPrivacyProtectionEnabled: () => _controller?.Settings.Capture.PrivacyProtectionEnabled ?? settings.Capture.PrivacyProtectionEnabled),
            new ClipboardWriterAdapter(),
            _writeStore,
            new CaptureOptions(
                TimeSpan.FromMilliseconds(60),
                settings.History.RetentionCount,
                DiskQuotaBytes: settings.History.DiskQuotaMb * 1024L * 1024L,
                MaxItemBytes: settings.History.MaxItemMb * 1024L * 1024L),
            blobStore: new BlobStore(_layout.BlobsDirectory),
            dataRoot: _layout.DataRoot,
            timeProvider: null,
            onEvent: OnCaptureEvent,
            log: Log,
            intentObserver: ObserveCopyIntent,
            intentMode: CopyIntentMode.Strict,
            ownerProbe: OwnerTraceEnabled() ? new ClipboardOwnerProbe() : null);

        _capture.Start();
        Log("capture: started");
    }

    /// <summary>
    /// Stops the diagnostic capture pipeline and waits for it to finish the
    /// item it is holding, so the database is complete when the evidence is
    /// read. Waits by polling the idle task's state: the C3 gate forbids
    /// parking the UI thread on a blocking wait primitive anywhere in App.
    /// </summary>
    private void StopDiagnosticCapture()
    {
        var capture = _capture;
        if (capture is null)
        {
            return;
        }

        try
        {
            capture.Stop();
            var idle = capture.WaitForIdleAsync(TimeSpan.FromSeconds(10));
            SpinWait.SpinUntil(() => idle.IsCompleted, TimeSpan.FromSeconds(10));
        }
        catch (Exception error)
        {
            Log("diagnose: capture drain failed " + error.GetType().Name);
        }

        // Closing the stores folds the WAL back into the database file, so the
        // evidence copy is one self-contained .db instead of a .db plus a .wal
        // the reader would have to replay.
        try
        {
            _capture?.Dispose();
            _capture = null;
        }
        catch (Exception error)
        {
            Log("diagnose: capture dispose failed " + error.GetType().Name);
        }

        try
        {
            _writeStore?.Dispose();
            _writeStore = null;
            _readStore?.Dispose();
            _readStore = null;
        }
        catch (Exception error)
        {
            Log("diagnose: store close failed " + error.GetType().Name);
        }
    }

    /// <summary>
    /// Starts a supervisor around a <c>--diagnose ui-stall</c> run (task
    /// M2-4H, H-2/H-10). The run blocks the UI thread on purpose, so the
    /// heartbeat stops on its own; the supervisor is what turns that into a
    /// restart. The auto-restart switch comes from the same settings file the
    /// normal start reads, so the two agree on what "on" means.
    /// </summary>
    private void StartDiagnosticSupervisor(string dataRoot)
    {
        try
        {
            var executablePath = Environment.ProcessPath
                ?? Path.Combine(AppContext.BaseDirectory, "ClipSprite.exe");
            var settings = new JsonSettingsStore(Path.Combine(dataRoot, "config.json")).Load();

            _supervisor = new SupervisorClient(dataRoot, Log);
            _supervisor.Prepare();
            _supervisor.Start(_options.SupervisorPid is not null, executablePath, settings.Supervisor.AutoRestart);

            // The diagnostic session never runs a Dispatcher loop (it parks the
            // main thread on purpose), so a DispatcherTimer would not tick and
            // the heartbeat would look stale from the first second. A timer
            // keeps the file advancing until the deliberate block starts, then
            // stops: from the supervisor's side that is exactly what a real
            // UI-thread stall looks like.
            _diagnosticPulse = new SupervisorPulseTimer(_supervisor);
            _diagnosticPulse.Start();
        }
        catch (Exception error)
        {
            Log("supervisor: diagnostic start failed " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>
    /// The data root for diagnostics: the same resolution the normal start-up
    /// uses (pointer file next to the executable, or the environment override).
    /// </summary>
    private string ResolveDiagnosticDataRoot()
    {
        var executablePath = Environment.ProcessPath
            ?? Path.Combine(AppContext.BaseDirectory, "ClipSprite.exe");
        var executableDirectory = Path.GetDirectoryName(executablePath)
            ?? AppContext.BaseDirectory;
        var pointerFile = new PortablePointerFile(Path.Combine(executableDirectory, PointerFileName));
        var resolution = BootstrapResolver.Resolve(
            Environment.GetEnvironmentVariable(BootstrapResolver.EnvironmentVariable),
            pointerFile.ReadText());
        return resolution.DataRoot ?? string.Empty;
    }

    /// <summary>Default pointer file name, kept next to the executable.</summary>
    private const string PointerFileName = BootstrapResolver.PointerFileName;

    /// <summary>
    /// Pulses the supervisor heartbeat every second from a timer callback,
    /// until <see cref="Stop"/> is called.
    /// </summary>
    /// <remarks>
    /// Only the diagnostic session uses this: a normal launch pulses from the
    /// UI thread (a DispatcherTimer), which is what lets the supervisor see a
    /// frozen UI thread. The diagnostic has no Dispatcher loop to freeze, so it
    /// stops this timer at the same moment it parks the main thread.
    /// </remarks>
    private sealed class SupervisorPulseTimer
    {
        private readonly SupervisorClient _client;
        private Timer? _timer;

        public SupervisorPulseTimer(SupervisorClient client) => _client = client;

        /// <summary>Starts pulsing now and then every heartbeat interval.</summary>
        /// <remarks>
        /// A timer rather than a loop: the pulse must not block anything, and
        /// the C3 gate forbids blocking waits in this assembly outright. The
        /// worst case is one heartbeat landing just after <see cref="Stop"/>,
        /// which only moves the supervisor's 20 s window later, never earlier.
        /// </remarks>
        public void Start()
        {
            _timer = new Timer(
                _ =>
                {
                    try
                    {
                        _client.Pulse();
                    }
                    catch (Exception)
                    {
                        // The client never throws; a transient failure must not
                        // take the timer callback down.
                    }
                },
                state: null,
                dueTime: 0,
                period: SupervisorClient.HeartbeatIntervalMs);
        }

        /// <summary>Stops pulsing: from here the file only ages.</summary>
        public void Stop()
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>
    /// Gives the secondary-instance branch somewhere to log.
    /// </summary>
    /// <remarks>
    /// At that point no layout has been created, and creating one would be a
    /// side effect a process that is about to exit must not have - so this only
    /// appends when a data root already resolves and its log folder exists.
    /// </remarks>
    private void TryCreateEarlyLogger(string executablePath)
    {
        if (_logger is not null)
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(executablePath) ?? AppContext.BaseDirectory;
            var pointer = new PortablePointerFile(Path.Combine(directory, PointerFileName));
            var resolution = BootstrapResolver.Resolve(
                Environment.GetEnvironmentVariable(BootstrapResolver.EnvironmentVariable),
                pointer.ReadText());

            if (string.IsNullOrEmpty(resolution.DataRoot))
            {
                return;
            }

            var logs = Path.Combine(resolution.DataRoot, "logs");
            if (Directory.Exists(logs))
            {
                _logger = new FileLogger(logs);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // No log is better than a failed second instance.
        }
    }

    /// <summary>
    /// Leaves before the shell exists (first run cancelled, autostart with no
    /// root, secondary instance). Exit code 0: none of these is a failure.
    /// </summary>
    private static void CopyDirectoryContents(string sourceDir, string targetDir, string skipFileName)
    {
        var fullTarget = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fullSource = Path.GetFullPath(sourceDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        Directory.CreateDirectory(fullTarget);

        foreach (var file in Directory.EnumerateFiles(fullSource))
        {
            var name = Path.GetFileName(file);
            if (string.Equals(name, skipFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            File.Copy(file, Path.Combine(fullTarget, name), overwrite: true);
        }

        foreach (var dir in Directory.EnumerateDirectories(fullSource))
        {
            var fullChild = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var name = Path.GetFileName(fullChild);
            if (string.Equals(name, "data", StringComparison.OrdinalIgnoreCase)
                || string.Equals(fullChild, fullTarget, StringComparison.OrdinalIgnoreCase)
                || fullTarget.StartsWith(fullChild + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            CopyDirectoryContents(fullChild, Path.Combine(fullTarget, name), skipFileName);
        }
    }

    private void QuitBeforeShellExists()
    {
        _shutdownStarted = true;
        _messageWindow?.RequestStop();
        _feedback?.Dispose();
        _instance?.Dispose();
        _instance = null;
        Log("exit: quit before shell start");
        _logger?.Dispose();
        Shutdown(0);
    }

    /// <summary>
    /// Installs the keyboard hook that supplies the intent gate's only strong
    /// evidence. A refusal is logged and survived: capture keeps working and
    /// every change is then intentless, so history fills and nothing is
    /// celebrated.
    /// </summary>
    private void InstallIntentHook()
    {
        var hook = new ClipSprite.Platform.Windows.Input.KeyboardHook();
        var forcedFailure = HookFailureForced();
        try
        {
            if (hook.TryInstall(forceFailure: forcedFailure))
            {
                _keyHook = hook;
                Log("intent: hook-installed");
                return;
            }

            Log("intent: hook-unavailable error="
                + hook.InstallError.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + (forcedFailure ? " forced=1" : string.Empty));
        }
        catch (Exception error)
        {
            Log("intent: hook-failed " + error.GetType().Name);
        }

        // Not installed: dispose so the instance cannot leak a handle.
        hook.Dispose();
    }

    /// <summary>
    /// Installs the mouse-click hook, the evidence for copies made with the
    /// mouse. Best effort: a refusal is logged and the chord path keeps working.
    /// </summary>
    private void InstallMouseIntentHook()
    {
        var hook = new ClipSprite.Platform.Windows.Input.MouseClickHook();
        try
        {
            if (hook.TryInstall())
            {
                _mouseHook = hook;
                Log("intent: mouse-hook-installed");
                return;
            }

            Log("intent: mouse-hook-unavailable error="
                + hook.InstallError.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception error)
        {
            Log("intent: mouse-hook-failed " + error.GetType().Name);
        }

        hook.Dispose();
    }

    /// <summary>
    /// One sample of the intent evidence, taken on the message thread the
    /// instant the clipboard changes. Stays allocation-free apart from the
    /// observation struct: it runs inside the listener's callback budget.
    /// </summary>
    private CopyIntentObservation ObserveCopyIntent(int ownerProcessId)
    {
        var hook = _keyHook;
        return new CopyIntentObservation(
            Environment.TickCount64,
            hook?.LastRealCtrlCTickMs ?? 0,
            hook?.LastRealCtrlXTickMs ?? 0,
            hook?.IsInstalled ?? false,
            ClipboardOwnerProbe.ForegroundOwns(ownerProcessId),
            _mouseHook?.LastCleanClickTickMs ?? 0,
            hook?.LastRealPasteTickMs ?? 0);
    }

    /// <summary>
    /// Off by default. When on, every clipboard notification writes an owner
    /// line (process, window class, formats, sequence, intent); it opens the
    /// clipboard, so it is a diagnostic switch rather than a shipped behaviour.
    /// </summary>
    private static bool OwnerTraceEnabled()
        => string.Equals(
            Environment.GetEnvironmentVariable("CLIPSPRITE_OWNER_TRACE"),
            "1",
            StringComparison.Ordinal);

    /// <summary>
    /// Diagnostic switch: forces the keyboard hook installation to fail so the
    /// "hook unavailable" row of the intent-gate matrix can be observed on a
    /// real run instead of only in a unit test. Off unless
    /// <c>CLIPSPRITE_FORCE_HOOK_FAILURE=1</c>, and it never changes what the
    /// gate decides - Strict stays "no intent" either way.
    /// </summary>
    private static bool HookFailureForced()
        => string.Equals(
            Environment.GetEnvironmentVariable("CLIPSPRITE_FORCE_HOOK_FAILURE"),
            "1",
            StringComparison.Ordinal);

    private void StartMessageThread()
    {
        using var ready = new ManualResetEventSlim(false);
        Exception? failure = null;

        _messageThread = new Thread(() =>
        {
            try
            {
                _messageWindow = new ClipboardMessageWindow("ClipSprite Clipboard");
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                ready.Set();
            }

            if (failure is null)
            {
                _messageWindow!.RunMessageLoop();
            }
        })
        {
            IsBackground = true,
            Name = "ClipSprite clipboard",
        };
        _messageThread.SetApartmentState(ApartmentState.STA);
        _messageThread.Start();

        // Startup handshake, bounded at 5 s. SpinUntil instead of Wait(): the
        // C3 gate (task M2-4C) forbids parking a thread inside a blocking wait
        // primitive anywhere in App/Shell, and a poll on the event's state is
        // the same handshake without the blocking call.
        if (!SpinWait.SpinUntil(() => ready.IsSet, TimeSpan.FromSeconds(5)))
        {
            throw new InvalidOperationException("message-window-timeout");
        }

        if (failure is not null || _messageWindow is null)
        {
            throw new InvalidOperationException("message-window-failed", failure);
        }
    }

    private void OnCaptureEvent(CaptureEvent captureEvent)
    {
        long observedAtTickMs = Environment.TickCount64;

        // Arrives on the message-window thread: everything UI-bound is
        // marshalled, never touched from here.
        Log(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"capture: {captureEvent.Disposition} id={captureEvent.ItemId} reason={captureEvent.Reason} ms={captureEvent.ElapsedMilliseconds:F1} intent={captureEvent.IntentReason ?? "none"}"));

        // The feedback layer decides for itself whether this event deserves a
        // window; it needs the ineligible ones too, because "paused", "self
        // write" and "privacy refused" all have to end a running animation.
        var feedback = _feedback;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (feedback is not null)
            {
                var plan = feedback.Handle(captureEvent, observedAtTickMs);
                Log(plan.ShowWindow
                    ? $"feedback: show halo={plan.ShowHalo} sprite={plan.ShowSprite} window={feedback.WindowCreatedCount}"
                    : "feedback: silent");
            }

            if (_popup is { IsPopupOpen: true })
            {
                _popupModel?.Refresh();
            }
        }));
    }

    private async Task<bool> CopyTextAsync(string text)
    {
        var capture = _capture;
        if (capture is null)
        {
            return false;
        }

        // P1-1 (task M2-4C): genuinely awaited now. The old body blocked the UI
        // thread on this clipboard write with GetAwaiter().GetResult() - the one
        // managed sync-over-async the M2-4C dump could not explain, and the
        // pattern the C3 gate now forbids in App/Shell source.
        var result = await capture.CopyTextAsync(text).ConfigureAwait(true);
        Log("popup-copy: success=" + result.Success + " sequence=" + result.SequenceAfter);
        return result.Success;
    }

    /// <summary>Writes one history row back to the clipboard, dispatching on its kind.</summary>
    /// <remarks>
    /// An image is re-published from its stored PNG, and a file list from its
    /// stored paths; neither can be reconstructed from the text column. The
    /// capture service's self-write guard covers all three kinds, so this copy
    /// does not create a new history row.
    /// </remarks>
    private async Task<bool> CopyItemAsync(long id)
    {
        var capture = _capture;
        var layout = _layout;
        var store = _readStore;
        if (capture is null || layout is null || store is null)
        {
            return false;
        }

        var item = store.GetById(id);
        if (item is null)
        {
            Log("popup-copy: item-missing id=" + id);
            return false;
        }

        byte[]? png = null;
        IReadOnlyList<string>? paths = null;

        switch (item.Kind)
        {
            case ClipItemKind.Image:
                if (string.IsNullOrEmpty(item.BlobPath))
                {
                    Log("popup-copy: image-without-blob id=" + id);
                    return false;
                }

                try
                {
                    png = File.ReadAllBytes(Path.Combine(layout.DataRoot, item.BlobPath));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Log("popup-copy: blob-unreadable " + error.GetType().Name);
                    return false;
                }

                break;

            case ClipItemKind.FileList:
                paths = FileListPayload.TryParse(item.Content);
                if (paths.Count == 0)
                {
                    Log("popup-copy: filelist-empty id=" + id);
                    return false;
                }

                break;
        }

        var (result, attempts) = await capture
            .CopyItemAsync(item.Kind, item.Content, png, paths)
            .ConfigureAwait(true);

        Log("popup-copy: kind=" + item.Kind + " success=" + result.Success
            + " attempts=" + attempts + " sequence=" + result.SequenceAfter);
        return result.Success;
    }

    private void ShowHistory()
    {
        if (_popup is null)
        {
            Log("popup: show skipped, no popup yet");
            return;
        }

        _popup.NoteTrayClick();
        _popup.ShowForTray();
        Log("popup: shown from activation");
    }

    private void ToggleHistory()
    {
        if (_popup is null)
        {
            return;
        }

        if (_popup.IsPopupOpen)
        {
            _popup.Hide();
            return;
        }

        ShowHistory();
    }

    private void ShowSettings()
    {
        if (_controller is null)
        {
            Log("settings: skipped (controller not ready)");
            return;
        }

        // A failure here must not take the tray down with it: the tray is the
        // only route back to this window, so the app stays up and the reason
        // is written to the log instead.
        try
        {
        if (_settingsWindow is null)
        {
            Log("settings: creating window");
            _settingsWindow = new MainWindow();
            _settingsWindow.Bind(
                _controller.Settings,
                dataRoot: _layout?.DataRoot ?? string.Empty,
                save: SaveSettings,
                requestClose: OnUserCloseRequested,
                importSprite: ImportSprite,
                deleteSprite: DeleteSprite,
                clearHistory: ClearHistory,
                historyPanel: _popupModel);
        }

        _settingsWindow.RefreshFrom(_controller.Settings);
        _settingsWindow.Show();
        _settingsWindow.Activate();
        Log(FormattableString.Invariant(
            $"settings: window shown visibility={_settingsWindow.Visibility} state={_settingsWindow.WindowState} isVisible={_settingsWindow.IsVisible}"));
        }
        catch (Exception ex)
        {
            Log("settings: failed " + ex);
            _settingsWindow = null;
        }
    }

    /// <summary>
    /// Copies a user-chosen image into the sprite library. Failures come back as
    /// an <see cref="ImportResult"/> rather than an exception so the settings
    /// window can say what was wrong with the file.
    /// </summary>
    private ImportResult ImportSprite(string sourceFilePath)
    {
        if (string.IsNullOrEmpty(_layout?.DataRoot))
        {
            return ImportResult.Rejected("source-missing:" + sourceFilePath);
        }

        var result = _spriteStore.Import(sourceFilePath, _layout.DataRoot);
        Log("sprite-import: " + (result.IsAccepted ? "accepted " + result.Sprite?.Id : "rejected " + result.Reason));
        return result;
    }

    /// <summary>
    /// Persists an explicit save. Returns null on success, or a short reason
    /// the bottom bar can show while keeping the draft intact.
    /// </summary>
    private string? SaveSettings(ClipSpriteSettings updated)
    {
        if (_controller is null)
        {
            return "程序尚未准备好";
        }

        // F-12: the Run key is what this switch means, so it is written before
        // the file. A refused write (group policy, antivirus) comes back as a
        // Chinese reason and the switch is put back where the registry really
        // is, instead of being saved as a setting that does nothing.
        var startup = StartupSettingSync.Apply(_startup, updated.App.RunAtStartup);
        if (!startup.Succeeded)
        {
            Log("startup-write-failed: " + startup.Error);
            _settingsWindow?.ShowStartupState(startup.Applied);
            return startup.Error;
        }

        // Read back rather than trusting the request: the stored value mirrors
        // the registry, never the click.
        updated = updated with
        {
            App = updated.App with { RunAtStartup = startup.Applied },
        };

        try
        {
            // Write first, so a read-only or full data root is reported to the
            // user instead of being swallowed by the controller's own save.
            _settingsStore?.Save(updated);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log("settings-save-failed: " + error.GetType().Name + ": " + error.Message);
            return error.Message;
        }

        _controller.UpdateSettings(updated);
        _popupModel?.UpdateSettings(updated.History);

        // H-8: the popup shares the panel's detail font with the settings page;
        // the popup itself has no control for it.
        if (_popup is not null)
        {
            _popup.DetailFontSize = updated.History.DetailFontSize;
        }

        // H-10: the switch takes effect on the next detection cycle, without a
        // restart - the supervisor rereads this file every poll.
        _supervisor?.PublishAutoRestart(updated.Supervisor.AutoRestart);

        _writeStore?.TrimTo(updated.History.RetentionCount);

        // Copy-intent selector removed: a copy needs real evidence - a chord, or
        // a plain click in the process that wrote the clipboard.
        _capture?.SetIntentMode(CopyIntentMode.Strict);

        // S3: re-register the hot key immediately after save. A conflict keeps
        // the previously registered combination live (the registry only
        // advances _current on success) and surfaces the error to the status bar.
        if (!ApplyHotKey(updated.App.HotKey, out var hotKeyError))
        {
            Log("hotkey: re-register failed: " + hotKeyError);
            return hotKeyError;
        }

        // Amendment 1 §3.4: a new accent means a new highlight icon. The path
        // is swapped here; the tray thread loads it on the next flash and
        // destroys the handle it took last time, so nothing leaks.
        var accent = ClipSprite.Shell.Settings.AccentPalette.ParseOrDefault(updated.App.AccentColor);
        if (accent != _startupAccent)
        {
            _startupAccent = accent;
            ShellNotifyIconTray.HighlightIconPath = BrandIconInstaller.EnsureHighlight(_layout!.DataRoot, accent, Log);
            _tray?.SetHighlightIconPath(ShellNotifyIconTray.HighlightIconPath);
            Log(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"accent: #{accent & 0xFFFFFF:X6} highlight={ShellNotifyIconTray.HighlightIconPath ?? "none"}"));
        }

        Log("settings: saved");
        return null;
    }

    /// <summary>
    /// S3: parse + register a hot-key combination. Keeps the old registration
    /// on failure. Empty text disables the hot key.
    /// </summary>
    private bool ApplyHotKey(string? text, out string error)
    {
        error = string.Empty;
        if (_hotKeys is null)
        {
            return true; // diagnostics / not-yet-ready: nothing to register
        }

        var (ok, spec, reason) = ClipSprite.Shell.Settings.HotKeyText.Parse(text);
        if (!ok)
        {
            error = reason;
            return false;
        }

        return _hotKeys.TryRegister(spec, out error);
    }

    private SpriteDeleteResult DeleteSprite(string id, string? selectedId)
    {
        if (_layout is null)
        {
            return new SpriteDeleteResult(false, "not-found", false);
        }

        var result = CustomSpriteStore.Delete(_layout.DataRoot, id, selectedId);
        Log("sprite-delete: " + (result.Deleted
            ? "deleted " + id + " selected=" + result.WasSelected
            : "refused " + result.Reason));
        return result;
    }

    private void ClearHistory()
    {
        try
        {
            _writeStore?.Clear();
            _popupModel?.Refresh();
            Log("history: cleared from settings");
        }
        catch (Exception error)
        {
            Log("history-clear-failed: " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>
    /// Tray 退出 goes through the settings window first, so a draft is not
    /// lost by exiting. The window reports false when the user cancels or a
    /// save fails, and the exit is aborted.
    /// </summary>
    private void RequestExitFromTray()
    {
        // Recorded before the prompt, not after: on 2026-11-26 the app looked
        // wedged for ten minutes because the prompt that was holding the exit
        // left no trace in the log at all (task M2-4K-R2).
        if (_settingsWindow?.HasUnsavedChanges == true)
        {
            Log("tray-exit: prompting for unsaved settings");
        }

        if (_settingsWindow?.TryCloseForExit() == false)
        {
            Log("tray-exit: cancelled by unsaved-settings prompt");
            return;
        }

        RequestExitAndShutdown();
    }

    private void SetPaused(bool paused)
    {
        var capture = _capture;
        if (capture is null || _controller is null)
        {
            return;
        }

        if (paused)
        {
            capture.Pause();
        }
        else
        {
            capture.Resume();
        }

        var updated = _controller.Settings with
        {
            Capture = _controller.Settings.Capture with { Paused = paused },
        };
        _controller.UpdateSettings(updated);
        _settingsWindow?.RefreshFrom(updated);
        _popupModel?.RefreshPaused();
        UpdateTooltip();
        Log("capture: paused=" + paused);
    }

    private void SetStartup(bool enabled)
    {
        if (_controller is null || _startup is null)
        {
            return;
        }

        try
        {
            _startup.SetEnabled(enabled);
        }
        catch (Exception error)
        {
            Log("startup-toggle-failed:" + error.GetType().Name + ": " + error.Message);
            NotifyStartupWriteFailed(error);
            return;
        }

        // F-12: the settings mirror what the registry actually holds, not what
        // the click asked for, so a silently-dropped write cannot show as on.
        var applied = SafeIsStartupEnabled(enabled);
        var updated = _controller.Settings with
        {
            App = _controller.Settings.App with { RunAtStartup = applied },
        };
        _controller.UpdateSettings(updated);
        _settingsWindow?.RefreshFrom(updated);
    }

    private void OnUserCloseRequested()
    {
        var controller = _controller;
        if (controller is null)
        {
            _popup?.Hide();
            return;
        }

        var action = controller.OnWindowClosing(isSystemSessionEnding: false);
        Log("window-closing: action=" + action + " behavior=" + controller.Settings.App.CloseBehavior);

        if (action == CloseAction.Hide)
        {
            _popup?.Hide();
            _settingsWindow?.Hide();
        }
        else
        {
            RequestExitAndShutdown();
        }
    }

    private void UpdateTooltip()
    {
        var paused = _capture?.IsPaused ?? false;
        _tray?.SetTooltip(paused ? "ClipSprite（已暂停捕获）" : "ClipSprite");
    }

    private void RequestExitAndShutdown()
    {
        if (_controller is null)
        {
            EmergencyShutdown();
            return;
        }

        _controller.RequestExit();
    }

    private void EmergencyShutdown()
    {
        if (_shutdownStarted)
        {
            return;
        }

        _shutdownStarted = true;

        // S1: take down any feedback overlay before the process leaves, so no
        // topmost window can survive an abnormal exit and cover the taskbar.
        try
        {
            _feedback?.Dispose();
        }
        catch (Exception)
        {
            // Shutting down; nothing useful to report.
        }

        try
        {
            _messageWindow?.RequestStop();
            _messageThread?.Join(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // Shutting down; nothing useful to report.
        }

        _logger?.Dispose();
        Shutdown(1);
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        _shutdownStarted = true;

        // H-2: the supervisor must learn that this was a normal exit, or it
        // would read the vanishing heartbeat as a stall and restart us. The
        // marker is written before anything else is torn down, so a slow
        // shutdown cannot outlive the supervisor's 20 s threshold.
        try
        {
            _supervisorHeartbeatTimer?.Stop();
            _supervisor?.SignalExit();
        }
        catch (Exception error)
        {
            Log("supervisor: exit signal failed " + error.GetType().Name + ": " + error.Message);
        }

        // S1: hide/dispose the feedback overlay on every exit path.
        try
        {
            _feedback?.Dispose();
        }
        catch (Exception)
        {
            // Process teardown; nothing to recover.
        }

        // S8 (R2 B-01): stop the start-up animation before anything waits.
        try
        {
            _startupAnimation?.Dispose();
            _startupAnimation = null;
        }
        catch (Exception)
        {
            // Process teardown; nothing to recover.
        }

        try
        {
            _controller?.RequestExit();
        }
        catch (Exception error)
        {
            Log("exit-request-failed:" + error.GetType().Name + ": " + error.Message);
        }

        try
        {
            _messageWindow?.RequestStop();
            _messageThread?.Join(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // The process is going away; a join failure is not actionable.
        }

        try
        {
            // The hook outlives capture, so it is released here rather than in
            // the capture shutdown sequence.
            _keyHook?.Uninstall();
            _keyHook?.Dispose();
            _keyHook = null;
            _mouseHook?.Uninstall();
            _mouseHook?.Dispose();
            _mouseHook = null;
        }
        catch (Exception)
        {
            // Process teardown; nothing to recover.
        }

        Log("exit: process exiting with code " + e.ApplicationExitCode);
        _logger?.Dispose();
        base.OnExit(e);
    }

    private bool _startupAnnounced;

    /// <summary>
    /// S7: one-time start-up balloon + brief tray highlight. Never in a
    /// diagnostic run, never twice per process, never when disabled.
    /// </summary>
    private void AnnounceStartupIfEnabled(ClipSpriteSettings settings)
    {
        if (!ClipSprite.Shell.Settings.StartupAnnouncementPolicy.ShouldAnnounce(
                settings.App.StartupAnnouncement,
                isDiagnostic: false,
                _startupAnnounced))
        {
            return;
        }

        _startupAnnounced = true;
        try
        {
            _tray?.ShowInfoBalloon(
                ClipSprite.Shell.Settings.StartupAnnouncementPolicy.Title,
                ClipSprite.Shell.Settings.StartupAnnouncementPolicy.Body);
            // Amendment 1 §3.5: the highlight no longer fires here — it is
            // timed to the logo landing. If no animation is running (skipped,
            // failed, or disabled) the caller flashes once instead.
            Log("startup: announced");
        }
        catch (Exception error)
        {
            Log("startup: announce-failed " + error.GetType().Name);
        }
    }

    /// <summary>
    /// S8 (R2 B-01): plays the start-up particle animation on the primary
    /// monitor unless it is a diagnostic run, the environment variable is set,
    /// or the user turned the start-up announcement off. Never throws.
    /// </summary>
    private void PlayStartupAnimation(ClipSpriteSettings settings)
    {
        try
        {
            // H-3: one decision table, no heuristics. Only a manual start plays;
            // a supervisor restart, an autostart, a diagnostic run and the
            // user's own switch all skip, each with its own reason token.
            var decision = ClipSprite.Shell.Settings.StartupAnimationPolicy.Decide(
                restartedBySupervisor: _options.RestartedBySupervisor,
                autostart: _options.Autostart,
                userDisabled: !settings.App.StartupAnnouncement,
                isDiagnostic: !string.IsNullOrEmpty(_options.Diagnostic));

            Log(ClipSprite.Shell.Settings.StartupAnimationPolicy.Describe(decision));

            // The environment variable stays the scripted-run escape hatch: it
            // can only skip, never add a play, so an automated screenshot run
            // never has the animation in the way. It is logged on its own line
            // so the decision's reason token stays one of the five.
            if (string.Equals(
                    Environment.GetEnvironmentVariable(Feedback.StartupAnimationPlayer.DisableEnvironmentVariable),
                    "1",
                    StringComparison.Ordinal))
            {
                Log("startup-animation: skip reason=env:" + Feedback.StartupAnimationPlayer.DisableEnvironmentVariable);
                return;
            }

            if (!decision.Play)
            {
                return;
            }

            if (!Feedback.StartupAnimationPlayer.TryResolveBounds(out var bounds, out var monitor))
            {
                Log("startup-animation: no-monitor");
                return;
            }

            // Amendment 1 §1: the accent comes from settings, and only from
            // settings. The tray highlight is timed to the logo landing (§3.5),
            // not to process start.
            var accent = ClipSprite.Shell.Settings.AccentPalette.ParseOrDefault(settings.App.AccentColor);
            _startupAccent = accent;
            _startupAnimation = new Feedback.StartupAnimationPlayer(Log);
            var trayTargetProvider = new Func<ClipSprite.Platform.Windows.Overlay.PhysicalRect?>(() =>
                _tray is not null && _tray.TryGetIconRect(out var rect) ? rect : null);
            if (_startupAnimation.Play(
                    StartupAnimationPlan.Particles with { AccentArgb = accent },
                    bounds,
                    accent,
                    trayTarget: null,
                    onLogoLanded: () => _tray?.FlashHighlight(ClipSprite.Shell.Settings.StartupAnnouncementPolicy.HighlightMs),
                    trayTargetProvider: trayTargetProvider))
            {
                Log(string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"startup-animation: start bounds={bounds.Left},{bounds.Top} {bounds.Width}x{bounds.Height} monitor={monitor.DeviceName} dpi={monitor.Dpi} accent=#{accent & 0xFFFFFF:X6}"));
            }
            else
            {
                _startupAnimation.Dispose();
                _startupAnimation = null;
            }
        }
        catch (Exception error)
        {
            Log("startup-animation: failed " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>
    /// S9 (R2 B-05): runs <c>--merge-data-root</c> and ends the process with
    /// its exit code. The output root is the repository's
    /// <c>artifacts\tmp\task-m2-4f-r2</c>, found by walking up from the
    /// executable; a published folder without a repository falls back to a
    /// directory next to the executable, so the command still works there.
    /// </summary>
    private static void RunMergeDataRootCommand(string[] arguments)
    {
        ConsoleBridge.EnsureConsole();
        var values = ClipSprite.Shell.App.MergeDataRootCommand.ReadArguments(arguments) ?? [];
        var outputRoot = ResolveMergeOutputRoot();
        var code = ClipSprite.Shell.App.MergeDataRootCommand.Run(
            values,
            new ClipSprite.Shell.App.MergeCommandOptions(outputRoot, Log: line => Console.Error.WriteLine(line)),
            out var reportPath,
            out var error);

        if (code != 0)
        {
            Console.Error.WriteLine("merge-data-root: " + (error ?? "failed"));
            if (code >= 3 && string.IsNullOrWhiteSpace(values.FirstOrDefault()))
            {
                Console.Error.WriteLine(ClipSprite.Shell.App.MergeDataRootCommand.Usage);
            }
        }
        else
        {
            Console.Out.WriteLine("merge-data-root: ok -> " + reportPath);
        }

        Console.Out.Flush();
        Console.Error.Flush();
        Environment.Exit(code);
    }

    /// <summary>The repository's task tmp directory, or a folder beside the exe.</summary>
    private static string ResolveMergeOutputRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 8 && directory is not null; depth++)
        {
            if (File.Exists(Path.Combine(directory.FullName, "eng", "dev-shell.ps1")))
            {
                return Path.Combine(directory.FullName, "artifacts", "tmp", "task-m2-4f-r2");
            }

            directory = directory.Parent;
        }

        return Path.Combine(AppContext.BaseDirectory, "artifacts", "tmp", "task-m2-4f-r2");
    }

    private void Log(string message)
    {
        _logger?.Write(message);
        System.Diagnostics.Debug.WriteLine("clipspritesh: " + message);
    }

    /// <summary>Reads the switch back after a write, keeping the asked state on a read error.</summary>
    private bool SafeIsStartupEnabled(bool fallback)
    {
        try
        {
            return _startup?.IsEnabled() ?? fallback;
        }
        catch (Exception error)
        {
            Log("startup-read-back-failed:" + error.GetType().Name + ": " + error.Message);
            return fallback;
        }
    }

    private void NotifyStartupWriteFailed(Exception error)
        => MessageBox.Show(
            "开机启动写入失败，开关已保持关闭。\n" +
            "原因：" + error.GetType().Name + ": " + error.Message,
            "ClipSprite",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);

    /// <summary>Adapts the capture service to the controller's exit contract.</summary>
    private sealed class CaptureShutdownAdapter : ICaptureShutdown
    {
        private readonly ClipboardCaptureService _capture;

        public CaptureShutdownAdapter(ClipboardCaptureService capture) => _capture = capture;

        public void Stop() => _capture.Stop();

        public Task WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
            => _capture.WaitForIdleAsync(timeout, cancellationToken);
    }

    /// <summary>Disposes the write store first, then the read store.</summary>
    private sealed class StorePair : IDisposable
    {
        private readonly HistoryStore _write;
        private readonly HistoryStore _read;

        public StorePair(HistoryStore write, HistoryStore read)
        {
            _write = write;
            _read = read;
        }

        public void Dispose()
        {
            try
            {
                _write.Dispose();
            }
            finally
            {
                _read.Dispose();
            }
        }
    }
}
