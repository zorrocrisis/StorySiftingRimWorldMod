using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Verse;

namespace StoryRecognition.Generation
{
    /// <summary>What a generate command produces.</summary>
    public enum GenerationMode
    {
        Narrative,
        Dialogue,
    }

    /// <summary>
    /// Headless commands of the bundled Python module (sipport.exe). Each one runs the
    /// executable to completion and returns the single line of JSON it prints to stdout,
    /// or null if the process exited with a non-zero code.
    /// </summary>
    public static class SipportCli
    {
        /// <summary>
        /// "preprocess": loads/dedupes the logs and builds the clustering tree.
        /// </summary>
        public static Task<string> PreprocessAsync(string logFilePath)
        {
            Log.Warning("[IGN_P] Ran Python preprocess");

            var args = new StringBuilder("preprocess");
            args.Append($" --full-log \"{logFilePath}\"");

            return RunAsync(args.ToString(), "preprocess");
        }

        /// <summary>
        /// "select": same as preprocess, but also selects a final log pool using the
        /// given traversal knobs and includes it in the returned JSON.
        /// </summary>
        public static Task<string> PreprocessAndSelectAsync(
            string logFilePath,
            double? ncdThreshold = null,
            string control = "fixed_depth",   // "fixed_depth" | "target_count"
            string strategy = "random",       // "random" | "least_frequent"
            int depth = 1,
            int targetCount = 2,
            int seed = 42)
        {
            var args = new StringBuilder("select");
            args.Append($" --full-log \"{logFilePath}\"");
            if (ncdThreshold.HasValue)
                args.Append($" --ncd-threshold {ncdThreshold.Value.ToString(CultureInfo.InvariantCulture)}");
            args.Append($" --control {control}");
            args.Append($" --strategy {strategy}");
            args.Append($" --depth {depth}");
            args.Append($" --target-count {targetCount}");
            args.Append($" --seed {seed}");

            return RunAsync(args.ToString(), "select");
        }

        /// <summary>
        /// "generate_from_logs": uses a final log pool to generate a story with an LLM.
        /// </summary>
        public static Task<string> GenerateFromLogsAsync(
            string finalLogPoolPath,
            GenerationMode generationMode = GenerationMode.Narrative,
            string castBlockPath = null)
        {
            var args = new StringBuilder("generate_from_logs");
            args.Append($" --final-log-pool \"{finalLogPoolPath}\"");
            args.Append($" --bios-log \"{ModPaths.CharactersBiosFilePath}\"");
            args.Append($" --generation-mode {ToCliValue(generationMode)}");
            if (castBlockPath != null)
                args.Append($" --cast-block-path \"{castBlockPath}\"");

            return RunAsync(args.ToString(), "generate_from_logs");
        }

        /// <summary>
        /// "generate_from_narrative": uses a final narrative to generate a story/dialogue with an LLM.
        /// </summary>
        public static Task<string> GenerateFromNarrativeAsync(
            string inputNarrativePath,
            GenerationMode generationMode = GenerationMode.Narrative,
            string castBlockPath = null)
        {
            var args = new StringBuilder("generate_from_narrative");
            args.Append($" --input-narrative-path \"{inputNarrativePath}\"");
            args.Append($" --bios-log \"{ModPaths.CharactersBiosFilePath}\"");
            args.Append($" --generation-mode {ToCliValue(generationMode)}");
            if (castBlockPath != null)
                args.Append($" --cast-block-path \"{castBlockPath}\"");

            return RunAsync(args.ToString(), "generate_from_narrative");
        }

        /// <summary>
        /// "reference_sifting_channel": sifts the event log against a reference log.
        /// </summary>
        public static Task<string> ReferenceSiftingAsync(
            string logFilePath,
            string referenceFilePath,
            int targetReferenceCount = 1)
        {
            var args = new StringBuilder("reference_sifting_channel");
            args.Append($" --full-log \"{logFilePath}\"");
            args.Append($" --reference-log-path \"{referenceFilePath}\"");
            args.Append($" --target-reference-channel-count {targetReferenceCount}");

            return RunAsync(args.ToString(), "reference_sifting_channel");
        }

        /// <summary>The value sipport.exe expects for --generation-mode.</summary>
        private static string ToCliValue(GenerationMode mode) =>
            mode == GenerationMode.Dialogue ? "dialogue" : "narrative";

        /// <summary>
        /// How long a single sipport.exe command may run before it's killed and treated as
        /// failed, so a hung process (e.g. a stalled LLM request) can't block the pipeline.
        /// </summary>
        public static TimeSpan ProcessTimeout = TimeSpan.FromMinutes(5);

        /// <summary>Process settings shared by every sipport.exe launch.</summary>
        internal static ProcessStartInfo CreateStartInfo(string arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = ModPaths.ExePath,
                Arguments = arguments,
                WorkingDirectory = ModPaths.ExeFolder,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,   // capture errors too, not just stdout
                UseShellExecute = false,
                CreateNoWindow = true,          // hides the console window
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            startInfo.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
            return startInfo;
        }

        /// <summary>
        /// Runs sipport.exe with the given arguments, echoing its output to the RimWorld
        /// log, and returns trimmed stdout once it exits (null on a non-zero exit code).
        /// </summary>
        private static async Task<string> RunAsync(string arguments, string commandName)
        {
            using (var process = new Process { StartInfo = CreateStartInfo(arguments) })
            {
                var stdout = new StringBuilder();
                var stderr = new StringBuilder();

                // The handlers run on background threads, so guard the builders
                process.OutputDataReceived += (sender, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                    {
                        lock (stdout) stdout.AppendLine(e.Data);
                        Log.Warning("[IGN_P] [Python] " + e.Data);
                    }
                };

                process.ErrorDataReceived += (sender, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                    {
                        lock (stderr) stderr.AppendLine(e.Data);
                        Log.Warning("[IGN_P] [Python ERROR] " + e.Data);
                    }
                };

                // .NET Framework/Mono has no Process.WaitForExitAsync() (.NET 5+ only),
                // so use the Exited event instead. EnableRaisingEvents must be set
                // BEFORE Start(), or the event may not fire reliably.
                process.EnableRaisingEvents = true;
                var exitTcs = new TaskCompletionSource<bool>();
                process.Exited += (sender, e) => exitTcs.TrySetResult(true);

                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                Task finished = await Task.WhenAny(exitTcs.Task, Task.Delay(ProcessTimeout));

                if (finished != exitTcs.Task)
                {
                    Log.Error($"[IGN_P] [Python] {commandName} did not finish within {ProcessTimeout.TotalMinutes:0.#} min, killing it.");
                    try
                    {
                        if (!process.HasExited)
                            process.Kill();
                    }
                    catch (Exception ex)
                    {
                        Log.Warning($"[IGN_P] [Python] Could not kill {commandName}: {ex.Message}");
                    }
                    return null;
                }

                // Exited can fire before the last OutputDataReceived/ErrorDataReceived
                // callbacks have run. The parameterless WaitForExit() also waits for the
                // redirected streams to reach end-of-file, so stdout is complete after it.
                await Task.Run(() => process.WaitForExit());

                if (process.ExitCode != 0)
                {
                    Log.Error($"[IGN_P] [Python] {commandName} exited with code {process.ExitCode}: {stderr}");
                    return null;
                }

                lock (stdout) return stdout.ToString().Trim();
            }
        }
    }
}
