
// Event log toggles live in LogConfig.cs
#define ENABLE_VISIBILITY_TAGS

// ENABLE DEMO HERE
// #define ENABLE_DEMO
#define ENABLE_DEMO_TESTING
#define ENABLE_SUPPORT
#define ENABLE_SIFTING_CHANNELS_TESTING


using HugsLib;
using RimWorld;
using System;
using System.IO;
using UnityEngine;
using Verse;
using StoryRecognition.Events;
using StoryRecognition.Generation;
using StoryRecognition.Patches;
using StoryRecognition.Sifting;

namespace StoryRecognition
{
    public class MainEventLogGatherer : ModBase
    {
 
        // Auxiliary variables (health effects log)
        internal static bool IsMapLoaded = false;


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

            // Needed to define name for battle after it has finished
            if (LogConfig.EnableBattleLogs)
                BattleTracker.CheckBattleEnd();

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
                    pythonBridge.StartPythonCoroutine(ModPaths.LogFilePath, GeneralUtils.PythonMode.FullDemo));
            }
#endif
#if ENABLE_DEMO_TESTING
            // 
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F9)
            {
                Messages.Message(new Message("[IGN_P] F9 pressed, selecting and processing...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(
                    pythonBridge.StartPythonCoroutine(ModPaths.LogFilePath, GeneralUtils.PythonMode.PreprocessAndSelect));


            }
            // Preprocess and selection process only for dialogue logs
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F10)
            {
                Messages.Message(new Message("[IGN_P] F10 pressed, selecting and preprocessing dialogue only...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(
                    pythonBridge.StartPythonCoroutine(ModPaths.DialogueLogsFilePath, GeneralUtils.PythonMode.PreprocessAndSelect));
            }

            // Preprocess and selection process only for dialogue logs
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.X)
            {
                Messages.Message(new Message("[IGN_P] X pressed, selecting and preprocessing dialogue only...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(
                  pythonBridge.StartPythonCoroutine(
                      ModPaths.FormattedEventLogsFilePath,
                      GeneralUtils.PythonMode.ReferenceSifting,
                      referenceFilePath: ModPaths.DialogueLogsFilePath
                      // pair count comes from total_log_count/reference_share in sifting_parameters.txt
                  ));

            }

            // Preprocess and selection process only for dialogue logs
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.B)
            {
                Messages.Message(new Message("[IGN_P] B pressed, merging only...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(
                    SiftingChannelsUtils.SiftLogsCoroutine(
                        ModPaths.ReferenceSiftingFullLogsFilePath,
                        ModPaths.SiftedFullLogsFilePath,
                        ModPaths.SiftingChannelsShortLogsFilePath,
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
                        pythonBridge.StartPythonCoroutine(ModPaths.SiftingChannelsShortLogsFilePath, GeneralUtils.PythonMode.GenerateFromLogs, "narrative"));
            }

            // Preprocess and selection process only for dialogue logs
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.M)
            {
                Messages.Message(new Message("[IGN_P] M narrative from dialogue...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(ModPaths.GeneratedNarrativeFilePath, GeneralUtils.PythonMode.GenerateFromNarrative, "dialogue"));
            }
#endif

#if ENABLE_SUPPORT
            // Whole story pipeline in one go: anomaly + reference channels -> merge -> narrative -> dialogue
            // (same as F9, X, B, N, M in order). Channel sizes come from sifting_parameters.txt.
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F1)
            {
                Messages.Message(new Message("[IGN_P] F1 pressed, running the story pipeline...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                CoroutineRunner.Instance.StartCoroutine(pythonBridge.StartStoryPipelineCoroutine());
            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.LeftControl)
            {
                Messages.Message(new Message("[IGN_P] LeftControl pressed, generating narrative from logs...",
                                        MessageTypeDefOf.NegativeHealthEvent));


                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(ModPaths.SiftedShortLogsFilePath, GeneralUtils.PythonMode.GenerateFromLogs, "narrative"));

            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.LeftAlt)
            {
                Messages.Message(new Message("[IGN_P] LeftAlt pressed, generating dialogue from logs...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(ModPaths.SiftedShortLogsFilePath, GeneralUtils.PythonMode.GenerateFromLogs, "dialogue"));
            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.P)
            {
                Messages.Message(new Message("[IGN_P] P pressed, generating dialogue from narrative...",
                                        MessageTypeDefOf.NegativeHealthEvent));

                // Generate dialogue from a final log selection
                CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(ModPaths.FormattedEventLogsFilePath, GeneralUtils.PythonMode.GenerateFromNarrative, "dialogue"));

            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.L)
            {
                Messages.Message(new Message("[IGN_P] L pressed, loading dialogue...",
                                        MessageTypeDefOf.NegativeHealthEvent));


                // Parse the dialogue lines into the in-memory cache once, right after
                // they're written to disk — DialogueManager.TryShowDialogue (H-key handler,
                // proximity trigger, etc.) then just reads from memory, no per-call file I/O.
                dialogueManager.LoadDialogueFromFile(ModPaths.GeneratedDialogueFilePath);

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
        internal static string ExtractLoadIdSuffix(string uniqueLoadID)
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
                ModPaths.SetLoggingFolder(Path.Combine(GenFilePaths.SaveDataFolderPath, $"DEMOLogs", date));
#else

#if ENABLE_SIFTING_CHANNELS_TESTING
            //ModPaths.SetLoggingFolder("C:\\GitRepos\\Sifting_Support_Python\\Test Scenarios\\SiftingChannels\\100PercentAC_OLD");
            ModPaths.SetLoggingFolder(Path.Combine(GenFilePaths.SaveDataFolderPath, $"SipportLogs", date));


#else
            ModPaths.SetLoggingFolder(Path.Combine(GenFilePaths.SaveDataFolderPath, $"SipportLogs", date));
#endif

#endif

            // Create a directory for the event logs
            Directory.CreateDirectory(ModPaths.LoggingFolder);
            Directory.CreateDirectory(Path.GetDirectoryName(ModPaths.LogFilePath));
            System.IO.File.WriteAllText(ModPaths.LogFilePath, "");  // Creates an empty file

            // Characters bios
            Directory.CreateDirectory(Path.GetDirectoryName(ModPaths.CharactersBiosFilePath));
            string bioInfo = $"Player's colony name: {Faction.OfPlayer.Name}\n\n" + ColonistsInfoUtils.GetCurrentColonistsFullInfo();
            System.IO.File.WriteAllText(ModPaths.CharactersBiosFilePath, bioInfo);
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
                StoreLogInFileAsync(log, ModPaths.LogFilePath);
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


    }
}
