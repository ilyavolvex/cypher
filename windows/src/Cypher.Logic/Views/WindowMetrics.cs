namespace Cypher.Logic.Views;

// Every number and colour of the Settings and first-run windows, copied from the Mac app
// (dictation-own/Sources/DictationApp). Each value names the Swift file and line it came from.
// The WPF views (Cypher.Win/Views) and the PNG preview (tools/WindowPreview) both read these and
// nothing else, so the two renderings cannot drift apart. Sizes are Mac points, used 1:1 as WPF
// device independent pixels (both are 1/72 inch at 100 percent scale on their platform's model).

/// <summary>
/// A colour of the window: a neutral grey (0 black, 1 white) at an opacity. The Mac window draws
/// everything as white at a strength over near black, never with a hue.
/// </summary>
public readonly record struct Shade(double Gray, double Alpha)
{
    public static Shade White(double alpha) => new(1, alpha);
    public static Shade Black(double alpha) => new(0, alpha);
    public static Shade Solid(double gray) => new(gray, 1);

    /// <summary>ARGB bytes, rounded as Core Graphics rounds an 8 bit sRGB colour.</summary>
    public (byte A, byte R, byte G, byte B) Argb
    {
        get
        {
            byte g = (byte)Math.Round(Gray * 255), a = (byte)Math.Round(Alpha * 255);
            return (a, g, g, g);
        }
    }
}

/// <summary>Mac font weights used by the window. Their Windows faces are in <see cref="Fonts"/>.</summary>
public enum Weight { Regular, Medium, Semibold, Heavy, Black }

/// <summary>One text style: size in points, weight, and the Mac's extra space between lines.</summary>
public readonly record struct TextStyle(double Size, Weight Weight, double LineSpacing = 0, double Tracking = 0)
{
    /// <summary>
    /// Distance from one baseline to the next as the Mac draws it: SF Pro's natural line height
    /// (ascender plus descender, <see cref="Fonts.SfLineRatio"/> of the size) plus SwiftUI's
    /// lineSpacing. WPF gets this as LineHeight with BlockLineHeight stacking, so wrapped text
    /// keeps the Mac's rhythm in Segoe UI too.
    /// </summary>
    public double LineHeight => Math.Round(Size * Fonts.SfLineRatio + LineSpacing, 2);

    /// <summary>
    /// One line's box as the Mac lays it out (SF Pro's natural height, no line spacing). Every
    /// single-line TextBlock gets it as a fixed line height, because Segoe UI's own line box is
    /// about 11 percent taller and would push every row of the window down (measured with
    /// tools/WindowPreview against the Mac screenshots).
    /// </summary>
    public double SingleLine => Math.Round(Size * Fonts.SfLineRatio, 2);

    /// <summary>
    /// WPF shares a fixed line box's extra height out by the font's ascent (most of it above the
    /// baseline); SwiftUI puts line spacing only below each line. Wrapped text is drawn this far
    /// up so every baseline lands where the Mac's does.
    /// </summary>
    public double BaselineLift => LineSpacing * Fonts.Ascent / Fonts.LineSpacing;
}

/// <summary>
/// The Mac's system font (SF Pro) mapped to Windows. The window uses Segoe UI Variable Text
/// (Windows 11) with Segoe UI (Windows 10) behind it. Segoe UI Variable is reached through its
/// named instances only (WPF does not drive variable axes): Light, Semilight, Regular, Semibold,
/// Bold. Mapping, Mac weight to Windows face:
/// Regular 400 to Regular 400 (exact);
/// Medium 500 to Semibold 600: Segoe has no 500, and its Regular is lighter than SF Medium, so row
///   titles would lose their step over the detail lines; 600 keeps that step (the nearest that does);
/// Semibold 600 to Semibold 600 (exact);
/// Heavy 800 condensed (the word mark) to Bahnschrift Bold Condensed, the one condensed heavy
///   face shipped with Windows 10 and 11, with Segoe UI Bold behind it;
/// Black 900 expanded (the PRO badge) to Segoe UI Black 900 (Segoe has no expanded width).
/// Sizes map 1:1 (points to DIPs). Tracking (letter spacing) has no WPF TextBlock equivalent and
/// is dropped; the largest is 0.7 pt on the 11 pt section labels.
/// </summary>
public static class Fonts
{
    public const string Text = "Segoe UI Variable Text, Segoe UI";
    public const string Display = "Segoe UI Variable Display, Segoe UI";
    public const string WordMark = "Bahnschrift, Segoe UI";
    public const string Badge = "Segoe UI Black, Segoe UI";
    /// <summary>Symbols: Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on Windows 10. Same code points.</summary>
    public const string Symbols = "Segoe Fluent Icons, Segoe MDL2 Assets";

    /// <summary>SF Pro's ascender plus descender per point of size (1950 plus 494 over 2048 units).</summary>
    public const double SfLineRatio = 1.193;

    /// <summary>
    /// Segoe UI's vertical metrics as WPF uses them for a line box (OS/2 winAscent 2210 and
    /// winDescent 514 on a 2048 unit em), in ems. Assumed equal for Segoe UI Variable. Needed
    /// only where two sizes must share a baseline, which WPF cannot align by itself.
    /// </summary>
    public const double Ascent = 2210.0 / 2048, LineSpacing = (2210.0 + 514.0) / 2048;

    /// <summary>The numeric weight of each Windows face in the mapping above.</summary>
    public static int WindowsWeight(Weight weight) => weight switch
    {
        Weight.Regular => 400,
        Weight.Medium or Weight.Semibold => 600,
        Weight.Heavy => 700,
        _ => 900,
    };
}

/// <summary>Colours. WindowStyle.swift unless noted.</summary>
public static class Ink
{
    /// <summary>The pill's fill, 13/255 (WindowStyle.swift:9, SettingsWindow.swift:25).</summary>
    public static readonly Shade Window = Shade.Solid(13.0 / 255);
    /// <summary>One step darker, so the sidebar sits behind the content (WindowStyle.swift:11).</summary>
    public static readonly Shade Sidebar = Shade.Solid(9.0 / 255);
    public static readonly Shade Text = Shade.White(0.92);       // WindowStyle.swift:16
    public static readonly Shade Secondary = Shade.White(0.56);  // WindowStyle.swift:17
    public static readonly Shade Tertiary = Shade.White(0.36);   // WindowStyle.swift:18
    public static readonly Shade Hairline = Shade.White(0.08);   // WindowStyle.swift:19
    public static readonly Shade Border = Shade.White(0.11);     // WindowStyle.swift:20
    public static readonly Shade Card = Shade.White(0.03);       // WindowStyle.swift:21
    /// <summary>Rule between two rows of a card (WindowStyle.swift:152).</summary>
    public static readonly Shade RowDivider = Shade.White(0.07);
    public static readonly Shade Clear = Shade.White(0);
    public static readonly Shade WhiteFull = Shade.White(1);

    /// <summary>Caret and selection of every text field (SettingsWindow.swift:53-54, SetupView.swift:511-512).</summary>
    public static readonly Shade Caret = Shade.White(1);
    public static readonly Shade Selection = Shade.White(0.24);

    /// <summary>The keyboard focus ring (WindowStyle.swift:81).</summary>
    public static readonly Shade FocusRing = Shade.White(0.7);

    /// <summary>Notes under a setting (Globe key and fn notes, GeneralPane.swift:164,188).</summary>
    public static readonly Shade NoteSurface = Shade.White(0.025);
}

/// <summary>Positions shared by all sections (WindowStyle.swift:26-42).</summary>
public static class Grid
{
    public const double SidebarWidth = 216;     // WindowStyle.swift:27
    public const double HeaderHeight = 76;      // WindowStyle.swift:30
    public const double HeaderLine = 48;        // WindowStyle.swift:31
    public const double Gutter = 32;            // WindowStyle.swift:32
    public const double ColumnMax = 680;        // WindowStyle.swift:34
    public const double CardRadius = 10;        // WindowStyle.swift:35
    public const double ControlRadius = 6;      // WindowStyle.swift:36
    public const double ControlHeight = 26;     // WindowStyle.swift:37
    public const double RowInset = 16;          // WindowStyle.swift:38
    public const double DefaultWidth = 900, DefaultHeight = 660;   // WindowStyle.swift:40
    public const double MinimumWidth = 760, MinimumHeight = 520;   // WindowStyle.swift:41
    /// <summary>Hairlines are one device pixel (WindowStyle.swift:67-70, 88-91); the view sets this from the DPI.</summary>
    public const double Hairline = 1;
    /// <summary>Header row height: the title, word mark and search field are 28 tall, centred on <see cref="HeaderLine"/> (SettingsView.swift:138).</summary>
    public const double HeaderRow = 28;
    public const double HeaderTop = HeaderLine - HeaderRow / 2;                     // SettingsView.swift:139
    public const double HeaderBottom = HeaderHeight - HeaderLine - HeaderRow / 2;   // SettingsView.swift:140
    /// <summary>The column with its gutters, so a centred element of this maximum width puts the content at <see cref="ColumnMax"/>.</summary>
    public const double ColumnOuterMax = ColumnMax + 2 * Gutter;
}

/// <summary>The type scale (point size, weight, line spacing), with the Swift line each is from.</summary>
public static class TypeScale
{
    public static readonly TextStyle Title = new(20, Weight.Semibold, Tracking: -0.2);       // SettingsView.swift:124-125
    public static readonly TextStyle WordMark = new(18, Weight.Heavy, Tracking: 0.3);        // SettingsView.swift:224-226
    public static readonly TextStyle SidebarItem = new(13, Weight.Medium);                   // SettingsView.swift:324
    public static readonly TextStyle SidebarSymbol = new(13, Weight.Medium);                 // SettingsView.swift:319
    public static readonly TextStyle Version = new(11, Weight.Regular);                      // SettingsView.swift:274
    public static readonly TextStyle SectionLabel = new(11, Weight.Medium, Tracking: 0.7);   // WindowStyle.swift:128-129
    public static readonly TextStyle RowTitle = new(13, Weight.Medium);                      // WindowStyle.swift:169
    public static readonly TextStyle RowDetail = new(12, Weight.Regular, LineSpacing: 1.5);  // WindowStyle.swift:173-175
    public static readonly TextStyle RowNotice = new(12, Weight.Medium, LineSpacing: 1.5);   // WindowStyle.swift:173-175
    public static readonly TextStyle Button = new(12, Weight.Medium);                        // WindowStyle.swift:257
    public static readonly TextStyle ButtonProminent = new(12, Weight.Semibold);             // WindowStyle.swift:257
    public static readonly TextStyle IconButton = new(12, Weight.Medium);                    // WindowStyle.swift:285
    public static readonly TextStyle PopupValue = new(12, Weight.Medium);                    // WindowStyle.swift:305
    public static readonly TextStyle PopupChevron = new(8.5, Weight.Semibold);               // WindowStyle.swift:310
    public static readonly TextStyle PopupRow = new(13, Weight.Regular);                     // WindowStyle.swift:437
    public static readonly TextStyle PopupRowTicked = new(13, Weight.Medium);                // WindowStyle.swift:437
    public static readonly TextStyle Field = new(13, Weight.Regular);                        // SettingsView.swift:427, DictionaryPane.swift:60
    public static readonly TextStyle EmptyTitle = new(14, Weight.Semibold);                  // WindowStyle.swift:552
    public static readonly TextStyle EmptyMessage = new(12, Weight.Regular, LineSpacing: 2); // WindowStyle.swift:556-558
    public static readonly TextStyle EmptySymbol = new(16, Weight.Regular);                  // WindowStyle.swift:545
    public static readonly TextStyle Footnote = new(11, Weight.Regular);                     // GeneralPane.swift:84
    public static readonly TextStyle Note = new(12, Weight.Regular, LineSpacing: 1.5);       // GeneralPane.swift:154-156
    public static readonly TextStyle NoteSymbol = new(12, Weight.Medium);                    // GeneralPane.swift:150
    public static readonly TextStyle Keycap = new(11.5, Weight.Medium);                      // HotkeyRecorder.swift:127
    public static readonly TextStyle RecorderPrompt = new(12, Weight.Medium);                // HotkeyRecorder.swift:29
    public static readonly TextStyle SearchSymbol = new(11, Weight.Medium);                  // SettingsView.swift:422
    public static readonly TextStyle SearchClear = new(12, Weight.Regular);                  // SettingsView.swift:433
    public static readonly TextStyle DialogTitle = new(15, Weight.Semibold);                 // SettingsView.swift:165
    public static readonly TextStyle DialogMessage = new(12, Weight.Regular, LineSpacing: 2);// SettingsView.swift:169-171
    public static readonly TextStyle ModelTitle = new(12, Weight.Medium);                    // SettingsView.swift:493
    public static readonly TextStyle ModelDetail = new(11, Weight.Regular, LineSpacing: 1.5);// SettingsView.swift:499-502
    public static readonly TextStyle ProLine = new(13, Weight.Medium);                       // SettingsView.swift:402
    public static readonly TextStyle WordWritten = new(13, Weight.Medium);                   // DictionaryPane.swift:162
    public static readonly TextStyle WordHeard = new(13, Weight.Regular);                    // DictionaryPane.swift:166
    public static readonly TextStyle DictionaryNote = new(12, Weight.Regular, LineSpacing: 1.5); // DictionaryPane.swift:90-92
    public static readonly TextStyle HistoryTime = new(12, Weight.Regular);                  // HistoryPane.swift:277
    public static readonly TextStyle HistoryText = new(13, Weight.Regular, LineSpacing: 3);  // HistoryPane.swift:331-333
    public static readonly TextStyle HistoryShowAll = new(11, Weight.Medium);                // HistoryPane.swift:297
    public static readonly TextStyle HistoryCount = new(12, Weight.Regular);                 // HistoryPane.swift:60
    public static readonly TextStyle HistoryCopied = new(11, Weight.Medium);                 // HistoryPane.swift:344
    public static readonly TextStyle HistoryConfirm = new(11, Weight.Medium);                // HistoryPane.swift:353
    public static readonly TextStyle LanguageEmpty = new(12, Weight.Regular);                // LanguagePicker.swift:86
    public static readonly TextStyle SetupHeadingLine = new(13, Weight.Regular);             // SetupView.swift:105
    public static readonly TextStyle StepTitle = new(13, Weight.Medium);                     // SetupView.swift:368
    public static readonly TextStyle StepDetail = new(12, Weight.Regular, LineSpacing: 1.5); // SetupView.swift:371-374
    public static readonly TextStyle StepNumber = new(11, Weight.Medium);                    // SetupView.swift:402
    public static readonly TextStyle StepCheck = new(9, Weight.Heavy);                       // SetupView.swift:397
    public static readonly TextStyle Link = new(12, Weight.Medium);                          // SetupView.swift:472
    public static readonly TextStyle LargeKeycap = new(16, Weight.Medium);                   // SetupView.swift:488
    public static readonly TextStyle TryField = new(14, Weight.Regular);                     // SetupView.swift:509, 270
    public static readonly TextStyle TryLine = new(12, Weight.Regular);                      // SetupView.swift:331
    public static readonly TextStyle Privacy = new(11, Weight.Regular);                      // SetupView.swift:129
}

/// <summary>Sidebar (SettingsView.swift:209-344).</summary>
public static class SidebarMetrics
{
    public const double MarkSize = 18;           // :220
    public const double MarkSpacing = 9;         // :217
    public const double Leading = 20;            // :232, :278
    public const double ItemsInset = 12;         // :244, :251, :259
    public const double ItemsSpacing = 2;        // :239
    public const double StatusBottom = 14;       // :252
    public const double RuleInset = 20;          // :256
    public const double RuleBottom = 10;         // :257
    public const double ProBottom = 12;          // :260
    public const double VersionBottom = 16;      // :279
    public const double ItemHeight = 30;         // :334
    public const double ItemPadding = 8;         // :333
    public const double ItemSpacing = 10;        // :314
    public const double ItemSymbolBox = 16;      // :322
    public const double ItemMark = 13;           // :317
    public const double ItemBadge = 15;          // :326
    public const double ItemBadgeLead = -3;      // :328
    public static readonly Shade ItemSelectedInk = Shade.White(0.96);   // :332
    public static readonly Shade ItemHotInk = Shade.White(0.8);         // :332
    public static readonly Shade ItemInk = Shade.White(0.56);           // :332
    public static readonly Shade ItemSelectedKeyboard = Shade.White(0.13); // :335
    public static readonly Shade ItemSelected = Shade.White(0.09);      // :335
    public static readonly Shade ItemHot = Shade.White(0.045);          // :335
    public const double BadgeSelected = 1, BadgeHot = 0.9, BadgeRest = 0.72;   // :327
}

/// <summary>The PRO badge, as fractions of its height (SettingsView.swift:349-373).</summary>
public static class BadgeMetrics
{
    public const double Cut = 0.28;              // :360
    public const double FontSize = 0.62;         // :362
    public const double Tracking = 0.035;        // :364
    public const double Padding = 0.36;          // :368
    public const double HeaderHeight = 20;       // :127
    public const double HeaderSpacing = 8;       // :121
}

/// <summary>The header zone of every section (SettingsView.swift:119-145).</summary>
public static class HeaderMetrics
{
    public const double Spacing = 16;            // :120
    public const double SearchWidth = 220;       // :135
    public const double SearchSpacing = 6;       // :420
}

/// <summary>Cards, rows and controls (WindowStyle.swift).</summary>
public static class Controls
{
    public const double RowSpacing = 16;         // SettingRow, :166
    public const double RowTextSpacing = 3;      // :167
    public const double RowPaddingV = 12;        // :183
    public const double RowMinHeight = 48;       // :184
    public const double SectionGap = 28;         // GeneralPane.swift:24
    public const double LabelGap = 8;            // GeneralPane.swift:106
    public const double ContentTop = 4;          // GeneralPane.swift:89, SettingsView.swift:406
    public const double ContentBottom = 32;      // GeneralPane.swift:90

    // Toggle (WindowStyle.swift:195-226)
    public const double ToggleWidth = 32, ToggleHeight = 18, ToggleKnob = 14, ToggleKnobInset = 2;   // :208-211
    public static readonly Shade ToggleOn = Shade.White(0.92), ToggleOnHot = Shade.White(1);         // :205
    public static readonly Shade ToggleOff = Shade.White(0.12), ToggleOffHot = Shade.White(0.17);    // :205
    public static readonly Shade ToggleKnobOff = Shade.White(0.62);                                  // :207
    public static readonly Shade ToggleOffEdge = Shade.White(0.1);                                   // :212
    public const double DisabledOpacity = 0.4;                                                        // :218

    // Push button (WindowStyle.swift:242-269)
    public const double ButtonPadding = 10, ButtonPaddingProminent = 12;                              // :260
    public static readonly Shade ButtonSurface = Shade.White(0.07);                                   // :255
    public static readonly Shade ButtonSurfaceHot = Shade.White(0.11);                                // 0.07 + 0.04, :253-255
    public static readonly Shade ButtonSurfacePressed = Shade.White(0.15);                            // 0.07 + 0.08
    public static readonly Shade QuietSurfaceHot = Shade.White(0.06);                                 // 0.04 x 1.5
    public static readonly Shade QuietSurfacePressed = Shade.White(0.12);                             // 0.08 x 1.5
    public static readonly Shade QuietInk = Shade.White(0.45);                                        // :254
    public static readonly Shade DisabledInk = Shade.White(0.3);                                      // :254
    public static readonly Shade ProminentSurface = Shade.White(0.92);                                // :255
    public static readonly Shade ProminentHot = Shade.White(1);
    public static readonly Shade ProminentPressed = Shade.White(0.78);

    // Icon button (WindowStyle.swift:278-293)
    public const double IconButtonSize = 24, IconButtonRadius = 5, IconGlyph = 14;                    // :283,287; HistoryPane.swift:359
    /// <summary>Search field symbols: the magnifier at 11 pt and the clear disc at 12 pt (SettingsView.swift:422,433).</summary>
    public const double IconGlyphSmall = 11, ClearGlyph = 12;
    /// <summary>The info symbol of a note row, 12 pt (GeneralPane.swift:150); the empty state's symbol, 16 pt (WindowStyle.swift:545).</summary>
    public const double NoteGlyph = 12, EmptyGlyph = 16;
    /// <summary>The chevron of a pop-up face, 8.5 pt (WindowStyle.swift:310), drawn in a square of that size.</summary>
    public const double ChevronGlyph = 8.5;
    public static readonly Shade IconHot = Shade.White(0.09), IconPressed = Shade.White(0.14);        // :288

    // Pop-up button and list (WindowStyle.swift:297-456)
    public const double PopupSpacing = 7, PopupLeading = 10, PopupTrailing = 8, PopupMaxWidth = 240;  // :303,313,314,354
    public static readonly Shade PopupSurfaceHot = Shade.White(0.11);                                 // :316
    public const double ListSpacing = 1, ListPadding = 6, ListMinWidth = 200;                         // :386,392,393
    public const double ListRuleV = 4, ListRuleH = 8;                                                  // :388
    public const double ListRowHeight = 28, ListRowRadius = 5, ListRowPadding = 8, ListRowSpacing = 12, Tick = 11;   // :433-447
    public static readonly Shade ListRowInk = Shade.White(0.7);                                       // :438
    public static readonly Shade ListRowHighlight = Shade.White(0.11), ListRowHot = Shade.White(0.08);// :448

    // Glyphs (WindowStyle.swift:468)
    public const double GlyphStroke = 1.15;
    public const double GlyphCanvas = 14;                                                              // :477

    // Text field (WindowStyle.swift:524-530)
    public const double FieldRadius = 7, FieldPadding = 9, FieldHeight = 28;
    public static readonly Shade FieldSurface = Shade.White(0.045), FieldSurfaceFocused = Shade.White(0.07);
    public static readonly Shade FieldEdgeFocused = Shade.White(0.5);

    // Focus ring (WindowStyle.swift:81)
    public const double FocusOutset = 3, FocusWidth = 1.5;

    // Empty state (WindowStyle.swift:541-574)
    public const double EmptyBox = 44, EmptyTitleTop = 16, EmptyMessageTop = 6, EmptyExampleTop = 10, EmptyMaxWidth = 300, EmptyLift = 40;

    // Note row under a setting (GeneralPane.swift:148-165)
    public const double NoteSpacing = 10, NotePaddingV = 10;

    // Scroller (WindowBehaviour.swift:37-88)
    public const double ScrollerInset = 3, ScrollerMinLength = 28, ScrollerWidth = 5, ScrollerWidthActive = 7, ScrollerHitWidth = 14;
    public static readonly Shade Scroller = Shade.White(0.24), ScrollerActive = Shade.White(0.42);
}

/// <summary>The shortcut recorder and its keycaps (HotkeyRecorder.swift:22-133).</summary>
public static class RecorderMetrics
{
    public const double Spacing = 4, Padding = 5, MinWidth = 72, MinHeight = 28;                      // :26,35,36
    public static readonly Shade Surface = Shade.White(0.05), SurfaceActive = Shade.White(0.09);      // :37
    public static readonly Shade EdgeActive = Shade.White(0.75);                                      // :39
    public const double KeycapRadius = 4.5, KeycapPadding = 6, KeycapMinWidth = 22, KeycapMinHeight = 20;   // :125-130
    public static readonly Shade KeycapSurface = Shade.White(0.1), KeycapEdge = Shade.White(0.16);    // :131-132
}

/// <summary>The model status block at the foot of the sidebar (SettingsView.swift:447-512).</summary>
public static class ModelStatusMetrics
{
    public const double Radius = 8, Padding = 10, Spacing = 8, TextSpacing = 3, TitleSpacing = 6;     // :488-491,508
    public const double BarHeight = 2, BarMinWidth = 2, Spinner = 14;                                  // :460,471,474
    public static readonly Shade BarTrack = Shade.White(0.14), BarFill = Shade.White(0.92);           // :470-471
}

/// <summary>The Clear History confirmation (SettingsView.swift:151-205).</summary>
public static class DialogMetrics
{
    public static readonly Shade Dim = Shade.Black(0.55);                                              // :159
    public static readonly Shade Surface = Shade.Solid(22.0 / 255);                                    // :193
    public static readonly Shade Edge = Shade.White(0.14);                                             // :194
    public static readonly Shade Shadow = Shade.Black(0.5);                                            // :195
    public const double ShadowRadius = 30, ShadowY = 12;                                               // :195
    public const double Radius = 12, Padding = 20, Width = 340, MessageTop = 6, ButtonsTop = 20, ButtonSpacing = 8;   // :157,173,182,174,191,192
    public const double ButtonHeight = 28, CancelMinWidth = 64;                                        // :177,179
}

/// <summary>Dictionary section (DictionaryPane.swift).</summary>
public static class DictionaryMetrics
{
    public const double BarTop = 4, BarBottom = 20, BarSpacing = 8, FieldHeight = 30, AddMinWidth = 56;  // :32,33,47,50,55
    public const double ListSpacing = 12, HeaderHeight = 34, RowHeight = 38, RowTrailing = 10, ColumnSpacing = 12;   // :69,78,179,178,71
    public static readonly Shade Flash = Shade.White(0.12), Hot = Shade.White(0.035);                 // :180
}

/// <summary>History section (HistoryPane.swift).</summary>
public static class HistoryMetrics
{
    public const double FooterHeight = 44;                                                             // :68
    public const double QuietButtonPull = -10;                                                         // :66
    public const double GroupSpacing = 24, LabelGap = 8, ListTop = 4, ListBottom = 24;                 // :82,84,102,103
    public const double RowSpacing = 14, TextSpacing = 6, RowTrailing = 68, RowPaddingV = 11;         // :275,281,305,306
    public const double ActionsTop = 7, ActionsTrailing = 10, ActionsSpacing = 2;                      // :312,313,358
    public const double CopiedSpacing = 5, CopiedHeight = 24, CopiedTrailing = 4, ConfirmHeight = 22, ConfirmTop = 1;   // :342-354
    public const int CollapsedLines = 4;                                                               // :260
    /// <summary>Added to the widest time's width (the Mac rounds it up and adds 1, :268).</summary>
    public const double TimeSlack = 1;                                                                 // :268
    /// <summary>
    /// The time sits this far down so its baseline meets the text's first baseline (the Mac's
    /// firstTextBaseline alignment, :275): both sit at the ascent share of their line boxes,
    /// the text's one line box taller.
    /// </summary>
    public static double TimeDrop => (TypeScale.HistoryText.SingleLine - TypeScale.HistoryTime.SingleLine) * Fonts.Ascent / Fonts.LineSpacing;
    public static readonly Shade TimeInk = Shade.White(0.42);                                         // :279
    public static readonly Shade TextInk = Shade.White(0.88);                                         // :332
    public static readonly Shade ShowAllHot = Shade.White(0.62), ShowAll = Shade.White(0.36);         // :298
    public static readonly Shade SelectedKeyboard = Shade.White(0.1), Selected = Shade.White(0.07), Hot = Shade.White(0.035);   // :307
}

/// <summary>The languages list (LanguagePicker.swift:58-105).</summary>
public static class LanguageListMetrics
{
    public const double SearchSpacing = 6, SearchPadding = 12, SearchHeight = 36;                      // :61,75,76
    public const double ListHeight = 296, Width = 232, TickClearance = 4;                              // :97,99,94
}

/// <summary>The first-run window (SetupView.swift).</summary>
public static class SetupMetrics
{
    public const double Width = 560, Height = 560, Gutter = 28, Bottom = 24;                          // :40,41,68
    public const double HeadingSpacing = 6, HeadingTop = 8, HeadingBottom = 22;                        // :98,119,120
    public const double RowSpacing = 12, RowBelowSpacing = 7, RowTextSpacing = 3, RowBelowIndent = 32, RowPaddingV = 13, RowMinHeight = 60;   // :364,363,366,384,387,388
    public const double Indicator = 20;                                                                // :407
    /// <summary>The done tick drawn as a glyph the size of the Mac's 9 point heavy checkmark symbol.</summary>
    public const double CheckGlyph = 9;                                                                // :397
    /// <summary>The loading spinner's frame (a small ProgressView scaled 0.8 in a 16 point frame).</summary>
    public const double Spinner = 16;                                                                  // :217-219
    public static readonly Shade IndicatorDone = Shade.White(0.9), IndicatorEdge = Shade.White(0.22);  // :395,400
    public const double BarTop = 2;                                                                    // :230
    public const double StepButtonPadding = 11;                                                        // :448
    public const double LinkSpacing = 6, LinkGap = 14;                                                 // :179,201
    public static readonly Shade LinkLine = Shade.White(0.28), LinkLineHot = Shade.White(0.6), LinkInk = Shade.White(0.74);   // :473-474
    public const double LinkRadius = 3;                                                                // :477
    // Try stage (:252-293)
    public const double KeycapsSpacing = 6, KeycapsTop = 8, KeycapsBottom = 20, HeadingBottomTry = 18;
    public const double FieldHeight = 220, PlaceholderLeading = 12, PlaceholderTop = 10;
    public static readonly Shade FieldSurface = Shade.White(0.045), FieldEdge = Shade.White(0.2);      // :277-278
    public const double FieldInsetX = 7, FieldInsetY = 10;                                             // :516
    public const double LineMinHeight = 18, LineTop = 12;                                              // :281-282
    public const double DoneMinWidth = 76;                                                             // :291
    public const double LargeKeycapRadius = 9, LargeKeycapPadding = 14, LargeKeycapMinWidth = 48, LargeKeycapMinHeight = 44;   // :486-491
    public static readonly Shade LargeKeycapSurface = Shade.White(0.1), LargeKeycapEdge = Shade.White(0.2);   // :492-493
}

/// <summary>Durations in seconds, all ease out unless noted.</summary>
public static class Motion
{
    public const double Toggle = 0.14;             // WindowStyle.swift:213
    public const double Confirmation = 0.14;       // SettingsView.swift:107
    public const double DictionaryAdd = 0.18;      // DictionaryPane.swift:118
    public const double DictionaryFlash = 1.2;     // DictionaryPane.swift:129 (hold, not a fade)
    public const double DictionaryFlashFade = 0.25;// DictionaryPane.swift:181
    public const double HistoryList = 0.18;        // HistoryPane.swift:137
    public const double HistoryExpand = 0.16;      // HistoryPane.swift:138
    public const double HistoryActions = 0.12;     // HistoryPane.swift:310-311
    public const double HistoryCopied = 1.4;       // HistoryPane.swift:166 (hold)
    public const double HistoryArmed = 3;          // HistoryPane.swift:178 (hold)
    public const double ScrollerFade = 0.18;       // WindowBehaviour.swift:85
    public const double ScrollerActive = 0.12;     // WindowBehaviour.swift:86
    public const double ScrollerSleep = 1.1;       // WindowBehaviour.swift:96 (hold)
    public const double SetupStage = 0.2;          // SetupView.swift:76
}

/// <summary>
/// Windows-only chrome numbers: they have no Mac source because the Mac draws no visible title
/// bar. The caption buttons follow the Windows 11 standard size so they sit where users reach.
/// </summary>
public static class ChromeMetrics
{
    /// <summary>Windows 11 caption button size in DIPs (the system's own buttons are 46 by 32).</summary>
    public const double CaptionButtonWidth = 46, CaptionButtonHeight = 32;
    /// <summary>Segoe Fluent Icons glyph size in the system caption buttons.</summary>
    public const double CaptionGlyph = 10;
    public static readonly Shade CaptionHot = Shade.White(0.09), CaptionPressed = Shade.White(0.14);
    /// <summary>Keeps the DWM shadow and Windows 11 rounded corners under a custom frame.</summary>
    public const double GlassBottom = 1;
}
