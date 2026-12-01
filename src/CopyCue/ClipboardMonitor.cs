using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CopyCue;

internal readonly record struct ClipboardSnapshot(uint Sequence, uint OwnerProcess, int FormatCount);

internal sealed class ClipboardMonitor : IDisposable
{
    private const int RetryLimit = 5;
    private readonly HwndSource _source;
    private readonly Func<ClipboardSnapshot> _readClipboard;
    private readonly ClipboardGate _gate = new();
    private readonly HashSet<int> _modifiers = new();
    private readonly DispatcherTimer _retry = new(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(40) };
    private bool _keyboardListening;
    private bool _disposed;
    private bool _paused;
    private int _attempt;
    private ClipboardWrite _pending;

    internal event Action<ClipboardNotice>? Notified;
    internal IntPtr ListenerHandle => _source.Handle;

    internal ClipboardMonitor(DetectionMode mode, bool paused, Func<ClipboardSnapshot>? readClipboard = null)
    {
        _readClipboard = readClipboard ?? ReadClipboard;
        _source = new HwndSource(new HwndSourceParameters("CopyCue Clipboard Listener") { ParentWindow = new IntPtr(-3) });
        _source.AddHook(WindowMessage);
        _retry.Tick += RetryTick;
        try
        {
            if (!Native.AddClipboardFormatListener(_source.Handle))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            Configure(mode, paused);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Configure(DetectionMode mode, bool paused)
    {
        bool wantKeys = !paused && mode == DetectionMode.Shortcut;
        if (wantKeys != _keyboardListening)
        {
            Native.SetKeyboardListening(_source.Handle, wantKeys);
            _keyboardListening = wantKeys;
            _modifiers.Clear();
            if (wantKeys)
            {
                foreach (int key in new[] { 0xA2, 0xA3, 0xA0, 0xA1, 0xA4, 0xA5, 0x5B, 0x5C })
                {
                    if (KeyDown(key)) _modifiers.Add(key);
                }
            }
        }

        _paused = paused;
        _retry.Stop();
        _gate.Reset(_readClipboard().Sequence, mode);
    }

    private IntPtr WindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == Native.ClipboardUpdate)
        {
            handled = true;
            if (!_paused)
            {
                _attempt = 0;
                ClipboardSnapshot current = _readClipboard();
                _pending = new ClipboardWrite(current.Sequence, Native.GetMessageTime(), current.OwnerProcess, Native.GetForegroundWindow());
                InspectClipboard(current);
            }
        }
        else if (message == Native.RawInputMessage && _keyboardListening && Native.TryGetKeyboard(lParam, out var key))
        {
            ObserveKey(key, Native.GetMessageTime());
        }

        return IntPtr.Zero;
    }

    internal void ObserveKey(Native.RawKeyboard key, int time, IntPtr foreground = default)
    {
        bool released = (key.Flags & 1) != 0;
        bool extended = (key.Flags & 2) != 0;
        int modifier = key.VirtualKey switch
        {
            0x10 => key.ScanCode == 0x36 ? 0xA1 : 0xA0,
            0x11 => extended ? 0xA3 : 0xA2,
            0x12 => extended ? 0xA5 : 0xA4,
            0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C => key.VirtualKey,
            _ => 0
        };
        if (modifier != 0)
        {
            if (released) _modifiers.Remove(modifier);
            else _modifiers.Add(modifier);
            return;
        }

        int controlCount = (_modifiers.Contains(0xA2) ? 1 : 0) + (_modifiers.Contains(0xA3) ? 1 : 0);
        if (released || controlCount == 0 || controlCount != _modifiers.Count)
        {
            return;
        }

        if (key.VirtualKey == 'C')
        {
            if (foreground == IntPtr.Zero) foreground = Native.GetForegroundWindow();
            Notify(_gate.AcceptGesture(new CopyGesture(time, Native.ProcessFor(foreground), foreground)));
        }
        else if (key.VirtualKey is (ushort)'X' or (ushort)'V')
        {
            _gate.CancelGesture();
        }
    }

    private static bool KeyDown(int key) => (Native.GetAsyncKeyState(key) & 0x8000) != 0;

    private static ClipboardSnapshot ReadClipboard()
    {
        uint sequence = Native.GetClipboardSequenceNumber();
        uint owner = Native.ProcessFor(Native.GetClipboardOwner());
        int formats = Native.CountClipboardFormats();
        return new ClipboardSnapshot(sequence, owner, Native.GetClipboardSequenceNumber() == sequence ? formats : 0);
    }

    private void RetryTick(object? sender, EventArgs e) => InspectClipboard(_readClipboard());

    private void InspectClipboard(ClipboardSnapshot current)
    {
        _retry.Stop();
        if (_pending.Sequence == 0 || current.Sequence != _pending.Sequence)
        {
            return;
        }

        if (current.FormatCount > 0)
        {
            Notify(_gate.AcceptWrite(_pending with { OwnerProcess = current.OwnerProcess }));
        }
        else if (++_attempt < RetryLimit)
        {
            _retry.Start();
        }
    }

    private void Notify(ClipboardNotice? notice)
    {
        if (notice is { } value)
        {
            Notified?.Invoke(value);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _retry.Stop();
        _retry.Tick -= RetryTick;
        if (_keyboardListening)
        {
            try { Native.SetKeyboardListening(_source.Handle, false); }
            catch (Win32Exception) { }
        }
        Native.RemoveClipboardFormatListener(_source.Handle);
        _source.RemoveHook(WindowMessage);
        _source.Dispose();
    }
}
