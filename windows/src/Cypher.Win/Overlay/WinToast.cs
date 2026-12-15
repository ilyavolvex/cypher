using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Overlay;

namespace Cypher.Win.Overlay;

/// <summary>
/// A short message just above the pill's place, in the pill's look (fill, edge, radius, shadow,
/// the mark on the left), at most two lines of white text. Never takes focus; clicks pass through
/// unless the message has an action. Mac counterpart: <c>Toast.swift</c>.
/// </summary>
/// <remarks>Created once and reused; a new message replaces the one on screen.</remarks>
public sealed class WinToast : IToast
{
    /// <summary>
    /// The Windows counterpart of the Mac's 13 pt medium system font: Segoe UI Variable (Windows
    /// 11), falling back to Segoe UI on Windows 10, which then draws its nearest weight.
    /// </summary>
    private static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");

    private readonly Window _window;
    private readonly nint _handle;
    private readonly Grid _root = new();
    private readonly SurfaceVisual _surface = new();
    private readonly TextBlock _text = new()
    {
        FontFamily = Font,
        FontSize = ToastLayout.FontSize,
        FontWeight = FontWeights.Medium,
        Foreground = Brushes.White,
        TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly DispatcherTimer _timer = new();
    private Action? _onClick;

    public WinToast()
    {
        // The Mac's line spacing of 1 on top of the font's own line height.
        _text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _text.LineHeight = Math.Ceiling(Font.LineSpacing * ToastLayout.FontSize) + ToastLayout.LineSpacing;
        TextOptions.SetTextFormattingMode(_text, TextFormattingMode.Display);
        _root.Children.Add(_surface);
        _root.Children.Add(_text);
        _window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Focusable = false,
            Content = _root,
            Title = "Cypher message",
        };
        _window.SourceInitialized += (_, _) => OverlayNative.MakeOverlay(new WindowInteropHelper(_window).Handle, clickThrough: true);
        _handle = new WindowInteropHelper(_window).EnsureHandle();
        _root.MouseLeftButtonUp += (_, _) =>
        {
            var action = _onClick;
            Dismiss();
            action?.Invoke();
        };
        _timer.Tick += (_, _) => FadeOut();
    }

    public void Show(string message, Action? onClick = null)
    {
        _timer.Stop();
        _onClick = onClick;
        // Clickable only when there is somewhere to go; otherwise clicks fall through.
        OverlayNative.MakeOverlay(_handle, clickThrough: onClick is null);
        _root.IsHitTestVisible = onClick is not null;
        _root.Cursor = onClick is null ? null : System.Windows.Input.Cursors.Hand;

        var (work, scale) = OverlayNative.ActiveMonitor();
        _text.Text = message;
        double textWidth = ToastLayout.TextWidth(Measure(message));
        _text.Width = textWidth;
        _text.MaxHeight = ToastLayout.MaxLines * _text.LineHeight;
        _text.Measure(new Size(textWidth, double.PositiveInfinity));
        double textHeight = Math.Min(_text.DesiredSize.Height, _text.MaxHeight);

        // Surface size in DIPs, then whole pixels.
        double width = ToastLayout.PaddingLeft + PillMetrics.MarkSize + ToastLayout.MarkGap + textWidth + ToastLayout.PaddingRight;
        double height = Math.Max(ToastLayout.MinHeight, textHeight + 2 * ToastLayout.PaddingVertical);
        int w = (int)PillScene.R(width * scale), h = (int)PillScene.R(height * scale);
        int margin = (int)PillScene.R(ToastLayout.ShadowMargin * scale);
        var rect = OverlayPlacement.ToastWindow(work, scale, w, h);
        _surface.Set(margin, w, h, scale);
        _text.Margin = new Thickness((margin + PillScene.R((ToastLayout.PaddingLeft + PillMetrics.MarkSize + ToastLayout.MarkGap) * scale)) / scale, 0, 0, 0);

        OverlayNative.Place(_handle, rect);
        _root.BeginAnimation(UIElement.OpacityProperty, null);
        _root.Opacity = 0;
        if (!_window.IsVisible) _window.Show();
        OverlayNative.Place(_handle, rect);
        _root.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(ToastLayout.FadeIn)));
        Announce(message);

        _timer.Interval = TimeSpan.FromSeconds(ToastLayout.Duration(message));
        _timer.Start();
    }

    private double Measure(string message) =>
        new FormattedText(message, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(Font, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal), ToastLayout.FontSize,
            Brushes.White, VisualTreeHelper.GetDpi(_text).PixelsPerDip).WidthIncludingTrailingWhitespace;

    private void FadeOut()
    {
        _timer.Stop();
        var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(ToastLayout.FadeOut));
        fade.Completed += (_, _) =>
        {
            // A newer message may have started meanwhile; it reset the opacity animation.
            if (_root.Opacity == 0) _window.Hide();
        };
        _root.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void Dismiss()
    {
        _timer.Stop();
        _onClick = null;
        _root.BeginAnimation(UIElement.OpacityProperty, null);
        _window.Hide();
    }

    /// <summary>
    /// The window never takes focus, so a screen reader would not notice it; the Mac posts a
    /// VoiceOver announcement, here a UI Automation notification (Windows 10 1709 and later).
    /// </summary>
    private void Announce(string message)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(_text);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, message, "CypherMessage");
    }

    /// <summary>The pill's surface at the toast's size, with the mark on the left, drawn in device pixels.</summary>
    private sealed class SurfaceVisual : FrameworkElement
    {
        private Surface? _surface;
        private Segment[] _mark = [];

        public void Set(int margin, int width, int height, double scale)
        {
            _surface = PillScene.BuildSurface(margin, margin, width, height, scale);
            double markSize = PillScene.R(PillMetrics.MarkSize * scale);
            _mark = PillScene.BuildMark(margin + PillScene.R(PillMetrics.MarkX * scale), margin + PillScene.R((height - markSize) / 2), scale, _ => 1);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_surface is null) return;
            SceneDrawing.PushPixels(dc, this);
            SceneDrawing.Surface(dc, _surface);
            SceneDrawing.Mark(dc, _mark);
            dc.Pop();
        }
    }
}
