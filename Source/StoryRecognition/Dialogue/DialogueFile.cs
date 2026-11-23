using System;
using System.Collections.Generic;
using StoryRecognition.Generation;

namespace StoryRecognition.Dialogue
{
    /// <summary>One generated dialogue entry for a colonist.</summary>
    public class DialogueEntry
    {
        public string Colonist;   // the colonist's full name, as the LLM wrote it
        public string Line;       // what they say; "[N]" stands for the listener's name
        public string Reported;   // the same news retold by someone else
        public string Reply;      // the listener's answer
    }

    /// <summary>
    /// Reads generated_dialogue.txt: the LLM's answer as written, i.e. a JSON array of
    /// {"colonist","line","reported","reply"} objects, usually wrapped in ```json fences,
    /// with later generations merged into the same array. Pure logic, covered by unit tests.
    /// </summary>
    public static class DialogueFile
    {
        /// <summary>
        /// The entries in <paramref name="text"/>. Entries without a colonist or a line are
        /// skipped; a missing reported version or reply becomes "". Throws
        /// <see cref="FormatException"/> if there's no valid JSON array.
        /// </summary>
        public static List<DialogueEntry> Parse(string text)
        {
            int start = text.IndexOf('[');
            int end = text.LastIndexOf(']');

            if (start < 0 || end < start)
                throw new FormatException("No JSON array found in the dialogue file.");

            // Everything around the array (```json fences, stray text) is ignored
            if (!(JsonReader.Parse(text.Substring(start, end - start + 1)) is List<object> items))
                throw new FormatException("The dialogue file is not a JSON array.");

            var entries = new List<DialogueEntry>();

            foreach (object item in items)
            {
                if (!(item is Dictionary<string, object> fields))
                    continue;

                var entry = new DialogueEntry
                {
                    Colonist = Field(fields, "colonist").Trim(),
                    Line = Field(fields, "line"),
                    Reported = Field(fields, "reported"),
                    Reply = Field(fields, "reply"),
                };

                if (entry.Colonist.Length > 0 && entry.Line.Length > 0)
                    entries.Add(entry);
            }

            return entries;
        }

        private static string Field(Dictionary<string, object> fields, string key) =>
            fields.TryGetValue(key, out object value) && value is string s ? s : "";
    }
}
