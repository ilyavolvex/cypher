using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Cypher.App;
using Cypher.Logic.Input;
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
using global::Windows.Win32;
using global::Windows.Win32.System.SystemInformation;

namespace Cypher.Win.Diagnostics;

/// <summary>
/// <c>Cypher.exe --self-test</c>: everything that can differ between this Mac's tests and a real
/// Windows machine, written to <c>self-test.txt</c> in the local data folder, which then opens in
/// Notepad. Each section runs on its own: one that throws writes its exception and the next runs.
/// The user's settings, history and dictionary are not touched; the clipboard is put back.
/// </summary>
/// <remarks>
/// The report is written as it goes, never only at the end: "== name started" before a section,
/// its lines as soon as it ends, each write closed (flushed) at once. A section has a time limit;
/// a section that misses it is reported and the self-test goes on without it. A section that
/// blocks the dispatcher thread itself cannot be waited around, so a watchdog thread notes it,
/// opens the report and ends the process. A crash on the way lands in the report too
/// (<see cref="NoteCrash"/>), so the file always shows how far it got.
/// </remarks>
internal static class SelfTest
{
    public const string FileName = "self-test.txt";

    private static readonly TimeSpan SectionLimit = TimeSpan.FromSeconds(20);
    /// <summary>The model section hashes about 700 MB and loads the model before it transcribes.</summary>
    private static readonly TimeSpan ModelLimit = TimeSpan.FromSeconds(180);
    /// <summary>How much longer than its limit a section may block the dispatcher before the watchdog ends the run.</summary>
    private static readonly TimeSpan StuckGrace = TimeSpan.FromSeconds(10);

    private static ReportFile? _report;

    public static async void Start(Application app)
    {
        var report = _report = ReportFile.Create();
        report.Append($"Cypher self-test, {WinUi.VersionLine()}, {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}", "");
        TrayIcon? tray = null;
        SingleInstance? instance = null;
        try
        {
            var clock = new SystemClock();
            // First, so a report taken right after a reboot shows the steps as Cypher's own
            // launch would have seen them. The model check may hash the model on a cache miss.
            await Section(report, "Setup at this moment", ModelLimit, () => Task.Run(SetupSnapshot.RunAsync));
            // Off the dispatcher wherever the section allows it, so a hang there can be timed out.
            await Section(report, "System", SectionLimit, () => Task.Run(SystemLines));
            await Section(report, "Files beside Cypher.exe", SectionLimit, () => Task.Run(BundledFiles));
            // The hook test waits on its own hook thread and the audio test records for two
            // seconds; both off the dispatcher so it keeps pumping.
            await Section(report, "Keyboard", SectionLimit, () => Task.Run(InputSelfTest.Run));
            await Section(report, "Audio", SectionLimit, () => Task.Run(AudioSelfTest.Run));
            // These three need the dispatcher thread: WPF windows, the clipboard owner window and
            // the paste into our own window.
            await Section(report, "Overlay", SectionLimit, () => Task.FromResult(OverlaySelfTest.Run()));
            await Section(report, "Clipboard", SectionLimit, () => Task.FromResult(Split(PasteSelfTest.Run())));
            await Section(report, "Paste and context", SectionLimit, () => PasteIntoOwnWindow(clock));
            await Section(report, "Shell", SectionLimit, () =>
            {
                tray = new TrayIcon(() => TrayState.From(false, new ModelPhase.Ready(), false, ModelManifest.ParakeetInt8.TotalBytes, Shortcut.RightCtrl, null));
                var head = new List<string>();
                // Claiming while Cypher runs would make the running one open a window.
                if (Mutex.TryOpenExisting(AppIdentity.InstanceMutexName(WindowsIdentity.GetCurrent().User!.Value), out var running))
                {
                    running.Dispose();
                    head.Add("Cypher is running, so this self-test did not claim the single instance");
                }
                else instance = SingleInstance.Claim();
                return Task.FromResult<IReadOnlyList<string>>([.. head, .. ShellSelfTest.Run()]);
            });
            await Section(report, "Speech model", ModelLimit, () =>
            {
                var platform = ShellEnvironment.Data;
                var manifest = ModelManifest.ParakeetInt8;
                var modelFolder = platform.ModelFolder(manifest.Name);
                var phrases = Path.Combine(AppContext.BaseDirectory, "Assets", ModelSelfTest.AssetFolder);
                // Plain .NET throughout (hashing, ONNX Runtime), so it runs on the thread pool and
                // a stuck model load can be timed out.
                return Task.Run(() => ModelSelfTest.RunAsync(manifest, modelFolder, phrases,
                                                             new RealWords(Path.Combine(AppContext.BaseDirectory, "Language")), clock));
            });
            // What live text costs on this machine (tick times, cores). After the model section,
            // which has released its copy of the model by then (unless it timed out), so the two
            // loads do not compete for memory or cores.
            await Section(report, "Live text", ModelLimit, () =>
            {
                var modelFolder = ShellEnvironment.Data.ModelFolder(ModelManifest.ParakeetInt8.Name);
                var phrases = Path.Combine(AppContext.BaseDirectory, "Assets", ModelSelfTest.AssetFolder);
                return Task.Run(() => ModelSelfTest.LiveTextAsync(modelFolder, phrases,
                                                                  new RealWords(Path.Combine(AppContext.BaseDirectory, "Language")), clock));
            });
            report.Append("== self-test finished");
        }
        catch (Exception e)
        {
            report.Append("== self-test stopped: " + e);
        }
        finally
        {
            try { tray?.Dispose(); } catch (Exception e) { report.Append("  (tray icon cleanup failed: " + e.Message + ")"); }
            try { instance?.Dispose(); } catch (Exception e) { report.Append("  (instance cleanup failed: " + e.Message + ")"); }
            try { report.Open(); }
            finally { app.Shutdown(0); }
        }
    }

    /// <summary>
    /// Called by <see cref="Program.Crash"/> for every crash or unobserved task exception: when a
    /// self-test runs, the exception goes into its report at once. Never throws.
    /// </summary>
    internal static void NoteCrash(Exception? error, bool fatal)
    {
        try { _report?.Append($"== {(fatal ? "PROCESS CRASH" : "unobserved exception")}: {error}"); }
        catch { }
    }

    private static async Task Section(ReportFile report, string title, TimeSpan limit, Func<Task<IReadOnlyList<string>>> run)
    {
        report.Append("== " + title + " started");
        var timer = Stopwatch.StartNew();
        // Fires only when this section has held the dispatcher far past its limit: then no await
        // below can ever run, and the report is all that can still be saved.
        using var stuck = new Timer(_ => report.GiveUp(title, limit), null, limit + StuckGrace, Timeout.InfiniteTimeSpan);
        var lines = new List<string>();
        try
        {
            var task = run();
            if (await Task.WhenAny(task, Task.Delay(limit)) == task) lines.AddRange(await task);
            else
            {
                lines.Add($"TIMED OUT: no result within {limit.TotalSeconds:0} s; the self-test goes on without it");
                // Still running: its late result or exception is dropped instead of surfacing as
                // an unobserved task exception.
                _ = task.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            }
        }
        catch (Exception e) { lines.Add("FAILED " + e); }
        lines.Add($"({timer.Elapsed.TotalSeconds:0.0} s)");
        report.Append([.. lines.Select(l => "  " + l), ""]);
    }

    private static IReadOnlyList<string> Split(string report) => report.TrimEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToList();

    /// <summary>
    /// The report file, appended to and closed after every write so what is written survives a
    /// hang or a crash. Thread-safe: the watchdog timer and the crash handlers write too.
    /// </summary>
    private sealed class ReportFile
    {
        private readonly object _gate = new();
        private bool _opened;
        public string Path { get; private set; }

        private ReportFile(string path) => Path = path;

        /// <summary>A fresh file in the local data folder, or in %TEMP% when that folder cannot be written.</summary>
        public static ReportFile Create()
        {
            var folder = ShellEnvironment.Data.LocalFolder;
            var path = System.IO.Path.Combine(folder, FileName);
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(path, "");
            }
            catch (Exception)
            {
                path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), FileName);
                File.WriteAllText(path, "");
            }
            return new ReportFile(path);
        }

        public void Append(params string[] lines)
        {
            lock (_gate)
            {
                try { File.AppendAllLines(Path, lines); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>Watchdog thread: the dispatcher is stuck in <paramref name="title"/>, so save what there is and end the process.</summary>
        public void GiveUp(string title, TimeSpan limit)
        {
            Append($"== {title} blocked the app for more than {(limit + StuckGrace).TotalSeconds:0} s; the self-test stops here", "");
            Open();
            Environment.Exit(3);
        }

        /// <summary>Prints the path to the console that started us (if any) and opens the file in Notepad, once.</summary>
        public void Open()
        {
            lock (_gate)
            {
                if (_opened) return;
                _opened = true;
            }
            // A GUI exe has no console; borrowing the parent's lets "Cypher.exe --self-test" in a
            // terminal print where the report went.
            if (PInvoke.AttachConsole(unchecked((uint)-1))) Console.WriteLine(Environment.NewLine + "Cypher self-test report: " + Path);
            try { Process.Start(new ProcessStartInfo("notepad.exe", "\"" + Path + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        }
    }

    private static IReadOnlyList<string> SystemLines()
    {
        var lines = new List<string>();
        using (var nt = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
        {
            var build = nt?.GetValue("CurrentBuild") as string ?? "?";
            // ProductName still says "Windows 10" on Windows 11; the build number tells them apart.
            var family = int.TryParse(build, out var b) && b >= 22000 ? "Windows 11" : "Windows 10 or older";
            lines.Add($"Windows: {family}, {nt?.GetValue("EditionID")} {nt?.GetValue("DisplayVersion")}, build {build}.{nt?.GetValue("UBR")} ({Environment.OSVersion.Version})");
        }

        var process = RuntimeInformation.ProcessArchitecture;
        string native = RuntimeInformation.OSArchitecture.ToString();
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 16299))
        {
            using var self = Process.GetCurrentProcess();
            if (PInvoke.IsWow64Process2(self.SafeHandle, out _, out var machine))
                native = machine switch
                {
                    IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_AMD64 => "X64",
                    IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_ARM64 => "Arm64",
                    IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_I386 => "X86",
                    _ => machine.ToString(),
                };
        }
        bool emulated = native == "Arm64" && process != Architecture.Arm64;
        lines.Add($"Architecture: process {process}, machine {native}, {(emulated ? "EMULATED (the x64 build on an Arm PC; the arm64 build runs natively)" : "native")}");
        lines.Add($".NET {Environment.Version}, {Environment.ProcessorCount} logical processors, {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1_000_000} MB memory");
        lines.Add($"Exe: {Environment.ProcessPath}");

        using (var ci = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CI\Policy"))
        {
            var state = ci?.GetValue("VerifiedAndReputablePolicyState");
            var meaning = state switch { 0 => "off", 1 => "ON", 2 => "evaluation", null => "not present (Windows 10, or never set up)", _ => "unknown value" };
            // Not documented by Microsoft; the values are the ones Windows Security's switch writes.
            lines.Add($"Smart App Control: {meaning} (VerifiedAndReputablePolicyState = {state ?? "missing"})");
        }
        lines.Add($"Elevated: {(new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator) ? "yes" : "no")}");
        return lines;
    }

    /// <summary>Every file Cypher opens at run time from its own folder.</summary>
    private static IReadOnlyList<string> BundledFiles()
    {
        var root = AppContext.BaseDirectory;
        var lines = new List<string>();
        string[] files =
        [
            // onnxruntime.dll and the Visual C++ runtime it imports (vcruntime140_1.dll on x64 only).
            "onnxruntime.dll", "msvcp140.dll", "msvcp140_1.dll", "vcruntime140.dll",
            .. RuntimeInformation.ProcessArchitecture == Architecture.X64 ? new[] { "vcruntime140_1.dll" } : [],
            "THIRD-PARTY-NOTICES.md", "LICENSE",
            Path.Combine("Assets", "start.wav"), Path.Combine("Assets", "stop.wav"),
            .. ModelSelfTest.Phrases.Select(p => Path.Combine("Assets", ModelSelfTest.AssetFolder, p.File)),
        ];
        foreach (var file in files)
        {
            var info = new FileInfo(Path.Combine(root, file));
            lines.Add($"{file}: {(info.Exists ? info.Length + " bytes" : "MISSING")}");
        }
        var language = Path.Combine(root, "Language");
        var lists = Directory.Exists(language) ? Directory.GetFiles(language, "*.words.gz") : [];
        lines.Add($"Language word lists: {lists.Length} ({string.Join(", ", lists.Select(Path.GetFileName))})");
        return lines;
    }

    /// <summary>
    /// The real paste into a text box of our own: a small window comes forward, its empty box
    /// takes the keyboard, and <see cref="ContextSelfTest"/> pastes and reads back.
    /// </summary>
    private static async Task<IReadOnlyList<string>> PasteIntoOwnWindow(SystemClock clock)
    {
        var box = new TextBox { Margin = new Thickness(12), FontSize = 14 };
        var window = new Window
        {
            Title = "Cypher self-test",
            Width = 420,
            Height = 110,
            Content = box,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Topmost = true,
        };
        try
        {
            window.Show();
            window.Activate();
            box.Focus();
            Keyboard.Focus(box);
            var report = await ContextSelfTest.RunAsync(new WindowInteropHelper(window).Handle, clock);
            return [.. Split(report), $"text box now holds \"{box.Text}\""];
        }
        finally { window.Close(); }
    }
}
