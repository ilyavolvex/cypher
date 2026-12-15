using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Cypher.Logic.Views;
using Microsoft.Win32;

namespace Cypher.Win.Views;

/// <summary>
/// A symbol or the mark, from <see cref="WindowGeometry"/> path data drawn on a square canvas
/// (14 units for symbols, 472 for the mark) and scaled to the element's size. Stroked with round
/// caps in the window's thin line, or filled. Mac counterpart: <c>RowGlyph</c> and <c>CypherMark</c>.
/// </summary>
public sealed class Glyph : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(string), typeof(Glyph), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((Glyph)d)._geometry = null));
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        nameof(Ink), typeof(Brush), typeof(Glyph), new FrameworkPropertyMetadata(Res.Text, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FilledProperty = DependencyProperty.Register(
        nameof(Filled), typeof(bool), typeof(Glyph), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CanvasProperty = DependencyProperty.Register(
        nameof(Canvas), typeof(double), typeof(Glyph), new FrameworkPropertyMetadata(Controls.GlyphCanvas, FrameworkPropertyMetadataOptions.AffectsRender));

    private Geometry? _geometry;

    public string Data { get => (string)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public bool Filled { get => (bool)GetValue(FilledProperty); set => SetValue(FilledProperty, value); }
    public double Canvas { get => (double)GetValue(CanvasProperty); set => SetValue(CanvasProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(Data)) return;
        _geometry ??= Res.G(Data);
        double side = Math.Min(ActualWidth, ActualHeight), scale = side / Canvas;
        dc.PushTransform(new TranslateTransform((ActualWidth - side) / 2, (ActualHeight - side) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        if (Filled)
        {
            dc.DrawGeometry(Ink, null, _geometry);
        }
        else
        {
            // The stroke keeps its width in points whatever the scale (WindowStyle.swift:468).
            var pen = new Pen(Ink, Controls.GlyphStroke / scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, _geometry);
        }
        dc.Pop();
        dc.Pop();
    }
}

/// <summary>
/// "PRO" as a badge: a white block with its corners cut at 45 degrees, like the segments of the
/// mark, and heavy capitals knocked out in the window's black (SettingsView.swift:349-373).
/// </summary>
public sealed class ProBadge : FrameworkElement
{
    public static readonly DependencyProperty BadgeHeightProperty = DependencyProperty.Register(
        nameof(BadgeHeight), typeof(double), typeof(ProBadge), new FrameworkPropertyMetadata(BadgeMetrics.HeaderHeight, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double BadgeHeight { get => (double)GetValue(BadgeHeightProperty); set => SetValue(BadgeHeightProperty, value); }

    private FormattedText Text() => new("PRO", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(Res.BadgeFont, FontStyles.Normal, Res.W(Weight.Black), FontStretches.Normal),
        BadgeHeight * BadgeMetrics.FontSize, Res.Window, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override Size MeasureOverride(Size availableSize) =>
        new(Text().WidthIncludingTrailingWhitespace + 2 * BadgeHeight * BadgeMetrics.Padding, BadgeHeight);

    protected override void OnRender(DrawingContext dc)
    {
        var text = Text();
        double width = ActualWidth, height = BadgeHeight;
        dc.DrawGeometry(Res.White, null, Res.G(WindowGeometry.CutCornersPath(width, height, height * BadgeMetrics.Cut)));
        dc.DrawText(text, new Point((width - text.Width) / 2, (height - text.Height) / 2));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new NamedPeer(this, "Pro", AutomationControlType.Text);
}

/// <summary>
/// History's text: wrapped, cut after a number of lines with an ellipsis, and reporting whether
/// it was cut (HistoryPane.swift:281-300, which measures a hidden copy for the same reason).
/// FormattedText gives the line limit and the measurement directly, which TextBlock does not.
/// </summary>
public sealed class ClampedText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(ClampedText), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty LineLimitProperty = DependencyProperty.Register(
        nameof(LineLimit), typeof(int), typeof(ClampedText), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty OverflowsProperty = DependencyProperty.Register(
        nameof(Overflows), typeof(bool), typeof(ClampedText), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    private FormattedText? _shown;

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    /// <summary>Most lines shown; 0 shows all.</summary>
    public int LineLimit { get => (int)GetValue(LineLimitProperty); set => SetValue(LineLimitProperty, value); }
    /// <summary>Output: the full text has more lines than the limit allows.</summary>
    public bool Overflows { get => (bool)GetValue(OverflowsProperty); set => SetValue(OverflowsProperty, value); }

    private FormattedText Format(double width, int limit)
    {
        var text = new FormattedText(Text ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(Res.TextFont, FontStyles.Normal, Res.Regular, FontStretches.Normal), Res.HistoryTextSize, Res.HistoryText,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(1, width),
            LineHeight = Res.HistoryTextLine,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        if (limit > 0) text.MaxLineCount = limit;
        return text;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? 10_000 : availableSize.Width;
        _shown = Format(width, LineLimit);
        var full = Format(width, 0);
        bool overflows = LineLimit > 0 && full.Height > _shown.Height + 1;
        if (overflows != Overflows)
        {
            // Reported after layout, so the row's change of state does not re-enter this measure.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => SetCurrentValue(OverflowsProperty, overflows));
        }
        // The Mac's lines are a pitch apart with no spacing after the last one, and the
        // baselines sit higher in the line box (TextStyle.BaselineLift).
        return new Size(width, _shown.Height - TypeScale.HistoryText.LineSpacing);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_shown is not null) dc.DrawText(_shown, new Point(0, -TypeScale.HistoryText.BaselineLift));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new NamedPeer(this, Text, AutomationControlType.Text);
}

/// <summary>An automation peer that gives a drawn element a name and a role.</summary>
internal sealed class NamedPeer(FrameworkElement owner, string name, AutomationControlType type) : FrameworkElementAutomationPeer(owner)
{
    protected override string GetNameCore() => name;
    protected override AutomationControlType GetAutomationControlTypeCore() => type;
    protected override string GetClassNameCore() => Owner.GetType().Name;
}

/// <summary>
/// The window's own scroller behaviour (WindowBehaviour.swift:26-100): the bar shows while
/// scrolling and fades 1.1 s after the last movement, unless Windows is set to always show
/// scroll bars (Settings, Accessibility, Visual effects), where it stays. It also tells the
/// view model whether the content has scrolled under the header, which then gets its rule.
/// </summary>
public static class InkScroll
{
    public static readonly DependencyProperty IsScrolledProperty = DependencyProperty.RegisterAttached(
        "IsScrolled", typeof(bool), typeof(InkScroll), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty AwakeProperty = DependencyProperty.RegisterAttached(
        "Awake", typeof(bool), typeof(InkScroll), new FrameworkPropertyMetadata(false));
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(InkScroll), new PropertyMetadata(false, OnEnabled));
    private static readonly DependencyProperty TimerProperty = DependencyProperty.RegisterAttached(
        "Timer", typeof(DispatcherTimer), typeof(InkScroll));

    public static bool GetIsScrolled(DependencyObject d) => (bool)d.GetValue(IsScrolledProperty);
    public static void SetIsScrolled(DependencyObject d, bool value) => d.SetValue(IsScrolledProperty, value);
    /// <summary>Read by the scroll bar template: the bar is visible.</summary>
    public static bool GetAwake(DependencyObject d) => (bool)d.GetValue(AwakeProperty);
    public static void SetAwake(DependencyObject d, bool value) => d.SetValue(AwakeProperty, value);
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    /// <summary>Windows' "Always show scroll bars" (HKCU\Control Panel\Accessibility, DynamicScrollbars = 0).</summary>
    public static bool AlwaysShow
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Accessibility");
            return key?.GetValue("DynamicScrollbars") is int value && value == 0;
        }
    }

    private static void OnEnabled(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer || e.NewValue is not true) return;
        SetAwake(viewer, AlwaysShow);
        viewer.ScrollChanged += (_, args) =>
        {
            SetIsScrolled(viewer, viewer.VerticalOffset > 0.5);
            if (args.VerticalChange == 0 && args.ExtentHeightChange == 0) return;
            if (AlwaysShow) { SetAwake(viewer, true); return; }
            SetAwake(viewer, true);
            var timer = (DispatcherTimer?)viewer.GetValue(TimerProperty);
            if (timer is null)
            {
                timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Motion.ScrollerSleep) };
                timer.Tick += (_, _) => { timer.Stop(); SetAwake(viewer, false); };
                viewer.SetValue(TimerProperty, timer);
            }
            timer.Stop();
            timer.Start();
        };
    }
}

/// <summary>Durations of the Mac animations as WPF values, for the templates' storyboards.</summary>
public static class Durations
{
    public static readonly Duration Toggle = D(Motion.Toggle);
    public static readonly Duration Confirmation = D(Motion.Confirmation);
    public static readonly Duration HistoryActions = D(Motion.HistoryActions);
    public static readonly Duration FlashFade = D(Motion.DictionaryFlashFade);
    public static readonly Duration ScrollerFade = D(Motion.ScrollerFade);
    public static readonly Duration ScrollerActive = D(Motion.ScrollerActive);
    public static readonly Duration SetupStage = D(Motion.SetupStage);
    public static readonly IEasingFunction EaseOut = new QuadraticEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Windows' "Animation effects" switch (SystemParameters.ClientAreaAnimation), the Mac's reduce motion.</summary>
    public static bool Animate => SystemParameters.ClientAreaAnimation;

    private static Duration D(double seconds) => new(TimeSpan.FromSeconds(seconds));
}

/// <summary>Converters the templates use. Kept to plain visibility and arithmetic, no decisions.</summary>
public sealed class VisibleWhen : System.Windows.Data.IValueConverter
{
    public static readonly VisibleWhen True = new(true);
    public static readonly VisibleWhen False = new(false);
    private readonly bool _when;
    private VisibleWhen(bool when) => _when = when;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool on = value switch { bool b => b, string s => s.Length > 0, null => false, _ => true };
        return on == _when ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>A progress fraction (0 to 1) times the width of the track it is bound with, at least the bar's minimum (SettingsView.swift:471).</summary>
public sealed class FractionWidth : System.Windows.Data.IMultiValueConverter
{
    public static readonly FractionWidth Instance = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [double fraction, double width] ? Math.Max(ModelStatusMetrics.BarMinWidth, fraction * width) : 0.0;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>The opposite of a bool, for bindings such as "takes no click while open".</summary>
public sealed class Not : System.Windows.Data.IValueConverter
{
    public static readonly Not Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}

/// <summary>Small capital labels are written in capitals (WindowStyle.swift:127). Invariant: the labels are English.</summary>
public sealed class Upper : System.Windows.Data.IValueConverter
{
    public static readonly Upper Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (value as string)?.ToUpperInvariant() ?? "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Runs a command when an element loses the keyboard (a dictionary word left empty gets its spelling back).</summary>
public static class Leave
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(System.Windows.Input.ICommand), typeof(Leave), new PropertyMetadata(null, OnCommand));

    public static System.Windows.Input.ICommand? GetCommand(DependencyObject d) => (System.Windows.Input.ICommand?)d.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject d, System.Windows.Input.ICommand? value) => d.SetValue(CommandProperty, value);

    private static void OnCommand(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element || e.OldValue is not null) return;
        element.LostKeyboardFocus += (_, _) => GetCommand(element)?.Execute(null);
    }
}
