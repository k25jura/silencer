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

public sealed class TrayIconService : IDisposable
{
    private readonly LocalizationService _loc;
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly WinForms.ToolStripMenuItem _toggleWindowItem;
    private readonly WinForms.ToolStripMenuItem _togglePauseItem;
    private readonly WinForms.ToolStripMenuItem _testAlertItem;
    private readonly WinForms.ToolStripMenuItem _exitItem;

    private Icon? _currentIcon;
    private TrayVisualState _visualState = TrayVisualState.Monitoring;
    private bool _isWindowVisible = true;
    private bool _isPaused;
    private bool _disposed;

    public event EventHandler? ToggleWindowRequested;
    public event EventHandler? TogglePauseRequested;
    public event EventHandler? TestAlertRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService(LocalizationService localization)
    {
        _loc = localization;

        _menu = new WinForms.ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = false,
            BackColor = Color.FromArgb(0x16, 0x16, 0x16),
            ForeColor = Color.FromArgb(0xED, 0xED, 0xED),
            Renderer = new MonochromeMenuRenderer(),
            Font = new Font("Segoe UI", 9.25f)
        };

        _toggleWindowItem = CreateMenuItem();
        _toggleWindowItem.Click += (_, _) => ToggleWindowRequested?.Invoke(this, EventArgs.Empty);

        _togglePauseItem = CreateMenuItem();
        _togglePauseItem.Click += (_, _) => TogglePauseRequested?.Invoke(this, EventArgs.Empty);

        _testAlertItem = CreateMenuItem();
        _testAlertItem.Click += (_, _) => TestAlertRequested?.Invoke(this, EventArgs.Empty);

        _exitItem = CreateMenuItem();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _menu.Items.Add(_toggleWindowItem);
        _menu.Items.Add(_togglePauseItem);
        _menu.Items.Add(_testAlertItem);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(_exitItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => ToggleWindowRequested?.Invoke(this, EventArgs.Empty);

        ApplyIcon(TrayVisualState.Monitoring);
        RefreshStrings();
        _loc.LanguageChanged += OnLanguageChanged;
    }

    public void UpdateState(bool isWindowVisible, bool isPaused, bool isAlerting)
    {
        if (_disposed)
        {
            return;
        }

        _isWindowVisible = isWindowVisible;
        _isPaused = isPaused;

        var nextVisual = isPaused
            ? TrayVisualState.Paused
            : isAlerting
                ? TrayVisualState.Alert
                : TrayVisualState.Monitoring;

        if (nextVisual != _visualState)
        {
            ApplyIcon(nextVisual);
        }

        RefreshStrings();
    }

    private void OnLanguageChanged(object? sender, string e)
    {
        RefreshStrings();
    }

    private void RefreshStrings()
    {
        if (_disposed)
        {
            return;
        }

        _toggleWindowItem.Text = _isWindowVisible ? _loc["Tray_Hide"] : _loc["Tray_Show"];
        _togglePauseItem.Text = _isPaused ? _loc["Tray_Resume"] : _loc["Tray_Pause"];
        _testAlertItem.Text = _loc["Tray_TestAlert"];
        _exitItem.Text = _loc["Tray_Exit"];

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
            // Minimalist 3-bar level glyph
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

    private static WinForms.ToolStripMenuItem CreateMenuItem()
    {
        return new WinForms.ToolStripMenuItem
        {
            ForeColor = Color.FromArgb(0xED, 0xED, 0xED),
            Padding = new WinForms.Padding(6, 4, 12, 4)
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _loc.LanguageChanged -= OnLanguageChanged;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _currentIcon?.Dispose();
    }

    private sealed class MonochromeMenuRenderer : WinForms.ToolStripProfessionalRenderer
    {
        public MonochromeMenuRenderer() : base(new MonochromeColorTable())
        {
        }

        protected override void OnRenderItemText(WinForms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Color.FromArgb(0xED, 0xED, 0xED);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(WinForms.ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(Color.FromArgb(0x26, 0x26, 0x26));
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(pen, 6, y, e.Item.Width - 6, y);
        }
    }

    private sealed class MonochromeColorTable : WinForms.ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(0x16, 0x16, 0x16);
        private static readonly Color Hover = Color.FromArgb(0x24, 0x24, 0x24);
        private static readonly Color Border = Color.FromArgb(0x2C, 0x2C, 0x2C);

        public override Color ToolStripDropDownBackground => Bg;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
    }
}
