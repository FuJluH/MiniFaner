using System.Runtime.InteropServices;

namespace MiniFaner.App;

internal static class NativeUi
{
    const uint WmHotkey = 0x0312;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    public const int HotkeyId = 0x4D46;

    public const uint WmHotkeyMessage = WmHotkey;

    public static void EnableDarkTitleBar(IntPtr hwnd)
    {
        int enabled = 1;
        if (DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int));
        }
    }

    public static bool TryParseHotkey(string? spec, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(spec))
        {
            return false;
        }

        string[] parts = spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        for (int index = 0; index < parts.Length - 1; index++)
        {
            switch (parts[index].ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= 0x0002;
                    break;
                case "alt":
                    modifiers |= 0x0001;
                    break;
                case "shift":
                    modifiers |= 0x0004;
                    break;
                case "win":
                case "windows":
                    modifiers |= 0x0008;
                    break;
                default:
                    return false;
            }
        }

        string key = parts[^1].ToUpperInvariant();
        if (key.Length == 1)
        {
            char symbol = key[0];
            if (symbol >= 'A' && symbol <= 'Z')
            {
                virtualKey = symbol;
                return modifiers != 0;
            }

            if (symbol >= '0' && symbol <= '9')
            {
                virtualKey = symbol;
                return modifiers != 0;
            }

            return false;
        }

        if (key.Length >= 2 && key.Length <= 3 && key[0] == 'F' && int.TryParse(key[1..], out int number) && number >= 1 && number <= 24)
        {
            virtualKey = (uint)(0x70 + number - 1);
            return modifiers != 0;
        }

        return false;
    }

    public static bool Register(string? spec, IntPtr hwnd)
    {
        if (!TryParseHotkey(spec, out uint modifiers, out uint virtualKey))
        {
            TryParseHotkey("Ctrl+Alt+F", out modifiers, out virtualKey);
        }

        return RegisterHotKey(hwnd, HotkeyId, modifiers, virtualKey);
    }

    public static void Unregister(IntPtr hwnd)
    {
        UnregisterHotKey(hwnd, HotkeyId);
    }

    const uint SwpNoSize = 0x0001;
    const uint SwpNoActivate = 0x0010;
    const uint MonitorDefaultToNearest = 0x00000002;

    [DllImport("user32.dll", EntryPoint = "GetCursorPos")]
    static extern bool GetCursorPosRaw(out CursorPoint point);

    [DllImport("user32.dll", EntryPoint = "MonitorFromPoint")]
    static extern IntPtr MonitorFromPointRaw(CursorPoint point, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfoRaw(IntPtr monitor, ref MonitorSpec info);

    [DllImport("user32.dll", EntryPoint = "GetWindowRect")]
    static extern bool GetWindowRectRaw(IntPtr hwnd, out WindowRect rect);

    [DllImport("user32.dll", EntryPoint = "SetWindowPos", SetLastError = true)]
    static extern bool SetWindowPosRaw(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    static extern IntPtr GetForegroundWindowRaw();

    [DllImport("user32.dll", EntryPoint = "SetForegroundWindow")]
    static extern bool SetForegroundWindowRaw(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "IsWindow")]
    static extern bool IsWindowRaw(IntPtr hwnd);

    [StructLayout(LayoutKind.Sequential)]
    struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorSpec
    {
        public int Size;
        public WindowRect Monitor;
        public WindowRect Work;
        public uint Flags;
    }

    public static IntPtr GetForegroundWindow()
    {
        return GetForegroundWindowRaw();
    }

    public static bool IsForeground(IntPtr hwnd)
    {
        return hwnd != IntPtr.Zero && GetForegroundWindowRaw() == hwnd;
    }

    public static void RestoreForeground(IntPtr menuHandle, IntPtr target)
    {
        if (target == IntPtr.Zero || target == menuHandle || !IsWindowRaw(target))
        {
            return;
        }

        SetForegroundWindowRaw(target);
    }

    public static void PlaceAtCursor(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !GetCursorPosRaw(out CursorPoint cursor) || !GetWindowRectRaw(hwnd, out WindowRect window))
        {
            return;
        }

        MonitorSpec monitor = new() { Size = Marshal.SizeOf<MonitorSpec>() };
        if (!GetMonitorInfoRaw(MonitorFromPointRaw(cursor, MonitorDefaultToNearest), ref monitor))
        {
            return;
        }

        int width = window.Right - window.Left;
        int height = window.Bottom - window.Top;
        int x = cursor.X - width + 16;
        int y = cursor.Y - height;

        if (x < monitor.Work.Left)
        {
            x = monitor.Work.Left;
        }

        if (x + width > monitor.Work.Right)
        {
            x = monitor.Work.Right - width;
        }

        if (y < monitor.Work.Top)
        {
            y = cursor.Y;
        }

        if (y + height > monitor.Work.Bottom)
        {
            y = monitor.Work.Bottom - height;
        }

        SetWindowPosRaw(hwnd, new IntPtr(-1), x, y, 0, 0, SwpNoSize | SwpNoActivate);
    }
}
