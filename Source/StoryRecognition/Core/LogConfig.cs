namespace StoryRecognition
{
    /// <summary>
    /// Switches for which game events get logged. Each Harmony patch in Patches/
    /// checks its flag in Prepare(), so a disabled patch is never applied.
    /// </summary>
    public static class LogConfig
    {
        // Event logs
        public const bool EnableBattleLogs = true;
        public const bool EnableSocialLogs = true;
        public const bool EnableArchiveLogs = true;
        public const bool EnableHealthLogs = true;
        public const bool EnableJobLogs = true;

        // Demo: stop the player from speeding time beyond Normal, so event pacing
        // stays consistent for story capture. Previously tied to ENABLE_DEMO.
        public const bool CapTimeSpeed = false;
    }
}
