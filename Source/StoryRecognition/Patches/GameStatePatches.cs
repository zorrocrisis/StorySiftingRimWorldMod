using HarmonyLib;
using Verse;
using static StoryRecognition.MainEventLogGatherer;

namespace StoryRecognition.Patches
{
    /// <summary>
    /// Flushes the event logs and resets map-loaded state when returning to the main menu.
    /// </summary>
    [HarmonyPatch(typeof(GenScene), nameof(GenScene.GoToMainMenu))]
    public static class GenScene_Post_GoToMainMenu_Patch
    {
        static void Postfix()
        {
            // Don't lose the last buffered event lines of this game
            EventLogWriter.Flush();

            // Map has been unloaded <-> went back to main menu
            if(IsMapLoaded == true)
            {
                IsMapLoaded = false;
            }
        }
    }

    /// <summary>
    /// Prevents the player from speeding up time beyond Normal — used to keep event
    /// pacing consistent for story capture.
    /// </summary>
    [HarmonyPatch(typeof(TickManager), nameof(TickManager.CurTimeSpeed), MethodType.Setter)]
    public static class TickManager_CurTimeSpeed_Cap_Patch
    {
        static bool Prepare() => ModConfig.CapTimeSpeed;

        static void Postfix(TickManager __instance)
        {
            if (__instance.CurTimeSpeed > TimeSpeed.Normal)
            {
                __instance.CurTimeSpeed = TimeSpeed.Normal;
            }
        }
    }
}
