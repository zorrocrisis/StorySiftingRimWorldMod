using RimWorld;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Verse;
using StoryRecognition.Dialogue;

namespace StoryRecognition
{
    // Stays in the root namespace on purpose: RimWorld saves GameComponents by full
    // class name, so moving it would make older saves log a "Could not find class" error.
    public class DialogueManager : GameComponent
    {
        private const int delaySecondsResponse = 2; // Delay for the listener's generic response in seconds
        private readonly string[] genericUtterances;
        private List<DialogueRecord> commonDialoguePool = new List<DialogueRecord>();
        private Dictionary<string, List<DialogueRecord>> uniqueDialogueLines = new Dictionary<string, List<DialogueRecord>>();
        private SpeechBubbleManager speechBubbleManager;

        // Saving: RimWorld can't save a dictionary of lists, so the unique lines are saved
        // as one flat list (each record knows its owner) and regrouped on load
        private List<DialogueRecord> savedUniqueLines;

        public DialogueManager(Game game)
        {
            genericUtterances = File.ReadAllLines(ModPaths.UtterancesFilePath);
        }


        public void ConnectToSpeechBubbleManager(SpeechBubbleManager speechBubbleManager)
        {
            this.speechBubbleManager = speechBubbleManager;
        }

        /// <summary>Saves who knows which lines, and the common pool, with the game.</summary>
        public override void ExposeData()
        {
            base.ExposeData();

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                savedUniqueLines = new List<DialogueRecord>();
                foreach (var kvp in uniqueDialogueLines)
                {
                    foreach (DialogueRecord record in kvp.Value)
                    {
                        record.OwnerPawnId = kvp.Key;
                        savedUniqueLines.Add(record);
                    }
                }
            }

            Scribe_Collections.Look(ref savedUniqueLines, "uniqueDialogueLines", LookMode.Deep);
            Scribe_Collections.Look(ref commonDialoguePool, "commonDialoguePool", LookMode.Deep);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                // Saves from before dialogue was saved have neither list
                uniqueDialogueLines = (savedUniqueLines ?? new List<DialogueRecord>())
                    .Where(r => r?.OwnerPawnId != null)
                    .GroupBy(r => r.OwnerPawnId)
                    .ToDictionary(g => g.Key, g => g.ToList());

                commonDialoguePool = commonDialoguePool ?? new List<DialogueRecord>();
                commonDialoguePool.RemoveAll(r => r == null);
            }

            if (Scribe.mode == LoadSaveMode.Saving || Scribe.mode == LoadSaveMode.PostLoadInit)
                savedUniqueLines = null;
        }

        /// <summary>
        /// Loads generated_dialogue.txt (see <see cref="DialogueFile"/>) into the in-memory
        /// cache, replacing the colonists' unique lines cached before. Call this once, right
        /// after the narrative pipeline writes the file — not from input handlers.
        /// </summary>
        public void LoadDialogueFromFile(string path)
        {
            uniqueDialogueLines.Clear();

            if (!File.Exists(path))
            {
                ModLog.Warn("Dialogue", $"Dialogue file not found: {path}");
                return;
            }

            List<DialogueEntry> entries;
            try
            {
                entries = DialogueFile.Parse(File.ReadAllText(path));
            }
            catch (FormatException ex)
            {
                ModLog.Error("Dialogue", $"Could not read {path}: {ex.Message}");
                return;
            }

            List<Pawn> colonists = Find.ColonistBar.GetColonistsInOrder();
            int loaded = 0;

            foreach (DialogueEntry entry in entries)
            {
                // The LLM writes full names; accept the short name too, ignoring case
                Pawn colonist = colonists.FirstOrDefault(c =>
                    string.Equals(c.Name?.ToStringFull, entry.Colonist, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(c.Name?.ToStringShort, entry.Colonist, StringComparison.OrdinalIgnoreCase));

                if (colonist == null)
                {
                    ModLog.Warn("Dialogue", $"No colonist named '{entry.Colonist}', line skipped: {entry.Line}");
                    continue;
                }

                // Becomes a witnessed event for the gossip tracker, so it can spread to other pawns
                RecordDialogue(colonist, Find.UniqueIDsManager.GetNextLogID().ToString(), entry.Line, entry.Reported, entry.Reply);
                loaded++;
            }

            ModLog.Info("Dialogue", $"Loaded {loaded} of {entries.Count} dialogue lines from {path}.");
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

                    // Fill in the names on a copy: the stored record keeps its "[N]" placeholders,
                    // so a line told again (from the common pool) names its new listener
                    DialogueRecord spoken = availableDialogueline.Copy();
                    spoken.EventSummary = (spoken.EventSummary ?? "").Replace("[N]", mainListener.Name.ToStringShort);
                    spoken.Reply = (spoken.Reply ?? "").Replace("[N]", mainTalker.Name.ToStringShort);

                    // Show the dialogue and the listener's generic response
                    ShowDialogueAndReply(mainTalker, mainListener, spoken);

                    // A unique line is said once: drop it from the talker's lines and let its
                    // reported version spread through the common pool
                    if (!availableDialogueline.IsReportedSpeech)
                    {
                        GetAvailableUniqueDialogue(mainTalker).Remove(availableDialogueline);
                        PropagateToCommonLogPool(mainTalker, mainListener, availableDialogueline);
                    }

                    // Make sure the dialogue also becomes a part of the logs
                    LogDialogue(mainTalker, mainListener, spoken);

                    ModLog.Info("Dialogue", $"{mainTalker.Name.ToStringShort} told {mainListener.Name.ToStringShort}: {spoken.EventSummary}");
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
            // Main speaker talks
            speechBubbleManager
                   .ShowBubble(mainTalker, dialogueRecord.EventSummary, delayTicks: 0);

            // Generic response from main listener
            // This response lasts as long as the main speaker's line
            speechBubbleManager
                   .ShowBubble(mainListener, dialogueRecord.Reply, delayTicks: 60 * delaySecondsResponse);
        }

        private void LogDialogue(Pawn mainSpeaker, Pawn mainListener, DialogueRecord dialogueRecord)
        {
            // Dialogue logs use the same clock as every event log (TicksAbs, absolute ticks), so the merge step's
            // time sort and any recency window place dialogue correctly among events. TicksGame (ticks since the
            // colony started) is offset from it by the game's start tick.
            int timestamp = Find.TickManager.TicksAbs;

            // Log the main speaker's dialogue line
            string info = $"SL_Timestamp_{timestamp}_Location_{mainSpeaker.Position}_ID_S{dialogueRecord.EventId}_Actors_{mainSpeaker.Name.ToStringShort}, {mainListener.Name.ToStringShort}_FullInfo_{mainSpeaker.Name.ToStringShort} said '{dialogueRecord.EventSummary}'";

            if (ModConfig.SeparateDialogueSift)
            {
                MainEventLogGatherer.LogTagProcessingAndStoring(info, MainEventLogGatherer.IsOnScreen(mainSpeaker.Position), filePath: ModPaths.DialogueLogsFilePath);
            }
            else
            {
                ModLog.Info("Dialogue", info);
                MainEventLogGatherer.LogTagProcessingAndStoring(info, MainEventLogGatherer.IsOnScreen(mainSpeaker.Position));
            }

            // Log the reply from the listener as well, for completeness
            info = $"SL_Timestamp_{timestamp}_Location_{mainListener.Position}_ID_S{dialogueRecord.EventId}_Actors_{mainListener.Name.ToStringShort}, {mainSpeaker.Name.ToStringShort}_FullInfo_{mainListener.Name.ToStringShort} responded with '{dialogueRecord.Reply}'";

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
                ModLog.Info("Dialogue", $"{sourcePawn.Name} has no unique lines left, sharing from the common pool.");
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

                // Not only spawned pawns: a colonist away in a caravan (or dead) still has lines
                Pawn pawn = PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead.FirstOrDefault(p => p.ThingID == pawnId);
                string who = pawn?.Name?.ToStringShort ?? pawnId;

                List<DialogueRecord> records = kvp.Value;
                ModLog.Print("Gossip", $"Pawn {who} knows {records.Count} dialogue records:");
                foreach (var record in records)
                {
                    ModLog.Print("Gossip", $" - EventId: {record.EventId}, Summary: {record.EventSummary}, SourcePawnId: {record.SourcePawnId}, TickLearned: {record.TickLearned}");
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
