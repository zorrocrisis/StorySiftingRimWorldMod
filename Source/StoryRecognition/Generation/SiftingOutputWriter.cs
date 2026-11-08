using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace StoryRecognition.Generation
{
    /// <summary>
    /// Writes the results returned by the Python module (deduplicated logs, final log
    /// pools, cast block) to the session folder.
    /// </summary>
    public static class SiftingOutputWriter
    {
        public static async Task WriteCastBlockToFile(string castBlock)
        {
            // Write the cast block to a file for inspection
            Directory.CreateDirectory(Path.GetDirectoryName(ModPaths.GeneratedCastBlockFilePath));
            await GeneralUtils.WriteAllLinesToFileAsync(ModPaths.GeneratedCastBlockFilePath, new List<string> { castBlock });
        }

        public static async Task WriteUniqueLogsToFiles(List<string> uniqueLogs, List<string> uniqueLogsAfterFiltering,
                                                        Dictionary<string, int> counts, Dictionary<string, string> visibility)
        {
            // Write the unique logs (with counts) to a file for inspection
            await GeneralUtils.WriteAllLinesToFileAsync(ModPaths.DeduplicatedLogsFilePath, GeneralUtils.FormatLogsWithCounts(uniqueLogs, counts));

            // Write the unique logs after filtering (with counts) to a file for inspection
            List<string> temp = GeneralUtils.FormatLogsWithCountsAndVisibility(uniqueLogsAfterFiltering, counts, visibility);
            await GeneralUtils.WriteAllLinesToFileAsync(ModPaths.SiftedShortLogsFilePath, temp);
        }

        public static async Task WriteFinalLogsToFiles(List<string> finalLogs,
                                                       Dictionary<string, int> counts, Dictionary<string, string> visibility)
        {
            List<string> temp = GeneralUtils.FormatLogsWithCountsAndVisibility(finalLogs, counts, visibility);
            await GeneralUtils.WriteAllLinesToFileAsync(ModPaths.SiftedShortLogsFilePath, temp);
        }

        public static async Task WriteFinalFullLogsToFiles(List<string> finalFullLogs, Dictionary<string, string> shortToFull,
                                                           Dictionary<string, int> counts, Dictionary<string, string> visibility, string path)
        {
            Dictionary<string, int> fullLogCounts = new Dictionary<string, int>();
            Dictionary<string, string> fullLogVisibility = new Dictionary<string, string>();

            foreach (string finalLog in finalFullLogs)
            {
                string shortLog = shortToFull
                    .FirstOrDefault(kvp => kvp.Value == finalLog).Key;

                if (shortLog == null)
                    continue;

                if (counts.TryGetValue(shortLog, out int count))
                    fullLogCounts[finalLog] = count;

                if (visibility.TryGetValue(shortLog, out string vis))
                    fullLogVisibility[finalLog] = vis;
            }

            List<string> temp = GeneralUtils.FormatLogsWithCountsAndVisibility(
                finalFullLogs, fullLogCounts, fullLogVisibility);

            await GeneralUtils.WriteAllLinesToFileAsync(path, temp);
        }
    }
}
