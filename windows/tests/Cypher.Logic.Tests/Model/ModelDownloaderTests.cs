using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;
using Cypher.Logic.Tests.Flow;

namespace Cypher.Logic.Tests.Model;

// Test list:
// - a fresh download lands under the final name with the right bytes; progress ends at the total
// - an interrupted download keeps its .part and resumes with Range from where it stopped
// - a server that ignores Range sends the whole file again; the part restarts from zero
// - a wrong hash fails, removes the part, and leaves no final file
// - too little free space is reported before any request
// - an HTTP error is a server error; nothing listening is no internet
// - cancel keeps the part, and the next run resumes
// - a complete model is recognised from the cache without hashing again; a changed file is not
// - the loader: phases from download to ready; a failure toasts; reconnecting retries
public sealed class ModelDownloaderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cypher-model-" + Guid.NewGuid().ToString("N"));
    private readonly TestServer _server = new();
    private readonly HttpClient _http = new();

    public void Dispose()
    {
        _server.Dispose();
        _http.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static byte[] Bytes(int length, int seed = 1)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    private ModelManifest Manifest(params (string Name, byte[] Data)[] files) => new("test",
        files.Select(f => new ModelFile(f.Name, _server.Url + f.Name, f.Data.Length, Convert.ToHexStringLower(SHA256.HashData(f.Data)))).ToList());

    private ModelDownloader Downloader(long free = long.MaxValue) => new(_http, _ => free);

    /// <summary>The part file the downloader uses for <paramref name="name"/> with these bytes.</summary>
    private static string Part(string folder, string name, byte[] data) =>
        ModelDownloader.PartPath(folder, new ModelFile(name, "", data.Length, Convert.ToHexStringLower(SHA256.HashData(data))));

    [Fact]
    public async Task FreshDownloadLandsVerified()
    {
        var a = Bytes(300_000, 1);
        var b = Bytes(1000, 2);
        _server.Files["encoder.onnx"] = a;
        _server.Files["tokens.txt"] = b;
        var manifest = Manifest(("encoder.onnx", a), ("tokens.txt", b));
        var seen = new List<DownloadProgress>();
        await Downloader().DownloadAsync(manifest, _folder, seen.Add);
        Assert.Equal(a, File.ReadAllBytes(Path.Combine(_folder, "encoder.onnx")));
        Assert.Equal(b, File.ReadAllBytes(Path.Combine(_folder, "tokens.txt")));
        Assert.Equal(manifest.TotalBytes, seen[^1].BytesDone);
        Assert.Equal(1.0, seen[^1].Fraction);
        Assert.Empty(Directory.GetFiles(_folder, "*.part"));
        Assert.True(await Downloader().IsCompleteAsync(manifest, _folder));
    }

    [Fact]
    public async Task InterruptedDownloadResumesWithRange()
    {
        var data = Bytes(400_000);
        _server.Files["model.onnx"] = data;
        _server.CutAfter = 150_000;
        var manifest = Manifest(("model.onnx", data));
        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader().DownloadAsync(manifest, _folder));
        Assert.Equal(DownloadFailure.NoInternet, error.Failure);
        var part = new FileInfo(Part(_folder, "model.onnx", data));
        Assert.True(part.Exists && part.Length > 0 && part.Length <= 150_000);
        Assert.False(File.Exists(Path.Combine(_folder, "model.onnx")));

        _server.CutAfter = null;
        await Downloader().DownloadAsync(manifest, _folder);
        Assert.Equal($"bytes={part.Length}-", _server.Ranges[^1]);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(_folder, "model.onnx")));
    }

    [Fact]
    public async Task ServerWithoutRangeRestartsFromZero()
    {
        var data = Bytes(200_000);
        _server.Files["model.onnx"] = data;
        _server.SupportsRange = false;
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(Part(_folder, "model.onnx", data), data[..50_000]);
        var seen = new List<DownloadProgress>();
        await Downloader().DownloadAsync(Manifest(("model.onnx", data)), _folder, seen.Add);
        Assert.Equal("bytes=50000-", _server.Ranges[^1]);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(_folder, "model.onnx")));
        Assert.Equal(50_000, seen[0].BytesDone);
        Assert.Contains(seen, p => p.BytesDone == 0);
    }

    [Fact]
    public async Task BadHashFailsAndLeavesNoFile()
    {
        var data = Bytes(10_000);
        _server.Files["model.onnx"] = data;
        var manifest = new ModelManifest("test", [new ModelFile("model.onnx", _server.Url + "model.onnx", data.Length, new string('0', 64))]);
        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader().DownloadAsync(manifest, _folder));
        Assert.Equal(DownloadFailure.HashMismatch, error.Failure);
        Assert.Empty(Directory.GetFiles(_folder, "model.onnx*"));
    }

    [Fact]
    public async Task FullDiskIsReportedBeforeDownloading()
    {
        var data = Bytes(10_000);
        _server.Files["model.onnx"] = data;
        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader(free: 5_000).DownloadAsync(Manifest(("model.onnx", data)), _folder));
        Assert.Equal(DownloadFailure.DiskFull, error.Failure);
        Assert.Empty(_server.Ranges);
        Assert.Equal("Not enough free disk space. The speech model needs 650 MB.", ModelDownloader.Describe(DownloadFailure.DiskFull, 650_000_000));
    }

    [Fact]
    public async Task HttpErrorIsServerErrorAndNoListenerIsNoInternet()
    {
        var data = Bytes(100);
        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader().DownloadAsync(Manifest(("missing.bin", data)), _folder));
        Assert.Equal(DownloadFailure.ServerError, error.Failure);

        var closed = new ModelManifest("test", [new ModelFile("a.bin", $"http://127.0.0.1:{TestServer.FreePort()}/a.bin", 100, new string('0', 64))]);
        error = await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader().DownloadAsync(closed, _folder));
        Assert.Equal(DownloadFailure.NoInternet, error.Failure);
    }

    [Fact]
    public async Task CancelKeepsThePartForResume()
    {
        var data = Bytes(400_000);
        _server.Files["model.onnx"] = data;
        var manifest = Manifest(("model.onnx", data));
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Downloader().DownloadAsync(manifest, _folder, p => { if (p.BytesDone > 100_000) cancel.Cancel(); }, cancel.Token));
        var part = new FileInfo(Part(_folder, "model.onnx", data));
        Assert.True(part.Length > 0);
        await Downloader().DownloadAsync(manifest, _folder);
        Assert.Equal($"bytes={part.Length}-", _server.Ranges[^1]);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(_folder, "model.onnx")));
    }

    [Fact]
    public async Task CompleteModelIsKnownFromTheCache()
    {
        var data = Bytes(5000);
        _server.Files["model.onnx"] = data;
        var manifest = Manifest(("model.onnx", data));
        await Downloader().DownloadAsync(manifest, _folder);
        var file = Path.Combine(_folder, "model.onnx");
        var stamp = File.GetLastWriteTimeUtc(file);
        // Same size and time, different bytes: only the cache can say yes, so yes proves no hash ran.
        var tampered = (byte[])data.Clone();
        tampered[0] ^= 0xFF;
        File.WriteAllBytes(file, tampered);
        File.SetLastWriteTimeUtc(file, stamp);
        Assert.True(await Downloader().IsCompleteAsync(manifest, _folder));
        // A changed time makes it hash again, and the bytes are wrong.
        File.SetLastWriteTimeUtc(file, stamp.AddMinutes(1));
        Assert.False(await Downloader().IsCompleteAsync(manifest, _folder));
    }

    [Fact]
    public async Task LoaderGoesFromDownloadToReady()
    {
        var data = Bytes(300_000);
        _server.Files["model.onnx"] = data;
        using var rig = new FlowRig(modelReady: true);
        var toast = new List<string>();
        var loader = new ModelLoader(Downloader(), Manifest(("model.onnx", data)), _folder, rig.Transcriber, new ListToast(toast));
        var phases = new List<string>();
        loader.Changed += () => phases.Add(loader.Phase.GetType().Name);
        await loader.LoadAsync();
        Assert.Equal("Downloading", phases[0]);
        Assert.Equal(["Loading", "Ready"], phases[^2..]);
        Assert.Empty(toast);
    }

    [Fact]
    public async Task LoaderFailureToastsAndReconnectRetries()
    {
        var data = Bytes(1000);
        using var rig = new FlowRig(modelReady: true);
        var toast = new List<string>();
        var loader = new ModelLoader(Downloader(), Manifest(("model.onnx", data)), _folder, rig.Transcriber, new ListToast(toast));
        await loader.LoadAsync();
        Assert.IsType<ModelPhase.Failed>(loader.Phase);
        Assert.Equal(["The speech model could not be downloaded. Check your connection."], toast);

        loader.ConnectionChanged(offline: true);
        _server.Files["model.onnx"] = data;
        loader.ConnectionChanged(offline: false);
        for (int i = 0; i < 200 && loader.Phase is not ModelPhase.Ready; i++) await Task.Delay(10);
        Assert.IsType<ModelPhase.Ready>(loader.Phase);
    }

    private sealed class ListToast(List<string> shown) : IToast
    {
        public void Show(string message, Action? onClick = null) => shown.Add(message);
    }
}

/// <summary>
/// A tiny HTTP file server on localhost, in this process: serves <see cref="Files"/>, honours
/// Range unless told not to, and can cut a response off mid file.
/// </summary>
internal sealed class TestServer : IDisposable
{
    private readonly HttpListener _listener = new();
    public Dictionary<string, byte[]> Files { get; } = [];
    public List<string> Ranges { get; } = [];
    public bool SupportsRange { get; set; } = true;
    /// <summary>Drop the connection after this many body bytes.</summary>
    public int? CutAfter { get; set; }
    public string Url { get; }

    public TestServer()
    {
        Url = $"http://127.0.0.1:{FreePort()}/";
        _listener.Prefixes.Add(Url);
        _listener.Start();
        _ = Serve();
    }

    public static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private async Task Serve()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync(); }
            catch (Exception) { return; }
            _ = Task.Run(() => Answer(context));
        }
    }

    private async Task Answer(HttpListenerContext context)
    {
        var response = context.Response;
        try
        {
            var name = context.Request.Url!.AbsolutePath.TrimStart('/');
            var range = context.Request.Headers["Range"];
            lock (Ranges) Ranges.Add(range ?? "");
            if (!Files.TryGetValue(name, out var data))
            {
                response.StatusCode = 404;
                response.Close();
                return;
            }
            int from = 0;
            if (SupportsRange && range is { } r && r.StartsWith("bytes=", StringComparison.Ordinal))
            {
                from = int.Parse(r["bytes=".Length..].TrimEnd('-'));
                response.StatusCode = 206;
                response.Headers["Content-Range"] = $"bytes {from}-{data.Length - 1}/{data.Length}";
            }
            response.ContentLength64 = data.Length - from;
            var body = data.AsMemory(from);
            if (CutAfter is { } cut && body.Length > cut)
            {
                await response.OutputStream.WriteAsync(body[..cut]);
                await response.OutputStream.FlushAsync();
                response.Abort();
                return;
            }
            await response.OutputStream.WriteAsync(body);
            response.Close();
        }
        catch (Exception)
        {
            // The client went away (a cancelled download): nothing to answer.
            response.Abort();
        }
    }

    public void Dispose() => _listener.Close();
}
