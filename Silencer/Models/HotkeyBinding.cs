using System.Windows.Input;

namespace Silencer.Models;

public enum HotkeyAction
{
    TogglePause,
    ToggleMeterOverlay,
    ToggleEditMeterOverlay,
    ToggleMuteAlertSound,
    ThresholdUp,
    ThresholdDown,
    SwitchMicrophone
}

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008
}

public enum HotkeyRegistrationStatus
{
    None,
    Registered,
    Conflict
}

public sealed record HotkeyBinding(HotkeyModifiers Modifiers, int VirtualKey)
{
    private const int VkF1 = 0x70;
    private const int VkF24 = 0x87;
    private const int VkPause = 0x13;
    private const int VkPrintScreen = 0x2C;
    private const int VkVolumeMute = 0xAD;
    private const int VkMediaPlayPause = 0xB3;
    private const int VkLaunchApp2 = 0xB7;
    private const int VkPrior = 0x21; // PageUp
    private const int VkDelete = 0x2E;
    private const int VkNumPad0 = 0x60;
    private const int VkDivide = 0x6F;

    public static bool IsValid(HotkeyModifiers modifiers, int virtualKey)
    {
        if (virtualKey <= 0 || virtualKey > 0xFE)
        {
            return false;
        }

        // Reject mouse buttons, modifier keys, Escape, and lock keys.
        if (virtualKey is >= 0x01 and <= 0x06
            or 0x10 or 0x11 or 0x12
            or 0x14 or 0x1B
            or 0x5B or 0x5C
            or 0x90 or 0x91
            or >= 0xA0 and <= 0xA5)
        {
            return false;
        }

        bool isFunctionOrMedia = (virtualKey is >= VkF1 and <= VkF24)
            || virtualKey == VkPause
            || virtualKey == VkPrintScreen
            || (virtualKey is >= VkVolumeMute and <= VkLaunchApp2);

        if (modifiers == HotkeyModifiers.None)
        {
            return isFunctionOrMedia;
        }

        // Shift alone should not hijack normal typing keys (letters, digits, punctuation, space, enter, tab).
        if (modifiers == HotkeyModifiers.Shift)
        {
            bool isNavOrNumPad = (virtualKey is >= VkPrior and <= VkDelete)
                || (virtualKey is >= VkNumPad0 and <= VkDivide);
            return isFunctionOrMedia || isNavOrNumPad;
        }

        return true;
    }

    public static bool TryCreate(HotkeyModifiers modifiers, Key key, out HotkeyBinding? binding)
    {
        var realKey = key == Key.System ? Key.None : key;
        int vk = KeyInterop.VirtualKeyFromKey(realKey);
        return TryCreate(modifiers, vk, out binding);
    }

    public static bool TryCreate(HotkeyModifiers modifiers, int virtualKey, out HotkeyBinding? binding)
    {
        if (!IsValid(modifiers, virtualKey))
        {
            binding = null;
            return false;
        }

        binding = new HotkeyBinding(modifiers, virtualKey);
        return true;
    }

    public static bool TryParse(string? raw, out HotkeyBinding? binding)
    {
        binding = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var parts = raw.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        int? virtualKey = null;

        for (int i = 0; i < parts.Length; i++)
        {
            var token = parts[i];
            if (i < parts.Length - 1)
            {
                if (TryParseModifier(token, out var mod))
                {
                    modifiers |= mod;
                    continue;
                }

                return false;
            }

            if (!TryParseKeyToken(token, out int vk))
            {
                return false;
            }

            virtualKey = vk;
        }

        return virtualKey.HasValue && TryCreate(modifiers, virtualKey.Value, out binding);
    }

    public string ToConfigString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(FormatKeyToken(VirtualKey));
        return string.Join("+", parts);
    }

    public string ToDisplayString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(FormatDisplayKey(VirtualKey));
        return string.Join(" + ", parts);
    }

    public override string ToString() => ToConfigString();

    private static bool TryParseModifier(string token, out HotkeyModifiers modifier)
    {
        switch (token.ToUpperInvariant())
        {
            case "CTRL":
            case "CONTROL":
                modifier = HotkeyModifiers.Control;
                return true;
            case "ALT":
                modifier = HotkeyModifiers.Alt;
                return true;
            case "SHIFT":
                modifier = HotkeyModifiers.Shift;
                return true;
            case "WIN":
            case "WINDOWS":
                modifier = HotkeyModifiers.Win;
                return true;
            default:
                modifier = HotkeyModifiers.None;
                return false;
        }
    }

    private static bool TryParseKeyToken(string token, out int virtualKey)
    {
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var upper = token.ToUpperInvariant();

        // Single A-Z or 0-9
        if (upper.Length == 1)
        {
            char c = upper[0];
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                virtualKey = c;
                return true;
            }
        }

        // Explicit VK_XX hex token fallback
        if (upper.StartsWith("VK_", StringComparison.Ordinal) &&
            int.TryParse(upper[3..], System.Globalization.NumberStyles.HexNumber, null, out int hexVk))
        {
            virtualKey = hexVk;
            return true;
        }

        // Common friendly aliases
        virtualKey = upper switch
        {
            "UP" => 0x26,
            "DOWN" => 0x28,
            "LEFT" => 0x25,
            "RIGHT" => 0x27,
            "PGUP" or "PAGEUP" => 0x21,
            "PGDN" or "PAGEDOWN" => 0x22,
            "END" => 0x23,
            "HOME" => 0x24,
            "INS" or "INSERT" => 0x2D,
            "DEL" or "DELETE" => 0x2E,
            "SPACE" => 0x20,
            "ENTER" or "RETURN" => 0x0D,
            "TAB" => 0x09,
            "BACKSPACE" => 0x08,
            "PRINTSCREEN" or "PRTSC" => 0x2C,
            "PAUSE" => 0x13,
            "PLUS" or "OEMPLUS" => 0xBB,
            "MINUS" or "OEMMINUS" => 0xBD,
            "COMMA" or "OEMCOMMA" => 0xBC,
            "PERIOD" or "OEMPERIOD" => 0xBE,
            "OEMTILDE" or "OEM3" or "GRAVE" => 0xC0,
            _ => 0
        };

        if (virtualKey != 0)
        {
            return true;
        }

        if (Enum.TryParse<Key>(token, ignoreCase: true, out var wpfKey) && wpfKey != Key.None)
        {
            virtualKey = KeyInterop.VirtualKeyFromKey(wpfKey);
            return virtualKey != 0;
        }

        return false;
    }

    private static string FormatKeyToken(int vk)
    {
        if (vk is >= 'A' and <= 'Z' or >= '0' and <= '9')
        {
            return ((char)vk).ToString();
        }

        if (vk is >= VkF1 and <= VkF24)
        {
            return $"F{vk - VkF1 + 1}";
        }

        return vk switch
        {
            0x26 => "Up",
            0x28 => "Down",
            0x25 => "Left",
            0x27 => "Right",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x23 => "End",
            0x24 => "Home",
            0x2D => "Insert",
            0x2E => "Delete",
            0x20 => "Space",
            0x0D => "Enter",
            0x09 => "Tab",
            0x08 => "Backspace",
            0x2C => "PrintScreen",
            0x13 => "Pause",
            0xBB => "OemPlus",
            0xBD => "OemMinus",
            0xBC => "OemComma",
            0xBE => "OemPeriod",
            0xC0 => "Oem3",
            _ => KeyInterop.KeyFromVirtualKey(vk) is var key && key != Key.None
                ? key.ToString()
                : $"VK_{vk:X2}"
        };
    }

    private static string FormatDisplayKey(int vk)
    {
        return vk switch
        {
            0xBB => "=",
            0xBD => "-",
            0xBC => ",",
            0xBE => ".",
            0xC0 => "`",
            0xDB => "[",
            0xDD => "]",
            0xDC => "\\",
            0xBA => ";",
            0xDE => "'",
            0xBF => "/",
            0x6B => "Num +",
            0x6D => "Num -",
            0x6A => "Num *",
            0x6F => "Num /",
            >= 0x60 and <= 0x69 => $"Num {vk - 0x60}",
            0x26 => "Up",
            0x28 => "Down",
            0x25 => "Left",
            0x27 => "Right",
            0x21 => "PgUp",
            0x22 => "PgDn",
            0x2C => "PrtSc",
            0xAD => "Vol Mute",
            0xAE => "Vol Down",
            0xAF => "Vol Up",
            0xB0 => "Next Track",
            0xB1 => "Prev Track",
            0xB2 => "Stop",
            0xB3 => "Play/Pause",
            _ => FormatKeyToken(vk)
        };
    }
}
