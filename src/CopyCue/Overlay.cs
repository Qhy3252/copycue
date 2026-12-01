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
        return new OverlayPosition(
            right ? Math.Max(area.Left, area.Right - pixelWidth - inset) : area.Left + inset,
            bottom ? Math.Max(area.Top, area.Bottom - pixelHeight - inset) : area.Top + inset,
            pixelWidth, pixelHeight);
    }
}

internal sealed class Overlay : Window
{
    private const double CardWidth = 212;
    private const double CardHeight = 58;
    private const double Travel = 16;
    private readonly Border _card;
    private readonly Border _iconBackground;
    private readonly Path _check;
    private readonly TextBlock _title;
    private readonly TextBlock _subtitle;
    private readonly TranslateTransform _translation = new();
    private readonly DispatcherTimer _hide = new(DispatcherPriority.Normal);

    internal Overlay()
    {
        Title = "CopyCue · 复制回执";
        Width = CardWidth + Travel * 2;
        Height = CardHeight;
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
        _iconBackground = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Child = _check };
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
            Width = CardWidth, Height = CardHeight,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(12), Padding = new Thickness(11, 0, 11, 0), BorderThickness = new Thickness(1),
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
        bool refresh = IsVisible && !replay;
        _hide.Stop();
        string chinese = notice.Kind == NoticeKind.Copied ? "复制成功" : "剪贴板已更新";
        string english = notice.Kind == NoticeKind.Copied ? "Copied to clipboard" : "Clipboard updated";
        bool englishTitle = preferences.Language == CopyCue.Language.English;
        _title.Text = englishTitle ? english : chinese;
        _title.Language = XmlLanguage.GetLanguage(englishTitle ? "en-US" : "zh-CN");
        _subtitle.Text = english;
        _subtitle.Language = XmlLanguage.GetLanguage("en-US");
        _subtitle.Visibility = preferences.Language == CopyCue.Language.Both ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_card, preferences.Text(chinese, english));
        ApplyColors();

        bool animate = SystemParameters.ClientAreaAnimation;
        double distance = preferences.Corner is Corner.BottomRight or Corner.TopRight ? Travel : -Travel;
        double currentOpacity = refresh ? _card.Opacity : 0;
        _card.BeginAnimation(OpacityProperty, null);
        _translation.BeginAnimation(TranslateTransform.XProperty, null);
        _card.Opacity = animate ? currentOpacity : 1;
        _translation.X = animate && !refresh ? distance : 0;
        MoveTo(notice.Window, preferences.Corner);
        if (!IsVisible)
        {
            Show();
            MoveTo(notice.Window, preferences.Corner);
        }

        if (animate)
        {
            int entry = refresh ? 80 : 160;
            int beforeExit = preferences.Duration - 190;
            var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
            _card.BeginAnimation(OpacityProperty, Timeline(currentOpacity, 1, 0, entry, beforeExit, preferences.Duration, easeOut));
            if (!refresh)
            {
                _translation.BeginAnimation(TranslateTransform.XProperty, Timeline(distance, 0, distance / 4, entry, beforeExit, preferences.Duration, easeOut));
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
        int travelPixels = (int)Math.Round(Travel * scale);
        bool right = corner is Corner.BottomRight or Corner.TopRight;
        Native.SetWindowPos(hwnd, Native.Topmost, position.X + (right ? travelPixels : -travelPixels), position.Y,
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
