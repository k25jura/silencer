using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Silencer.Native;
using Silencer.ViewModels;

namespace Silencer.Views;

public partial class MainWindow : Window
{
    private static readonly Duration PageTransitionDuration = new(TimeSpan.FromMilliseconds(180));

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
        var fadeIn = new DoubleAnimation
        {
            From = 0.0,
            To = 1.0,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        WindowRoot.BeginAnimation(OpacityProperty, fadeIn);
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
            AnimateActivePage(_viewModel.CurrentPage);
        }
    }

    private void AnimateActivePage(AppPage page)
    {
        UIElement target;
        TranslateTransform transform;

        switch (page)
        {
            case AppPage.Settings:
                target = SettingsPageView;
                transform = SettingsSlideTransform;
                SettingsPageView.ScrollToTop();
                break;
            case AppPage.Calibration:
                target = CalibrationPageView;
                transform = CalibrationSlideTransform;
                break;
            default:
                target = HomePageView;
                transform = HomeSlideTransform;
                break;
        }

        var fade = new DoubleAnimation
        {
            From = 0.0,
            To = 1.0,
            Duration = PageTransitionDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var slide = new DoubleAnimation
        {
            From = 8.0,
            To = 0.0,
            Duration = PageTransitionDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        target.BeginAnimation(OpacityProperty, fade);
        transform.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private void OnLanguageOptionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string code })
        {
            _viewModel.SelectLanguageCommand.Execute(code);
        }

        LanguageMenuToggle.IsChecked = false;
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
