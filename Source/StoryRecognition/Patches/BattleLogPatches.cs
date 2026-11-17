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
        /// summary "Battle" log entry using RimWorld's generated battle name, and resets
        /// the battle-tracking state for the next one.
        /// </summary>
        internal static void CheckBattleEnd()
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
