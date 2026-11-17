#if UNITY_EDITOR
using UnityEditor;
#endif

using RimWorld;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Verse;
using StoryRecognition.Events;
using StoryRecognition.Sifting;

namespace StoryRecognition.Generation
{
    /// <summary>Which pipeline step <see cref="PythonBridge.StartPythonAsync"/> runs.</summary>
    public enum PythonMode
    {
        Preprocess,
        FullDemo,
        PreprocessAndSelect,
        GenerateFromLogs,
        GenerateFromNarrative,
        ReferenceSifting,
    }

    /// <summary>
    /// Entry point from the game into the Python module: runs one pipeline step per
    /// call (preprocess, select, generate, reference sifting) and writes its results
    /// to the session folder. Also owns the long-running demo process and makes sure
    /// it's terminated on shutdown so it doesn't leave orphaned temp files.
    /// </summary>
    /// <remarks>
    /// The sipport.exe commands themselves live in <see cref="SipportCli"/>; result
    /// files are written by <see cref="SiftingOutputWriter"/>.
    /// </remarks>
    public class PythonBridge
    {
        // Build a cast block (who's who in the final log pool) after selection and pass it
        // to story generation. Increases memory usage and execution time, but allows for
        // more accurate character representation in generated stories.
        private static readonly bool UseCastBlock = true;

        // After selection, also write the final log pool as full logs (sifted_full_logs.txt),
        // the input for the reference sifting / sifting channels steps.
        private static readonly bool UseReferenceSifting = true;

        // Long-running demo process (dendrogram explorer), stopped on quit
        private Process pythonProcess;

        GameInfoPreprocessingAsync preprocessor;


        public PythonBridge()
        {
            preprocessor = new GameInfoPreprocessingAsync();

            // Ensure we correctly clean everything, editor or build
#if UNITY_EDITOR
        EditorApplication.quitting += StopAllPythonProcesses;
#endif
            Application.quitting += StopAllPythonProcesses;
        }

        ~PythonBridge()
        {
            StopAllPythonProcesses();
        }

        /// <summary>
        /// Coroutine wrapper so the async Python-launch flow can be started from
        /// Unity's coroutine system. Polls Task.IsCompleted once per frame.
        /// </summary>
        public IEnumerator StartPythonCoroutine(
            string baseFilePath,
            PythonMode pythonMode = PythonMode.FullDemo,
            GenerationMode? generationMode = null,
            string referenceFilePath = null,
            int? targetReferenceCount = null)
        {
            Task task = StartPythonAsync(baseFilePath, pythonMode, generationMode, referenceFilePath, targetReferenceCount);

            while (!task.IsCompleted)
                yield return null;

            if (task.Exception != null)
                Log.Warning(task.Exception.ToString());
        }

        /// <summary>
        /// Runs one pipeline step. <paramref name="baseFilePath"/> is the raw event log for
        /// the modes that preprocess it (FullDemo, Preprocess, PreprocessAndSelect), the
        /// final log pool for GenerateFromLogs, and the formatted log for ReferenceSifting.
        /// </summary>
        public async Task StartPythonAsync(
            string baseFilePath,
            PythonMode pythonMode = PythonMode.FullDemo,
            GenerationMode? generationMode = null,
            string referenceFilePath = null,
            int? targetReferenceCount = null)
        {
            float startingTime = Time.time;

            try
            {
                switch (pythonMode)
                {
                    case PythonMode.FullDemo:
                        await RunFullDemoAsync(baseFilePath);
                        break;
                    case PythonMode.Preprocess:
                        await RunPreprocessAsync(baseFilePath);
                        break;
                    case PythonMode.PreprocessAndSelect:
                        await RunPreprocessAndSelectAsync(baseFilePath);
                        break;
                    case PythonMode.GenerateFromLogs:
                    case PythonMode.GenerateFromNarrative:
                        await RunGenerationAsync(baseFilePath, pythonMode, generationMode);
                        break;
                    case PythonMode.ReferenceSifting:
                        // Without an explicit count, size the channel from sifting_parameters.txt
                        int referencePairs = targetReferenceCount ??
                            SiftingParameters.GetChannelSizes(await SiftingParameters.ReadAsync(ModPaths.SiftingParametersFilePath)).referencePairs;
                        await RunReferenceSiftingAsync(baseFilePath, referenceFilePath, referencePairs);
                        break;
                }
            }
            catch (Exception ex)
            {
                Log.Warning($"[IGN_P] Python calling failed: {ex}");
            }

            Log.Warning($"[IGN_P] Took {Time.time - startingTime}");
        }

        private async Task RunFullDemoAsync(string rawLogFilePath)
        {
            // Get structured logs from raw log data
            await preprocessor.GetLogEventsAsync(rawLogFilePath);

            StartDemoProcess(ModPaths.FormattedEventLogsFilePath, ModPaths.CharactersBiosFilePath);
        }

        private async Task RunPreprocessAsync(string rawLogFilePath)
        {
            // Get structured logs from raw log data
            await preprocessor.GetLogEventsAsync(rawLogFilePath);

            string preprocessJson = await SipportCli.PreprocessAsync(ModPaths.FormattedEventLogsFilePath);

            if (preprocessJson == null)
            {
                Log.Error("[IGN_P] [Python] preprocess failed -- see [Python ERROR] logs above.");
                return;
            }

            List<string> uniqueLogs = PreprocessJsonParser.ExtractUniqueLogs(preprocessJson);
            Dictionary<string, int> counts = PreprocessJsonParser.ExtractCounts(preprocessJson);
            Dictionary<string, string> visibility = PreprocessJsonParser.ExtractVisibility(preprocessJson);

            Log.Message($"[IGN_P] [Python] {uniqueLogs.Count} unique logs");

            await SiftingOutputWriter.WriteUniqueLogsToFiles(uniqueLogs, uniqueLogs, counts, visibility);

            Log.Message($"[IGN_P] [Python] Wrote unique logs to files.");
        }

        /// <summary>A sifting channel's selected logs, plus what's needed to write them out.</summary>
        private class ChannelResult
        {
            public List<string> ShortLogs = new List<string>();
            public List<string> FullLogs = new List<string>();          // parallel to ShortLogs (anomaly channel)
            public List<(string Event, string Reference)> Pairs =
                new List<(string, string)>();                           // full logs, lowest NCD first (reference channel)
            public Dictionary<string, int> Counts = new Dictionary<string, int>();
            public Dictionary<string, string> Visibility = new Dictionary<string, string>();
            public Dictionary<string, string> ShortToFull = new Dictionary<string, string>();
        }

        /// <summary>
        /// Anomaly channel (AC): formats the raw log, selects the most anomalous logs and
        /// writes them to the sifted log files. Returns the selection, or null if the
        /// Python step failed.
        /// </summary>
        /// <param name="requestCount">
        /// Pipeline only: ask for at least this many logs (overriding control/target_count
        /// from sifting_parameters.txt). The pipeline then picks from them itself, so the
        /// cast block and sifted_full_logs.txt are left to it.
        /// </param>
        private async Task<ChannelResult> RunPreprocessAndSelectAsync(string rawLogFilePath, int? requestCount = null)
        {
            // Get structured logs from raw log data
            await preprocessor.GetLogEventsAsync(rawLogFilePath);

            // Load the current sifting parameters from the file, so we can pass them to the Python process.
            Dictionary<string, string> siftingParameters =
                await SiftingParameters.ReadAsync(ModPaths.SiftingParametersFilePath);

            string control = siftingParameters["control"];                 // "fixed_depth" | "target_count"
            int targetCount = int.Parse(siftingParameters["target_count"], CultureInfo.InvariantCulture);

            if (requestCount.HasValue)
            {
                control = "target_count";
                targetCount = requestCount.Value;
            }

            string selectJson = await SipportCli.PreprocessAndSelectAsync(
                                    ModPaths.FormattedEventLogsFilePath,
                                    // Invariant culture: the file always uses '.' decimals, whatever the system language
                                    ncdThreshold: double.Parse(siftingParameters["ncdThreshold"], CultureInfo.InvariantCulture),
                                    targetCount: targetCount,
                                    control: control,
                                    strategy: siftingParameters["strategy"], // "random" | "least_frequent"
                                    depth: int.Parse(siftingParameters["depth"], CultureInfo.InvariantCulture),
                                    seed: int.Parse(siftingParameters["seed"], CultureInfo.InvariantCulture));

            if (selectJson == null)
            {
                Log.Error("[IGN_P] [Python] select failed -- see [Python ERROR] logs above.");
                return null;
            }

            List<string> uniqueLogs = PreprocessJsonParser.ExtractUniqueLogs(selectJson);
            List<string> uniqueLogsAfterFiltering = PreprocessJsonParser.ExtractUniqueLogsAfterFiltering(selectJson);

            var result = new ChannelResult
            {
                ShortLogs = PreprocessJsonParser.ExtractFinalLogPoolShort(selectJson),
                FullLogs = PreprocessJsonParser.ExtractFinalLogPoolFull(selectJson),
                Counts = PreprocessJsonParser.ExtractCounts(selectJson),
                Visibility = PreprocessJsonParser.ExtractVisibility(selectJson),
                ShortToFull = PreprocessJsonParser.ExtractShortToFullLogDict(selectJson),
            };

            if (UseCastBlock && !requestCount.HasValue)
            {
                // Create cast list for final log pool, if available
                string castBlock = CastBuilder.BuildCastBlock(result.FullLogs);
                await SiftingOutputWriter.WriteCastBlockToFile(castBlock);
                Log.Warning($"[IGN_P] [Python] Cast block built: {castBlock}");
            }

            string selectionError = PreprocessJsonParser.ExtractError(selectJson);

            if (selectionError != null)
            {
                Log.Warning($"[IGN_P] [Python] Selection returned no pool: {selectionError}");
            }

            Log.Message($"[IGN_P] [Python] {uniqueLogs.Count} unique logs, {uniqueLogsAfterFiltering.Count} after filtering, " +
                        $"{result.ShortLogs.Count} in final pool.");

            await SiftingOutputWriter.WriteUniqueLogsToFiles(uniqueLogs, uniqueLogsAfterFiltering, result.Counts, result.Visibility);

            // Write the final (chronologically-ordered) log pool -- description only, one per line
            await SiftingOutputWriter.WriteFinalLogsToFiles(result.ShortLogs, result.Counts, result.Visibility);

            if (UseReferenceSifting && !requestCount.HasValue)
            {
                await SiftingOutputWriter.WriteFinalFullLogsToFiles(result.FullLogs, result.ShortToFull, result.Counts, result.Visibility, ModPaths.SiftedFullLogsFilePath);
            }

            Log.Message($"[IGN_P] [Python] Wrote unique and final logs to files.");
            return result;
        }

        /// <summary>Generates a narrative or dialogue. Returns false if generation failed.</summary>
        private async Task<bool> RunGenerationAsync(string finalLogPoolPath, PythonMode pythonMode, GenerationMode? generationMode)
        {
            if (generationMode == null)
            {
                Log.Error("[IGN_P] [Python] Generation mode not specified.");
                return false;
            }

            string generateJson = null;
            string castBlockPath = UseCastBlock ? ModPaths.GeneratedCastBlockFilePath : null;

            if (pythonMode == PythonMode.GenerateFromLogs)
            {
                generateJson = await SipportCli.GenerateFromLogsAsync(finalLogPoolPath, generationMode.Value, castBlockPath: castBlockPath);
            }
            else if (pythonMode == PythonMode.GenerateFromNarrative)
            {
                generateJson = await SipportCli.GenerateFromNarrativeAsync(ModPaths.GeneratedNarrativeFilePath, generationMode.Value, castBlockPath: castBlockPath);
            }

            if (generateJson == null)
            {
                Log.Error("[IGN_P] [Python] generation failed -- see [Python ERROR] logs above.");
                return false;
            }

            string story = PreprocessJsonParser.ExtractStory(generateJson);
            string error = PreprocessJsonParser.ExtractError(generateJson);

            if (error != null)
            {
                Log.Warning($"[IGN_P] [Python] Story generation failed: {error}");
            }
            else
            {
                Log.Message($"[IGN_P] Generated story ({story.Length} chars).");
            }

            if (generationMode == GenerationMode.Dialogue)
            {
                await GeneralUtils.AppendJsonArrayAsync(ModPaths.GeneratedDialogueFilePath, story);
            }
            else
            {
                await GeneralUtils.WriteToFileAsync(ModPaths.GeneratedNarrativeFilePath, story);
            }

            Log.Message($"[IGN_P] [Python] Wrote narrative content.");
            return error == null;
        }

        /// <summary>
        /// Reference channel (RC): picks the event/reference log pairs with the lowest NCD and
        /// writes them to the reference sifting files. Returns the selected pairs (lowest NCD
        /// first), or null if the Python step failed.
        /// </summary>
        private async Task<ChannelResult> RunReferenceSiftingAsync(string formattedLogFilePath, string referenceFilePath, int targetReferenceCount)
        {
            if (referenceFilePath == null)
            {
                Log.Error("[IGN_P] [Python] Reference file path not specified.");
                return null;
            }

            if (targetReferenceCount < 0)
            {
                Log.Error("[IGN_P] [Python] Target reference count cannot be < 0.");
                return null;
            }

            string referenceJson = await SipportCli.ReferenceSiftingAsync(formattedLogFilePath, referenceFilePath: referenceFilePath, targetReferenceCount: targetReferenceCount);

            if (referenceJson == null)
            {
                Log.Error("[IGN_P] [Python] reference sifting failed -- see [Python ERROR] logs above.");
                return null;
            }

            List<Dictionary<string, object>> selectedPairs = PreprocessJsonParser.ExtractSelectedPairs(referenceJson);

            var result = new ChannelResult
            {
                ShortToFull = PreprocessJsonParser.ExtractShortToFullLogDict(referenceJson),
                Visibility = PreprocessJsonParser.ExtractVisibility(referenceJson),
                Counts = PreprocessJsonParser.ExtractCounts(referenceJson),
            };

            foreach (var pair in selectedPairs)
            {
                result.Pairs.Add((
                    pair.TryGetValue("event_log_full", out object eventLog) ? eventLog?.ToString() ?? "" : "",
                    pair.TryGetValue("r_log_full", out object referenceLog) ? referenceLog?.ToString() ?? "" : ""));
            }

            // Debugging file
            await GeneralUtils.WriteDictsToFileAsync(ModPaths.ReferenceSiftingDebugFilePath, selectedPairs);

            // Non-debugging file
            // event_log_full + dialogue_log_full
            List<string> fullLogs = PreprocessJsonParser.GetFullLogsFromSelectedPairs(selectedPairs);
            await SiftingOutputWriter.WriteFinalFullLogsToFiles(fullLogs, result.ShortToFull, result.Counts, result.Visibility, ModPaths.ReferenceSiftingFullLogsFilePath);

            return result;
        }

        // ---------------------------------------------------------------------
        // Story pipeline: both sifting channels -> merge -> narrative -> dialogue
        // ---------------------------------------------------------------------

        private bool pipelineRunning;

        /// <summary>
        /// Coroutine wrapper for <see cref="RunStoryPipelineAsync"/>. Ignores the request
        /// if a pipeline run is already in progress.
        /// </summary>
        public IEnumerator StartStoryPipelineCoroutine()
        {
            if (pipelineRunning)
            {
                Messages.Message("[IGN_P] Story pipeline is already running.", MessageTypeDefOf.RejectInput, historical: false);
                yield break;
            }

            pipelineRunning = true;
            Task task = RunStoryPipelineAsync();

            while (!task.IsCompleted)
                yield return null;

            pipelineRunning = false;

            if (task.Exception != null)
                Log.Warning(task.Exception.ToString());
        }

        /// <summary>
        /// The whole story pipeline in one go, equivalent to pressing F9, X, B, N and M in
        /// order. Both channels are asked for more logs than needed, then the final pool is
        /// composed here so that, after removing duplicates, it holds exactly
        /// total_log_count logs (reference_share of them from the reference channel).
        /// Stops at the first step that fails.
        /// </summary>
        public async Task RunStoryPipelineAsync()
        {
            Stopwatch totalTimer = Stopwatch.StartNew();
            Stopwatch stepTimer = Stopwatch.StartNew();

            // Logs how long the step that just finished took, and starts timing the next one
            void StepDone(string step)
            {
                Log.Message($"[IGN_P] [Pipeline] {step} took {stepTimer.Elapsed.TotalSeconds:F2}s");
                stepTimer.Restart();
            }

            try
            {
                Dictionary<string, string> parameters = await SiftingParameters.ReadAsync(ModPaths.SiftingParametersFilePath);
                (int total, int referenceQuota) = SiftingParameters.GetPipelineTargets(parameters);

                if (total == 0)
                {
                    FailPipeline("sifting (total_log_count is 0)");
                    return;
                }

                // Over-request: the anomaly channel may have to fill every slot (if the reference
                // channel overlaps it or comes up short), and reference pairs often share an event
                // or a reference line, so a pair can add fewer than two new logs.
                int anomalyRequest = total;
                int referencePairRequest = referenceQuota > 0 ? referenceQuota * 2 + 2 : 0;

                Log.Message($"[IGN_P] [Pipeline] Target: {total} logs, {referenceQuota} from the reference channel. " +
                            $"Requesting {anomalyRequest} anomaly logs and {referencePairRequest} reference pairs.");

                // 1. Anomaly channel (also formats the raw event log, which the reference channel reads)
                Log.Message("[IGN_P] [Pipeline] 1/5 Anomaly channel...");
                ChannelResult anomaly = await RunPreprocessAndSelectAsync(ModPaths.LogFilePath, requestCount: anomalyRequest);
                if (anomaly == null)
                {
                    FailPipeline("anomaly channel");
                    return;
                }

                // 2. Reference channel
                StepDone("1/5 Anomaly channel");

                Log.Message("[IGN_P] [Pipeline] 2/5 Reference channel...");
                ChannelResult reference = new ChannelResult();

                if (referencePairRequest > 0 && HasLines(ModPaths.DialogueLogsFilePath))
                {
                    reference = await RunReferenceSiftingAsync(ModPaths.FormattedEventLogsFilePath, ModPaths.DialogueLogsFilePath, referencePairRequest);
                    if (reference == null)
                    {
                        FailPipeline("reference channel");
                        return;
                    }
                }
                else if (referencePairRequest > 0)
                {
                    Log.Warning("[IGN_P] [Pipeline] No dialogue logs yet, the anomaly channel will fill the whole pool.");
                }

                StepDone("2/5 Reference channel");

                // Keep everything both channels returned, for inspection
                await WriteCandidatesAsync(ModPaths.AnomalyCandidatesFilePath,
                    $"# Anomaly channel: requested {anomalyRequest} logs, returned {anomaly.FullLogs.Count} (most anomalous first)",
                    RankByAnomaly(anomaly), anomaly);
                await WriteCandidatesAsync(ModPaths.ReferenceCandidatesFilePath,
                    $"# Reference channel: requested {referencePairRequest} pairs, returned {reference.Pairs.Count} (lowest NCD first, event log then reference log)",
                    reference.Pairs.SelectMany(p => new[] { p.Event, p.Reference }).ToList(), reference);

                // Pick exactly `total` distinct logs from both channels
                (List<string> referenceLogs, List<string> anomalyLogs) =
                    ComposeFinalPool(reference.Pairs, RankByAnomaly(anomaly), total, referenceQuota);

                int composedCount = referenceLogs.Count + anomalyLogs.Count;
                Log.Message($"[IGN_P] [Pipeline] Final pool: {referenceLogs.Count} reference + {anomalyLogs.Count} anomaly = {composedCount} logs.");

                if (composedCount == 0)
                {
                    FailPipeline("sifting (both channels came back empty)");
                    return;
                }

                if (composedCount < total)
                {
                    Log.Warning($"[IGN_P] [Pipeline] Only {composedCount} distinct logs available, fewer than total_log_count ({total}).");
                }

                await SiftingOutputWriter.WriteFinalFullLogsToFiles(referenceLogs, reference.ShortToFull, reference.Counts, reference.Visibility, ModPaths.ReferenceSiftingFullLogsFilePath);
                await SiftingOutputWriter.WriteFinalFullLogsToFiles(anomalyLogs, anomaly.ShortToFull, anomaly.Counts, anomaly.Visibility, ModPaths.SiftedFullLogsFilePath);

                // The cast block covers the characters of the whole final pool
                if (UseCastBlock)
                {
                    string castBlock = CastBuilder.BuildCastBlock(referenceLogs.Concat(anomalyLogs).ToList());
                    await SiftingOutputWriter.WriteCastBlockToFile(castBlock);
                    Log.Warning($"[IGN_P] [Pipeline] Cast block built: {castBlock}");
                }

                StepDone("Composing the final pool");

                // 3. Merge both channels: sort by time, keep descriptions
                Log.Message("[IGN_P] [Pipeline] 3/5 Merging sifting channels...");
                await Task.Run(() => SiftingChannelsUtils.SiftLogs(
                    ModPaths.ReferenceSiftingFullLogsFilePath,
                    ModPaths.SiftedFullLogsFilePath,
                    ModPaths.SiftingChannelsShortLogsFilePath,
                    SiftingChannelsUtils.SortOrder.OldestFirst));

                int mergedCount = File.ReadAllLines(ModPaths.SiftingChannelsShortLogsFilePath).Count(l => !string.IsNullOrWhiteSpace(l));
                if (mergedCount != composedCount)
                {
                    Log.Warning($"[IGN_P] [Pipeline] Merge produced {mergedCount} logs, expected {composedCount}.");
                }

                StepDone("3/5 Merge");

                // 4. Narrative from the merged logs
                Log.Message("[IGN_P] [Pipeline] 4/5 Generating narrative...");
                if (!await RunGenerationAsync(ModPaths.SiftingChannelsShortLogsFilePath, PythonMode.GenerateFromLogs, GenerationMode.Narrative))
                {
                    FailPipeline("narrative generation");
                    return;
                }

                StepDone("4/5 Narrative generation");

                // 5. Dialogue from the narrative
                Log.Message("[IGN_P] [Pipeline] 5/5 Generating dialogue...");
                if (!await RunGenerationAsync(ModPaths.GeneratedNarrativeFilePath, PythonMode.GenerateFromNarrative, GenerationMode.Dialogue))
                {
                    FailPipeline("dialogue generation");
                    return;
                }

                StepDone("5/5 Dialogue generation");

                Messages.Message("[IGN_P] Story pipeline finished.", MessageTypeDefOf.PositiveEvent, historical: false);
            }
            catch (Exception ex)
            {
                Log.Warning($"[IGN_P] [Pipeline] Failed: {ex}");
                Messages.Message("[IGN_P] Story pipeline failed, see the log.", MessageTypeDefOf.NegativeEvent, historical: false);
            }
            finally
            {
                Log.Warning($"[IGN_P] [Pipeline] Total time: {totalTimer.Elapsed.TotalSeconds:F2}s");
            }
        }

        /// <summary>
        /// Writes a channel's candidate logs (with counts and visibility, in the given order)
        /// under a one-line header.
        /// </summary>
        private static async Task WriteCandidatesAsync(string path, string header, List<string> fullLogs, ChannelResult channel)
        {
            var lines = new List<string> { header };

            foreach (string fullLog in fullLogs)
            {
                string shortLog = channel.ShortToFull.FirstOrDefault(kvp => kvp.Value == fullLog).Key;
                int count = shortLog != null && channel.Counts.TryGetValue(shortLog, out int c) ? c : 0;
                string visibility = shortLog != null && channel.Visibility.TryGetValue(shortLog, out string v) ? v : "UNKNOWN";
                lines.Add($"{fullLog}[x{count}][{visibility}]");
            }

            await GeneralUtils.WriteAllLinesToFileAsync(path, lines);
        }

        /// <summary>The anomaly channel's full logs, least frequent (most anomalous) first.</summary>
        private static List<string> RankByAnomaly(ChannelResult anomaly)
        {
            int Frequency(int i) => anomaly.Counts.TryGetValue(anomaly.ShortLogs[i], out int c) ? c : 0;

            return Enumerable.Range(0, anomaly.FullLogs.Count)
                .OrderBy(Frequency)
                .ThenBy(i => i)     // among equally frequent logs, keep the earliest
                .Select(i => anomaly.FullLogs[i])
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
        private static (List<string> referenceLogs, List<string> anomalyLogs) ComposeFinalPool(
            List<(string Event, string Reference)> referencePairs,
            List<string> rankedAnomalyLogs,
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

        private static void FailPipeline(string step)
        {
            Log.Error($"[IGN_P] [Pipeline] Stopped: {step} failed.");
            Messages.Message($"[IGN_P] Story pipeline stopped: {step} failed.", MessageTypeDefOf.NegativeEvent, historical: false);
        }

        private static bool HasLines(string path) =>
            File.Exists(path) && File.ReadLines(path).Any(l => !string.IsNullOrWhiteSpace(l));

        /// <summary>
        /// Starts the demo executable (dendrogram explorer) with the full log and
        /// character bios. Unlike the <see cref="SipportCli"/> commands it keeps running,
        /// so the process is kept here and stopped in <see cref="StopAllPythonProcesses"/>.
        /// </summary>
        private void StartDemoProcess(string logFilePath, string charactersBiosPath)
        {
            string arguments = $"demo --full-log \"{logFilePath}\" --bios-log \"{charactersBiosPath}\"";

            pythonProcess = new Process { StartInfo = SipportCli.CreateStartInfo(arguments) };

            pythonProcess.OutputDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                    Log.Warning("[IGN_P] [Python] " + args.Data);
            };

            pythonProcess.ErrorDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                    Log.Warning("[IGN_P] [Python ERROR] " + args.Data);
            };

            pythonProcess.Start();
            pythonProcess.BeginOutputReadLine();  // starts async reading, fires OutputDataReceived
            pythonProcess.BeginErrorReadLine();
        }

        /// <summary>
        /// Stops the demo process: waits briefly for graceful exit, and force-kills it
        /// if it doesn't respond in time. It's critical this runs on shutdown/quit — an
        /// unterminated process leaves behind temp files that accumulate on disk.
        /// </summary>
        public void StopAllPythonProcesses()
        {
            if (pythonProcess != null)
            {
                try
                {
                    UnityEngine.Debug.Log("[IGN_P] Stopping Python process...");

                    if (!pythonProcess.HasExited)
                    {
                        pythonProcess.StandardInput.Close();
                        pythonProcess.WaitForExit(5000);
                        if (!pythonProcess.HasExited)
                        {
                            pythonProcess.Kill();
                            UnityEngine.Debug.LogWarning("[IGN_P] Python process forcefully terminated.");
                        }
                    }

                    pythonProcess.Close();
                    pythonProcess.Dispose();
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogError("[IGN_P] Error stopping Python process: " + e.Message);
                }
                finally
                {
                    pythonProcess = null;
                }
            }
        }
    }
}
