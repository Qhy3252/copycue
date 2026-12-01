using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

namespace CopyCue;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var instance = new Mutex(true, @"Local\CopyCue.1F454802-AA49-40C6-A355-B48F26B353F3", out bool first);
        if (!first) return;

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            using var tray = new CopyTray(application);
            application.Run();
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
    private Preferences _preferences = PreferenceStore.Load();

    internal CopyTray(Application application)
    {
        _application = application;
        _monitor = new ClipboardMonitor(_preferences.Mode, _preferences.Paused);
        _overlay = new Overlay();
        _monitor.Notified += notice => _overlay.Present(notice, _preferences);
        _artwork = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? (Icon)SystemIcons.Information.Clone();
        _menu = new Forms.ContextMenuStrip();
        _menu.Opening += (_, _) => BuildMenu();
        _icon = new Forms.NotifyIcon { Icon = _artwork, ContextMenuStrip = _menu, Visible = true };
        _icon.DoubleClick += (_, _) => Preview();
        RefreshTooltip();
    }

    private void BuildMenu()
    {
        var previous = _menu.Items.Cast<Forms.ToolStripItem>().ToArray();
        _menu.Items.Clear();
        foreach (var item in previous) item.Dispose();

        _menu.Items.Add(Item(T("重播提示", "Preview animation"), Preview));
        _menu.Items.Add(Item(_preferences.Paused ? T("恢复提示", "Resume") : T("暂停提示", "Pause"),
            () => Apply(_preferences with { Paused = !_preferences.Paused }), _preferences.Paused));
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(Menu(T("触发方式", "Trigger"),
            Item(T("复制快捷键 (Ctrl+C)", "Copy shortcut (Ctrl+C)"), () => Apply(_preferences with { Mode = DetectionMode.Shortcut }), _preferences.Mode == DetectionMode.Shortcut),
            Item(T("所有剪贴板写入", "All clipboard writes"), () => Apply(_preferences with { Mode = DetectionMode.AllWrites }), _preferences.Mode == DetectionMode.AllWrites)));
        _menu.Items.Add(Menu(T("显示位置", "Position"),
            CornerItem(Corner.BottomRight, "右下", "Bottom right"), CornerItem(Corner.BottomLeft, "左下", "Bottom left"),
            CornerItem(Corner.TopRight, "右上", "Top right"), CornerItem(Corner.TopLeft, "左上", "Top left")));
        _menu.Items.Add(Menu(T("显示时长", "Duration"),
            DurationItem(800, "0.8"), DurationItem(1200, "1.2"), DurationItem(2000, "2.0")));
        _menu.Items.Add(Menu(T("语言", "Language"),
            LanguageItem(Language.Both, "双语 / Bilingual"), LanguageItem(Language.Chinese, "简体中文"), LanguageItem(Language.English, "English")));
        bool startupEnabled = ReadStartupSetting();
        _menu.Items.Add(Item(T("登录后启动", "Start at sign-in"), () => ChangeStartup(!startupEnabled), startupEnabled));
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(Item(T("退出", "Exit"), () => _application.Shutdown()));
    }

    private Forms.ToolStripMenuItem CornerItem(Corner corner, string chinese, string english) =>
        Item(T(chinese, english), () => Apply(_preferences with { Corner = corner }), _preferences.Corner == corner);

    private Forms.ToolStripMenuItem DurationItem(int millis, string seconds) =>
        Item(_preferences.Language == Language.Chinese ? $"{seconds} 秒" : $"{seconds} s",
            () => Apply(_preferences with { Duration = millis }), _preferences.Duration == millis);

    private Forms.ToolStripMenuItem LanguageItem(Language language, string label) =>
        Item(label, () => Apply(_preferences with { Language = language }), _preferences.Language == language);

    private static Forms.ToolStripMenuItem Item(string title, Action action, bool isChecked = false)
    {
        var item = new Forms.ToolStripMenuItem(title) { Checked = isChecked };
        item.Click += (_, _) => action();
        return item;
    }

    private static Forms.ToolStripMenuItem Menu(string title, params Forms.ToolStripItem[] children)
    {
        var item = new Forms.ToolStripMenuItem(title);
        item.DropDownItems.AddRange(children);
        return item;
    }

    private string T(string chinese, string english) => _preferences.Text(chinese, english);

    private void Preview()
    {
        var kind = _preferences.Mode == DetectionMode.Shortcut ? NoticeKind.Copied : NoticeKind.ClipboardUpdated;
        _overlay.Present(new ClipboardNotice(kind, Native.GetForegroundWindow()), _preferences, replay: true);
    }

    private void Apply(Preferences next)
    {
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
