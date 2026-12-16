using System.Drawing;
using System.Drawing.Drawing2D;
using Silencer.Native;
using WinForms = System.Windows.Forms;

namespace Silencer.Services;

public enum TrayVisualState
{
    Monitoring,
    Alert,
    Paused
}

public interface IWindowsNotificationService
{
    void ShowNotification(string title, string message, Action? onClicked = null);
}

public sealed class TrayIconService : IWindowsNotificationService, IDisposable
{
    private const uint CmdToggleWindow = 1001;
    private const uint CmdTogglePause = 1002;
    private const uint CmdTestAlert = 1003;
    private const uint CmdToggleMeterOverlay = 1004;
    private const uint CmdEditMeterOverlay = 1005;
    private const uint CmdExit = 1006;

    private readonly LocalizationService _loc;
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly MenuOwnerWindow _menuOwner;

    private Icon? _currentIcon;
    private Action? _pendingNotificationAction;
    private TrayVisualState _visualState = TrayVisualState.Monitoring;
    private bool _isWindowVisible = true;
    private bool _isPaused;
    private bool _isMeterOverlayVisible;
    private bool _disposed;

    public event EventHandler? ToggleWindowRequested;
    public event EventHandler? TogglePauseRequested;
    public event EventHandler? TestAlertRequested;
    public event EventHandler? ToggleMeterOverlayRequested;
    public event EventHandler? EditMeterOverlayRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService(LocalizationService localization)
    {
        _loc = localization;
        Win32.EnableNativeDarkMenus();

        _menuOwner = new MenuOwnerWindow();

        _notifyIcon = new WinForms.NotifyIcon
        {
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => ToggleWindowRequested?.Invoke(this, EventArgs.Empty);
        _notifyIcon.MouseUp += OnNotifyIconMouseUp;
        _notifyIcon.BalloonTipClicked += OnBalloonTipClicked;
        _notifyIcon.BalloonTipClosed += (_, _) => _pendingNotificationAction = null;

        ApplyIcon(TrayVisualState.Monitoring);
        RefreshTooltip();
        _loc.LanguageChanged += OnLanguageChanged;
    }

    public void UpdateState(bool isWindowVisible, bool isPaused, bool isAlerting, bool isMeterOverlayVisible = false)
    {
        if (_disposed)
        {
            return;
        }

        _isWindowVisible = isWindowVisible;
        _isPaused = isPaused;
        _isMeterOverlayVisible = isMeterOverlayVisible;

        var nextVisual = isPaused
            ? TrayVisualState.Paused
            : isAlerting
                ? TrayVisualState.Alert
                : TrayVisualState.Monitoring;

        if (nextVisual != _visualState)
        {
            ApplyIcon(nextVisual);
        }

        RefreshTooltip();
    }

    public void ShowNotification(string title, string message, Action? onClicked = null)
    {
        if (_disposed)
        {
            return;
        }

        // Delegate directly to Windows Shell / Notification Center so Focus Assist / Do Not Disturb
        // delivers notifications silently into Notification Center without desktop banners or sound.
        _pendingNotificationAction = onClicked;
        try
        {
            _notifyIcon.ShowBalloonTip(4000, title, message, WinForms.ToolTipIcon.None);
        }
        catch
        {
            _pendingNotificationAction = null;
        }
    }

    private void OnBalloonTipClicked(object? sender, EventArgs e)
    {
        var action = Interlocked.Exchange(ref _pendingNotificationAction, null);
        action?.Invoke();
    }

    private void OnNotifyIconMouseUp(object? sender, WinForms.MouseEventArgs e)
    {
        if (_disposed || e.Button != WinForms.MouseButtons.Right)
        {
            return;
        }

        ShowNativeContextMenu();
    }

    private void ShowNativeContextMenu()
    {
        IntPtr hMenu = Win32.CreatePopupMenu();
        if (hMenu == IntPtr.Zero)
        {
            return;
        }

        int commandId;
        try
        {
            Win32.AppendMenu(hMenu, Win32.MF_STRING, (UIntPtr)CmdToggleWindow, _isWindowVisible ? _loc["Tray_Hide"] : _loc["Tray_Show"]);
            Win32.AppendMenu(hMenu, Win32.MF_STRING, (UIntPtr)CmdTogglePause, _isPaused ? _loc["Tray_Resume"] : _loc["Tray_Pause"]);
            Win32.AppendMenu(hMenu, Win32.MF_STRING, (UIntPtr)CmdTestAlert, _loc["Tray_TestAlert"]);
            Win32.AppendMenu(hMenu, Win32.MF_SEPARATOR, UIntPtr.Zero, null);
            Win32.AppendMenu(hMenu, Win32.MF_STRING, (UIntPtr)CmdToggleMeterOverlay, _isMeterOverlayVisible ? _loc["Tray_HideMeterOverlay"] : _loc["Tray_ShowMeterOverlay"]);
            Win32.AppendMenu(hMenu, Win32.MF_STRING, (UIntPtr)CmdEditMeterOverlay, _loc["Tray_EditMeterOverlay"]);
            Win32.AppendMenu(hMenu, Win32.MF_SEPARATOR, UIntPtr.Zero, null);
            Win32.AppendMenu(hMenu, Win32.MF_STRING, (UIntPtr)CmdExit, _loc["Tray_Exit"]);

            Win32.GetCursorPos(out var pt);
            Win32.SetForegroundWindow(_menuOwner.Handle);

            commandId = Win32.TrackPopupMenuEx(
                hMenu,
                Win32.TPM_LEFTALIGN | Win32.TPM_RIGHTBUTTON | Win32.TPM_RETURNCMD | Win32.TPM_NONOTIFY,
                pt.X,
                pt.Y,
                _menuOwner.Handle,
                IntPtr.Zero);

            Win32.PostMessage(_menuOwner.Handle, Win32.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            Win32.DestroyMenu(hMenu);
        }

        switch ((uint)commandId)
        {
            case CmdToggleWindow:
                ToggleWindowRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdTogglePause:
                TogglePauseRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdTestAlert:
                TestAlertRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdToggleMeterOverlay:
                ToggleMeterOverlayRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdEditMeterOverlay:
                EditMeterOverlayRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdExit:
                ExitRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private void OnLanguageChanged(object? sender, string e)
    {
        RefreshTooltip();
    }

    private void RefreshTooltip()
    {
        if (_disposed)
        {
            return;
        }

        var tooltip = _isPaused ? _loc["Tray_TooltipPaused"] : _loc["Tray_TooltipActive"];
        _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
    }

    private void ApplyIcon(TrayVisualState state)
    {
        _visualState = state;
        var next = CreateTrayIcon(state);
        _notifyIcon.Icon = next;
        _currentIcon?.Dispose();
        _currentIcon = next;
    }

    public static Icon CreateTrayIcon(TrayVisualState state)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(0x10, 0x10, 0x10));
            using var borderPen = new Pen(
                state == TrayVisualState.Alert
                    ? Color.FromArgb(0xE5, 0x48, 0x4D)
                    : Color.FromArgb(0x36, 0x36, 0x36),
                2f);

            using var bgPath = RoundedRect(new Rectangle(1, 1, size - 3, size - 3), 7);
            g.FillPath(bgBrush, bgPath);
            g.DrawPath(borderPen, bgPath);

            var barColor = state switch
            {
                TrayVisualState.Alert => Color.FromArgb(0xE5, 0x48, 0x4D),
                TrayVisualState.Paused => Color.FromArgb(0x6E, 0x6E, 0x73),
                _ => Color.FromArgb(0xED, 0xED, 0xED)
            };

            using var barBrush = new SolidBrush(barColor);
            FillRoundedBar(g, barBrush, 7, 13, 4, 12);
            FillRoundedBar(g, barBrush, 14, 7, 4, 18);
            FillRoundedBar(g, barBrush, 21, 11, 4, 14);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var wrapped = Icon.FromHandle(hIcon);
            return (Icon)wrapped.Clone();
        }
        finally
        {
            Win32.DestroyIcon(hIcon);
        }
    }

    private static void FillRoundedBar(Graphics g, Brush brush, int x, int y, int width, int height)
    {
        using var path = RoundedRect(new Rectangle(x, y, width, height), 2);
        g.FillPath(brush, path);
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _loc.LanguageChanged -= OnLanguageChanged;
        _notifyIcon.MouseUp -= OnNotifyIconMouseUp;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menuOwner.DestroyHandle();
        _currentIcon?.Dispose();
    }

    private sealed class MenuOwnerWindow : WinForms.NativeWindow
    {
        public MenuOwnerWindow()
        {
            CreateHandle(new WinForms.CreateParams
            {
                Caption = "SilencerTrayOwner"
            });
        }
    }
}
