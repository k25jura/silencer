using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Silencer.Services;

namespace Silencer.Controls;

public partial class TimeInputControl : UserControl
{
    private static readonly SolidColorBrush FocusedBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x4E, 0x4E, 0x56)));
    private static readonly SolidColorBrush DefaultBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2E)));

    private bool _isUpdatingText;

    public static readonly DependencyProperty TimeValueProperty = DependencyProperty.Register(
        nameof(TimeValue),
        typeof(string),
        typeof(TimeInputControl),
        new FrameworkPropertyMetadata(
            "22:00",
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnTimeValueChanged));

    public TimeInputControl()
    {
        InitializeComponent();
        SyncTextFromProperty(TimeValue);
    }

    public string TimeValue
    {
        get => (string)GetValue(TimeValueProperty);
        set => SetValue(TimeValueProperty, value);
    }

    private static void OnTimeValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TimeInputControl control && !control.TimeTextBox.IsKeyboardFocused)
        {
            control.SyncTextFromProperty(e.NewValue as string);
        }
    }

    private void SyncTextFromProperty(string? value)
    {
        _isUpdatingText = true;
        try
        {
            TimeTextBox.Text = ScheduleEvaluator.NormalizeTimeString(value, "00:00");
        }
        finally
        {
            _isUpdatingText = false;
        }
    }

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        // Accept only ASCII digits and colon; everything else is ignored cleanly.
        foreach (char c in e.Text)
        {
            if (!char.IsAsciiDigit(c) && c != ':')
            {
                e.Handled = true;
                return;
            }
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitText();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            SyncTextFromProperty(TimeValue);
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            NudgeMinutes(15);
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            NudgeMinutes(-15);
            e.Handled = true;
        }
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingText)
        {
            return;
        }

        string raw = TimeTextBox.Text;
        string formatted = ScheduleEvaluator.FormatDigitsAsTimeMask(raw);

        if (!string.Equals(raw, formatted, StringComparison.Ordinal))
        {
            _isUpdatingText = true;
            try
            {
                TimeTextBox.Text = formatted;
                TimeTextBox.CaretIndex = formatted.Length;
            }
            finally
            {
                _isUpdatingText = false;
            }
        }

        if (formatted.Length == 5 && ScheduleEvaluator.TryParseTime(formatted, out var parsed))
        {
            TimeValue = ScheduleEvaluator.FormatTime(parsed);
        }
    }

    private void OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        InputFrame.BorderBrush = FocusedBorderBrush;
        TimeTextBox.SelectAll();
    }

    private void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        InputFrame.BorderBrush = DefaultBorderBrush;
        CommitText();
    }

    private void CommitText()
    {
        string committed = ScheduleEvaluator.CommitTypedTime(TimeTextBox.Text, TimeValue);
        TimeValue = committed;
        SyncTextFromProperty(committed);
    }

    private void NudgeMinutes(int deltaMinutes)
    {
        string current = ScheduleEvaluator.CommitTypedTime(TimeTextBox.Text, TimeValue);
        if (ScheduleEvaluator.TryParseTime(current, out var ts))
        {
            var next = ts + TimeSpan.FromMinutes(deltaMinutes);
            string formatted = ScheduleEvaluator.FormatTime(next);
            TimeValue = formatted;
            SyncTextFromProperty(formatted);
            TimeTextBox.CaretIndex = formatted.Length;
        }
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
