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
    private GlobalHotkeyService? _hotkeyService;
    private ShortcutService? _shortcutService;
    private WindowsSystemAnimationMonitor? _systemAnimationMonitor;
    private MainViewModel? _viewModel;
    private OverlayWindow? _overlayWindow;
    private MeterOverlayWindow? _meterOverlayWindow;
    private MainWindow? _mainWindow;
    private bool _hasShownMeterOverlayThisSession;
    private bool _isTemporaryMeterPreview;
    private bool _isExiting;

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
        _hotkeyService = new GlobalHotkeyService();
        _shortcutService = new ShortcutService();
        _systemAnimationMonitor = new WindowsSystemAnimationMonitor();
        _viewModel = new MainViewModel(
            _audioMonitor,
            _soundAlert,
            configService,
            localization,
            action => Dispatcher.BeginInvoke(DispatcherPriority.Render, action),
            notificationService: _trayIcon,
            isAppFocusedProvider: () => _mainWindow is { IsVisible: true, IsActive: true },
            hotkeyService: _hotkeyService,
            shortcutService: _shortcutService,
            systemAnimationMonitor: _systemAnimationMonitor);

        _overlayWindow = new OverlayWindow(localization);
        _meterOverlayWindow = new MeterOverlayWindow(_viewModel);
        _mainWindow = new MainWindow(_viewModel);
        MainWindow = _mainWindow;

        _viewModel.AlertVisualRequested += (_, args) =>
            _overlayWindow?.ShowAlert(args.Options);
        _viewModel.SoundPlaybackFinished += (_, _) => _overlayWindow?.NotifySoundFinished();
        _viewModel.OpenReleasePageRequested += (_, url) => OpenExternalUrl(url);
        _viewModel.StateChanged += (_, _) => SyncTrayState();
        _viewModel.MeterOverlayShowRequested += (_, forceUnlock) => ShowMeterOverlay(forceUnlock);
        _viewModel.MeterOverlayHideRequested += (_, _) => HideMeterOverlay();
        _viewModel.MeterOverlayLockRequested += (_, _) => _meterOverlayWindow?.SetUnlocked(false);
        _viewModel.MeterOverlayAppearanceChanged += (_, _) => _meterOverlayWindow?.RefreshAppearance();

        _overlayWindow.FadeOutStarting += (_, _) => _viewModel?.NotifyOverlayFadingOut();

        _meterOverlayWindow.OpenSettingsRequested += (_, _) =>
        {
            _viewModel?.NavigateTo(AppPage.Settings);
            ShowMainWindowFromTray();
            _mainWindow?.ScrollToMeterOverlaySection();
        };
        _meterOverlayWindow.ClosedByUserRequested += (_, _) =>
        {
            _isTemporaryMeterPreview = false;
            _viewModel?.SetMeterOverlayState(visible: false, unlocked: false);
        };
        _meterOverlayWindow.LockStateChanged += (_, isUnlocked) =>
        {
            if (!isUnlocked && _isTemporaryMeterPreview)
            {
                _isTemporaryMeterPreview = false;
                _meterOverlayWindow?.HideOverlay();
                _viewModel?.SetMeterOverlayState(visible: false, unlocked: false);
                return;
            }

            bool logicalVisible = _isTemporaryMeterPreview ? false : (_meterOverlayWindow?.IsVisible == true);
            _viewModel?.SetMeterOverlayState(visible: logicalVisible, unlocked: isUnlocked);
        };
        _meterOverlayWindow.DeactivatedLocked += (_, _) =>
            _viewModel?.NotifyMeterOverlayDeactivatedLock();

        _mainWindow.HideToTrayRequested += (_, _) => HideMainWindowToTray();
        _mainWindow.ExitRequested += (_, _) => RequestExit();
        _mainWindow.Closed += (_, _) => RequestExit();

        _trayIcon.ToggleWindowRequested += (_, _) => Dispatcher.Invoke(ToggleMainWindowVisibility);
        _trayIcon.TogglePauseRequested += (_, _) => Dispatcher.Invoke(() => _viewModel?.ExecuteTogglePause());
        _trayIcon.TestAlertRequested += (_, _) => Dispatcher.Invoke(() => _viewModel?.ExecuteTestAlert());
        _trayIcon.ToggleMeterOverlayRequested += (_, _) => Dispatcher.Invoke(() => _viewModel?.ExecuteToggleMeterOverlay());
        _trayIcon.EditMeterOverlayRequested += (_, _) => Dispatcher.Invoke(() => ShowMeterOverlay(forceUnlock: true));
        _trayIcon.ExitRequested += (_, _) => Dispatcher.Invoke(RequestExit);

        bool startHiddenInTray = StartupService.HasStartupArgument(e.Args) && initialConfig.StartMinimizedToTray;
        if (startHiddenInTray)
        {
            _mainWindow.ShowInTaskbar = false;
        }
        else
        {
            _mainWindow.Show();
        }

        if (initialConfig.ShowMeterOverlayOnStartup)
        {
            ShowMeterOverlay(forceUnlock: false);
        }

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

    private void ShowMeterOverlay(bool forceUnlock)
    {
        if (_meterOverlayWindow is null || _viewModel is null)
        {
            return;
        }

        // If the user clicks "Edit overlay" while the overlay toggle is OFF,
        // open a temporary edit-preview session without flipping the toggle ON.
        if (forceUnlock && !_viewModel.IsMeterOverlayVisible)
        {
            _isTemporaryMeterPreview = true;
            _hasShownMeterOverlayThisSession = true;
            _meterOverlayWindow.ShowOverlay(startUnlocked: true);
            _viewModel.SetMeterOverlayState(visible: false, unlocked: _meterOverlayWindow.IsUnlocked);
            return;
        }

        _isTemporaryMeterPreview = false;
        bool startUnlocked = forceUnlock || !_hasShownMeterOverlayThisSession;
        _hasShownMeterOverlayThisSession = true;

        _meterOverlayWindow.ShowOverlay(startUnlocked);
        _viewModel.SetMeterOverlayState(visible: true, unlocked: _meterOverlayWindow.IsUnlocked);
    }

    private void HideMeterOverlay()
    {
        if (_meterOverlayWindow is null || _viewModel is null)
        {
            return;
        }

        _isTemporaryMeterPreview = false;
        _meterOverlayWindow.HideOverlay();
        _viewModel.SetMeterOverlayState(visible: false, unlocked: false);
    }

    private void RequestExit()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        _mainWindow?.AllowCloseForShutdown();
        Shutdown();
    }

    private void SyncTrayState()
    {
        if (_trayIcon is null || _viewModel is null || _mainWindow is null)
        {
            return;
        }

        bool isVisible = _mainWindow.IsVisible && _mainWindow.WindowState != WindowState.Minimized;
        _trayIcon.UpdateState(isVisible, _viewModel.IsPaused, _viewModel.IsAlertActive, _viewModel.IsMeterOverlayVisible);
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
        _hotkeyService?.Dispose();
        _systemAnimationMonitor?.Dispose();
        _meterOverlayWindow?.Shutdown();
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
