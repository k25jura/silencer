using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Silencer.Models;
using Silencer.Services;

namespace Silencer.ViewModels;

public sealed class HotkeySlotViewModel : INotifyPropertyChanged
{
    private readonly LocalizationService _loc;
    private readonly Action<HotkeyAction, HotkeyBinding?> _onBindingChanged;
    private readonly string _titleKey;
    private readonly string _descriptionKey;

    private HotkeyBinding? _binding;
    private HotkeyRegistrationStatus _status = HotkeyRegistrationStatus.None;

    public event PropertyChangedEventHandler? PropertyChanged;

    public HotkeySlotViewModel(
        HotkeyAction action,
        string titleKey,
        string descriptionKey,
        LocalizationService loc,
        Action<HotkeyAction, HotkeyBinding?> onBindingChanged)
    {
        Action = action;
        _titleKey = titleKey;
        _descriptionKey = descriptionKey;
        _loc = loc;
        _onBindingChanged = onBindingChanged;
        ClearCommand = new RelayCommand(() => RequestChange(null));
    }

    public HotkeyAction Action { get; }
    public ICommand ClearCommand { get; }

    public string Title => _loc[_titleKey];
    public string Description => _loc[_descriptionKey];

    public HotkeyBinding? Binding
    {
        get => _binding;
        internal set
        {
            if (Equals(_binding, value))
            {
                return;
            }

            _binding = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayText));
            OnPropertyChanged(nameof(HasBinding));
        }
    }

    public string DisplayText => _binding?.ToDisplayString() ?? _loc["Hotkeys_NotSet"];
    public bool HasBinding => _binding is not null;

    public HotkeyRegistrationStatus Status
    {
        get => _status;
        internal set
        {
            if (_status == value)
            {
                return;
            }

            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasConflict));
            OnPropertyChanged(nameof(ConflictMessage));
        }
    }

    public bool HasConflict => _status == HotkeyRegistrationStatus.Conflict;
    public string ConflictMessage => _loc["Hotkeys_ConflictHint"];

    public void RequestChange(HotkeyBinding? next)
    {
        _onBindingChanged(Action, next);
    }

    internal void RefreshLocalization()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(DisplayText));
        OnPropertyChanged(nameof(ConflictMessage));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
