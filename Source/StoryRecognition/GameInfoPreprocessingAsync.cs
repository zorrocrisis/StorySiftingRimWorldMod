#define ENABLE_DEMO

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Verse;

namespace StoryRecognition
{
    internal class GameInfoPreprocessingAsync
    {
        private static readonly Regex ColorRegex =
            new Regex(
                @"</?color(?:=[^>]+)?>",
                RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex PercentageRegex =
            new Regex(
                @"\s*\(\d+%\)",
                RegexOptions.Compiled);

        private static readonly string[] IgnoredPatterns =
        {
            "Copied to clipboard.",
            "[IGN_P]",
            "Object reference not set.",
            "Generating a story...",
            "vs Unaffiliated"
        };

        public async Task<(List<LogEvent>, string)> GetLogEventsAsync(string filePath)
        {

            Log.Warning("[IGN_P] GetLogEventsAsync");

            // Create directories for formatted output files
            string formattedCompleteOutputFilePath = filePath.Replace(".txt", "_complete.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(formattedCompleteOutputFilePath));

            // Format the input lines and write them to output file path
            List<string> inputLines = await GeneralUtils.ReadFileAsync(filePath);
            List<string> formattedLines = await Task.Run(() => FormatLines(inputLines));
            await GeneralUtils.WriteAllLinesToFileAsync(formattedCompleteOutputFilePath, formattedLines);

            // Get the log events as class instances
            List<LogEvent> logEvents = await Task.Run(() => BuildEvents(formattedLines));

            Log.Warning("[IGN_P] Finished processing log events.");

            return (logEvents, formattedCompleteOutputFilePath);
        }

        public async Task WriteLogsWithTags(string filePath, List<LogEvent> finalLogList, string fileName, bool visibilityTag = false, bool countTag = false)
        {
            string formattedFinalOutputFilePath = filePath.Replace(".txt", fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(formattedFinalOutputFilePath));

            List<string> finalLogStringList = finalLogList.Select(log => log.ToShortString(visibilityTag: visibilityTag, countTag: countTag)).ToList();

            await GeneralUtils.WriteAllLinesToFileAsync(formattedFinalOutputFilePath, finalLogStringList);

        }

        private List<string> FormatLines(List<string> inputLines)
        {
            List<string> tempLines = new List<string>();
            HashSet<string> seenLines = new HashSet<string>();

            foreach (string line in inputLines)
            {

                if (string.IsNullOrWhiteSpace(line))
                {
                    // Empty line: assume continuation and wait for next part
                    continue;
                }
                else
                {

                    if (IgnoredPatterns.Any(line.Contains))
                        continue;

                    if (line.Contains("consuming area.") && !line.Contains("_A(n) ")) // weird bug where humans consume areas?)
                    {
                        continue;
                    }

                    string temp = line;

                    // UI notification for medical emergency, for instance
                    if (temp.Contains("Critical alert:"))
                    {
                        temp = temp.Replace("Critical alert:", "Critical alert (UI notification):");
                    }

                    // Logs that contain a percentage component, e.g. "(4%)"
                    temp = PercentageRegex.Replace(temp, "");
                    // Logs that contain a color component
                    temp = ColorRegex.Replace(temp, "");


                    // Continuation of previous non-empty line...
                    if (!temp.Contains("_FullInfo_"))
                    {
                        // Guard against there being no previous
                        // line to continue — e.g. if the very first log line in the
                        // file is itself a malformed continuation fragment
                        if (tempLines.Count == 0)
                        {
                            Log.Warning($"[IGN_P][FormatLines] Continuation line found with no preceding entry to attach to, keeping as-is: {temp}");
                        }
                        else
                        {
                           string lastLine = tempLines[tempLines.Count - 1];
                            tempLines.RemoveAt(tempLines.Count - 1);
                            temp = lastLine + " " + temp;

                        }
                    }

                    // Skip duplicate lines (e.g. sometimes events are logged more than once)
                    if (!seenLines.Add(temp))
                        continue;

                    tempLines.Add(temp);

                }
            }

            return tempLines;

        }

        /// <summary>
        /// Parses each formatted line into a LogEvent. Lines that fail to match the
        /// expected pattern (LogEvent.ParseLogLine returns null) are logged and
        /// skipped rather than propagated, so downstream consumers (clustering, NCD
        /// distance matrix, etc.) never have to deal with null entries.
        /// </summary>
        public List<LogEvent> BuildEvents(List<string> formattedLines)
        {
            List<LogEvent> events = new List<LogEvent>();

            // Try parsing each event log line as a LogEvent class instance;
            // Keep a short version of the event log
            foreach (string line in formattedLines)
            {
                try
                {
                    LogEvent currentLogEvent = LogEvent.ParseLogLine(line);

                    // BUGFIX: ParseLogLine returns null on a non-matching line rather
                    // than throwing. Previously this null was added to `events` before
                    // the NullReferenceException on ToString() was caught below,
                    // leaving corrupt null entries in the returned list.
                    if (currentLogEvent == null)
                    {
                        Log.Warning($"[IGN_P][BuildEvents] Line did not match expected LogEvent format, skipping: {line}");
                        continue;
                    }

                    events.Add(currentLogEvent);
                }
                catch (Exception ex)
                {
                    Log.Warning(line);
                    Log.Warning(ex.ToString());
                }
            }

            return events;
        }


        public async Task<List<LogEvent>> LoadUniqueLogsByStringAsync(List<LogEvent> logEvents)
        {
            return await Task.Run(() => LoadUniqueLogsByStringPrivate(logEvents));
        }

        private List<LogEvent> LoadUniqueLogsByStringPrivate(List<LogEvent> logEvents)
        {
            Dictionary<string, (int Count, bool HasVisible)> countsAndVisibility = new Dictionary<string, (int Count, bool HasVisible)>();
            Dictionary<string, LogEvent> uniqueEvents = new Dictionary<string, LogEvent>();

            foreach (LogEvent logEvent in logEvents)
            {
                if (logEvent == null || string.IsNullOrWhiteSpace(logEvent.Description))
                    continue;

                string key = logEvent.Description;

                bool isVisible = logEvent.IsVisible;

                if (countsAndVisibility.TryGetValue(key, out var current))
                {
                    countsAndVisibility[key] =
                    (
                        current.Count + 1,
                        current.HasVisible || isVisible
                    );
                }
                else
                {
                    countsAndVisibility[key] = (1, isVisible);
                    uniqueEvents[key] = logEvent; // keep first occurrence
                }
            }

            foreach (KeyValuePair<string, (int Count, bool HasVisible)> kvp in countsAndVisibility)
            {
                LogEvent logEvent = uniqueEvents[kvp.Key];
                logEvent.Count = kvp.Value.Count;
                logEvent.IsVisible = kvp.Value.HasVisible; // aggregated visibility
            }

            return uniqueEvents.Values.ToList();
        }


        public async Task<List<LogEvent>> LoadUniqueLogsByThresholdAsync(List<LogEvent> logEvents, float NCDThreshold = 0.5f)
        {
            return await Task.Run(() => LoadUniqueLogsByThresholdPrivate(logEvents, NCDThreshold));
        }

        public async Task<List<LogEvent>> LoadUniqueLogsByThresholdPrivate(List<LogEvent> logEvents, float NCDThreshold)
        {

            List<LogEvent> uniqueLogs = new List<LogEvent>();

            (int[,] binaryMatrix, double[,] distMatrix) = await Task.Run(() => CompressionUtils.ComputeNCDDistanceMatrixThresholdAsync(logEvents, NCDThreshold));


            for (int i = 0; i < logEvents.Count; i++)
            {
                string logText = logEvents[i].Description;
                bool foundGroup = false;

                for (int j = 0; j < uniqueLogs.Count; j++)
                {
                    // Equivalent to: distances[i, j] == 0 in Python
                    if (binaryMatrix[i, j] == 0)
                    {
                        foundGroup = true;
                        break;
                    }
                }

                if (!foundGroup)
                {
                    uniqueLogs.Add(logEvents[i]);
                }
            }

            return uniqueLogs;
        }

    }

}
