using HarmonyLib;
using System.Linq;
using Verse;
using static StoryRecognition.MainEventLogGatherer;

namespace StoryRecognition.Patches
{
    // Register health logs (adding health effects)
    [HarmonyPatch(typeof(HediffSet), nameof(HediffSet.AddDirect))]
    public static class HediffSet_Post_AddHediff_Patch
    {
        static bool Prepare() => LogConfig.EnableHealthLogs;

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
                string pawnName;
                string actorName;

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

                string info;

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
        static bool Prepare() => LogConfig.EnableHealthLogs;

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
                string pawnName;
                string actorName;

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
}
