#if UNITY_EDITOR
using UnityEditor;
#endif

using RimWorld;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Verse;
using StoryRecognition.Events;
using StoryRecognition.Sifting;
using static StoryRecognition.GeneralUtils;


namespace StoryRecognition.Generation
{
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
            string generationMode = null,
            string referenceFilePath = null,
            int targetReferenceCount = 0)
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
            string generationMode = null,
            string referenceFilePath = null,
            int targetReferenceCount = 0)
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
                        await RunReferenceSiftingAsync(baseFilePath, referenceFilePath, targetReferenceCount);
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

        /// <summary>
        /// Anomaly channel (AC): formats the raw log, selects the most anomalous logs and
        /// writes them to the sifted log files. Returns the final pool as full logs, or null
        /// if the Python step failed.
        /// </summary>
        /// <param name="exactCount">
        /// Pipeline only: ask for this many logs and trim the result down to exactly this
        /// many, dropping the most frequent (least anomalous) ones first. The cast block is
        /// then left to the pipeline, which builds it from both channels.
        /// </param>
        private async Task<List<string>> RunPreprocessAndSelectAsync(string rawLogFilePath, int? exactCount = null)
        {
            // Get structured logs from raw log data
            await preprocessor.GetLogEventsAsync(rawLogFilePath);

            // Load the current sifting parameters from the file, so we can pass them to the Python process.
            Dictionary<string, string> siftingParameters =
                await SiftingParameters.ReadAsync(ModPaths.SiftingParametersFilePath);

            string control = siftingParameters["control"];                 // "fixed_depth" | "target_count"
            int targetCount = int.Parse(siftingParameters["target_count"]);

            if (exactCount.HasValue)
            {
                control = "target_count";
                targetCount = exactCount.Value;
            }

            string preprocessJson = await SipportCli.PreprocessAndSelectAsync(
                                    ModPaths.FormattedEventLogsFilePath,
                                    ncdThreshold: float.Parse(siftingParameters["ncdThreshold"]),
                                    targetCount: targetCount,
                                    control: control,
                                    strategy: siftingParameters["strategy"], // "random" | "least_frequent"
                                    depth: int.Parse(siftingParameters["depth"]),
                                    seed: int.Parse(siftingParameters["seed"]));

            if (preprocessJson == null)
            {
                Log.Error("[IGN_P] [Python] preprocess failed -- see [Python ERROR] logs above.");
                return null;
            }

            List<string> uniqueLogs = PreprocessJsonParser.ExtractUniqueLogs(preprocessJson);
            Dictionary<string, int> counts = PreprocessJsonParser.ExtractCounts(preprocessJson);
            List<string> uniqueLogsAfterFiltering = PreprocessJsonParser.ExtractUniqueLogsAfterFiltering(preprocessJson);
            List<string> finalLogPoolShort = PreprocessJsonParser.ExtractFinalLogPoolShort(preprocessJson);
            Dictionary<string, string> visibility = PreprocessJsonParser.ExtractVisibility(preprocessJson);
            List<string> finalLogPoolFull = PreprocessJsonParser.ExtractFinalLogPoolFull(preprocessJson);

            if (exactCount.HasValue && finalLogPoolShort.Count > exactCount.Value)
            {
                int selectedCount = finalLogPoolShort.Count;
                TrimToMostAnomalous(finalLogPoolShort, finalLogPoolFull, counts, exactCount.Value);
                Log.Message($"[IGN_P] [Pipeline] Anomaly channel returned {selectedCount} logs, trimmed to {finalLogPoolShort.Count}.");
            }

            if (UseCastBlock && !exactCount.HasValue)
            {
                // Create cast list for final log pool, if available
                string castBlock = CastBuilder.BuildCastBlock(finalLogPoolFull);
                await SiftingOutputWriter.WriteCastBlockToFile(castBlock);
                Log.Warning($"[IGN_P] [Python] Cast block built: {castBlock}");
            }

            string selectionError = PreprocessJsonParser.ExtractError(preprocessJson);

            if (selectionError != null)
            {
                Log.Warning($"[IGN_P] [Python] Selection returned no pool: {selectionError}");
            }

            Log.Message($"[IGN_P] [Python] {uniqueLogs.Count} unique logs, {uniqueLogsAfterFiltering.Count} after filtering, " +
                        $"{finalLogPoolShort.Count} in final pool.");

            await SiftingOutputWriter.WriteUniqueLogsToFiles(uniqueLogs, uniqueLogsAfterFiltering, counts, visibility);

            // Write the final (chronologically-ordered) log pool -- description only, one per line
            await SiftingOutputWriter.WriteFinalLogsToFiles(finalLogPoolShort, counts, visibility);

            // The pipeline always needs the full logs: they're the anomaly channel's input to the merge
            if (UseReferenceSifting || exactCount.HasValue)
            {
                Dictionary<string, string> shortLogToFullLogDict = PreprocessJsonParser.ExtractShortToFullLogDict(preprocessJson);
                await SiftingOutputWriter.WriteFinalFullLogsToFiles(finalLogPoolFull, shortLogToFullLogDict, counts, visibility, ModPaths.SiftedFullLogsFilePath);
            }

            Log.Message($"[IGN_P] [Python] Wrote unique and final logs to files.");
            return finalLogPoolFull;
        }

        /// <summary>
        /// Trims the (parallel, chronologically ordered) short/full pools down to
        /// <paramref name="count"/> logs by dropping the most frequent ones first, keeping
        /// the remaining logs in their original order.
        /// </summary>
        private static void TrimToMostAnomalous(List<string> shortPool, List<string> fullPool, Dictionary<string, int> counts, int count)
        {
            int Frequency(int i) => counts.TryGetValue(shortPool[i], out int c) ? c : 0;

            HashSet<int> dropped = new HashSet<int>(
                Enumerable.Range(0, shortPool.Count)
                    .OrderByDescending(Frequency)
                    .ThenByDescending(i => i)     // among equally frequent logs, drop the latest
                    .Take(shortPool.Count - count));

            for (int i = shortPool.Count - 1; i >= 0; i--)
            {
                if (dropped.Contains(i))
                {
                    shortPool.RemoveAt(i);
                    fullPool.RemoveAt(i);
                }
            }
        }

        /// <summary>Generates a narrative or dialogue. Returns false if generation failed.</summary>
        private async Task<bool> RunGenerationAsync(string finalLogPoolPath, PythonMode pythonMode, string generationMode)
        {
            if (generationMode == null)
            {
                Log.Error("[IGN_P] [Python] Generation mode not specified.");
                return false;
            }

            string preprocessJson = null;
            string castBlockPath = UseCastBlock ? ModPaths.GeneratedCastBlockFilePath : null;

            if (pythonMode == PythonMode.GenerateFromLogs)
            {
                preprocessJson = await SipportCli.GenerateFromLogsAsync(finalLogPoolPath, generationMode, castBlockPath: castBlockPath);
            }
            else if (pythonMode == PythonMode.GenerateFromNarrative)
            {
                preprocessJson = await SipportCli.GenerateFromNarrativeAsync(ModPaths.GeneratedNarrativeFilePath, generationMode, castBlockPath: castBlockPath);
            }

            if (preprocessJson == null)
            {
                Log.Error("[IGN_P] [Python] preprocess failed -- see [Python ERROR] logs above.");
                return false;
            }

            string story = PreprocessJsonParser.ExtractStory(preprocessJson);
            string error = PreprocessJsonParser.ExtractError(preprocessJson);

            if (error != null)
            {
                Log.Warning($"[IGN_P] [Python] Story generation failed: {error}");
            }
            else
            {
                Log.Message($"[IGN_P] Generated story ({story.Length} chars).");
            }

            if (generationMode == "dialogue")
            {
                await GeneralUtils.AppendJsonArrayAsync(ModPaths.GeneratedDialogueFilePath, story);
            }
            else if (generationMode == "narrative")
            {
                await GeneralUtils.WriteToFileAsync(ModPaths.GeneratedNarrativeFilePath, story);
            }

            Log.Message($"[IGN_P] [Python] Wrote narrative content.");
            return error == null;
        }

        /// <summary>
        /// Reference channel (RC): picks the event/reference log pairs with the lowest NCD and
        /// writes them to the reference sifting files. Returns the selected full logs (event
        /// and reference log of each pair), or null if the Python step failed.
        /// </summary>
        private async Task<List<string>> RunReferenceSiftingAsync(string formattedLogFilePath, string referenceFilePath, int targetReferenceCount)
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

            string preprocessJson = await SipportCli.ReferenceSiftingAsync(formattedLogFilePath, referenceFilePath: referenceFilePath, targetReferenceCount: targetReferenceCount);

            if (preprocessJson == null)
            {
                Log.Error("[IGN_P] [Python] preprocess failed -- see [Python ERROR] logs above.");
                return null;
            }

            List<Dictionary<string, object>> selectedPairs = PreprocessJsonParser.ExtractSelectedPairs(preprocessJson);

            Dictionary<string, string> shortToFull = PreprocessJsonParser.ExtractReferenceShortToFullLogDict1(preprocessJson);
            Dictionary<string, string> visibility = PreprocessJsonParser.ExtractReferenceVisibility1(preprocessJson);
            Dictionary<string, int> counts = PreprocessJsonParser.ExtractReferenceCounts1(preprocessJson);

            // Debugging file
            await WriteDictsToFileAsync(ModPaths.ReferenceSiftingDebugFilePath, selectedPairs);

            // Non-debugging file
            // event_log_full + dialogue_log_full
            List<string> fullLogs = PreprocessJsonParser.GetFullLogsFromSelectedPairs(selectedPairs);
            await SiftingOutputWriter.WriteFinalFullLogsToFiles(fullLogs, shortToFull, counts, visibility, ModPaths.ReferenceSiftingFullLogsFilePath);

            return fullLogs;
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
        /// order, with the two sifting channels sized from sifting_parameters.txt
        /// (total_log_count and reference_share). Stops at the first step that fails.
        /// </summary>
        public async Task RunStoryPipelineAsync()
        {
            float startingTime = Time.time;

            try
            {
                Dictionary<string, string> parameters = await SiftingParameters.ReadAsync(ModPaths.SiftingParametersFilePath);
                (int anomalyCount, int referencePairs) = SiftingParameters.GetChannelSizes(parameters);

                Log.Message($"[IGN_P] [Pipeline] Anomaly channel: {anomalyCount} logs, reference channel: {referencePairs} pairs " +
                            $"(up to {referencePairs * 2} logs).");

                // 1. Anomaly channel (also formats the raw event log, which the reference channel reads)
                Log.Message("[IGN_P] [Pipeline] 1/5 Anomaly channel...");
                List<string> anomalyLogs = new List<string>();

                if (anomalyCount > 0)
                {
                    anomalyLogs = await RunPreprocessAndSelectAsync(ModPaths.LogFilePath, exactCount: anomalyCount);
                    if (anomalyLogs == null)
                    {
                        FailPipeline("anomaly channel");
                        return;
                    }
                }
                else
                {
                    await preprocessor.GetLogEventsAsync(ModPaths.LogFilePath);
                    await GeneralUtils.WriteAllLinesToFileAsync(ModPaths.SiftedFullLogsFilePath, new List<string>());
                }

                // 2. Reference channel
                Log.Message("[IGN_P] [Pipeline] 2/5 Reference channel...");
                List<string> referenceLogs = new List<string>();

                if (referencePairs > 0 && HasLines(ModPaths.DialogueLogsFilePath))
                {
                    referenceLogs = await RunReferenceSiftingAsync(ModPaths.FormattedEventLogsFilePath, ModPaths.DialogueLogsFilePath, referencePairs);
                    if (referenceLogs == null)
                    {
                        FailPipeline("reference channel");
                        return;
                    }
                }
                else
                {
                    if (referencePairs > 0)
                        Log.Warning("[IGN_P] [Pipeline] No dialogue logs yet, skipping the reference channel.");

                    await GeneralUtils.WriteAllLinesToFileAsync(ModPaths.ReferenceSiftingFullLogsFilePath, new List<string>());
                }

                if (anomalyLogs.Count == 0 && referenceLogs.Count == 0)
                {
                    FailPipeline("sifting (both channels came back empty)");
                    return;
                }

                // The cast block covers the characters of both channels
                if (UseCastBlock)
                {
                    string castBlock = CastBuilder.BuildCastBlock(anomalyLogs.Concat(referenceLogs).ToList());
                    await SiftingOutputWriter.WriteCastBlockToFile(castBlock);
                    Log.Warning($"[IGN_P] [Pipeline] Cast block built: {castBlock}");
                }

                // 3. Merge both channels: sort by time, drop duplicates, keep descriptions
                Log.Message("[IGN_P] [Pipeline] 3/5 Merging sifting channels...");
                await Task.Run(() => SiftingChannelsUtils.SiftLogs(
                    ModPaths.ReferenceSiftingFullLogsFilePath,
                    ModPaths.SiftedFullLogsFilePath,
                    ModPaths.SiftingChannelsShortLogsFilePath,
                    SiftingChannelsUtils.SortOrder.OldestFirst));

                int mergedCount = File.ReadAllLines(ModPaths.SiftingChannelsShortLogsFilePath).Count(l => !string.IsNullOrWhiteSpace(l));
                Log.Message($"[IGN_P] [Pipeline] Merged: {anomalyLogs.Count} anomaly + {referenceLogs.Count} reference logs -> " +
                            $"{mergedCount} after removing duplicates.");

                // 4. Narrative from the merged logs
                Log.Message("[IGN_P] [Pipeline] 4/5 Generating narrative...");
                if (!await RunGenerationAsync(ModPaths.SiftingChannelsShortLogsFilePath, PythonMode.GenerateFromLogs, "narrative"))
                {
                    FailPipeline("narrative generation");
                    return;
                }

                // 5. Dialogue from the narrative
                Log.Message("[IGN_P] [Pipeline] 5/5 Generating dialogue...");
                if (!await RunGenerationAsync(ModPaths.GeneratedNarrativeFilePath, PythonMode.GenerateFromNarrative, "dialogue"))
                {
                    FailPipeline("dialogue generation");
                    return;
                }

                Messages.Message("[IGN_P] Story pipeline finished.", MessageTypeDefOf.PositiveEvent, historical: false);
            }
            catch (Exception ex)
            {
                Log.Warning($"[IGN_P] [Pipeline] Failed: {ex}");
                Messages.Message("[IGN_P] Story pipeline failed, see the log.", MessageTypeDefOf.NegativeEvent, historical: false);
            }
            finally
            {
                Log.Warning($"[IGN_P] [Pipeline] Took {Time.time - startingTime}");
            }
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
