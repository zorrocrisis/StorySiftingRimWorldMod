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
        public static string LogFilePath = System.IO.Path.Combine(LoggingFolder, LogFileName);

        // Characters' Bios
        public static string CharactersBiosFileName = "character_bios.txt";
        public static string CharactersBiosFilePath = System.IO.Path.Combine(LoggingFolder, CharactersBiosFileName);

        // Narrative file
        public static string GeneratedNarrativeFileName = "generated_narrative.txt";
        public static string GeneratedNarrativeFilePath = System.IO.Path.Combine(LoggingFolder, GeneratedNarrativeFileName);

        // Dialogue file
        public static string GeneratedDialogueFileName = "generated_dialogue.txt";
        public static string GeneratedDialogueFilePath = System.IO.Path.Combine(LoggingFolder, GeneratedDialogueFileName);

        // Cast block file
        public static string GeneratedCastBlockFileName = "generated_cast_block.txt";
        public static string GeneratedCastBlockFilePath = System.IO.Path.Combine(LoggingFolder, GeneratedCastBlockFileName);

        // Unique logs file
        public static string DeduplicatedLogsFileName = "deduplicated_logs.txt";
        public static string DeduplicatedLogsFilePath = System.IO.Path.Combine(LoggingFolder, DeduplicatedLogsFileName);

        // Post filtering logs file
        public static string PostFilteringLogsFileName = "post_filtering_logs.txt";
        public static string PostFilteringLogsFilePath = System.IO.Path.Combine(LoggingFolder, PostFilteringLogsFileName);

        // Final sifted logs file
        public static string FinalSiftedLogsFileName = "final_sifted_logs.txt";
        public static string FinalSiftedLogsFilePath = System.IO.Path.Combine(LoggingFolder, FinalSiftedLogsFileName);

        // Reference sifting output file
        public static string ReferenceSiftingFileName = "reference_sifting_output.txt";
        public static string ReferenceSiftingFilePath = System.IO.Path.Combine(LoggingFolder, ReferenceSiftingFileName);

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

            ReferenceSiftingFilePath = System.IO.Path.Combine(LoggingFolder, ReferenceSiftingFileName);
        }
    }
}
