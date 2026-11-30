#if UNITY_EDITOR
using UnityEditor;
#endif

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using UnityEngine;
using StoryRecognition.Events;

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
    /// files are written by <see cref="SiftingOutputWriter"/>. The one-key story pipeline
    /// (F1) that chains these steps is in PythonBridge.Pipeline.cs.
    /// </remarks>
    public partial class PythonBridge
    {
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
                ModLog.Error("Python", task.Exception.ToString());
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
            // Event lines are buffered in memory; make sure the logs on disk are complete
            EventLogWriter.Flush();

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
                ModLog.Error("Python", $"{pythonMode} failed: {ex}");
            }

            ModLog.Info("Python", $"{pythonMode} took {Time.time - startingTime:F2}s");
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
                ModLog.Error("Python", "preprocess failed -- see the sipport error above.");
                return;
            }

            List<string> uniqueLogs = PreprocessJsonParser.ExtractUniqueLogs(preprocessJson);
            Dictionary<string, int> counts = PreprocessJsonParser.ExtractCounts(preprocessJson);
            Dictionary<string, string> visibility = PreprocessJsonParser.ExtractVisibility(preprocessJson);

            ModLog.Info("Python", $"{uniqueLogs.Count} unique logs");

            await SiftingOutputWriter.WriteUniqueLogsToFiles(uniqueLogs, uniqueLogs, counts, visibility);

            ModLog.Info("Python", $"Wrote unique logs to files.");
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
                ModLog.Error("Python", "select failed -- see the sipport error above.");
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

            if (ModConfig.UseCastBlock && !requestCount.HasValue)
            {
                // Create cast list for final log pool, if available
                string castBlock = CastBuilder.BuildCastBlock(result.FullLogs, matchNames: true);
                await SiftingOutputWriter.WriteCastBlockToFile(castBlock);
                ModLog.Info("Python", $"Cast block built: {castBlock}");
            }

            string selectionError = PreprocessJsonParser.ExtractError(selectJson);

            if (selectionError != null)
            {
                ModLog.Warn("Python", $"Selection returned no pool: {selectionError}");
            }

            ModLog.Info("Python", $"{uniqueLogs.Count} unique logs, {uniqueLogsAfterFiltering.Count} after filtering, " +
                        $"{result.ShortLogs.Count} in final pool.");

            await SiftingOutputWriter.WriteUniqueLogsToFiles(uniqueLogs, uniqueLogsAfterFiltering, result.Counts, result.Visibility);

            // Write the final (chronologically-ordered) log pool -- description only, one per line
            await SiftingOutputWriter.WriteFinalLogsToFiles(result.ShortLogs, result.Counts, result.Visibility);

            if (ModConfig.UseReferenceSifting && !requestCount.HasValue)
            {
                await SiftingOutputWriter.WriteFinalFullLogsToFiles(result.FullLogs, result.ShortToFull, result.Counts, result.Visibility, ModPaths.SiftedFullLogsFilePath);
            }

            ModLog.Info("Python", $"Wrote unique and final logs to files.");
            return result;
        }

        /// <summary>Generates a narrative or dialogue. Returns false if generation failed.</summary>
        private async Task<bool> RunGenerationAsync(string finalLogPoolPath, PythonMode pythonMode, GenerationMode? generationMode)
        {
            if (generationMode == null)
            {
                ModLog.Error("Python", "Generation mode not specified.");
                return false;
            }

            string generateJson = null;
            string castBlockPath = ModConfig.UseCastBlock ? ModPaths.GeneratedCastBlockFilePath : null;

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
                ModLog.Error("Python", "generation failed -- see the sipport error above.");
                return false;
            }

            string story = PreprocessJsonParser.ExtractStory(generateJson);
            string error = PreprocessJsonParser.ExtractError(generateJson);

            if (error != null)
            {
                ModLog.Error("Python", $"Story generation failed: {error}");
            }
            else
            {
                ModLog.Info("Python", $"Generated story ({story.Length} chars).");
            }

            if (generationMode == GenerationMode.Dialogue)
            {
                await GeneralUtils.AppendJsonArrayAsync(ModPaths.GeneratedDialogueFilePath, story);
            }
            else
            {
                await GeneralUtils.WriteToFileAsync(ModPaths.GeneratedNarrativeFilePath, story);
            }

            ModLog.Info("Python", $"Wrote narrative content.");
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
                ModLog.Error("Python", "Reference file path not specified.");
                return null;
            }

            if (targetReferenceCount < 0)
            {
                ModLog.Error("Python", "Target reference count cannot be < 0.");
                return null;
            }

            string referenceJson = await SipportCli.ReferenceSiftingAsync(formattedLogFilePath, referenceFilePath: referenceFilePath, targetReferenceCount: targetReferenceCount);

            if (referenceJson == null)
            {
                ModLog.Error("Python", "reference sifting failed -- see the sipport error above.");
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
                    ModLog.PythonOutput(args.Data, isStderr: false);
            };

            pythonProcess.ErrorDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                    ModLog.PythonOutput(args.Data, isStderr: true);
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
