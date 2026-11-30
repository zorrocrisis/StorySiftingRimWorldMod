// Build variants and dev switches (demo, support, event logs...) live in ModConfig.cs

using HugsLib;
using RimWorld;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
        static bool hasAskedForNarrative = false;

        // Python bridge
        PythonBridge pythonBridge;

        // Story support
        DialogueManager dialogueManager;
        SpeechBubbleManager speechBubbleManager;

        // Story support: next tick at which proximity dialogue is tried
        private int nextDialogueCheck = 0;

        public override string ModIdentifier => "StoryRecognition";


        public override void MapLoaded(Map map)
        {
            base.MapLoaded(map);

            InitializeModSetup();

        }

        /// <summary>
        /// Back on the main menu: write out the finished session and forget its folder, so a new
        /// game's first events (logged before MapLoaded) are held for the new session instead of
        /// landing in the previous one.
        /// </summary>
        public override void SceneLoaded(UnityEngine.SceneManagement.Scene scene)
        {
            base.SceneLoaded(scene);

            if (GenScene.InEntryScene)
            {
                EventLogWriter.Flush();
                ModPaths.SetLoggingFolder(null);
            }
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

            if (IsMapLoaded)
                RewriteBiosIfSomeoneJoined();

            // Needed to define name for battle after it has finished
            if (ModConfig.EnableBattleLogs)
                BattleTracker.CheckBattleEnd();

            // Not using Time.time because it still runs when the game is paused,
            // which can lead to multiple dialogues being triggered in a row when the player unpauses.
            if (ModConfig.EnableSupport && Find.TickManager.TicksGame >= nextDialogueCheck)
            {
                dialogueManager.TryTriggerProximityDialogue();
                nextDialogueCheck = Find.TickManager.TicksGame + ModConfig.DialogueCheckIntervalTicks;
            }
        }


        public override void FixedUpdate()
        {
            EventLogWriter.FlushIfDue();
            Support10MinuteSession();
        }

        // --- Hotkeys ----------------------------------------------------------

        /// <summary>A hotkey: the message shown when it's pressed and what it runs.</summary>
        private class KeyBinding
        {
            public string Message;
            public Action Run;
        }

        // Built on first use, so the actions read the current pythonBridge/dialogueManager
        private Dictionary<KeyCode, KeyBinding> keyBindings;

        /// <summary>All hotkeys in one place. Adding a key twice throws at startup.</summary>
        private Dictionary<KeyCode, KeyBinding> BuildKeyBindings()
        {
            var bindings = new Dictionary<KeyCode, KeyBinding>();

            void Bind(KeyCode key, string message, Action run) =>
                bindings.Add(key, new KeyBinding { Message = message, Run = run });

            if (ModConfig.EnableDemo)
            {
                // Dendrogram explorer (Python) for demo purposes
                Bind(KeyCode.F8, "F8 pressed, calling dendrogram explorer...",
                    () => RunPython(ModPaths.LogFilePath, PythonMode.FullDemo));
            }

            if (ModConfig.EnableDemoTesting)
            {
                // Anomaly channel (AC)
                Bind(KeyCode.F9, "F9 pressed, selecting and processing...",
                    () => RunPython(ModPaths.LogFilePath, PythonMode.PreprocessAndSelect));

                // Preprocess and select on the dialogue logs only
                Bind(KeyCode.F10, "F10 pressed, selecting and preprocessing dialogue only...",
                    () => RunPython(ModPaths.DialogueLogsFilePath, PythonMode.PreprocessAndSelect));

                // Reference channel (RC). Pair count comes from total_log_count/reference_share
                // in sifting_parameters.txt
                Bind(KeyCode.X, "X pressed, running the reference sifting channel...",
                    () => CoroutineRunner.Instance.StartCoroutine(
                        pythonBridge.StartPythonCoroutine(
                            ModPaths.FormattedEventLogsFilePath,
                            PythonMode.ReferenceSifting,
                            referenceFilePath: ModPaths.DialogueLogsFilePath)));

                // Merge both channels
                Bind(KeyCode.B, "B pressed, merging only...",
                    () => CoroutineRunner.Instance.StartCoroutine(MergeChannelsCoroutine()));

                // Narrative from the merged logs
                Bind(KeyCode.N, "N narrative...",
                    () => RunPython(ModPaths.SiftingChannelsShortLogsFilePath, PythonMode.GenerateFromLogs, GenerationMode.Narrative));

                // Dialogue from the generated narrative
                Bind(KeyCode.M, "M dialogue from narrative...",
                    () => RunPython(ModPaths.GeneratedNarrativeFilePath, PythonMode.GenerateFromNarrative, GenerationMode.Dialogue));
            }

            if (ModConfig.EnableSupport)
            {
                // Whole story pipeline in one go: anomaly + reference channels -> merge -> narrative -> dialogue
                // (same as F9, X, B, N, M in order). Channel sizes come from sifting_parameters.txt.
                Bind(KeyCode.F1, "F1 pressed, running the story pipeline...",
                    () => CoroutineRunner.Instance.StartCoroutine(pythonBridge.StartStoryPipelineCoroutine()));

                Bind(KeyCode.LeftControl, "LeftControl pressed, generating narrative from logs...",
                    () => RunPython(ModPaths.SiftedShortLogsFilePath, PythonMode.GenerateFromLogs, GenerationMode.Narrative));

                Bind(KeyCode.LeftAlt, "LeftAlt pressed, generating dialogue from logs...",
                    () => RunPython(ModPaths.SiftedShortLogsFilePath, PythonMode.GenerateFromLogs, GenerationMode.Dialogue));

                // Parse the dialogue lines into the in-memory cache once, right after they're
                // written to disk. DialogueManager.TryShowDialogue (proximity trigger, etc.) then
                // just reads from memory, no per-call file I/O.
                Bind(KeyCode.L, "L pressed, loading dialogue...",
                    () => dialogueManager.LoadDialogueFromFile(ModPaths.GeneratedDialogueFilePath));

                Bind(KeyCode.K, "K pressed, showing available dialogue...",
                    () => Current.Game.GetComponent<DialogueManager>().PrintAllKnowledge());
            }

            return bindings;
        }

        /// <summary>
        /// B key: merges both channels' outputs on a background thread, the same way the F1
        /// pipeline does, and waits for it without blocking the game.
        /// </summary>
        private static IEnumerator MergeChannelsCoroutine()
        {
            Task merge = Task.Run(() => SiftingChannelsUtils.SiftLogs(
                ModPaths.ReferenceSiftingFullLogsFilePath,
                ModPaths.SiftedFullLogsFilePath,
                ModPaths.SiftingChannelsShortLogsFilePath,
                SiftingChannelsUtils.SortOrder.OldestFirst));

            while (!merge.IsCompleted)
                yield return null;

            if (merge.Exception != null)
                ModLog.Error("Merge", $"Merging the sifting channels failed: {merge.Exception.GetBaseException().Message}");
            else
                ModLog.Info("Merge", $"Merged into {ModPaths.SiftingChannelsShortLogsFilePath}");
        }

        private void RunPython(string filePath, PythonMode mode, GenerationMode? generationMode = null) =>
            CoroutineRunner.Instance.StartCoroutine(pythonBridge.StartPythonCoroutine(filePath, mode, generationMode));

        // Trigger HUGS hotkey logic here
        public override void OnGUI()
        {
            base.OnGUI();

            Event e = Event.current;
            if (e.type != EventType.KeyDown)
                return;

            if (keyBindings == null)
                keyBindings = BuildKeyBindings();

            if (keyBindings.TryGetValue(e.keyCode, out KeyBinding binding))
            {
                Messages.Message(new Message("[IGN_P] " + binding.Message, MessageTypeDefOf.NegativeHealthEvent));
                binding.Run();
            }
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
                if (elapsedTimeInSeconds >= ModConfig.PilotSessionMinutes * 60)
                {
                    hasAskedForNarrative = true;
                    Messages.Message(new Message($"[IGN_P] {ModConfig.PilotSessionMinutes} minutes have passed...",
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
                ModLog.Warn("Events", $"Unexpected load ID format (no underscore): {uniqueLoadID}");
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

            // Write out the previous session's lines first: in a fixed test folder the
            // new session clears the same log file below
            EventLogWriter.Flush();

            // Define path for file which stores all events
            string date = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");

            if (ModConfig.EnableDemo)
            {
                ModPaths.SetLoggingFolder(Path.Combine(GenFilePaths.SaveDataFolderPath, "DEMOLogs", date));
            }
            else if (ModConfig.EnableSiftingChannelsTesting)
            {
                // Uncomment to run on a fixed test scenario instead of a new dated folder
                //ModPaths.SetLoggingFolder("C:\\GitRepos\\Sifting_Support_Python\\Test Scenarios\\SiftingChannels\\8_11_2026\\50PercentAC");
                ModPaths.SetLoggingFolder(Path.Combine(GenFilePaths.SaveDataFolderPath, "SipportLogs", date));
            }
            else
            {
                ModPaths.SetLoggingFolder(Path.Combine(GenFilePaths.SaveDataFolderPath, "SipportLogs", date));
            }

            // Create a directory for the event logs
            Directory.CreateDirectory(ModPaths.LoggingFolder);
            Directory.CreateDirectory(Path.GetDirectoryName(ModPaths.LogFilePath));
            System.IO.File.WriteAllText(ModPaths.LogFilePath, "");  // Creates an empty file

            // Events logged before the folder existed (new game: the scenario's start) go first
            WritePendingLines();

            // Characters bios
            WriteCharacterBios();
        }

        // Colonists in the bios file as last written, and when to look for new ones next
        private static HashSet<string> biosColonistIds = new HashSet<string>();
        private static int nextBiosCheck = 0;
        private const int BiosCheckIntervalTicks = 2500;   // one in-game hour

        /// <summary>Writes the current colonists' bios to the session's character_bios.txt.</summary>
        private static void WriteCharacterBios()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ModPaths.CharactersBiosFilePath));
            string bioInfo = $"Player's colony name: {Faction.OfPlayer.Name}\n\n" + ColonistsInfoUtils.GetCurrentColonistsFullInfo();
            System.IO.File.WriteAllText(ModPaths.CharactersBiosFilePath, bioInfo);
            biosColonistIds = CurrentColonistIds();
        }

        private static HashSet<string> CurrentColonistIds() =>
            new HashSet<string>(Find.ColonistBar.Entries.Where(e => e.pawn != null).Select(e => e.pawn.ThingID));

        /// <summary>
        /// The bios are written when the map loads, so a colonist who joins mid-session (a recruited
        /// prisoner, an accepted refugee) would only be in the next session's bios. Once an in-game
        /// hour, rewrite them if someone has joined since. Colonists who leave or die stay in until the next load.
        /// </summary>
        private static void RewriteBiosIfSomeoneJoined()
        {
            if (Find.TickManager.TicksGame < nextBiosCheck || ModPaths.LoggingFolder == null)
                return;
            nextBiosCheck = Find.TickManager.TicksGame + BiosCheckIntervalTicks;

            try
            {
                var joined = CurrentColonistIds().Where(id => !biosColonistIds.Contains(id)).ToList();
                if (joined.Count == 0)
                    return;

                WriteCharacterBios();
                ModLog.Info("Events", $"Colonist(s) joined ({string.Join(", ", joined)}); character_bios.txt rewritten.");
            }
            catch (Exception ex)
            {
                ModLog.Warn("Events", $"Could not rewrite character_bios.txt: {ex}");
            }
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

        // Event lines logged before this session's folder exists. A new game logs events (e.g. the
        // scenario's intro letter in Scenario.PostGameStart) before MapLoaded runs SetupFilePaths;
        // they're held here and written into the session's log as soon as it's created.
        private static readonly object pendingLock = new object();
        private static readonly List<string> pendingLines = new List<string>();

        /// <summary>Prepends the V./NV. visibility prefix (if enabled) and buffers the line for the session's log file (or <paramref name="filePath"/>).</summary>
        public static void LogTagProcessingAndStoring(string log, bool isVisible, string filePath = "")
        {
            if (ModConfig.EnableVisibilityTags)
                log = (isVisible ? "V._" : "NV._") + log;

            if (filePath == "" && ModPaths.LoggingFolder == null)
            {
                lock (pendingLock)
                    pendingLines.Add(log);
                return;
            }

            EventLogWriter.AppendLine(filePath == "" ? ModPaths.LogFilePath : filePath, log);
        }

        /// <summary>Writes the lines held while no session folder existed into the session's event log.</summary>
        private static void WritePendingLines()
        {
            lock (pendingLock)
            {
                foreach (string line in pendingLines)
                    EventLogWriter.AppendLine(ModPaths.LogFilePath, line);

                if (pendingLines.Count > 0)
                    ModLog.Info("Logs", $"Wrote {pendingLines.Count} line(s) logged before the session folder existed.");

                pendingLines.Clear();
            }
        }
        #endregion


    }
}
