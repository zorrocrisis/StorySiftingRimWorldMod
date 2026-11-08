using HarmonyLib;
using RimWorld;
using System.Collections.Generic;
using System.Linq;
using Verse;
using static StoryRecognition.MainEventLogGatherer;

namespace StoryRecognition.Patches
{
    // Register archives/letters (events)
    [HarmonyPatch(typeof(Archive), nameof(Archive.Add))]
    public static class Archive_Post_Add_Patch
    {
        static bool Prepare() => LogConfig.EnableArchiveLogs;

        static void Postfix(IArchivable archivable)
        {
            if (archivable != null)
            {
                // So we don't create an endless loop of retelling
                if(archivable.ArchivedLabel.Contains("Latest Story") ||
                        archivable.ArchivedTooltip.Contains("@"))
                {
                    return;
                }

                int timestamp = Find.TickManager.TicksAbs - Find.TickManager.TicksGame + archivable.CreatedTicksGame;
                IntVec3 location = new IntVec3(0, 0, 0);
                List<Thing> participatingThings = new List<Thing>();
                List<string> participatingThingsIDsList = new List<string>();


                if (archivable.LookTargets != null && archivable.LookTargets.PrimaryTarget.Cell != null)
                {
                    location = archivable.LookTargets.PrimaryTarget.Cell;

                    // Try to get participating things
                    participatingThings = archivable.LookTargets.targets
                                                        .Select(item => item.Thing)
                                                        .Where(item => item != null)
                                                        .ToList();
                }

                // If the event does not have participants, mention this in the log
                if(participatingThings.Count == 0)
                {
                    participatingThingsIDsList.Add("NoSpecifiedActor");
                }
                else
                {
                    participatingThingsIDsList = participatingThings.Select(t => t.ThingID).ToList();

                }

                string info = $"ARC_Timestamp_{timestamp}_Location_{location}_ID_L{ExtractLoadIdSuffix(archivable.GetUniqueLoadID())}_Actors_{participatingThingsIDsList.Join()}_FullInfo_{archivable.ArchivedTooltip}";
                LogTagProcessingAndStoring(info, IsOnScreen(location));

            }
        }
    }
}
