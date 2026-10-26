using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace StoryRecognition
{
    public static class GlobalUtils
    {

        // Path is C:\...\RimWorld.v1.5.4241.ALL.DLC\RimWorldWin64_Data\StreamingAssets
        public static string ExeFolder = System.IO.Path.Combine(Application.streamingAssetsPath, "Sipport_12_10_2026");
        public static string ExePath = System.IO.Path.Combine(ExeFolder, "sipport.exe");

        // Path for sifting parameters
        public static string SiftingParametersFilePath = System.IO.Path.Combine(ExeFolder, "sifting_parameters.txt");


        public static string LoggingFolder;

        // Log events
        public static string LogFileName = "event_logs.txt";
        public static string LogFilePath;

        // Characters' Bios
        public static string CharactersBiosFileName = "character_bios.txt";
        public static string CharactersBiosFilePath;

        // Narrative file
        public static string GeneratedNarrativeFileName = "generated_narrative.txt";
        public static string GeneratedNarrativeFilePath;

        // Dialogue file
        public static string GeneratedDialogueFileName = "generated_dialogue.txt";
        public static string GeneratedDialogueFilePath;

        // Cast block file
        public static string GeneratedCastBlockFileName = "generated_cast_block.txt";
        public static string GeneratedCastBlockFilePath;

        // Unique logs file
        public static string DeduplicatedLogsFileName = "deduplicated_logs.txt";
        public static string DeduplicatedLogsFilePath;

        // Post filtering logs file
        public static string PostFilteringLogsFileName = "post_filtering_logs.txt";
        public static string PostFilteringLogsFilePath;

        // Final sifted logs file
        public static string FinalSiftedLogsFileName = "final_sifted_logs.txt";
        public static string FinalSiftedLogsFilePath;

        // Final sifted logs file
        public static string FinalSiftedFullLogsFileName = "final_sifted_full_logs.txt";
        public static string FinalSiftedFullLogsFilePath;

        // Reference sifting debug file
        public static string ReferenceSiftingDebugFileName = "reference_sifting_debug.txt";
        public static string ReferenceSiftingDebugFilePath;

        // Reference sifting output file
        public static string ReferenceSiftingFullLogsFileName = "reference_sifting_full_logs.txt";
        public static string ReferenceSiftingFullLogsFilePath;

        public static void RefreshLogFolderPath(string newLogFolderPath)
        {
            LoggingFolder = newLogFolderPath;
            LogFilePath = System.IO.Path.Combine(LoggingFolder, LogFileName);

            CharactersBiosFilePath = System.IO.Path.Combine(LoggingFolder, CharactersBiosFileName);

            GeneratedNarrativeFilePath = System.IO.Path.Combine(LoggingFolder, GeneratedNarrativeFileName);
            GeneratedDialogueFilePath = System.IO.Path.Combine(LoggingFolder, GeneratedDialogueFileName);
            GeneratedCastBlockFilePath = System.IO.Path.Combine(LoggingFolder, GeneratedCastBlockFileName);

            DeduplicatedLogsFilePath = System.IO.Path.Combine(LoggingFolder, DeduplicatedLogsFileName);
            PostFilteringLogsFilePath = System.IO.Path.Combine(LoggingFolder, PostFilteringLogsFileName);

            FinalSiftedLogsFilePath = System.IO.Path.Combine(LoggingFolder, FinalSiftedLogsFileName);
            FinalSiftedFullLogsFilePath = System.IO.Path.Combine(LoggingFolder, FinalSiftedFullLogsFileName);

            ReferenceSiftingDebugFilePath = System.IO.Path.Combine(LoggingFolder, ReferenceSiftingDebugFileName);
            ReferenceSiftingFullLogsFilePath = System.IO.Path.Combine(LoggingFolder, ReferenceSiftingFullLogsFileName);

        }
    }
}
