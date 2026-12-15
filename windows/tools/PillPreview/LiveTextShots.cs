using Cypher.Logic.Overlay;
using SkiaSharp;

/// <summary>
/// The live text frame above the pill, drawn from LiveTextLayout and LiveTextModel the way
/// Cypher.Win's LiveTextWindow draws it: the pill's surface at the model's height, anchored at
/// the bottom, the text bottom-anchored in a fixed 19 unit line box, clipped at the top padding,
/// the top line faded when lines are cut off. Segoe UI is not on a Mac, so words wrap with a
/// stand-in face; line boxes, paddings and colours are the app's.
/// </summary>
internal static class LiveTextShots
{
    private static readonly SKColor Desktop = new(14, 18, 28);
    private static readonly SKColor Page = new(246, 246, 246);
    /// <summary>Segoe UI's ascent share of the line box (WPF BlockLineHeight), as WindowPreview's Painter.</summary>
    private const double AscentShare = (2210.0 / 2048) / ((2210.0 + 514.0) / 2048);

    private static readonly (string Name, string Settled, string Tentative)[] Texts =
    [
        ("1-line", "Testing the", "live text"),
        ("3-lines", "Okay, so this is the live text frame. It sits right above the pill and fills in while I talk,",
                    "and these last words can still change"),
        ("max-overflow",
            "This first part is long gone by the time the frame is full, and it should leave quietly at the top. " +
            "Let me explain how the new build works. When you hold the key, the pill comes up and the microphone opens. " +
            "About once a second the model decodes everything said so far, and the words show up here. The settled part is white, " +
            "the newest words are dimmer because the next pass may still fix them. When the frame is full the oldest lines move " +
            "up and fade out at the top, so the latest thing you said is always right above the pill where your eyes already are.",
            "Then you let go and it pastes"),
        ("mixed", "Settled words are white and stay where they are.", "Tentative words are dimmer and may still change."),
        ("russian", "Привет, это проверка живого текста на русском языке. Слова переносятся целиком,",
                    "а последние ещё могут измениться"),
    ];

    public static void Render(string output)
    {
        var folder = Path.Combine(output, "live-text");
        Directory.CreateDirectory(folder);
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
            foreach (var (name, settled, tentative) in Texts)
            {
                using var shot = Shot(settled, tentative, scale, Desktop, locked: false, grow: null);
                Save(shot, Path.Combine(folder, $"{name}-{scale * 100:0}.png"));
            }
        // Over a light page (a document being dictated into), where the shadow and the edge show.
        using (var light = Shot(Texts[3].Settled, Texts[3].Tentative, 1.25, Page, locked: false, grow: null))
            Save(light, Path.Combine(folder, "mixed-over-light-125.png"));
        // Hands free: the closed ring under a running take.
        using (var locked = Shot(Texts[1].Settled, Texts[1].Tentative, 1.5, Desktop, locked: true, grow: null))
            Save(locked, Path.Combine(folder, "3-lines-locked-150.png"));
        // A new line arriving: the frame at 0, 1/3, 2/3 and the whole of the 0.14 s growth.
        var frames = new[] { 0.0, LiveTextLayout.Grow / 3, LiveTextLayout.Grow * 2 / 3, LiveTextLayout.Grow }
            .Select(t => Shot(Texts[1].Settled, Texts[1].Tentative, 1.5, Desktop, locked: false, grow: t)).ToList();
        using (var strip = new SKBitmap(frames.Sum(f => f.Width), frames[0].Height))
        using (var canvas = new SKCanvas(strip))
        {
            int x = 0;
            foreach (var f in frames) { canvas.DrawBitmap(f, x, 0); x += f.Width; f.Dispose(); }
            Save(strip, Path.Combine(folder, "growth-150.png"));
        }
    }

    /// <param name="grow">Null: the frame at rest. Otherwise seconds into the growth from one line fewer.</param>
    private static SKBitmap Shot(string settled, string tentative, double scale, SKColor background, bool locked, double? grow)
    {
        var work = new PixelRect(0, 0, (int)(1920 * scale), (int)(1040 * scale));
        var frame = LiveTextLayout.Place(work, scale);
        var pillWindow = OverlayPlacement.PillWindow(work, scale);
        int pad = (int)(16 * scale);
        int left = frame.Window.Left - pad, top = frame.Window.Top - pad;
        var bitmap = new SKBitmap(frame.Window.Width + 2 * pad, pillWindow.Bottom - top + pad);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(background);

        // The pill, live, at its own window's place.
        canvas.Save();
        canvas.Translate(pillWindow.Left - left, pillWindow.Top - top);
        SceneArt.Draw(canvas, PillScene.Build(new PillContent.Bars([6, 10, 14, 16, 14, 10, 6], locked), scale));
        canvas.Restore();

        // Lay the words out, count the lines, run the model as the window does.
        var (s, t) = LiveTextModel.Join(settled, tentative);
        using var font = new SKFont(Face(), (float)(LiveTextLayout.FontSize * scale)) { Subpixel = true, Edging = SKFontEdging.Antialias };
        double wrap = frame.SurfaceWidth - 2 * (frame.TextLeft - frame.Margin);
        var lines = Wrap(s, t, font, wrap);
        var model = new LiveTextModel();
        model.Show();
        double now;
        if (grow is { } g)
        {
            model.SetText(s, t, lines.Count - 1, 0);
            model.SetText(s, t, lines.Count, 1);
            now = 1 + g;
        }
        else
        {
            model.SetText(s, t, lines.Count, 0);
            now = 5;
        }

        canvas.Translate(frame.Window.Left - left, frame.Window.Top - top);
        double height = model.Height(now);
        var rect = frame.Surface(height);
        SceneArt.Surface(canvas, PillScene.BuildSurface(rect.X, rect.Y, rect.Width, rect.Height, scale));

        double lineBox = LiveTextLayout.LineHeight * scale;
        double textTop = frame.TextTop(height), textBottom = frame.TextBottom;
        // As LiveTextWindow.Draw: overflow fades below the text top; a growing frame reveals the
        // new top line through the padding, fading in; at rest a plain clip at the text top.
        bool growing = !model.Overflowing && model.Growing(now);
        double clipTop = growing ? rect.Y + Math.Max(1, PillScene.R(scale)) : textTop;
        double fadeFrom = clipTop, fadeTo = model.Overflowing ? textTop + LiveTextLayout.TopFade * scale : growing ? textTop : clipTop;
        canvas.Save();
        canvas.ClipRect(new SKRect(0, (float)clipTop, frame.Window.Width, (float)textBottom));
        canvas.SaveLayer();
        using var settledPaint = new SKPaint { Color = new SKColor(255, 255, 255, SceneArt.Byte(LiveTextLayout.SettledAlpha)), IsAntialias = true };
        using var tentativePaint = new SKPaint { Color = new SKColor(255, 255, 255, SceneArt.Byte(LiveTextLayout.TentativeAlpha)), IsAntialias = true };
        double firstTop = textBottom - lines.Count * lineBox;
        for (int i = 0; i < lines.Count; i++)
        {
            double baseline = firstTop + i * lineBox + lineBox * AscentShare;
            double x = frame.TextLeft;
            foreach (var (word, isTentative) in lines[i])
            {
                canvas.DrawText(word, (float)x, (float)baseline, SKTextAlign.Left, font, isTentative ? tentativePaint : settledPaint);
                x += font.MeasureText(word);
            }
        }
        if (fadeTo > fadeFrom)
        {
            // The window's OpacityMask: transparent at fadeFrom, opaque from fadeTo down.
            using var shader = SKShader.CreateLinearGradient(new SKPoint(0, (float)fadeFrom), new SKPoint(0, (float)fadeTo),
                [SKColors.Transparent, SKColors.Black], SKShaderTileMode.Clamp);
            using var mask = new SKPaint { Shader = shader, BlendMode = SKBlendMode.DstIn };
            canvas.DrawRect(new SKRect(0, (float)clipTop, frame.Window.Width, (float)textBottom), mask);
        }
        canvas.Restore();
        canvas.Restore();
        return bitmap;
    }

    /// <summary>
    /// Words wrapped as WPF wraps a TextBlock at a width: whole words, the space kept at the end
    /// of the line it follows. Each piece keeps whether it is tentative, for its brightness.
    /// </summary>
    private static List<List<(string Text, bool Tentative)>> Wrap(string settled, string tentative, SKFont font, double width)
    {
        var pieces = new List<(string, bool)>();
        void Add(string text, bool isTentative)
        {
            int start = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                if (i < text.Length && text[i] != ' ') continue;
                int end = Math.Min(i + 1, text.Length);
                if (end > start) pieces.Add((text[start..end], isTentative));
                start = end;
            }
        }
        Add(settled, false);
        Add(tentative, true);

        var lines = new List<List<(string, bool)>> { new() };
        double used = 0;
        foreach (var (piece, isTentative) in pieces)
        {
            double w = font.MeasureText(piece), ink = font.MeasureText(piece.TrimEnd());
            if (lines[^1].Count > 0 && used + ink > width)
            {
                lines.Add([]);
                used = 0;
            }
            lines[^1].Add((piece, isTentative));
            used += w;
        }
        return lines;
    }

    private static SKTypeface Face()
    {
        foreach (var family in new[] { "Segoe UI Variable Text", "Segoe UI", "Helvetica Neue", "Helvetica" })
            if (SKFontManager.Default.MatchFamily(family, SKFontStyle.Normal) is { } face) return face;
        return SKTypeface.Default;
    }

    private static void Save(SKBitmap bitmap, string path)
    {
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        Console.WriteLine(path);
    }
}
