using System.Net;
using System.Security.Cryptography;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;

namespace Cypher.Logic.Tests.Model;

// QA additions for ModelDownloader and ModelLoader: what is already on disk (an oversized or a
// complete .part, a corrupt final file, a broken cache), servers that misbehave (206 from the
// wrong offset, an error with a part kept, a body that stalls), the space check's arithmetic,
// folders that cannot be written, manifest paths, and the loader's one-at-a-time rule.
public sealed class QaModelDownloaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cypher-qa-model-" + Guid.NewGuid().ToString("N"));
    private string Folder => Path.Combine(_root, "model");
    private readonly TestServer _server = new();
    private readonly HttpClient _http = new();

    public void Dispose()
    {
        _server.Dispose();
        _http.Dispose();
        if (Directory.Exists(_root) && !OperatingSystem.IsWindows())
        {
            // Undo any read-only folder a test made, so the cleanup itself can run.
            foreach (var d in Directory.GetDirectories(_root, "*", SearchOption.AllDirectories).Prepend(_root))
                try { File.SetUnixFileMode(d, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); } catch (IOException) { }
        }
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static byte[] Bytes(int length, int seed = 1)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    private static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private ModelManifest Manifest(params (string Name, byte[] Data)[] files) => new("test",
        files.Select(f => new ModelFile(f.Name, _server.Url + f.Name, f.Data.Length, Sha(f.Data))).ToList());

    private ModelDownloader Downloader(long free = long.MaxValue) => new(_http, _ => free);

    /// <summary>The part file the downloader uses for <paramref name="name"/> with these bytes.</summary>
    private static string Part(string folder, string name, byte[] data) =>
        ModelDownloader.PartPath(folder, new ModelFile(name, "", data.Length, Sha(data)));

    [Fact]
    public async Task OversizedPartStartsOverWithoutRange()
    {
        var data = Bytes(50_000);
        _server.Files["m.onnx"] = data;
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Part(Folder, "m.onnx", data), Bytes(60_000, 9));
        await Downloader().DownloadAsync(Manifest(("m.onnx", data)), Folder);
        Assert.Equal([""], _server.Ranges);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(Folder, "m.onnx")));
    }

    [Fact]
    public async Task CompletePartIsPlacedWithoutARequest()
    {
        // A crash between the last byte and the rename: the part is whole, nothing to fetch.
        var data = Bytes(20_000);
        _server.Files["m.onnx"] = data;
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Part(Folder, "m.onnx", data), data);
        await Downloader().DownloadAsync(Manifest(("m.onnx", data)), Folder);
        Assert.Empty(_server.Ranges);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(Folder, "m.onnx")));
    }

    [Fact]
    public async Task CompletePartWithWrongBytesFailsOnceThenDownloadsClean()
    {
        var data = Bytes(20_000);
        _server.Files["m.onnx"] = data;
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Part(Folder, "m.onnx", data), Bytes(20_000, 5));
        var manifest = Manifest(("m.onnx", data));
        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader().DownloadAsync(manifest, Folder));
        Assert.Equal(DownloadFailure.HashMismatch, error.Failure);
        Assert.False(File.Exists(Part(Folder, "m.onnx", data)));
        await Downloader().DownloadAsync(manifest, Folder);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(Folder, "m.onnx")));
    }

    [Fact]
    public async Task CorruptFinalFileOfTheRightSizeIsReplaced()
    {
        var data = Bytes(30_000);
        _server.Files["m.onnx"] = data;
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, "m.onnx"), Bytes(30_000, 7));
        var manifest = Manifest(("m.onnx", data));
        Assert.True(manifest.IsPresent(Folder));
        Assert.False(await Downloader().IsCompleteAsync(manifest, Folder));
        await Downloader().DownloadAsync(manifest, Folder);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(Folder, "m.onnx")));
        Assert.True(await Downloader().IsCompleteAsync(manifest, Folder));
    }

    [Fact]
    public async Task BrokenCacheFileOnlyCostsAHash()
    {
        var data = Bytes(10_000);
        _server.Files["m.onnx"] = data;
        var manifest = Manifest(("m.onnx", data));
        await Downloader().DownloadAsync(manifest, Folder);
        File.WriteAllText(Path.Combine(Folder, ModelDownloader.CacheFileName), "{ not json");
        Assert.True(await Downloader().IsCompleteAsync(manifest, Folder));
    }

    [Fact]
    public async Task NullCacheEntryIsDroppedAndTheCacheRewritten()
    {
        // verified.json that is valid JSON with a null entry (a hand edit, a partial disk repair):
        // LoadCache accepts it, IsVerifiedAsync dereferences the null entry, and the
        // NullReferenceException escapes. The loader turns it into "could not be downloaded",
        // and since the cache is never rewritten, every retry fails the same way.
        var data = Bytes(10_000);
        _server.Files["m.onnx"] = data;
        var manifest = Manifest(("m.onnx", data));
        await Downloader().DownloadAsync(manifest, Folder);
        File.WriteAllText(Path.Combine(Folder, ModelDownloader.CacheFileName), "{\"m.onnx\": null}");
        Assert.True(await Downloader().IsCompleteAsync(manifest, Folder));
    }

    [Fact]
    public async Task MissingFolderIsIncompleteAndNotCreated()
    {
        var data = Bytes(100);
        Assert.False(await Downloader().IsCompleteAsync(Manifest(("m.onnx", data)), Folder));
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public async Task HashInUpperCaseIsAccepted()
    {
        var data = Bytes(1000);
        _server.Files["m.onnx"] = data;
        var manifest = new ModelManifest("test", [new ModelFile("m.onnx", _server.Url + "m.onnx", data.Length, Sha(data).ToUpperInvariant())]);
        await Downloader().DownloadAsync(manifest, Folder);
        Assert.True(await Downloader().IsCompleteAsync(manifest, Folder));
    }

    [Fact]
    public async Task ServerErrorKeepsThePartForLater()
    {
        var data = Bytes(40_000);
        _server.Files["m.onnx"] = data;
        _server.CutAfter = 10_000;
        var manifest = Manifest(("m.onnx", data));
        await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader().DownloadAsync(manifest, Folder));
        var part = new FileInfo(Part(Folder, "m.onnx", data));
        var kept = part.Length;
        Assert.True(kept > 0);
        _server.Files.Remove("m.onnx");
        _server.CutAfter = null;
        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader().DownloadAsync(manifest, Folder));
        Assert.Equal(DownloadFailure.ServerError, error.Failure);
        part.Refresh();
        Assert.Equal(kept, part.Length);
    }

    [Fact]
    public async Task PartialContentFromTheWrongOffsetIsCaughtAndNotResumedFrom()
    {
        // A cache or proxy that answers 206 but sends the file from byte 0: the hash catches it,
        // the bad part goes, the next attempt starts clean.
        var data = Bytes(30_000);
        var handler = new ScriptedHandler(request =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(data) };
            return response;
        });
        using var http = new HttpClient(handler);
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Part(Folder, "m.onnx", data), data[..10_000]);
        var manifest = new ModelManifest("test", [new ModelFile("m.onnx", "http://example.invalid/m.onnx", data.Length, Sha(data))]);
        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => new ModelDownloader(http, _ => long.MaxValue).DownloadAsync(manifest, Folder));
        Assert.Equal(DownloadFailure.HashMismatch, error.Failure);
        Assert.False(File.Exists(Part(Folder, "m.onnx", data)));
    }

    [Fact]
    public async Task SpaceCheckCountsWhatIsAlreadyHere()
    {
        var a = Bytes(10_000, 1);
        var b = Bytes(5_000, 2);
        _server.Files["a.bin"] = a;
        _server.Files["b.bin"] = b;
        var manifest = Manifest(("a.bin", a), ("b.bin", b));
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, "a.bin"), a);
        File.WriteAllBytes(Part(Folder, "b.bin", b), b[..1_000]);
        var tooSmall = await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader(free: 3_999).DownloadAsync(manifest, Folder));
        Assert.Equal(DownloadFailure.DiskFull, tooSmall.Failure);
        Assert.Contains("4000 bytes", tooSmall.Message, StringComparison.Ordinal);
        await Downloader(free: 4_000).DownloadAsync(manifest, Folder);
        Assert.Equal(b, File.ReadAllBytes(Path.Combine(Folder, "b.bin")));
    }

    [Fact]
    public async Task ProgressNeverGoesPastTheTotalAndEndsThere()
    {
        var a = Bytes(70_000, 3);
        _server.Files["a.bin"] = a;
        _server.CutAfter = 30_000;
        var manifest = Manifest(("a.bin", a));
        await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader().DownloadAsync(manifest, Folder));
        _server.CutAfter = null;
        _server.SupportsRange = false;
        var seen = new List<DownloadProgress>();
        await Downloader().DownloadAsync(manifest, Folder, seen.Add);
        Assert.All(seen, p => Assert.InRange(p.BytesDone, 0, manifest.TotalBytes));
        Assert.Equal(manifest.TotalBytes, seen[^1].BytesDone);
    }

    [Fact]
    public async Task NestedManifestPathMakesItsFolder()
    {
        var data = Bytes(2_000);
        _server.Files["sub/dir/tokens.txt"] = data;
        var manifest = new ModelManifest("test", [new ModelFile("sub/dir/tokens.txt", _server.Url + "sub/dir/tokens.txt", data.Length, Sha(data))]);
        await Downloader().DownloadAsync(manifest, Folder);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(Folder, "sub", "dir", "tokens.txt")));
        Assert.True(manifest.IsPresent(Folder));
    }

    [Fact]
    public async Task ManifestPathCannotLeaveTheModelFolder()
    {
        // Hardening, low severity: the manifest is compiled in today, so no attacker controls
        // it. But FinalPath is a bare Path.Combine, so "../x" or an absolute path in a future
        // manifest (or one read from a file) writes outside %LOCALAPPDATA%\Cypher\models\<name>.
        var data = Bytes(500);
        _server.Files["x.bin"] = data;
        var manifest = new ModelManifest("test", [new ModelFile("../escaped.bin", _server.Url + "x.bin", data.Length, Sha(data))]);
        try { await Downloader().DownloadAsync(manifest, Folder); }
        catch (Exception) { /* refusing the path is the fix */ }
        Assert.False(File.Exists(Path.Combine(_root, "escaped.bin")), "a manifest path wrote outside the model folder");
    }

    [Fact]
    public async Task NullCacheEntryIsRewrittenOnDisk()
    {
        var data = Bytes(3_000);
        _server.Files["m.onnx"] = data;
        var manifest = Manifest(("m.onnx", data));
        await Downloader().DownloadAsync(manifest, Folder);
        var cache = Path.Combine(Folder, ModelDownloader.CacheFileName);
        File.WriteAllText(cache, "{\"m.onnx\": null}");
        Assert.True(await Downloader().IsCompleteAsync(manifest, Folder));
        Assert.DoesNotContain("null", File.ReadAllText(cache), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AbsoluteManifestPathIsRefused()
    {
        var data = Bytes(500);
        _server.Files["x.bin"] = data;
        var outside = Path.Combine(_root, "absolute.bin");
        var manifest = new ModelManifest("test", [new ModelFile(outside, _server.Url + "x.bin", data.Length, Sha(data))]);
        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader().DownloadAsync(manifest, Folder));
        Assert.Equal(DownloadFailure.CannotWrite, error.Failure);
        Assert.False(File.Exists(outside));
        Assert.False(manifest.IsPresent(Folder));
    }

    [Fact]
    public async Task BodyLongerThanTheManifestStopsAtTheSizeAndFails()
    {
        var data = Bytes(20_000);
        _server.Files["m.onnx"] = Bytes(200_000, 3);
        var manifest = Manifest(("m.onnx", data));
        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader().DownloadAsync(manifest, Folder));
        Assert.Equal(DownloadFailure.HashMismatch, error.Failure);
        Assert.False(File.Exists(Part(Folder, "m.onnx", data)));
        Assert.False(File.Exists(Path.Combine(Folder, "m.onnx")));
    }

    [Fact]
    public async Task PartOfAnOlderRevisionIsNeverResumed()
    {
        // Same file name, other bytes: the old part sits under the old hash's name and is ignored.
        var older = Bytes(20_000, 7);
        var data = Bytes(20_000);
        _server.Files["m.onnx"] = data;
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Part(Folder, "m.onnx", older), older[..8_000]);
        await Downloader().DownloadAsync(Manifest(("m.onnx", data)), Folder);
        Assert.Equal([""], _server.Ranges);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(Folder, "m.onnx")));
        Assert.NotEqual(Part(Folder, "m.onnx", older), Part(Folder, "m.onnx", data));
    }

    [Fact]
    public async Task ReadOnlyFolderIsCannotWrite()
    {
        if (OperatingSystem.IsWindows()) return;
        var data = Bytes(2_000);
        _server.Files["m.onnx"] = data;
        Directory.CreateDirectory(Folder);
        File.SetUnixFileMode(Folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => Downloader().DownloadAsync(Manifest(("m.onnx", data)), Folder));
        Assert.Equal(DownloadFailure.CannotWrite, error.Failure);
    }

    [Fact]
    public async Task CancelledBeforeTheRequestThrowsCancelledNotAFailure()
    {
        var data = Bytes(2_000);
        _server.Files["m.onnx"] = data;
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Downloader().DownloadAsync(Manifest(("m.onnx", data)), Folder, cancellation: cancel.Token));
    }

    [Fact]
    public async Task StalledBodyFailsAsNoInternetAfterTheStallTimeout()
    {
        // Headers and a first chunk arrive, then nothing. Takes the real 60 s timeout.
        var data = Bytes(10_000);
        var handler = new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StallingStream(data[..1_000])) });
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var manifest = new ModelManifest("test", [new ModelFile("m.onnx", "http://example.invalid/m.onnx", data.Length, Sha(data))]);
        var started = DateTime.UtcNow;
        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => new ModelDownloader(http, _ => long.MaxValue).DownloadAsync(manifest, Folder));
        Assert.Equal(DownloadFailure.NoInternet, error.Failure);
        Assert.InRange(DateTime.UtcNow - started, ModelDownloader.StallTimeout - TimeSpan.FromSeconds(1), ModelDownloader.StallTimeout + TimeSpan.FromSeconds(20));
        Assert.Equal(1_000, new FileInfo(Part(Folder, "m.onnx", data)).Length);
    }

    // Loader

    [Fact]
    public async Task ConcurrentLoadsRunOnce()
    {
        var data = Bytes(5_000);
        _server.Files["m.onnx"] = data;
        var transcriber = new CountingTranscriber();
        var loader = new ModelLoader(Downloader(), Manifest(("m.onnx", data)), Folder, transcriber, new NullToast());
        var first = loader.LoadAsync();
        var second = loader.LoadAsync();
        loader.Load();
        await Task.WhenAll(first, second);
        Assert.IsType<ModelPhase.Ready>(loader.Phase);
        Assert.Equal(1, transcriber.Loads);
        Assert.Single(_server.Ranges);
    }

    [Fact]
    public async Task TranscriberLoadFailureIsFailedWithoutADownloadReason()
    {
        var data = Bytes(5_000);
        _server.Files["m.onnx"] = data;
        var toasts = new List<string>();
        var loader = new ModelLoader(Downloader(), Manifest(("m.onnx", data)), Folder, new CountingTranscriber { Fail = true }, new ListToast(toasts));
        await loader.LoadAsync();
        var failed = Assert.IsType<ModelPhase.Failed>(loader.Phase);
        Assert.Null(failed.Failure);
        // The Mac says the same for a load failure.
        Assert.Equal(["The speech model could not be downloaded. Check your connection."], toasts);
    }

    [Fact]
    public async Task SetupWindowOpenMeansNoFailureToast()
    {
        var toasts = new List<string>();
        var data = Bytes(5_000);
        var loader = new ModelLoader(Downloader(), Manifest(("missing.onnx", data)), Folder, new CountingTranscriber(), new ListToast(toasts))
        {
            SetupWindowVisible = true,
        };
        await loader.LoadAsync();
        Assert.IsType<ModelPhase.Failed>(loader.Phase);
        Assert.Empty(toasts);
    }

    private sealed class CountingTranscriber : ITranscriber
    {
        public int Loads;
        public bool Fail;

        public async Task LoadAsync(string modelFolder, CancellationToken cancellation = default)
        {
            await Task.Yield();
            Loads++;
            if (Fail) throw new InvalidOperationException("onnx said no");
        }

        public Task<Transcription> TranscribeAsync(float[] samples, IReadOnlyList<Core.DictationLanguage> languages,
                                                   (Core.DictationLanguage Language, DateTimeOffset At)? previous) =>
            throw new NotSupportedException();
    }

    private sealed class NullToast : IToast
    {
        public void Show(string message, Action? onClick = null) { }
    }

    private sealed class ListToast(List<string> shown) : IToast
    {
        public void Show(string message, Action? onClick = null) => shown.Add(message);
    }
}

/// <summary>Answers every request through a function, so a test can script odd servers.</summary>
internal sealed class ScriptedHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(answer(request));
}

/// <summary>Gives its bytes, then never returns from a read until cancelled.</summary>
internal sealed class StallingStream(byte[] first) : Stream
{
    private int _position;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _position; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("async only");
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_position < first.Length)
        {
            var n = Math.Min(buffer.Length, first.Length - _position);
            first.AsMemory(_position, n).CopyTo(buffer);
            _position += n;
            return n;
        }
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
}
