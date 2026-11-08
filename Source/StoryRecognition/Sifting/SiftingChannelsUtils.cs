using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Verse;

namespace StoryRecognition.Sifting
{
    internal partial class SiftingChannelsUtils
    {
        /// <summary>
        /// Maximum milliseconds of work per frame before the coroutine yields.
        /// Lower = smoother game, slower processing. Higher = faster processing, more risk of stutter.
        /// </summary>
        public static double FrameBudgetMs = 3.0;

        private struct LogEntry
        {
            public long Timestamp;
            public int Index; // original position, used as a tie-breaker to keep the sort stable
            public string Line;
        }

        public enum SortOrder
        {
            OldestFirst,
            NewestFirst
        }

        // Matches e.g. "_Timestamp_315053_Location"
        private static readonly Regex TimestampRegex =
            new Regex(@"_Timestamp_(?<ts>\d+)_Location", RegexOptions.Compiled);

        // Matches e.g. "_ID_J4_"
        private static readonly Regex IdRegex =
            new Regex(@"_ID_(?<id>[^_]+)_", RegexOptions.Compiled);

        private const string FullInfoMarker = "_FullInfo_";

        /// <summary>
        /// Merges two text files into a new one (file1 lines first, then file2 lines).
        /// </summary>
        public static void MergeFiles(string inputFile1, string inputFile2, string outputFile)
        {
            var lines = File.ReadAllLines(inputFile1)
                .Concat(File.ReadAllLines(inputFile2))
                .Where(l => !string.IsNullOrWhiteSpace(l)); // skip empty lines

            File.WriteAllLines(outputFile, lines);
        }

        /// <summary>
        /// Sorts the log lines by the number found in "_Timestamp_{n}_Location".
        /// Throws a FormatException if any line doesn't contain a timestamp.
        /// </summary>
        public static void SortLogs(string inputFile, string outputFile, SortOrder order)
        {
            var lines = File.ReadAllLines(inputFile)
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .ToList();

            // Check that every line has a timestamp
            var invalidLineNumbers = new List<int>();
            for (int i = 0; i < lines.Count; i++)
            {
                if (!TimestampRegex.IsMatch(lines[i]))
                    invalidLineNumbers.Add(i + 1);
            }

            if (invalidLineNumbers.Count > 0)
            {
                throw new FormatException(
                    $"{invalidLineNumbers.Count} line(s) don't contain a '_Timestamp_<n>_Location' pattern. " +
                    $"Line numbers: {string.Join(", ", invalidLineNumbers.Take(20))}" +
                    (invalidLineNumbers.Count > 20 ? ", ..." : ""));
            }

            // LINQ's OrderBy is stable, so lines with equal timestamps keep their original order
            IEnumerable<string> sorted = order == SortOrder.OldestFirst
                ? lines.OrderBy(GetTimestamp)
                : lines.OrderByDescending(GetTimestamp);

            File.WriteAllLines(outputFile, sorted);
        }

        /// <summary>
        /// 1. Removes duplicate logs (same "_ID_xx_"), keeping the first occurrence.
        /// 2. Strips everything up to and including "_FullInfo_", leaving only the description.
        /// </summary>
        public static void ReduceToDescription(string inputFile, string outputFile)
        {
            var seenIds = new HashSet<string>();
            var result = new List<string>();

            foreach (var line in File.ReadAllLines(inputFile))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                // Dedup by ID (lines without an ID are kept)
                var idMatch = IdRegex.Match(line);
                if (idMatch.Success && !seenIds.Add(idMatch.Groups["id"].Value))
                    continue; // already seen -> duplicate

                // Keep only the description
                int markerIndex = line.IndexOf(FullInfoMarker, StringComparison.Ordinal);
                string description = markerIndex >= 0
                    ? line.Substring(markerIndex + FullInfoMarker.Length)
                    : line; // no marker: leave the line untouched

                result.Add(description);
            }

            File.WriteAllLines(outputFile, result);
        }

        /// <summary>
        /// Blocking version of <see cref="SiftLogsCoroutine"/> (merge -> sort -> dedup + reduce
        /// to description), for running on a background thread. Intermediate files are
        /// created next to outputFile and deleted afterwards.
        /// </summary>
        public static void SiftLogs(string inputFile1, string inputFile2, string outputFile, SortOrder order)
        {
            string mergedTmp = outputFile + ".merged.tmp";
            string sortedTmp = outputFile + ".sorted.tmp";

            try
            {
                EnsureDifferentPaths(outputFile, inputFile1, inputFile2);
                MergeFiles(inputFile1, inputFile2, mergedTmp);
                SortLogs(mergedTmp, sortedTmp, order);
                ReduceToDescription(sortedTmp, outputFile);
            }
            finally
            {
                TryDelete(mergedTmp);
                TryDelete(sortedTmp);
            }
        }

        /// <summary>
        /// The key the merge uses to spot duplicate logs: the "_ID_xx_" value, or the whole
        /// line if it has no ID.
        /// </summary>
        public static string GetDedupKey(string line)
        {
            var idMatch = IdRegex.Match(line);
            return idMatch.Success ? idMatch.Groups["id"].Value : line;
        }

        private static long GetTimestamp(string line)
        {
            var match = TimestampRegex.Match(line);
            return long.Parse(match.Groups["ts"].Value);
        }

    // Example usage:
    //
    // SiftingChannelsUtils.MergeFiles("log1.txt", "log2.txt", "merged.txt");
    // SiftingChannelsUtils.SortLogs("merged.txt", "sorted.txt", SiftingChannelsUtils.SortOrder.OldestFirst);
    // SiftingChannelsUtils.ReduceToDescription("sorted.txt", "final.txt");


    // Coroutine versions of the log utilities. They stream the files line by line and
    // yield to Unity whenever the per-frame time budget is used up, so the game never
    // freezes while big log files are processed.
    //
    // Shares the regexes, SortOrder enum and GetTimestamp with SiftingChannelsUtils.cs.


    // ---------------------------------------------------------------------
    // Full pipeline: merge -> sort -> dedup + reduce to description
    // ---------------------------------------------------------------------

    /// <summary>
    /// Runs the whole pipeline without blocking the game.
    /// Intermediate files are created next to outputFile and deleted afterwards.
    /// </summary>
    public static IEnumerator SiftLogsCoroutine(
        string inputFile1,
        string inputFile2,
        string outputFile,
        SortOrder order,
        Action onComplete = null,
        Action<Exception> onError = null)
    {
        return RunSafely(SiftLogsInternal(inputFile1, inputFile2, outputFile, order), onComplete, onError);
    }

    private static IEnumerator SiftLogsInternal(string inputFile1, string inputFile2, string outputFile, SortOrder order)
    {
        string mergedTmp = outputFile + ".merged.tmp";
        string sortedTmp = outputFile + ".sorted.tmp";

        try
        {
            // Iterator methods are lazy: nothing runs until MoveNext() is called,
            // so it's safe to create all the steps up front.
            var steps = new[]
            {
            MergeFilesCoroutine(inputFile1, inputFile2, mergedTmp),
            SortLogsCoroutine(mergedTmp, sortedTmp, order),
            ReduceToDescriptionCoroutine(sortedTmp, outputFile)
        };

            foreach (var step in steps)
            {
                // Run each step to completion, passing its yields on to Unity
                while (step.MoveNext())
                    yield return step.Current;
            }
        }
        finally
        {
            TryDelete(mergedTmp);
            TryDelete(sortedTmp);
        }
    }

    // ---------------------------------------------------------------------
    // Individual steps
    // ---------------------------------------------------------------------

    public static IEnumerator MergeFilesCoroutine(string inputFile1, string inputFile2, string outputFile)
    {
        EnsureDifferentPaths(outputFile, inputFile1, inputFile2);

        var sw = Stopwatch.StartNew();
        using (var writer = new StreamWriter(outputFile, false))
        {
            foreach (var path in new[] { inputFile1, inputFile2 })
            {
                using (var reader = new StreamReader(path))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        writer.WriteLine(line);

                        if (sw.Elapsed.TotalMilliseconds >= FrameBudgetMs)
                        {
                            yield return null;
                            sw.Restart();
                        }
                    }
                }
            }
        }
    }

    public static IEnumerator SortLogsCoroutine(string inputFile, string outputFile, SortOrder order)
    {
        var entries = new List<LogEntry>();
        var invalidLineNumbers = new List<int>();
        var sw = Stopwatch.StartNew();
        int lineNumber = 0;

        // Phase 1: read + parse timestamps (budgeted)
        using (var reader = new StreamReader(inputFile))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line)) continue;

                var match = TimestampRegex.Match(line);
                if (!match.Success)
                {
                    invalidLineNumbers.Add(lineNumber);
                }
                else
                {
                    entries.Add(new LogEntry
                    {
                        Timestamp = long.Parse(match.Groups["ts"].Value),
                        Index = entries.Count,
                        Line = line
                    });
                }

                if (sw.Elapsed.TotalMilliseconds >= FrameBudgetMs)
                {
                    yield return null;
                    sw.Restart();
                }
            }
        }

        if (invalidLineNumbers.Count > 0)
        {
            string shown = string.Join(", ", invalidLineNumbers.GetRange(0, Math.Min(20, invalidLineNumbers.Count)).ConvertAll(n => n.ToString()).ToArray());
            throw new FormatException(
                invalidLineNumbers.Count + " line(s) don't contain a '_Timestamp_<n>_Location' pattern. Line numbers: "
                + shown + (invalidLineNumbers.Count > 20 ? ", ..." : ""));
        }

        // Phase 2: sort. This is a single in-memory operation (fast, even for 100k+ lines),
        // so we give the game a fresh frame first.
        yield return null;
        bool descending = order == SortOrder.NewestFirst;
        var array = entries.ToArray();
        Array.Sort(array, (a, b) =>
        {
            int c = a.Timestamp.CompareTo(b.Timestamp);
            if (descending) c = -c;
            return c != 0 ? c : a.Index.CompareTo(b.Index); // stable
        });
        yield return null;

        // Phase 3: write (budgeted)
        sw.Restart();
        using (var writer = new StreamWriter(outputFile, false))
        {
            for (int i = 0; i < array.Length; i++)
            {
                writer.WriteLine(array[i].Line);

                if (sw.Elapsed.TotalMilliseconds >= FrameBudgetMs)
                {
                    yield return null;
                    sw.Restart();
                }
            }
        }
    }

    public static IEnumerator ReduceToDescriptionCoroutine(string inputFile, string outputFile)
    {
        // Reading and writing at the same time, so the files must differ
        EnsureDifferentPaths(outputFile, inputFile);

        var seenIds = new HashSet<string>();
        var sw = Stopwatch.StartNew();

        using (var reader = new StreamReader(inputFile))
        using (var writer = new StreamWriter(outputFile, false))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    var idMatch = IdRegex.Match(line);
                    bool isDuplicate = idMatch.Success && !seenIds.Add(idMatch.Groups["id"].Value);

                    if (!isDuplicate)
                    {
                        int markerIndex = line.IndexOf(FullInfoMarker, StringComparison.Ordinal);
                        writer.WriteLine(markerIndex >= 0
                            ? line.Substring(markerIndex + FullInfoMarker.Length)
                            : line);
                    }
                }

                if (sw.Elapsed.TotalMilliseconds >= FrameBudgetMs)
                {
                    yield return null;
                    sw.Restart();
                }
            }
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>
    /// Wraps a routine so exceptions can be reported through a callback instead of just
    /// killing the coroutine (C# doesn't allow try/catch around 'yield return').
    /// </summary>
    public static IEnumerator RunSafely(IEnumerator routine, Action onComplete = null, Action<Exception> onError = null)
    {
        while (true)
        {
            try
            {
                if (!routine.MoveNext()) break;
            }
            catch (Exception ex)
            {
                if (onError != null) onError(ex);
                yield break;
            }

            yield return routine.Current;
        }

        if (onComplete != null) onComplete();
    }

    private static void EnsureDifferentPaths(string outputFile, params string[] inputFiles)
    {
        string fullOutput = Path.GetFullPath(outputFile);
        foreach (var input in inputFiles)
        {
            if (string.Equals(fullOutput, Path.GetFullPath(input), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The output file must be different from the input file(s): " + outputFile);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* ignore cleanup failures */ }
    }

    // Example usage (RimWorld):
    //
    // CoroutineRunner.Instance.StartCoroutine(
    //     SiftingChannelsUtils.SiftLogsCoroutine(
    //         file1, file2, finalOutputPath,
    //         SiftingChannelsUtils.SortOrder.OldestFirst,
    //         onComplete: () => Verse.Log.Message("Logs sifted."),
    //         onError: ex => Verse.Log.Error("Sifting failed: " + ex)));
    //
    // Or run a single step:
    //
    // CoroutineRunner.Instance.StartCoroutine(
    //     SiftingChannelsUtils.RunSafely(
    //         SiftingChannelsUtils.SortLogsCoroutine(merged, sorted, SiftingChannelsUtils.SortOrder.NewestFirst),
    //         onComplete: () => Verse.Log.Message("Sorted."),
    //         onError: ex => Verse.Log.Error(ex.ToString())));

}
}
