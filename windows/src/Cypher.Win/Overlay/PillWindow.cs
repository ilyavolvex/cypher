using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Overlay;

namespace Cypher.Win.Overlay;

/// <summary>
/// The recording pill: a borderless, transparent, topmost window that never takes focus and lets
/// every click through. Mac counterpart: <c>PillPanel</c>. States, motion and fades are
/// <see cref="PillModel"/>'s; geometry is <see cref="PillScene"/>'s; this class only shows the
/// window, places it and draws.
/// </summary>
/// <remarks>
/// Created once at launch and reused for every dictation (creating a layered window per
/// dictation would cost its setup on every key press).
///
/// AllowsTransparency makes WPF use a layered window: on WDDM (Vista and later) it is rendered
/// with the GPU and then copied through system memory (UpdateLayeredWindow) on every frame. The
/// cost grows with the window's area; Microsoft's 2008 measurement of about 30 percent CPU was for
/// a full-screen window. This one is about 115 x 58 DIPs (230 x 116 pixels at 200 percent, under
/// 110 KB per frame), so 60 copies a second are small. Not measured on Windows yet.
///
/// Frames come from CompositionTarget.Rendering, raised on this dispatcher once per WPF frame.
/// The handler is attached only while something moves, so an idle pill costs nothing.
/// </remarks>
public sealed class PillWindow : IPill
{
    private readonly IClock _clock;
    private readonly PillModel _model = new();
    private readonly PillVisual _visual = new();
    private readonly Window _window;
    private readonly nint _handle;
    private double _scale = 1;
    private bool _rendering;

    public PillWindow(IClock clock)
    {
        _clock = clock;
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
            Content = _visual,
            Title = "Cypher pill",
        };
        _window.SourceInitialized += (_, _) => OverlayNative.MakeOverlay(new WindowInteropHelper(_window).Handle, clickThrough: true);
        _window.DpiChanged += (_, _) => _visual.InvalidateVisual();
        // The HWND now, so the first dictation does not pay for it.
        _handle = new WindowInteropHelper(_window).EnsureHandle();

        _model.Presented += Present;
        _model.Removed += () => _window.Hide();
    }

    public Func<(float[] Samples, double SampleRate)?>? AudioSource { set => _model.AudioSource = value; }

    public void Show() => Update(() => _model.Show(_clock.Now));
    public void ShowStarting() => Update(() => _model.ShowStarting(_clock.Now));
    public void ShowProcessing(int dictation) => Update(() => _model.ShowProcessing(dictation, _clock.Now));
    public void EndProcessing(int dictation) => Update(() => _model.EndProcessing(dictation, _clock.Now));
    public void Hide(bool immediately = false) => Update(() => _model.Hide(immediately, _clock.Now));

    /// <summary>Hands-free take: the mark closes into a full ring (see <see cref="PillArt.LockSegment"/>).</summary>
    public bool Locked { set => Update(() => _model.Locked = value); }

    private void Update(Action change)
    {
        change();
        Draw(_clock.Now);
        if (!_rendering && _model.NeedsFrames(_clock.Now))
        {
            CompositionTarget.Rendering += OnRendering;
            _rendering = true;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        double now = _clock.Now;
        _model.Frame(now);
        Draw(now);
        if (_model.NeedsFrames(now)) return;
        CompositionTarget.Rendering -= OnRendering;
        _rendering = false;
    }

    private void Draw(double now)
    {
        _visual.Opacity = _model.Opacity(now);
        _visual.Scene = PillScene.Build(_model.Content, _scale);
        _visual.InvalidateVisual();
    }

    /// <summary>Places the pill on the monitor the user is looking at and brings it up without activating.</summary>
    private void Present()
    {
        var (work, scale) = OverlayNative.ActiveMonitor();
        OverlayNative.PillMonitor = (work, scale);
        _scale = scale;
        var rect = OverlayPlacement.PillWindow(work, scale);
        OverlayNative.Place(_handle, rect);
        if (!_window.IsVisible) _window.Show(); // ShowActivated is false: shown without activation
        // Again after showing: moving onto a monitor with another DPI makes WPF apply the
        // WM_DPICHANGED suggested size, which is close to ours but not pixel exact.
        OverlayNative.Place(_handle, rect);
    }

    /// <summary>One drawing pass of the scene, no child elements, so nothing animates on its own.</summary>
    private sealed class PillVisual : FrameworkElement
    {
        public PillScene? Scene { get; set; }

        protected override void OnRender(DrawingContext dc)
        {
            if (Scene is not { } scene) return;
            SceneDrawing.PushPixels(dc, this);
            SceneDrawing.Surface(dc, scene.Surface);
            SceneDrawing.Mark(dc, scene.Mark);
            SceneDrawing.Bars(dc, scene.Bars);
            dc.Pop();
        }
    }
}
