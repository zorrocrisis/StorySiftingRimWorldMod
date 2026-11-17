using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Verse;

namespace StoryRecognition
{
    /// <summary>
    /// Buffered writer for the event log files. Game events can fire many times per second
    /// (every finished job, every hediff), so lines are kept in memory and appended to disk
    /// in one go: every <see cref="FlushIntervalSeconds"/>, when a buffer grows past
    /// <see cref="MaxBufferedChars"/>, before a pipeline step reads the logs, and when
    /// leaving the game. Lines keep their order, per file.
    /// </summary>
    public static class EventLogWriter
    {
        private const float FlushIntervalSeconds = 2f;
        private const int MaxBufferedChars = 64 * 1024;

        private static readonly object bufferLock = new object();

        // One buffer per file; a list keeps the flush order stable
        private static readonly Dictionary<string, StringBuilder> buffers = new Dictionary<string, StringBuilder>();
        private static readonly List<string> bufferOrder = new List<string>();

        // Files whose last write failed, so a locked file warns once, not every flush
        private static readonly HashSet<string> failingPaths = new HashSet<string>();

        private static float nextFlushTime;
        private static bool hookedQuit;

        /// <summary>Queues one line (a newline is added) to be appended to the file at <paramref name="path"/>.</summary>
        public static void AppendLine(string path, string line)
        {
            bool flushNow;

            lock (bufferLock)
            {
                if (!buffers.TryGetValue(path, out StringBuilder buffer))
                {
                    buffer = new StringBuilder();
                    buffers[path] = buffer;
                    bufferOrder.Add(path);
                }

                buffer.Append(line).Append('\n');
                flushNow = buffer.Length >= MaxBufferedChars;
            }

            if (flushNow)
                Flush();
        }

        /// <summary>Flushes if the flush interval has passed. Call once per frame/fixed update.</summary>
        public static void FlushIfDue()
        {
            if (!hookedQuit)
            {
                // Last chance to write what's buffered when the game closes
                Application.quitting += Flush;
                hookedQuit = true;
            }

            if (Time.realtimeSinceStartup < nextFlushTime)
                return;

            nextFlushTime = Time.realtimeSinceStartup + FlushIntervalSeconds;
            Flush();
        }

        /// <summary>
        /// Appends everything buffered to disk now. Call before anything reads the event
        /// logs. A file that can't be written keeps its lines for the next flush.
        /// </summary>
        public static void Flush()
        {
            lock (bufferLock)
            {
                foreach (string path in bufferOrder)
                {
                    StringBuilder buffer = buffers[path];
                    if (buffer.Length == 0)
                        continue;

                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        File.AppendAllText(path, buffer.ToString());
                        buffer.Clear();
                        failingPaths.Remove(path);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        if (failingPaths.Add(path))
                            Log.Warning($"[IGN_P] [EventLog] Could not write {path}, will keep retrying: {ex.Message}");
                    }
                }
            }
        }
    }
}
