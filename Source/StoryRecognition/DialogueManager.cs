
#define SEPARATE_DIALOGUE_SIFT

using KTrie;
using RimWorld;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace StoryRecognition
{
    public class DialogueManager : GameComponent
    {
        private readonly string[] genericUtterances;
        private readonly List<DialogueRecord> commonDialoguePool = new List<DialogueRecord>();
        private Dictionary<string, List<DialogueRecord>> uniqueDialogueLines = new Dictionary<string, List<DialogueRecord>>();
        private SpeechBubbleManager speechBubbleManager;
        private const string dialogueLogFileName = "dialogue_logs.txt";

        public DialogueManager(Game game)
        {
            string utterancesFolder = System.IO.Path.Combine(Application.streamingAssetsPath, "Utterances");
            string utterancesFile = System.IO.Path.Combine(utterancesFolder, "utterances.txt");
            genericUtterances = File.ReadAllLines(utterancesFile);
        }

        public string GetDialogueLogFilePath()
        {
            return Path.Combine(MainEventLogGatherer.GetMainLogFolder(), dialogueLogFileName);
        }

        public void ConnectToSpeechBubbleManager(SpeechBubbleManager speechBubbleManager)
        {
            this.speechBubbleManager = speechBubbleManager;
        }

        /// <summary>
        /// Parses a dialogue file of the form [{"colonist":"...","line":"..."}]  into the
        /// in-memory cache, replacing whatever was cached before. Call this once, right
        /// after the narrative pipeline writes the file — not from input handlers.
        /// </summary>
        public void LoadDialogueFromFile(string path)
        {
            uniqueDialogueLines.Clear();

            if (!File.Exists(path))
            {
                Log.Warning($"[IGN_P] [DialogueManager] Dialogue file not found: {path}");
                return;
            }

            string rawText = File.ReadAllText(path);

            Log.Warning($"[IGN_P] [DialogueManager] Loading dialogue: {rawText}");

            var regex = new Regex(
                @"\\?""colonist\\?""\s*:\s*\\?""(?<colonist>.*?)\\?""\s*,\s*" +
                @"\\?""line\\?""\s*:\s*\\?""(?<line>.*?)\\?""\s*,\s*" +
                @"\\?""reported\\?""\s*:\s*\\?""(?<reported>.*?)\\?""\s*,\s*" +
                @"\\?""reply\\?""\s*:\s*\\?""(?<reply>.*?)\\?""",
                RegexOptions.Singleline);

            foreach (Match match in regex.Matches(rawText))
            {
                string colonist = match.Groups["colonist"].Value;
                string line = match.Groups["line"].Value;
                string reported = match.Groups["reported"].Value;
                string reply = match.Groups["reply"].Value;

                // Add dialogue as a witnessed event to the gossip tracker, so it can be propagated to other pawns
                foreach (Pawn c in Find.ColonistBar.GetColonistsInOrder())
                {
                    if (c.Name.ToStringFull == colonist)
                    {

                        RecordDialogue(c, Find.UniqueIDsManager.GetNextLogID().ToString(), line, reported, reply);


                        // DEBUGGING --- WIP -- DELETE
                        List<DialogueRecord> knowledge = GetAvailableUniqueDialogue(c);
                        foreach (var record in knowledge)
                        {
                            Log.Warning($"[IGN_P] [DialogueManager] {c.Name} knows this: {record.EventSummary}");
                        }

                        break;
                    }
                }
            }
        }

        /// <summary>Whether pawn has an unconsumed dialogue line waiting — cheap check for proximity scans.</summary>
        public bool HasDialogueAvailable(Pawn talkerPawn, Pawn listenerPawn)
        {
            return talkerPawn != null && listenerPawn != null
                && (GetAvailableUniqueDialogue(talkerPawn).Count > 0 || CanShareAnyFromCommonPool(talkerPawn, listenerPawn));
        }


        /// <summary>
        /// Fires one dialogue bubble per interval when two non-downed, non-dead colonists
        /// on the same map are near each other and at least one has a cached line waiting.
        /// </summary>
        public void TryTriggerProximityDialogue()
        {
            List<Pawn> colonists = Find.ColonistBar.GetColonistsInOrder().InRandomOrder().ToList();

            for (int i = 0; i < colonists.Count; i++)
            {
                for (int j = i + 1; j < colonists.Count; j++)
                {
                    Pawn a = colonists[i], b = colonists[j];

                    // If colonists are close enough to each other (4 tiles), and the player is looking at them, trigger a dialogue bubble
                    if (!CanTriggerProximityDialogue(a, b))
                    {
                        continue;
                    }

                    (Pawn mainTalker, Pawn mainListener) = SelectTalkerAndListener(a, b);

                    if(mainTalker == null || mainListener == null)
                    {
                        continue; // Neither pawn has a line available, skip to the next pair
                    }

                    // Exchange the dialogue line from the talker to the listener, if any is available
                    DialogueRecord availableDialogueline = ChooseSingleFromShareableDialogue(mainTalker, mainListener);

                    if (availableDialogueline == null)
                    {
                        continue; // No available dialogue lines to share, skip to the next pair
                    }

                    // Format the dialogue line by replacing the placeholder with the listener's name
                    string formattedDialogueLine = availableDialogueline.EventSummary.Replace("[N]", mainListener.Name.ToStringShort);
                    string formattedReply = availableDialogueline.Reply.Replace("[N]", mainTalker.Name.ToStringShort);
                    availableDialogueline.EventSummary = formattedDialogueLine; // Update the EventSummary to the formatted version for logging
                    availableDialogueline.Reply = formattedReply; // Update the Reply to the formatted version for logging

                    // Show the dialogue and the listener's generic response, and propagate the dialogue to the common log pool
                    ShowDialogueAndReply(mainTalker, mainListener, availableDialogueline);

                    // If the dialogue line is not reported speech (if it is unique dialogue),
                    if (!availableDialogueline.IsReportedSpeech)
                    {
                        // Remove it from the talker's cache
                        GetAvailableUniqueDialogue(mainTalker).RemoveAt(0);

                        // Propagate the dialogue to the common log pool
                        PropagateToCommonLogPool(mainTalker, mainListener, availableDialogueline);
                    }

                    // Make sure the dialogue also becomes a part of the logs
                    LogDialogue(mainTalker, mainListener, availableDialogueline);


                    // DEBUG -- WIP -- DELETE THIS LATER
                    List<DialogueRecord> availableDialoguelines = GetAvailableUniqueDialogue(mainTalker);
                    foreach (var line in availableDialoguelines)
                    {
                        Log.Warning($"[IGN_P] [DialogueManager] {mainTalker.Name} has this line available: {line.EventSummary}");
                    }

                    Log.Warning($"[IGN_P] [DialogueManager] {mainTalker.Name} is talking to {mainListener.Name}: {formattedDialogueLine}");

                    foreach (DialogueRecord d in commonDialoguePool)
                    {
                        Log.Warning($"[IGN_P] Common log pool contains: {d.EventSummary}");
                    }

                    return;
                }
            }
        }

        private (Pawn, Pawn) SelectTalkerAndListener(Pawn a, Pawn b)
        {
            Pawn mainTalker = null;
            Pawn mainListener = null;

            if (HasDialogueAvailable(a, b))
            {
                mainTalker = a;
                mainListener = b;
            }
            else if (HasDialogueAvailable(b, a))
            {
                mainTalker = b;
                mainListener = a;
            }

            return (mainTalker, mainListener);
        }

        private bool CanTriggerProximityDialogue(Pawn a, Pawn b)
        {
            if (a == null || b == null || a.Dead || b.Dead || a.Downed || b.Downed) return false;
            if (!a.Awake() || !b.Awake()) return false;
            if (!a.Spawned || !b.Spawned || a.Map != b.Map) return false;

            return a.Position.DistanceTo(b.Position) <= 4f && DialogueHelper.AreColonistsBeingLookedAt(a, b);
        }

        private void ShowDialogueAndReply(Pawn mainTalker, Pawn mainListener, DialogueRecord dialogueRecord)
        {
            int durationTicks = 60 + dialogueRecord.EventSummary.Length * 10;

            durationTicks = Mathf.Clamp(durationTicks, 60, 600); // Clamp duration between 1 and 10 seconds

            // Main speaker talks
            ShowDialogue(mainTalker, dialogueRecord.EventSummary, durationTicks);

            // Generic response from main listener
            // This response lasts as long as the main speaker's line
            ShowDialogue(mainListener, dialogueRecord.Reply, durationTicks);
        }

        private void ShowDialogue(Pawn pawn, string line, int durationTicks)
        {
            speechBubbleManager
                    .ShowBubble(pawn, line, durationTicks: durationTicks);
        }

        private void LogDialogue(Pawn mainSpeaker, Pawn mainListener, DialogueRecord dialogueRecord)
        {
            // Log the main speaker's dialogue line
            string info = $"SL_Timestamp_{Find.TickManager.TicksGame}_Location_{mainSpeaker.Position}_ID_S{dialogueRecord.EventId}_Actors_{mainSpeaker.Name.ToStringShort}, {mainListener.Name.ToStringShort}_FullInfo_{mainSpeaker.Name.ToStringShort} said '{dialogueRecord.EventSummary}'";

#if SEPARATE_DIALOGUE_SIFT
            string filePath = Path.Combine(MainEventLogGatherer.GetMainLogFolder(), dialogueLogFileName);
            MainEventLogGatherer.LogTagProcessingAndStoring(info, MainEventLogGatherer.IsOnScreen(mainSpeaker.Position), filePath: filePath);
#else 
            Log.Message(info);
            MainEventLogGatherer.LogTagProcessingAndStoring(info, MainEventLogGatherer.IsOnScreen(mainSpeaker.Position));
#endif

            // Log the reply from the listener as well, for completeness
            info = $"SL_Timestamp_{Find.TickManager.TicksGame}_Location_{mainListener.Position}_ID_S{dialogueRecord.EventId}_Actors_{mainListener.Name.ToStringShort}, {mainSpeaker.Name.ToStringShort}_FullInfo_{mainListener.Name.ToStringShort} responded with '{dialogueRecord.Reply}'";

            /*
#if SEPARATE_DIALOGUE_SIFT
            filePath = Path.Combine(MainEventLogGatherer.GetMainLogFolder(), dialogueLogFileName);
            MainEventLogGatherer.LogTagProcessingAndStoring(info, MainEventLogGatherer.IsOnScreen(mainListener.Position), filePath: filePath);
#else 
            Log.Message(info);
            MainEventLogGatherer.LogTagProcessingAndStoring(info, MainEventLogGatherer.IsOnScreen(mainListener.Position));
#endif
            */
        }

        public void RecordDialogue(Pawn pawn, string eventId, string summary, string reportedVersion, string reply)
        {
            GetOrCreateDialogue(pawn.ThingID).Add(new DialogueRecord
            {
                EventId = eventId,
                EventSummary = summary,
                SourcePawnId = null,
                TickLearned = Find.TickManager.TicksGame,
                ReportedVersion = reportedVersion,
                Reply = reply,
                IsReportedSpeech = false

            });
        }


        public List<DialogueRecord> GetAvailableUniqueDialogue(Pawn pawn) =>
            uniqueDialogueLines.TryGetValue(pawn.ThingID, out var list) ? list : new List<DialogueRecord>();


        public DialogueRecord ChooseSingleFromShareableDialogue(Pawn sourcePawn, Pawn targetPawn)
        {
            // Get available dialogue lines from source pawn
            List<DialogueRecord> originalDialogueLines = GetAvailableUniqueDialogue(sourcePawn);

            if (commonDialoguePool.Empty())
            {
                return ChooseLatestFromDialogueLines(originalDialogueLines);
            }
            else if (originalDialogueLines.Empty())
            {
                Log.Warning("OriginalDialogueLines is empty for pawn: {0}");
                return ChooseRandomFromCommonPool(sourcePawn, targetPawn);
            }
            else
            {
                // Determine the base rate for selecting original vs common dialogue
                float base_rate = 0.75f; // Default base rate // CHANGE

                // Randomly select between original and common dialogue based on the adjusted base rate
                bool selectOriginal = UnityEngine.Random.value < base_rate;

                if (selectOriginal)
                {
                    return ChooseLatestFromDialogueLines(originalDialogueLines);
                }
                else
                {
                    return ChooseRandomFromCommonPool(sourcePawn, targetPawn);
                }
            }

        }

        private DialogueRecord ChooseLatestFromDialogueLines(List<DialogueRecord> dialogueLines)
        {
            return dialogueLines
                .OrderByDescending(k => k.TickLearned)
                .ToList()[0];
        }

        private bool CanShareAnyFromCommonPool(Pawn sourcePawn, Pawn targetPawn)
        {
            List<DialogueRecord> dialogues = commonDialoguePool
                .Where(d => d.SourcePawnId != sourcePawn.ThingID)
                .Where(d => d.SourcePawnId != targetPawn.ThingID)
                .ToList();
            return dialogues.Count > 0;
        }

        private DialogueRecord ChooseRandomFromCommonPool(Pawn sourcePawn, Pawn targetPawn)
        {
            // We don't want the source pawn to repeat their own lines, so we filter them out from the common pool
            // We don't want the reported line to be directed at the target pawn who was originally the vocative
            List<DialogueRecord> dialogues = commonDialoguePool
                            .Where(d => d.SourcePawnId != sourcePawn.ThingID)
                            .Where(d => d.SourcePawnId != targetPawn.ThingID)
                            .ToList();

            if (dialogues.Count == 0)
                return null;

            return dialogues[UnityEngine.Random.Range(0, dialogues.Count)];
        }

        private List<DialogueRecord> GetOrCreateDialogue(string pawnId)
        {
            if (!uniqueDialogueLines.TryGetValue(pawnId, out var list))
                uniqueDialogueLines[pawnId] = list = new List<DialogueRecord>();
            return list;
        }

        public void PrintAllKnowledge()
        {
            foreach (var kvp in uniqueDialogueLines)
            {
                string pawnId = kvp.Key;
                Pawn pawn = PawnsFinder.AllMaps_Spawned.FirstOrDefault(p => p.ThingID == pawnId);

                List<DialogueRecord> records = kvp.Value;
                Log.Warning($"[IGN_P] [GossipTracker] Pawn {pawn.NameFullColored} knows {records.Count} dialogue records:");
                foreach (var record in records)
                {
                    Log.Warning($"[IGN_P] [GossipTracker]  - EventId: {record.EventId}, Summary: {record.EventSummary}, SourcePawnId: {record.SourcePawnId}, TickLearned: {record.TickLearned}");
                }
            }
        }

        private string GetRandomUtterance()
        {
            return genericUtterances[UnityEngine.Random.Range(0, genericUtterances.Length)];
        }

        private void AddToCommonDialoguePool(DialogueRecord dialogue)
        {
            if (!commonDialoguePool.Contains(dialogue))
            {
                commonDialoguePool.Add(dialogue);
            }
            return;
        }

        private void PropagateToCommonLogPool(Pawn mainTalker, Pawn mainListener, DialogueRecord dialogueRecord)
        {
            string reportedSpeechLine = dialogueRecord.ReportedVersion;

            DialogueRecord reportedDialogueRecord = new DialogueRecord
            {
                EventId = Find.UniqueIDsManager.GetNextLogID().ToString(), // should we update with new id - yes!
                EventSummary = reportedSpeechLine,
                SourcePawnId = mainTalker.ThingID,
                TickLearned = Find.TickManager.TicksGame,
                ReportedVersion = reportedSpeechLine,
                TargetPawnId = mainListener.ThingID,
                IsReportedSpeech = true,
                Reply = GetRandomUtterance()
            };

            AddToCommonDialoguePool(reportedDialogueRecord);
        }
    }
}
