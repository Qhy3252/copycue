using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CopyCue;

internal static class Native
{
    internal const int ClipboardUpdate = 0x031D;
    internal const int RawInputMessage = 0x00FF;
    internal const uint NoActivatePosition = 0x0010;
    internal const uint MoveWithoutActivation = 0x0015;
    internal const int WindowExStyle = -20;
    internal const int PassiveOverlay = 0x08000000 | 0x00000080 | 0x00000020;
    internal static readonly IntPtr Topmost = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    internal struct RawInputDevice
    {
        internal ushort UsagePage;
        internal ushort Usage;
        internal uint Flags;
        internal IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RawInputHeader
    {
        internal uint Type;
        internal uint Size;
        internal IntPtr Device;
        internal IntPtr Parameter;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RawKeyboard
    {
        internal ushort ScanCode;
        internal ushort Flags;
        internal ushort Reserved;
        internal ushort VirtualKey;
        internal uint Message;
        internal uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardInput
    {
        internal RawInputHeader Header;
        internal RawKeyboard Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
        internal readonly int Width => Right - Left;
        internal readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point { internal int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorInfo
    {
        internal int Size;
        internal Rect Monitor;
        internal Rect Work;
        internal uint Flags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool AddClipboardFormatListener(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool RemoveClipboardFormatListener(IntPtr window);

    [DllImport("user32.dll")]
    internal static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    internal static extern int CountClipboardFormats();

    [DllImport("user32.dll")]
    internal static extern IntPtr GetClipboardOwner();

    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    internal static extern int GetMessageTime();

    [DllImport("user32.dll")]
    internal static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices(in RawInputDevice device, uint number, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr input, uint command, out KeyboardInput data, ref uint size, uint headerSize);

    [DllImport("user32.dll")]
    internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    internal static extern IntPtr MonitorFromPoint(Point point, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    internal static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    internal static extern int SetWindowLong(IntPtr window, int index, int value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    internal static uint ProcessFor(IntPtr window)
    {
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out uint id) != 0 ? id : 0;
    }

    internal static void SetKeyboardListening(IntPtr window, bool enabled)
    {
        var device = new RawInputDevice
        {
            UsagePage = 1,
            Usage = 6,
            Flags = enabled ? 0x00000100u : 0x00000001u,
            Target = enabled ? window : IntPtr.Zero
        };
        if (!RegisterRawInputDevices(in device, 1, (uint)Marshal.SizeOf<RawInputDevice>()))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    internal static bool TryGetKeyboard(IntPtr input, out RawKeyboard keyboard)
    {
        uint size = (uint)Marshal.SizeOf<KeyboardInput>();
        uint headerSize = (uint)Marshal.SizeOf<RawInputHeader>();
        uint copied = GetRawInputData(input, 0x10000003, out KeyboardInput data, ref size, headerSize);
        keyboard = data.Keyboard;
        return copied >= headerSize + (uint)Marshal.SizeOf<RawKeyboard>() && copied != uint.MaxValue && data.Header.Type == 1;
    }
}
