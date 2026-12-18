using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Silencer.Models;
using Silencer.Services;
using Silencer.ViewModels;

namespace Silencer.Controls;

public partial class HotkeyRecorderControl : UserControl
{
    private static readonly Color NormalBgColor = Color.FromRgb(0x1C, 0x1C, 0x1C);
    private static readonly Color ListeningBgColor = Color.FromRgb(0x25, 0x25, 0x29);
    private static readonly Color ConflictBgColor = Color.FromArgb(0x26, 0xE5, 0x48, 0x4D);
    private static readonly Color NormalBorderColor = Color.FromRgb(0x2A, 0x2A, 0x2E);
    private static readonly Color ListeningBorderColor = Color.FromRgb(0xED, 0xED, 0xED);
    private static readonly Color ConflictBorderColor = Color.FromRgb(0xE5, 0x48, 0x4D);
    private static readonly SolidColorBrush PrimaryText = Freeze(new SolidColorBrush(Color.FromRgb(0xED, 0xED, 0xED)));
    private static readonly SolidColorBrush MutedText = Freeze(new SolidColorBrush(Color.FromRgb(0x7A, 0x7A, 0x82)));
    private static readonly SolidColorBrush ConflictText = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x7E)));

    private readonly SolidColorBrush _pillBgBrush = new(NormalBgColor);
    private readonly SolidColorBrush _pillBorderBrush = new(NormalBorderColor);
    private bool _isListening;
    private HotkeySlotViewModel? _boundSlot;

    public static readonly DependencyProperty ListeningTextProperty = DependencyProperty.Register(
        nameof(ListeningText),
        typeof(string),
        typeof(HotkeyRecorderControl),
        new PropertyMetadata("Press keys...", OnTextPropertyChanged));

    public static readonly DependencyProperty ClearTooltipProperty = DependencyProperty.Register(
        nameof(ClearTooltip),
        typeof(string),
        typeof(HotkeyRecorderControl),
        new PropertyMetadata("Clear hotkey", OnClearTooltipChanged));

    public string ListeningText
    {
        get => (string)GetValue(ListeningTextProperty);
        set => SetValue(ListeningTextProperty, value);
    }

    public string ClearTooltip
    {
        get => (string)GetValue(ClearTooltipProperty);
        set => SetValue(ClearTooltipProperty, value);
    }

    public HotkeyRecorderControl()
    {
        InitializeComponent();
        RecorderPill.Background = _pillBgBrush;
        RecorderPill.BorderBrush = _pillBorderBrush;
        RequestBringIntoView += OnRequestBringIntoView;
        DataContextChanged += OnDataContextChanged;
        Unloaded += OnUnloaded;
    }

    private static void OnRequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        // Prevent parent ScrollViewer from jumping when focusing/clearing an already-visible hotkey control
        e.Handled = true;
    }

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HotkeyRecorderControl ctrl)
        {
            ctrl.UpdateVisualState();
        }
    }

    private static void OnClearTooltipChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HotkeyRecorderControl ctrl)
        {
            ctrl.ClearButton.ToolTip = e.NewValue;
        }
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_boundSlot is not null)
        {
            _boundSlot.PropertyChanged -= OnSlotPropertyChanged;
        }

        _boundSlot = DataContext as HotkeySlotViewModel;
        if (_boundSlot is not null)
        {
            _boundSlot.PropertyChanged += OnSlotPropertyChanged;
        }

        ClearButton.ToolTip = ClearTooltip;
        UpdateVisualState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_isListening)
        {
            StopListening();
        }
    }

    private void OnSlotPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        UpdateVisualState();
    }

    private void OnRecorderMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_isListening)
        {
            StopListening();
            return;
        }

        StartListening();
    }

    private void OnRecorderLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_isListening)
        {
            StopListening();
        }
    }

    private void OnClearClicked(object sender, RoutedEventArgs e)
    {
        if (_isListening)
        {
            StopListening();
        }

        _boundSlot?.RequestChange(null);
    }

    private void OnRecorderPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_isListening)
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                StartListening();
                e.Handled = true;
            }

            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            StopListening();
            return;
        }

        var mods = GetCurrentModifiers();

        // Bare Backspace or Delete clears the binding
        if (mods == HotkeyModifiers.None && key is Key.Back or Key.Delete)
        {
            StopListening();
            _boundSlot?.RequestChange(null);
            return;
        }

        // Ignore bare modifier presses while the user is holding them down
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        if (HotkeyBinding.TryCreate(mods, key, out var binding) && binding is not null)
        {
            StopListening();
            _boundSlot?.RequestChange(binding);
        }
    }

    private void StartListening()
    {
        _isListening = true;
        FindMainViewModel()?.SuspendHotkeys(true);
        RecorderPill.Focus();
        UpdateVisualState();
    }

    private void StopListening()
    {
        if (!_isListening)
        {
            return;
        }

        _isListening = false;
        FindMainViewModel()?.SuspendHotkeys(false);
        UpdateVisualState();
    }

    private MainViewModel? FindMainViewModel()
    {
        return Window.GetWindow(this)?.DataContext as MainViewModel;
    }

    private static HotkeyModifiers GetCurrentModifiers()
    {
        var mods = HotkeyModifiers.None;
        var kb = Keyboard.Modifiers;
        if (kb.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Control;
        if (kb.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (kb.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (kb.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Win;
        return mods;
    }

    private void UpdateVisualState()
    {
        Color targetBg;
        Color targetBorder;

        if (_isListening)
        {
            targetBg = ListeningBgColor;
            targetBorder = ListeningBorderColor;
            ChordLabel.Text = ListeningText;
            ChordLabel.Foreground = PrimaryText;
            RecorderPill.ToolTip = null;
        }
        else if (_boundSlot is null)
        {
            targetBg = NormalBgColor;
            targetBorder = NormalBorderColor;
            ChordLabel.Text = string.Empty;
            ChordLabel.Foreground = MutedText;
        }
        else
        {
            ChordLabel.Text = _boundSlot.DisplayText;
            if (_boundSlot.HasConflict)
            {
                targetBg = ConflictBgColor;
                targetBorder = ConflictBorderColor;
                ChordLabel.Foreground = ConflictText;
                RecorderPill.ToolTip = _boundSlot.ConflictMessage;
            }
            else
            {
                targetBg = NormalBgColor;
                targetBorder = NormalBorderColor;
                ChordLabel.Foreground = _boundSlot.HasBinding ? PrimaryText : MutedText;
                RecorderPill.ToolTip = null;
            }
        }

        if (IsLoaded && UiMotion.IsEnabled)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(150);
            _pillBgBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetBg, dur) { EasingFunction = ease });
            _pillBorderBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetBorder, dur) { EasingFunction = ease });
        }
        else
        {
            _pillBgBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _pillBgBrush.Color = targetBg;
            _pillBorderBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _pillBorderBrush.Color = targetBorder;
        }
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
