using System.IO;
using System.Windows;
using System.Windows.Threading;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Core.Persistence;
using AutoClicker.Core.Services;
using AutoClicker.Input;

namespace AutoClicker.App;

public partial class App : Application
{
    private const string MutexName = "Keyline.SingleInstance";
    private const string RestoreEventName = "Keyline.SingleInstance.Restore";

    private Mutex? _mutex;
    private EventWaitHandle? _restoreEvent;
    private Thread? _listenerThread;
    private volatile bool _shuttingDown;
    private bool _ownsMutex;

    private MainViewModel? _viewModel;
    private TrayService? _tray;
    private MainWindow? _window;
    private MiniHudWindow? _hud;

    /// <summary>The engine used by hotkey capture boxes to suspend global hotkeys.</summary>
    public static IAutomationEngine? HotkeyEngine { get; private set; }

    private static readonly object DiagnosticLogGate = new();
    private static readonly TimeSpan DiagnosticLogRetention = TimeSpan.FromDays(7);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        TryPruneDiagnosticLog();
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        if (!TryAcquireSingleInstance())
        {
            Shutdown(0);
            return;
        }

        var store = TryCreateStoreAndLoad(out var settings, out var profiles, out var persistenceEnabled, out var startupProblem);

        IAutomationEngine engine;
        try
        {
            engine = new AutomationEngine();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Keyline couldn't start the input engine.\n\n" + ex.Message,
                "Keyline",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        HotkeyEngine = engine;

        try
        {
            ThemeService.Initialize(settings.Theme, settings.AccentColorOverride);
        }
        catch
        {
            // Theme application is best-effort; the app remains usable with default resources.
        }

        _viewModel = new MainViewModel(engine, store, settings, profiles, persistenceEnabled, startupProblem);
        _tray = new TrayService();

        _tray.ShowRequested += () => Dispatcher.BeginInvoke(new Action(() => _window?.RestoreFromTray()));
        _tray.ToggleClickerRequested += () => Dispatcher.BeginInvoke(new Action(() => _viewModel?.TrayToggleClicker()));
        _tray.StopAllRequested += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_viewModel is not null && _viewModel.StopAllCommand.CanExecute(null))
            {
                _viewModel.StopAllCommand.Execute(null);
            }
        }));
        _tray.ExitRequested += () => Dispatcher.BeginInvoke(new Action(() => _window?.ExitApplication()));

        _viewModel.TrayStateChanged += (_, _) => UpdateTray();

        _window = new MainWindow(_viewModel, _tray);
        MainWindow = _window;
        _window.Show();
        UpdateTray();

        // Optional mini HUD: shown/hidden by AppSettings.ShowMiniHud (never opened as a launch popup).
        _viewModel.RequestShowMainWindow = () => _window?.RestoreFromTray();
        _viewModel.MiniHudVisibilityChanged += (_, _) => UpdateMiniHud();
        UpdateMiniHud();
    }

    private void UpdateMiniHud()
    {
        if (_viewModel is null)
        {
            return;
        }

        if (_viewModel.Settings.ShowMiniHud)
        {
            if (_hud is null)
            {
                _hud = new MiniHudWindow { DataContext = _viewModel };
            }

            if (!_hud.IsVisible)
            {
                // Restore saved compact/expanded mode and position (clamped on-screen) before showing so there is no flicker.
                _hud.PreparePlacement();
                _hud.Show();
            }
        }
        else if (_hud is not null && _hud.IsVisible)
        {
            _hud.Hide();
        }
    }


    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        try
        {
            _viewModel?.Dispose();
        }
        catch
        {
            // Always allow Windows to sign out / shut down.
        }

        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shuttingDown = true;

        try
        {
            _hud?.CloseForExit();
            _hud = null;
        }
        catch
        {
            // Ignore HUD shutdown failures.
        }

        try
        {
            _restoreEvent?.Set();
        }
        catch
        {
            // Ignore.
        }

        try
        {
            _viewModel?.Dispose();
        }
        catch
        {
            // Ignore shutdown errors.
        }

        try
        {
            _tray?.Dispose();
        }
        catch
        {
            // Ignore.
        }

        HotkeyEngine = null;

        try
        {
            if (_ownsMutex)
            {
                _mutex?.ReleaseMutex();
            }
        }
        catch
        {
            // Ignore.
        }

        try
        {
            _mutex?.Dispose();
            _restoreEvent?.Dispose();
        }
        catch
        {
            // Ignore.
        }

        base.OnExit(e);
    }

    private bool TryAcquireSingleInstance()
    {
        try
        {
            _mutex = new Mutex(true, MutexName, out var createdNew);
            if (!createdNew)
            {
                SignalExistingInstance();
                _mutex.Dispose();
                _mutex = null;
                return false;
            }

            _ownsMutex = true;
            _restoreEvent = new EventWaitHandle(false, EventResetMode.AutoReset, RestoreEventName);

            _listenerThread = new Thread(RestoreListener)
            {
                IsBackground = true,
                Name = "Keyline.SingleInstanceListener",
            };
            _listenerThread.Start();
            return true;
        }
        catch
        {
            // If the OS objects are unavailable, keep running without single-instance protection.
            return true;
        }
    }

    private static void SignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(RestoreEventName, out var handle))
            {
                using (handle)
                {
                    handle.Set();
                }

                return;
            }
        }
        catch
        {
            // Fall through to creating the event.
        }

        try
        {
            using var handle = new EventWaitHandle(false, EventResetMode.AutoReset, RestoreEventName);
            handle.Set();
        }
        catch
        {
            // Nothing else to try.
        }
    }

    private void RestoreListener()
    {
        try
        {
            while (!_shuttingDown && _restoreEvent is not null)
            {
                if (_restoreEvent.WaitOne(500))
                {
                    if (_shuttingDown)
                    {
                        break;
                    }

                    Dispatcher.BeginInvoke(new Action(() => _window?.RestoreFromTray()));
                }
            }
        }
        catch
        {
            // Listener ends with the process.
        }
    }

    private static AppDataStore? TryCreateStoreAndLoad(
        out AppSettings settings,
        out IReadOnlyList<AppProfile> profiles,
        out bool persistenceEnabled,
        out string? startupProblem)
    {
        settings = new AppSettings();
        profiles = Array.Empty<AppProfile>();
        persistenceEnabled = true;
        startupProblem = null;

        AppDataStore? store = null;
        try
        {
            store = new AppDataStore(AppDataStore.ResolveDefaultDataDirectory());
            settings = store.LoadSettings() ?? new AppSettings();
            profiles = store.LoadProfiles() ?? Array.Empty<AppProfile>();
        }
        catch (Exception ex) when (ex is DataStoreException or IOException or UnauthorizedAccessException or NotSupportedException or System.Text.Json.JsonException or NotImplementedException)
        {
            // Never overwrite data that failed to load. Run in memory this session.
            persistenceEnabled = false;
            startupProblem = ex.Message;
            settings = new AppSettings();
            profiles = Array.Empty<AppProfile>();
        }
        catch (Exception ex)
        {
            persistenceEnabled = false;
            startupProblem = ex.Message;
            settings = new AppSettings();
            profiles = Array.Empty<AppProfile>();
        }

        if (profiles.Count == 0)
        {
            profiles = new[] { CreateFallbackProfile() };
        }

        return store;
    }

    private static AppProfile CreateFallbackProfile()
    {
        try
        {
            return ProfileFactory.CreateDefault();
        }
        catch
        {
            return new AppProfile
            {
                Id = ProfileFactory.DefaultProfileId,
                Name = "Default",
                IsBuiltIn = true,
            };
        }
    }

    private void UpdateTray()
    {
        if (_tray is null || _viewModel is null)
        {
            return;
        }

        _tray.Update(
            _viewModel.Settings.UseTrayIcon,
            _viewModel.IsActive,
            _viewModel.ClickerActive,
            _viewModel.TrayTooltip);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteDiagnosticLog("DispatcherUnhandledException", e.Exception);

        // Surface unexpected UI errors without killing active automation or losing unsaved input.
        try
        {
            _viewModel?.ShowToast("Unexpected error: " + e.Exception.Message, ToastKind.Error);
        }
        catch
        {
            // Ignore failures while reporting.
        }

        e.Handled = true;
    }

    private static string DiagnosticLogPath => Path.Combine(Path.GetTempPath(), "keyline-errors.log");

    internal static void WriteDiagnosticLog(string source, Exception exception)
    {
        try
        {
            var path = DiagnosticLogPath;
            var entry = $"[{DateTimeOffset.Now:O}] {source}{Environment.NewLine}{exception}";
            lock (DiagnosticLogGate)
            {
                var kept = ReadRecentDiagnosticEntries(path, DateTimeOffset.Now);
                kept.Add(entry);
                File.WriteAllText(
                    path,
                    string.Join(Environment.NewLine + Environment.NewLine, kept) + Environment.NewLine + Environment.NewLine);
            }
        }
        catch
        {
            // Diagnostics must never interfere with the app.
        }
    }

    /// <summary>Deletes temp error-log entries older than 7 days even if no new error occurs.</summary>
    private static void TryPruneDiagnosticLog()
    {
        try
        {
            var path = DiagnosticLogPath;
            lock (DiagnosticLogGate)
            {
                if (!File.Exists(path))
                {
                    return;
                }

                var kept = ReadRecentDiagnosticEntries(path, DateTimeOffset.Now);
                if (kept.Count == 0)
                {
                    File.Delete(path);
                }
                else
                {
                    File.WriteAllText(
                        path,
                        string.Join(Environment.NewLine + Environment.NewLine, kept) + Environment.NewLine + Environment.NewLine);
                }
            }
        }
        catch
        {
            // Best-effort temp cleanup; never interfere with startup.
        }
    }

    private static List<string> ReadRecentDiagnosticEntries(string path, DateTimeOffset now)
    {
        var kept = new List<string>();
        if (!File.Exists(path))
        {
            return kept;
        }

        string content;
        try
        {
            content = File.ReadAllText(path);
        }
        catch
        {
            return kept;
        }

        var cutoff = now - DiagnosticLogRetention;
        var blocks = content.Split(
            new[] { Environment.NewLine + Environment.NewLine },
            StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in blocks)
        {
            var block = raw.Trim();
            if (block.Length == 0)
            {
                continue;
            }

            // First line format: [ISO-8601 timestamp] source
            var lineEnd = block.IndexOf('\n');
            var firstLine = (lineEnd >= 0 ? block[..lineEnd] : block).Trim();
            if (firstLine.Length < 3 || firstLine[0] != '[')
            {
                continue;
            }

            var close = firstLine.IndexOf(']');
            if (close <= 1)
            {
                continue;
            }

            if (DateTimeOffset.TryParse(firstLine[1..close], out var timestamp) && timestamp >= cutoff)
            {
                kept.Add(block);
            }
        }

        return kept;
    }
}
