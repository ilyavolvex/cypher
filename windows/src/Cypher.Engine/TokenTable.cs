using System.Globalization;
using System.Text;
using Cypher.Core;

namespace Cypher.Engine;

/// <summary>
/// tokens.txt: one "piece id" per line, the SentencePiece word-start marker U+2581 standing for a
/// space, and the blank as the last id.
/// </summary>
public sealed class TokenTable
{
    const char WordStart = '▁';

    public IReadOnlyList<string> Pieces { get; }
    public int BlankId { get; }
    public int Count => Pieces.Count;

    readonly bool[] startsWord, punctuation;
    readonly int[] caseCanonical;

    TokenTable(string[] pieces)
    {
        Pieces = pieces;
        BlankId = Array.IndexOf(pieces, "<blk>");
        if (BlankId != pieces.Length - 1) throw new InvalidDataException("tokens.txt: <blk> must be the last token");
        startsWord = pieces.Select(p => p.Length > 0 && p[0] == WordStart).ToArray();
        punctuation = pieces.Select(IsPunctuationOnly).ToArray();
        // FluidAudio's caseVariantCanonicalIds: pieces that differ only in case share one id, the
        // lower-case one where it exists, else the smallest.
        caseCanonical = Enumerable.Range(0, pieces.Length).ToArray();
        foreach (var group in Enumerable.Range(0, pieces.Length - 1).GroupBy(i => pieces[i].ToLowerInvariant()).Where(g => g.Count() > 1))
        {
            int canonical = group.Where(i => pieces[i] == group.Key).Select(i => (int?)i).FirstOrDefault() ?? group.Min();
            foreach (var id in group) caseCanonical[id] = canonical;
        }
    }

    /// <summary>The piece starts a word (SentencePiece marker).</summary>
    public bool StartsWord(int id) => startsWord[id];
    /// <summary>The piece is made only of punctuation and symbol characters (FluidAudio's isPunctuationOnlyPiece).</summary>
    public bool IsPunctuation(int id) => punctuation[id];
    /// <summary>Appending the piece after a word cannot glue two words: it starts a word or is punctuation.</summary>
    public bool IsSpliceSafe(int id) => startsWord[id] || punctuation[id];
    /// <summary>One id per case-only variant group, so "▁Meeting" and "▁meeting" compare equal.</summary>
    public int CaseCanonical(int id) => caseCanonical[id];

    static bool IsPunctuationOnly(string piece) => piece.Length > 0 && piece.EnumerateRunes().All(r =>
        Rune.GetUnicodeCategory(r) is UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation
            or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation
            or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation or UnicodeCategory.MathSymbol
            or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.OtherSymbol);

    public static TokenTable Load(string path)
    {
        var entries = new List<(string Piece, int Id)>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            if (line.Length == 0) continue;
            int space = line.LastIndexOf(' ');
            entries.Add((line[..space], int.Parse(line[(space + 1)..], CultureInfo.InvariantCulture)));
        }
        var pieces = new string[entries.Count];
        foreach (var (piece, id) in entries) pieces[id] = piece;
        return new TokenTable(pieces);
    }

    /// <summary>The text of a token sequence: pieces joined, word-start markers as spaces, trimmed.</summary>
    public string Text(IEnumerable<int> ids)
    {
        var sb = new StringBuilder();
        foreach (var id in ids) sb.Append(Pieces[id]);
        return sb.Replace(WordStart, ' ').ToString().Trim();
    }

    /// <summary>
    /// Which tokens a decode held to <paramref name="alphabet"/> may emit; the blank is always allowed.
    /// <paramref name="excludedLetters"/> are letters the language never uses although its alphabet has
    /// them (the Mac app sets them for Czech and Slovak only).
    /// </summary>
    public bool[] Mask(Script alphabet, string excludedLetters = "")
    {
        var mask = new bool[Count];
        for (int i = 0; i < Count; i++)
        {
            var piece = Pieces[i];
            mask[i] = i == BlankId || (Fits(piece, alphabet) && piece.IndexOfAny(excludedLetters.ToCharArray()) < 0);
        }
        return mask;
    }

    /// <summary>
    /// The Mac engine's per-token alphabet rule (FluidAudio TokenLanguageFilter.matches, which the Mac
    /// app relies on; see THIRD-PARTY-NOTICES): the word-start marker is ignored and a piece of only
    /// that marker fits everything; ASCII digits, punctuation and space plus currency signs fit every
    /// alphabet; ASCII letters fit only Latin; Latin also takes Latin-1, Latin Extended A and B,
    /// combining marks and Latin Extended Additional; Cyrillic takes U+0400 to U+04FF; Greek takes
    /// U+0370 to U+03FF, U+1F00 to U+1FFF and combining marks. Anything else fits nothing, so a
    /// typographic apostrophe or an emoji piece is never a held choice.
    /// </summary>
    public static bool Fits(string piece, Script alphabet)
    {
        foreach (var rune in piece.EnumerateRunes())
        {
            int v = rune.Value;
            if (v == WordStart) continue;
            if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.CurrencySymbol) continue;
            bool asciiLetter = v is >= 0x41 and <= 0x5A or >= 0x61 and <= 0x7A;
            bool ascii = v is >= 0x20 and <= 0x7F;
            bool ok = alphabet switch
            {
                Script.Latin => ascii || v is >= 0xA0 and <= 0x24F or >= 0x300 and <= 0x36F or >= 0x1E00 and <= 0x1EFF,
                Script.Cyrillic => (ascii && !asciiLetter) || v is >= 0x400 and <= 0x4FF,
                _ => (ascii && !asciiLetter) || v is >= 0x370 and <= 0x3FF or >= 0x1F00 and <= 0x1FFF or >= 0x300 and <= 0x36F,
            };
            if (!ok) return false;
        }
        return true;
    }
}
