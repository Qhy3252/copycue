using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CopyCue;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            CheckMatching();
            CheckPlacement();
            if (args.Contains("--isolated"))
            {
                CheckWindows(isolated: true);
            }
            else if (args.Contains("--clipboard-messages"))
            {
                CheckWindows(isolated: false);
            }
            else if (args.Contains("--shortcut-routing"))
            {
                CheckShortcutRouting();
            }
            int render = Array.IndexOf(args, "--render-overlay");
            if (render >= 0)
            {
                CheckOverlay(args[render + 1]);
            }
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void CheckMatching()
    {
        var gate = new ClipboardGate();
        IntPtr origin = new(12);
        IntPtr foregroundAtWrite = new(24);
        gate.Reset(10, DetectionMode.Shortcut);
        Must(gate.AcceptGesture(new CopyGesture(100, 15, origin)) is null, "Shortcut alone remains silent");
        Must(gate.AcceptWrite(new ClipboardWrite(10, 101, 15, foregroundAtWrite)) is null, "Existing sequence remains silent");
        Must(gate.AcceptWrite(new ClipboardWrite(11, 120, 21, foregroundAtWrite)) is null, "Unrelated owner is ignored");
        Must(gate.AcceptWrite(new ClipboardWrite(12, 140, 15, foregroundAtWrite)) == new ClipboardNotice(NoticeKind.Copied, origin), "Copy uses the window where the gesture happened");
        Must(gate.AcceptWrite(new ClipboardWrite(12, 141, 15, foregroundAtWrite)) is null, "Duplicate system notification is ignored");
        Must(gate.AcceptWrite(new ClipboardWrite(13, 145, 15, foregroundAtWrite)) is null, "Gesture is consumed once");
        Must(gate.AcceptGesture(new CopyGesture(155, 15, origin)) == new ClipboardNotice(NoticeKind.Copied, origin), "Messages posted in reverse order can match");
        gate.AcceptGesture(new CopyGesture(1000, 15, origin));
        Must(gate.AcceptWrite(new ClipboardWrite(14, 2300, 15, foregroundAtWrite)) is null, "Late write is ignored");
        gate.AcceptGesture(new CopyGesture(2500, 15, origin));
        gate.CancelGesture();
        Must(gate.AcceptWrite(new ClipboardWrite(15, 2510, 15, foregroundAtWrite)) is null, "Cut or paste clears a pending copy");
        gate.Reset(20, DetectionMode.AllWrites);
        Must(gate.AcceptWrite(new ClipboardWrite(21, 5000, 0, foregroundAtWrite)) == new ClipboardNotice(NoticeKind.ClipboardUpdated, foregroundAtWrite), "All-writes mode labels a new sequence generically");
        Must(gate.AcceptWrite(new ClipboardWrite(0, 5020, 0, foregroundAtWrite)) is null, "Unavailable sequence remains silent");
        Console.WriteLine("PASS: shortcut pairing, ordering, stale writes, unrelated writes, duplicates, cut/paste and all-writes classification.");
    }

    private static void CheckPlacement()
    {
        var rightDisplay = new Native.Rect { Left = 0, Top = 0, Right = 1920, Bottom = 1040 };
        var leftDisplay = new Native.Rect { Left = -2560, Top = -200, Right = 0, Bottom = 1160 };
        Must(OverlayPosition.InWorkArea(rightDisplay, 1, Corner.BottomRight, 244, 58) == new OverlayPosition(1662, 968, 244, 58), "100% bottom-right work area");
        Must(OverlayPosition.InWorkArea(leftDisplay, 1.5, Corner.TopLeft, 244, 58) == new OverlayPosition(-2539, -179, 366, 87), "150% top-left work area with negative coordinates");
        Must(OverlayPosition.InWorkArea(leftDisplay, 1.25, Corner.BottomLeft, 244, 58) == new OverlayPosition(-2542, 1069, 305, 73), "125% bottom-left work area");
        Must(OverlayPosition.InWorkArea(rightDisplay, 1, Corner.TopRight, 244, 58) == new OverlayPosition(1662, 14, 244, 58), "Top-right work area");
        Must(new Preferences().Text("复制成功", "Copied to clipboard") == "复制成功 / Copied to clipboard", "Bilingual default");
        Console.WriteLine("PASS: four corner positions, 100/125/150% DPI calculations, negative display coordinates and bilingual defaults.");
    }

    private static void CheckWindows(bool isolated)
    {
        if (isolated) IsolateClipboard();
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        uint ownerProcess = (uint)Environment.ProcessId;
        var sample = new ClipboardSnapshot(100, ownerProcess, 0);
        using var monitor = new ClipboardMonitor(DetectionMode.Shortcut, false, isolated ? null : () => sample);
        var notices = new List<ClipboardNotice>();
        monitor.Notified += notices.Add;
        var owner = new Window { Title = "CopyCue isolated verification" };
        IntPtr ownerHandle = new WindowInteropHelper(owner).EnsureHandle();
        CheckRawRegistration(monitor.ListenerHandle, expected: true);

        void Write(Action nativeWrite, int formats)
        {
            if (isolated) nativeWrite();
            else
            {
                sample = new ClipboardSnapshot(sample.Sequence + 1, ownerProcess, formats);
                Must(PostMessage(monitor.ListenerHandle, Native.ClipboardUpdate, IntPtr.Zero, IntPtr.Zero), "Post clipboard message to the real listener window");
            }
        }

        CopyChord(monitor, ownerHandle);
        Pump(80);
        Must(notices.Count == 0, "No OS clipboard write after shortcut");
        Write(Clipboard.Clear, 0);
        Pump(220);
        Must(notices.Count == 0, "Empty clipboard write is ignored");
        monitor.Configure(DetectionMode.Shortcut, false);

        for (int round = 0; round < 2; round++)
        {
            CopyChord(monitor, ownerHandle);
            Write(() => Clipboard.SetText("CopyCue test text"), 3);
            Pump(100);
            Must(notices.Count == round + 1 && notices[^1].Kind == NoticeKind.Copied, "Repeat copy of identical text");
        }

        CopyChord(monitor, ownerHandle);
        Write(() => Clipboard.SetImage(BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 20, 90, 45, 255 }, 4)), 1);
        Pump(100);
        Must(notices.Count == 3 && notices[^1].Kind == NoticeKind.Copied, "Image copy");

        CopyChord(monitor, ownerHandle);
        Write(() => Clipboard.SetFileDropList(new StringCollection { Environment.ProcessPath! }), 2);
        Pump(100);
        Must(notices.Count == 4 && notices[^1].Kind == NoticeKind.Copied, "File-list copy");

        monitor.Configure(DetectionMode.AllWrites, false);
        CheckRawRegistration(monitor.ListenerHandle, expected: false);
        Write(() => Clipboard.SetText("all writes"), 3);
        Pump(100);
        Must(notices.Count == 5 && notices[^1].Kind == NoticeKind.ClipboardUpdated, "Background clipboard write notification");

        monitor.Configure(DetectionMode.AllWrites, true);
        Write(() => Clipboard.SetText("while paused"), 3);
        Pump(100);
        Must(notices.Count == 5, "Pause silences OS writes");
        monitor.Configure(DetectionMode.AllWrites, false);
        Pump(70);
        Must(notices.Count == 5, "Resume ignores data written while paused");

        var overlay = new Overlay();
        monitor.Notified += notice => overlay.Present(notice, new Preferences { Duration = 800 });
        Write(() => Clipboard.SetText("notify the overlay"), 3);
        Pump(260);
        Must(overlay.IsVisible, "OS clipboard message opens the overlay");
        AssertOverlayText(overlay, "剪贴板已更新", "Clipboard updated");
        Pump(700);
        Must(!overlay.IsVisible, "Overlay automatically disappears");
        overlay.Close();
        owner.Close();
        application.Shutdown();
        string dataSource = isolated ? "isolated Windows clipboard writes" : "real HWND messages with synthetic clipboard metadata";
        Console.WriteLine($"PASS: {dataSource}, keyboard registration and removal, text (including repeats), image and file metadata, empty writes, pause/resume and WPF overlay.");
    }

    private static void CheckRawRegistration(IntPtr handle, bool expected)
    {
        uint length = 1;
        uint result = GetRegisteredRawInputDevices(out var device, ref length, (uint)Marshal.SizeOf<Native.RawInputDevice>());
        Must(expected ? result == 1 && device.Usage == 6 && device.Target == handle && device.Flags == 0x100 : result == 0,
            "Raw keyboard input is registered only in shortcut mode");
    }

    private static void CheckShortcutRouting()
    {
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var sample = new ClipboardSnapshot(10, (uint)Environment.ProcessId, 0);
        using var monitor = new ClipboardMonitor(DetectionMode.Shortcut, false, () => sample);
        var notices = new List<ClipboardNotice>();
        monitor.Notified += notices.Add;
        var owner = new Window
        {
            Title = "CopyCue shortcut check", Width = 320, Height = 100, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new TextBlock { Text = "Press Ctrl+C to test CopyCue", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        bool pressed = false;
        owner.PreviewKeyDown += (_, key) =>
        {
            if (key.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                pressed = true;
                key.Handled = true;
            }
        };
        owner.Show();
        IntPtr window = new WindowInteropHelper(owner).Handle;
        try
        {
            Console.WriteLine("READY: focus the CopyCue shortcut check window and press Ctrl+C within 60 seconds.");
            var deadline = Environment.TickCount64 + 60_000;
            while (!pressed && Environment.TickCount64 < deadline) Pump(100);
            Must(pressed, "The test window received Ctrl+C");
            Pump(140);
            Must(notices.Count == 0, "Real keyboard messages alone leave the overlay silent");
            sample = sample with { Sequence = 11, FormatCount = 1 };
            Must(PostMessage(monitor.ListenerHandle, Native.ClipboardUpdate, IntPtr.Zero, IntPtr.Zero), "Post the test clipboard write");
            Pump(140);
            Must(notices.Count == 1 && notices[0] == new ClipboardNotice(NoticeKind.Copied, window), "Windows raw Ctrl+C pairs with the test clipboard write");
            ((TextBlock)owner.Content).Text = "Passed: Windows Ctrl+C reached CopyCue";
            Pump(1100);
        }
        finally
        {
            owner.Close();
            application.Shutdown();
        }
        Console.WriteLine("PASS: real Windows keyboard routing reaches the clipboard gate, copy without a write stays silent, and a fixture write triggers one event.");
    }


    private static void CheckOverlay(string screenshotPath)
    {
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var overlay = new Overlay();
        IntPtr foreground = Native.GetForegroundWindow();
        var notice = new ClipboardNotice(NoticeKind.Copied, foreground);
        var defaultPreferences = new Preferences();
        overlay.Present(notice, defaultPreferences);
        Pump(250);
        AssertOverlayText(overlay, "复制成功", "Copied to clipboard");
        Must(Native.GetForegroundWindow() == foreground, "Overlay leaves focus with the original window");
        var hwnd = new WindowInteropHelper(overlay).Handle;
        Must((Native.GetWindowLong(hwnd, Native.WindowExStyle) & Native.PassiveOverlay) == Native.PassiveOverlay, "Overlay has no-activate, tool-window and pass-through styles");
        Must(GetWindowRect(hwnd, out var actual), "Read actual overlay dimensions");
        var monitor = new Native.MonitorInfo { Size = Marshal.SizeOf<Native.MonitorInfo>() };
        Must(Native.GetMonitorInfo(Native.MonitorFromWindow(foreground, 2), ref monitor), "Resolve original window monitor");
        Must(actual.Top >= monitor.Work.Top && actual.Bottom <= monitor.Work.Bottom, "Overlay stays above the taskbar");
        var visual = (Grid)overlay.Content;
        var bitmap = new RenderTargetBitmap((int)overlay.Width, (int)overlay.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var image = File.Create(screenshotPath)) png.Save(image);
        overlay.Present(notice, defaultPreferences with { Language = Language.English });
        Pump(120);
        AssertOverlayText(overlay, "Copied to clipboard", null);
        overlay.Present(notice, defaultPreferences with { Language = Language.Chinese, Duration = 800 });
        Pump(100);
        AssertOverlayText(overlay, "复制成功", null);
        Pump(850);
        Must(!overlay.IsVisible, "Refreshed overlay times out without stacking");
        overlay.Close();
        application.Shutdown();
        Console.WriteLine("PASS: interactive desktop WPF overlay, real work-area bounds, focus and window styles, three language settings, repeat refresh and hide timing.");
    }

    private static void AssertOverlayText(Overlay overlay, string expectedTitle, string? expectedSubtitle)
    {
        var card = (Border)((Grid)overlay.Content).Children[0];
        var row = (StackPanel)card.Child;
        var labels = (StackPanel)row.Children[1];
        var title = (TextBlock)labels.Children[0];
        var subtitle = (TextBlock)labels.Children[1];
        string expectedAccessibleText = expectedSubtitle is null ? expectedTitle : $"{expectedTitle} / {expectedSubtitle}";
        Must(title.Text == expectedTitle && AutomationProperties.GetName(card) == expectedAccessibleText, $"Title text: {expectedTitle}");
        Must(expectedSubtitle is null ? subtitle.Visibility == Visibility.Collapsed : subtitle.Text == expectedSubtitle && subtitle.IsVisible,
            $"Subtitle: {expectedSubtitle ?? "hidden"}");
    }

    private static void CopyChord(ClipboardMonitor monitor, IntPtr owner)
    {
        int time = Environment.TickCount;
        monitor.ObserveKey(new Native.RawKeyboard { VirtualKey = 0x11 }, time, owner);
        monitor.ObserveKey(new Native.RawKeyboard { VirtualKey = 'C' }, time, owner);
        monitor.ObserveKey(new Native.RawKeyboard { VirtualKey = 0x11, Flags = 1 }, time, owner);
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Must(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException(check);
    }

    private static void IsolateClipboard()
    {
        // A window station has its own clipboard. Process exit releases the station and desktop handles.
        IntPtr station = CreateWindowStation($"CopyCueCheck_{Environment.ProcessId}", 1, 0x02000000, IntPtr.Zero);
        if (station == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Create a private window station");
        if (!SetProcessWindowStation(station)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Attach to the private window station");
        IntPtr desktop = CreateDesktop("CopyCueCheck", IntPtr.Zero, IntPtr.Zero, 0, 0x02000000, IntPtr.Zero);
        if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Attach the test thread to the private desktop");
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowStationW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowStation(string name, uint flags, uint desiredAccess, IntPtr securityAttributes);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWindowStation(IntPtr windowStation);

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr modes, uint flags, uint access, IntPtr securityAttributes);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadDesktop(IntPtr desktop);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Native.Rect rect);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetRegisteredRawInputDevices(out Native.RawInputDevice device, ref uint deviceCount, uint size);

}
