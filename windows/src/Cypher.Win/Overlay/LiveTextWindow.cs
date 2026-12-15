using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Overlay;

namespace Cypher.Win.Overlay;

/// <summary>
/// The words of the running take, in a read-only frame just above the pill. Same window kind as
/// <see cref="PillWindow"/>: borderless, transparent, topmost, click-through, never activated,
/// not in Alt+Tab or the taskbar, so the app being dictated into keeps the keyboard. States,
/// growth and fades are <see cref="LiveTextModel"/>'s, geometry <see cref="LiveTextLayout"/>'s;
/// this class lays the text out with WPF, counts its lines and draws.
/// </summary>
/// <remarks>
/// The window is sized once per take for the tallest frame (8 lines) and never moves or resizes
/// while the text grows: the surface grows upward inside it. Resizing a layered window on every
/// new line would cost a full UpdateLayeredWindow of a new size each time and can flicker.
/// The window's area is about 450 x 190 DIPs, transparent outside the surface, and frames run
/// only while the height or the opacity changes, so an idle frame costs nothing between updates.
/// </remarks>
public sealed class LiveTextWindow : ILiveText
{
    private static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    private static readonly Brush SettledBrush = Frozen(LiveTextLayout.SettledAlpha);
    private static readonly Brush TentativeBrush = Frozen(LiveTextLayout.TentativeAlpha);

    private readonly Stopwatch _time = Stopwatch.StartNew();
    private readonly LiveTextModel _model = new();
    private readonly Window _window;
    private readonly nint _handle;
    private readonly Grid _root = new();
    private readonly SurfaceVisual _surface = new();
    private readonly Canvas _textHost = new() { ClipToBounds = false };
    private readonly Run _settled = new() { Foreground = SettledBrush };
    private readonly Run _tentative = new() { Foreground = TentativeBrush };
    private readonly TextBlock _text;
    private LiveTextFrame? _frame;
    private (PixelRect WorkArea, double Scale) _monitor;
    private bool _rendering;

    public LiveTextWindow()
    {
        _text = new TextBlock
        {
            FontFamily = Font,
            FontSize = LiveTextLayout.FontSize,
            FontWeight = FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Left,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            LineHeight = LiveTextLayout.LineHeight,
        };
        _text.Inlines.Add(_settled);
        _text.Inlines.Add(_tentative);
        // Ideal, not the toast's Display: Display snaps glyph advances to the monitor's pixels, so
        // the same words could wrap differently at 125 percent than they were measured, and a
        // changing word would nudge every glyph after it. Ideal keeps the layout the same at every DPI.
        TextOptions.SetTextFormattingMode(_text, TextFormattingMode.Ideal);
        _textHost.Children.Add(_text);
        _root.Children.Add(_surface);
        _root.Children.Add(_textHost);
        _window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            // Must be set before the first Show; later changes have no effect.
            ShowActivated = false,
            Topmost = true,
            Focusable = false,
            IsHitTestVisible = false,
            Content = _root,
            Title = "Cypher live text",
        };
        _window.SourceInitialized += (_, _) => OverlayNative.MakeOverlay(new WindowInteropHelper(_window).Handle, clickThrough: true);
        // The HWND now, so the first take does not pay for it.
        _handle = new WindowInteropHelper(_window).EnsureHandle();

        _model.Presented += Present;
        _model.Removed += () =>
        {
            _window.Hide();
            _frame = null;
            _settled.Text = _tentative.Text = "";
        };
    }

    private double Now => _time.Elapsed.TotalSeconds;

    /// <summary>For <c>--screenshots</c>: the window, its frame for this take, and the monitor it was placed on (null frame before the first words).</summary>
    internal (Window Window, LiveTextFrame? Frame, PixelRect WorkArea) Shot => (_window, _frame, _monitor.WorkArea);

    public void Show() => _model.Show();

    /// <summary>About once a second during a take. Lays the text out once and counts its lines; nothing else.</summary>
    public void Update(string settled, string tentative)
    {
        if (!_model.IsActive) return;
        var (s, t) = LiveTextModel.Join(settled ?? "", tentative ?? "");
        if (s.Length == 0 && t.Length == 0 && !_model.IsOnScreen) return;
        // The monitor is chosen with the first words and kept for the take.
        if (_frame is null)
        {
            _monitor = OverlayNative.PillMonitor ?? OverlayNative.ActiveMonitor();
            _frame = LiveTextLayout.Place(_monitor.WorkArea, _monitor.Scale);
        }
        if (_settled.Text != s) _settled.Text = s;
        if (_tentative.Text != t) _tentative.Text = t;
        if (!_model.SetText(s, t, CountLines(_frame), Now)) return;
        Draw(Now);
        StartFrames();
    }

    public void Hide()
    {
        _model.Hide(Now);
        StartFrames();
    }

    /// <summary>
    /// Wrapped lines of the text at the frame's width. With BlockLineHeight every line box is
    /// exactly <see cref="LiveTextLayout.LineHeight"/>, so the height divides into whole lines.
    /// </summary>
    private int CountLines(LiveTextFrame frame)
    {
        _text.Width = TextWidth(frame);
        _text.Measure(new Size(_text.Width, double.PositiveInfinity));
        return Math.Max(1, (int)Math.Round(_text.DesiredSize.Height / LiveTextLayout.LineHeight));
    }

    /// <summary>The text column in DIPs, from the frame's whole pixels, so text and surface agree to the pixel.</summary>
    private static double TextWidth(LiveTextFrame frame) =>
        (frame.SurfaceWidth - 2 * (frame.TextLeft - frame.Margin)) / frame.Scale;

    private void Present()
    {
        if (_frame is not { } frame) return;
        OverlayNative.Place(_handle, frame.Window);
        if (!_window.IsVisible) _window.Show(); // ShowActivated is false: shown without activation
        // Again after showing: moving onto a monitor with another DPI makes WPF apply the
        // WM_DPICHANGED suggested size, which is close to ours but not pixel exact.
        OverlayNative.Place(_handle, frame.Window);
    }

    private void StartFrames()
    {
        if (_rendering || !_model.NeedsFrames(Now)) return;
        CompositionTarget.Rendering += OnRendering;
        _rendering = true;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        double now = Now;
        _model.Frame(now);
        if (_model.IsOnScreen) Draw(now);
        if (_model.NeedsFrames(now)) return;
        CompositionTarget.Rendering -= OnRendering;
        _rendering = false;
    }

    private void Draw(double now)
    {
        if (_frame is not { } frame) return;
        double scale = frame.Scale, height = _model.Height(now);
        _root.Opacity = _model.Opacity(now);
        _surface.Set(frame, height);

        // The last line's bottom stays on the frame's fixed text bottom; older lines run upward
        // and are clipped at the top padding of the surface as it is right now.
        double bottom = frame.TextBottom / scale, top = frame.TextTop(height) / scale;
        int lines = Math.Max(1, _model.Lines);
        Canvas.SetLeft(_text, frame.TextLeft / scale);
        Canvas.SetTop(_text, bottom - lines * LiveTextLayout.LineHeight);
        if (_model.Overflowing)
        {
            // Cut-off lines leave under a fade, so the top edge reads as "more above", not as clipped glyphs.
            Clip(top, bottom, frame);
            _textHost.OpacityMask = Fade(top, top + LiveTextLayout.TopFade);
        }
        else if (_model.Growing(now))
        {
            // The line coming in shows through the top padding, fading in, inside the edge ring.
            double inner = (frame.Surface(height).Y + Math.Max(1, PillScene.R(scale))) / scale;
            Clip(inner, bottom, frame);
            _textHost.OpacityMask = Fade(inner, top);
        }
        else
        {
            Clip(top, bottom, frame);
            _textHost.OpacityMask = null;
        }
    }

    private void Clip(double top, double bottom, LiveTextFrame frame) =>
        _textHost.Clip = new RectangleGeometry(new Rect(0, top, frame.Window.Width / frame.Scale, Math.Max(0, bottom - top)));

    /// <summary>Transparent at <paramref name="from"/>, opaque from <paramref name="to"/> down (DIPs in the window).</summary>
    private static Brush Fade(double from, double to)
    {
        var brush = new LinearGradientBrush(
            [new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, 1)],
            new System.Windows.Point(0, from), new System.Windows.Point(0, Math.Max(to, from + 1)))
        {
            MappingMode = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }

    private static Brush Frozen(double alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), 255, 255, 255));
        brush.Freeze();
        return brush;
    }

    /// <summary>The pill's surface at the frame's current size, drawn in device pixels like the pill.</summary>
    private sealed class SurfaceVisual : FrameworkElement
    {
        private Surface? _surface;
        private (int X, int Y, int W, int H) _last;

        public void Set(LiveTextFrame frame, double height)
        {
            var rect = frame.Surface(height);
            // Most frames of a fade leave the size alone; rebuilding the same geometry is skipped.
            if (_surface is not null && rect == _last) return;
            _last = rect;
            _surface = PillScene.BuildSurface(rect.X, rect.Y, rect.Width, rect.Height, frame.Scale);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_surface is null) return;
            SceneDrawing.PushPixels(dc, this);
            SceneDrawing.Surface(dc, _surface);
            dc.Pop();
        }
    }
}
