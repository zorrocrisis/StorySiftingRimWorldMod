using HarmonyLib;
using System;
using System.Collections.Generic;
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
                string report = ShortenPawnLabels(__instance.curJob.GetReport(affectedPawn), __instance.curJob);
                string info = $"JOB_Timestamp_{timestamp}_Location_{affectedPawn.Position}_ID_J{ExtractLoadIdSuffix(__instance.curJob.GetUniqueLoadID())}_Actors_{actorID}_FullInfo_{pawnName} {report}";
                LogTagProcessingAndStoring(info, IsOnScreen(affectedPawn.Position));
            }
            catch (Exception ex)
            {
                ModLog.Warn("Events", $"Could not log a finished job: {ex}");
                return;
            }

        }

        /// <summary>
        /// RimWorld's job reports name pawns by their full label, which includes their title
        /// (e.g. "burying Anteater, Shaman (dead) in grave"). The title adds nothing to the
        /// story, so each target pawn's full label is swapped for its short name.
        /// </summary>
        private static string ShortenPawnLabels(string report, Job job)
        {
            foreach (Pawn pawn in TargetPawns(job))
            {
                string fullLabel = pawn.Label;
                string shortLabel = pawn.LabelShort;

                if (!fullLabel.NullOrEmpty() && !shortLabel.NullOrEmpty() && fullLabel != shortLabel)
                    report = report.Replace(fullLabel, shortLabel);
            }

            return report;
        }

        /// <summary>The pawns a job targets, including the pawn inside a targeted corpse.</summary>
        private static IEnumerable<Pawn> TargetPawns(Job job)
        {
            foreach (LocalTargetInfo target in new[] { job.targetA, job.targetB, job.targetC })
            {
                if (AsPawn(target.Thing) is Pawn pawn)
                    yield return pawn;
            }

            foreach (List<LocalTargetInfo> queue in new[] { job.targetQueueA, job.targetQueueB })
            {
                if (queue == null)
                    continue;

                foreach (LocalTargetInfo target in queue)
                {
                    if (AsPawn(target.Thing) is Pawn pawn)
                        yield return pawn;
                }
            }
        }

        private static Pawn AsPawn(Thing thing) => thing as Pawn ?? (thing as Corpse)?.InnerPawn;
    }
}
