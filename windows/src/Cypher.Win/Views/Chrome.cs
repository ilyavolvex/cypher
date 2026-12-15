using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Cypher.Logic.Views;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.Graphics.Dwm;

namespace Cypher.Win.Views;

/// <summary>
/// The windows' frame. Decision: a custom frame (WPF WindowChrome) rather than the standard
/// title bar tinted dark. The Mac sheet has no visible title bar: the sidebar and the header
/// zone run to the top edge, the word mark and title sit on a line 48 points down, and the
/// header zone itself drags the window. A standard title bar would push all of that down by
/// about 31 DIPs and add a grey strip the sheet does not have. WindowChrome keeps the native
/// frame underneath (WS_CAPTION and WS_THICKFRAME stay set), so Windows keeps its behaviours:
/// drag on the caption area, double-click to maximize, Aero Snap (drag to an edge, Win+arrows),
/// the system menu (Alt+Space, right-click on the caption), Alt+F4, resize borders, minimum size.
/// The DWM is still asked for its dark mode so the border, the system menu and the resize
/// shadow are dark on Windows 10 and 11.
/// </summary>
public static class Chrome
{
    /// <summary>One DIP of glass along the bottom keeps the DWM shadow and Windows 11's rounded corners under a custom frame.</summary>
    public static readonly Thickness Glass = new(0, 0, 0, ChromeMetrics.GlassBottom);
    public static readonly CornerRadius NoCorner = new(0);
    /// <summary>The first-run window has a fixed size: no resize border.</summary>
    public static readonly Thickness NoResize = new(0);
    public static readonly GridLength SidebarColumn = new(Cypher.Logic.Views.Grid.SidebarWidth);
    public static readonly GridLength HairlineColumn = new(Cypher.Logic.Views.Grid.Hairline);
    /// <summary>WPF measures a shadow's direction in degrees counterclockwise from the right: 270 casts it straight down, as SwiftUI's y offset does.</summary>
    public const double ShadowDown = 270;

    /// <summary>Wires the frame of <paramref name="window"/>: dark DWM frame, and a maximized window that stays on its monitor.</summary>
    public static void Attach(Window window, FrameworkElement root)
    {
        window.SourceInitialized += (_, _) => UseDarkFrame(window);
        window.StateChanged += (_, _) => FitMaximized(window, root);
    }

    /// <summary>
    /// DWMWA_USE_IMMERSIVE_DARK_MODE is attribute 20 from Windows 10 20H1 (build 19041) and was
    /// 19 before it (builds 17763 to 18363); older builds have no dark frame and keep the light one.
    /// </summary>
    private static unsafe void UseDarkFrame(Window window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;
        var hwnd = new HWND(new WindowInteropHelper(window).Handle);
        BOOL on = true;
        var attribute = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)
            ? DWMWINDOWATTRIBUTE.DWMWA_USE_IMMERSIVE_DARK_MODE
            : (DWMWINDOWATTRIBUTE)19;
        PInvoke.DwmSetWindowAttribute(hwnd, attribute, &on, (uint)sizeof(BOOL));
    }

    /// <summary>
    /// A maximized WindowChrome window is as large as the monitor plus its invisible resize
    /// border on every side; without this padding its edges (the caption buttons) fall off screen.
    /// </summary>
    private static void FitMaximized(Window window, FrameworkElement root)
    {
        var border = SystemParameters.WindowResizeBorderThickness;
        root.Margin = window.WindowState == WindowState.Maximized ? border : new Thickness(0);
    }

    /// <summary>Reads a line out to screen readers (the Mac's accessibility announcement).</summary>
    public static void Announce(UIElement element, string text)
    {
        var peer = UIElementAutomationPeer.FromElement(element) ?? UIElementAutomationPeer.CreatePeerForElement(element);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, text, "Cypher");
    }
}

/// <summary>
/// A small indeterminate spinner, the Mac's small ProgressView: an arc turning once a second.
/// Still when Windows' animation effects are off.
/// </summary>
public sealed class Spinner : FrameworkElement
{
    private readonly RotateTransform _turn = new();

    public Spinner()
    {
        RenderTransform = _turn;
        RenderTransformOrigin = new Point(0.5, 0.5);
        Loaded += (_, _) =>
        {
            if (!Durations.Animate) return;
            _turn.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(1))) { RepeatBehavior = RepeatBehavior.Forever });
        };
        Unloaded += (_, _) => _turn.BeginAnimation(RotateTransform.AngleProperty, null);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double side = Math.Min(ActualWidth, ActualHeight), r = side / 2 - Controls.GlyphStroke;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var track = new Pen(Res.BarTrack, Controls.GlyphStroke);
        var arc = new Pen(Res.Secondary, Controls.GlyphStroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawEllipse(null, track, center, r, r);
        var figure = new PathFigure { StartPoint = new Point(center.X, center.Y - r) };
        figure.Segments.Add(new ArcSegment(new Point(center.X + r, center.Y), new Size(r, r), 0, false, SweepDirection.Clockwise, true));
        dc.DrawGeometry(null, arc, new PathGeometry([figure]));
    }
}
