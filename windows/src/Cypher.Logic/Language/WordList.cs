using System.IO.Compression;
using System.Text;

namespace Cypher.Logic.Language;

/// <summary>
/// A shipped list of the word forms of one language, for the real-word check and the name check.
///
/// The file (built by data/language/build_words.py) is gzip of a front coded sorted list: the
/// first word of each block of 16 is stored whole, the others as "bytes shared with the previous
/// word" plus the new suffix. The decompressed bytes are kept as they are and searched in place:
/// 1.4 million Russian forms cost about 8 MB this way, where a HashSet of strings would cost
/// well over 100 MB and take longer to build than the 200 ms load budget.
/// </summary>
public sealed class WordList
{
    private readonly byte[] _data;
    /// <summary>Offset of each block's first word (its length byte).</summary>
    private readonly int[] _blocks;
    private readonly int _blockSize;

    public int Count { get; }

    /// <summary>Bytes held in memory, for the measurements in the tests.</summary>
    public long MemoryBytes => _data.LongLength + _blocks.LongLength * sizeof(int);

    private WordList(byte[] data)
    {
        if (data.Length < 10 || !data.AsSpan(0, 5).SequenceEqual("CYWL\u0001"u8))
            throw new InvalidDataException("not a Cypher word list");
        _data = data;
        Count = BitConverter.ToInt32(data, 5);
        _blockSize = data[9];
        _blocks = new int[(Count + _blockSize - 1) / _blockSize];
        // One pass over the entries finds the block heads; nothing is decoded.
        int pos = 10;
        for (int i = 0; i < Count; i++)
        {
            if (i % _blockSize == 0)
            {
                _blocks[i / _blockSize] = pos;
                pos += 1 + data[pos];
            }
            else pos += 2 + data[pos + 1];
        }
    }

    public static WordList Load(string path)
    {
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var memory = new MemoryStream(capacity: (int)Math.Min(file.Length * 6, int.MaxValue));
        gzip.CopyTo(memory);
        return new WordList(memory.ToArray());
    }

    /// <summary>
    /// Whether <paramref name="word"/> is a known form, judged the way the macOS spell checker
    /// judges it (measured): a lower case entry matches in any letter case ("the", "The", "THE"),
    /// an entry with a capital only with that capital ("London" and "LONDON" pass, "london" does
    /// not). "ё" counts as "е", since the lists store "е" and the Mac accepts both spellings.
    /// </summary>
    public bool Contains(string word)
    {
        if (word.Length == 0) return false;
        word = FoldYo(word);
        if (ContainsExact(word)) return true;
        var lower = word.ToLowerInvariant();
        if (lower != word && ContainsExact(lower)) return true;
        if (!char.IsUpper(word[0])) return false;
        var capital = char.ToUpperInvariant(lower[0]) + lower[1..];
        return capital != word && ContainsExact(capital);
    }

    /// <summary>Whether the list holds exactly this spelling (no case folding, no "ё" folding).</summary>
    public bool ContainsExact(string form)
    {
        int max = Encoding.UTF8.GetMaxByteCount(form.Length);
        Span<byte> target = max <= 1024 ? stackalloc byte[max] : new byte[max];
        target = target[..Encoding.UTF8.GetBytes(form, target)];
        if (target.Length > 255 || _blocks.Length == 0) return false;

        // The last block whose first word is not greater than the target.
        int lo = 0, hi = _blocks.Length - 1, block = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int c = Head(mid).SequenceCompareTo(target);
            if (c == 0) return true;
            if (c < 0) { block = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (block < 0) return false;

        Span<byte> current = stackalloc byte[256];
        var head = Head(block);
        head.CopyTo(current);
        int length = head.Length;
        int pos = _blocks[block] + 1 + head.Length;
        int end = Math.Min(_blockSize, Count - block * _blockSize);
        for (int i = 1; i < end; i++)
        {
            int shared = _data[pos], suffix = _data[pos + 1];
            _data.AsSpan(pos + 2, suffix).CopyTo(current[shared..]);
            length = shared + suffix;
            pos += 2 + suffix;
            int c = current[..length].SequenceCompareTo(target);
            if (c == 0) return true;
            if (c > 0) return false;
        }
        return false;
    }

    private ReadOnlySpan<byte> Head(int block)
    {
        int pos = _blocks[block];
        return _data.AsSpan(pos + 1, _data[pos]);
    }

    internal static string FoldYo(string word) =>
        word.Contains('ё') || word.Contains('Ё') ? word.Replace('ё', 'е').Replace('Ё', 'Е') : word;
}
