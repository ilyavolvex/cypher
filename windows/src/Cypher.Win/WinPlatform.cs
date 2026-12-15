using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using Cypher.App;
using Cypher.Core;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Language;
using Cypher.Logic.Model;
using Cypher.Logic.Shell;
using Cypher.Win.Audio;
using Cypher.Win.Context;
using Cypher.Win.Input;
using Cypher.Win.Overlay;
using Cypher.Win.Paste;
using Cypher.Win.Shell;
using Microsoft.Win32;

namespace Cypher.Win;

/// <summary>
/// The Windows leaves of the graph: one constructor call each. Everything else is built by
/// <see cref="AppGraph.Build"/>, which the Mac tests run with fakes in place of this. Create and
/// use on the dispatcher thread, inside the running message loop (the hook, the recorder and the
/// overlays capture its SynchronizationContext).
/// </summary>
internal sealed class WinPlatform : IPlatform
{
    public IClock Clock { get; } = new SystemClock();
    public DataLocations Data => ShellEnvironment.Data;
    /// <summary>Packaging.targets copies the lists to Language\ beside the exe.</summary>
    public string LanguageFolder => Path.Combine(AppContext.BaseDirectory, "Language");
    public IReadOnlyList<string> UserLanguages => ReadUserLanguages();
    public ModelManifest Manifest => ModelManifest.ParakeetInt8;
    public HttpClient Http { get; } = new();

    /// <summary>The hook, kept for the window backend (shortcut capture) and the paste memory's key downs.</summary>
    public HotkeySource? HotkeySource { get; private set; }

    public ITranscriber Transcriber(RealWords words, Func<IReadOnlyList<DictationLanguage>> selection) => new EngineTranscriber(words, selection, Clock);
    public IToast Toast() => new WinToast();
    public IHotkeySource Hotkeys(Shortcut shortcut) => HotkeySource = new HotkeySource(shortcut);
    public IRecorder Recorder() => new WinRecorder(Clock);
    public IPaster Paster() => WinPaster.Create(Clock);
    public IContextProbe Probe() => WinContextProbe.Create(Clock);
    public IPill Pill() => new PillWindow(Clock);
    public ISounds? Sounds() => new WinSounds();
    public ILiveText? LiveText() => new LiveTextWindow();

    /// <summary>
    /// The languages in Settings, Time and language, Language (the list Windows keeps per user,
    /// keyboards included), then the user's locale. The app runs with invariant globalization, so
    /// CultureInfo cannot tell; the registry is where Windows itself keeps both.
    /// </summary>
    internal static IReadOnlyList<string> ReadUserLanguages()
    {
        using var profile = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile");
        using var international = Registry.CurrentUser.OpenSubKey(@"Control Panel\International");
        var list = (profile?.GetValue("Languages") as string[] ?? []).ToList();
        if (international?.GetValue("LocaleName") is string locale) list.Add(locale);
        return list;
    }

    /// <summary>
    /// The user's short time format (Region, Short time), which History shows. Windows' pattern
    /// letters (h, hh, H, HH, mm, ss, tt) mean the same in .NET. "HH:mm" when it cannot be read.
    /// </summary>
    internal static string ReadTimePattern()
    {
        using var international = Registry.CurrentUser.OpenSubKey(@"Control Panel\International");
        return international?.GetValue("sShortTime") is string { Length: > 0 } pattern ? pattern : "HH:mm";
    }
}
