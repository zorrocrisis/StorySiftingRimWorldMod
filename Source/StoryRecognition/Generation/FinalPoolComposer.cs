using System;
using System.Collections.Generic;
using System.Linq;
using StoryRecognition.Sifting;

namespace StoryRecognition.Generation
{
    /// <summary>
    /// Builds the story pipeline's final log pool from what the two sifting channels
    /// returned. Pure logic (no game or file access), so it's covered by unit tests.
    /// </summary>
    public static class FinalPoolComposer
    {
        /// <summary>
        /// The anomaly channel's full logs, least frequent (most anomalous) first.
        /// <paramref name="shortLogs"/> and <paramref name="fullLogs"/> are parallel lists;
        /// <paramref name="counts"/> maps a short log to how often it occurred.
        /// </summary>
        public static List<string> RankByAnomaly(
            IReadOnlyList<string> shortLogs,
            IReadOnlyList<string> fullLogs,
            IReadOnlyDictionary<string, int> counts)
        {
            int Frequency(int i) =>
                i < shortLogs.Count && counts.TryGetValue(shortLogs[i], out int c) ? c : 0;

            return Enumerable.Range(0, fullLogs.Count)
                .OrderBy(Frequency)
                .ThenBy(i => i)     // among equally frequent logs, keep the earliest
                .Select(i => fullLogs[i])
                .ToList();
        }

        /// <summary>
        /// Picks up to <paramref name="total"/> distinct logs (same duplicate rule as the merge:
        /// same _ID_, or same line if it has no ID).
        /// 1. Reference pairs, lowest NCD first, until <paramref name="referenceQuota"/> is
        ///    reached. A pair is taken whole, skipping lines already picked; a pair that would
        ///    overshoot the quota is skipped in favour of a later one that fits.
        /// 2. Anomaly logs, most anomalous first, until <paramref name="total"/> is reached.
        /// 3. If still short, the remaining reference lines, ignoring the quota.
        /// </summary>
        public static (List<string> referenceLogs, List<string> anomalyLogs) Compose(
            IReadOnlyList<(string Event, string Reference)> referencePairs,
            IReadOnlyList<string> rankedAnomalyLogs,
            int total,
            int referenceQuota)
        {
            var picked = new HashSet<string>();
            var referenceLogs = new List<string>();
            var anomalyLogs = new List<string>();

            List<string> NewLines(params string[] lines) =>
                lines.Where(l => !string.IsNullOrWhiteSpace(l))
                     .GroupBy(SiftingChannelsUtils.GetDedupKey).Select(g => g.First())
                     .Where(l => !picked.Contains(SiftingChannelsUtils.GetDedupKey(l)))
                     .ToList();

            void Take(List<string> target, string line)
            {
                picked.Add(SiftingChannelsUtils.GetDedupKey(line));
                target.Add(line);
            }

            // 1. Reference channel, up to its quota
            referenceQuota = Math.Min(referenceQuota, total);
            foreach (var pair in referencePairs)
            {
                if (referenceLogs.Count >= referenceQuota)
                    break;

                List<string> newLines = NewLines(pair.Event, pair.Reference);
                if (newLines.Count == 0 || referenceLogs.Count + newLines.Count > referenceQuota)
                    continue;

                foreach (string line in newLines)
                    Take(referenceLogs, line);
            }

            // 2. Anomaly channel fills the rest
            foreach (string line in rankedAnomalyLogs)
            {
                if (referenceLogs.Count + anomalyLogs.Count >= total)
                    break;

                if (NewLines(line).Count == 1)
                    Take(anomalyLogs, line);
            }

            // 3. Not enough anomaly logs: top up with leftover reference lines
            foreach (var pair in referencePairs)
            {
                foreach (string line in NewLines(pair.Event, pair.Reference))
                {
                    if (referenceLogs.Count + anomalyLogs.Count >= total)
                        return (referenceLogs, anomalyLogs);

                    Take(referenceLogs, line);
                }
            }

            return (referenceLogs, anomalyLogs);
        }
    }
}
