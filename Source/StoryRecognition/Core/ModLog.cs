using Verse;

namespace StoryRecognition
{
    /// <summary>
    /// The mod's logging. Every line reads "[IGN_P] [Area] message", so the RimWorld log
    /// is easy to filter.
    /// </summary>
    /// <remarks>
    /// Levels: <see cref="Info"/> for progress and timings (hidden unless
    /// <see cref="ModConfig.VerboseLogging"/>), <see cref="Warn"/> for problems the mod
    /// recovers from, <see cref="Error"/> for a step that failed. Keeping the volume down
    /// matters: RimWorld stops logging altogether after a fixed number of messages, and
    /// each Unity log call records a stack trace.
    /// </remarks>
    public static class ModLog
    {
        private const string Prefix = "[IGN_P]";

        /// <summary>
        /// Tests only: when set, log lines go here ("Info: ...", "Warn: ...") instead of
        /// RimWorld's log, which can't run outside the game.
        /// </summary>
        internal static System.Action<string> TestSink;

        /// <summary>Progress, timings, sizes. Shown only with ModConfig.VerboseLogging.</summary>
        public static void Info(string area, string message)
        {
            if (ModConfig.VerboseLogging)
                Write("Info", Format(area, message));
        }

        /// <summary>Output the player asked for (e.g. a debug hotkey dump). Always shown.</summary>
        public static void Print(string area, string message) => Write("Info", Format(area, message));

        /// <summary>Something went wrong but the mod carried on (bad parameter, skipped line...).</summary>
        public static void Warn(string area, string message) => Write("Warn", Format(area, message));

        /// <summary>A step failed.</summary>
        public static void Error(string area, string message) => Write("Error", Format(area, message));

        /// <summary>
        /// One line printed by sipport.exe. Echoed only with ModConfig.EchoPythonOutput; a
        /// failed command's stderr is part of its error either way.
        /// </summary>
        public static void PythonOutput(string line, bool isStderr)
        {
            if (!ModConfig.EchoPythonOutput)
                return;

            if (isStderr)
                Write("Warn", Format("Python stderr", line));
            else
                Write("Info", Format("Python", line));
        }

        private static string Format(string area, string message) => $"{Prefix} [{area}] {message}";

        private static void Write(string level, string text)
        {
            if (TestSink != null)
            {
                TestSink($"{level}: {text}");
                return;
            }

            switch (level)
            {
                case "Error": Log.Error(text); break;
                case "Warn": Log.Warning(text); break;
                default: Log.Message(text); break;
            }
        }
    }
}
