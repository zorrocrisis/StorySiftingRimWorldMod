using HarmonyLib;
using System;
using Verse;
using Verse.AI;
using static StoryRecognition.MainEventLogGatherer;

namespace StoryRecognition.Patches
{
    // Register job logs
    [HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.EndCurrentJob))]
    public static class Pawn_JobTracker_Post_EndCurrentJob_Patch
    {
        static bool Prepare() => ModConfig.EnableJobLogs;

        static void Prefix(Pawn_JobTracker __instance)
        {
            int timestamp = Find.TickManager.TicksAbs;

            Pawn affectedPawn = __instance.curDriver.pawn;
            string pawnName;
            string actorID;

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
                ModLog.Warn("Events", $"Could not log a finished job: {ex}");
                return;
            }

        }

    }
}
