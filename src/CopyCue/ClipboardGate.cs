using System;

namespace CopyCue;

internal enum DetectionMode { Shortcut, AllWrites }
internal enum NoticeKind { Copied, ClipboardUpdated, Started, Paused }

internal readonly record struct CopyGesture(int Time, uint Process, IntPtr Window);
internal readonly record struct ClipboardWrite(uint Sequence, int Time, uint OwnerProcess, IntPtr ForegroundWindow);
internal readonly record struct ClipboardNotice(NoticeKind Kind, IntPtr Window);

internal sealed class ClipboardGate
{
    private const int MaximumWait = 1200;
    private const int MessageReorderAllowance = 60;
    private uint _lastSequence;
    private DetectionMode _mode;
    private CopyGesture? _gesture;
    private ClipboardWrite? _write;

    internal void Reset(uint sequence, DetectionMode mode)
    {
        _lastSequence = sequence;
        _mode = mode;
        _gesture = null;
        _write = null;
    }

    internal ClipboardNotice? AcceptGesture(CopyGesture gesture)
    {
        if (_mode != DetectionMode.Shortcut)
        {
            return null;
        }

        _gesture = gesture;
        return MatchShortcut();
    }

    internal void CancelGesture()
    {
        _gesture = null;
        _write = null;
    }

    internal ClipboardNotice? AcceptWrite(ClipboardWrite write)
    {
        if (write.Sequence == 0 || write.Sequence == _lastSequence)
        {
            return null;
        }

        _lastSequence = write.Sequence;
        if (_mode == DetectionMode.AllWrites)
        {
            return new ClipboardNotice(NoticeKind.ClipboardUpdated, write.ForegroundWindow);
        }

        _write = write;
        return MatchShortcut();
    }

    private ClipboardNotice? MatchShortcut()
    {
        if (_gesture is not { } gesture || _write is not { } write)
        {
            return null;
        }

        int elapsed = unchecked(write.Time - gesture.Time);
        if (elapsed < -MessageReorderAllowance ||
            (gesture.Process != 0 && write.OwnerProcess != 0 && gesture.Process != write.OwnerProcess))
        {
            _write = null;
            return null;
        }

        if (elapsed > MaximumWait)
        {
            _gesture = null;
            return null;
        }

        _gesture = null;
        _write = null;
        return new ClipboardNotice(NoticeKind.Copied, gesture.Window);
    }
}
