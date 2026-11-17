using HarmonyLib;
using System.Collections.Generic;
using System.Linq;
using Verse;
using static StoryRecognition.MainEventLogGatherer;

namespace StoryRecognition.Patches
{
    // Register social logs
    [HarmonyPatch(typeof(PlayLog), nameof(PlayLog.Add))]
    public static class PlayLog_Post_Add_Patch
    {
        static bool Prepare() => ModConfig.EnableSocialLogs;

        static void Postfix(LogEntry entry)
        {
            if (entry != null)
            {
                string briefInteractionString = entry.ToString();

                // Fetch things (pawns) which are involved in the social log entry
                IEnumerable<Thing> participatingThings = entry.GetConcerns();
                List<string> participatingThingsIDsList = participatingThings.Select(t => t.ThingID).ToList();


                if (participatingThings.Count() != 0)
                {
                    IntVec3 location = participatingThings.First<Thing>().Position;
                    

                    string info = $"SL_Timestamp_{entry.Timestamp}_Location_{location}_ID_S{entry.LogID}_Actors_{participatingThingsIDsList.Join()}_FullInfo_{entry.ToGameStringFromPOV(participatingThings.First() as Pawn)}";
                    LogTagProcessingAndStoring(info, IsOnScreen(location));
                }
                else
                {
                    ModLog.Info("Events", $"Social log entry {entry.LogID} has no participants, not logged.");
                }
            }
        }
    }
}
