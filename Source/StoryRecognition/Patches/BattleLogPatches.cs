using HarmonyLib;
using System.Collections.Generic;
using System.Linq;
using Verse;
using static StoryRecognition.Patches.BattleTracker;
using static StoryRecognition.MainEventLogGatherer;

namespace StoryRecognition.Patches
{
    /// <summary>
    /// Tracks the battle currently in progress so it can be summarized once it goes quiet.
    /// </summary>
    internal static class BattleTracker
    {
        // Auxiliary variables (combat log)
        internal static int battleStartTimestamp;
        internal static IntVec3 battlePosition;
        internal static Battle battleRef;
        internal static bool timerStarted;
        internal static int lastBattleEntryTimestamp;

        /// <summary>
        /// Once a battle has been quiet for 5000 ticks, finalizes it: writes a single
        /// summary "Battle" log entry (RimWorld's battle name, or who fought whom when
        /// unaffiliated creatures took part), and resets the battle-tracking state.
        /// </summary>
        internal static void CheckBattleEnd()
        {
            if (timerStarted)
            {
                // Check if battle has ended (5000 ticks after last battle entry -> defined by code)
                if (Find.TickManager.TicksAbs - lastBattleEntryTimestamp > 5000)
                {
                    timerStarted = false;

                    // RimWorld merges battles that overlap: the tracked battle's entries move to
                    // the absorbing battle and its own list is emptied. Follow the merge so the
                    // summary names the battle that actually holds the fight.
                    while (battleRef.AbsorbedBy != null)
                        battleRef = battleRef.AbsorbedBy;

                    // Everyone who took part, across all of the battle's entries
                    List<Thing> participants = battleRef.Entries
                        .SelectMany(e => e.GetConcerns())
                        .Where(t => t != null)
                        .Distinct()
                        .ToList();
                    List<string> participatingThingsIDsList = participants.Select(t => t.ThingID).ToList();

                    // RimWorld's own name between factions ("New Arrivals vs Red Fang"). With
                    // unaffiliated participants (wild animals) it gives "X vs Unaffiliated" or a
                    // random title like "The turkey's report", so name the participants instead.
                    string battleName = participants.Any(t => t.Faction == null)
                        ? DescribeSides(participants)
                        : battleRef.GetName();

                    // A summary with no participants can't be parsed (the Actors field is
                    // empty) and says nothing; the battle's own entries were logged already.
                    if (participatingThingsIDsList.Count > 0)
                    {
                        string battleInfo = $"CL_Timestamp_{battleStartTimestamp}_Location_{battlePosition}_ID_B{ExtractLoadIdSuffix(battleRef.GetUniqueLoadID())}_Actors_{participatingThingsIDsList.Join()}_FullInfo_Battle: {battleName}";
                        LogTagProcessingAndStoring(battleInfo, IsOnScreen(battlePosition));
                    }
                    else
                    {
                        ModLog.Info("Events", $"Battle {battleRef.GetUniqueLoadID()} has no participants left, summary not logged.");
                    }

                   // Reset auxiliary variables
                    lastBattleEntryTimestamp = 0;
                    battleRef = null;
                    battleStartTimestamp = 0;
                    battlePosition = IntVec3.Zero;
                }

            }
        }

        /// <summary>
        /// Who fought whom, e.g. "Stench vs. the turkey" or "Stench, Boyd vs. 3 wolves"
        /// (used for battles with unaffiliated participants).
        /// Participants are grouped into sides by faction, the player's side first. If they
        /// all share one faction (a brawl, animals fighting), each one is its own side.
        /// </summary>
        private static string DescribeSides(List<Thing> participants)
        {
            List<List<Thing>> sides = participants
                .GroupBy(t => t.Faction)
                .OrderByDescending(g => g.Key != null && g.Key.IsPlayer)
                .Select(g => g.ToList())
                .ToList();

            if (sides.Count == 1)
                sides = participants.Select(t => new List<Thing> { t }).ToList();

            return string.Join(" vs. ", sides.Select(DescribeSide));
        }

        /// <summary>Named pawns by short name, everything else counted by kind ("the turkey", "3 wolves").</summary>
        private static string DescribeSide(List<Thing> side)
        {
            var parts = new List<string>();

            parts.AddRange(side.Where(IsNamed).Select(t => t.LabelShort));

            foreach (IGrouping<string, Thing> kind in side.Where(t => !IsNamed(t)).GroupBy(t => t.LabelNoCount))
            {
                int count = kind.Count();
                parts.Add(count == 1
                    ? $"the {kind.Key}"
                    : $"{count} {Find.ActiveLanguageWorker.Pluralize(kind.Key, count)}");
            }

            return string.Join(", ", parts);
        }

        private static bool IsNamed(Thing thing) => thing is Pawn pawn && pawn.Name != null;
    }

    // Register battle entries
    [HarmonyPatch(typeof(Battle), nameof(Battle.Add))]
    public static class Battle_Post_Add_Patch
    {
        static bool Prepare() => ModConfig.EnableBattleLogs;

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
                ModLog.Info("Events", $"Battle log entry {entry.LogID} has no participants (likely an animal on its own), not logged.");
            }
        }
    }
}
