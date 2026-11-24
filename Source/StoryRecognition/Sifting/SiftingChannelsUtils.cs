using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace StoryRecognition.Sifting
{
    /// <summary>
    /// Merges the two sifting channels' outputs into the final log pool: merge, sort by
    /// timestamp, drop duplicate IDs, reduce to descriptions. Synchronous file work, run on
    /// a background thread by both the F1 pipeline and the B key.
    /// </summary>
    internal static class SiftingChannelsUtils
    {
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
    }
}
