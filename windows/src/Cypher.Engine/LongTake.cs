namespace Cypher.Engine;

/// <summary>
/// Takes longer than one model window (15 s), handled the way the Mac engine handles them (FluidAudio
/// 0.18.5 ChunkProcessor, Parakeet v3 defaults): overlapping windows decoded one by one with a fresh
/// decoder state, window starts moved into nearby pauses, a short final window filled backwards with
/// real audio, and the windows' tokens merged where they overlap.
///
/// Not ported: the seam-gap repair pass (re-decodes gaps the merge left; FluidAudio runs it by
/// default), parallel window decoding, and the encoder-ladder pause cuts (the Mac's v3 encoder has no
/// ladder, so they are off there too).
/// </summary>
static class LongTake
{
    const int Frame = ParakeetEngine.FrameSamples;
    /// <summary>Samples per window: one model window less one mel hop, whole frames (239,360).</summary>
    public const int ChunkSamples = (ParakeetEngine.WindowSamples - 160) / Frame * Frame;
    /// <summary>2 s of overlap between neighbouring windows, whole frames.</summary>
    const int OverlapSamples = 32_000 / Frame * Frame;
    internal const int StrideSamples = ChunkSamples - OverlapSamples;
    /// <summary>How far before its stride mark a window start may move into a pause (the 4 s search).</summary>
    internal const int StartSearchFrames = 50;
    const double OverlapSeconds = 2.0, FrameSeconds = 0.08;
    /// <summary>Below this frame RMS the audio counts as digital silence (FluidAudio speechRmsFloor).</summary>
    const float SpeechRmsFloor = 0.0005f, SpeechRmsCeiling = 0.008f;
    /// <summary>A window whose last 6 frames are below the speech gate ends in a pause and flushes.</summary>
    const int QuietTailFrames = 6;
    /// <summary>Seam timing: a right-window token at least this far into its window keeps its own time.</summary>
    const int SeamHeadGuardFrames = 6;

    /// <summary>One window of the plan, in samples of the whole take.</summary>
    /// <param name="Start">First sample the window emits tokens for.</param>
    /// <param name="DecodeStart">First sample fed to the encoder (before Start for a backfilled final window).</param>
    /// <param name="AudioEnd">Last sample fed to the encoder.</param>
    public sealed record Window(int Start, int DecodeStart, int AudioEnd, bool IsLast)
    {
        public int FrameOffset => DecodeStart / Frame;
        /// <summary>Local frame from which tokens count; earlier ones are decoded and dropped.</summary>
        public int EmitFrom => (Start - DecodeStart) / Frame;
        public int EndFrame => AudioEnd / Frame;
    }

    /// <summary>FluidAudio's planWindows over silence-aligned starts, with the end-aligned final window.</summary>
    public static List<Window> Plan(ReadOnlySpan<float> samples)
    {
        int total = samples.Length;
        var starts = SilenceAlignedStarts(samples);
        int speechEnd = SpeechEnd(samples);
        var plan = new List<Window>();
        int index = 0, start = starts[0];
        while (start < total)
        {
            int warmup = LastChunkWarmup(start, total, speechEnd);
            int visible = Math.Max(Frame, ChunkSamples - warmup);
            bool isLast = start + visible >= total;
            int chunkEnd = isLast ? total : start + visible;
            if (chunkEnd <= start) break;
            // A final window that ends in a long run of digital silence decodes badly, so it stops
            // at the last frame with sound.
            int audioEnd = isLast ? Math.Min(chunkEnd, speechEnd) : chunkEnd;
            if (audioEnd <= start) break;
            plan.Add(new Window(start, start - warmup, audioEnd, isLast));
            index++;
            if (isLast) break;
            start = index < starts.Count ? starts[index] : start + StrideSamples;
        }
        return plan;
    }

    /// <summary>
    /// Backfill for a short final window: fill it backwards with real audio (decoded, its tokens
    /// dropped) instead of leaving it short. Zero for every other window.
    /// </summary>
    static int LastChunkWarmup(int start, int total, int speechEnd)
    {
        bool isLast = start + ChunkSamples >= total;
        int remaining = Math.Min(speechEnd, total) - start;
        if (!isLast || remaining <= 0 || start <= 0) return 0;
        int fill = (ChunkSamples - remaining) / Frame * Frame;
        if (fill <= 0) return 0;
        return Math.Max(0, Math.Min(start / Frame * Frame, fill));
    }

    /// <summary>
    /// Window starts one stride apart, each moved to the quietest frame within 4 s when that frame is
    /// clearly silent (energy at most 5% of the search's median), else within 0.5 s when it is a clear
    /// dip (35%), else left on the stride; never so late that the overlap drops under 6 frames.
    /// </summary>
    static List<int> SilenceAlignedStarts(ReadOnlySpan<float> samples)
    {
        int total = samples.Length;
        var starts = new List<int> { 0 };
        int previous = 0;
        for (int target = StrideSamples; target < total; target += StrideSamples)
        {
            int targetFrame = target / Frame;
            int latestCovered = previous + ChunkSamples - Frame * 6;
            int targetStart = Math.Min(Math.Max(targetFrame * Frame, previous + Frame), latestCovered);
            var (best, score, median) = BestBoundary(samples, targetFrame, StartSearchFrames, previous, latestCovered, targetStart);
            if (!(median > 0 && score <= median * 0.05f))
            {
                (best, score, median) = BestBoundary(samples, targetFrame, 6, previous, latestCovered, targetStart);
                if (!(median > 0 && score <= median * 0.35f)) best = targetStart;
            }
            if (best <= previous) best = Math.Min(previous + StrideSamples, total);
            starts.Add(best);
            previous = best;
        }
        return starts;
    }

    static (int Start, float Score, float Median) BestBoundary(ReadOnlySpan<float> samples, int targetFrame, int radius,
                                                                int previous, int latestCovered, int targetStart)
    {
        int lower = Math.Max(1, targetFrame - radius), upper = Math.Min((samples.Length - 1) / Frame, targetFrame + radius);
        int best = targetStart;
        float bestScore = float.MaxValue;
        var scores = new List<float>();
        for (int f = lower; f <= upper; f++)
        {
            int candidate = f * Frame;
            if (candidate <= previous || candidate > latestCovered) continue;
            // Mean energy within one frame either side of the candidate start.
            int from = Math.Max(0, candidate - Frame), to = Math.Min(samples.Length, candidate + Frame);
            float score = 0;
            if (to > from)
            {
                foreach (var x in samples[from..to]) score += x * x;
                score /= to - from;
            }
            scores.Add(score);
            if (score < bestScore) { bestScore = score; best = candidate; }
        }
        if (scores.Count == 0) return (targetStart, float.MaxValue, 0);
        scores.Sort();
        return (best, bestScore, scores[scores.Count / 2]);
    }

    /// <summary>The take's end less its trailing frames of digital silence.</summary>
    static int SpeechEnd(ReadOnlySpan<float> samples)
    {
        for (int end = samples.Length; end > 0;)
        {
            int start = Math.Max(0, end - Frame);
            if (Rms(samples[start..end]) >= SpeechRmsFloor) return end;
            end = start;
        }
        return samples.Length;
    }

    /// <summary>
    /// The take's speech gate: 0.3 times the 75th percentile of its frame RMS (digital-silence frames
    /// left out), held within 0.0005 to 0.008.
    /// </summary>
    public static float SpeechGate(ReadOnlySpan<float> samples)
    {
        var rms = new List<float>();
        for (int at = 0; at + Frame <= samples.Length; at += Frame)
        {
            float r = Rms(samples.Slice(at, Frame));
            if (r > 0) rms.Add(r);
        }
        if (rms.Count == 0) return SpeechRmsCeiling;
        rms.Sort();
        float reference = rms[Math.Min(rms.Count - 1, (int)(rms.Count * 0.75))];
        return Math.Min(SpeechRmsCeiling, Math.Max(SpeechRmsFloor, reference * 0.3f));
    }

    /// <summary>The window's audio ends in a pause: its last 6 frames are all under the gate.</summary>
    public static bool EndsInPause(ReadOnlySpan<float> window, float gate)
    {
        if (window.Length < QuietTailFrames * Frame) return false;
        for (int i = 1; i <= QuietTailFrames; i++)
            if (Rms(window.Slice(window.Length - i * Frame, Frame)) >= gate) return false;
        return true;
    }

    static float Rms(ReadOnlySpan<float> x)
    {
        float sum = 0;
        foreach (var v in x) sum += v * v;
        return MathF.Sqrt(sum / x.Length);
    }

    /// <summary>One emitted token with its frame on the take's clock.</summary>
    public record struct Token(int Id, int Frame, float LogProbability);

    /// <summary>
    /// Merges the windows' tokens left to right (FluidAudio mergeChunks), then clamps frames to run
    /// forward and drops case-only seam duplicates.
    /// </summary>
    public static List<Token> MergeAll(IReadOnlyList<List<Token>> windows, IReadOnlyList<Window> plan, TokenTable table)
    {
        var merged = windows[0];
        for (int i = 1; i < windows.Count; i++)
            merged = Merge(merged, windows[i], plan[i - 1], plan[i], table);
        if (windows.Count == 1) return merged;
        for (int i = 1; i < merged.Count; i++)
            if (merged[i].Frame < merged[i - 1].Frame) merged[i] = merged[i] with { Frame = merged[i - 1].Frame };
        return CollapseSeamDuplicates(merged, table);
    }

    sealed record Indexed(int Index, Token Token, double Start);

    static List<Token> Merge(List<Token> left, List<Token> right, Window leftWindow, Window rightWindow, TokenTable table)
    {
        if (left.Count == 0) return right;
        if (right.Count == 0) return left;
        double Start(Token t) => t.Frame * FrameSeconds;
        double End(Token t) => Start(t) + FrameSeconds;
        double leftEnd = End(left[^1]), rightStart = Start(right[0]);
        if (leftEnd <= rightStart) return JoinAtPause(left, right, table);

        // A mark the left window flushed at its very end, alone in the overlap, while the right
        // window's first word is too far away to be the same audio: drop the marks and join.
        int lastWord = left.FindLastIndex(t => !table.IsPunctuation(t.Id));
        int firstWord = right.FindIndex(t => !table.IsPunctuation(t.Id));
        if (lastWord >= 0 && firstWord >= 0)
        {
            int end = left.Count;
            while (end > lastWord + 1 && End(left[end - 1]) > rightStart) end--;
            if (end < left.Count && End(left[end - 1]) <= rightStart
                && Start(right[firstWord]) - End(left[lastWord]) >= OverlapSeconds / 2)
                return JoinAtPause(left[..end], right, table);
        }

        var overlapLeft = left.Select((t, i) => new Indexed(i, t, Start(t))).Where(x => x.Start + FrameSeconds > rightStart - OverlapSeconds).ToList();
        var overlapRight = right.Select((t, i) => new Indexed(i, t, Start(t))).Where(x => x.Start < leftEnd + OverlapSeconds).ToList();
        if (overlapLeft.Count < 2 || overlapRight.Count < 2) return MergeByMidpoint(left, right, leftEnd, rightStart, table);

        // Same piece (or a case-only variant) within 1 s.
        bool Match(Indexed l, Indexed r) => table.CaseCanonical(l.Token.Id) == table.CaseCanonical(r.Token.Id)
                                            && Math.Abs(l.Start - r.Start) < OverlapSeconds / 2;
        var pairs = ContiguousMatches(overlapLeft, overlapRight, Match);
        if (pairs.Count < Math.Max(overlapLeft.Count / 2, 1))
        {
            pairs = LongestCommonSubsequence(overlapLeft, overlapRight, Match);
            if (pairs.Count == 0) return MergeByMidpoint(left, right, leftEnd, rightStart, table);
        }
        return MergeUsingMatches(pairs, overlapLeft, overlapRight, left, right, leftWindow, rightWindow, table);
    }

    /// <summary>left + right; a mark both windows closed the same pause with is kept once.</summary>
    static List<Token> JoinAtPause(List<Token> left, List<Token> right, TokenTable table)
    {
        bool same = left.Count > 0 && right.Count > 0 && left[^1].Id == right[0].Id && table.IsPunctuation(right[0].Id);
        return [.. left, .. same ? right.Skip(1) : right];
    }

    /// <summary>The longest run of consecutive matches (first found wins a tie).</summary>
    static List<(int L, int R)> ContiguousMatches(List<Indexed> left, List<Indexed> right, Func<Indexed, Indexed, bool> match)
    {
        var best = new List<(int, int)>();
        for (int i = 0; i < left.Count; i++)
            for (int j = 0; j < right.Count; j++)
            {
                if (!match(left[i], right[j])) continue;
                var run = new List<(int, int)>();
                for (int k = i, l = j; k < left.Count && l < right.Count && match(left[k], right[l]); k++, l++) run.Add((k, l));
                if (run.Count > best.Count) best = run;
            }
        return best;
    }

    static List<(int L, int R)> LongestCommonSubsequence(List<Indexed> left, List<Indexed> right, Func<Indexed, Indexed, bool> match)
    {
        int n = left.Count, m = right.Count;
        var dp = new int[n + 1, m + 1];
        for (int i = 1; i <= n; i++)
            for (int j = 1; j <= m; j++)
                dp[i, j] = match(left[i - 1], right[j - 1]) ? dp[i - 1, j - 1] + 1 : Math.Max(dp[i - 1, j], dp[i, j - 1]);
        var result = new List<(int, int)>();
        for (int i = n, j = m; i > 0 && j > 0;)
        {
            if (match(left[i - 1], right[j - 1])) { result.Add((i - 1, j - 1)); i--; j--; }
            else if (dp[i - 1, j] > dp[i, j - 1]) i--;
            else j--;
        }
        result.Reverse();
        return result;
    }

    static List<Token> MergeUsingMatches(List<(int L, int R)> pairs, List<Indexed> overlapLeft, List<Indexed> overlapRight,
                                         List<Token> left, List<Token> right, Window leftWindow, Window rightWindow, TokenTable table)
    {
        var leftIdx = pairs.Select(p => overlapLeft[p.L].Index).ToList();
        var rightIdx = pairs.Select(p => overlapRight[p.R].Index).ToList();
        // Matched tokens keep the left copy (it had left context); its time moves to the right copy's
        // once that copy is clear of its window's head, or is farther from its edge than the left one.
        var resolved = new Token[pairs.Count];
        for (int k = 0; k < pairs.Count; k++)
        {
            var merged = left[leftIdx[k]];
            var rightCopy = right[rightIdx[k]];
            int intoRightHead = rightCopy.Frame - rightWindow.FrameOffset;
            int fromLeftTail = leftWindow.EndFrame - merged.Frame;
            if (intoRightHead >= SeamHeadGuardFrames || intoRightHead > fromLeftTail) merged = merged with { Frame = rightCopy.Frame };
            resolved[k] = merged;
        }

        var result = new List<Token>(left.Take(leftIdx[0]));
        for (int k = 0; k < pairs.Count; k++)
        {
            result.Add(resolved[k]);
            if (k == pairs.Count - 1) continue;
            var gapLeft = left.GetRange(leftIdx[k] + 1, Math.Max(0, leftIdx[k + 1] - leftIdx[k] - 1));
            var gapRight = right.GetRange(rightIdx[k] + 1, Math.Max(0, rightIdx[k + 1] - rightIdx[k] - 1));
            bool fromRight = gapRight.Count > gapLeft.Count;
            int shift = fromRight ? 0 : resolved[k].Frame - left[leftIdx[k]].Frame;
            foreach (var t in fromRight ? gapRight : gapLeft)
                result.Add(t with { Frame = Math.Min(Math.Max(t.Frame + shift, resolved[k].Frame), resolved[k + 1].Frame) });
        }

        int lastRight = rightIdx[^1];
        if (lastRight + 1 >= right.Count) return result;
        var tail = right.GetRange(lastRight + 1, right.Count - lastRight - 1);
        if (table.IsSpliceSafe(tail[0].Id))
        {
            result.AddRange(tail);
            return result;
        }
        // The splice would land mid-word: let exactly one window spell the seam word.
        int wordStart = lastRight;
        while (wordStart >= 0 && !table.IsSpliceSafe(right[wordStart].Id)) wordStart--;
        int pop = result.FindLastIndex(t => table.IsSpliceSafe(t.Id));
        if (wordStart >= 0 && pop >= 0)
        {
            // The right window heard the seam word from its start: take its spelling of the word.
            result.RemoveRange(pop, result.Count - pop);
            result.AddRange(right.Skip(wordStart));
            return result;
        }
        // The right window starts mid-word: the left one finishes the word, the right resumes at its next word.
        for (int cursor = leftIdx[^1] + 1; cursor < left.Count && !table.IsSpliceSafe(left[cursor].Id); cursor++)
            result.Add(left[cursor]);
        int resume = tail.FindIndex(t => table.IsSpliceSafe(t.Id));
        result.AddRange(resume >= 0 ? tail.Skip(resume) : tail);
        return result;
    }

    /// <summary>No usable match: cut halfway through the overlap, on word boundaries where possible.</summary>
    static List<Token> MergeByMidpoint(List<Token> left, List<Token> right, double leftEnd, double rightStart, TokenTable table)
    {
        double cutoff = (leftEnd + rightStart) / 2;
        int leftCut = left.FindIndex(t => t.Frame * FrameSeconds >= cutoff);
        if (leftCut < 0) leftCut = left.Count;
        int rightCut = right.FindIndex(t => t.Frame * FrameSeconds >= cutoff);
        if (rightCut < 0) rightCut = right.Count;
        if (leftCut > 0)
            while (leftCut < left.Count && !table.IsSpliceSafe(left[leftCut].Id)) leftCut++;
        int scan = rightCut;
        while (scan < right.Count && !table.IsSpliceSafe(right[scan].Id)) scan++;
        if (scan < right.Count) rightCut = scan;
        return [.. left.Take(leftCut), .. right.Skip(rightCut)];
    }

    /// <summary>
    /// Drops a word that repeats the word before it in another case only ("have Have"), when the two
    /// start within the overlap of each other and the first does not end a sentence; the lower-case
    /// copy stays, else the earlier one.
    /// </summary>
    static List<Token> CollapseSeamDuplicates(List<Token> tokens, TokenTable table)
    {
        int overlapFrames = (int)Math.Round(OverlapSeconds / FrameSeconds);
        var words = new List<List<Token>>();
        foreach (var t in tokens)
            if (words.Count == 0 || table.StartsWord(t.Id)) words.Add([t]);
            else words[^1].Add(t);
        var cores = new string[words.Count];
        var endsSentence = new bool[words.Count];
        for (int i = 0; i < words.Count; i++)
        {
            var text = string.Concat(words[i].Select(t => table.Pieces[t.Id].TrimStart('▁')));
            int from = 0, to = text.Length;
            while (from < to && (char.IsPunctuation(text[from]) || char.IsWhiteSpace(text[from]))) from++;
            while (to > from && (char.IsPunctuation(text[to - 1]) || char.IsWhiteSpace(text[to - 1]))) to--;
            cores[i] = text[from..to];
            endsSentence[i] = text.Length > 0 && ".?!:".Contains(text[^1]);
        }
        var keep = Enumerable.Repeat(true, words.Count).ToArray();
        int lastKept = -1;
        for (int i = 0; i < words.Count; i++)
        {
            if (lastKept < 0) { lastKept = i; continue; }
            string previous = cores[lastKept], current = cores[i];
            bool duplicate = previous.Length > 0 && current.Length > 0 && previous != current
                && previous.ToLowerInvariant() == current.ToLowerInvariant() && char.IsLetter(current[0])
                && !endsSentence[lastKept] && words[i][0].Frame - words[lastKept][0].Frame <= overlapFrames;
            if (!duplicate) { lastKept = i; continue; }
            if (current == current.ToLowerInvariant() && previous != previous.ToLowerInvariant())
            {
                keep[lastKept] = false;
                lastKept = i;
            }
            else keep[i] = false;
        }
        return words.Where((_, i) => keep[i]).SelectMany(w => w).ToList();
    }
}
