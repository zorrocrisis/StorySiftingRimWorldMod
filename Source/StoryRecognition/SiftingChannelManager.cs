// SiftingChannelManager.cs
// Reads two sifting channels (event logs, dialogue logs) from text files and merges
// them into one log pool, with control over how many logs each channel contributes.
//
// Assumptions (adjust ReadLogs if they do not hold):
//   - each file is plain text with one log per line; blank lines are ignored;
//   - each file is already the output of that channel's own sifting step;
//   - "First" means the first N logs in the file and "Last" the last N. "Last" gives
//     the latest logs only if the file is written in chronological order (appended
//     as logs are produced); otherwise it gives whatever the sifter wrote last.
//     "Latest" ignores file order and uses the "Timestamp_<n>" field instead.
//
// Usage:
//   var mgr = new SiftingChannelManager(eventsPath, dialoguePath);
//
//   // Dialogue count = 100% of the event count (10 events -> 10 dialogue logs)
//   MergeResult a = mgr.BuildPool(MergeSpec.ByPercent(100));
//
//   // Half as many dialogue logs as event logs
//   MergeResult b = mgr.BuildPool(MergeSpec.ByPercent(50));
//
//   // Explicit counts: 10 event logs and 4 dialogue logs
//   MergeResult c = mgr.BuildPool(MergeSpec.ByCount(10, 4));
//
//   List<string> pool = a.Pool;   // goes to the narrative generator

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace StoryRecognition
{

    public enum SelectionMode
    {
        First,   // first N logs, in file order
        Last,    // last N logs, in file order (the latest, if the file is appended chronologically)
        Latest,  // the N logs with the highest Timestamp_<n>, kept in file order.
                 // Logs without a timestamp count as oldest; if none has one, behaves like Last.
        Earliest, // the N logs with the lowest Timestamp_<n>, kept in file order.
                  // Logs without a timestamp count as newest; if none has one, behaves like Last.
        Random   // N logs chosen at random (seeded), kept in file order
    }

    public enum MergeOrder
    {
        EventsThenDialogue, // all event logs, then all dialogue logs
        ByTimestamp         // sort by the "Timestamp_<n>" field; logs without one go last
    }

    /// <summary>How many logs each channel contributes. Create it with ByCount or ByPercent.</summary>
    public class MergeSpec
    {
        /// <summary>Event logs to include. Null means every event log in the file.</summary>
        public int? EventCount;

        /// <summary>Dialogue logs to include. If set, it wins over DialoguePercent.</summary>
        public int? DialogueCount;

        /// <summary>
        /// Dialogue logs as a percentage (0-100, values above 100 allowed) of the event
        /// logs included in the pool. 100 = as many dialogue logs as event logs, 50 = half.
        /// </summary>
        public double? DialoguePercent;

        public SelectionMode Selection = SelectionMode.First;
        public int Seed = 12345;                       // only used with SelectionMode.Random
        public MergeOrder Order = MergeOrder.EventsThenDialogue;

        public static MergeSpec ByCount(int eventCount, int dialogueCount)
        {
            if (eventCount < 0) throw new ArgumentOutOfRangeException("eventCount");
            if (dialogueCount < 0) throw new ArgumentOutOfRangeException("dialogueCount");
            return new MergeSpec { EventCount = eventCount, DialogueCount = dialogueCount };
        }

        /// <param name="dialoguePercent">0-100 scale (100 = same number as event logs).</param>
        /// <param name="eventCount">Optional cap on event logs. Null includes all of them.</param>
        public static MergeSpec ByPercent(double dialoguePercent, int? eventCount = null)
        {
            if (dialoguePercent < 0) throw new ArgumentOutOfRangeException("dialoguePercent");
            if (eventCount.HasValue && eventCount.Value < 0) throw new ArgumentOutOfRangeException("eventCount");
            return new MergeSpec { EventCount = eventCount, DialoguePercent = dialoguePercent };
        }
    }

    /// <summary>The merged pool plus the numbers behind it, handy for reporting.</summary>
    public class MergeResult
    {
        public List<string> Pool = new List<string>();
        public int EventsAvailable;
        public int EventsIncluded;
        public int DialogueAvailable;
        public int DialogueRequested;
        public int DialogueIncluded;

        /// <summary>Problems met while merging (missing files, shortfalls). Log them on the main thread.</summary>
        public List<string> Warnings = new List<string>();

        /// <summary>Set by SiftingChannelRunner when the pool was also written to a file.</summary>
        public string OutputPath;

        public override string ToString()
        {
            return "events " + EventsIncluded + "/" + EventsAvailable
                 + ", dialogue " + DialogueIncluded + "/" + DialogueAvailable
                 + " (requested " + DialogueRequested + ")";
        }
    }

    public class SiftingChannelManager
    {
        private static readonly Regex TimestampRx =
            new Regex(@"Timestamp_(?<ts>\d+)", RegexOptions.Compiled);

        private readonly string eventLogPath;
        private readonly string dialogueLogPath;

        public SiftingChannelManager(string eventLogPath, string dialogueLogPath)
        {
            this.eventLogPath = eventLogPath;
            this.dialogueLogPath = dialogueLogPath;
        }

        /// <summary>
        /// Reads both files (fresh on every call, since sifting rewrites them between
        /// sessions) and merges them according to the spec.
        /// </summary>
        public MergeResult BuildPool(MergeSpec spec)
        {
            if (spec == null) throw new ArgumentNullException("spec");
            if (!spec.DialogueCount.HasValue && !spec.DialoguePercent.HasValue)
                throw new ArgumentException("MergeSpec needs DialogueCount or DialoguePercent.");

            var warnings = new List<string>();
            List<string> events = ReadLogs(eventLogPath, warnings);
            List<string> dialogue = ReadLogs(dialogueLogPath, warnings);

            // 1. Event channel
            int eventTake = spec.EventCount.HasValue
                ? Math.Min(spec.EventCount.Value, events.Count)
                : events.Count;
            List<string> chosenEvents = Pick(events, eventTake, spec.Selection, spec.Seed);

            // 2. Dialogue channel. The percentage is relative to the event logs included.
            int wanted = spec.DialogueCount.HasValue
                ? spec.DialogueCount.Value
                : (int)Math.Round(chosenEvents.Count * spec.DialoguePercent.Value / 100.0,
                                  MidpointRounding.AwayFromZero);
            int dialogueTake = Math.Min(wanted, dialogue.Count);
            List<string> chosenDialogue = Pick(dialogue, dialogueTake, spec.Selection, spec.Seed + 1);

            if (dialogueTake < wanted)
            {
                warnings.Add("Requested " + wanted + " dialogue logs but only "
                             + dialogue.Count + " are available.");
            }

            // 3. Merge
            var pool = new List<string>(chosenEvents.Count + chosenDialogue.Count);
            pool.AddRange(chosenEvents);
            pool.AddRange(chosenDialogue);
            if (spec.Order == MergeOrder.ByTimestamp)
                pool = pool.OrderBy(TimestampOf).ToList(); // LINQ OrderBy is stable

            return new MergeResult
            {
                Pool = pool,
                EventsAvailable = events.Count,
                EventsIncluded = chosenEvents.Count,
                DialogueAvailable = dialogue.Count,
                DialogueRequested = wanted,
                DialogueIncluded = chosenDialogue.Count,
                Warnings = warnings
            };
        }

        /// <summary>One log per line, blank lines skipped. A missing file gives an empty list.</summary>
        public static List<string> ReadLogs(string path, List<string> warnings = null)
        {
            var logs = new List<string>();
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                if (warnings != null) warnings.Add("Log file not found: " + path);
                return logs;
            }

            foreach (string line in File.ReadAllLines(path))
            {
                string trimmed = line.Trim();
                if (trimmed.Length > 0) logs.Add(trimmed);
            }
            return logs;
        }

        // Picks n logs from source. Random picks are kept in file order.
        private static List<string> Pick(List<string> source, int n, SelectionMode mode, int seed)
        {
            if (n <= 0) return new List<string>();
            if (n >= source.Count) return new List<string>(source);
            if (mode == SelectionMode.First) return source.GetRange(0, n);
            if (mode == SelectionMode.Last) return source.GetRange(source.Count - n, n);

            if (mode == SelectionMode.Latest)
            {
                var ranked = Enumerable.Range(0, source.Count)
                    .Select(i => new { Index = i, Ts = ParseTimestamp(source[i], long.MinValue) })
                    .ToList();

                // No log carries a timestamp: nothing to rank by, so fall back to file order.
                if (ranked.All(r => r.Ts == long.MinValue))
                    return source.GetRange(source.Count - n, n);

                // Highest timestamp first; ties go to the later line in the file.
                List<int> latest = ranked
                    .OrderByDescending(r => r.Ts)
                    .ThenByDescending(r => r.Index)
                    .Take(n)
                    .Select(r => r.Index)
                    .ToList();
                latest.Sort(); // keep file order in the output
                return latest.Select(i => source[i]).ToList();
            }

            if (mode == SelectionMode.Earliest)
            {
                var ranked = Enumerable.Range(0, source.Count)
                    .Select(i => new { Index = i, Ts = ParseTimestamp(source[i], long.MinValue) })
                    .ToList();

                // No log carries a timestamp: nothing to rank by, so fall back to file order.
                if (ranked.All(r => r.Ts == long.MinValue))
                    return source.GetRange(source.Count - n, n);

                // Earliest timestamp first; ties go to the later line in the file.
                List<int> earliest = ranked
                    .OrderBy(r => r.Ts)
                    .ThenBy(r => r.Index)
                    .Take(n)
                    .Select(r => r.Index)
                    .ToList();
                earliest.Sort(); // keep file order in the output
                return earliest.Select(i => source[i]).ToList();
            }

            var rng = new System.Random(seed);
            List<int> idx = Enumerable.Range(0, source.Count).ToList();
            for (int i = 0; i < n; i++) // partial Fisher-Yates
            {
                int j = rng.Next(i, idx.Count);
                int tmp = idx[i]; idx[i] = idx[j]; idx[j] = tmp;
            }
            List<int> chosen = idx.GetRange(0, n);
            chosen.Sort();
            return chosen.Select(i => source[i]).ToList();
        }

        // Used by MergeOrder.ByTimestamp: logs without a timestamp sort last.
        private static long TimestampOf(string log)
        {
            return ParseTimestamp(log, long.MaxValue);
        }

        private static long ParseTimestamp(string log, long fallback)
        {
            Match m = TimestampRx.Match(log);
            long value;
            return m.Success && long.TryParse(m.Groups["ts"].Value, out value) ? value : fallback;
        }
    }
}

