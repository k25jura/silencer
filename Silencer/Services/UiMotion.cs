using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;

namespace Silencer.Services;

public interface ISystemAnimationMonitor : IDisposable
{
    bool IsSystemAnimationEnabled { get; }
    event EventHandler<bool>? SystemAnimationChanged;
}

public sealed class WindowsSystemAnimationMonitor : ISystemAnimationMonitor
{
    private bool _lastValue;
    private bool _disposed;

    public event EventHandler<bool>? SystemAnimationChanged;

    public WindowsSystemAnimationMonitor()
    {
        _lastValue = ReadSystemValue();
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public bool IsSystemAnimationEnabled => ReadSystemValue();

    private static bool ReadSystemValue()
    {
        try
        {
            return SystemParameters.ClientAreaAnimation;
        }
        catch
        {
            return true;
        }
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
        {
            CheckForChange();
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.VisualStyle
            or UserPreferenceCategory.General
            or UserPreferenceCategory.Window
            or UserPreferenceCategory.Accessibility)
        {
            CheckForChange();
        }
    }

    private void CheckForChange()
    {
        if (_disposed)
        {
            return;
        }

        bool current = ReadSystemValue();
        if (current != _lastValue)
        {
            _lastValue = current;
            SystemAnimationChanged?.Invoke(this, current);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}

/// <summary>
/// Central motion state shared across WPF controls and windows.
/// Effective animation state is true only when both user preference and Windows visual effects allow animations.
/// </summary>
public static class UiMotion
{
    private static bool _userEnabled = true;
    private static bool _systemEnabled = ReadInitialSystemFlag();

    public static event EventHandler? EffectiveStateChanged;

    public static bool UserEnabled
    {
        get => _userEnabled;
        set
        {
            if (_userEnabled == value)
            {
                return;
            }

            bool prevEffective = IsEnabled;
            _userEnabled = value;
            if (prevEffective != IsEnabled)
            {
                EffectiveStateChanged?.Invoke(null, EventArgs.Empty);
            }
        }
    }

    public static bool SystemEnabled
    {
        get => _systemEnabled;
        set
        {
            if (_systemEnabled == value)
            {
                return;
            }

            bool prevEffective = IsEnabled;
            _systemEnabled = value;
            if (prevEffective != IsEnabled)
            {
                EffectiveStateChanged?.Invoke(null, EventArgs.Empty);
            }
        }
    }

    public static bool IsEnabled => _userEnabled && _systemEnabled;

    public static Duration Duration(double milliseconds) =>
        new(TimeSpan.FromMilliseconds(IsEnabled ? milliseconds : 0));

    private static bool ReadInitialSystemFlag()
    {
        try
        {
            return SystemParameters.ClientAreaAnimation;
        }
        catch
        {
            return true;
        }
    }
}
