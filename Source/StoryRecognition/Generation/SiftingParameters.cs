using System;
using System.Collections.Generic;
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
                    { "seed", "42" }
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
