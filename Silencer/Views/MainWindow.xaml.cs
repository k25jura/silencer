using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using Silencer.Native;
using Silencer.ViewModels;

namespace Silencer.Views;

public partial class MainWindow : Window
{
    private const double SettingsPageHeight = 590.0;
    private static readonly Duration FadeDuration = new(TimeSpan.FromMilliseconds(170));

    private readonly MainViewModel _viewModel;

    public event EventHandler? HideToTrayRequested;
    public event EventHandler? ExitRequested;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        _viewModel.VolumeSampleRecorded += OnVolumeSampleRecorded;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += OnWindowLoaded;
        Closed += OnWindowClosed;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && HwndSource.FromHwnd(hwnd) is HwndSource source)
        {
            Win32.ApplyDarkWindowChrome(source.Handle);
        }
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);

        if (WindowState == WindowState.Minimized && _viewModel.MinimizeToTray)
        {
            HideToTrayRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        FadeIn(WindowRoot);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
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
        else if (e.PropertyName == nameof(MainViewModel.IsGraphExpanded) && _viewModel.IsGraphExpanded)
        {
            FadeIn(VolumeGraphContainer);
        }
    }

    private void ApplyPageLayoutAndFade(AppPage page)
    {
        if (page == AppPage.Settings)
        {
            SizeToContent = SizeToContent.Manual;
            Height = SettingsPageHeight;
            SettingsPageView.ScrollToTop();
            FadeIn(SettingsPageView);
        }
        else if (page == AppPage.Calibration)
        {
            SizeToContent = SizeToContent.Height;
            FadeIn(CalibrationPageView);
        }
        else
        {
            SizeToContent = SizeToContent.Height;
            FadeIn(HomePageView);
        }
    }

    private static void FadeIn(UIElement element)
    {
        var fade = new DoubleAnimation
        {
            From = 0.0,
            To = 1.0,
            Duration = FadeDuration,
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
                var pos = MeterOverlaySectionHeader.TransformToAncestor(SettingsPageView).Transform(new Point(0, 0));
                SettingsPageView.ScrollToVerticalOffset(Math.Max(0, SettingsPageView.VerticalOffset + pos.Y - 16));
            }
        });
    }

    private void OnMinimizeClicked(object sender, RoutedEventArgs e)
    {
        if (_viewModel.MinimizeToTray)
        {
            HideToTrayRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            WindowState = WindowState.Minimized;
        }
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e)
    {
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }
}
