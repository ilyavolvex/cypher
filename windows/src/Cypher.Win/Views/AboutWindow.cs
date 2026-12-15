using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Cypher.Logic.Overlay;
using Cypher.Win.Overlay;

namespace Cypher.Win.Views;

/// <summary>
/// About Cypher (Mac: the standard About panel from <c>AppDelegate.showAbout</c>): the mark, the
/// name, the version, the copyright line from the Mac's Info.plist, and the credit the model's
/// licence asks for, with the bundled notices one click away. Always dark, like the other windows.
/// </summary>
internal sealed class AboutWindow : Window
{
    public const string Copyright = "Copyright 2026 Volvex AI Oy. MIT License.";
    /// <summary>The Mac says "via FluidAudio", its runtime; here the model runs on ONNX Runtime.</summary>
    public const string Credits = "Speech by NVIDIA Parakeet (CC BY 4.0) via ONNX Runtime.";
    public const string LicencesLink = "Licences";

    public AboutWindow(string versionLine)
    {
        Title = "About Cypher";
        Background = Res.Window;
        Foreground = Res.Text;
        FontFamily = Res.TextFont;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;

        var panel = new StackPanel { Margin = new Thickness(40, 28, 40, 24), Width = 260 };
        panel.Children.Add(new MarkVisual { Width = 54, Height = 54, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) });
        panel.Children.Add(Line("Cypher", 15, FontWeights.SemiBold, Res.Text));
        panel.Children.Add(Line(versionLine, 11, FontWeights.Normal, Res.Secondary, top: 4));
        panel.Children.Add(Line(Copyright, 11, FontWeights.Normal, Res.Secondary, top: 12));
        var credits = Line(Credits, 11, FontWeights.Normal, Res.Secondary, top: 12);
        var notices = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md");
        if (File.Exists(notices))
        {
            var link = new Hyperlink(new Run(LicencesLink)) { Foreground = Res.Text };
            // Notepad, because a .md file has no handler on a fresh Windows.
            link.Click += (_, _) => Process.Start(new ProcessStartInfo("notepad.exe", "\"" + notices + "\"") { UseShellExecute = true });
            credits.Inlines.Add(new LineBreak());
            credits.Inlines.Add(link);
        }
        panel.Children.Add(credits);
        Content = panel;
        // The standard title bar, made dark by the DWM like the other windows' frames.
        Chrome.Attach(this, panel);
    }

    private static TextBlock Line(string text, double size, FontWeight weight, Brush ink, double top = 0) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight,
        Foreground = ink,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, top, 0, 0),
    };

    /// <summary>The Cypher mark in white, from the same segments the pill draws.</summary>
    private sealed class MarkVisual : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc) =>
            SceneDrawing.Mark(dc, PillScene.BuildMark(0, 0, ActualWidth / PillMetrics.MarkSize, _ => 1));
    }
}
