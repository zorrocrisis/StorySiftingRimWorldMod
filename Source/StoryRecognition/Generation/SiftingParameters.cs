using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Verse;

namespace StoryRecognition.Generation
{
    /// <summary>
    /// Reads sifting_parameters.txt ("key: value" per line, # or // for comments),
    /// falling back to built-in defaults if the file is missing.
    /// </summary>
    public static class SiftingParameters
    {
        // Story pipeline (one-key) settings
        public const string TotalLogCountKey = "total_log_count";   // logs taken from both channels together
        public const string ReferenceShareKey = "reference_share";  // 0..1, fraction of those logs from the reference channel

        private const int DefaultTotalLogCount = 12;
        private const float DefaultReferenceShare = 0.5f;

        /// <summary>
        /// Story pipeline targets: the number of logs in the final pool (total_log_count) and
        /// how many of them should come from the reference channel (reference_share of it).
        /// </summary>
        public static (int total, int referenceQuota) GetPipelineTargets(Dictionary<string, string> parameters)
        {
            (int total, float share) = ReadTotalAndShare(parameters);
            int referenceQuota = (int)Math.Round(total * share, MidpointRounding.AwayFromZero);
            return (total, referenceQuota);
        }

        /// <summary>
        /// Splits total_log_count between the two sifting channels according to
        /// reference_share, for running a channel on its own (X key). The reference channel
        /// works in pairs (event log + reference log), so its share is turned into a pair
        /// count; the anomaly channel gets the rest.
        /// </summary>
        public static (int anomalyCount, int referencePairs) GetChannelSizes(Dictionary<string, string> parameters)
        {
            (int total, float share) = ReadTotalAndShare(parameters);

            int referencePairs = (int)Math.Round(total * share / 2.0, MidpointRounding.AwayFromZero);
            int anomalyCount = Math.Max(0, total - referencePairs * 2);

            return (anomalyCount, referencePairs);
        }

        private static (int total, float share) ReadTotalAndShare(Dictionary<string, string> parameters)
        {
            int total = DefaultTotalLogCount;
            float share = DefaultReferenceShare;

            if (parameters.TryGetValue(TotalLogCountKey, out string totalText) &&
                !int.TryParse(totalText, NumberStyles.Integer, CultureInfo.InvariantCulture, out total))
            {
                Log.Warning($"[IGN_P] Invalid {TotalLogCountKey} '{totalText}', using {DefaultTotalLogCount}.");
                total = DefaultTotalLogCount;
            }

            if (parameters.TryGetValue(ReferenceShareKey, out string shareText) &&
                !float.TryParse(shareText, NumberStyles.Float, CultureInfo.InvariantCulture, out share))
            {
                Log.Warning($"[IGN_P] Invalid {ReferenceShareKey} '{shareText}', using {DefaultReferenceShare}.");
                share = DefaultReferenceShare;
            }

            return (Math.Max(0, total), Math.Max(0f, Math.Min(1f, share)));
        }

        public static async Task<Dictionary<string, string>> ReadAsync(string filePath)
        {
            if (!File.Exists(filePath))
            {
                Log.Warning($"[IGN_P] [PythonBridge] Sifting parameters file not found: {filePath}");

                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "ncdThreshold", "0.5" },
                    { "control", "target_count" },
                    { "strategy", "random" },
                    { "target_count", "10" },
                    { "depth", "1"},
                    { "seed", "42" },
                    { TotalLogCountKey, DefaultTotalLogCount.ToString(CultureInfo.InvariantCulture) },
                    { ReferenceShareKey, DefaultReferenceShare.ToString(CultureInfo.InvariantCulture) }
                };
            }

            Dictionary<string, string> parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            string[] lines = await GeneralUtils.ReadAllLinesAsync(filePath);

            foreach (string line in lines)
            {
                string trimmedLine = line.Trim();

                // Ignore empty lines and comments
                if (string.IsNullOrWhiteSpace(trimmedLine) || trimmedLine.StartsWith("#") || trimmedLine.StartsWith("//")) { continue; }

                // Split only on the first colon
                int separatorIndex = trimmedLine.IndexOf(':');

                if (separatorIndex <= 0) { continue; }

                string key = trimmedLine.Substring(0, separatorIndex).Trim();
                string value = trimmedLine.Substring(separatorIndex + 1).Trim();

                if (!string.IsNullOrEmpty(key)) { parameters[key] = value; }
            }

            return parameters;
        }
    }
}
