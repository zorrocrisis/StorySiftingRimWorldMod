using System;

namespace StoryRecognition
{
    /// <summary>
    /// Every build variant and developer switch of the mod, in one place. Change a value
    /// and rebuild. Experiment parameters you tweak between study runs without rebuilding
    /// (NCD threshold, log counts, reference share...) live in sifting_parameters.txt.
    /// </summary>
    /// <remarks>
    /// These used to be #defines at the top of single files. As flags, every code path is
    /// always compiled, so a variant can't silently break while it's switched off.
    /// static readonly (not const) avoids "unreachable code" warnings on the off branch.
    /// </remarks>
    public static class ModConfig
    {
        // --- Build variants -------------------------------------------------

        /// <summary>Demo build: F8 opens the dendrogram explorer, logs go to DEMOLogs/.</summary>
        public static readonly bool EnableDemo = false;

        /// <summary>Hotkeys that run each pipeline step on its own (F9, F10, X, B, N, M).</summary>
        public static readonly bool EnableDemoTesting = true;

        /// <summary>Story support: pipeline hotkey (F1), generation/dialogue hotkeys, proximity dialogue.</summary>
        public static readonly bool EnableSupport = true;

        /// <summary>
        /// Sifting channels testing: lets SetupFilePaths point the logging folder at a fixed
        /// test scenario instead of a new dated folder.
        /// </summary>
        public static readonly bool EnableSiftingChannelsTesting = true;

        // --- Event logs ------------------------------------------------------
        // Each Harmony patch in Patches/ checks its flag in Prepare(), so a disabled
        // patch is never applied.

        public static readonly bool EnableBattleLogs = true;
        public static readonly bool EnableSocialLogs = true;
        public static readonly bool EnableArchiveLogs = true;
        public static readonly bool EnableHealthLogs = true;
        public static readonly bool EnableJobLogs = true;

        /// <summary>Prefix each log line with V._ / NV._ (whether the player could see it happen).</summary>
        public static readonly bool EnableVisibilityTags = true;

        /// <summary>Write spoken dialogue lines to their own file (ModPaths.DialogueLogsFilePath) instead of the main event log.</summary>
        public static readonly bool SeparateDialogueSift = true;

        // --- Story pipeline --------------------------------------------------

        /// <summary>
        /// Build a cast block (who's who in the final log pool) after selection and pass it
        /// to story generation. Costs memory and time, but characters come out more accurately.
        /// </summary>
        public static readonly bool UseCastBlock = true;

        /// <summary>
        /// After selection, also write the final log pool as full logs (sifted_full_logs.txt),
        /// the input for the reference sifting / sifting channels steps.
        /// </summary>
        public static readonly bool UseReferenceSifting = true;

        /// <summary>
        /// How long one sipport.exe command may run before it's killed and treated as failed,
        /// so a hung process (e.g. a stalled LLM request) can't block the pipeline.
        /// </summary>
        public static readonly TimeSpan SipportTimeout = TimeSpan.FromMinutes(5);

        // --- Story support ---------------------------------------------------

        /// <summary>Speech bubbles over talking pawns. Not readonly: can be toggled at runtime.</summary>
        public static bool ShowSpeechBubbles = true;

        /// <summary>How often proximity dialogue is tried (60 ticks = 1 s at normal speed).</summary>
        public static readonly int DialogueCheckIntervalTicks = 15 * 60;

        /// <summary>Pilot study: minutes of play before the "story support beginning" message.</summary>
        public static readonly int PilotSessionMinutes = 10;

        // --- Logging ---------------------------------------------------------

        /// <summary>Progress and timing messages (ModLog.Info). Warnings and errors always show.</summary>
        public static readonly bool VerboseLogging = true;

        /// <summary>
        /// Echo every line sipport.exe prints to the RimWorld log. Off by default: it's the
        /// biggest source of log lines (stdout is one large JSON line per command, and its
        /// debug copies are saved next to the logs anyway). A failed command's stderr is
        /// still included in its error.
        /// </summary>
        public static readonly bool EchoPythonOutput = false;

        // --- Demo ------------------------------------------------------------

        /// <summary>Stop the player from speeding time beyond Normal, so event pacing stays consistent.</summary>
        public static readonly bool CapTimeSpeed = false;
    }
}
