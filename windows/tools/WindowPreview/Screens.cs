using SkiaSharp;
using Cypher.Logic.Views;
using static WindowPreview.Painter;
using LogicGrid = Cypher.Logic.Views.Grid;

namespace WindowPreview;

/// <summary>
/// The two windows, laid out as their XAML lays them out (SettingsWindow, GeneralPane,
/// DictionaryPane, HistoryPane, SetupWindow), reading every string and state from the view
/// models and every number from WindowMetrics. Coordinates are DIPs.
/// </summary>
internal static class Screens
{
    // Settings window (SettingsWindow.xaml)

    public static void Settings(Painter p, SettingsViewModel vm, double w, double h)
    {
        p.Fill(0, 0, w, h, Ink.Window);
        Sidebar(p, vm, h);
        p.Fill(LogicGrid.SidebarWidth, 0, LogicGrid.Hairline, h, Ink.Hairline);

        double x0 = LogicGrid.SidebarWidth + LogicGrid.Hairline, areaW = w - x0;
        var (colX, colW) = Column(x0, areaW);

        // Header: the title on the header line, the badge for Pro, History's search on the right.
        double rowTop = LogicGrid.HeaderTop;
        double titleW = Width(vm.Title, TypeScale.Title);
        p.Text(vm.Title, TypeScale.Title, Ink.Text, colX, rowTop + (LogicGrid.HeaderRow - LineBox(TypeScale.Title)) / 2);
        if (vm.ShowsBadge) p.Badge(colX + titleW + BadgeMetrics.HeaderSpacing, rowTop + LogicGrid.HeaderRow / 2, BadgeMetrics.HeaderHeight);
        if (vm.ShowsSearch) Search(p, vm.History, colX + colW - HeaderMetrics.SearchWidth, rowTop + (LogicGrid.HeaderRow - Controls.FieldHeight) / 2);
        if (vm.Scrolled) p.Fill(x0, LogicGrid.HeaderHeight - LogicGrid.Hairline, areaW, LogicGrid.Hairline, Ink.Hairline);

        p.Canvas.Save();
        p.Canvas.ClipRect(new SkiaSharp.SKRect((float)x0, (float)LogicGrid.HeaderHeight, (float)w, (float)h));
        double top = LogicGrid.HeaderHeight;
        switch (vm.Content)
        {
            case GeneralViewModel general: General(p, general, colX, colW, top); break;
            case DictionaryViewModel dictionary: Dictionary(p, dictionary, colX, colW, top, h); break;
            case HistoryViewModel history: History(p, history, x0, areaW, colX, colW, top, h); break;
            case ProViewModel pro: p.Text(pro.Line, TypeScale.ProLine, Ink.Text, colX, top + Controls.ContentTop); break;
        }
        p.Canvas.Restore();
        CaptionButtons(p, w, close: false);
    }

    /// <summary>The content column: at most ColumnMax wide inside the gutters, centred in the area.</summary>
    public static (double X, double W) Column(double x0, double areaW)
    {
        double outer = Math.Min(areaW, LogicGrid.ColumnOuterMax);
        return (x0 + (areaW - outer) / 2 + LogicGrid.Gutter, outer - 2 * LogicGrid.Gutter);
    }

    /// <summary>Windows caption buttons at the top right, in the window's greys.</summary>
    private static void CaptionButtons(Painter p, double w, bool close)
    {
        var glyphs = close ? new[] { WindowGeometry.CaptionClose }
            : new[] { WindowGeometry.CaptionMinimize, WindowGeometry.CaptionMaximize, WindowGeometry.CaptionClose };
        double x = w - glyphs.Length * ChromeMetrics.CaptionButtonWidth;
        foreach (var glyph in glyphs)
        {
            p.Glyph(glyph, x + (ChromeMetrics.CaptionButtonWidth - ChromeMetrics.CaptionGlyph) / 2,
                    (ChromeMetrics.CaptionButtonHeight - ChromeMetrics.CaptionGlyph) / 2, ChromeMetrics.CaptionGlyph, Ink.Secondary);
            x += ChromeMetrics.CaptionButtonWidth;
        }
    }

    private static void Sidebar(Painter p, SettingsViewModel vm, double h)
    {
        p.Fill(0, 0, LogicGrid.SidebarWidth, h, Ink.Sidebar);
        double rowTop = LogicGrid.HeaderTop, x = SidebarMetrics.Leading;
        p.Mark(x, rowTop + (LogicGrid.HeaderRow - SidebarMetrics.MarkSize) / 2, SidebarMetrics.MarkSize, Ink.WhiteFull);
        p.Text(vm.AppName, TypeScale.WordMark, Ink.WhiteFull, x + SidebarMetrics.MarkSize + SidebarMetrics.MarkSpacing,
               rowTop + (LogicGrid.HeaderRow - LineBox(TypeScale.WordMark)) / 2, condensed: true);

        double itemX = SidebarMetrics.ItemsInset, itemW = LogicGrid.SidebarWidth - 2 * SidebarMetrics.ItemsInset;
        double y = LogicGrid.HeaderHeight;
        foreach (var item in vm.Sections)
        {
            SidebarItem(p, item, itemX, y, itemW);
            y += SidebarMetrics.ItemHeight + SidebarMetrics.ItemsSpacing;
        }

        double versionTop = h - SidebarMetrics.VersionBottom - LineBox(TypeScale.Version);
        p.Text(vm.VersionLine, TypeScale.Version, Ink.Tertiary, SidebarMetrics.Leading, versionTop);
        double proTop = versionTop - SidebarMetrics.ProBottom - SidebarMetrics.ItemHeight;
        SidebarItem(p, vm.ProItem, itemX, proTop, itemW);
        double ruleY = proTop - SidebarMetrics.RuleBottom - LogicGrid.Hairline;
        p.Fill(SidebarMetrics.RuleInset, ruleY, LogicGrid.SidebarWidth - 2 * SidebarMetrics.RuleInset, LogicGrid.Hairline, Ink.Hairline);

        var status = vm.ModelStatus;
        if (!status.IsVisible) return;
        double pad = ModelStatusMetrics.Padding, innerW = itemW - 2 * pad;
        double detailH = TextHeight(status.Detail, TypeScale.ModelDetail, innerW);
        double height = 2 * pad + LineBox(TypeScale.ModelTitle) + ModelStatusMetrics.TextSpacing + detailH
                        + (status.ShowsBar ? ModelStatusMetrics.Spacing + ModelStatusMetrics.BarHeight : 0)
                        + (status.ShowsRetry ? ModelStatusMetrics.Spacing + LogicGrid.ControlHeight : 0);
        double top = ruleY - SidebarMetrics.StatusBottom - height;
        p.Fill(itemX, top, itemW, height, Ink.Card, ModelStatusMetrics.Radius);
        p.Edge(itemX, top, itemW, height, Ink.Border, ModelStatusMetrics.Radius);
        double cy = top + pad;
        p.Text(status.Title, TypeScale.ModelTitle, Ink.Text, itemX + pad, cy);
        if (status.ShowsSpinner) Spinner(p, itemX + itemW - pad - ModelStatusMetrics.Spinner, cy, ModelStatusMetrics.Spinner);
        cy += LineBox(TypeScale.ModelTitle) + ModelStatusMetrics.TextSpacing;
        cy += p.Text(status.Detail, TypeScale.ModelDetail, Ink.Secondary, itemX + pad, cy, innerW);
        if (status.ShowsBar)
        {
            cy += ModelStatusMetrics.Spacing;
            Bar(p, itemX + pad, cy, innerW, status.Fraction);
            cy += ModelStatusMetrics.BarHeight;
        }
        if (status.ShowsRetry)
        {
            cy += ModelStatusMetrics.Spacing;
            p.Button(status.RetryTitle, itemX + pad + ButtonWidth(status.RetryTitle), cy);
        }
    }

    private static void SidebarItem(Painter p, SidebarItem item, double x, double y, double w)
    {
        if (item.IsSelected) p.Fill(x, y, w, SidebarMetrics.ItemHeight, SidebarMetrics.ItemSelected, LogicGrid.ControlRadius);
        var ink = item.IsSelected ? SidebarMetrics.ItemSelectedInk : SidebarMetrics.ItemInk;
        double box = SidebarMetrics.ItemSymbolBox, bx = x + SidebarMetrics.ItemPadding, by = y + (SidebarMetrics.ItemHeight - box) / 2;
        if (item.IsPro) p.Mark(bx + (box - SidebarMetrics.ItemMark) / 2, by + (box - SidebarMetrics.ItemMark) / 2, SidebarMetrics.ItemMark, ink);
        else p.Glyph(item.Symbol, bx, by, box, ink);
        double tx = bx + box + SidebarMetrics.ItemSpacing;
        p.Text(item.Title, TypeScale.SidebarItem, ink, tx, y + (SidebarMetrics.ItemHeight - LineBox(TypeScale.SidebarItem)) / 2);
        if (item.IsPro)
            p.Badge(tx + Width(item.Title, TypeScale.SidebarItem) + SidebarMetrics.ItemSpacing + SidebarMetrics.ItemBadgeLead,
                    y + SidebarMetrics.ItemHeight / 2, SidebarMetrics.ItemBadge, item.IsSelected ? SidebarMetrics.BadgeSelected : SidebarMetrics.BadgeRest);
    }

    private static void Search(Painter p, HistoryViewModel vm, double x, double y)
    {
        double w = HeaderMetrics.SearchWidth, h = Controls.FieldHeight;
        p.Fill(x, y, w, h, Controls.FieldSurface, Controls.FieldRadius);
        p.Edge(x, y, w, h, Ink.Border, Controls.FieldRadius);
        double gx = x + Controls.FieldPadding;
        p.Glyph(WindowGeometry.Magnifier, gx, y + (h - Controls.IconGlyphSmall) / 2, Controls.IconGlyphSmall, Ink.Tertiary);
        double tx = gx + Controls.IconGlyphSmall + HeaderMetrics.SearchSpacing;
        bool empty = vm.Query.Length == 0;
        p.Text(empty ? vm.SearchPlaceholder : vm.Query, TypeScale.Field, empty ? Ink.Tertiary : Ink.Text, tx, y + (h - LineBox(TypeScale.Field)) / 2);
    }

    private static void Spinner(Painter p, double x, double y, double size)
    {
        double r = size / 2 - Controls.GlyphStroke;
        using var track = new SkiaSharp.SKPaint { Color = Color(ModelStatusMetrics.BarTrack), IsAntialias = true, Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = (float)Controls.GlyphStroke };
        using var arc = new SkiaSharp.SKPaint { Color = Color(Ink.Secondary), IsAntialias = true, Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = (float)Controls.GlyphStroke, StrokeCap = SkiaSharp.SKStrokeCap.Round };
        p.Canvas.DrawCircle((float)(x + size / 2), (float)(y + size / 2), (float)r, track);
        p.Canvas.DrawArc(new SkiaSharp.SKRect((float)(x + size / 2 - r), (float)(y + size / 2 - r), (float)(x + size / 2 + r), (float)(y + size / 2 + r)), -90, 90, false, arc);
    }

    private static void Bar(Painter p, double x, double y, double w, double fraction)
    {
        p.Fill(x, y, w, ModelStatusMetrics.BarHeight, ModelStatusMetrics.BarTrack, ModelStatusMetrics.BarHeight / 2);
        p.Fill(x, y, Math.Max(ModelStatusMetrics.BarMinWidth, w * fraction), ModelStatusMetrics.BarHeight, ModelStatusMetrics.BarFill, ModelStatusMetrics.BarHeight / 2);
    }

    // General (GeneralPane.xaml)

    /// <summary>One setting row: title, optional detail, control on the right; returns its height.</summary>
    private static double Row(Painter p, double cardX, double cardW, double y, string title, string? detail, double controlW, double controlH,
                              Action<double, double>? control, bool notice = false)
    {
        double textW = cardW - 2 * LogicGrid.RowInset - (controlW > 0 ? controlW + Controls.RowSpacing : 0);
        double textH = LineBox(TypeScale.RowTitle) + (detail is null ? 0 : Controls.RowTextSpacing + TextHeight(detail, TypeScale.RowDetail, textW));
        double contentH = Math.Max(Math.Max(Controls.RowMinHeight - 2 * Controls.RowPaddingV, textH), controlH);
        double top = y + Controls.RowPaddingV, tx = cardX + LogicGrid.RowInset;
        double ty = top + (contentH - textH) / 2;
        p.Text(title, TypeScale.RowTitle, Ink.Text, tx, ty);
        if (detail is not null)
            p.Text(detail, notice ? TypeScale.RowNotice : TypeScale.RowDetail, notice ? Ink.Text : Ink.Secondary, tx,
                   ty + LineBox(TypeScale.RowTitle) + Controls.RowTextSpacing, textW);
        control?.Invoke(cardX + cardW - LogicGrid.RowInset - controlW, top + (contentH - controlH) / 2);
        return contentH + 2 * Controls.RowPaddingV;
    }

    private static double PopupFaceWidth(string value) =>
        Math.Min(Controls.PopupMaxWidth, Controls.PopupLeading + Width(value, TypeScale.PopupValue) + Controls.PopupSpacing + Controls.ChevronGlyph + Controls.PopupTrailing);

    private static void PopupFace(Painter p, string value, double x, double y)
    {
        double w = PopupFaceWidth(value), h = LogicGrid.ControlHeight;
        p.Fill(x, y, w, h, Controls.ButtonSurface, LogicGrid.ControlRadius);
        p.Edge(x, y, w, h, Ink.Border, LogicGrid.ControlRadius);
        p.Text(value, TypeScale.PopupValue, Ink.Text, x + Controls.PopupLeading, y + (h - LineBox(TypeScale.PopupValue)) / 2);
        p.Glyph(WindowGeometry.UpDown, x + w - Controls.PopupTrailing - Controls.ChevronGlyph, y + (h - Controls.ChevronGlyph) / 2, Controls.ChevronGlyph, Ink.Tertiary);
    }

    private static (double W, double H) RecorderSize(ShortcutRecorder recorder)
    {
        double keys = recorder.Keycaps.Sum(k => Math.Max(RecorderMetrics.KeycapMinWidth, Width(k, TypeScale.Keycap) + 2 * RecorderMetrics.KeycapPadding) + RecorderMetrics.Spacing);
        return (Math.Max(RecorderMetrics.MinWidth, keys + 2 * RecorderMetrics.Padding), RecorderMetrics.MinHeight);
    }

    private static double Label(Painter p, string text, double x, double y) =>
        p.Text(text.ToUpperInvariant(), TypeScale.SectionLabel, Ink.Tertiary, x, y);

    public static void General(Painter p, GeneralViewModel vm, double colX, double colW, double top)
    {
        double y = top + Controls.ContentTop;

        if (vm.ShowsNotReady)
        {
            double bw = ButtonWidth(vm.FinishSetupTitle);
            double h = Row(new Painter(new SkiaSharp.SKCanvas(new SkiaSharp.SKBitmap(1, 1))), colX, colW, y, vm.NotReadyTitle, vm.NotReadyDetail, bw, LogicGrid.ControlHeight, null);
            p.Card(colX, y, colW, h);
            Row(p, colX, colW, y, vm.NotReadyTitle, vm.NotReadyDetail, bw, LogicGrid.ControlHeight, (cx, cy) => p.Button(vm.FinishSetupTitle, cx + bw, cy));
            y += h + Controls.SectionGap;
        }

        y += Label(p, vm.DictationLabel, colX, y) + Controls.LabelGap;
        double cardTop = y;
        var parts = new List<Action<Painter>>();
        // Measured on a throwaway canvas first so the card can be drawn under its rows.
        double Measure(Func<Painter, double> draw) => draw(new Painter(new SkiaSharp.SKCanvas(new SkiaSharp.SKBitmap(1, 1))));

        var (rw, rh) = RecorderSize(vm.Recorder);
        Func<Painter, double, double> shortcut = (q, yy) => Row(q, colX, colW, yy, vm.ShortcutTitle, vm.ShortcutLine, rw, rh, (cx, cy) =>
        {
            q.Fill(cx, cy, rw, rh, RecorderMetrics.Surface, LogicGrid.ControlRadius);
            q.Edge(cx, cy, rw, rh, Ink.Border, LogicGrid.ControlRadius);
            double keys = vm.Recorder.Keycaps.Sum(k => Math.Max(RecorderMetrics.KeycapMinWidth, Width(k, TypeScale.Keycap) + 2 * RecorderMetrics.KeycapPadding) + RecorderMetrics.Spacing);
            double kx = cx + (rw - keys) / 2 + RecorderMetrics.Spacing / 2;
            foreach (var key in vm.Recorder.Keycaps) kx += q.Keycap(key, kx, cy + rh / 2) + RecorderMetrics.Spacing;
        }, vm.ShortcutLineIsNotice);

        double NoteRow(Painter q, double yy)
        {
            double bw = ButtonWidth(vm.UseRightAltTitle);
            double textX = colX + LogicGrid.RowInset + Controls.NoteGlyph + Controls.NoteSpacing;
            double textW = colX + colW - (LogicGrid.RowInset + bw + Controls.NoteSpacing) - textX;
            double textH = TextHeight(vm.KeyNote, TypeScale.Note, textW) + 2 * Controls.NotePaddingV;
            double h = Math.Max(textH, LogicGrid.ControlHeight + 2 * Controls.NotePaddingV);
            q.RowDivider(colX, colW, yy);
            yy += LogicGrid.Hairline;
            q.Fill(colX + LogicGrid.Hairline, yy, colW - 2 * LogicGrid.Hairline, h, Ink.NoteSurface);
            q.Glyph(WindowGeometry.Info, colX + LogicGrid.RowInset, yy + (h - Controls.NoteGlyph) / 2, Controls.NoteGlyph, Ink.Tertiary);
            q.Text(vm.KeyNote, TypeScale.Note, Ink.Secondary, textX, yy + (h - textH) / 2 + Controls.NotePaddingV, textW);
            q.Button(vm.UseRightAltTitle, colX + colW - LogicGrid.RowInset, yy + (h - LogicGrid.ControlHeight) / 2);
            return LogicGrid.Hairline + h;
        }

        double faceW = PopupFaceWidth(vm.LanguageSummary);
        double DictationCard(Painter q)
        {
            double yy = cardTop;
            yy += shortcut(q, yy);
            if (vm.ShowsKeyNote) yy += NoteRow(q, yy);
            q.RowDivider(colX, colW, yy); yy += LogicGrid.Hairline;
            yy += Row(q, colX, colW, yy, vm.LanguagesTitle, vm.LanguageLine, faceW, LogicGrid.ControlHeight, (cx, cy) => PopupFace(q, vm.LanguageSummary, cx, cy));
            q.RowDivider(colX, colW, yy); yy += LogicGrid.Hairline;
            yy += Row(q, colX, colW, yy, vm.FillersTitle, vm.FillersDetail, Controls.ToggleWidth, Controls.ToggleHeight, (cx, cy) => q.Toggle(cx, cy, vm.RemoveFillers));
            q.RowDivider(colX, colW, yy); yy += LogicGrid.Hairline;
            yy += Row(q, colX, colW, yy, vm.VerbalFillersTitle, vm.VerbalFillersDetail, Controls.ToggleWidth, Controls.ToggleHeight, (cx, cy) => q.Toggle(cx, cy, vm.RemoveVerbalFillers));
            q.RowDivider(colX, colW, yy); yy += LogicGrid.Hairline;
            yy += Row(q, colX, colW, yy, vm.LiveTextTitle, vm.LiveTextDetail, Controls.ToggleWidth, Controls.ToggleHeight, (cx, cy) => q.Toggle(cx, cy, vm.LiveText));
            return yy - cardTop;
        }
        double ch = Measure(DictationCard);
        p.Card(colX, cardTop, colW, ch);
        DictationCard(p);
        y = cardTop + ch + Controls.SectionGap;

        y += Label(p, vm.SoundLabel, colX, y) + Controls.LabelGap;
        cardTop = y;
        double micW = PopupFaceWidth(vm.MicrophoneValue);
        double SoundCard(Painter q)
        {
            double yy = cardTop;
            yy += Row(q, colX, colW, yy, vm.MicrophoneTitle, vm.MicrophoneLine, micW, LogicGrid.ControlHeight, (cx, cy) => PopupFace(q, vm.MicrophoneValue, cx, cy));
            q.RowDivider(colX, colW, yy); yy += LogicGrid.Hairline;
            yy += Row(q, colX, colW, yy, vm.PlaySoundsTitle, null, Controls.ToggleWidth, Controls.ToggleHeight, (cx, cy) => q.Toggle(cx, cy, vm.PlaySounds));
            return yy - cardTop;
        }
        ch = Measure(SoundCard);
        p.Card(colX, cardTop, colW, ch);
        SoundCard(p);
        y = cardTop + ch + Controls.SectionGap;

        y += Label(p, vm.SystemLabel, colX, y) + Controls.LabelGap;
        cardTop = y;
        double SystemCard(Painter q) =>
            Row(q, colX, colW, cardTop, vm.StartAtLoginTitle, vm.StartAtLoginDetail, Controls.ToggleWidth, Controls.ToggleHeight, (cx, cy) => q.Toggle(cx, cy, vm.StartAtLogin));
        ch = Measure(SystemCard);
        p.Card(colX, cardTop, colW, ch);
        SystemCard(p);
        y = cardTop + ch + Controls.SectionGap - Controls.LabelGap;
        p.Text(vm.Attribution, TypeScale.Footnote, Ink.Tertiary, colX, y, colW);
    }

    // Dictionary (DictionaryPane.xaml)

    private static void Field(Painter p, string placeholder, string text, double x, double y, double w, double h)
    {
        p.Fill(x, y, w, h, Controls.FieldSurface, Controls.FieldRadius);
        p.Edge(x, y, w, h, Ink.Border, Controls.FieldRadius);
        bool empty = text.Length == 0;
        p.Text(empty ? placeholder : text, TypeScale.Field, empty ? Ink.Tertiary : Ink.Text, x + Controls.FieldPadding, y + (h - LineBox(TypeScale.Field)) / 2);
    }

    public static void Dictionary(Painter p, DictionaryViewModel vm, double colX, double colW, double top, double h)
    {
        double y = top + DictionaryMetrics.BarTop, fh = DictionaryMetrics.FieldHeight;
        double addW = Math.Max(DictionaryMetrics.AddMinWidth, ButtonWidth(vm.AddTitle));
        double star = (colW - DictionaryMetrics.BarSpacing - addW) / 2;
        Field(p, vm.WrittenPlaceholder, vm.NewWritten, colX, y, star, fh);
        Field(p, vm.HeardPlaceholder, vm.NewHeard, colX + star + DictionaryMetrics.BarSpacing, y, star - DictionaryMetrics.BarSpacing, fh);
        p.Button(vm.AddTitle, colX + colW, y, height: fh, minWidth: DictionaryMetrics.AddMinWidth, disabled: !vm.Add.CanExecute(null));
        y += fh + DictionaryMetrics.BarBottom;

        if (vm.IsEmpty)
        {
            Empty(p, WindowGeometry.Book, vm.EmptyTitle, vm.EmptyMessage, vm.EmptyExample, colX, colW, y, h);
            return;
        }

        double rowsH = DictionaryMetrics.HeaderHeight + LogicGrid.Hairline + vm.Rows.Count * DictionaryMetrics.RowHeight + (vm.Rows.Count - 1) * LogicGrid.Hairline;
        p.Card(colX, y, colW, rowsH);
        double avail = colW - LogicGrid.RowInset - DictionaryMetrics.RowTrailing - Controls.IconButtonSize;
        double c1 = colX + LogicGrid.RowInset, c2 = c1 + avail / 2;
        double hy = y + (DictionaryMetrics.HeaderHeight - LineBox(TypeScale.SectionLabel)) / 2;
        p.Text(vm.WrittenColumn.ToUpperInvariant(), TypeScale.SectionLabel, Ink.Tertiary, c1, hy);
        p.Text(vm.HeardColumn.ToUpperInvariant(), TypeScale.SectionLabel, Ink.Tertiary, c2, hy);
        y += DictionaryMetrics.HeaderHeight;
        p.Fill(colX, y, colW, LogicGrid.Hairline, Ink.Hairline);
        y += LogicGrid.Hairline;
        foreach (var row in vm.Rows)
        {
            if (!row.IsFirst) { p.RowDivider(colX, colW, y); y += LogicGrid.Hairline; }
            double ty = y + (DictionaryMetrics.RowHeight - LineBox(TypeScale.WordWritten)) / 2;
            // Each cell is a TextBox in a star column with a trailing gap; a TextBox clips what does not fit.
            double cell = avail / 2 - DictionaryMetrics.ColumnSpacing;
            foreach (var (text, style, ink, x) in new[] { (row.Written, TypeScale.WordWritten, Ink.Text, c1), (row.Heard, TypeScale.WordHeard, Ink.Secondary, c2) })
            {
                p.Canvas.Save();
                p.Canvas.ClipRect(SKRect.Create((float)x, (float)y, (float)cell, (float)DictionaryMetrics.RowHeight));
                p.Text(text, style, ink, x, ty);
                p.Canvas.Restore();
            }
            y += DictionaryMetrics.RowHeight;
        }
        p.Text(vm.Note, TypeScale.DictionaryNote, Ink.Tertiary, colX + LogicGrid.RowInset, y + DictionaryMetrics.ListSpacing, colW - LogicGrid.RowInset);
    }

    /// <summary>The empty state, centred in what is left of the pane and lifted a little.</summary>
    private static void Empty(Painter p, string glyph, string title, string message, string? example, double colX, double colW, double top, double bottom)
    {
        double mw = Controls.EmptyMaxWidth;
        double msgH = TextHeight(message, TypeScale.EmptyMessage, mw);
        var exampleStyle = TypeScale.EmptyMessage with { LineSpacing = 0 };
        double exH = example is null ? 0 : Controls.EmptyExampleTop + TextHeight(example, exampleStyle, mw);
        double contentH = Controls.EmptyBox + Controls.EmptyTitleTop + LineBox(TypeScale.EmptyTitle) + Controls.EmptyMessageTop + msgH + exH;
        double y = top + (bottom - top - Controls.EmptyLift - contentH) / 2;
        double cx = colX + colW / 2;
        p.Fill(cx - Controls.EmptyBox / 2, y, Controls.EmptyBox, Controls.EmptyBox, Ink.Card, LogicGrid.CardRadius);
        p.Edge(cx - Controls.EmptyBox / 2, y, Controls.EmptyBox, Controls.EmptyBox, Ink.Border, LogicGrid.CardRadius);
        p.Glyph(glyph, cx - Controls.EmptyGlyph / 2, y + (Controls.EmptyBox - Controls.EmptyGlyph) / 2, Controls.EmptyGlyph, Ink.Secondary);
        y += Controls.EmptyBox + Controls.EmptyTitleTop;
        double tw = Width(title, TypeScale.EmptyTitle);
        p.Text(title, TypeScale.EmptyTitle, Ink.Text, cx - tw / 2, y);
        y += LineBox(TypeScale.EmptyTitle) + Controls.EmptyMessageTop;
        y += p.Text(message, TypeScale.EmptyMessage, Ink.Secondary, cx - mw / 2, y, mw, centre: true);
        if (example is not null) p.Text(example, exampleStyle, Ink.Tertiary, cx - mw / 2, y + Controls.EmptyExampleTop, mw, centre: true);
    }

    // History (HistoryPane.xaml)

    public static void History(Painter p, HistoryViewModel vm, double x0, double areaW, double colX, double colW, double top, double h)
    {
        double listBottom = h;
        if (vm.ShowsFooter)
        {
            listBottom = h - HistoryMetrics.FooterHeight - LogicGrid.Hairline;
            p.Fill(x0, listBottom, areaW, LogicGrid.Hairline, Ink.Hairline);
            double fy = listBottom + LogicGrid.Hairline;
            p.Text(vm.CountLabel, TypeScale.HistoryCount, Ink.Tertiary, colX, fy + (HistoryMetrics.FooterHeight - LineBox(TypeScale.HistoryCount)) / 2);
            p.Button(vm.ClearTitle, colX + colW - HistoryMetrics.QuietButtonPull, fy + (HistoryMetrics.FooterHeight - LogicGrid.ControlHeight) / 2, Kind.Quiet);
        }
        if (vm.ShowsNoHistory) { Empty(p, WindowGeometry.Clock, vm.NoHistoryTitle, vm.NoHistoryMessage, null, colX, colW, top, listBottom); return; }
        if (vm.ShowsNoResults) { Empty(p, WindowGeometry.Magnifier, vm.NoResultsTitle, vm.NoResultsMessage, null, colX, colW, top, listBottom); return; }

        p.Canvas.Save();
        p.Canvas.ClipRect(new SkiaSharp.SKRect((float)x0, (float)top, (float)(x0 + areaW), (float)listBottom));
        double y = top, timeW = Width(vm.TimeSample, TypeScale.HistoryTime) + HistoryMetrics.TimeSlack;
        foreach (var entry in vm.Entries)
        {
            if (y > listBottom) break;
            if (entry is HistoryDay day)
            {
                y += day.First ? HistoryMetrics.ListTop : HistoryMetrics.GroupSpacing;
                y += Label(p, day.Title, colX, y) + HistoryMetrics.LabelGap;
                continue;
            }
            var row = (HistoryRow)entry;
            double textX = colX + LogicGrid.RowInset + timeW + HistoryMetrics.RowSpacing;
            double textW = colX + colW - HistoryMetrics.RowTrailing - textX;
            int lines = Wrap(row.Text, TypeScale.HistoryText, textW).Count;
            bool overflows = lines > HistoryMetrics.CollapsedLines;
            // ClampedText: the lines at their pitch, less the spacing after the last.
            double textH = Math.Min(lines, HistoryMetrics.CollapsedLines) * TypeScale.HistoryText.LineHeight - TypeScale.HistoryText.LineSpacing;
            double rowH = 2 * HistoryMetrics.RowPaddingV + textH + (overflows ? HistoryMetrics.TextSpacing + LineBox(TypeScale.HistoryShowAll) : 0);
            double divider = row.IsFirstInDay ? 0 : LogicGrid.Hairline;
            double total = divider + rowH;
            // The day's card drawn row by row, as the template does: each row its share of the edge.
            double r = LogicGrid.CardRadius, hl = LogicGrid.Hairline;
            double rt = row.IsFirstInDay ? r : 0, rb = row.IsLastInDay ? r : 0;
            using (var fill = new SkiaSharp.SKPaint { Color = Color(Ink.Card), IsAntialias = true })
            using (var edge = new SkiaSharp.SKPaint { Color = Color(Ink.Hairline), IsAntialias = true, Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = (float)hl })
            {
                var rect = new SkiaSharp.SKRect((float)colX, (float)y, (float)(colX + colW), (float)(y + total));
                using var shape = new SkiaSharp.SKRoundRect();
                shape.SetRectRadii(rect, [new((float)rt, (float)rt), new((float)rt, (float)rt), new((float)rb, (float)rb), new((float)rb, (float)rb)]);
                p.Canvas.DrawRoundRect(shape, fill);
                // The stroke runs past the open ends, clipped off there, so the sides join row to row.
                p.Canvas.Save();
                p.Canvas.ClipRect(rect);
                var outline = new SkiaSharp.SKRect(rect.Left + 0.5f, rect.Top + (row.IsFirstInDay ? 0.5f : -(float)r), rect.Right - 0.5f, rect.Bottom + (row.IsLastInDay ? -0.5f : (float)r));
                using var stroke = new SkiaSharp.SKRoundRect();
                stroke.SetRectRadii(outline, [new((float)rt, (float)rt), new((float)rt, (float)rt), new((float)rb, (float)rb), new((float)rb, (float)rb)]);
                p.Canvas.DrawRoundRect(stroke, edge);
                p.Canvas.Restore();
            }
            if (divider > 0) p.RowDivider(colX, colW, y);
            double ry = y + divider + HistoryMetrics.RowPaddingV;
            p.Text(row.Time, TypeScale.HistoryTime, HistoryMetrics.TimeInk, colX + LogicGrid.RowInset, ry + HistoryMetrics.TimeDrop);
            p.Text(row.Text, TypeScale.HistoryText, HistoryMetrics.TextInk, textX, ry, textW, HistoryMetrics.CollapsedLines);
            if (overflows) p.Text(row.ShowAllText, TypeScale.HistoryShowAll, HistoryMetrics.ShowAll, textX, ry + textH + HistoryMetrics.TextSpacing);
            y += total;
        }
        p.Canvas.Restore();
    }

    // First-run window (SetupWindow.xaml)

    public static void Setup(Painter p, SetupViewModel vm)
    {
        double w = SetupMetrics.Width, h = SetupMetrics.Height, x = SetupMetrics.Gutter, cw = w - 2 * SetupMetrics.Gutter;
        p.Fill(0, 0, w, h, Ink.Window);
        CaptionButtons(p, w, close: true);
        double rowTop = LogicGrid.HeaderTop;
        p.Mark(x, rowTop + (LogicGrid.HeaderRow - SidebarMetrics.MarkSize) / 2, SidebarMetrics.MarkSize, Ink.WhiteFull);
        p.Text(vm.AppName, TypeScale.WordMark, Ink.WhiteFull, x + SidebarMetrics.MarkSize + SidebarMetrics.MarkSpacing,
               rowTop + (LogicGrid.HeaderRow - LineBox(TypeScale.WordMark)) / 2, condensed: true);
        double y = LogicGrid.HeaderHeight, bottom = h - SetupMetrics.Bottom;

        if (!vm.IsComplete)
        {
            y += SetupMetrics.HeadingTop;
            y += p.Text(vm.StepsTitle, TypeScale.Title, Ink.Text, x, y);
            y += SetupMetrics.HeadingSpacing;
            y += p.Text(vm.ProgressLine, TypeScale.SetupHeadingLine, Ink.Secondary, x, y, cw);
            y += SetupMetrics.HeadingBottom;
            double StepsCard(Painter q)
            {
                double yy = y;
                foreach (var step in vm.Steps)
                {
                    if (!step.IsFirst) { q.RowDivider(x, cw, yy); yy += LogicGrid.Hairline; }
                    yy += Step(q, step, x, cw, yy);
                }
                return yy - y;
            }
            double ch = StepsCard(new Painter(new SkiaSharp.SKCanvas(new SkiaSharp.SKBitmap(1, 1))));
            p.Card(x, y, cw, ch);
            StepsCard(p);
            p.Text(vm.PrivacyLine, TypeScale.Privacy, Ink.Tertiary, x, bottom - TextHeight(vm.PrivacyLine, TypeScale.Privacy, cw), cw);
            return;
        }

        // Try stage.
        y += SetupMetrics.KeycapsTop;
        double kx = x;
        // The keycaps are the recorder's face; while it listens, one keycap-sized box with the
        // recorder's bright edge says "Press a key" (SetupWindow.xaml).
        var caps = vm.Recorder.IsListening ? [vm.Recorder.Prompt] : vm.Keycaps;
        foreach (var key in caps)
        {
            double kw = Math.Max(SetupMetrics.LargeKeycapMinWidth, Width(key, TypeScale.LargeKeycap) + 2 * SetupMetrics.LargeKeycapPadding);
            double kh = Math.Max(SetupMetrics.LargeKeycapMinHeight, LineBox(TypeScale.LargeKeycap));
            p.Fill(kx, y, kw, kh, SetupMetrics.LargeKeycapSurface, SetupMetrics.LargeKeycapRadius);
            p.Edge(kx, y, kw, kh, vm.Recorder.IsListening ? RecorderMetrics.EdgeActive : SetupMetrics.LargeKeycapEdge, SetupMetrics.LargeKeycapRadius);
            p.Text(key, TypeScale.LargeKeycap, Ink.Text, kx, y + (kh - LineBox(TypeScale.LargeKeycap)) / 2, centre: true, boxWidth: kw);
            kx += kw + SetupMetrics.KeycapsSpacing;
        }
        y += SetupMetrics.LargeKeycapMinHeight + SetupMetrics.KeycapsBottom;
        y += p.Text(vm.TryTitle, TypeScale.Title, Ink.Text, x, y);
        y += SetupMetrics.HeadingSpacing;
        y += p.Text(vm.TryLine, TypeScale.SetupHeadingLine, Ink.Secondary, x, y, cw);
        y += SetupMetrics.HeadingBottomTry;
        p.Fill(x, y, cw, SetupMetrics.FieldHeight, SetupMetrics.FieldSurface, LogicGrid.CardRadius);
        p.Edge(x, y, cw, SetupMetrics.FieldHeight, SetupMetrics.FieldEdge, LogicGrid.CardRadius);
        if (vm.ShowsPlaceholder) p.Text(vm.Placeholder, TypeScale.TryField, Ink.Tertiary, x + SetupMetrics.PlaceholderLeading, y + SetupMetrics.PlaceholderTop);
        else p.Text(vm.TryText, TypeScale.TryField, Ink.Text, x + SetupMetrics.FieldInsetX, y + SetupMetrics.FieldInsetY, cw - 2 * SetupMetrics.FieldInsetX);
        y += SetupMetrics.FieldHeight + SetupMetrics.LineTop;
        var lead = vm.FooterIsNotice ? TypeScale.TryLine with { Weight = Weight.Medium } : TypeScale.TryLine;
        if (vm.FooterLink.Length > 0)
        {
            // The key prompt: quiet lead, then the white underlined link (a Hyperlink, Medium).
            var linkStyle = TypeScale.TryLine with { Weight = Weight.Medium };
            p.Text(vm.Footer, lead, Ink.Secondary, x, y);
            double lx = x + Width(vm.Footer + " ", lead), lw = Width(vm.FooterLink, linkStyle);
            p.Text(vm.FooterLink, linkStyle, Ink.Text, lx, y);
            // WPF's underline sits just under the baseline, one hairline thick.
            double baseline = y + LineBox(linkStyle) * Ascent / Spacing;
            p.Fill(lx, Math.Round(baseline + 1.5), lw, LogicGrid.Hairline, Ink.Text);
        }
        else if (vm.Footer.Length > 0) p.Text(vm.Footer, lead, vm.FooterIsNotice ? Ink.Text : Ink.Secondary, x, y, cw);
        double by = bottom - LogicGrid.ControlHeight;
        p.Button(vm.ChangeShortcutTitle, x + HistoryMetrics.QuietButtonPull + ButtonWidth(vm.ChangeShortcutTitle, Kind.Quiet), by, Kind.Quiet,
                 inkOverride: vm.ShowsKeyPrompt ? Ink.Text : null);
        p.Button(vm.DoneTitle, x + cw, by, Kind.StepProminent, minWidth: SetupMetrics.DoneMinWidth);
    }

    private static double Step(Painter p, SetupStepRow step, double cardX, double cardW, double y)
    {
        double ind = SetupMetrics.Indicator, tx = cardX + LogicGrid.RowInset + ind + SetupMetrics.RowSpacing;
        var kind = step.Prominent ? Kind.StepProminent : Kind.Step;
        double trailing = step.ShowsAction ? ButtonWidth(step.ActionTitle, kind) + SetupMetrics.RowSpacing
                        : step.ShowsSpinner ? SetupMetrics.Spinner + SetupMetrics.RowSpacing : 0;
        double textW = cardX + cardW - LogicGrid.RowInset - trailing - tx;
        double textH = LineBox(TypeScale.StepTitle) + SetupMetrics.RowTextSpacing + TextHeight(step.Detail, TypeScale.StepDetail, textW);
        double controlH = step.ShowsAction ? LogicGrid.ControlHeight : step.ShowsSpinner ? SetupMetrics.Spinner : 0;
        double gridH = Math.Max(Math.Max(textH, ind), controlH);
        double below = step.ShowsBar ? SetupMetrics.RowBelowSpacing + SetupMetrics.BarTop + ModelStatusMetrics.BarHeight : 0;
        double contentH = Math.Max(SetupMetrics.RowMinHeight - 2 * SetupMetrics.RowPaddingV, gridH + below);
        double top = y + SetupMetrics.RowPaddingV;
        // The grid sits at the top of the row's content; extra min height goes below it (StackPanel).
        double gy = top;
        double ix = cardX + LogicGrid.RowInset, iy = gy + (gridH - ind) / 2;
        if (step.Done)
        {
            p.Fill(ix, iy, ind, ind, SetupMetrics.IndicatorDone, ind / 2);
            p.Glyph(WindowGeometry.Tick, ix + (ind - SetupMetrics.CheckGlyph) / 2, iy + (ind - SetupMetrics.CheckGlyph) / 2, SetupMetrics.CheckGlyph, Ink.Window);
        }
        else
        {
            p.Edge(ix, iy, ind, ind, SetupMetrics.IndicatorEdge, ind / 2);
            p.Text(step.NumberText, TypeScale.StepNumber, Ink.Secondary, ix, iy + (ind - LineBox(TypeScale.StepNumber)) / 2, centre: true, boxWidth: ind);
        }
        double ty = gy + (gridH - textH) / 2;
        p.Text(step.Title, TypeScale.StepTitle, step.Done ? Ink.Secondary : Ink.Text, tx, ty);
        p.Text(step.Detail, TypeScale.StepDetail, step.Done ? Ink.Tertiary : Ink.Secondary, tx, ty + LineBox(TypeScale.StepTitle) + SetupMetrics.RowTextSpacing, textW);
        double right = cardX + cardW - LogicGrid.RowInset;
        if (step.ShowsAction) p.Button(step.ActionTitle, right, gy + (gridH - LogicGrid.ControlHeight) / 2, kind);
        else if (step.ShowsSpinner) Spinner(p, right - SetupMetrics.Spinner, gy + (gridH - SetupMetrics.Spinner) / 2, SetupMetrics.Spinner);
        if (step.ShowsBar)
        {
            double bx = cardX + LogicGrid.RowInset + SetupMetrics.RowBelowIndent;
            Bar(p, bx, gy + gridH + SetupMetrics.RowBelowSpacing + SetupMetrics.BarTop, right - bx, step.BarFraction);
        }
        return contentH + 2 * SetupMetrics.RowPaddingV;
    }
}
