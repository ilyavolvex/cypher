using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Cypher.Logic.Model;

/// <summary>Why a model download stopped, each with its own plain sentence for the first-run window.</summary>
public enum DownloadFailure
{
    /// <summary>No connection, or it broke off. What was downloaded stays and is resumed.</summary>
    NoInternet,
    /// <summary>Not enough free space on the model's drive, checked before downloading or hit while writing.</summary>
    DiskFull,
    /// <summary>The file arrived complete but its SHA-256 is wrong. The bad file is removed.</summary>
    HashMismatch,
    /// <summary>The server answered with an error status.</summary>
    ServerError,
    /// <summary>The model folder cannot be written (permissions, a locked file).</summary>
    CannotWrite,
}

public sealed class ModelDownloadException(DownloadFailure failure, string detail, Exception? inner = null)
    : Exception(detail, inner)
{
    public DownloadFailure Failure { get; } = failure;
}

/// <summary>How far a download is. <see cref="BytesPerSecond"/> is averaged over this run.</summary>
public readonly record struct DownloadProgress(long BytesDone, long TotalBytes, double BytesPerSecond)
{
    public double Fraction => TotalBytes > 0 ? Math.Clamp((double)BytesDone / TotalBytes, 0, 1) : 1;
}

/// <summary>
/// Puts the speech model into a folder, file by file: each into a <c>.part</c> file, resumed with
/// HTTP Range after an interruption, checked against its SHA-256, then renamed into place. A
/// file is only ever under its final name when its hash was right.
/// </summary>
/// <remarks>
/// Hashing 650 MB takes seconds, so a verified file's size, modified time and hash are cached in
/// <see cref="CacheFileName"/>; at the next start the file only has to match those. Runs on the
/// caller's thread between awaits (the controller's in the app); hashing runs on the thread pool.
/// </remarks>
public sealed class ModelDownloader
{
    public const string CacheFileName = "verified.json";
    private const int BufferSize = 1 << 16;

    /// <summary>
    /// A download that receives nothing this long has stalled and fails as offline, so the loader
    /// retries instead of waiting forever. HttpClient's own timeout ends at the headers here
    /// (ResponseHeadersRead). Mac: URLSession's 60 s request timeout, which also counts from the
    /// last data received.
    /// </summary>
    public static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http;
    private readonly Func<string, long> _freeSpace;

    /// <param name="freeSpace">Free bytes on the drive holding a folder; null asks the drive.</param>
    public ModelDownloader(HttpClient http, Func<string, long>? freeSpace = null)
    {
        _http = http;
        _freeSpace = freeSpace ?? (folder => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace);
    }

    /// <summary>Every file is in place and verified. Hashes only files the cache does not vouch for.</summary>
    public async Task<bool> IsCompleteAsync(ModelManifest manifest, string folder, CancellationToken cancellation = default)
    {
        var cache = LoadCache(folder);
        var complete = true;
        foreach (var file in manifest.Files)
            if (!await IsVerifiedAsync(file, folder, cache, cancellation)) { complete = false; break; }
        SaveCache(folder, cache);
        return complete;
    }

    /// <summary>
    /// Downloads whatever is missing. Throws <see cref="ModelDownloadException"/> on failure and
    /// <see cref="OperationCanceledException"/> when cancelled; both keep the <c>.part</c> files,
    /// so the next call resumes.
    /// </summary>
    public async Task DownloadAsync(ModelManifest manifest, string folder, Action<DownloadProgress>? progress = null,
                                    CancellationToken cancellation = default)
    {
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ModelDownloadException(DownloadFailure.CannotWrite, e.Message, e);
        }
        var cache = LoadCache(folder);
        var missing = new List<ModelFile>();
        foreach (var file in manifest.Files)
            if (!await IsVerifiedAsync(file, folder, cache, cancellation)) missing.Add(file);
        SaveCache(folder, cache);

        // Bytes already here count as done, for the bar and for the space check.
        long done = manifest.TotalBytes - missing.Sum(f => f.Size) + missing.Sum(f => PartLength(folder, f));
        long needed = manifest.TotalBytes - done;
        if (needed > 0 && _freeSpace(folder) < needed)
            throw new ModelDownloadException(DownloadFailure.DiskFull, $"{needed} bytes needed");

        var clock = Stopwatch.StartNew();
        long fetched = 0;
        void Report(long bytesDone) =>
            progress?.Invoke(new DownloadProgress(bytesDone, manifest.TotalBytes, clock.Elapsed.TotalSeconds > 0 ? fetched / clock.Elapsed.TotalSeconds : 0));
        Report(done);

        foreach (var file in missing)
        {
            long before = done - PartLength(folder, file);
            await FetchAsync(file, folder, n => { fetched += n; done += n; Report(done); }, reset => { done = before + reset; Report(done); }, cancellation);
            await VerifyAndPlaceAsync(file, folder, cache, cancellation);
        }
    }

    /// <summary>Plain words for the first-run window. <see cref="DownloadFailure.NoInternet"/> is the Mac's sentence.</summary>
    public static string Describe(DownloadFailure failure, long totalBytes) => failure switch
    {
        DownloadFailure.NoInternet => "Download failed. Check your connection.",
        DownloadFailure.DiskFull => $"Not enough free disk space. The speech model needs {Megabytes(totalBytes)} MB.",
        DownloadFailure.HashMismatch => "The download arrived damaged. Try again.",
        DownloadFailure.ServerError => "The download server is not answering. Try again later.",
        _ => "The speech model could not be saved on this PC.",
    };

    public static long Megabytes(long bytes) => (long)Math.Round(bytes / 1_000_000.0);

    private static string FinalPath(string folder, ModelFile file) =>
        file.PathIn(folder) ?? throw new ModelDownloadException(DownloadFailure.CannotWrite, $"{file.Path} leaves the model folder");

    /// <summary>
    /// The part file carries the start of the expected hash, so a part left by an older model
    /// revision (same name, other bytes) is never resumed into a file that cannot verify.
    /// </summary>
    public static string PartPath(string folder, ModelFile file) => $"{FinalPath(folder, file)}.{file.Sha256[..Math.Min(12, file.Sha256.Length)].ToLowerInvariant()}.part";

    private static long PartLength(string folder, ModelFile file)
    {
        var part = new FileInfo(PartPath(folder, file));
        return part.Exists && part.Length <= file.Size ? part.Length : 0;
    }

    /// <param name="received">Bytes appended to the part file.</param>
    /// <param name="restarted">The part file started over at this length (the server ignored Range).</param>
    private async Task FetchAsync(ModelFile file, string folder, Action<long> received, Action<long> restarted, CancellationToken cancellation)
    {
        var part = PartPath(folder, file);
        long have = PartLength(folder, file);
        if (have == file.Size) return;

        using var request = new HttpRequestMessage(HttpMethod.Get, file.Url);
        if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation); }
        catch (HttpRequestException e) { throw new ModelDownloadException(DownloadFailure.NoInternet, e.Message, e); }
        catch (TaskCanceledException e) when (!cancellation.IsCancellationRequested)
        {
            throw new ModelDownloadException(DownloadFailure.NoInternet, "timed out", e);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new ModelDownloadException(DownloadFailure.ServerError, $"HTTP {(int)response.StatusCode} for {file.Path}");
            // 206 continues the part file; a plain 200 is the whole file, so it starts over.
            bool append = have > 0 && response.StatusCode == HttpStatusCode.PartialContent;
            if (!append && have > 0) restarted(0);
            if (!append) have = 0;

            Directory.CreateDirectory(Path.GetDirectoryName(part)!);
            await using var output = OpenPart(part, append);
            Stream input;
            try { input = await response.Content.ReadAsStreamAsync(cancellation); }
            catch (Exception e) when (e is IOException or HttpRequestException) { throw new ModelDownloadException(DownloadFailure.NoInternet, e.Message, e); }
            await using (input)
            using (var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                var buffer = new byte[BufferSize];
                while (true)
                {
                    int read;
                    stall.CancelAfter(StallTimeout);
                    try { read = await input.ReadAsync(buffer, stall.Token); }
                    catch (Exception e) when (e is IOException or HttpRequestException)
                    {
                        throw new ModelDownloadException(DownloadFailure.NoInternet, e.Message, e);
                    }
                    catch (OperationCanceledException e) when (!cancellation.IsCancellationRequested)
                    {
                        throw new ModelDownloadException(DownloadFailure.NoInternet, $"no data for {StallTimeout.TotalSeconds:0} s", e);
                    }
                    if (read == 0) break;
                    // A server sending more than the manifest says is sending another file:
                    // nothing past the expected size is written, and the part starts clean next time.
                    if (have + read > file.Size)
                    {
                        await output.DisposeAsync();
                        File.Delete(part);
                        throw new ModelDownloadException(DownloadFailure.HashMismatch, $"{file.Path}: more than {file.Size} bytes");
                    }
                    try { await output.WriteAsync(buffer.AsMemory(0, read), cancellation); }
                    catch (IOException e) { throw WriteFailure(e); }
                    have += read;
                    received(read);
                }
            }
        }
    }

    private static FileStream OpenPart(string part, bool append)
    {
        try { return new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw WriteFailure(e); }
    }

    /// <summary>ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL on Windows, ENOSPC elsewhere.</summary>
    private static ModelDownloadException WriteFailure(Exception e) =>
        e.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) or 28
            ? new ModelDownloadException(DownloadFailure.DiskFull, e.Message, e)
            : new ModelDownloadException(DownloadFailure.CannotWrite, e.Message, e);

    private async Task VerifyAndPlaceAsync(ModelFile file, string folder, Dictionary<string, CacheEntry> cache, CancellationToken cancellation)
    {
        var part = PartPath(folder, file);
        var hash = await HashAsync(part, cancellation);
        if (new FileInfo(part).Length != file.Size || !string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            // A wrong file must not be resumed from either: the next attempt starts clean.
            File.Delete(part);
            throw new ModelDownloadException(DownloadFailure.HashMismatch, $"{file.Path}: got {hash}");
        }
        var final = FinalPath(folder, file);
        try { File.Move(part, final, overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw WriteFailure(e); }
        var info = new FileInfo(final);
        cache[file.Path] = new CacheEntry(info.Length, info.LastWriteTimeUtc.Ticks, hash);
        SaveCache(folder, cache);
    }

    private static async Task<bool> IsVerifiedAsync(ModelFile file, string folder, Dictionary<string, CacheEntry> cache, CancellationToken cancellation)
    {
        var info = new FileInfo(FinalPath(folder, file));
        if (!info.Exists || info.Length != file.Size) return false;
        var stamp = info.LastWriteTimeUtc.Ticks;
        if (cache.TryGetValue(file.Path, out var entry) && entry.Size == info.Length && entry.Modified == stamp
            && string.Equals(entry.Sha256, file.Sha256, StringComparison.OrdinalIgnoreCase)) return true;
        var hash = await HashAsync(info.FullName, cancellation);
        if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase)) return false;
        cache[file.Path] = new CacheEntry(info.Length, stamp, hash);
        return true;
    }

    private static Task<string> HashAsync(string path, CancellationToken cancellation) => Task.Run(() =>
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }, cancellation);

    private sealed record CacheEntry(long Size, long Modified, string Sha256);

    private static Dictionary<string, CacheEntry> LoadCache(string folder)
    {
        try
        {
            var cache = JsonSerializer.Deserialize<Dictionary<string, CacheEntry?>>(File.ReadAllText(Path.Combine(folder, CacheFileName)));
            // A null entry (a hand edit, a disk repair) makes the whole cache untrusted; the next
            // save writes it fresh, so the cost is one hash and not a load that fails every time.
            if (cache is null || cache.Values.Any(e => e?.Sha256 is null)) return [];
            return cache.ToDictionary(p => p.Key, p => p.Value!);
        }
        // No cache or a broken one only costs a hash.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    private static void SaveCache(string folder, Dictionary<string, CacheEntry> cache)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            var path = Path.Combine(folder, CacheFileName);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(cache));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine($"Could not save the model cache: {e.Message}"); }
    }
}
