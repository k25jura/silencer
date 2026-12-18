using System.Runtime.InteropServices;

namespace Silencer.Native;

public static class Win32
{
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;

    public const int WS_CAPTION = 0x00C00000;
    public const int WS_SYSMENU = 0x00080000;
    public const int WS_MINIMIZEBOX = 0x00020000;

    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    public const int WM_ERASEBKGND = 0x0014;
    public const int WM_NCCALCSIZE = 0x0083;
    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_NOREPEAT = 0x4000;

    public const uint MF_STRING = 0x00000000;
    public const uint MF_SEPARATOR = 0x00000800;

    public const uint TPM_LEFTALIGN = 0x0000;
    public const uint TPM_RIGHTBUTTON = 0x0002;
    public const uint TPM_RETURNCMD = 0x0100;
    public const uint TPM_NONOTIFY = 0x0080;

    public const uint WM_NULL = 0x0000;

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    public static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);

    [DllImport("gdi32.dll")]
    public static extern int GetClipBox(IntPtr hdc, out RECT lprc);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern IntPtr CreateSolidBrush(int crColor);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int TrackPopupMenuEx(
        IntPtr hmenu,
        uint fuFlags,
        int x,
        int y,
        IntPtr hwnd,
        IntPtr lptpm);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);

    // Windows 10 1903+ / Windows 11 native dark mode for Win32 #32768 menus (Windhawk compatible)
    [DllImport("uxtheme.dll", EntryPoint = "#135", SetLastError = true)]
    private static extern int SetPreferredAppMode(int preferredAppMode);

    [DllImport("uxtheme.dll", EntryPoint = "#136", SetLastError = true)]
    private static extern void FlushMenuThemes();

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("ntdll.dll")]
    private static extern int RtlQueryWnfStateData(
        out uint changeStamp,
        ref ulong stateName,
        IntPtr callback,
        IntPtr callbackContext,
        IntPtr buffer,
        ref uint bufferSize);

    public static bool IsDoNotDisturbActive()
    {
        try
        {
            // WNF_SHEL_QUIET_MOMENT_SHELL_MODE_CHANGED (Windows 10/11 Focus Assist / Do Not Disturb)
            ulong stateName = 0x0D83063EA3BC1875UL;
            uint bufferSize = sizeof(int);
            IntPtr buffer = Marshal.AllocHGlobal(sizeof(int));
            try
            {
                int status = RtlQueryWnfStateData(out _, ref stateName, IntPtr.Zero, IntPtr.Zero, buffer, ref bufferSize);
                if (status == 0 && bufferSize >= sizeof(int))
                {
                    int focusAssistState = Marshal.ReadInt32(buffer);
                    if (focusAssistState != 0)
                    {
                        return true;
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            // Ignore on Windows versions where WNF query is unavailable.
        }

        try
        {
            // QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4, QUNS_QUIET_TIME = 7
            if (SHQueryUserNotificationState(out int state) == 0)
            {
                return state is 2 or 3 or 4 or 7;
            }
        }
        catch
        {
            // Fall through if Shell query fails.
        }

        return false;
    }

    public static void EnableNativeDarkMenus()
    {
        try
        {
            // 1 = AllowDark (follows system theme + dark Windhawk/Fluent presets), 2 = ForceDark
            _ = SetPreferredAppMode(2);
            FlushMenuThemes();
        }
        catch
        {
            // Ignore on Windows versions prior to 1903.
        }
    }

    public static long GetWindowLongPtr(IntPtr hWnd, int nIndex)
    {
        return IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, nIndex).ToInt64()
            : GetWindowLong32(hWnd, nIndex);
    }

    public static long SetWindowLongPtr(IntPtr hWnd, int nIndex, long dwNewLong)
    {
        return IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, nIndex, new IntPtr(dwNewLong)).ToInt64()
            : SetWindowLong32(hWnd, nIndex, unchecked((int)dwNewLong));
    }

    public static void ApplyClickThroughOverlayStyles(IntPtr hWnd)
    {
        SetOverlayClickThrough(hWnd, clickThrough: true);
    }

    public static void SetOverlayClickThrough(IntPtr hWnd, bool clickThrough)
    {
        if (hWnd == IntPtr.Zero)
        {
            return;
        }

        long exStyle = GetWindowLongPtr(hWnd, GWL_EXSTYLE);
        exStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW;

        if (clickThrough)
        {
            exStyle |= WS_EX_TRANSPARENT | WS_EX_NOACTIVATE;
        }
        else
        {
            exStyle &= ~(long)(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
        }

        SetWindowLongPtr(hWnd, GWL_EXSTYLE, exStyle);

        SetWindowPos(
            hWnd,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public static void ApplyDarkWindowChrome(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int dark = 1;
            _ = DwmSetWindowAttribute(hWnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            int cornerPref = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hWnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

            // COLORREF is 0x00BBGGRR -> #232326
            int borderColor = 0x00262323;
            _ = DwmSetWindowAttribute(hWnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
        }
        catch
        {
            // Ignore on older Windows builds that do not support these DWM attributes.
        }
    }

    public static bool PaintClippedEraseBackground(IntPtr hdc, IntPtr hBrush, bool allowFullClientErase)
    {
        if (hdc == IntPtr.Zero || hBrush == IntPtr.Zero)
        {
            return false;
        }

        int regionType = GetClipBox(hdc, out var clipRect);
        if (regionType <= 1) // ERROR (0) or NULLREGION (1) -> nothing to erase
        {
            return true;
        }

        // Once the window is live, never GDI-erase existing client content starting at y=0,
        // because WPF renders asynchronously via Direct3D and overwriting existing pixels causes flicker.
        // Only fill newly exposed bottom strips (clipRect.Top > 0) while growing vertically.
        if (!allowFullClientErase && clipRect.Top <= 0)
        {
            return true;
        }

        _ = FillRect(hdc, ref clipRect, hBrush);
        return true;
    }
}
