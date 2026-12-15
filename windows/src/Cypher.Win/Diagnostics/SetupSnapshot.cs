using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Cypher.Logic.Model;
using Cypher.Win.Audio;
using Cypher.Win.Shell;
using NAudio.CoreAudioApi;

namespace Cypher.Win.Diagnostics;

/// <summary>
/// The first section of <c>Cypher.exe --self-test</c>: what each setup step reads as at this
/// moment, with the time since Windows started. Run right after a reboot, it shows which step
/// was not ready yet in the seconds when Cypher itself starts from the Run key.
/// </summary>
/// <remarks>Reads only: settings.json is parsed here, not opened through AppSettings, which writes on load.</remarks>
internal static class SetupSnapshot
{
    public static async Task<IReadOnlyList<string>> RunAsync()
    {
        var lines = new List<string>
        {
            // GetTickCount64: milliseconds since the system started, sleep included.
            $"Seconds since Windows started: {Environment.TickCount64 / 1000.0:0.0}",
        };

        try
        {
            var privacy = WinRecorder.ReadPrivacy();
            lines.Add($"Microphone step: {(privacy.Blocked ? "NOT DONE (privacy switch off)" : "done")}; device {privacy.Device ?? "(not set)"}, apps {privacy.User ?? "(not set)"}, desktop apps {privacy.DesktopApps ?? "(not set)"}");
        }
        catch (Exception e) { lines.Add($"Microphone step: privacy keys unreadable ({e.Message})"); }

        // Devices are not a setup step; listed because a microphone that is not up yet after a
        // reboot (Bluetooth, USB, the audio service) would show here.
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var all = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.All).ToList();
            lines.Add($"Microphones known to Windows: {all.Count}, active: {all.Count(d => d.State == DeviceState.Active)}");
            foreach (var device in all)
            {
                string name;
                try { name = device.FriendlyName; }
                catch (Exception e) { name = $"(name unreadable: {e.Message})"; }
                lines.Add($"  {name}: {device.State}");
                device.Dispose();
            }
            if (enumerator.TryGetDefaultAudioEndpoint(DataFlow.Capture, Role.Console, out var standard))
                using (standard) lines.Add($"Default microphone: {standard.FriendlyName}");
            else lines.Add("Default microphone: none");
        }
        catch (Exception e) { lines.Add($"Microphones: device list unreadable ({e.Message})"); }

        var data = ShellEnvironment.Data;
        var manifest = ModelManifest.ParakeetInt8;
        var folder = data.ModelFolder(manifest.Name);
        bool present = false;
        try
        {
            present = manifest.IsPresent(folder);
            var timer = Stopwatch.StartNew();
            using var http = new HttpClient();
            // The same check the app runs at launch: the verified cache, a hash only where it misses.
            bool verified = await new ModelDownloader(http).IsCompleteAsync(manifest, folder);
            lines.Add($"Speech model step: files {(present ? "present" : "NOT PRESENT")}, {(verified ? "verified" : "NOT VERIFIED")} in {timer.Elapsed.TotalSeconds:0.0} s ({folder})");
        }
        catch (Exception e) { lines.Add($"Speech model step: check failed ({e.GetType().Name}: {e.Message})"); }

        string flag;
        try
        {
            var root = File.Exists(data.Settings) ? JsonNode.Parse(File.ReadAllText(data.Settings)) as JsonObject : null;
            flag = root?["setupFinished"]?.ToJsonString() ?? "(not set)";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { flag = $"(settings unreadable: {e.Message})"; }
        // AppShell.Start's rule: the flag is not false and the model files are on disk.
        bool returning = flag != "false" && present;
        lines.Add($"setupFinished in settings.json: {flag}; launch counts as {(returning ? "returning (quiet start, 20 s settle)" : "first-time setup")}");
        lines.Add($"Network available: {(NetworkInterface.GetIsNetworkAvailable() ? "yes" : "NO")}");
        return lines;
    }
}
