using Cypher.Logic.Overlay;
using SkiaSharp;

// Renders the pill from Cypher.Logic's PillScene (the same list the WPF window draws) to PNG,
// and compares it pixel by pixel with the Mac's approved proofs (handoff/pill-v4).
//
//   dotnet run -- <output folder> [<Mac pill-v4 folder>]
//
// Writes: mine-recording@2x.png and mine-processing@2x.png (the Mac tiles' exact setup),
// compare-*.png (Mac | Windows | difference, 4x hard pixels), scale-*.png (100, 125, 150, 175,
// 200 percent), recording/ and processing/ frame sequences with contact sheets, and prints the
// measured differences.

var output = args.Length > 0 ? args[0] : "pill-preview";
var macFolder = args.Length > 1 ? args[1] : null;
Directory.CreateDirectory(output);

// The Mac proof tile (PillCompareRenderer.swift): 140 x 62 points, the pill 12 points from the
// top left, on a flat dark desktop colour.
const double TileWidth = 140, TileHeight = 62, Inset = 12;
var desktop = new SKColor(14, 18, 28); // sRGB (0.055, 0.07, 0.11) at 8 bits
PillContent recordingStill = new PillContent.Bars([6, 10, 14, 16, 14, 10, 6]);
PillContent processingStill = new PillContent.Processing(3);

foreach (var (name, content) in new[] { ("recording", recordingStill), ("processing", processingStill) })
{
    using var mine = Tile(content, 2);
    Save(mine, Path.Combine(output, $"mine-{name}@2x.png"));
    if (macFolder is null) continue;
    using var mac = SKBitmap.Decode(Path.Combine(macFolder, $"cypher-{name}@2x.png"));
    Compare(name, mac, mine);
}

foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
{
    using var bitmap = Tile(recordingStill, scale);
    Save(bitmap, Path.Combine(output, $"scale-{scale * 100:0}.png"));
}

RecordingSequence();
ProcessingSequence();

// v1.1: the locked pill and the live text frame above it.
foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
{
    using var locked = Tile(new PillContent.Bars([6, 10, 14, 16, 14, 10, 6], Locked: true), scale);
    Save(locked, Path.Combine(output, $"locked-{scale * 100:0}.png"));
}
using (var mine = Tile(recordingStill, 4))
using (var locked = Tile(new PillContent.Bars([6, 10, 14, 16, 14, 10, 6], Locked: true), 4))
using (var pair = new SKBitmap(mine.Width * 2, mine.Height))
using (var pairCanvas = new SKCanvas(pair))
{
    // Hold and locked side by side at 4x, so the closed ring can be judged against the C.
    pairCanvas.DrawBitmap(mine, 0, 0);
    pairCanvas.DrawBitmap(locked, mine.Width, 0);
    Save(pair, Path.Combine(output, "locked-compare@4x.png"));
}
LiveTextShots.Render(output);
return;

SKBitmap Tile(PillContent content, double scale)
{
    var bitmap = new SKBitmap((int)Math.Round(TileWidth * scale), (int)Math.Round(TileHeight * scale));
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(desktop);
    // The scene's window starts one margin before the pill.
    var (_, _, margin) = PillScene.Size(scale);
    canvas.Translate((float)(PillScene.R(Inset * scale) - margin), (float)(PillScene.R(Inset * scale) - margin));
    Draw(canvas, PillScene.Build(content, scale));
    return bitmap;
}

// The same drawing order and primitives as Cypher.Win's PillVisual: shadow, fill, edge ring,
// mark segments, bars (SceneArt.cs).
static void Draw(SKCanvas canvas, PillScene scene) => SceneArt.Draw(canvas, scene);


static void Save(SKBitmap bitmap, string path)
{
    using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
    File.WriteAllBytes(path, data.ToArray());
}

void Compare(string name, SKBitmap mac, SKBitmap mine)
{
    Console.WriteLine($"== {name} @2x: Mac {mac.Width}x{mac.Height}, Windows {mine.Width}x{mine.Height}");
    int w = Math.Min(mac.Width, mine.Width), h = Math.Min(mac.Height, mine.Height);
    long sum = 0; int max = 0, over8 = 0, over32 = 0;
    using var sheet = new SKBitmap(w * 3 * 4, h * 4);
    for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            var a = mac.GetPixel(x, y); var b = mine.GetPixel(x, y);
            int d = Math.Max(Math.Abs(a.Red - b.Red), Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue)));
            sum += d; max = Math.Max(max, d);
            if (d > 8) over8++;
            if (d > 32) over32++;
            byte dv = (byte)Math.Min(255, d * 4);
            for (int dy = 0; dy < 4; dy++)
                for (int dx = 0; dx < 4; dx++)
                {
                    sheet.SetPixel(x * 4 + dx, y * 4 + dy, a);
                    sheet.SetPixel((w + x) * 4 + dx, y * 4 + dy, b);
                    sheet.SetPixel((2 * w + x) * 4 + dx, y * 4 + dy, new SKColor(dv, dv, dv));
                }
        }
    Save(sheet, Path.Combine(output, $"compare-{name}.png"));
    Console.WriteLine($"   per-pixel channel difference: max {max}, mean {(double)sum / (w * h):0.00}, pixels > 8: {over8}, > 32: {over32} of {w * h}");
    foreach (var (label, bitmap) in new[] { ("Mac", mac), ("Windows", mine) })
    {
        var box = GrayBox(bitmap);
        int cy = box.Top + box.Height / 2;
        var bars = WhiteRuns(bitmap, cy, box.Left + 30, box.Right);
        var markRuns = WhiteRuns(bitmap, cy, box.Left, box.Left + 30);
        Console.WriteLine($"   {label,-8} pill box x {box.Left}..{box.Right - 1}, y {box.Top}..{box.Bottom - 1} ({box.Width} x {box.Height} px)");
        Console.WriteLine($"   {label,-8} fill at centre-left {Hex(bitmap.GetPixel(box.Left + 4, cy + 14))}, top edge {Hex(bitmap.GetPixel(box.Left + box.Width / 2, box.Top))}, bottom edge {Hex(bitmap.GetPixel(box.Left + box.Width / 2, box.Bottom - 1))}");
        Console.WriteLine($"   {label,-8} corner: first gray pixel in row {box.Top} at x {FirstGray(bitmap, box.Top)}, in row {box.Top + 4} at x {FirstGray(bitmap, box.Top + 4)}");
        Console.WriteLine($"   {label,-8} centre-row bright runs (x start-end): bars {string.Join(" ", bars)}; mark {string.Join(" ", markRuns)}");
        Console.WriteLine($"   {label,-8} bar heights (px, white >= 128 in column): {string.Join(" ", bars.Select(r => ColumnHeight(bitmap, (r.Start + r.End) / 2)))}");
        Console.WriteLine($"   {label,-8} brightest bar pixel {Hex(bitmap.GetPixel(bars.Count > 3 ? (bars[3].Start + bars[3].End) / 2 : box.Left + 70, cy))}");
    }
}

static string Hex(SKColor c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";

// Pixels of the pill (fill and edge are neutral gray; the desktop and the shadow on it are blue).
static bool IsGray(SKColor c) => Math.Abs(c.Red - c.Blue) <= 3 && Math.Abs(c.Red - c.Green) <= 3;

static SKRectI GrayBox(SKBitmap bitmap)
{
    int l = int.MaxValue, t = int.MaxValue, r = -1, b = -1;
    for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
            if (IsGray(bitmap.GetPixel(x, y))) { l = Math.Min(l, x); t = Math.Min(t, y); r = Math.Max(r, x); b = Math.Max(b, y); }
    return new SKRectI(l, t, r + 1, b + 1);
}

static int FirstGray(SKBitmap bitmap, int y)
{
    for (int x = 0; x < bitmap.Width; x++) if (IsGray(bitmap.GetPixel(x, y))) return x;
    return -1;
}

static List<(int Start, int End)> WhiteRuns(SKBitmap bitmap, int y, int from, int to)
{
    var runs = new List<(int, int)>();
    int start = -1;
    for (int x = from; x <= to; x++)
    {
        bool lit = x < to && bitmap.GetPixel(x, y).Red >= 64;
        if (lit && start < 0) start = x;
        if (!lit && start >= 0) { runs.Add((start, x - 1)); start = -1; }
    }
    return runs;
}

static int ColumnHeight(SKBitmap bitmap, int x)
{
    int n = 0;
    for (int y = 0; y < bitmap.Height; y++) if (bitmap.GetPixel(x, y).Red >= 128) n++;
    return n;
}

// Two seconds of synthetic speech through the real meter (PillModel at 60 fps, 48 kHz audio).
void RecordingSequence()
{
    var folder = Path.Combine(output, "recording");
    Directory.CreateDirectory(folder);
    var model = new PillModel();
    var speech = new SyntheticSpeech(48000);
    model.AudioSource = () => (speech.Next(800), 48000);
    model.Show(0);
    var frames = new List<SKBitmap>();
    for (int f = 1; f <= 180; f++)
    {
        model.Frame(f / 60.0);
        if (f % 6 != 0) continue; // keep 10 fps of the 60
        var bitmap = Tile(model.Content, 2);
        Save(bitmap, Path.Combine(folder, $"frame-{f:000}.png"));
        frames.Add(bitmap);
    }
    ContactSheet(frames, Path.Combine(output, "recording-sheet.png"));
}

// One lap of the travelling point, at the Mac compare sheet's 125 ms steps.
void ProcessingSequence()
{
    var folder = Path.Combine(output, "processing");
    Directory.CreateDirectory(folder);
    var frames = new List<SKBitmap>();
    for (int step = 0; step < 8; step++)
    {
        var bitmap = Tile(new PillContent.Processing(PillArt.Wave(step * 0.125)), 2);
        Save(bitmap, Path.Combine(folder, $"step-{step * 125:000}ms.png"));
        frames.Add(bitmap);
    }
    ContactSheet(frames, Path.Combine(output, "processing-sheet.png"));
}

static void ContactSheet(List<SKBitmap> frames, string path)
{
    int columns = 6, w = frames[0].Width, h = frames[0].Height;
    int rows = (frames.Count + columns - 1) / columns;
    using var sheet = new SKBitmap(w * columns, h * rows);
    using var canvas = new SKCanvas(sheet);
    canvas.Clear(SKColors.Black);
    for (int i = 0; i < frames.Count; i++) canvas.DrawBitmap(frames[i], i % columns * w, i / columns * h);
    Save(sheet, path);
    foreach (var f in frames) f.Dispose();
}

/// <summary>
/// Syllables of a voiced buzz (110 to 160 Hz with harmonics shaped by moving formants), with
/// fricative noise between some of them and short pauses: enough to move all seven bands.
/// </summary>
sealed class SyntheticSpeech(int rate)
{
    private readonly Random _random = new(7);
    private long _n;
    private double _phase;

    public float[] Next(int count)
    {
        var chunk = new float[count];
        for (int i = 0; i < count; i++, _n++)
        {
            double t = (double)_n / rate;
            double syllable = t * 4.2;                   // about four syllables a second
            int index = (int)syllable;
            double within = syllable - index;
            bool pause = index % 7 == 6;
            double envelope = pause ? 0 : Math.Pow(Math.Sin(Math.PI * within), 0.6) * (0.5 + 0.5 * ((index * 37) % 5) / 4.0);
            double pitch = 110 + 50 * Math.Sin(t * 1.3);
            _phase += 2 * Math.PI * pitch / rate;
            double formant1 = 300 + 500 * ((index * 13) % 7) / 6.0, formant2 = 900 + 1800 * ((index * 29) % 5) / 4.0;
            double voiced = 0;
            for (int k = 1; k <= 30; k++)
            {
                double f = k * pitch;
                double gain = 1.0 / k + 2 * Math.Exp(-Math.Pow((f - formant1) / 150, 2)) + Math.Exp(-Math.Pow((f - formant2) / 250, 2));
                voiced += gain * Math.Sin(k * _phase);
            }
            bool fricative = index % 3 == 2 && within < 0.3;
            double noise = fricative ? (_random.NextDouble() - 0.5) * 0.6 : (_random.NextDouble() - 0.5) * 0.002;
            chunk[i] = (float)(0.04 * envelope * voiced + noise * (fricative ? envelope : 1));
        }
        return chunk;
    }
}
