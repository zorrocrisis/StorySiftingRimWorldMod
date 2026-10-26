using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace StoryRecognition
{
    internal class SiftingChannelsUtils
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

        private static long GetTimestamp(string line)
        {
            var match = TimestampRegex.Match(line);
            return long.Parse(match.Groups["ts"].Value);
        }
    }

    // Example usage:
    //
    // SiftingChannelsUtils.MergeFiles("log1.txt", "log2.txt", "merged.txt");
    // SiftingChannelsUtils.SortLogs("merged.txt", "sorted.txt", SiftingChannelsUtils.SortOrder.OldestFirst);
    // SiftingChannelsUtils.ReduceToDescription("sorted.txt", "final.txt");
}
