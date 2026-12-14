using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Silencer.Native;
using Silencer.ViewModels;

namespace Silencer.Views;

public partial class MainWindow : Window
{
    public event EventHandler? HideToTrayRequested;
    public event EventHandler? ExitRequested;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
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

        if (WindowState == WindowState.Minimized &&
            DataContext is MainViewModel vm &&
            vm.MinimizeToTray)
        {
            HideToTrayRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnLanguageOptionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string code } && DataContext is MainViewModel vm)
        {
            vm.SelectLanguageCommand.Execute(code);
        }

        LanguageMenuToggle.IsChecked = false;
    }

    private void OnMinimizeClicked(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.MinimizeToTray)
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
