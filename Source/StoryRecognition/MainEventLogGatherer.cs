
// ENABLE LOGS HERE
#define ENABLE_BATTLE_LOGS
#define ENABLE_SOCIAL_LOGS
#define ENABLE_ARCHIVE_LOGS
#define ENABLE_HEALTH_LOGS
#define ENABLE_JOB_LOGS

#define ENABLE_VISIBILITY_TAGS

// ENABLE DEMO HERE
//#define ENABLE_DEMO
#define ENABLE_DEMO_TESTING
#define ENABLE_SUPPORT
#define ENABLE_SIFTING_CHANNELS_TESTING


using HarmonyLib;
using HugsLib;
using HugsLib.Utils;
using RimWorld;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using UnityEngine;
using Verse;
using Verse.AI;
using static System.Net.Mime.MediaTypeNames;
using static System.Net.WebRequestMethods;

namespace StoryRecognition
{
    public class MainEventLogGatherer : ModBase
    {
        // Variables to write logs to file
        static string logFilePath;
 
        // Auxiliary variables (health effects log)
        static bool IsMapLoaded = false;

        // Auxiliary variables (combat log)
        static int battleStartTimestamp;
        static IntVec3 battlePosition;
        static Battle battleRef;
        static bool timerStarted;
        static int lastBattleEntryTimestamp;


        // #2 Pilot Study auxiliary variables
        static float startingTimeInSeconds = 0; 
        static int playTimeInMinutes = 10;
        static bool hasAskedForNarrative = false;

        // Python bridge
        PythonBridge pythonBridge;

        // Story support
        DialogueManager dialogueManager;
        SpeechBubbleManager speechBubbleManager;

#if ENABLE_SUPPORT
        private const int DialogueCheckIntervalTicks = 15 * 60; // 1 second = 60 ticks, so 15 seconds = 900 ticks
        private int nextDialogueCheck = 0;
#endif 
        public override string ModIdentifier => "StoryRecognition";


        public override void MapLoaded(Map map)
        {
            base.MapLoaded(map);

            InitializeModSetup();

        }

        public override void Tick(int currentTick)
        {
            base.Tick(currentTick);

            if (IsMapLoaded == false)
            {
                // Give some buffer time before activating bools
                if (currentTick > 10)
                {
                    IsMapLoaded = true;

                    // Evaluation auxiliary variable
                    startingTimeInSeconds = Time.time;
                }
            }

#if ENABLE_BATTLE_LOGS
            // Needed to define name for battle after it has finished
            CheckBattleEnd();
#endif

#if ENABLE_SUPPORT
            //if (currentTick % DialogueCheckIntervalTicks == 0)
            //    dialogueManager.TryTriggerProximityDialogue();


            // Not using Time.time because it still runs when the game is paused,
            // which can lead to multiple dialogues being triggered in a row when the player unpauses.
            if (Find.TickManager.TicksGame >= nextDialogueCheck)
            {
                dialogueManager.TryTriggerProximityDialogue();
                nextDialogueCheck = Find.TickManager.TicksGame + DialogueCheckIntervalTicks;
            }

#endif
        }


        public override void FixedUpdate()
        {
            Support10MinuteSession();
        }

        // Trigger HUGS hotkey logic here
        public override void OnGUI()
        {
            base.OnGUI();

            // Key press to get best narrative
            Event e = Event.current;

#if ENABLE_DEMO
            // Runs the dendrogram explorer (Python) for demo purposes
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F8)
            {
                Messages.Message(new Message("[IGN_P] F8 pressed, calling dendrogram explorer...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(
                    pythonBridge.StartPythonCoroutine(logFilePath, logFolder, GeneralUtils.PythonMode.FullDemo));
            }
            // Runs the dendrogram explorer (Python) for demo purposes
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.End)
            {
                Messages.Message(new Message("[IGN_P] F7 pressed, 'Blood in the Potato Rows'...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(
                    pythonBridge.StartPythonCoroutine(logFilePath, logFolder, GeneralUtils.PythonMode.FullDemo));
            }
#endif
#if ENABLE_DEMO_TESTING
            // 
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F9)
            {
                Messages.Message(new Message("[IGN_P] F9 pressed, selecting and processing...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(
                    pythonBridge.StartPythonCoroutine(GlobalUtils.LogFilePath, GeneralUtils.PythonMode.PreprocessAndSelect));


            }
            // Preprocess and selection process only for dialogue logs
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F10)
            {
                Messages.Message(new Message("[IGN_P] F10 pressed, selecting and preprocessing dialogue only...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                string dialogueLogFilePath = GlobalUtils.DialogueLogsFilePath;

                CoroutineRunner.Instance.StartCoroutine(
                    pythonBridge.StartPythonCoroutine(dialogueLogFilePath, GeneralUtils.PythonMode.PreprocessAndSelect));
            }

            // Preprocess and selection process only for dialogue logs
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.X)
            {
                Messages.Message(new Message("[IGN_P] X pressed, selecting and preprocessing dialogue only...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(
                  pythonBridge.StartPythonCoroutine(
                      GlobalUtils.FormattedEventLogsFilePath,
                      GeneralUtils.PythonMode.ReferenceSifting,
                      referenceFilePath: GlobalUtils.DialogueLogsFilePath,
                      targetReferenceCount: 3 // will be 6 logs
                  ));

            }

            // Preprocess and selection process only for dialogue logs
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.B)
            {
                Messages.Message(new Message("[IGN_P] B pressed, merging only...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(
                    SiftingChannelsUtils.SiftLogsCoroutine(
                        GlobalUtils.ReferenceSiftingFullLogsFilePath,
                        GlobalUtils.SiftedFullLogsFilePath,
                        GlobalUtils.SiftingChannelsShortLogsFilePath,
                        SiftingChannelsUtils.SortOrder.OldestFirst
                ));

            }

            // Preprocess and selection process only for dialogue logs
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.N)
            {
                Messages.Message(new Message("[IGN_P] N narrative...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(GlobalUtils.SiftingChannelsShortLogsFilePath, GeneralUtils.PythonMode.GenerateFromLogs, "narrative"));
            }

            // Preprocess and selection process only for dialogue logs
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.M)
            {
                Messages.Message(new Message("[IGN_P] M narrative from dialogue...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(GlobalUtils.GeneratedNarrativeFilePath, GeneralUtils.PythonMode.GenerateFromNarrative, "dialogue"));
            }
#endif

#if ENABLE_SUPPORT
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.LeftControl)
            {
                Messages.Message(new Message("[IGN_P] LeftControl pressed, generating narrative from logs...",
                                        MessageTypeDefOf.NegativeHealthEvent));


                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(GlobalUtils.SiftedShortLogsFilePath, GeneralUtils.PythonMode.GenerateFromLogs, "narrative"));

            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.LeftAlt)
            {
                Messages.Message(new Message("[IGN_P] LeftAlt pressed, generating dialogue from logs...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(GlobalUtils.SiftedShortLogsFilePath, GeneralUtils.PythonMode.GenerateFromLogs, "dialogue"));
            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.P)
            {
                Messages.Message(new Message("[IGN_P] P pressed, generating dialogue from narrative...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(logFilePath, GeneralUtils.PythonMode.GenerateFromNarrative, "dialogue"));

            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.L)
            {
                Messages.Message(new Message("[IGN_P] L pressed, loading dialogue...",
                                        MessageTypeDefOf.NegativeHealthEvent));


                // Parse the dialogue lines into the in-memory cache once, right after
                // they're written to disk — DialogueManager.TryShowDialogue (H-key handler,
                // proximity trigger, etc.) then just reads from memory, no per-call file I/O.
                dialogueManager.LoadDialogueFromFile(Path.Combine(GlobalUtils.LoggingFolder, "dialogue_file.txt"));

            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.K)
            {
                Messages.Message(new Message("[IGN_P] K pressed, showing available dialogue...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                Current.Game.GetComponent<DialogueManager>().PrintAllKnowledge();
            }
#endif
        }

        public override void WorldLoaded()
        {
            base.WorldLoaded();
        }

        private void Support10MinuteSession()
        {
            if (hasAskedForNarrative == false)
            {
                float elapsedTimeInSeconds = Time.time - startingTimeInSeconds;
                if (elapsedTimeInSeconds >= playTimeInMinutes * 60)
                {
                    hasAskedForNarrative = true;
                    Messages.Message(new Message($"[IGN_P] {playTimeInMinutes} minutes have passed, story support beginning...",
                                            MessageTypeDefOf.NegativeHealthEvent));
                  
                }
            }
        }

        /// <summary>
        /// Screen-space visibility check for a world position — used to tag each log
        /// entry as [V]/[NV] depending on whether the player could actually see it happen.
        /// </summary>
        public static bool IsOnScreen(IntVec3 worldPos)
        {

            Camera cam = Find.Camera;
            Vector3 screenPos = cam.WorldToScreenPoint(worldPos.ToVector3());

            return
                screenPos.z > 0 &&
                screenPos.x >= 0 &&
                screenPos.x <= Screen.width &&
                screenPos.y >= 0 &&
                screenPos.y <= Screen.height;
        }

        /// <summary>
        /// Extracts the numeric/ID portion of a Verse load ID like "Battle_123" or
        /// "Hediff_456" — i.e. everything after the first underscore.
        /// </summary>
        /// <remarks>
        /// BUGFIX: call sites previously did `GetUniqueLoadID().Split('_')[1]`
        /// directly, which throws IndexOutOfRangeException (silently dropping that
        /// log entry, since these run inside Harmony postfixes with no surrounding
        /// try/catch) if the load ID doesn't contain an underscore. Falls back to
        /// the full load ID if the expected format isn't present, so a log entry is
        /// still produced (with a slightly odd-looking ID) instead of being lost.
        /// </remarks>
        private static string ExtractLoadIdSuffix(string uniqueLoadID)
        {
            if (string.IsNullOrEmpty(uniqueLoadID))
                return "UNKNOWN";

            string[] parts = uniqueLoadID.Split('_');

            if (parts.Length< 2)
            {
                Log.Warning($"[MainEventLogGatherer] Unexpected load ID format (no underscore): {uniqueLoadID}");
                return uniqueLoadID;
            }

            return parts[1];
        }

#if ENABLE_DEMO
        /// <summary>
        /// Prevents the player from speeding up time beyond Normal — used to keep event
        /// pacing consistent for story capture.
        /// </summary>
        [HarmonyPatch(typeof(TickManager), nameof(TickManager.CurTimeSpeed), MethodType.Setter)]
        public static class TickManager_CurTimeSpeed_Cap_Patch
        {
            static void Postfix(TickManager __instance)
            {
                if (__instance.CurTimeSpeed > TimeSpeed.Normal)
                {
                    __instance.CurTimeSpeed = TimeSpeed.Normal;
                }
            }
        }
#endif

        /// <summary>
        /// Clean-up
        /// </summary>
        #region
        [HarmonyPatch(typeof(GenScene), nameof(GenScene.GoToMainMenu))]
        public static class GenScene_Post_GoToMainMenu_Patch
        {
            static void Postfix()
            {
                // Map has been unloaded <-> went back to main menu
                if(IsMapLoaded == true)
                {
                    IsMapLoaded = false;
                }
            }
        }
        #endregion

        /// <summary>
        /// Initialization
        /// </summary>
        #region

        /// <summary>Creates the per-session log folder/file (dated for normal runs, or a fixed demo folder under ENABLE_DEMO) and clears it.</summary>
        private void SetupFilePaths()
        {

            // Define path for file which stores all events
            string date = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");

#if ENABLE_DEMO
                GlobalUtils.LogFolder = Path.Combine(GenFilePaths.SaveDataFolderPath, $"DEMOLogs", date);
#else

#if ENABLE_SIFTING_CHANNELS_TESTING
            GlobalUtils.LoggingFolder = "C:\\GitRepos\\Sifting_Support_Python\\Test Scenarios\\SiftingChannels\\100PercentAC_OLD";

#else
            GlobalUtils.LogFolder = Path.Combine(GenFilePaths.SaveDataFolderPath, $"SipportLogs", date);
#endif

#endif

            GlobalUtils.RefreshLogFolderPath(GlobalUtils.LoggingFolder);

            // Create a directory for the event logs
            Directory.CreateDirectory(GlobalUtils.LoggingFolder);
            Directory.CreateDirectory(Path.GetDirectoryName(GlobalUtils.LogFilePath));
            System.IO.File.WriteAllText(GlobalUtils.LogFilePath, "");  // Creates an empty file

            // Characters bios
            Directory.CreateDirectory(Path.GetDirectoryName(GlobalUtils.CharactersBiosFilePath));
            string bioInfo = $"Player's colony name: {Faction.OfPlayer.Name}\n\n" + ColonistsInfoUtils.GetCurrentColonistsFullInfo();
            System.IO.File.WriteAllText(GlobalUtils.CharactersBiosFilePath, bioInfo);
        }

        /// <summary>Resets per-session state and constructs the pipeline components (NarrativeGenerator, PythonBridge) for a newly loaded map.</summary>
        private void InitializeModSetup()
        {
            IsMapLoaded = false;

            // For evaluation only
            hasAskedForNarrative = false;
            startingTimeInSeconds = 0;

            // For demo only
            pythonBridge = new PythonBridge();

            SetupFilePaths();

            // At least one of the two pawns must have a cached line available
            dialogueManager = Current.Game.GetComponent<DialogueManager>();
            speechBubbleManager = Current.Game.GetComponent<SpeechBubbleManager>();

            dialogueManager.ConnectToSpeechBubbleManager(speechBubbleManager);
        }
#endregion

        /// <summary>
        /// Sending logs to files
        /// </summary>
        /// 
        #region

        /// <summary>Prepends the V./NV. visibility prefix (if enabled) and queues the log line to be appended to the current session's log file.</summary>
        public static void LogTagProcessingAndStoring(string log, bool isVisible, string filePath = "")
        {
#if ENABLE_VISIBILITY_TAGS
            string visibilityTag = isVisible ? "V._" : "NV._";

            log = visibilityTag + log;
#endif
            if(filePath == "")
            {
                StoreLogInFileAsync(log, GlobalUtils.LogFilePath);
            }
            else
            {
                StoreLogInFileAsync(log, filePath);
            }
        }

        /// <summary>Fire-and-forget append of a single log line via the shared CoroutineRunner.</summary>
        private static void StoreLogInFileAsync(string info, string _logFilePath)
        {
            CoroutineRunner.Instance.StartCoroutine(GeneralUtils.WriteToFileCoroutine(_logFilePath, info + "\n"));

        }
        #endregion

#if ENABLE_BATTLE_LOGS
        /// <summary>
        /// Battle Logs
        /// </summary>
        #region

        /// <summary>
        /// Once a battle has been quiet for 5000 ticks, finalizes it: writes a single
        /// summary "Battle" log entry using RimWorld's generated battle name, and resets
        /// the battle-tracking state for the next one.
        /// </summary>
        private void CheckBattleEnd()
        {
            if (timerStarted)
            {
                // Check if battle has ended (5000 ticks after last battle entry -> defined by code)
                if (Find.TickManager.TicksAbs - lastBattleEntryTimestamp > 5000)
                {
                    timerStarted = false;

                    // Initial participating things
                    IEnumerable<Thing> participatingThings = battleRef.Entries[0].GetConcerns();
                    List<string> participatingThingsIDsList = participatingThings.Select(t => t.ThingID).ToList();

                    // Give name to battle 
                    string battleInfo = $"CL_Timestamp_{battleStartTimestamp}_Location_{battlePosition}_ID_B{ExtractLoadIdSuffix(battleRef.GetUniqueLoadID())}_Actors_{participatingThingsIDsList.Join()}_FullInfo_Battle: {battleRef.GetName()}";
                    LogTagProcessingAndStoring(battleInfo, IsOnScreen(battlePosition));

                   // Reset auxiliary variables
                    lastBattleEntryTimestamp = 0;
                    battleRef = null;
                    battleStartTimestamp = 0;
                    battlePosition = IntVec3.Zero;
                }

            }
        }

        // Register battle entries
        [HarmonyPatch(typeof(Battle), nameof(Battle.Add))]
        public static class Battle_Post_Add_Patch
        {
            static void Postfix(LogEntry entry, Battle __instance)
            {
                if (__instance.Entries.Count == 1)
                {
                    timerStarted = true;

                    battleStartTimestamp = entry.Timestamp - 1; // timestamp is first entry less one tick
                    battlePosition = entry.GetConcerns().First<Thing>().Position;
                    battleRef = __instance;
                }

                // Everytime we add a new entry, we update this time
                lastBattleEntryTimestamp = entry.Timestamp;

                // Fetch things (pawns) which are involved in the battle log entry
                IEnumerable<Thing> participatingThings = entry.GetConcerns();
                List<string> participatingThingsIDsList = participatingThings.Select(t => t.ThingID).ToList();

                if (participatingThings.Count() != 0)
                {
                    IntVec3 battleLogEntryPosition = participatingThings.First<Thing>().Position;

                    // The first line does not log without a participating pawn
                    string info = $"CL_Timestamp_{entry.Timestamp}_Location_{battleLogEntryPosition}_ID_b{entry.LogID}_Actors_{participatingThingsIDsList.Join()}_FullInfo_{entry.ToGameStringFromPOV(participatingThings.First() as Pawn)}";
                    LogTagProcessingAndStoring(info, IsOnScreen(battleLogEntryPosition));

                }
                else
                {
                    Log.Warning("[IGN_P] SOMETHING WENT WRONG! ANIMAL SOLO LOG MOST LIKELY");
                }
            }
        }

        #endregion
#endif

#if ENABLE_SOCIAL_LOGS
        /// <summary>
        /// Social Logs
        /// </summary>
        #region

        // Register social logs
        [HarmonyPatch(typeof(PlayLog), nameof(PlayLog.Add))]
        public static class PlayLog_Post_Add_Patch
        {
            static void Postfix(LogEntry entry, PlayLog __instance)
            {
                if (entry != null)
                {
                    string briefInteractionString = entry.ToString();

                    // Fetch things (pawns) which are involved in the social log entry
                    IEnumerable<Thing> participatingThings = entry.GetConcerns();
                    List<string> participatingThingsIDsList = participatingThings.Select(t => t.ThingID).ToList();


                    if (participatingThings.Count() != 0)
                    {
                        IntVec3 location = participatingThings.First<Thing>().Position;
                        

                        string info = $"SL_Timestamp_{entry.Timestamp}_Location_{location}_ID_S{entry.LogID}_Actors_{participatingThingsIDsList.Join()}_FullInfo_{entry.ToGameStringFromPOV(participatingThings.First() as Pawn)}";
                        LogTagProcessingAndStoring(info, IsOnScreen(location));
                    }
                    else
                    {
                        Log.Warning("[IGN_P] SOMETHING WENT WRONG! SOCIAL LOG");
                    }
                }
            }
        }
        #endregion
#endif

#if ENABLE_ARCHIVE_LOGS
        /// <summary>
        /// Archives/Letter Logs
        /// </summary>
        #region

        // Register archives/letters (events)
        [HarmonyPatch(typeof(Archive), nameof(Archive.Add))]
        public static class Archive_Post_Add_Patch
        {
            static void Postfix(IArchivable archivable, Archive __instance)
            {
                if (archivable != null)
                {
                    // So we don't create an endless loop of retelling
                    if(archivable.ArchivedLabel.Contains("Latest Story") ||
                            archivable.ArchivedTooltip.Contains("@"))
                    {
                        return;
                    }

                    int timestamp = Find.TickManager.TicksAbs - Find.TickManager.TicksGame + archivable.CreatedTicksGame;
                    IntVec3 location = new IntVec3(0, 0, 0);
                    List<Thing> participatingThings = new List<Thing>();
                    List<string> participatingThingsIDsList = new List<string>();


                    if (archivable.LookTargets != null && archivable.LookTargets.PrimaryTarget.Cell != null)
                    {
                        location = archivable.LookTargets.PrimaryTarget.Cell;

                        // Try to get participating things
                        participatingThings = archivable.LookTargets.targets
                                                            .Select(item => item.Thing)
                                                            .Where(item => item != null)
                                                            .ToList();
                    }

                    // If the event does not have participants, mention this in the log
                    if(participatingThings.Count == 0)
                    {
                        participatingThingsIDsList.Add("NoSpecifiedActor");
                    }
                    else
                    {
                        participatingThingsIDsList = participatingThings.Select(t => t.ThingID).ToList();

                    }

                    string info = $"ARC_Timestamp_{timestamp}_Location_{location}_ID_L{ExtractLoadIdSuffix(archivable.GetUniqueLoadID())}_Actors_{participatingThingsIDsList.Join()}_FullInfo_{archivable.ArchivedTooltip}";
                    LogTagProcessingAndStoring(info, IsOnScreen(location));

                }
            }
        }
        #endregion
#endif

#if ENABLE_HEALTH_LOGS
        /// <summary>
        /// Health Logs
        /// </summary>
        #region


        // Register health logs (adding health effects)
        [HarmonyPatch(typeof(HediffSet), nameof(HediffSet.AddDirect))]
        public static class HediffSet_Post_AddHediff_Patch
        {
            static void Postfix(HediffSet __instance)
            {

                if (IsMapLoaded == false)
                {
                    return;
                }

                // BUGFIX: .Last<Hediff>() throws InvalidOperationException on an
                // empty sequence.
                if (__instance.hediffs == null || __instance.hediffs.Count == 0)
                {
                    return;
                }

                Pawn affectedPawn = __instance.pawn;
                Hediff lastHediff = __instance.hediffs.Last<Hediff>();

                if (lastHediff != null && affectedPawn != null)
                {
                    IntVec3 location = affectedPawn.Position;

                    // Invalid, world has not loaded properly yet
                    if (location == new IntVec3(-1000, -1000, -1000))
                    {
                        return;
                    }

                    int timestamp = Find.TickManager.TicksAbs - lastHediff.ageTicks;
                    string pawnName = "NO_NAME";
                    string actorName = "NO_NAME";

                    // If it's a character
                    if (affectedPawn.Name != null)
                    {
                        pawnName = affectedPawn.Name.ToStringShort;
                        actorName = pawnName;
                    }
                    else
                    {
                        actorName = affectedPawn.ThingID.Replace("_", "");
                        pawnName = $"A(n) {affectedPawn.Label}";
                    }

                    string info = "";

                    // God knows why but downed/dead pawns don't have parts...
                    if (lastHediff.Part == null)
                    {
                        info = $"HP_Timestamp_{timestamp}_Location_{location}_ID_H{lastHediff.loadID}_Actors_{actorName}_FullInfo_{pawnName} was afflicted with (a) {lastHediff.Label}";
                    }
                    else
                    {
                        info = $"HP_Timestamp_{timestamp}_Location_{location}_ID_H{lastHediff.loadID}_Actors_{actorName}_FullInfo_{pawnName} was afflicted with (a) {lastHediff.Label} ({lastHediff.Part.Label})";
                    }

                    LogTagProcessingAndStoring(info, IsOnScreen(location));

                }

            }

        }

        // Register health logs (removing health effects)
        [HarmonyPatch(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.RemoveHediff))]
        public static class Pawn_HealthTracker_Post_RemoveHediff_Patch
        {
            static void Postfix(Hediff hediff)
            {
                if (IsMapLoaded == false || hediff == null || hediff.Part == null)
                {
                    return;
                }

                Pawn affectedPawn = hediff.pawn;

                if (hediff != null && affectedPawn != null)
                {
                    int timestamp = Find.TickManager.TicksAbs;
                    IntVec3 location = affectedPawn.Position;
                    string pawnName = "NO_NAME";
                    string actorName = "NO_NAME";

                    // If it's a character
                    if (affectedPawn.Name != null)
                    {
                        pawnName = affectedPawn.Name.ToStringShort;
                        actorName = pawnName;
                    }
                    else
                    {
                        actorName = affectedPawn.ThingID.Replace("_", "");
                        pawnName = $"A(n) {affectedPawn.Label}";
                    }


                    // The first line does not log without a participating pawn
                    string info = $"HP_Timestamp_{timestamp}_Location_{location}_ID_H{hediff.loadID}_Actors_{actorName}_FullInfo_{pawnName} healed from (a) {hediff.Label} ({hediff.Part.Label})";
                    LogTagProcessingAndStoring(info, IsOnScreen(location));


                }

            }

        }
        #endregion
#endif

#if ENABLE_JOB_LOGS
        /// <summary>
        /// Job Logs
        /// </summary>
        #region

        // Register job logs
        [HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.EndCurrentJob))]
        public static class Pawn_JobTracker_Post_EndCurrentJob_Patch
        {
            static void Prefix(Pawn_JobTracker __instance)
            {
                int timestamp = Find.TickManager.TicksAbs;

                Pawn affectedPawn = __instance.curDriver.pawn;
                string pawnName = "NO_NAME";
                string actorID = "NO_NAME";

                // If it's a character
                if (affectedPawn.Name != null)
                {
                    pawnName = affectedPawn.Name.ToStringShort;
                    actorID = affectedPawn.ThingID.Replace("_", "");
                }
                else
                {
                    actorID = affectedPawn.ThingID.Replace("_", "");
                    pawnName = $"A(n) {affectedPawn.Label}";           
                }

                // Verification to ensure we don't get the "LabelNoCount on Corpse while Bugged" bug
                try
                {
                    string report = __instance.curJob.GetReport(affectedPawn);
                    string info = $"JOB_Timestamp_{timestamp}_Location_{affectedPawn.Position}_ID_J{ExtractLoadIdSuffix(__instance.curJob.GetUniqueLoadID())}_Actors_{actorID}_FullInfo_{pawnName} {report}";
                    LogTagProcessingAndStoring(info, IsOnScreen(affectedPawn.Position));
                }
                catch (Exception ex)
                {
                    Log.Message(ex);
                    return;
                }

            }

        }
        #endregion
#endif
    }
}
