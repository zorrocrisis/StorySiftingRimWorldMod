using KTrie;
using RimWorld;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace StoryRecognition
{
    public class DialogueManager : GameComponent
    {
        private readonly string[] genericAcknowledgements;
        private readonly List<DialogueRecord> commonDialoguePool = new List<DialogueRecord>();
        private Dictionary<string, List<DialogueRecord>> uniqueDialogueLines = new Dictionary<string, List<DialogueRecord>>();
        private SpeechBubbleManager speechBubbleManager;

        public DialogueManager(Game game)
        {
            string utterancesFolder = System.IO.Path.Combine(Application.streamingAssetsPath, "Utterances");
            string utterancesFile = System.IO.Path.Combine(utterancesFolder, "utterances.txt");
            genericAcknowledgements = File.ReadAllLines(utterancesFile);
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
                @"\\?""reported\\?""\s*:\s*\\?""(?<reported>.*?)\\?""",
                RegexOptions.Singleline);

            foreach (Match match in regex.Matches(rawText))
            {
                string colonist = match.Groups["colonist"].Value;
                string line = match.Groups["line"].Value;
                string reported = match.Groups["reported"].Value;

                // Add dialogue as a witnessed event to the gossip tracker, so it can be propagated to other pawns
                foreach (Pawn c in Find.ColonistBar.GetColonistsInOrder())
                {
                    if (c.Name.ToStringFull == colonist)
                    {

                        RecordDialogue(c, Find.UniqueIDsManager.GetNextLogID().ToString(), line, reported);


                        // DEBUGGING --- WIP -- DELETE
                        List<DialogueRecord> knowledge = GetAvailableDialogue(c);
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
        public bool HasDialogueAvailable(Pawn pawn)
        {
            return pawn != null
                && GetAvailableDialogue(pawn).Count > 0;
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


                    // Get the first available dialogue line and remove it from the talker's cache
                    GetAvailableDialogue(mainTalker).RemoveAt(0);

                    // Format the dialogue line by replacing the placeholder with the listener's name
                    string formattedDialogueLine = availableDialogueline.EventSummary.Replace("[N]", mainListener.Name.ToStringShort);

                    // Show the dialogue and the listener's generic response, and propagate the dialogue to the common log pool
                    ShowDialogueAndReply(mainTalker, mainListener, formattedDialogueLine);
                    PropagateToCommonLogPool(mainTalker, mainListener, availableDialogueline);

                    // Make sure the dialogue also becomes a part of the logs
                    availableDialogueline.EventSummary = formattedDialogueLine; // Update the EventSummary to the formatted version for logging
                    LogDialogue(mainTalker, mainListener, availableDialogueline);


                    // DEBUG -- WIP -- DELETE THIS LATER
                    List<DialogueRecord> availableDialoguelines = GetAvailableDialogue(mainTalker);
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
            // Randomize colonist order so it doesn't always follow colonist bar order
            Pawn first = Rand.Bool ? a : b;
            Pawn second = first == a ? b : a;

            Pawn mainTalker = null;
            Pawn mainListener = null;

            if (HasDialogueAvailable(first))
            {
                mainTalker = first;
                mainListener = second;
            }
            else if (HasDialogueAvailable(second))
            {
                mainTalker = second;
                mainListener = first;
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

        private void ShowDialogueAndReply(Pawn mainTalker, Pawn mainListener, string formattedDialogueLine)
        {
            int durationTicks = 60 + formattedDialogueLine.Length * 10;

            durationTicks = Mathf.Clamp(durationTicks, 60, 600); // Clamp duration between 1 and 10 seconds

            // Main speaker talks
            ShowDialogue(mainTalker, formattedDialogueLine, durationTicks);

            // Generic response from main listener
            // This response lasts as long as the main speaker's line
            string response = GetRandomUtterance();
            ShowDialogue(mainListener, response, durationTicks);
        }

        private void ShowDialogue(Pawn pawn, string line, int durationTicks)
        {
            speechBubbleManager
                    .ShowBubble(pawn, line, durationTicks: durationTicks);
        }

        private void LogDialogue(Pawn mainSpeaker, Pawn mainListener, DialogueRecord dialogueRecord)
        { 
            string info = $"SL_Timestamp_{Find.TickManager.TicksGame}_Location_{mainSpeaker.Position}_ID_S{dialogueRecord.EventId}_Actors_{mainSpeaker.Name.ToStringShort}, {mainListener.Name.ToStringShort}_FullInfo_{mainSpeaker.Name} said '{dialogueRecord.EventSummary}'";
            MainEventLogGatherer.LogTagProcessingAndStoring(info, MainEventLogGatherer.IsOnScreen(mainSpeaker.Position));
            Log.Message(info);
        }

        public void RecordDialogue(Pawn pawn, string eventId, string summary, string reportedVersion)
        {
            GetOrCreateDialogue(pawn.ThingID).Add(new DialogueRecord
            {
                EventId = eventId,
                EventSummary = summary,
                SourcePawnId = null,
                TickLearned = Find.TickManager.TicksGame,
                ReportedVersion = reportedVersion
            });
        }


        public List<DialogueRecord> GetAvailableDialogue(Pawn pawn) =>
            uniqueDialogueLines.TryGetValue(pawn.ThingID, out var list) ? list : new List<DialogueRecord>();


        public DialogueRecord ChooseSingleFromShareableDialogue(Pawn sourcePawn, Pawn targetPawn)
        {
            // Get available dialogue lines from source pawn
            List<DialogueRecord> originalDialogueLines = GetAvailableDialogue(sourcePawn);

            if (commonDialoguePool.Empty())
            {
                return ChooseLatestFromDialogueLines(originalDialogueLines);
            }
            else if (originalDialogueLines.Empty())
            {
                return ChooseRandomFromCommonPool(sourcePawn, targetPawn);
            }
            else
            {
                // Determine the base rate for selecting original vs common dialogue
                float base_rate = 0.75f; // Default base rate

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
            return genericAcknowledgements[UnityEngine.Random.Range(0, genericAcknowledgements.Length)];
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
                TargetPawnId = mainListener.ThingID
            };

            AddToCommonDialoguePool(reportedDialogueRecord);
        }
    }
}
