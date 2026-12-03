using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Security;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace CopyCue;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var activation = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CopyCue.Launch.1F454802-AA49-40C6-A355-B48F26B353F3");
        using var instance = new Mutex(true, @"Local\CopyCue.1F454802-AA49-40C6-A355-B48F26B353F3", out bool first);
        if (!first)
        {
            activation.Set();
            return;
        }

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            using var tray = new CopyTray(application);
            RegisteredWaitHandle repeatedLaunch = ThreadPool.RegisterWaitForSingleObject(activation, (_, _) =>
            {
                if (!application.Dispatcher.HasShutdownStarted)
                    application.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(tray.ShowLaunch));
            }, null, Timeout.Infinite, executeOnlyOnce: false);
            try
            {
                application.Dispatcher.InvokeAsync(tray.ShowLaunch, DispatcherPriority.Normal);
                application.Run();
            }
            finally { repeatedLaunch.Unregister(null); }
        }
        catch (Win32Exception exception)
        {
            Forms.MessageBox.Show($"复制回执启动失败 / CopyCue could not start.\n\n{exception.Message}",
                "CopyCue", Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Error);
        }
        finally
        {
            instance.ReleaseMutex();
        }
    }
}

internal sealed class CopyTray : IDisposable
{
    private readonly Application _application;
    private readonly Overlay _overlay;
    private readonly ClipboardMonitor _monitor;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.NotifyIcon _icon;
    private readonly Icon _artwork;
    private readonly TrayPanel _panel;
    private Preferences _preferences = PreferenceStore.Load();

    internal CopyTray(Application application)
    {
        _application = application;
        _monitor = new ClipboardMonitor(_preferences.Mode, _preferences.Paused);
        _overlay = new Overlay();
        _monitor.Notified += notice => _overlay.Present(notice, _preferences);
        _artwork = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? (Icon)SystemIcons.Information.Clone();
        _menu = new Forms.ContextMenuStrip();
        // The tray menu routes pointer and keyboard activation through the same shell event.
        _menu.Items.Add(new Forms.ToolStripMenuItem("CopyCue"));
        _menu.Opening += (_, e) =>
        {
            e.Cancel = true;
            _application.Dispatcher.InvokeAsync(OpenPanel, DispatcherPriority.Input);
        };
        _panel = new TrayPanel(Apply, ChangeStartup, Preview, _application.Shutdown);
        _icon = new Forms.NotifyIcon { Icon = _artwork, ContextMenuStrip = _menu, Visible = true };
        _icon.MouseDoubleClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Preview(); };
        RefreshTooltip();
    }

    private void OpenPanel()
    {
        _panel.Refresh(_preferences, ReadStartupSetting());
        _panel.OpenAtCursor();
    }

    internal void ShowLaunch()
    {
        var kind = _preferences.Paused ? NoticeKind.Paused : NoticeKind.Started;
        _overlay.Present(new ClipboardNotice(kind, Native.GetForegroundWindow()),
            _preferences with { Duration = Math.Max(1000, _preferences.Duration) }, replay: true);
    }

    private string T(string chinese, string english) => _preferences.Text(chinese, english);

    private void Preview()
    {
        var kind = _preferences.Mode == DetectionMode.Shortcut ? NoticeKind.Copied : NoticeKind.ClipboardUpdated;
        _overlay.Present(new ClipboardNotice(kind, Native.GetForegroundWindow()), _preferences, replay: true);
    }

    private void Apply(Preferences next)
    {
        if (next == _preferences) return;
        bool reconfigure = next.Mode != _preferences.Mode || next.Paused != _preferences.Paused;
        try
        {
            if (reconfigure) _monitor.Configure(next.Mode, next.Paused);
            try
            {
                PreferenceStore.Save(next);
            }
            catch (Exception exception) when (IsSettingsError(exception))
            {
                if (reconfigure) _monitor.Configure(_preferences.Mode, _preferences.Paused);
                throw;
            }
            _preferences = next;
            if (reconfigure) _overlay.Clear();
            RefreshTooltip();
        }
        catch (Exception exception) when (IsSettingsError(exception))
        {
            SettingsError(exception);
        }
        finally { _panel.Refresh(_preferences, ReadStartupSetting()); }
    }

    private void RefreshTooltip()
    {
        _icon.Text = _preferences.Paused ? T("复制回执（已暂停）", "CopyCue (paused)") : T("复制回执", "CopyCue");
    }

    private static bool ReadStartupSetting()
    {
        try { return StartupEntry.IsEnabled(); }
        catch (Exception exception) when (IsSettingsError(exception)) { return false; }
    }

    private void ChangeStartup(bool enabled)
    {
        try { StartupEntry.SetEnabled(enabled); }
        catch (Exception exception) when (IsSettingsError(exception)) { SettingsError(exception); }
        finally { _panel.Refresh(_preferences, ReadStartupSetting()); }
    }

    private static bool IsSettingsError(Exception exception) => exception is IOException or UnauthorizedAccessException or SecurityException or Win32Exception;

    private void SettingsError(Exception exception)
    {
        Forms.MessageBox.Show($"{T("无法保存设置。", "Could not save the setting.")}\n\n{exception.Message}",
            "CopyCue", Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Warning);
    }

    public void Dispose()
    {
        _monitor.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _artwork.Dispose();
    }
}
