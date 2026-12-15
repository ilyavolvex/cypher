using System.Windows;
using System.Windows.Media;
using Cypher.Logic.Views;
using LogicGrid = Cypher.Logic.Views.Grid;
using Fonts = Cypher.Logic.Views.Fonts;

namespace Cypher.Win.Views;

/// <summary>
/// The metrics and palette of <c>Cypher.Logic.Views.WindowMetrics</c> as WPF objects: brushes,
/// thicknesses, corner radii, fonts. XAML reaches every number and colour through this class or
/// through the Logic constants directly (x:Static), never through literals, so the views and
/// the PNG preview read one source. Composite values (a padding of two numbers) are built here
/// from the named constants, never from new numbers.
/// </summary>
public static class Res
{
    // Brushes

    public static readonly Brush Window = B(Ink.Window);
    public static readonly Brush Sidebar = B(Ink.Sidebar);
    public static readonly Brush Text = B(Ink.Text);
    public static readonly Brush Secondary = B(Ink.Secondary);
    public static readonly Brush Tertiary = B(Ink.Tertiary);
    public static readonly Brush Hairline = B(Ink.Hairline);
    public static readonly Brush Border = B(Ink.Border);
    public static readonly Brush Card = B(Ink.Card);
    public static readonly Brush RowDivider = B(Ink.RowDivider);
    public static readonly Brush Clear = B(Ink.Clear);
    public static readonly Brush White = B(Ink.WhiteFull);
    public static readonly Brush Caret = B(Ink.Caret);
    /// <summary>Selection is drawn with full white at <see cref="SelectionOpacity"/>, WPF's way of a translucent selection.</summary>
    public static readonly Brush SelectionBase = B(Ink.WhiteFull);
    public static readonly double SelectionOpacity = Ink.Selection.Alpha;
    public static readonly Brush FocusRing = B(Ink.FocusRing);
    public static readonly Brush NoteSurface = B(Ink.NoteSurface);

    public static readonly Brush SidebarItemSelectedInk = B(SidebarMetrics.ItemSelectedInk);
    public static readonly Brush SidebarItemHotInk = B(SidebarMetrics.ItemHotInk);
    public static readonly Brush SidebarItemInk = B(SidebarMetrics.ItemInk);
    public static readonly Brush SidebarItemSelectedKeyboard = B(SidebarMetrics.ItemSelectedKeyboard);
    public static readonly Brush SidebarItemSelected = B(SidebarMetrics.ItemSelected);
    public static readonly Brush SidebarItemHot = B(SidebarMetrics.ItemHot);

    public static readonly Brush ToggleOn = B(Controls.ToggleOn);
    public static readonly Brush ToggleOnHot = B(Controls.ToggleOnHot);
    public static readonly Brush ToggleOff = B(Controls.ToggleOff);
    public static readonly Brush ToggleOffHot = B(Controls.ToggleOffHot);
    public static readonly Brush ToggleKnobOff = B(Controls.ToggleKnobOff);
    public static readonly Brush ToggleOffEdge = B(Controls.ToggleOffEdge);

    public static readonly Brush ButtonSurface = B(Controls.ButtonSurface);
    public static readonly Brush ButtonSurfaceHot = B(Controls.ButtonSurfaceHot);
    public static readonly Brush ButtonSurfacePressed = B(Controls.ButtonSurfacePressed);
    public static readonly Brush QuietSurfaceHot = B(Controls.QuietSurfaceHot);
    public static readonly Brush QuietSurfacePressed = B(Controls.QuietSurfacePressed);
    public static readonly Brush QuietInk = B(Controls.QuietInk);
    public static readonly Brush DisabledInk = B(Controls.DisabledInk);
    public static readonly Brush ProminentSurface = B(Controls.ProminentSurface);
    public static readonly Brush ProminentHot = B(Controls.ProminentHot);
    public static readonly Brush ProminentPressed = B(Controls.ProminentPressed);
    public static readonly Brush IconHot = B(Controls.IconHot);
    public static readonly Brush IconPressed = B(Controls.IconPressed);
    public static readonly Brush PopupSurfaceHot = B(Controls.PopupSurfaceHot);
    public static readonly Brush ListRowInk = B(Controls.ListRowInk);
    public static readonly Brush ListRowHighlight = B(Controls.ListRowHighlight);
    public static readonly Brush ListRowHot = B(Controls.ListRowHot);
    public static readonly Brush FieldSurface = B(Controls.FieldSurface);
    public static readonly Brush FieldSurfaceFocused = B(Controls.FieldSurfaceFocused);
    public static readonly Brush FieldEdgeFocused = B(Controls.FieldEdgeFocused);
    public static readonly Brush Scroller = B(Controls.Scroller);
    public static readonly Brush ScrollerActive = B(Controls.ScrollerActive);

    public static readonly Brush RecorderSurface = B(RecorderMetrics.Surface);
    public static readonly Brush RecorderSurfaceActive = B(RecorderMetrics.SurfaceActive);
    public static readonly Brush RecorderEdgeActive = B(RecorderMetrics.EdgeActive);
    public static readonly Brush KeycapSurface = B(RecorderMetrics.KeycapSurface);
    public static readonly Brush KeycapEdge = B(RecorderMetrics.KeycapEdge);

    public static readonly Brush BarTrack = B(ModelStatusMetrics.BarTrack);
    public static readonly Brush BarFill = B(ModelStatusMetrics.BarFill);

    public static readonly Brush DialogDim = B(DialogMetrics.Dim);
    public static readonly Brush DialogSurface = B(DialogMetrics.Surface);
    public static readonly Brush DialogEdge = B(DialogMetrics.Edge);
    public static readonly Color DialogShadow = C(DialogMetrics.Shadow);
    public static readonly double DialogShadowOpacity = DialogMetrics.Shadow.Alpha;

    public static readonly Brush DictionaryFlash = B(DictionaryMetrics.Flash);
    public static readonly Brush DictionaryHot = B(DictionaryMetrics.Hot);

    public static readonly Brush HistoryTime = B(HistoryMetrics.TimeInk);
    public static readonly Brush HistoryText = B(HistoryMetrics.TextInk);
    public static readonly Brush HistoryShowAll = B(HistoryMetrics.ShowAll);
    public static readonly Brush HistoryShowAllHot = B(HistoryMetrics.ShowAllHot);
    public static readonly Brush HistorySelectedKeyboard = B(HistoryMetrics.SelectedKeyboard);
    public static readonly Brush HistorySelected = B(HistoryMetrics.Selected);
    public static readonly Brush HistoryHot = B(HistoryMetrics.Hot);

    public static readonly Brush IndicatorDone = B(SetupMetrics.IndicatorDone);
    public static readonly Brush IndicatorEdge = B(SetupMetrics.IndicatorEdge);
    public static readonly Brush LinkLine = B(SetupMetrics.LinkLine);
    public static readonly Brush LinkLineHot = B(SetupMetrics.LinkLineHot);
    public static readonly Brush LinkInk = B(SetupMetrics.LinkInk);
    public static readonly Brush TryFieldSurface = B(SetupMetrics.FieldSurface);
    public static readonly Brush TryFieldEdge = B(SetupMetrics.FieldEdge);
    public static readonly Brush LargeKeycapSurface = B(SetupMetrics.LargeKeycapSurface);
    public static readonly Brush LargeKeycapEdge = B(SetupMetrics.LargeKeycapEdge);

    public static readonly Brush CaptionHot = B(ChromeMetrics.CaptionHot);
    public static readonly Brush CaptionPressed = B(ChromeMetrics.CaptionPressed);

    // Fonts (the mapping and its reasons are in Logic's Fonts)

    public static readonly FontFamily TextFont = new(Fonts.Text);
    public static readonly FontFamily DisplayFont = new(Fonts.Display);
    public static readonly FontFamily WordMarkFont = new(Fonts.WordMark);
    public static readonly FontFamily BadgeFont = new(Fonts.Badge);
    public static readonly FontWeight Regular = W(Weight.Regular);
    public static readonly FontWeight Medium = W(Weight.Medium);
    public static readonly FontWeight Semibold = W(Weight.Semibold);
    public static readonly FontWeight Heavy = W(Weight.Heavy);
    public static readonly FontStretch WordMarkStretch = FontStretches.Condensed;

    // Corner radii

    public static readonly CornerRadius CardRadius = new(LogicGrid.CardRadius);
    public static readonly CornerRadius ControlRadius = new(LogicGrid.ControlRadius);
    public static readonly CornerRadius FieldRadius = new(Controls.FieldRadius);
    public static readonly CornerRadius IconButtonRadius = new(Controls.IconButtonRadius);
    public static readonly CornerRadius ListRowRadius = new(Controls.ListRowRadius);
    public static readonly CornerRadius KeycapRadius = new(RecorderMetrics.KeycapRadius);
    public static readonly CornerRadius LargeKeycapRadius = new(SetupMetrics.LargeKeycapRadius);
    public static readonly CornerRadius ModelStatusRadius = new(ModelStatusMetrics.Radius);
    public static readonly CornerRadius DialogRadius = new(DialogMetrics.Radius);
    public static readonly CornerRadius ToggleRadius = new(Controls.ToggleHeight / 2);
    public static readonly CornerRadius KnobRadius = new(Controls.ToggleKnob / 2);
    public static readonly CornerRadius BarRadius = new(ModelStatusMetrics.BarHeight / 2);
    public static readonly CornerRadius ScrollerRadius = new(Controls.ScrollerWidthActive / 2);
    public static readonly CornerRadius IndicatorRadius = new(SetupMetrics.Indicator / 2);
    public static readonly CornerRadius LinkRadius = new(SetupMetrics.LinkRadius);
    /// <summary>The focus ring follows the control's corner, pushed out by the ring's distance.</summary>
    public static readonly CornerRadius FocusRadius = new(LogicGrid.ControlRadius + Controls.FocusOutset);
    public static readonly CornerRadius CardTop = new(LogicGrid.CardRadius, LogicGrid.CardRadius, 0, 0);
    public static readonly CornerRadius CardBottom = new(0, 0, LogicGrid.CardRadius, LogicGrid.CardRadius);

    // Thicknesses

    public static readonly Thickness Hairline1 = new(LogicGrid.Hairline);
    public static readonly Thickness HairlineTop = new(0, LogicGrid.Hairline, 0, 0);
    public static readonly Thickness HairlineBottom = new(0, 0, 0, LogicGrid.Hairline);
    public static readonly Thickness HairlineRight = new(0, 0, LogicGrid.Hairline, 0);
    public static readonly Thickness FocusRingThickness = new(Controls.FocusWidth);
    public static readonly Thickness FocusRingMargin = new(-Controls.FocusOutset);

    public static readonly Thickness HeaderPadding = new(0, LogicGrid.HeaderTop, 0, LogicGrid.HeaderBottom);
    public static readonly Thickness Column = new(LogicGrid.Gutter, 0, LogicGrid.Gutter, 0);
    public static readonly Thickness ContentPadding = new(LogicGrid.Gutter, Controls.ContentTop, LogicGrid.Gutter, Controls.ContentBottom);
    public static readonly Thickness ProPadding = new(LogicGrid.Gutter, Controls.ContentTop, LogicGrid.Gutter, 0);

    public static readonly Thickness WordMarkPadding = new(SidebarMetrics.Leading, LogicGrid.HeaderTop, 0, LogicGrid.HeaderBottom);
    public static readonly Thickness MarkGap = new(0, 0, SidebarMetrics.MarkSpacing, 0);
    public static readonly Thickness SidebarItems = new(SidebarMetrics.ItemsInset, 0, SidebarMetrics.ItemsInset, 0);
    public static readonly Thickness SidebarItemGap = new(0, 0, 0, SidebarMetrics.ItemsSpacing);
    public static readonly Thickness SidebarStatus = new(SidebarMetrics.ItemsInset, 0, SidebarMetrics.ItemsInset, SidebarMetrics.StatusBottom);
    public static readonly Thickness SidebarRule = new(SidebarMetrics.RuleInset, 0, SidebarMetrics.RuleInset, SidebarMetrics.RuleBottom);
    public static readonly Thickness SidebarPro = new(SidebarMetrics.ItemsInset, 0, SidebarMetrics.ItemsInset, SidebarMetrics.ProBottom);
    public static readonly Thickness SidebarVersion = new(SidebarMetrics.Leading, 0, 0, SidebarMetrics.VersionBottom);
    public static readonly Thickness SidebarItemPadding = new(SidebarMetrics.ItemPadding, 0, SidebarMetrics.ItemPadding, 0);
    public static readonly Thickness SidebarSymbolGap = new(0, 0, SidebarMetrics.ItemSpacing, 0);
    public static readonly Thickness SidebarBadge = new(SidebarMetrics.ItemSpacing + SidebarMetrics.ItemBadgeLead, 0, 0, 0);
    public static readonly Thickness TitleBadgeGap = new(BadgeMetrics.HeaderSpacing, 0, 0, 0);

    public static readonly Thickness RowPadding = new(LogicGrid.RowInset, Controls.RowPaddingV, LogicGrid.RowInset, Controls.RowPaddingV);
    /// <summary>The Mac's 48 point minimum row height includes the row's padding; WPF's MinHeight does not, so the padding comes off here.</summary>
    public static readonly double RowContentMinHeight = Controls.RowMinHeight - 2 * Controls.RowPaddingV;
    public static readonly Thickness RowControlGap = new(Controls.RowSpacing, 0, 0, 0);
    public static readonly Thickness RowTextGap = new(0, Controls.RowTextSpacing, 0, 0);
    public static readonly Thickness RowDividerInset = new(LogicGrid.RowInset, 0, LogicGrid.RowInset, 0);
    // A note row: symbol, text, button, 10 apart, inset like a row (GeneralPane.swift:148-165).
    public static readonly Thickness NoteLeading = new(LogicGrid.RowInset, Controls.NotePaddingV, Controls.NoteSpacing, Controls.NotePaddingV);
    public static readonly Thickness NoteTextPadding = new(0, Controls.NotePaddingV, 0, Controls.NotePaddingV);
    public static readonly Thickness NoteTrailing = new(Controls.NoteSpacing, Controls.NotePaddingV, LogicGrid.RowInset, Controls.NotePaddingV);
    public static readonly Thickness SectionGapBelow = new(0, 0, 0, Controls.SectionGap);
    public static readonly Thickness LabelGap = new(0, 0, 0, Controls.LabelGap);
    public static readonly Thickness LabelGapAfterSection = new(0, Controls.SectionGap, 0, Controls.LabelGap);
    /// <summary>The attribution sits 8 points closer than a section gap (GeneralPane.swift:86).</summary>
    public static readonly Thickness FootnoteGap = new(0, Controls.SectionGap - Controls.LabelGap, 0, 0);

    public static readonly Thickness ButtonPadding = new(Controls.ButtonPadding, 0, Controls.ButtonPadding, 0);
    public static readonly Thickness ButtonPaddingProminent = new(Controls.ButtonPaddingProminent, 0, Controls.ButtonPaddingProminent, 0);
    public static readonly Thickness StepButtonPadding = new(SetupMetrics.StepButtonPadding, 0, SetupMetrics.StepButtonPadding, 0);
    public static readonly Thickness QuietPullRight = new(0, 0, HistoryMetrics.QuietButtonPull, 0);
    public static readonly Thickness QuietPullLeft = new(HistoryMetrics.QuietButtonPull, 0, 0, 0);
    public static readonly Thickness PopupPadding = new(Controls.PopupLeading, 0, Controls.PopupTrailing, 0);
    public static readonly Thickness PopupGap = new(Controls.PopupSpacing, 0, 0, 0);
    public static readonly Thickness ListPadding = new(Controls.ListPadding);
    public static readonly Thickness ListRowGap = new(0, 0, 0, Controls.ListSpacing);
    public static readonly Thickness ListRowPadding = new(Controls.ListRowPadding, 0, Controls.ListRowPadding, 0);
    public static readonly Thickness ListRule = new(Controls.ListRuleH, Controls.ListRuleV, Controls.ListRuleH, Controls.ListRuleV);
    public static readonly Thickness LanguageListPadding = new(Controls.ListPadding, Controls.ListPadding, Controls.ListPadding + LanguageListMetrics.TickClearance, Controls.ListPadding);
    public static readonly Thickness LanguageSearchPadding = new(LanguageListMetrics.SearchPadding, 0, LanguageListMetrics.SearchPadding, 0);
    public static readonly Thickness SearchGap = new(HeaderMetrics.SearchSpacing, 0, HeaderMetrics.SearchSpacing, 0);
    public static readonly Thickness FieldPadding = new(Controls.FieldPadding, 0, Controls.FieldPadding, 0);

    public static readonly Thickness RecorderPadding = new(RecorderMetrics.Padding, 0, RecorderMetrics.Padding, 0);
    public static readonly Thickness KeycapPadding = new(RecorderMetrics.KeycapPadding, 0, RecorderMetrics.KeycapPadding, 0);
    public static readonly Thickness KeycapGap = new(RecorderMetrics.Spacing / 2, 0, RecorderMetrics.Spacing / 2, 0);

    public static readonly Thickness ModelStatusPadding = new(ModelStatusMetrics.Padding);
    public static readonly Thickness ModelStatusTextGap = new(0, ModelStatusMetrics.TextSpacing, 0, 0);
    public static readonly Thickness ModelStatusGap = new(0, ModelStatusMetrics.Spacing, 0, 0);

    public static readonly Thickness DialogPadding = new(DialogMetrics.Padding);
    public static readonly Thickness DialogMessageGap = new(0, DialogMetrics.MessageTop, 0, 0);
    public static readonly Thickness DialogButtonsGap = new(0, DialogMetrics.ButtonsTop, 0, 0);
    public static readonly Thickness DialogButtonGap = new(DialogMetrics.ButtonSpacing, 0, 0, 0);

    public static readonly Thickness EmptyTitleGap = new(0, Controls.EmptyTitleTop, 0, 0);
    public static readonly Thickness EmptyMessageGap = new(0, Controls.EmptyMessageTop, 0, 0);
    public static readonly Thickness EmptyExampleGap = new(0, Controls.EmptyExampleTop, 0, 0);
    public static readonly Thickness EmptyLift = new(0, 0, 0, Controls.EmptyLift);

    public static readonly Thickness DictionaryBar = new(LogicGrid.Gutter, DictionaryMetrics.BarTop, LogicGrid.Gutter, DictionaryMetrics.BarBottom);
    public static readonly Thickness DictionaryBarGap = new(DictionaryMetrics.BarSpacing, 0, 0, 0);
    public static readonly Thickness DictionaryRowPadding = new(LogicGrid.RowInset, 0, DictionaryMetrics.RowTrailing, 0);
    public static readonly Thickness DictionaryColumnGap = new(0, 0, DictionaryMetrics.ColumnSpacing, 0);
    public static readonly Thickness DictionaryList = new(LogicGrid.Gutter, 0, LogicGrid.Gutter, Controls.ContentBottom);
    public static readonly Thickness DictionaryNoteGap = new(LogicGrid.RowInset, DictionaryMetrics.ListSpacing, 0, 0);

    /// <summary>A day's card drawn row by row (the list is flat so it can virtualize): each row draws its part of the card's edge.</summary>
    public static readonly Thickness CardSides = new(LogicGrid.Hairline, 0, LogicGrid.Hairline, 0);
    public static readonly Thickness CardSidesTop = new(LogicGrid.Hairline, LogicGrid.Hairline, LogicGrid.Hairline, 0);
    public static readonly Thickness CardSidesBottom = new(LogicGrid.Hairline, 0, LogicGrid.Hairline, LogicGrid.Hairline);
    public static readonly Thickness HistoryColumn = new(LogicGrid.Gutter, 0, LogicGrid.Gutter, 0);
    public static readonly Thickness HistoryFirstDayTop = new(0, HistoryMetrics.ListTop, 0, HistoryMetrics.LabelGap);
    public static readonly Thickness HistoryListEnd = new(0, 0, 0, HistoryMetrics.ListBottom);
    public static readonly GridLength IconColumn = new(Controls.IconButtonSize);
    public static readonly Thickness HistoryList = new(LogicGrid.Gutter, HistoryMetrics.ListTop, LogicGrid.Gutter, HistoryMetrics.ListBottom);
    public static readonly Thickness HistoryDayGap = new(0, HistoryMetrics.GroupSpacing, 0, HistoryMetrics.LabelGap);
    public static readonly Thickness HistoryFirstDay = new(0, 0, 0, HistoryMetrics.LabelGap);
    public static readonly Thickness HistoryRowPadding = new(LogicGrid.RowInset, HistoryMetrics.RowPaddingV, HistoryMetrics.RowTrailing, HistoryMetrics.RowPaddingV);
    public static readonly Thickness HistoryTimeGap = new(0, HistoryMetrics.TimeDrop, HistoryMetrics.RowSpacing + HistoryMetrics.TimeSlack, 0);
    public static readonly Thickness HistoryShowAllGap = new(0, HistoryMetrics.TextSpacing, 0, 0);
    public static readonly Thickness HistoryActions = new(0, HistoryMetrics.ActionsTop, HistoryMetrics.ActionsTrailing, 0);
    public static readonly Thickness HistoryActionGap = new(HistoryMetrics.ActionsSpacing, 0, 0, 0);
    public static readonly Thickness HistoryCopied = new(0, 0, HistoryMetrics.CopiedTrailing, 0);
    public static readonly Thickness HistoryCopiedGap = new(0, 0, HistoryMetrics.CopiedSpacing, 0);
    public static readonly Thickness HistoryConfirm = new(0, HistoryMetrics.ConfirmTop, 0, 0);

    public static readonly Thickness SetupPadding = new(SetupMetrics.Gutter, 0, SetupMetrics.Gutter, SetupMetrics.Bottom);
    public static readonly Thickness SetupWordMark = new(0, LogicGrid.HeaderTop, 0, LogicGrid.HeaderBottom);
    public static readonly Thickness SetupHeading = new(0, SetupMetrics.HeadingTop, 0, SetupMetrics.HeadingBottom);
    public static readonly Thickness SetupHeadingLine = new(0, SetupMetrics.HeadingSpacing, 0, 0);
    public static readonly Thickness StepPadding = new(LogicGrid.RowInset, SetupMetrics.RowPaddingV, LogicGrid.RowInset, SetupMetrics.RowPaddingV);
    /// <summary>The Mac's 60 point minimum row height, less the row's vertical padding (WPF puts the padding outside MinHeight).</summary>
    public static readonly double StepContentMinHeight = SetupMetrics.RowMinHeight - 2 * SetupMetrics.RowPaddingV;
    public static readonly Thickness StepIndicatorGap = new(0, 0, SetupMetrics.RowSpacing, 0);
    public static readonly Thickness StepControlGap = new(SetupMetrics.RowSpacing, 0, 0, 0);
    public static readonly Thickness StepTextGap = new(0, SetupMetrics.RowTextSpacing, 0, 0);
    public static readonly Thickness StepBar = new(SetupMetrics.RowBelowIndent, SetupMetrics.RowBelowSpacing + SetupMetrics.BarTop, 0, 0);
    public static readonly Thickness TryKeycaps = new(0, SetupMetrics.KeycapsTop, 0, SetupMetrics.KeycapsBottom);
    public static readonly Thickness TryKeycapGap = new(0, 0, SetupMetrics.KeycapsSpacing, 0);
    public static readonly Thickness TryHeading = new(0, 0, 0, SetupMetrics.HeadingBottomTry);
    public static readonly Thickness TryFieldPadding = new(SetupMetrics.FieldInsetX, SetupMetrics.FieldInsetY, SetupMetrics.FieldInsetX, SetupMetrics.FieldInsetY);
    public static readonly Thickness TryPlaceholder = new(SetupMetrics.PlaceholderLeading, SetupMetrics.PlaceholderTop, 0, 0);
    public static readonly Thickness TryLine = new(0, SetupMetrics.LineTop, 0, 0);
    public static readonly Thickness LargeKeycapPadding = new(SetupMetrics.LargeKeycapPadding, 0, SetupMetrics.LargeKeycapPadding, 0);

    public static readonly Thickness ToggleKnobMargin = new(Controls.ToggleKnobInset);
    /// <summary>How far the knob slides: the track less the knob and its two insets.</summary>
    public static readonly double KnobTravel = Controls.ToggleWidth - Controls.ToggleKnob - 2 * Controls.ToggleKnobInset;
    public static readonly Thickness ScrollerInset = new(0, 0, Controls.ScrollerInset, 0);
    public static readonly Thickness ScrollerTrack = new(0, Controls.ScrollerInset, 0, Controls.ScrollerInset);
    public static readonly Thickness ListTickGap = new(Controls.ListRowSpacing, 0, 0, 0);

    // Line heights (Mac baseline to baseline; see TextStyle.LineHeight)

    public static readonly double RowDetailLine = TypeScale.RowDetail.LineHeight;
    public static readonly double NoteLine = TypeScale.Note.LineHeight;
    public static readonly double EmptyMessageLine = TypeScale.EmptyMessage.LineHeight;
    public static readonly double DialogMessageLine = TypeScale.DialogMessage.LineHeight;
    public static readonly double ModelDetailLine = TypeScale.ModelDetail.LineHeight;
    public static readonly double DictionaryNoteLine = TypeScale.DictionaryNote.LineHeight;
    public static readonly double HistoryTextLine = TypeScale.HistoryText.LineHeight;
    public static readonly double StepDetailLine = TypeScale.StepDetail.LineHeight;

    // Text styles for TextBlock: font, size, weight, ink and the Mac's line pitch for wrapped text.

    public static readonly Style TitleText = T(TypeScale.Title, Text, DisplayFont);
    public static readonly Style WordMarkText = T(TypeScale.WordMark, White, WordMarkFont, FontStretches.Condensed);
    public static readonly Style SidebarItemText = T(TypeScale.SidebarItem, null);
    public static readonly Style VersionText = T(TypeScale.Version, Tertiary);
    public static readonly Style SectionLabelText = T(TypeScale.SectionLabel, Tertiary);
    public static readonly Style RowTitleText = T(TypeScale.RowTitle, Text);
    public static readonly Style RowDetailText = T(TypeScale.RowDetail, Secondary, wrap: true);
    public static readonly Style RowNoticeText = T(TypeScale.RowNotice, Text, wrap: true);
    public static readonly Style FootnoteText = T(TypeScale.Footnote, Tertiary, wrap: true);
    public static readonly Style NoteText = T(TypeScale.Note, Secondary, wrap: true);
    public static readonly Style EmptyTitleText = T(TypeScale.EmptyTitle, Text);
    public static readonly Style EmptyMessageText = T(TypeScale.EmptyMessage, Secondary, wrap: true);
    public static readonly Style EmptyExampleText = T(TypeScale.EmptyMessage with { LineSpacing = 0 }, Tertiary, wrap: true);
    public static readonly Style DialogTitleText = T(TypeScale.DialogTitle, Text);
    public static readonly Style DialogMessageText = T(TypeScale.DialogMessage, Secondary, wrap: true);
    public static readonly Style ModelTitleText = T(TypeScale.ModelTitle, Text);
    public static readonly Style ModelDetailText = T(TypeScale.ModelDetail, Secondary, wrap: true);
    public static readonly Style ProLineText = T(TypeScale.ProLine, Text);
    public static readonly Style KeycapText = T(TypeScale.Keycap, Text);
    public static readonly Style RecorderPromptText = T(TypeScale.RecorderPrompt, Secondary);
    public static readonly Style PopupValueText = T(TypeScale.PopupValue, Text);
    public static readonly Style PopupRowText = T(TypeScale.PopupRow, ListRowInk);
    public static readonly Style PopupRowTickedText = T(TypeScale.PopupRowTicked, Text);
    public static readonly Style LanguageEmptyText = T(TypeScale.LanguageEmpty, Tertiary);
    public static readonly Style DictionaryNoteText = T(TypeScale.DictionaryNote, Tertiary, wrap: true);
    public static readonly Style HistoryTimeText = T(TypeScale.HistoryTime, HistoryTime);
    public static readonly Style HistoryShowAllText = T(TypeScale.HistoryShowAll, null);
    public static readonly Style HistoryCountText = T(TypeScale.HistoryCount, Tertiary);
    public static readonly Style HistoryCopiedText = T(TypeScale.HistoryCopied, Text);
    public static readonly Style SetupLineText = T(TypeScale.SetupHeadingLine, Secondary, wrap: true);
    public static readonly Style StepTitleText = T(TypeScale.StepTitle, null);
    public static readonly Style StepDetailText = T(TypeScale.StepDetail, null, wrap: true);
    public static readonly Style StepNumberText = T(TypeScale.StepNumber, Secondary);
    public static readonly Style LargeKeycapText = T(TypeScale.LargeKeycap, Text);
    public static readonly Style TryLineText = T(TypeScale.TryLine, Secondary, wrap: true);
    public static readonly Style TryPlaceholderText = T(TypeScale.TryField, Tertiary);
    public static readonly Style PrivacyText = T(TypeScale.Privacy, Tertiary, wrap: true);

    // Sizes and weights the control templates set directly

    public static readonly double ButtonSize = TypeScale.Button.Size;
    public static readonly double FieldSize = TypeScale.Field.Size;
    public static readonly double HistoryTextSize = TypeScale.HistoryText.Size;
    public static readonly double TryFieldSize = TypeScale.TryField.Size;
    public static readonly double WordWrittenSize = TypeScale.WordWritten.Size;
    public static readonly double ConfirmSize = TypeScale.HistoryConfirm.Size;
    public static readonly double LinkSize = TypeScale.Link.Size;

    // Geometry

    public static readonly Geometry MarkGeometry = G(WindowGeometry.MarkPath(WindowGeometry.MarkCanvas));
    public static readonly double PopupMaxWidth = Controls.PopupMaxWidth;

    public static Brush B(Shade shade)
    {
        var brush = new SolidColorBrush(C(shade));
        brush.Freeze();
        return brush;
    }

    public static Color C(Shade shade)
    {
        var (a, r, g, b) = shade.Argb;
        return Color.FromArgb(a, r, g, b);
    }

    public static FontWeight W(Weight weight) => FontWeight.FromOpenTypeWeight(Fonts.WindowsWeight(weight));

    /// <summary>
    /// A TextBlock style. <paramref name="ink"/> null leaves the colour to the template (states
    /// such as hover set it). Every line box has the Mac's height (see TextStyle.SingleLine).
    /// </summary>
    private static Style T(TextStyle style, Brush? ink, FontFamily? family = null, FontStretch? stretch = null, bool wrap = false)
    {
        var s = new Style(typeof(System.Windows.Controls.TextBlock));
        s.Setters.Add(new Setter(System.Windows.Controls.TextBlock.FontFamilyProperty, family ?? TextFont));
        s.Setters.Add(new Setter(System.Windows.Controls.TextBlock.FontSizeProperty, style.Size));
        s.Setters.Add(new Setter(System.Windows.Controls.TextBlock.FontWeightProperty, W(style.Weight)));
        if (stretch is { } st) s.Setters.Add(new Setter(System.Windows.Controls.TextBlock.FontStretchProperty, st));
        if (ink is not null) s.Setters.Add(new Setter(System.Windows.Controls.TextBlock.ForegroundProperty, ink));
        // A fixed line box at the Mac's height: the pitch for wrapped text, one SF line otherwise.
        if (wrap) s.Setters.Add(new Setter(System.Windows.Controls.TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        s.Setters.Add(new Setter(System.Windows.Controls.TextBlock.LineHeightProperty, wrap ? style.LineHeight : style.SingleLine));
        s.Setters.Add(new Setter(System.Windows.Controls.TextBlock.LineStackingStrategyProperty, LineStackingStrategy.BlockLineHeight));
        if (wrap && style.BaselineLift > 0)
        {
            var lift = new TranslateTransform(0, -style.BaselineLift);
            lift.Freeze();
            s.Setters.Add(new Setter(UIElement.RenderTransformProperty, lift));
        }
        // ClearType hinting at these small sizes, as the system draws its own text.
        s.Setters.Add(new Setter(TextOptions.TextFormattingModeProperty, TextFormattingMode.Display));
        s.Seal();
        return s;
    }

    public static Geometry G(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}
