using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Silencer.Services;
using Silencer.ViewModels;
using Silencer.Views;

namespace Silencer;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "Local\\Silencer_SingleInstance_Mutex";
    private const string ActivateEventName = "Local\\Silencer_Activate_Event";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activateListenerCts;

    private AudioMonitorService? _audioMonitor;
    private SoundAlertService? _soundAlert;
    private TrayIconService? _trayIcon;
    private MainViewModel? _viewModel;
    private OverlayWindow? _overlayWindow;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ActivateEventName);
                existingEvent.Set();
            }
            catch
            {
                // Ignore if primary instance is shutting down.
            }

            Shutdown();
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        StartActivationListener();

        var configService = new ConfigService();
        var initialConfig = configService.Load();
        var localization = new LocalizationService(initialConfig.Language);

        _audioMonitor = new AudioMonitorService();
        _soundAlert = new SoundAlertService();
        _trayIcon = new TrayIconService(localization);
        _viewModel = new MainViewModel(
            _audioMonitor,
            _soundAlert,
            configService,
            localization,
            action => Dispatcher.BeginInvoke(DispatcherPriority.Render, action),
            notificationService: _trayIcon,
            isAppFocusedProvider: () => _mainWindow is { IsVisible: true, IsActive: true });

        _overlayWindow = new OverlayWindow(localization);
        _mainWindow = new MainWindow(_viewModel);
        MainWindow = _mainWindow;

        _viewModel.AlertVisualRequested += (_, args) =>
            _overlayWindow?.ShowAlert(args.PulseEnabled, args.Position, args.HoldUntilSoundEnds);
        _viewModel.SoundPlaybackFinished += (_, _) => _overlayWindow?.NotifySoundFinished();
        _viewModel.OpenReleasePageRequested += (_, url) => OpenExternalUrl(url);
        _viewModel.StateChanged += (_, _) => SyncTrayState();

        _overlayWindow.FadeOutStarting += (_, _) => _viewModel?.NotifyOverlayFadingOut();

        _mainWindow.HideToTrayRequested += (_, _) => HideMainWindowToTray();
        _mainWindow.ExitRequested += (_, _) => Shutdown();
        _mainWindow.Closed += (_, _) => Shutdown();

        _trayIcon.ToggleWindowRequested += (_, _) => Dispatcher.Invoke(ToggleMainWindowVisibility);
        _trayIcon.TogglePauseRequested += (_, _) => Dispatcher.Invoke(() => _viewModel?.ExecuteTogglePause());
        _trayIcon.TestAlertRequested += (_, _) => Dispatcher.Invoke(() => _viewModel?.ExecuteTestAlert());
        _trayIcon.ExitRequested += (_, _) => Dispatcher.Invoke(Shutdown);

        _mainWindow.Show();
        SyncTrayState();

        // Quiet background update check shortly after launch
        _ = Task.Delay(2000).ContinueWith(_ => _viewModel?.CheckForUpdatesAsync(isBackground: true));
    }

    private void StartActivationListener()
    {
        _activateListenerCts = new CancellationTokenSource();
        var token = _activateListenerCts.Token;

        _ = Task.Run(() =>
        {
            var handles = new[] { _activateEvent!, token.WaitHandle };
            while (!token.IsCancellationRequested)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0)
                {
                    Dispatcher.BeginInvoke(ShowMainWindowFromTray);
                }
                else
                {
                    break;
                }
            }
        }, token);
    }

    private void ToggleMainWindowVisibility()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (_mainWindow.IsVisible && _mainWindow.WindowState != WindowState.Minimized)
        {
            HideMainWindowToTray();
        }
        else
        {
            ShowMainWindowFromTray();
        }
    }

    private void HideMainWindowToTray()
    {
        if (_mainWindow is null)
        {
            return;
        }

        _mainWindow.ShowInTaskbar = false;
        _mainWindow.Hide();
        SyncTrayState();
    }

    private void ShowMainWindowFromTray()
    {
        if (_mainWindow is null)
        {
            return;
        }

        _mainWindow.ShowInTaskbar = true;
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
        SyncTrayState();
    }

    private void SyncTrayState()
    {
        if (_trayIcon is null || _viewModel is null || _mainWindow is null)
        {
            return;
        }

        bool isVisible = _mainWindow.IsVisible && _mainWindow.WindowState != WindowState.Minimized;
        _trayIcon.UpdateState(isVisible, _viewModel.IsPaused, _viewModel.IsAlertActive);
    }

    private static void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell open failures if no default browser is configured.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _activateListenerCts?.Cancel();
        _activateListenerCts?.Dispose();
        _activateEvent?.Dispose();

        _trayIcon?.Dispose();
        _overlayWindow?.Shutdown();
        _viewModel?.Dispose();
        _soundAlert?.Dispose();
        _audioMonitor?.Dispose();

        if (_instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch
            {
                // Ignore if mutex was not owned.
            }

            _instanceMutex.Dispose();
        }

        base.OnExit(e);
    }
}
