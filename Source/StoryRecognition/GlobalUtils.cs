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

        // Utterances 
        public static string UtterancesFilePath = System.IO.Path.Combine(Application.streamingAssetsPath, "Utterances", "utterances.txt");

        public static string LoggingFolder;

        // Log events
        public static string LogFileName = "event_logs.txt";
        public static string LogFilePath;

        // Log events
        public static string FormattedEventLogsFileName = "formatted_event_logs.txt";
        public static string FormattedEventLogsFilePath;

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


        // Final sifted full logs file
        public static string SiftedFullLogsFileName = "sifted_full_logs.txt";
        public static string SiftedFullLogsFilePath;

        // Final sifted short logs file
        public static string SiftedShortLogsFileName = "sifted_short_logs.txt";
        public static string SiftedShortLogsFilePath;

        // Unique logs file
        public static string DeduplicatedLogsFileName = "deduplicated_logs.txt";
        public static string DeduplicatedLogsFilePath;

        // Reference sifting debug file
        public static string ReferenceSiftingDebugFileName = "reference_sifting_debug.txt";
        public static string ReferenceSiftingDebugFilePath;

        // Reference sifting output file
        public static string ReferenceSiftingFullLogsFileName = "reference_sifting_full_logs.txt";
        public static string ReferenceSiftingFullLogsFilePath;

        // Dialogue file
        public static string DialogueLogsFileName = "dialogue_logs.txt";
        public static string DialogueLogsFilePath;

        // Dialogue file
        public static string MergeOfSiftingChannelsFileName = "sifting_channels_merge.txt";
        public static string MergeOfSiftingChannelsFilePath;


        // Dual sifting channel short logs output
        public static string SiftingChannelsShortLogsOutputFileName = "sifting_channels_short_output.txt";
        public static string SiftingChannelsShortLogsFilePath;

        public static void RefreshLogFolderPath(string newLogFolderPath)
        {
            LoggingFolder = newLogFolderPath;
            LogFilePath = System.IO.Path.Combine(LoggingFolder, LogFileName);

            FormattedEventLogsFilePath = System.IO.Path.Combine(LoggingFolder, FormattedEventLogsFileName);

            CharactersBiosFilePath = System.IO.Path.Combine(LoggingFolder, CharactersBiosFileName);

            GeneratedNarrativeFilePath = System.IO.Path.Combine(LoggingFolder, GeneratedNarrativeFileName);
            GeneratedDialogueFilePath = System.IO.Path.Combine(LoggingFolder, GeneratedDialogueFileName);
            GeneratedCastBlockFilePath = System.IO.Path.Combine(LoggingFolder, GeneratedCastBlockFileName);

            SiftedFullLogsFilePath = System.IO.Path.Combine(LoggingFolder, SiftedFullLogsFileName);
            SiftedShortLogsFilePath = System.IO.Path.Combine(LoggingFolder, SiftedShortLogsFileName);

            DeduplicatedLogsFilePath = System.IO.Path.Combine(LoggingFolder, DeduplicatedLogsFileName);

            ReferenceSiftingDebugFilePath = System.IO.Path.Combine(LoggingFolder, ReferenceSiftingDebugFileName);
            ReferenceSiftingFullLogsFilePath = System.IO.Path.Combine(LoggingFolder, ReferenceSiftingFullLogsFileName);

            DialogueLogsFilePath = System.IO.Path.Combine(LoggingFolder, DialogueLogsFileName);

            MergeOfSiftingChannelsFilePath = System.IO.Path.Combine(LoggingFolder, MergeOfSiftingChannelsFileName);

            SiftingChannelsShortLogsFilePath = System.IO.Path.Combine(LoggingFolder, SiftingChannelsShortLogsOutputFileName);

        }
    }
}
