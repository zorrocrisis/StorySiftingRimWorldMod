using System.IO;
using UnityEngine;

namespace StoryRecognition
{
    /// <summary>
    /// Every file and folder path the mod reads or writes.
    /// Python module paths are fixed at startup; session log paths are derived from
    /// <see cref="LoggingFolder"/>, which is set once per map load via <see cref="SetLoggingFolder"/>.
    /// </summary>
    public static class ModPaths
    {
        // ---------------------------------------------------------------------
        // Python module (shipped under RimWorldWin64_Data\StreamingAssets)
        // ---------------------------------------------------------------------

        /// <summary>Folder name of the bundled Python executable. Update when shipping a new build.</summary>
        private const string PythonExeFolderName = "Sipport_12_10_2026";

        public static readonly string ExeFolder = Path.Combine(Application.streamingAssetsPath, PythonExeFolderName);
        public static readonly string ExePath = Path.Combine(ExeFolder, "sipport.exe");
        public static readonly string SiftingParametersFilePath = Path.Combine(ExeFolder, "sifting_parameters.txt");

        public static readonly string UtterancesFilePath = Path.Combine(Application.streamingAssetsPath, "Utterances", "utterances.txt");

        // ---------------------------------------------------------------------
        // Session logs (one folder per play session)
        // ---------------------------------------------------------------------

        public static string LoggingFolder { get; private set; }

        public static void SetLoggingFolder(string folder) => LoggingFolder = folder;

        // Raw and formatted event logs
        public static string LogFilePath => InLoggingFolder("event_logs.txt");
        public static string FormattedEventLogsFilePath => InLoggingFolder("formatted_event_logs.txt");
        public static string DialogueLogsFilePath => InLoggingFolder("dialogue_logs.txt");
        public static string CharactersBiosFilePath => InLoggingFolder("character_bios.txt");

        // Sifting output
        public static string DeduplicatedLogsFilePath => InLoggingFolder("deduplicated_logs.txt");
        public static string SiftedFullLogsFilePath => InLoggingFolder("sifted_full_logs.txt");
        public static string SiftedShortLogsFilePath => InLoggingFolder("sifted_short_logs.txt");
        public static string ReferenceSiftingDebugFilePath => InLoggingFolder("reference_sifting_debug.txt");
        public static string ReferenceSiftingFullLogsFilePath => InLoggingFolder("reference_sifting_full_logs.txt");
        public static string SiftingChannelsShortLogsFilePath => InLoggingFolder("sifting_channels_short_output.txt");

        // Story pipeline: everything each channel returned before the final pool was composed
        public static string AnomalyCandidatesFilePath => InLoggingFolder("pipeline_anomaly_candidates.txt");
        public static string ReferenceCandidatesFilePath => InLoggingFolder("pipeline_reference_candidates.txt");

        // Generation output
        public static string GeneratedNarrativeFilePath => InLoggingFolder("generated_narrative.txt");
        public static string GeneratedDialogueFilePath => InLoggingFolder("generated_dialogue.txt");
        public static string GeneratedCastBlockFilePath => InLoggingFolder("generated_cast_block.txt");

        private static string InLoggingFolder(string fileName) => Path.Combine(LoggingFolder, fileName);
    }
}
