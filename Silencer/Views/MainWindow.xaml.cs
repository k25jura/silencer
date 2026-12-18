using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using Silencer.Native;
using Silencer.Services;
using Silencer.ViewModels;

namespace Silencer.Views;

public partial class MainWindow : Window
{
    private const double SettingsPageHeight = 590.0;
    private const double SmoothScrollDurationMs = 220.0;
    private const int WindowBgColorRef = 0x00101010; // COLORREF 0x00BBGGRR for #101010

    private static readonly SolidColorBrush NavActiveBg = Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x25, 0x2B)));
    private static readonly SolidColorBrush NavActiveFg = Freeze(new SolidColorBrush(Color.FromRgb(0xED, 0xED, 0xED)));

    private readonly MainViewModel _viewModel;
    private readonly Button[] _settingsNavButtons;
    private readonly FrameworkElement[] _settingsSectionHeaders;
    private HwndSource? _hwndSource;
    private IntPtr _bgBrush;
    private bool _allowShutdownClose;
    private int _activeSettingsNavIndex = -1;

    // Smooth settings scroll state
    private bool _isSmoothScrollActive;
    private long _scrollStartTicks;
    private double _scrollFromOffset;
    private double _scrollToOffset;

    public event EventHandler? HideToTrayRequested;
    public event EventHandler? ExitRequested;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        _settingsNavButtons =
        [
            NavBtnGeneral,
            NavBtnMicrophone,
            NavBtnMeterOverlay,
            NavBtnAlert,
            NavBtnSchedule,
            NavBtnHotkeys,
            NavBtnWindows,
            NavBtnAbout
        ];

        _settingsSectionHeaders =
        [
            GeneralSectionHeader,
            MicrophoneSectionHeader,
            MeterOverlaySectionHeader,
            AlertSectionHeader,
            ScheduleSectionHeader,
            HotkeysSectionHeader,
            WindowsSectionHeader,
            AboutSectionHeader
        ];

        UpdateActiveSettingsNav(0);

        _viewModel.VolumeSampleRecorded += OnVolumeSampleRecorded;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += OnWindowLoaded;
        Closed += OnWindowClosed;
    }

    public void AllowCloseForShutdown()
    {
        _allowShutdownClose = true;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && HwndSource.FromHwnd(hwnd) is HwndSource source)
        {
            _hwndSource = source;
            Win32.ApplyDarkWindowChrome(source.Handle);

            // Brush used strictly to paint newly exposed bottom strips when the window grows vertically
            _bgBrush = Win32.CreateSolidBrush(WindowBgColorRef);
            source.AddHook(WndProc);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Override WindowChrome's WVR_REDRAW so vertical resizes preserve existing pixels at (0,0)
        // and only invalidate the newly exposed bottom strip instead of wiping the entire client area.
        if (msg == Win32.WM_NCCALCSIZE && wParam != IntPtr.Zero && WindowState != WindowState.Maximized)
        {
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == Win32.WM_ERASEBKGND && _bgBrush != IntPtr.Zero)
        {
            if (Win32.PaintClippedEraseBackground(wParam, _bgBrush, allowFullClientErase: !IsLoaded))
            {
                handled = true;
                return new IntPtr(1);
            }
        }

        return IntPtr.Zero;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowShutdownClose && _viewModel.CloseToTray)
        {
            e.Cancel = true;
            HideToTrayRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        base.OnClosing(e);
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (UiMotion.IsEnabled)
        {
            FadeIn(WindowRoot, 170);
        }
        else
        {
            WindowRoot.Opacity = 1.0;
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        StopSmoothScroll();
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        if (_bgBrush != IntPtr.Zero)
        {
            Win32.DeleteObject(_bgBrush);
            _bgBrush = IntPtr.Zero;
        }

        _viewModel.VolumeSampleRecorded -= OnVolumeSampleRecorded;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private void OnVolumeSampleRecorded(object? sender, double db)
    {
        LiveVolumeGraph.PushSample(db);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentPage))
        {
            ApplyPageLayoutAndFade(_viewModel.CurrentPage);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsGraphExpanded))
        {
            ApplyHomeGraphTransition(_viewModel.IsGraphExpanded);
        }
    }

    private void ApplyPageLayoutAndFade(AppPage page)
    {
        StopSmoothScroll();

        UIElement incoming = page switch
        {
            AppPage.Settings => SettingsPageContainer,
            AppPage.Calibration => CalibrationPageView,
            _ => HomePageView
        };

        // Prevent 1-frame full-opacity flash before resize & layout settle
        incoming.BeginAnimation(OpacityProperty, null);
        incoming.Opacity = UiMotion.IsEnabled ? 0.0 : 1.0;

        if (page == AppPage.Settings)
        {
            SizeToContent = SizeToContent.Manual;
            Height = SettingsPageHeight;
            SettingsPageView.ScrollToTop();
            UpdateActiveSettingsNav(0);
        }
        else
        {
            SizeToContent = SizeToContent.Height;
        }

        if (UiMotion.IsEnabled)
        {
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
            {
                if (incoming.Visibility == Visibility.Visible)
                {
                    FadeIn(incoming, 185);
                }
            });
        }
        else
        {
            incoming.Opacity = 1.0;
        }
    }

    private void ApplyHomeGraphTransition(bool expanded)
    {
        if (!expanded)
        {
            return;
        }

        VolumeGraphContainer.BeginAnimation(OpacityProperty, null);
        if (!UiMotion.IsEnabled)
        {
            VolumeGraphContainer.Opacity = 1.0;
            return;
        }

        VolumeGraphContainer.Opacity = 0.0;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
        {
            if (_viewModel.IsGraphExpanded)
            {
                FadeIn(VolumeGraphContainer, 180);
            }
        });
    }

    private static void FadeIn(UIElement element, double durationMs)
    {
        var fade = new DoubleAnimation
        {
            From = 0.0,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        element.BeginAnimation(OpacityProperty, fade);
    }

    private void OnLanguageOptionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string code })
        {
            _viewModel.SelectLanguageCommand.Execute(code);
        }

        LanguageMenuToggle.IsChecked = false;
    }

    private void OnBrowseCustomSoundClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Audio files (*.wav;*.mp3;*.ogg;*.aiff;*.m4a;*.wma)|*.wav;*.mp3;*.ogg;*.aiff;*.m4a;*.wma|All files (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.SetCustomSoundFile(dialog.FileName);
        }
    }

    private void OnOpenGitHubClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/k25jura/silencer")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch errors if no default browser is registered.
        }
    }

    private void OnOpenOverlaySettingsClicked(object sender, RoutedEventArgs e)
    {
        _viewModel.NavigateTo(AppPage.Settings);
        ScrollToMeterOverlaySection();
    }

    public void ScrollToMeterOverlaySection()
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (_viewModel.IsSettingsPage && MeterOverlaySectionHeader.IsVisible)
            {
                ScrollToSettingsSection(2, animate: UiMotion.IsEnabled);
            }
        });
    }

    private void OnSettingsNavClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tagStr } && int.TryParse(tagStr, out int index))
        {
            ScrollToSettingsSection(index, animate: UiMotion.IsEnabled);
        }
    }

    private void ScrollToSettingsSection(int index, bool animate)
    {
        if (index < 0 || index >= _settingsSectionHeaders.Length || !_viewModel.IsSettingsPage)
        {
            return;
        }

        UpdateActiveSettingsNav(index);
        var targetHeader = _settingsSectionHeaders[index];
        if (!targetHeader.IsVisible)
        {
            return;
        }

        double rawTarget;
        if (index == 0)
        {
            rawTarget = 0.0;
        }
        else
        {
            var pos = targetHeader.TransformToAncestor(SettingsPageView).Transform(new Point(0, 0));
            rawTarget = SettingsPageView.VerticalOffset + pos.Y - 14.0;
        }

        double clamped = Math.Clamp(rawTarget, 0.0, Math.Max(0.0, SettingsPageView.ScrollableHeight));
        if (!animate || Math.Abs(SettingsPageView.VerticalOffset - clamped) < 1.0)
        {
            StopSmoothScroll();
            SettingsPageView.ScrollToVerticalOffset(clamped);
            return;
        }

        StopSmoothScroll();
        _scrollFromOffset = SettingsPageView.VerticalOffset;
        _scrollToOffset = clamped;
        _scrollStartTicks = Stopwatch.GetTimestamp();
        _isSmoothScrollActive = true;
        CompositionTarget.Rendering += OnSmoothScrollRendering;
    }

    private void OnSmoothScrollRendering(object? sender, EventArgs e)
    {
        if (!_isSmoothScrollActive)
        {
            return;
        }

        double elapsedMs = (Stopwatch.GetTimestamp() - _scrollStartTicks) * 1000.0 / Stopwatch.Frequency;
        double t = Math.Clamp(elapsedMs / SmoothScrollDurationMs, 0.0, 1.0);
        double inv = 1.0 - t;
        double eased = 1.0 - (inv * inv * inv);

        SettingsPageView.ScrollToVerticalOffset(_scrollFromOffset + ((_scrollToOffset - _scrollFromOffset) * eased));

        if (t >= 1.0)
        {
            StopSmoothScroll();
        }
    }

    private void StopSmoothScroll()
    {
        if (_isSmoothScrollActive)
        {
            _isSmoothScrollActive = false;
            CompositionTarget.Rendering -= OnSmoothScrollRendering;
        }
    }

    private void OnSettingsScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!_viewModel.IsSettingsPage || _isSmoothScrollActive || SettingsPageView.ViewportHeight <= 0)
        {
            return;
        }

        // If scrolled all the way to the bottom, highlight About
        if (SettingsPageView.ScrollableHeight > 0 &&
            SettingsPageView.VerticalOffset >= SettingsPageView.ScrollableHeight - 6.0)
        {
            UpdateActiveSettingsNav(_settingsSectionHeaders.Length - 1);
            return;
        }

        int bestIndex = 0;
        for (int i = 0; i < _settingsSectionHeaders.Length; i++)
        {
            var header = _settingsSectionHeaders[i];
            if (!header.IsVisible)
            {
                continue;
            }

            var pos = header.TransformToAncestor(SettingsPageView).Transform(new Point(0, 0));
            if (pos.Y <= 48.0)
            {
                bestIndex = i;
            }
            else
            {
                break;
            }
        }

        UpdateActiveSettingsNav(bestIndex);
    }

    private void UpdateActiveSettingsNav(int activeIndex)
    {
        if (activeIndex == _activeSettingsNavIndex)
        {
            return;
        }

        _activeSettingsNavIndex = activeIndex;
        for (int i = 0; i < _settingsNavButtons.Length; i++)
        {
            var btn = _settingsNavButtons[i];
            if (i == activeIndex)
            {
                btn.Background = NavActiveBg;
                btn.Foreground = NavActiveFg;
            }
            else
            {
                btn.ClearValue(BackgroundProperty);
                btn.ClearValue(ForegroundProperty);
            }
        }
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private void OnMinimizeClicked(object sender, RoutedEventArgs e)
    {
        // Minimize (-) stays on the taskbar with native Windows DWM minimize animation.
        WindowState = WindowState.Minimized;
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CloseToTray)
        {
            HideToTrayRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
