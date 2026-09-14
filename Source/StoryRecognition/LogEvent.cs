using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using Verse;


namespace StoryRecognition
{

     /// <summary>
     /// A single structured game log event, parsed from a raw formatted log line
     /// (see formattedLogPattern below). Represents one battle/social/health/job/archive
     /// entry with its timestamp, location, participants, and description.
     /// </summary>
    public class LogEvent
    {
        public string LogNameType { get; set; }
        public int Timestamp { get; set; }
        public (int x, int y, int z) Location { get; set; }
        public string ID { get; set; }
        public string Description { get; set; }
        public List<string> Actors { get; set; }
        public string CompleteLogID { get; set; }

        /// <summary>How many near-duplicate raw log lines were collapsed into this single event (see LoadUniqueLogsByStringAsync).</summary>
        public int Count { get; set; }

        /// <summary>Whether this event (or any of the duplicates it absorbed) happened on-screen for the player.</summary>
        public bool IsVisible { get; set; }

        
        /// <summary>
        /// Matches raw log lines of the form:
        /// V._&lt;LogType&gt;_Timestamp_&lt;n&gt;_Location_(x, y, z)_ID_&lt;id&gt;_Actors_&lt;a,b,c&gt;_FullInfo_&lt;description&gt;
        /// </summary>
        private static string formattedLogPattern = @"(.+)._(.+)_Timestamp_(\d+)_Location_\((\-?\d+), (\-?\d+), (\-?\d+)\)_ID_([^\s_]+)_Actors_(.+?)_FullInfo_(.+)";

        /// <summary>Full debug representation: timestamp, location, type/ID, and description.</summary>

        public override string ToString()
        {
            return $"[{Timestamp} @ ({Location.x},{Location.y},{Location.z}) {LogNameType}{ID}] {Description}";
        }

        /// <summary>
        /// Compact form used in LLM prompts and log files: just the description, with
        /// optional [xCount] and [V]/[NV] tags appended.
        /// </summary>
        public string ToShortString(bool visibilityTag = false, bool countTag = false)
        {
            string baseText = $"{Description}";

            if (countTag)
            {
                baseText = baseText + $"[x{Count}]";
            }

            if (visibilityTag)
            {
                if(IsVisible)
                    baseText = baseText + $"[V]";
                else
                    baseText = baseText + $"[NV]";
            }

            return baseText;
        }

        /// <summary>Semicolon-joined string of this event's participant IDs, for debug output.</summary>
        public string GetActorsAsString()
        {
            return $"Actors: {string.Join(";", Actors)}";
        }

        /// <summary>
        /// Parses one raw formatted log line into a LogEvent. Returns null (rather than
        /// throwing) if the line doesn't match the expected format — callers must check
        /// for null (see EventLogPreprocessingAsync.BuildEvents).
        /// </summary>
        public static LogEvent ParseLogLine(string line)
        {
            Match match = Regex.Match(line, formattedLogPattern);

            if (!match.Success)
            {
                return null;
            }

            string visibilityTag = match.Groups[1].Value;
            string logType = match.Groups[2].Value;
            int timestamp = int.Parse(match.Groups[3].Value);
            int x = int.Parse(match.Groups[4].Value);
            int y = int.Parse(match.Groups[5].Value);
            int z = int.Parse(match.Groups[6].Value);
            string id = match.Groups[7].Value;
            string actorsRaw = match.Groups[8].Value;
            string description = match.Groups[9].Value.Trim();
            string completeID = logType + id;


            List<string> actors = new List<string>();

            if (actorsRaw != null)
            {
                actors = actorsRaw.Split(',').Select(a => a.Trim()).ToList();
            }

            return new LogEvent
            {
                IsVisible = visibilityTag == "V",
                LogNameType = logType,
                Timestamp = timestamp,
                Location = (x, y, z),
                ID = id,
                Description = description,
                Actors = actors,
                CompleteLogID = completeID
            };
        }
    }
}
