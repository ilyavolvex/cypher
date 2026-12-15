namespace Cypher.Logic.Model;

/// <summary>One file of the speech model.</summary>
/// <param name="Path">Where it goes, relative to the model folder (forward slashes allowed).</param>
/// <param name="Url">Pinned to a commit or release, so the bytes never change under the hash.</param>
/// <param name="Size">Exact size in bytes.</param>
/// <param name="Sha256">Lowercase hex.</param>
public sealed record ModelFile(string Path, string Url, long Size, string Sha256)
{
    /// <summary>
    /// Where the file goes inside <paramref name="folder"/>; null when <see cref="Path"/> would
    /// leave it ("../x", an absolute path, a drive letter). The manifest is compiled in today; this
    /// keeps a future one read from elsewhere from writing anywhere on disk.
    /// </summary>
    public string? PathIn(string folder)
    {
        var root = System.IO.Path.GetFullPath(folder);
        var full = System.IO.Path.GetFullPath(System.IO.Path.Join(root, Path.Replace('/', System.IO.Path.DirectorySeparatorChar)));
        var inside = root.EndsWith(System.IO.Path.DirectorySeparatorChar) ? root : root + System.IO.Path.DirectorySeparatorChar;
        return !System.IO.Path.IsPathRooted(Path) && full.StartsWith(inside, StringComparison.Ordinal) ? full : null;
    }
}

/// <summary>Every file the speech model needs, with what each must be.</summary>
public sealed record ModelManifest(string Name, IReadOnlyList<ModelFile> Files)
{
    public long TotalBytes => Files.Sum(f => f.Size);

    /// <summary>
    /// Every file is in the folder with its exact size. No hash: a cheap look at launch to tell a
    /// first run (nothing downloaded yet) from a returning one, before the downloader verifies.
    /// </summary>
    public bool IsPresent(string folder) => Files.All(f =>
    {
        if (f.PathIn(folder) is not { } path) return false;
        var info = new FileInfo(path);
        return info.Exists && info.Length == f.Size;
    });

    /// <summary>
    /// The commit of csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8 on Hugging Face the files
    /// are pinned to. A commit's files cannot change; raising this is a deliberate model update.
    /// </summary>
    public const string ParakeetRevision = "ed5d745623472f97cfc2e6c2916ee248798fc5a8";

    private static ModelFile Parakeet(string file, long size, string sha256) => new(file,
        $"https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/{ParakeetRevision}/{file}", size, sha256);

    /// <summary>
    /// NVIDIA Parakeet TDT 0.6B v3 (CC BY 4.0), the sherpa-onnx int8 export: what Cypher.Engine
    /// loads (it takes the .int8.onnx names first). Sizes and SHA-256 checked against the files
    /// the engine was measured with (models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8). About
    /// 671 MB in all; every size the user reads comes from <see cref="TotalBytes"/>.
    /// </summary>
    public static readonly ModelManifest ParakeetInt8 = new("parakeet-tdt-0.6b-v3-int8",
    [
        Parakeet("encoder.int8.onnx", 652_282_294, "1afbe69c1ffdabee94755f42e4daf1d93549131a3da11356bda84fcef0f2c479"),
        Parakeet("decoder.int8.onnx", 11_845_274, "0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5"),
        Parakeet("joiner.int8.onnx", 6_355_277, "cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98"),
        Parakeet("tokens.txt", 93_939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d"),
    ]);
}
