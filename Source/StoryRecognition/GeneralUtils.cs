using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Verse;
using Verse.Noise;
using static System.Net.Mime.MediaTypeNames;

namespace StoryRecognition
{
    /// <summary>
    /// Thread-safe file I/O helpers shared across the pipeline. All file access goes
    /// through a shared semaphore so concurrent writes from different async/coroutine
    /// paths don't corrupt the same log file.
    /// </summary>
    public static class GeneralUtils
    {

        private static readonly SemaphoreSlim fileSemaphore = new SemaphoreSlim(1, 1);

        /// <summary>Coroutine wrapper for AppendToFileAsync, so it can be started via CoroutineRunner from non-async call sites.</summary>
        public static IEnumerator WriteToFileCoroutine(string path, string content)
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
            }

            Task task = WriteToFileAsync(path, content);

            while (!task.IsCompleted)
                yield return null;

            if (task.Exception != null)
                Log.Warning(task.Exception.ToString());
        }

        /// <summary>Coroutine wrapper for ReadFileAsync, so it can be started via CoroutineRunner from non-async call sites.</summary>
        public static IEnumerator ReadFileCoroutine(string path, Action<List<string>> onComplete = null)
        {
            Task<List<string>> task = ReadFileAsync(path);

            while (!task.IsCompleted)
                yield return null;

            if (task.Exception != null)
            {
                Log.Warning(task.Exception.ToString());
                yield break;
            }

            onComplete?.Invoke(task.Result);
        }


        public static async Task<string[]> ReadAllLinesAsync(string filePath)
        {
            List<string> lines = new List<string>();

            using (StreamReader reader = new StreamReader(filePath, Encoding.UTF8))
            {
                string line;

                while ((line = await reader.ReadLineAsync()) != null)
                {
                    lines.Add(line);
                }
            }

            return lines.ToArray();
        }


        /// <summary>Appends content to the file at path, serialized via fileSemaphore.</summary>
        public static async Task WriteToFileAsync(string path, string content)
        {


            await fileSemaphore.WaitAsync();
            try
            {
                await Task.Run(() => File.AppendAllText(path, content));
            }
            finally
            {
                fileSemaphore.Release();
            }
        }

        /// <summary>Writes all lines to the file at path, serialized via fileSemaphore.</summary>
        public static async Task WriteAllLinesToFileAsync(string path, List<string> content)
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
            }

            await fileSemaphore.WaitAsync();
            try
            {
                await Task.Run(() => File.WriteAllLines(path, content));
            }
            finally
            {
                fileSemaphore.Release();
            }
        }

        /// <summary>Writes all lines to the file at path, serialized via fileSemaphore.</summary>
        public static async Task WriteDictsToFileAsync(string path, List<Dictionary<string, object>> listDict)
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
            }

            await fileSemaphore.WaitAsync();
            try
            {

                using (StreamWriter writer = new StreamWriter(path))
                {
                    foreach (Dictionary<string, object> dictionary in listDict)
                    {
                        foreach (KeyValuePair<string, object> item in dictionary)
                        {
                            await writer.WriteLineAsync($"{item.Key}={item.Value.ToString()}");
                        }

                        // Separate each dictionary with a blank line
                        await writer.WriteLineAsync();
                    }
                }
            }
            finally
            {
                fileSemaphore.Release();
            }
        }

        public static async Task AppendJsonArrayAsync(string path, string content)
        {
            await fileSemaphore.WaitAsync();

            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length == 0)
                {
                    await Task.Run(() => File.AppendAllText(path, content));
                    return;
                }

                List<string> lines =  await Task.Run(() => File.ReadLines(path).ToList());
                string existing = string.Join("", lines);

                content = content.Trim();

                if (content.StartsWith("```json"))
                {
                    content = content.Substring(7).Trim();
                }

                // Now content should be:
                //
                // [
                //   {...}
                // ]
                // ```

                if (content.StartsWith("["))
                {
                    content = content.Substring(1).Trim();
                }

                // Now content should be:
                //
                // 
                //   {...}
                // ]
                // ```

                existing = existing.Trim();

                if (existing.EndsWith("```"))
                {
                    existing = existing.Substring(0, existing.Length - 3).Trim();
                }

                // Remove the final ']'
                if (existing.EndsWith("]"))
                {
                    existing = existing.Substring(0, existing.Length - 1);
                }
                string result =
                                existing +
                                "," +
                                Environment.NewLine +
                                content +
                                Environment.NewLine;

                await Task.Run(() => File.WriteAllText(path, result));
            }
            finally
            {
                fileSemaphore.Release();
            }
        }

        /// <summary>Reads all lines from the file at path, serialized via fileSemaphore.</summary>
        public static async Task<List<string>> ReadFileAsync(string path)
        {
            await fileSemaphore.WaitAsync();
            try
            {
                List<string> lines = await Task.Run(() => File.ReadLines(path).ToList());
                return lines.ToList();
            }
            finally
            {
                fileSemaphore.Release();
            }
        }

        /// <summary>
        /// Enumerates the two modes of operation for the Python script that performs preprocessing and demo
        /// </summary>
        public enum PythonMode
        {
            Preprocess,
            FullDemo,
            PreprocessAndSelect,
            GenerateFromLogs,
            GenerateFromNarrative,
            ReferenceSifting,
        }


        /// <summary>
        /// Formats each log as "{log text}[x{count}]", e.g.
        /// "A(n) guinea pig wandering.[x17]". Logs missing from `counts`
        /// (shouldn't normally happen, but defensive) get "[x0]" instead of
        /// throwing.
        /// </summary>
        public static List<string> FormatLogsWithCounts(List<string> logs, Dictionary<string, int> counts)
        {
            var result = new List<string>(logs.Count);
            foreach (string log in logs)
            {
                int count = counts.TryGetValue(log, out int c) ? c : 0;
                result.Add($"{log}[x{count}]");
            }
            return result;
        }

        /// <summary>
        /// Formats each log as "{description}[x{count}][{V/NV}]" in one pass,
        /// looking counts and visibility up directly from the raw description
        /// text -- no regex needed, since we never reformat an already-tagged
        /// string back into a lookup key.
        /// </summary>
        public static List<string> FormatLogsWithCountsAndVisibility(
            List<string> logs,
            Dictionary<string, int> counts,
            Dictionary<string, string> visibilityTags)
        {
            var result = new List<string>(logs.Count);
            foreach (string log in logs)
            {
                int count = counts.TryGetValue(log, out int c) ? c : 0;
                string visibilityTag = visibilityTags.TryGetValue(log, out string v) ? v : "UNKNOWN";
                result.Add($"{log}[x{count}][{visibilityTag}]");
            }
            return result;
        }


    }
}
