using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Verse;

namespace StoryRecognition
{

    public static class PreprocessJsonParser
    {
        // Matches one JSON string token, including its surrounding quotes,
        // correctly handling escaped quotes/backslashes inside it
        // (so `"he said \"hi\""` is treated as ONE token, not three).
        // Every field-specific pattern below is built on top of this.
        private const string JsonStringToken = "\"(?:[^\"\\\\]|\\\\.)*\"";

        /// <summary>
        /// Extracts unique_logs : [ ... ] -- bounded up to the next known
        /// key ("counts") rather than the next literal ']', so a log line
        /// containing a literal ']' character can't truncate the match early.
        /// </summary>
        public static List<string> ExtractUniqueLogs(string json)
        {
            var match = Regex.Match(
                json,
                "\"unique_logs\"\\s*:\\s*\\[(?<body>.*?)\\]\\s*,\\s*\"visibility\"",
                RegexOptions.Singleline);

            return ExtractStringTokens(match);
        }

        /// <summary>
        /// Extracts counts : { "log text": 3, ... } -- bounded up to the
        /// next known key ("unique_logs_after_filtering").
        /// </summary>
        public static Dictionary<string, int> ExtractCounts(string json)
        {
            var result = new Dictionary<string, int>();

            var objectMatch = Regex.Match(
                json,
                "\"counts\"\\s*:\\s*\\{(?<body>.*?)\\}\\s*,\\s*\"unique_logs\"",
                RegexOptions.Singleline);

            if (!objectMatch.Success)
                return result;

            var pairPattern = $"(?<key>{JsonStringToken})\\s*:\\s*(?<value>-?\\d+)";

            foreach (Match pair in Regex.Matches(objectMatch.Groups["body"].Value, pairPattern))
            {
                string key = UnescapeJsonString(pair.Groups["key"].Value);
                int value = int.Parse(pair.Groups["value"].Value);
                result[key] = value;
            }

            return result;
        }

        public static Dictionary<string, int> ExtractReferenceCounts1(string json)
        {
            var result = new Dictionary<string, int>();

            var objectMatch = Regex.Match(
                json,
                "\"counts\"\\s*:\\s*\\{(?<body>.*?)\\}\\s*",
                RegexOptions.Singleline);

            if (!objectMatch.Success)
            {
                Log.Warning("[IGN_P] [ExtractReferenceCounts] No match");
                return result;


            }
            var pairPattern = $"(?<key>{JsonStringToken})\\s*:\\s*(?<value>-?\\d+)";

            foreach (Match pair in Regex.Matches(objectMatch.Groups["body"].Value, pairPattern))
            {
                string key = UnescapeJsonString(pair.Groups["key"].Value);
                int value = int.Parse(pair.Groups["value"].Value);
                result[key] = value;
            }

            return result;
        }

        /// <summary>
        /// Extracts unique_logs_after_filtering : [ ... ] -- bounded up to
        /// the next known key ("most_anomalous_log").
        /// </summary>
        public static List<string> ExtractUniqueLogsAfterFiltering(string json)
        {
            var match = Regex.Match(
                json,
                "\"visibility\"\\s*:\\s*\\{.*?\\}\\s*,\\s*\"unique_logs_after_filtering\"\\s*:\\s*\\[(?<body>.*?)\\]",
                RegexOptions.Singleline);

            return ExtractStringTokens(match);
        }

        private static List<string> ExtractStringTokens(Match arrayMatch)
        {
            var result = new List<string>();
            if (!arrayMatch.Success)
                return result;

            foreach (Match token in Regex.Matches(arrayMatch.Groups["body"].Value, JsonStringToken))
            {
                result.Add(UnescapeJsonString(token.Value));
            }
            return result;
        }

        // Bounded up to the next known key, same pattern as the existing extractors.

        public static Dictionary<string, string> ExtractVisibility(string json)
        {
            var result = new Dictionary<string, string>();

            var objectMatch = Regex.Match(
                json,
                "\"visibility\"\\s*:\\s*\\{(?<body>.*?)\\}\\s*,\\s*\"unique_logs_after_filtering\"",
                RegexOptions.Singleline);

            if (!objectMatch.Success)
            {
                Log.Warning("[IGN_P] [ExtractVisibility] No match");
                return result;
            }

            var pairPattern = $"(?<key>{JsonStringToken})\\s*:\\s*(?<value>{JsonStringToken})";

            foreach (Match pair in Regex.Matches(objectMatch.Groups["body"].Value, pairPattern))
            {
                string key = UnescapeJsonString(pair.Groups["key"].Value);
                string value = UnescapeJsonString(pair.Groups["value"].Value);

                result[key] = value;
            }

            return result;
        }

        public static Dictionary<string, string> ExtractReferenceVisibility1(string json)
        {
            var result = new Dictionary<string, string>();

            var objectMatch = Regex.Match(
                json,
                "\"visibility\"\\s*:\\s*\\{(?<body>.*?)\\}\\s*",
                RegexOptions.Singleline);

            if (!objectMatch.Success)
            {
                Log.Warning("[IGN_P] [ExtractVisibility] No match");
                return result;
            }

            var pairPattern = $"(?<key>{JsonStringToken})\\s*:\\s*(?<value>{JsonStringToken})";

            foreach (Match pair in Regex.Matches(objectMatch.Groups["body"].Value, pairPattern))
            {
                string key = UnescapeJsonString(pair.Groups["key"].Value);
                string value = UnescapeJsonString(pair.Groups["value"].Value);

                result[key] = value;
            }

            return result;
        }


        public static Dictionary<string, string> ExtractShortToFullLogDict(string json)
        {
            var result = new Dictionary<string, string>();

            var match = Regex.Match(
                json,
                "\"highest_ncd\"\\s*:\\s*\\{.*?\\}\\s*,\\s*\"short_to_full\"\\s*:\\s*\\[(?<body>.*?)\\]",
                RegexOptions.Singleline);

            if (!match.Success)
            {
                Log.Warning("[IGN_P] [ExtractVisibility] No match");
                return result;
            }

            var pairPattern = $"(?<key>{JsonStringToken})\\s*:\\s*(?<value>{JsonStringToken})";

            foreach (Match pair in Regex.Matches(match.Groups["body"].Value, pairPattern))
            {
                string key = UnescapeJsonString(pair.Groups["key"].Value);
                string value = UnescapeJsonString(pair.Groups["value"].Value);

                result[key] = value;
            }

            return result;
        }

        public static Dictionary<string, string> ExtractReferenceShortToFullLogDict1(string json)
        {
            var result = new Dictionary<string, string>();

            var match = Regex.Match(
                 json,
                 "\"short_to_full\"\\s*:\\s*\\{(?<body>.*?)\\}",
                 RegexOptions.Singleline);

            if (!match.Success)
            {
                Log.Warning("[IGN_P] [ExtractReferenceShortToFullLogDict] No match");
                return result;
            }

            var pairPattern = $"(?<key>{JsonStringToken})\\s*:\\s*(?<value>{JsonStringToken})";

            foreach (Match pair in Regex.Matches(match.Groups["body"].Value, pairPattern))
            {
                string key = UnescapeJsonString(pair.Groups["key"].Value);
                string value = UnescapeJsonString(pair.Groups["value"].Value);

                result[key] = value;
            }

            return result;
        }

        public static List<string> ExtractFinalLogPoolShort(string json)
        {
            var match = Regex.Match(
                json,
                "\"final_log_pool_short\"\\s*:\\s*\\[(?<body>.*?)\\]\\s*,\\s*\"final_log_pool_full\"",
                RegexOptions.Singleline);
            return ExtractStringTokens(match);
        }

        public static List<string> ExtractFinalLogPoolFull(string json)
        {
            var match = Regex.Match(
                json,
                "\"final_log_pool_full\"\\s*:\\s*\\[(?<body>.*?)\\]\\s*,\\s*\"final_log_pool_labels\"",
                RegexOptions.Singleline);
            return ExtractStringTokens(match);
        }

        public static List<string> ExtractFinalLogPoolLabels(string json)
        {
            var match = Regex.Match(
                json,
                "\"final_log_pool_labels\"\\s*:\\s*\\[(?<body>.*?)\\]\\s*,\\s*\"error\"",
                RegexOptions.Singleline);
            return ExtractStringTokens(match);
        }

        // "error" is either `null` or a quoted string -- returns null for the former.
        public static string ExtractError(string json)
        {
            var match = Regex.Match(
                json,
                $"\"error\"\\s*:\\s*(?<value>null|{JsonStringToken})",
                RegexOptions.Singleline);

            if (!match.Success)
                return null;

            string value = match.Groups["value"].Value;
            return value == "null" ? null : UnescapeJsonString(value);
        }

        // "mode" is either `dialogue` or 'narrative'.
        public static string ExtractMode(string json)
        {
            var match = Regex.Match(
                json,
                $"\"mode\"\\s*:\\s*(?<value>null|{JsonStringToken})",
                RegexOptions.Singleline);

            if (!match.Success)
                return null;

            string value = match.Groups["value"].Value;
            return value == "null" ? null : UnescapeJsonString(value);
        }

        // story is either null or a JSON string -- same pattern as ExtractError.
        public static string ExtractStory(string json)
        {
            var match = Regex.Match(
                json,
                $"\"story\"\\s*:\\s*(?<value>null|{JsonStringToken})",
                RegexOptions.Singleline);

            if (!match.Success)
                return null;

            string value = match.Groups["value"].Value;
            return value == "null" ? null : UnescapeJsonString(value);
        }

        public static List<Dictionary<string, object>> ExtractSelectedPairs(string json)
        {
            var result = new List<Dictionary<string, object>>();

            var match = Regex.Match(json, "\"selected_pairs\"\\s*:\\s*\\[");

            if (!match.Success)
            {
                Log.Warning("[IGN_P] [ExtractSelectedPairs] No match");
                return result;
            }

            int pos = match.Index + match.Length;
            int depth = 0;
            bool inString = false;
            bool escaped = false;
            int objectStart = -1;

            for (int i = pos; i < json.Length; i++)
            {
                char c = json[i];

                if (inString)
                {
                    if (escaped)
                        escaped = false;
                    else if (c == '\\')
                        escaped = true;
                    else if (c == '"')
                        inString = false;

                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                }
                else if (c == '{')
                {
                    if (depth == 0)
                        objectStart = i;

                    depth++;
                }
                else if (c == '}')
                {
                    depth--;

                    if (depth == 0 && objectStart >= 0)
                    {
                        string obj = json.Substring(objectStart, i - objectStart + 1);
                        result.Add(ParsePair(obj));
                        objectStart = -1;
                    }
                }
                else if (c == ']' && depth == 0)
                {
                    break;
                }
            }

            return result;
        }

        public static List<string> GetFullLogsFromSelectedPairs(
        List<Dictionary<string, object>> selectedPairs)
        {
            List<string> logs = new List<string>();

            foreach (var pair in selectedPairs)
            {
                if (pair.TryGetValue("event_log_full", out object eventLog))
                {
                    logs.Add(eventLog?.ToString() ?? "");
                }

                if (pair.TryGetValue("r_log_full", out object dialogueLog))
                {
                    logs.Add(dialogueLog?.ToString() ?? "");
                }
            }

            return logs;
        }

        public static List<string> GetShortLogsFromSelectedPairs(
List<Dictionary<string, object>> selectedPairs)
        {
            List<string> logs = new List<string>();

            foreach (var pair in selectedPairs)
            {
                if (pair.TryGetValue("event_log_short", out object eventLog))
                {
                    logs.Add(eventLog?.ToString() ?? "");
                }

                if (pair.TryGetValue("dialogue_log_short", out object dialogueLog))
                {
                    logs.Add(dialogueLog?.ToString() ?? "");
                }
            }

            return logs;
        }

        private static Dictionary<string, object> ParsePair(string obj)
        {
            var pair = new Dictionary<string, object>();

            var fields = Regex.Matches(
                obj,
                "\"(?<key>(?:\\\\.|[^\"\\\\])*)\"\\s*:\\s*(?<value>\"(?:\\\\.|[^\"\\\\])*\"|-?\\d+(?:\\.\\d+)?(?:[eE][+-]?\\d+)?|null|true|false)");

            foreach (Match field in fields)
            {
                string key = UnescapeJsonString("\"" + field.Groups["key"].Value + "\"");
                string value = field.Groups["value"].Value;

                if (value.StartsWith("\""))
                    pair[key] = UnescapeJsonString(value);
                else if (value == "null")
                    pair[key] = null;
                else if (value == "true" || value == "false")
                    pair[key] = value == "true";
                else if (value.Contains(".") || value.Contains("e") || value.Contains("E"))
                    pair[key] = double.Parse(value, CultureInfo.InvariantCulture);
                else
                    pair[key] = long.Parse(value, CultureInfo.InvariantCulture);
            }

            return pair;
        }


        /// <summary>
        /// Un-escapes a JSON string TOKEN (including its surrounding quotes)
        /// back into its literal text value (\" -> ", \n -> newline, etc.).
        /// </summary>
        public static string UnescapeJsonString(string jsonStringToken)
        {
            string inner = jsonStringToken.Substring(1, jsonStringToken.Length - 2);
            var sb = new StringBuilder(inner.Length);

            for (int i = 0; i < inner.Length; i++)
            {
                char c = inner[i];
                if (c == '\\' && i + 1 < inner.Length)
                {
                    char next = inner[i + 1];
                    switch (next)
                    {
                        case '"': sb.Append('"'); i++; break;
                        case '\\': sb.Append('\\'); i++; break;
                        case '/': sb.Append('/'); i++; break;
                        case 'n': sb.Append('\n'); i++; break;
                        case 't': sb.Append('\t'); i++; break;
                        case 'r': sb.Append('\r'); i++; break;
                        case 'b': sb.Append('\b'); i++; break;
                        case 'f': sb.Append('\f'); i++; break;
                        case 'u' when i + 5 < inner.Length:
                            string hex = inner.Substring(i + 2, 4);
                            if (ushort.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                                                 System.Globalization.CultureInfo.InvariantCulture, out ushort code))
                            {
                                sb.Append((char)code);
                                i += 5;
                            }
                            else
                            {
                                sb.Append(c);
                            }
                            break;
                        default:
                            sb.Append(c);
                            break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
    }
}
