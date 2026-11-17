using System;
using System.Collections.Generic;
using System.Globalization;
using Verse;

namespace StoryRecognition.Generation
{
    /// <summary>
    /// Reads the fields the mod needs from the JSON line sipport.exe prints to stdout.
    /// Fields are looked up by name, so their order in the JSON doesn't matter. A missing
    /// field logs a warning and gives an empty result (or null for single values).
    /// </summary>
    public static class PreprocessJsonParser
    {
        // The pipeline reads several fields from the same output, so keep the last parse
        private static readonly object cacheLock = new object();
        private static string cachedJson;
        private static Dictionary<string, object> cachedRoot;

        // --- select / preprocess output ------------------------------------

        public static List<string> ExtractUniqueLogs(string json) => GetStringList(json, "unique_logs");

        public static List<string> ExtractUniqueLogsAfterFiltering(string json) => GetStringList(json, "unique_logs_after_filtering");

        public static List<string> ExtractFinalLogPoolShort(string json) => GetStringList(json, "final_log_pool_short");

        public static List<string> ExtractFinalLogPoolFull(string json) => GetStringList(json, "final_log_pool_full");

        public static List<string> ExtractFinalLogPoolLabels(string json) => GetStringList(json, "final_log_pool_labels");

        /// <summary>How many times each (short) log appeared in the raw event log.</summary>
        public static Dictionary<string, int> ExtractCounts(string json)
        {
            var result = new Dictionary<string, int>();

            foreach (var entry in GetObject(json, "counts"))
            {
                if (entry.Value is long count)
                    result[entry.Key] = (int)count;
            }

            return result;
        }

        /// <summary>Visibility tag ("V"/"NV") of each (short) log.</summary>
        public static Dictionary<string, string> ExtractVisibility(string json) => GetStringMap(json, "visibility");

        /// <summary>Full log line for each short log.</summary>
        public static Dictionary<string, string> ExtractShortToFullLogDict(string json) => GetStringMap(json, "short_to_full");

        // --- generate output -----------------------------------------------

        /// <summary>The "error" field: null if the command succeeded.</summary>
        public static string ExtractError(string json) => GetOptionalString(json, "error");

        /// <summary>The "mode" field, as sipport.exe sends it ("narrative" or "dialogue").</summary>
        public static string ExtractMode(string json) => GetOptionalString(json, "mode");

        /// <summary>The generated story, or null if generation failed.</summary>
        public static string ExtractStory(string json) => GetOptionalString(json, "story");

        // --- reference_sifting_channel output --------------------------------

        /// <summary>
        /// The selected event/reference log pairs, lowest NCD first. Each pair has
        /// event_log_short/full, r_log_short/full, event_index, r_index and ncd.
        /// </summary>
        public static List<Dictionary<string, object>> ExtractSelectedPairs(string json)
        {
            var result = new List<Dictionary<string, object>>();

            foreach (object item in GetArray(json, "selected_pairs"))
            {
                if (item is Dictionary<string, object> pair)
                    result.Add(pair);
            }

            return result;
        }

        /// <summary>Flattens selected pairs into full logs: each pair's event log, then its reference log.</summary>
        public static List<string> GetFullLogsFromSelectedPairs(List<Dictionary<string, object>> selectedPairs)
        {
            List<string> logs = new List<string>();

            foreach (var pair in selectedPairs)
            {
                if (pair.TryGetValue("event_log_full", out object eventLog))
                    logs.Add(eventLog?.ToString() ?? "");

                if (pair.TryGetValue("r_log_full", out object referenceLog))
                    logs.Add(referenceLog?.ToString() ?? "");
            }

            return logs;
        }

        // --- helpers ------------------------------------------------------------

        private static Dictionary<string, object> Root(string json)
        {
            lock (cacheLock)
            {
                if (ReferenceEquals(json, cachedJson))
                    return cachedRoot;

                Dictionary<string, object> root;
                try
                {
                    root = JsonReader.Parse(json) as Dictionary<string, object>;
                    if (root == null)
                        Log.Error("[IGN_P] [JSON] sipport.exe output is not a JSON object.");
                }
                catch (FormatException ex)
                {
                    Log.Error($"[IGN_P] [JSON] Could not parse sipport.exe output: {ex.Message}");
                    root = null;
                }

                cachedJson = json;
                cachedRoot = root ?? new Dictionary<string, object>();
                return cachedRoot;
            }
        }

        private static bool TryGetField(string json, string key, out object value)
        {
            if (Root(json).TryGetValue(key, out value))
                return true;

            Log.Warning($"[IGN_P] [JSON] Field '{key}' missing from sipport.exe output.");
            return false;
        }

        private static List<object> GetArray(string json, string key) =>
            TryGetField(json, key, out object value) && value is List<object> list ? list : new List<object>();

        private static Dictionary<string, object> GetObject(string json, string key) =>
            TryGetField(json, key, out object value) && value is Dictionary<string, object> obj ? obj : new Dictionary<string, object>();

        private static List<string> GetStringList(string json, string key)
        {
            var result = new List<string>();
            foreach (object item in GetArray(json, key))
            {
                if (item is string s)
                    result.Add(s);
            }
            return result;
        }

        private static Dictionary<string, string> GetStringMap(string json, string key)
        {
            var result = new Dictionary<string, string>();
            foreach (var entry in GetObject(json, key))
            {
                if (entry.Value is string s)
                    result[entry.Key] = s;
            }
            return result;
        }

        /// <summary>A string field that may be null (or absent); other value types are converted to text.</summary>
        private static string GetOptionalString(string json, string key)
        {
            if (!Root(json).TryGetValue(key, out object value) || value == null)
                return null;

            return value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
        }
    }
}
