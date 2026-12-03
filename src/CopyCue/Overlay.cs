using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CopyCue;

internal readonly record struct OverlayPosition(int X, int Y, int Width, int Height)
{
    internal static OverlayPosition InWorkArea(Native.Rect area, double scale, Corner corner, double width, double height)
    {
        int pixelWidth = (int)Math.Ceiling(width * scale);
        int pixelHeight = (int)Math.Ceiling(height * scale);
        int inset = (int)Math.Round(14 * scale);
        bool right = corner is Corner.BottomRight or Corner.TopRight;
        bool bottom = corner is Corner.BottomRight or Corner.BottomLeft;
        if (corner is Corner.Center or Corner.UpperCenter or Corner.LowerCenter)
        {
            double row = corner switch { Corner.UpperCenter => 0.25, Corner.LowerCenter => 0.75, _ => 0.5 };
            int x = area.Left + (area.Width - pixelWidth) / 2;
            int y = area.Top + (int)Math.Round(area.Height * row - pixelHeight / 2.0);
            return new OverlayPosition(Math.Max(x, area.Left), Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - pixelHeight)), pixelWidth, pixelHeight);
        }
        return new OverlayPosition(
            right ? Math.Max(area.Left, area.Right - pixelWidth - inset) : area.Left + inset,
            bottom ? Math.Max(area.Top, area.Bottom - pixelHeight - inset) : area.Top + inset,
            pixelWidth, pixelHeight);
    }
}

internal readonly record struct NoticeDimensions(double Width, double Height, double Icon, double Title, double Subtitle)
{
    internal static NoticeDimensions For(NoticeSize size) => size switch
    {
        NoticeSize.Compact => new(232, 62, 38, 14, 12),
        NoticeSize.Large => new(288, 88, 64, 17, 13),
        _ => new(258, 74, 50, 15, 12)
    };
}

internal sealed class Overlay : Window
{
    private const double Travel = 12;
    private readonly Border _card;
    private readonly Border _iconBackground;
    private readonly Path _check;
    private readonly Viewbox _glyph;
    private readonly TextBlock _title;
    private readonly TextBlock _subtitle;
    private readonly TranslateTransform _translation = new();
    private readonly DispatcherTimer _hide = new(DispatcherPriority.Normal);
    private NoticeKind? _currentKind;
    private (Corner Corner, NoticeSize Size) _layout;

    internal Overlay()
    {
        Title = "CopyCue · 复制回执";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        UseLayoutRounding = true;

        _check = new Path
        {
            Data = Geometry.Parse("M 2,7 L 6,11 L 14,3"), StrokeThickness = 1.9,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        _glyph = new Viewbox { Child = _check, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _iconBackground = new Border { Child = _glyph };
        _title = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold };
        _subtitle = new TextBlock { FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        labels.Children.Add(_title);
        labels.Children.Add(_subtitle);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_iconBackground);
        row.Children.Add(labels);
        _card = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 0, 12, 0), BorderThickness = new Thickness(1),
            RenderTransform = _translation, Child = row
        };
        Content = new Grid { Children = { _card } };
        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(hwnd, Native.WindowExStyle, Native.GetWindowLong(hwnd, Native.WindowExStyle) | Native.PassiveOverlay);
        };
        _hide.Tick += (_, _) => Clear();
    }

    internal void Present(ClipboardNotice notice, Preferences preferences, bool replay = false)
    {
        var layout = (preferences.Corner, preferences.Size);
        bool refresh = IsVisible && !replay && _currentKind == notice.Kind && _layout == layout;
        _currentKind = notice.Kind;
        _layout = layout;
        _hide.Stop();
        (string chinese, string english) = notice.Kind switch
        {
            NoticeKind.ClipboardUpdated => ("剪贴板已更新", "Clipboard updated"),
            NoticeKind.Started => ("复制回执已启动", "CopyCue is running"),
            NoticeKind.Paused => ("复制回执已暂停", "CopyCue is paused"),
            _ => ("复制成功", "Copied to clipboard")
        };
        _check.Data = Geometry.Parse(notice.Kind == NoticeKind.Paused ? "M 4,3 L 4,11 M 10,3 L 10,11" : "M 2,7 L 6,11 L 14,3");
        var dimensions = NoticeDimensions.For(preferences.Size);
        _card.Width = dimensions.Width;
        _card.Height = dimensions.Height;
        Width = dimensions.Width + 2 * Travel;
        Height = dimensions.Height + 2 * Travel;
        _iconBackground.Width = _iconBackground.Height = dimensions.Icon;
        _iconBackground.CornerRadius = new CornerRadius(dimensions.Icon / 2);
        _glyph.Width = dimensions.Icon * 0.48;
        _glyph.Height = dimensions.Icon * 0.42;
        _title.FontSize = dimensions.Title;
        _subtitle.FontSize = dimensions.Subtitle;
        bool englishTitle = preferences.Language == CopyCue.Language.English;
        _title.Text = englishTitle ? english : chinese;
        _title.Language = XmlLanguage.GetLanguage(englishTitle ? "en-US" : "zh-CN");
        _subtitle.Text = english;
        _subtitle.Language = XmlLanguage.GetLanguage("en-US");
        _subtitle.Visibility = preferences.Language == CopyCue.Language.Both ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_card, preferences.Text(chinese, english));
        ApplyColors();

        bool animate = SystemParameters.ClientAreaAnimation;
        bool vertical = preferences.Corner is Corner.Center or Corner.UpperCenter or Corner.LowerCenter;
        double distance = preferences.Corner is Corner.TopLeft or Corner.BottomLeft or Corner.UpperCenter ? -Travel : Travel;
        var direction = vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        double currentOpacity = refresh ? _card.Opacity : 0;
        _card.BeginAnimation(OpacityProperty, null);
        _translation.BeginAnimation(TranslateTransform.XProperty, null);
        _translation.BeginAnimation(TranslateTransform.YProperty, null);
        _card.Opacity = animate ? currentOpacity : 1;
        _translation.X = animate && !refresh && !vertical ? distance : 0;
        _translation.Y = animate && !refresh && vertical ? distance : 0;
        MoveTo(notice.Window, preferences.Corner);
        if (!IsVisible)
        {
            Show();
            MoveTo(notice.Window, preferences.Corner);
        }

        if (animate)
        {
            int entry = Math.Min(refresh ? 80 : 160, preferences.Duration / 4);
            int beforeExit = preferences.Duration - Math.Min(190, preferences.Duration / 4);
            var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
            _card.BeginAnimation(OpacityProperty, Timeline(currentOpacity, 1, 0, entry, beforeExit, preferences.Duration, easeOut));
            if (!refresh)
            {
                _translation.BeginAnimation(direction, Timeline(distance, 0, distance / 4, entry, beforeExit, preferences.Duration, easeOut));
            }
        }

        _hide.Interval = TimeSpan.FromMilliseconds(preferences.Duration);
        _hide.Start();
    }

    internal void Clear()
    {
        _hide.Stop();
        Hide();
        _card.BeginAnimation(OpacityProperty, null);
        _translation.BeginAnimation(TranslateTransform.XProperty, null);
        _translation.BeginAnimation(TranslateTransform.YProperty, null);
    }

    private static DoubleAnimationUsingKeyFrames Timeline(double start, double hold, double end, int enterAt, int exitAt, int endAt, IEasingFunction ease)
    {
        return new DoubleAnimationUsingKeyFrames
        {
            KeyFrames =
            {
                new LinearDoubleKeyFrame(start, At(0)),
                new EasingDoubleKeyFrame(hold, At(enterAt), ease),
                new LinearDoubleKeyFrame(hold, At(exitAt)),
                new LinearDoubleKeyFrame(end, At(endAt))
            }
        };
    }

    private static KeyTime At(int milliseconds) => KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(milliseconds));

    private void MoveTo(IntPtr referenceWindow, Corner corner)
    {
        IntPtr hwnd = new WindowInteropHelper(this).EnsureHandle();
        IntPtr monitor = Native.MonitorFromWindow(referenceWindow, 2);
        if (monitor == IntPtr.Zero) monitor = Native.MonitorFromWindow(IntPtr.Zero, 1);
        var info = new Native.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MonitorInfo>() };
        if (!Native.GetMonitorInfo(monitor, ref info)) return;

        if (Native.MonitorFromWindow(hwnd, 2) != monitor)
        {
            // Move to the display first so Windows updates the window DPI before calculating the final position.
            Native.SetWindowPos(hwnd, Native.Topmost, info.Work.Left + info.Work.Width / 2, info.Work.Top + info.Work.Height / 2,
                0, 0, Native.NoActivatePosition | 0x0001);
        }

        double scale = Math.Max(96u, Native.GetDpiForWindow(hwnd)) / 96.0;
        OverlayPosition position = OverlayPosition.InWorkArea(info.Work, scale, corner, Width, Height);
        Native.SetWindowPos(hwnd, Native.Topmost, position.X, position.Y,
            position.Width, position.Height, Native.NoActivatePosition);
    }

    private void ApplyColors()
    {
        if (SystemParameters.HighContrast)
        {
            _card.Background = SystemColors.WindowBrush;
            _card.BorderBrush = SystemColors.WindowTextBrush;
            _iconBackground.Background = SystemColors.HighlightBrush;
            _check.Stroke = SystemColors.HighlightTextBrush;
            _title.Foreground = _subtitle.Foreground = SystemColors.WindowTextBrush;
            return;
        }

        bool light = !Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1), 0);
        _card.Background = Brush(light ? 0xFBFFFD : 0x1E2925);
        _card.BorderBrush = Brush(light ? 0xD5E6DF : 0x3C5147);
        _iconBackground.Background = Brush(light ? 0xD7F1E5 : 0x29483C);
        _check.Stroke = Brush(light ? 0x14654D : 0xA3E7C9);
        _title.Foreground = Brush(light ? 0x18322A : 0xECFAF3);
        _subtitle.Foreground = Brush(light ? 0x52635C : 0xB9CDC3);
    }

    private static SolidColorBrush Brush(int rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }
}
