
#define USING_CAST_BLOCK // increases memory usage and execution time, but allows for more accurate character representation in generated stories

#define USING_REFERENCE_SIFTING

#if UNITY_EDITOR
using UnityEditor;
#endif

using HarmonyLib;
using RimWorld;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using Verse;
using Verse.Noise;
using static StoryRecognition.GeneralUtils;


namespace StoryRecognition
{
    /// <summary>
    /// Manages the lifecycle of the external Python demo process (dendrogram explorer):
    /// starts it with the current log paths piped in via stdin, and ensures it's
    /// cleanly terminated on shutdown so it doesn't leave orphaned temp files.
    /// </summary>
    /// <remarks>
    /// BUGFIX: this previously inherited MonoBehaviour but it isn't attached to a
    /// GameObject, so Awake/Start/Update never run, and Unity logs a warning at
    /// runtime. Nothing here actually relies on Unity component lifecycle, so it was
    /// converted to a plain class instead.
    /// </remarks>

    public class PythonBridge
    {

#if USING_CAST_BLOCK
        private string currentCastBlock;
        private string castBlockPath;
#endif


        private string _lastPreprocessJson;

        private Process pythonProcess;

        // I/O handling
        private StreamWriter inputStream;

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
            string logFilePath,
            PythonMode pythonMode = PythonMode.FullDemo,
            string generationMode = null,
            string referenceFilePath = null,
            int targetReferenceCount = 0)
        {


            Task task = StartPythonAsync(logFilePath, pythonMode, generationMode, referenceFilePath, targetReferenceCount);

            while (!task.IsCompleted)
                yield return null;

            if (task.Exception != null)
                Log.Warning(task.Exception.ToString());
        }

        /// <summary>
        /// Preprocesses the raw log into structured LogEvents (writing the description-only
        /// and character-bio side files the Python demo expects), then launches the process.
        /// </summary>
        public async Task StartPythonAsync(
            string logFilePath,
            PythonMode pythonMode = PythonMode.FullDemo,
            string generationMode = null,
            string referenceFilePath = null,
            int targetReferenceCount = 0)
        {
            float startingTime = Time.time;


            try
            {
                if (pythonMode == PythonMode.FullDemo)
                {
                    // Get structured logs from raw log data
                    (List<LogEvent> logEvents, string completeLogFilePath) = await preprocessor.GetLogEventsAsync(logFilePath);

                    await RunPythonFullDemo(GlobalUtils.FormattedEventLogsFilePath, GlobalUtils.CharactersBiosFilePath);
                }
                else if (pythonMode == PythonMode.Preprocess)
                {
                    // Get structured logs from raw log data
                    (List<LogEvent> logEvents, string completeLogFilePath) = await preprocessor.GetLogEventsAsync(logFilePath);

                    string preprocessJson = await RunPythonPreprocess(GlobalUtils.FormattedEventLogsFilePath);

                    if (preprocessJson == null)
                    {
                        Log.Error("[IGN_P] [Python] preprocess failed -- see [Python ERROR] logs above.");
                        return;
                    }

                    // Keep it around if we need to re-inspect it later without re-running the process.
                    _lastPreprocessJson = preprocessJson;

                    List<string> uniqueLogs = PreprocessJsonParser.ExtractUniqueLogs(preprocessJson);
                    Dictionary<string, int> counts = PreprocessJsonParser.ExtractCounts(preprocessJson);
                    Dictionary<string, string> visibility = PreprocessJsonParser.ExtractVisibility(preprocessJson);


                    Log.Message($"[IGN_P] [Python] {uniqueLogs.Count} unique logs");

                    await WriteUniqueLogsToFiles(uniqueLogs, uniqueLogs, counts, visibility);

                    Log.Message($"[IGN_P] [Python] Wrote unique logs to files.");

                }
                else if (pythonMode == PythonMode.PreprocessAndSelect)
                {
                    // Get structured logs from raw log data
                    (List<LogEvent> logEvents, string completeLogFilePath) = await preprocessor.GetLogEventsAsync(logFilePath);

                    // Load the current sifting parameters from the file, so we can pass them to the Python process.
                    Dictionary<string, string> siftingParameters =
                        await ReadSiftingParametersAsync(GlobalUtils.SiftingParametersFilePath);

                    string preprocessJson = await RunPythonPreprocessAndSelect(
                                            GlobalUtils.FormattedEventLogsFilePath,
                                            ncdThreshold: float.Parse(siftingParameters["ncdThreshold"]),
                                            targetCount: int.Parse(siftingParameters["target_count"]),
                                            control: siftingParameters["control"], // "fixed_depth" | "target_count"
                                            strategy: siftingParameters["strategy"], // "random" | "least_frequent"
                                            depth: int.Parse(siftingParameters["depth"]),
                                            seed: int.Parse(siftingParameters["seed"]));

                    if (preprocessJson == null)
                    {
                        Log.Error("[IGN_P] [Python] preprocess failed -- see [Python ERROR] logs above.");
                        return;
                    }

                    // Keep it around if we need to re-inspect it later without re-running the process.
                    _lastPreprocessJson = preprocessJson;

                    List<string> uniqueLogs = PreprocessJsonParser.ExtractUniqueLogs(preprocessJson);
                    Dictionary<string, int> counts = PreprocessJsonParser.ExtractCounts(preprocessJson);
                    List<string> uniqueLogsAfterFiltering = PreprocessJsonParser.ExtractUniqueLogsAfterFiltering(preprocessJson);
                    List<string> finalLogPoolShort = PreprocessJsonParser.ExtractFinalLogPoolShort(preprocessJson);
                    Dictionary<string, string> visibility = PreprocessJsonParser.ExtractVisibility(preprocessJson);

#if USING_CAST_BLOCK
                    // Create cast list for final log pool, if available
                    List<string> finalLogPoolFull = PreprocessJsonParser.ExtractFinalLogPoolFull(preprocessJson);
                    currentCastBlock = CastBuilder.BuildCastBlock(finalLogPoolFull);
                    await WriteCastBlockToFile(currentCastBlock);
                    Log.Warning($"[IGN_P] [Python] Cast block built: {currentCastBlock}");

#endif


                    string selectionError = PreprocessJsonParser.ExtractError(preprocessJson);

                    if (selectionError != null)
                    {
                        Log.Warning($"[IGN_P] [Python] Selection returned no pool: {selectionError}");
                    }

                    Log.Message($"[IGN_P] [Python] {uniqueLogs.Count} unique logs, {uniqueLogsAfterFiltering.Count} after filtering, " +
                                $"{finalLogPoolShort.Count} in final pool.");

                    await WriteUniqueLogsToFiles(uniqueLogs, uniqueLogsAfterFiltering, counts, visibility);

                    // Write the final (chronologically-ordered) log pool -- description only, one per line
                    await WriteFinalLogsToFiles(finalLogPoolShort, counts, visibility);


#if USING_REFERENCE_SIFTING
                    Dictionary<string, string> shortLogToFullLogDict = PreprocessJsonParser.ExtractShortToFullLogDict(preprocessJson);
                    await WriteFinalFullLogsToFiles(finalLogPoolFull, shortLogToFullLogDict, counts, visibility, GlobalUtils.SiftedFullLogsFilePath);
#endif

                    Log.Message($"[IGN_P] [Python] Wrote unique and final logs to files.");
                }
                else if (pythonMode == PythonMode.GenerateFromLogs || pythonMode == PythonMode.GenerateFromNarrative)
                {
                    if (generationMode == null)
                    {
                        Log.Error("[IGN_P] [Python] Generation mode not specified.");
                        return;
                    }

                    string preprocessJson = null;

                    if (pythonMode == PythonMode.GenerateFromLogs)
                    {
                        preprocessJson = await RunPythonGenerateFromLogs(GlobalUtils.SiftedShortLogsFilePath, generationMode, castBlockPath: castBlockPath);
                    }
                    else if (pythonMode == PythonMode.GenerateFromNarrative)
                    {
                        preprocessJson = await RunPythonGenerateFromNarrative(GlobalUtils.GeneratedNarrativeFilePath, generationMode, castBlockPath: castBlockPath);
                    }

                    if (preprocessJson == null)
                    {
                        Log.Error("[IGN_P] [Python] preprocess failed -- see [Python ERROR] logs above.");
                        return;
                    }

                    string story = PreprocessJsonParser.ExtractStory(preprocessJson);
                    string mode = PreprocessJsonParser.ExtractMode(preprocessJson); // reuse same pattern for "mode"
                    string error = PreprocessJsonParser.ExtractError(preprocessJson);

                    if (error != null)
                    {
                        Log.Warning($"[IGN_P] [Python] Story generation failed: {error}");
                    }
                    else
                    {
                        Log.Message($"[IGN_P] Generated story ({story.Length} chars).");
                    }


                    // Keep it around if we need to re-inspect it later without re-running the process.
                    _lastPreprocessJson = preprocessJson;

                    if (generationMode == "dialogue")
                    {
                        await GeneralUtils.AppendJsonArrayAsync(GlobalUtils.GeneratedDialogueFilePath, story);
                    }
                    else if (generationMode == "narrative")
                    {
                        await GeneralUtils.WriteToFileAsync(GlobalUtils.GeneratedNarrativeFilePath, story);

                    }

                    Log.Message($"[IGN_P] [Python] Wrote narrative content.");
                }
                else if (pythonMode == PythonMode.ReferenceSifting)
                {
                    if (referenceFilePath == null)
                    {
                        Log.Error("[IGN_P] [Python] Reference file path not specified.");
                        return;
                    }

                    if (targetReferenceCount < 0)
                    {
                        Log.Error("[IGN_P] [Python] Target reference count cannot be < 0.");
                        return;
                    }

                    string preprocessJson = await RunPythonReferenceSifting(logFilePath, referenceFilePath: referenceFilePath, targetReferenceCount: targetReferenceCount);

                    if (preprocessJson == null)
                    {
                        Log.Error("[IGN_P] [Python] preprocess failed -- see [Python ERROR] logs above.");
                        return;
                    }

                    // Keep it around if we need to re-inspect it later without re-running the process.
                    _lastPreprocessJson = preprocessJson;

                    List<Dictionary<string, object>> selectedPairs = PreprocessJsonParser.ExtractSelectedPairs(preprocessJson);

                    Dictionary<string, string> shortToFull = PreprocessJsonParser.ExtractReferenceShortToFullLogDict1(preprocessJson);
                    Dictionary<string, string> visibility = PreprocessJsonParser.ExtractReferenceVisibility1(preprocessJson);
                    Dictionary<string, int> counts = PreprocessJsonParser.ExtractReferenceCounts1(preprocessJson);

                    // Debugging file
                    await WriteDictsToFileAsync(GlobalUtils.ReferenceSiftingDebugFilePath, selectedPairs);

                    // Non-debugging file
                    // event_log_full + dialogue_log_full
                    List<string> fullLogs = PreprocessJsonParser.GetFullLogsFromSelectedPairs(selectedPairs);
                    await WriteFinalFullLogsToFiles(fullLogs, shortToFull, counts, visibility, GlobalUtils.ReferenceSiftingFullLogsFilePath);

                    //List<string> shortLogs = PreprocessJsonParser.GetShortLogsFromSelectedPairs(selectedPairs);
                    //await WriteAllLinesToFileAsync(GlobalUtils.ReferenceSiftingOutputFilePath, shortLogs);

                }
            }
            catch (Exception ex)
            {
                Log.Warning($"[IGN_P] Python calling failed: {ex}");
            }

            Log.Warning($"[IGN_P] Took {Time.time - startingTime}");
        }

        /// <summary>
        /// Starts the demo executable and pipes the three file paths it expects
        /// (full log, descriptions-only log, character bios) to its stdin.
        /// </summary>
        public async Task RunPythonFullDemo(string logFilePath, string charactersBiosPath)
        {

            var argsBuilder = new StringBuilder("demo");
            argsBuilder.Append($" --full-log \"{logFilePath}\"");
            argsBuilder.Append($" --bios-log \"{charactersBiosPath}\"");

            pythonProcess = new Process();
            pythonProcess.StartInfo = new ProcessStartInfo
            {
                FileName = GlobalUtils.ExePath,
                Arguments = argsBuilder.ToString(),
                WorkingDirectory = GlobalUtils.ExeFolder,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,   // capture errors too, not just stdout
                UseShellExecute = false,
                CreateNoWindow = true,            // <-- hides the console window
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };

            pythonProcess.StartInfo.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";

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
        /// Runs the demo executable in headless "preprocess" mode: no browser,
        /// no server -- it loads/dedupes the logs, builds the clustering tree,
        /// prints one line of JSON to stdout, and exits. Returns that JSON
        /// (or null if the process failed).
        /// </summary>
        public async Task<string> RunPythonPreprocess(string logFilePath)
        {

            Log.Warning("[IGN_P] Ran Python preprocess");

            var argsBuilder = new StringBuilder("preprocess");
            argsBuilder.Append($" --full-log \"{logFilePath}\"");


            var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = GlobalUtils.ExePath,
                Arguments = argsBuilder.ToString(),          // <-- the only functional change vs. StartPythonProcess
                WorkingDirectory = GlobalUtils.ExeFolder,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            process.StartInfo.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            process.OutputDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                {
                    stdout.AppendLine(args.Data);
                    Log.Warning("[IGN_P] [Python] " + args.Data);
                }
            };

            process.ErrorDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                {
                    stderr.AppendLine(args.Data);
                    Log.Warning("[IGN_P] [Python ERROR] " + args.Data);
                }
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();


            // .NET Framework/Mono has no Process.WaitForExitAsync() (that's .NET 5+),
            // so push the blocking wait onto a background thread instead.
            await Task.Run(() => process.WaitForExit());

            if (process.ExitCode != 0)
            {
                Log.Error($"[IGN_P] [Python] preprocess exited with code {process.ExitCode}: {stderr}");
                return null;
            }

            return stdout.ToString().Trim();
        }

        /// <summary>
        /// Runs the demo executable in headless "select" mode: same as the
        /// plain preprocess call, but also selects a final log pool using the
        /// given traversal knobs and includes it in the returned JSON. No
        /// browser, no server -- prints one line of JSON to stdout and exits.
        /// </summary>
        public async Task<string> RunPythonPreprocessAndSelect(
            string logFilePath,
            double? ncdThreshold = null,
            string control = "fixed_depth",   // "fixed_depth" | "target_count"
            string strategy = "random",       // "random" | "least_frequent"
            int depth = 1,
            int targetCount = 2,
            int seed = 42)
        {

            var argsBuilder = new StringBuilder("select");
            argsBuilder.Append($" --full-log \"{logFilePath}\"");
            if (ncdThreshold.HasValue)
                argsBuilder.Append($" --ncd-threshold {ncdThreshold.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            argsBuilder.Append($" --control {control}");
            argsBuilder.Append($" --strategy {strategy}");
            argsBuilder.Append($" --depth {depth}");
            argsBuilder.Append($" --target-count {targetCount}");
            argsBuilder.Append($" --seed {seed}");

            var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = GlobalUtils.ExePath,
                Arguments = argsBuilder.ToString(),
                WorkingDirectory = GlobalUtils.ExeFolder,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            process.StartInfo.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            process.OutputDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                {
                    stdout.AppendLine(args.Data);
                    Log.Warning("[IGN_P] [Python] " + args.Data);
                }
            };

            process.ErrorDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                {
                    stderr.AppendLine(args.Data);
                    Log.Warning("[IGN_P] [Python ERROR] " + args.Data);
                }
            };

            // .NET Framework/Mono has no Process.WaitForExitAsync() (.NET 5+ only),
            // so use the Exited event instead. EnableRaisingEvents must be set
            // BEFORE Start(), or the event may not fire reliably.
            process.EnableRaisingEvents = true;
            var exitTcs = new TaskCompletionSource<bool>();
            process.Exited += (sender, args) => exitTcs.TrySetResult(true);

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await exitTcs.Task;

            if (process.ExitCode != 0)
            {
                Log.Error($"[IGN_P] [Python] select exited with code {process.ExitCode}: {stderr}");
                return null;
            }

            return stdout.ToString().Trim();
        }

        /// <summary>
        /// Runs the demo executable in headless "generate" mode: uses 
        /// a final log pool to generate a story with an LLM. Prints one line
        /// of JSON to stdout and exits.
        /// </summary>
        public async Task<string> RunPythonGenerateFromLogs(
            string finalLogPoolPath,
            string generationMode = "narrative", //"narrative" | "dialogue",
            string castBlockPath = null
            )
        {

            var argsBuilder = new StringBuilder("generate_from_logs");
            argsBuilder.Append($" --final-log-pool \"{finalLogPoolPath}\"");
            argsBuilder.Append($" --bios-log \"{GlobalUtils.CharactersBiosFilePath}\"");
            argsBuilder.Append($" --generation-mode {generationMode}");
            
            if(castBlockPath != null)
            {
                argsBuilder.Append($" --cast-block-path \"{castBlockPath}\"");
            }

            var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = GlobalUtils.ExePath,
                Arguments = argsBuilder.ToString(),
                WorkingDirectory = GlobalUtils.ExeFolder,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            process.StartInfo.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            process.OutputDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                {
                    stdout.AppendLine(args.Data);
                    Log.Warning("[IGN_P] [Python] " + args.Data);
                }
            };

            process.ErrorDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                {
                    stderr.AppendLine(args.Data);
                    Log.Warning("[IGN_P] [Python ERROR] " + args.Data);
                }
            };

            // .NET Framework/Mono has no Process.WaitForExitAsync() (.NET 5+ only),
            // so use the Exited event instead. EnableRaisingEvents must be set
            // BEFORE Start(), or the event may not fire reliably.
            process.EnableRaisingEvents = true;
            var exitTcs = new TaskCompletionSource<bool>();
            process.Exited += (sender, args) => exitTcs.TrySetResult(true);

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();


            await exitTcs.Task;

            if (process.ExitCode != 0)
            {
                Log.Error($"[IGN_P] [Python] select exited with code {process.ExitCode}: {stderr}");
                return null;
            }

            return stdout.ToString().Trim();
        }

        /// <summary>
        /// Runs the demo executable in headless "generate_from_narrative" mode: uses 
        /// a final narrative to generate a story/dialogue with an LLM. Prints one line
        /// of JSON to stdout and exits.
        /// </summary>
        public async Task<string> RunPythonGenerateFromNarrative(
            string inputNarrativePath,
            string generationMode = "narrative", //"narrative" | "dialogue"
            string castBlockPath = null
            )
        {

            var argsBuilder = new StringBuilder("generate_from_narrative");
            argsBuilder.Append($" --input-narrative-path \"{inputNarrativePath}\"");
            argsBuilder.Append($" --bios-log \"{GlobalUtils.CharactersBiosFilePath}\"");
            argsBuilder.Append($" --generation-mode {generationMode}");

            if (castBlockPath != null)
            {
                argsBuilder.Append($" --cast-block-path \"{castBlockPath}\"");
            }

            var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = GlobalUtils.ExePath,
                Arguments = argsBuilder.ToString(),
                WorkingDirectory = GlobalUtils.ExeFolder,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            process.StartInfo.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            process.OutputDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                {
                    stdout.AppendLine(args.Data);
                    Log.Warning("[IGN_P] [Python] " + args.Data);
                }
            };

            process.ErrorDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                {
                    stderr.AppendLine(args.Data);
                    Log.Warning("[IGN_P] [Python ERROR] " + args.Data);
                }
            };

            // .NET Framework/Mono has no Process.WaitForExitAsync() (.NET 5+ only),
            // so use the Exited event instead. EnableRaisingEvents must be set
            // BEFORE Start(), or the event may not fire reliably.
            process.EnableRaisingEvents = true;
            var exitTcs = new TaskCompletionSource<bool>();
            process.Exited += (sender, args) => exitTcs.TrySetResult(true);

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();


            await exitTcs.Task;

            if (process.ExitCode != 0)
            {
                Log.Error($"[IGN_P] [Python] select exited with code {process.ExitCode}: {stderr}");
                return null;
            }

            return stdout.ToString().Trim();
        }

        /// <summary>
        /// Runs the reference sifting mode
        /// </summary>
        public async Task<string> RunPythonReferenceSifting(
            string logFilePath,
            string referenceFilePath,
            int targetReferenceCount = 1
            )
        {

            var argsBuilder = new StringBuilder("reference_sifting_channel");
            argsBuilder.Append($" --full-log \"{logFilePath}\"");
            argsBuilder.Append($" --reference-log-path \"{referenceFilePath}\"");
            argsBuilder.Append($" --target-reference-channel-count {targetReferenceCount}");


            var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = GlobalUtils.ExePath,
                Arguments = argsBuilder.ToString(),
                WorkingDirectory = GlobalUtils.ExeFolder,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            process.StartInfo.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            process.OutputDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                {
                    stdout.AppendLine(args.Data);
                    Log.Warning("[IGN_P] [Python] " + args.Data);
                }
            };

            process.ErrorDataReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                {
                    stderr.AppendLine(args.Data);
                    Log.Warning("[IGN_P] [Python ERROR] " + args.Data);
                }
            };

            // .NET Framework/Mono has no Process.WaitForExitAsync() (.NET 5+ only),
            // so use the Exited event instead. EnableRaisingEvents must be set
            // BEFORE Start(), or the event may not fire reliably.
            process.EnableRaisingEvents = true;
            var exitTcs = new TaskCompletionSource<bool>();
            process.Exited += (sender, args) => exitTcs.TrySetResult(true);

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();


            await exitTcs.Task;

            if (process.ExitCode != 0)
            {
                Log.Error($"[IGN_P] [Python] select exited with code {process.ExitCode}: {stderr}");
                return null;
            }

            return stdout.ToString().Trim();
        }

        /// <summary>
        /// Signals the Python process to stop, waits briefly
        /// for graceful exit, and force-kills it if it doesn't respond in time. It's
        /// critical this runs on shutdown/quit — an unterminated process leaves behind
        /// temp files that accumulate on disk.
        /// </summary>
        public void StopAllPythonProcesses()
        {
            if (pythonProcess != null)
            {
                try
                {
                    UnityEngine.Debug.Log("[IGN_P] Stopping Python process...");

                    // Closing stdin sends an EOF to the child process — Python's stdin
                    // read loop ends naturally on this, no sentinel string needed.
                    if (inputStream != null && inputStream.BaseStream.CanWrite)
                    {
                        inputStream.Close();
                    }
                    else
                    {
                        UnityEngine.Debug.LogWarning("[IGN_P] Input stream already closed before shutdown.");
                    }

                    if (!pythonProcess.HasExited)
                    {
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
                    inputStream = null;
                }
            }
        }

        public async Task WriteCastBlockToFile(string castBlock)
        {
            // Write the cast block to a file for inspection
            Directory.CreateDirectory(Path.GetDirectoryName(GlobalUtils.GeneratedCastBlockFilePath));
            await GeneralUtils.WriteAllLinesToFileAsync(GlobalUtils.GeneratedCastBlockFilePath, new List<string> { castBlock });
        }

        public async Task WriteUniqueLogsToFiles(List<string> uniqueLogs, List<string> uniqueLogsAfterFiltering,
                                        Dictionary<string, int> counts, Dictionary<string, string> visibility)
        {
            // Write the unique logs (with counts) to a file for inspection
            await GeneralUtils.WriteAllLinesToFileAsync(GlobalUtils.DeduplicatedLogsFilePath, GeneralUtils.FormatLogsWithCounts(uniqueLogs, counts));

            // Write the unique logs after filtering (with counts) to a file for inspection
            List<string> temp = GeneralUtils.FormatLogsWithCountsAndVisibility(uniqueLogsAfterFiltering, counts, visibility);
            await GeneralUtils.WriteAllLinesToFileAsync(GlobalUtils.SiftedShortLogsFilePath, temp);
        }

        public async Task WriteFinalLogsToFiles(List<string> finalLogs,
                                Dictionary<string, int> counts, Dictionary<string, string> visibility)
        {

            List<string> temp = GeneralUtils.FormatLogsWithCountsAndVisibility(finalLogs, counts, visibility);
            await GeneralUtils.WriteAllLinesToFileAsync(GlobalUtils.SiftedShortLogsFilePath, temp);
        }

        public async Task WriteFinalFullLogsToFiles(List<string> finalFullLogs, Dictionary<string, string> shortToFull,
                        Dictionary<string, int> counts, Dictionary<string, string> visibility, string path)
        {
            Dictionary<string, int> fullLogCounts = new Dictionary<string, int>();
            Dictionary<string, string> fullLogVisibility = new Dictionary<string, string>();

            foreach (string finalLog in finalFullLogs)
            {
                string shortLog = shortToFull
                    .FirstOrDefault(kvp => kvp.Value == finalLog).Key;

                if (shortLog == null)
                    continue;

                if (counts.TryGetValue(shortLog, out int count))
                    fullLogCounts[finalLog] = count;

                if (visibility.TryGetValue(shortLog, out string vis))
                    fullLogVisibility[finalLog] = vis;
            }

            List<string> temp = GeneralUtils.FormatLogsWithCountsAndVisibility(
                finalFullLogs, fullLogCounts, fullLogVisibility);

            await GeneralUtils.WriteAllLinesToFileAsync(
                path, temp);
        }

        private async Task<Dictionary<string, string>> ReadSiftingParametersAsync(string filePath)
        {
            // Ensure the parent directory exists
            if (!File.Exists(filePath))
            {
                Log.Warning($"[IGN_P] [PythonBridge] Sifting parameters file not found: {filePath}");
                
                Dictionary<string, string> defaultParameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "ncdThreshold", "0.5" },
                    { "control", "target_count" },
                    { "strategy", "random" },
                    { "target_count", "10" },
                    { "depth", "1"},
                    { "seed", "42" }
                };

                return defaultParameters;
            }

            // Read and parse the parameters
            Dictionary<string, string> parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            string[] lines = await ReadAllLinesAsync(filePath);

            foreach (string line in lines)
            {
                string trimmedLine = line.Trim();

                // Ignore empty lines and comments
                if (string.IsNullOrWhiteSpace(trimmedLine) || trimmedLine.StartsWith("#") || trimmedLine.StartsWith("//")) { continue; }

                // Split only on the first colon
                int separatorIndex = trimmedLine.IndexOf(':');

                if (separatorIndex <= 0) { continue; }

                string key = trimmedLine.Substring(0, separatorIndex).Trim();
                string value = trimmedLine.Substring(separatorIndex + 1).Trim();

                if (!string.IsNullOrEmpty(key)) { parameters[key] = value; }
            }

            return parameters;
        }
    }
}
