using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace CopyCue;

internal sealed partial class TrayPanel : Window
{
    private readonly List<Action> _refreshChoices = [];
    private readonly Action<Preferences> _apply;
    private Preferences _preferences = new();
    private bool _startsAtSignIn;

    internal TrayPanel(Action<Preferences> apply, Action<bool> changeStartup, Action preview, Action exit)
    {
        _apply = apply;
        InitializeComponent();
        AddPosition(Corner.TopLeft, "左上", "Top left");
        AddPosition(Corner.UpperCenter, "中上", "Upper center");
        AddPosition(Corner.TopRight, "右上", "Top right");
        Positions.Children.Add(new Grid());
        AddPosition(Corner.Center, "正中", "Center");
        Positions.Children.Add(new Grid());
        AddPosition(Corner.BottomLeft, "左下", "Bottom left");
        AddPosition(Corner.LowerCenter, "中下", "Lower center");
        AddPosition(Corner.BottomRight, "右下", "Bottom right");

        AddChoice(Sizes, "size", () => T("紧凑", "Compact"), p => p.Size == NoticeSize.Compact, p => p with { Size = NoticeSize.Compact });
        AddChoice(Sizes, "size", () => T("标准", "Standard"), p => p.Size == NoticeSize.Standard, p => p with { Size = NoticeSize.Standard });
        AddChoice(Sizes, "size", () => T("大号", "Large"), p => p.Size == NoticeSize.Large, p => p with { Size = NoticeSize.Large });
        foreach ((int duration, string seconds) in new[] { (400, "0.4"), (600, "0.6"), (800, "0.8"), (1200, "1.2"), (2000, "2.0") })
            AddChoice(Durations, "duration", () => _preferences.Language == CopyCue.Language.Chinese ? $"{seconds} 秒" : $"{seconds} s",
                p => p.Duration == duration, p => p with { Duration = duration });

        AddChoice(TriggerChoices, "trigger", () => T("复制快捷键", "Ctrl+C"), p => p.Mode == DetectionMode.Shortcut, p => p with { Mode = DetectionMode.Shortcut });
        AddChoice(TriggerChoices, "trigger", () => T("全部写入", "All writes"), p => p.Mode == DetectionMode.AllWrites, p => p with { Mode = DetectionMode.AllWrites });
        AddLanguage(CopyCue.Language.Both, "双语 / Bilingual");
        AddLanguage(CopyCue.Language.Chinese, "简体中文");
        AddLanguage(CopyCue.Language.English, "English");

        Preview.Click += (_, _) => preview();
        Pause.Click += (_, _) => _apply(_preferences with { Paused = !_preferences.Paused });
        StartAtSignIn.Click += (_, _) => changeStartup(!_startsAtSignIn);
        Exit.Click += (_, _) => exit();
        ClosePanel.Click += (_, _) => Hide();
        Deactivated += (_, _) => Hide();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Hide();
        };
        SourceInitialized += (_, _) =>
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(handle, Native.WindowExStyle, Native.GetWindowLong(handle, Native.WindowExStyle) | 0x00000080);
        };
    }

    internal void Refresh(Preferences preferences, bool startsAtSignIn)
    {
        _preferences = preferences;
        _startsAtSignIn = startsAtSignIn;
        ProductTitle.Text = T("复制回执", "CopyCue");
        StatusText.Text = preferences.Paused ? T("已暂停", "Paused") : T("运行中", "Active");
        StatusPill.SetResourceReference(BackgroundProperty, preferences.Paused ? "PanelWell" : "PanelSelection");
        StatusText.SetResourceReference(ForegroundProperty, preferences.Paused ? "PanelMuted" : "PanelAccent");
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, preferences.Paused ? "PanelMuted" : "PanelAccent");
        PositionLabel.Text = T("提示位置", "Position");
        SizeLabel.Text = T("提示大小", "Size");
        DurationLabel.Text = T("显示时长", "Duration");
        TriggerLabel.Text = T("触发方式", "Trigger");
        LanguageLabel.Text = T("语言", "Language");
        StartAtSignIn.Content = T("登录后启动", "Start at sign-in");
        StartAtSignIn.IsChecked = startsAtSignIn;
        Preview.Content = T("试播", "Preview");
        Pause.Content = preferences.Paused ? T("恢复", "Resume") : T("暂停", "Pause");
        Exit.Content = T("退出", "Exit");
        ClosePanel.ToolTip = T("关闭面板", "Close panel");
        AutomationProperties.SetName(ClosePanel, (string)ClosePanel.ToolTip);
        foreach (Action refresh in _refreshChoices) refresh();
    }

    internal void OpenAtCursor()
    {
        ApplyTheme();
        Native.GetCursorPos(out var cursor);
        IntPtr monitor = Native.MonitorFromPoint(cursor, 2);
        var info = new Native.MonitorInfo { Size = Marshal.SizeOf<Native.MonitorInfo>() };
        bool hasWorkArea = Native.GetMonitorInfo(monitor, ref info);
        IntPtr handle = new WindowInteropHelper(this).EnsureHandle();

        if (hasWorkArea && monitor != Native.MonitorFromWindow(handle, 2))
            Native.SetWindowPos(handle, IntPtr.Zero, cursor.X, cursor.Y, 0, 0, Native.MoveWithoutActivation);

        double scale = Math.Max(96u, Native.GetDpiForWindow(handle)) / 96.0;
        if (hasWorkArea)
        {
            Width = Math.Min(432, info.Work.Width / scale);
            PanelScroll.MaxHeight = Math.Max(80, info.Work.Height / scale - 28);
        }
        Opacity = 0;
        if (!IsVisible) Show();
        UpdateLayout();
        if (hasWorkArea)
        {
            int width = (int)Math.Ceiling(ActualWidth * scale);
            int height = (int)Math.Ceiling(ActualHeight * scale);
            int left = Math.Clamp(cursor.X - width + 18, info.Work.Left, Math.Max(info.Work.Left, info.Work.Right - width));
            int top = Math.Clamp(cursor.Y - height + 7, info.Work.Top, Math.Max(info.Work.Top, info.Work.Bottom - height));
            Native.SetWindowPos(handle, IntPtr.Zero, left, top, 0, 0, Native.MoveWithoutActivation);
        }
        Opacity = 1;
        Activate();
        Preview.Focus();
    }

    private string T(string chinese, string english) => _preferences.Text(chinese, english);

    private void AddPosition(Corner corner, string chinese, string english) =>
        AddChoice(Positions, "position", () => T(chinese, english), p => p.Corner == corner, p => p with { Corner = corner });

    private void AddLanguage(CopyCue.Language language, string label) =>
        AddChoice(Languages, "language", () => label, p => p.Language == language, p => p with { Language = language });

    private void AddChoice(Panel row, string group, Func<string> caption, Predicate<Preferences> selected, Func<Preferences, Preferences> change)
    {
        var label = new TextBlock { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var choice = new RadioButton { GroupName = group, Style = (Style)FindResource("Choice"), Content = label };
        choice.Click += (_, _) => _apply(change(_preferences));
        _refreshChoices.Add(() =>
        {
            label.Text = caption();
            choice.ToolTip = label.Text;
            AutomationProperties.SetName(choice, label.Text);
            choice.IsChecked = selected(_preferences);
        });
        row.Children.Add(choice);
    }

    private void ApplyTheme()
    {
        bool light = !Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1), 0);
        SetBrush("PanelBackground", SystemColors.WindowBrush, light ? 0xFAFDFB : 0x18241F);
        SetBrush("PanelText", SystemColors.WindowTextBrush, light ? 0x20332A : 0xECFAF3);
        SetBrush("PanelMuted", SystemColors.WindowTextBrush, light ? 0x52665C : 0xB1C6BC);
        SetBrush("PanelWell", SystemColors.WindowBrush, light ? 0xF0F5F2 : 0x213129);
        SetBrush("PanelLine", SystemColors.WindowTextBrush, light ? 0xDAE6DF : 0x3B5045);
        SetBrush("PanelHover", SystemColors.ControlBrush, light ? 0xE2ECE6 : 0x364D40);
        SetBrush("PanelSelection", SystemColors.HighlightBrush, light ? 0xD6F0E3 : 0x2A4B3C);
        SetBrush("PanelAccent", SystemColors.HighlightTextBrush, light ? 0x14654D : 0xA3E7C9);
    }

    private void SetBrush(string name, Brush highContrast, int rgb)
    {
        if (SystemParameters.HighContrast)
        {
            Resources[name] = highContrast;
            return;
        }
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        Resources[name] = brush;
    }
}
