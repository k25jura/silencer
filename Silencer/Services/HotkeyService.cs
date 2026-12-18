using Silencer.Models;
using Silencer.Native;
using WinForms = System.Windows.Forms;

namespace Silencer.Services;

public interface IHotkeyService : IDisposable
{
    event EventHandler<HotkeyAction>? HotkeyPressed;

    IReadOnlyDictionary<HotkeyAction, HotkeyRegistrationStatus> ApplyBindings(
        IReadOnlyDictionary<HotkeyAction, HotkeyBinding?> bindings);

    void SetSuspended(bool suspended);
}

public sealed class GlobalHotkeyService : IHotkeyService
{
    private const int HotkeyIdBase = 0x5100;

    private readonly HotkeyMessageWindow _messageWindow;
    private readonly Dictionary<int, HotkeyAction> _idToAction = [];
    private readonly Dictionary<HotkeyAction, HotkeyBinding?> _currentBindings = [];
    private bool _suspended;
    private bool _disposed;

    public event EventHandler<HotkeyAction>? HotkeyPressed;

    public GlobalHotkeyService()
    {
        _messageWindow = new HotkeyMessageWindow(OnWmHotkey);
    }

    public IReadOnlyDictionary<HotkeyAction, HotkeyRegistrationStatus> ApplyBindings(
        IReadOnlyDictionary<HotkeyAction, HotkeyBinding?> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);

        _currentBindings.Clear();
        foreach (var kv in bindings)
        {
            _currentBindings[kv.Key] = kv.Value;
        }

        if (_disposed)
        {
            return new Dictionary<HotkeyAction, HotkeyRegistrationStatus>();
        }

        return RegisterAllCore();
    }

    public void SetSuspended(bool suspended)
    {
        if (_disposed || _suspended == suspended)
        {
            return;
        }

        _suspended = suspended;
        if (_suspended)
        {
            UnregisterAllCore();
        }
        else
        {
            _ = RegisterAllCore();
        }
    }

    private Dictionary<HotkeyAction, HotkeyRegistrationStatus> RegisterAllCore()
    {
        UnregisterAllCore();

        var results = new Dictionary<HotkeyAction, HotkeyRegistrationStatus>();
        var seenChords = new HashSet<HotkeyBinding>();

        foreach (HotkeyAction action in Enum.GetValues<HotkeyAction>())
        {
            _currentBindings.TryGetValue(action, out var binding);
            if (binding is null)
            {
                results[action] = HotkeyRegistrationStatus.None;
                continue;
            }

            if (!seenChords.Add(binding))
            {
                results[action] = HotkeyRegistrationStatus.Conflict;
                continue;
            }

            if (_suspended)
            {
                results[action] = HotkeyRegistrationStatus.Registered;
                continue;
            }

            int id = HotkeyIdBase + (int)action;
            uint fsModifiers = (uint)binding.Modifiers;

            // Allow key repeat for threshold nudging; suppress auto-repeat for toggles.
            bool allowRepeat = action is HotkeyAction.ThresholdUp or HotkeyAction.ThresholdDown;
            if (!allowRepeat)
            {
                fsModifiers |= Win32.MOD_NOREPEAT;
            }

            bool ok = Win32.RegisterHotKey(_messageWindow.Handle, id, fsModifiers, (uint)binding.VirtualKey);
            if (ok)
            {
                _idToAction[id] = action;
                results[action] = HotkeyRegistrationStatus.Registered;
            }
            else
            {
                results[action] = HotkeyRegistrationStatus.Conflict;
            }
        }

        return results;
    }

    private void UnregisterAllCore()
    {
        if (_messageWindow.Handle == IntPtr.Zero)
        {
            _idToAction.Clear();
            return;
        }

        foreach (var id in _idToAction.Keys)
        {
            try
            {
                Win32.UnregisterHotKey(_messageWindow.Handle, id);
            }
            catch
            {
                // Ignore unregister errors on shutdown.
            }
        }

        _idToAction.Clear();
    }

    private void OnWmHotkey(int id)
    {
        if (_disposed || _suspended)
        {
            return;
        }

        if (_idToAction.TryGetValue(id, out var action))
        {
            HotkeyPressed?.Invoke(this, action);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAllCore();
        _messageWindow.DestroyHandle();
    }

    private sealed class HotkeyMessageWindow : WinForms.NativeWindow
    {
        private readonly Action<int> _onHotkey;

        public HotkeyMessageWindow(Action<int> onHotkey)
        {
            _onHotkey = onHotkey;
            CreateHandle(new WinForms.CreateParams
            {
                Caption = "SilencerHotkeySink"
            });
        }

        protected override void WndProc(ref WinForms.Message m)
        {
            if (m.Msg == Win32.WM_HOTKEY)
            {
                _onHotkey(m.WParam.ToInt32());
                return;
            }

            base.WndProc(ref m);
        }
    }
}
