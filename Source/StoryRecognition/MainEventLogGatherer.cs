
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

namespace StoryRecognition
{
    public class MainEventLogGatherer : ModBase
    {
        // Variables to write logs to file
        string fileName;
        static string logFilePath;
        static string logFolder;

        // Auxiliary variables (health effects log)
        static bool IsMapLoaded = false;

        // Auxiliary variables (combat log)
        static int battleStartTimestamp;
        static IntVec3 battlePosition;
        static Battle battleRef;
        static bool timerStarted;
        static int lastBattleEntryTimestamp;

        // Pipeline variables
        NarrativeGenerator narrativeGenerator;

        // #2 Pilot Study auxiliary variables
        static float startingTimeInSeconds = 0; 
        static int playTimeInMinutes = 10;
        static bool hasAskedForNarrative = false;

        // Python bridge
        PythonBridge pythonBridge;

#if ENABLE_SUPPORT
        private const int DialogueCheckIntervalTicks = 250; // ~4 sec at normal speed
#endif 
        public override string ModIdentifier => "StoryRecognition";

        public override void MapLoaded(Map map)
        {
            base.MapLoaded(map);

            InitializeAuxiliaryVariables();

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
            if (currentTick % DialogueCheckIntervalTicks == 0)
                TryTriggerProximityDialogue();
#endif
        }


        public override void FixedUpdate()
        {
            #if !ENABLE_DEMO
            Evaluation10MinuteScenario();
            #endif
        }

        // Trigger HUGS hotkey logic here
        public override void OnGUI()
        {
            base.OnGUI();

            // Key press to get best narrative
            Event e = Event.current;

#if !ENABLE_DEMO
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F10)
            {
                Messages.Message(new Message("[IGN_P] F10 pressed, wait a few seconds for blue notification...",
                                        MessageTypeDefOf.NegativeHealthEvent));


                CoroutineRunner.Instance.StartCoroutine(
                    narrativeGenerator.GenerateNarrativeContentCoroutine(logFilePath, logFolder, visibilityTag: true, countTag: true, dialogue_only: false));
            }
#endif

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
                    pythonBridge.StartPythonCoroutine(logFilePath, logFolder, GeneralUtils.PythonMode.FullDemo,hardcodedStory: true));
            }
#endif
#if ENABLE_DEMO_TESTING
            // Runs the dendrogram explorer (Python) for demo purposes
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F9)
            {
                Messages.Message(new Message("[IGN_P] F9 pressed, selecting and processing...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(
                    pythonBridge.StartPythonCoroutine(logFilePath, logFolder, GeneralUtils.PythonMode.PreprocessAndSelect));
            }
            // Runs the dendrogram explorer (Python) for demo purposes
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F10)
            {
                Messages.Message(new Message("[IGN_P] F10 pressed, preprocessing...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(
                    pythonBridge.StartPythonCoroutine(logFilePath, logFolder, GeneralUtils.PythonMode.Preprocess));
            }
#endif

#if ENABLE_SUPPORT
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.LeftControl)
            {
                Messages.Message(new Message("[IGN_P] LeftControl pressed, generating narrative from logs...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(logFilePath, logFolder, GeneralUtils.PythonMode.GenerateFromLogs, "narrative"));
            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.LeftAlt)
            {
                Messages.Message(new Message("[IGN_P] LeftAlt pressed, generating dialogue from logs...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(logFilePath, logFolder, GeneralUtils.PythonMode.GenerateFromLogs, "dialogue"));
            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.RightAlt)
            {
                Messages.Message(new Message("[IGN_P] RightAlt pressed, generating dialogue from narrative...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(logFilePath, logFolder, GeneralUtils.PythonMode.GenerateFromNarrative, "dialogue"));
            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.L)
            {
                Messages.Message(new Message("[IGN_P] L pressed, loading dialogue...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                // Parse the dialogue lines into the in-memory cache once, right after
                // they're written to disk — DialogueManager.TryShowDialogue (H-key handler,
                // proximity trigger, etc.) then just reads from memory, no per-call file I/O.
                DialogueManager.LoadFromFile(Path.Combine(logFolder, "dialogue_file.txt"));
            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.H)
            {
                Messages.Message(new Message("[IGN_P] H pressed, trying bubble...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                Pawn somePawn = Find.ColonistBar.GetColonistsInOrder().RandomElement<Pawn>();

                if (somePawn == null || !DialogueManager.TryShowDialogue(somePawn))
                {
                    Messages.Message(new Message("[IGN_P] No dialogue available for that colonist.",
                        MessageTypeDefOf.NegativeHealthEvent));
                }
            }
#endif
        }

        public override void WorldLoaded()
        {
            base.WorldLoaded();
        }

        /// <summary>
        /// Fires one dialogue bubble per interval when two non-downed, non-dead colonists
        /// on the same map are near each other and at least one has a cached line waiting.
        /// </summary>
        private void TryTriggerProximityDialogue()
        {
            List<Pawn> colonists = Find.ColonistBar.GetColonistsInOrder();

            for (int i = 0; i < colonists.Count; i++)
            {
                for (int j = i + 1; j < colonists.Count; j++)
                {
                    Pawn a = colonists[i], b = colonists[j];
                    if (a == null || b == null || a.Dead || b.Dead || a.Downed || b.Downed) continue;
                    if (!a.Spawned || !b.Spawned || a.Map != b.Map) continue;
                    if (a.Position.DistanceTo(b.Position) > 4f) continue;

                    if (DialogueManager.TryShowDialogue(a)) return; // one bubble per check, avoid spam
                    if (DialogueManager.TryShowDialogue(b)) return;
                }
            }
        }

        /// <summary>Legacy evaluation-mode trigger: fires the narrative pipeline automatically after playTimeInMinutes of play. Unused while ENABLE_DEMO is active (see FixedUpdate).</summary>
        private void Evaluation10MinuteScenario()
        {
            if (!hasAskedForNarrative && IsMapLoaded)
            {
                if ((Time.time - startingTimeInSeconds) / 60.0f >= playTimeInMinutes)
                {
                    hasAskedForNarrative = true;

                   //WIP
                   // Messages.Message(new Message("Generating a story...",
                   //                        MessageTypeDefOf.NegativeHealthEvent));

                    CoroutineRunner.Instance.StartCoroutine(
                    narrativeGenerator.GenerateNarrativeContentCoroutine(logFilePath, logFolder, visibilityTag: true, countTag: true));

                    /*
                    Pipeline pipeline = SetupBestModelPipeline();
                    CoroutineRunner.Instance.StartCoroutine(
                        narrativeGenerator.GenerateNarrativeCoroutine(clusterPipeline, logFilePath, logFolder));
                    */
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
                logFolder = Path.Combine(GenFilePaths.SaveDataFolderPath, $"DEMOLogs", date);
#else
                logFolder = Path.Combine(GenFilePaths.SaveDataFolderPath, $"SiftingAndSupportLogs", date);
#endif


            Directory.CreateDirectory(logFolder);

            // Log paths
            fileName = "all_events.txt";
            logFilePath = Path.Combine(logFolder, fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(logFilePath));
            File.WriteAllText(logFilePath, "");  // Creates an empty file

            // Characters bios
            string charactersBiosOutputFilePath = logFilePath.Replace(".txt", "_charactersbios.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(charactersBiosOutputFilePath));
            string bioInfo = ColonistsInfoUtils.GetCurrentColonistsFullInfo();
            File.WriteAllText(charactersBiosOutputFilePath, bioInfo);
        }

        /// <summary>Resets per-session state and constructs the pipeline components (NarrativeGenerator, PythonBridge) for a newly loaded map.</summary>
        private void InitializeAuxiliaryVariables()
        {
            IsMapLoaded = false;

            narrativeGenerator = new NarrativeGenerator();

            // For evaluation only
            hasAskedForNarrative = false;
            startingTimeInSeconds = 0;

            // For demo only
            pythonBridge = new PythonBridge();

            SetupFilePaths();
        }
#endregion

        /// <summary>
        /// Sending logs to files
        /// </summary>
        /// 
        #region

        /// <summary>Prepends the V./NV. visibility prefix (if enabled) and queues the log line to be appended to the current session's log file.</summary>
        public static void LogTagProcessingAndStoring(string log, bool isVisible)
        {
#if ENABLE_VISIBILITY_TAGS
            string visibilityTag = isVisible ? "V._" : "NV._";

            log = visibilityTag + log;
#endif
            StoreLogInFileAsync(log, logFilePath);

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

                    // Give name to battle 
                    string battleInfo = $"CL_Timestamp_{battleStartTimestamp}_Location_{battlePosition}_ID_B{ExtractLoadIdSuffix(battleRef.GetUniqueLoadID())}_Actors_{participatingThings.Join()}_FullInfo_Battle: {battleRef.GetName()}";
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

                if (participatingThings.Count() != 0)
                {
                    IntVec3 battleLogEntryPosition = participatingThings.First<Thing>().Position;

                    // The first line does not log without a participating pawn
                    string info = $"CL_Timestamp_{entry.Timestamp}_Location_{battleLogEntryPosition}_ID_b{entry.LogID}_Actors_{participatingThings.Join()}_FullInfo_{entry.ToGameStringFromPOV(participatingThings.First() as Pawn)}";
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

                    if (participatingThings.Count() != 0)
                    {
                        IntVec3 location = participatingThings.First<Thing>().Position;
                        

                        string info = $"SL_Timestamp_{entry.Timestamp}_Location_{location}_ID_S{entry.LogID}_Actors_{participatingThings.Join()}_FullInfo_{entry.ToGameStringFromPOV(participatingThings.First() as Pawn)}";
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
                    string participatingThingsNames = "";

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
                        participatingThingsNames = "NoSpecifiedActor";
                    }
                    else
                    {
                        participatingThingsNames = participatingThings.Join();
                    }

                    string info = $"ARC_Timestamp_{timestamp}_Location_{location}_ID_L{ExtractLoadIdSuffix(archivable.GetUniqueLoadID())}_Actors_{participatingThingsNames}_FullInfo_{archivable.ArchivedTooltip}";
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
                if (IsMapLoaded == false)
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

                // Verification to ensure we don't get the "LabelNoCount on Corpse while Bugged" bug
                try
                {
                    string report = __instance.curJob.GetReport(affectedPawn);
                    string info = $"JOB_Timestamp_{timestamp}_Location_{affectedPawn.Position}_ID_J{ExtractLoadIdSuffix(__instance.curJob.GetUniqueLoadID())}_Actors_{actorName}_FullInfo_{pawnName} {report}";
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
