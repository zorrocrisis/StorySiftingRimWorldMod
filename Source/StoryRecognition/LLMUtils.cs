using RimWorld;
using StoryRecognition;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using Verse;
using static RimWorld.ColonistBar;

namespace StoryRecognition
{

    public class CoroutineRunner : MonoBehaviour
    {
        private static CoroutineRunner _instance;

        public static CoroutineRunner Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("CoroutineRunner");
                    DontDestroyOnLoad(go);
                    _instance = go.AddComponent<CoroutineRunner>();
                }
                return _instance;
            }
        }
    }

    public static class JsonStringUtils
    {
        public static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";

            StringBuilder sb = new StringBuilder(s.Length + 16);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '\"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else
                            sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        public static string Unescape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";

            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char next = s[i + 1];
                    switch (next)
                    {
                        case 'n': sb.Append('\n'); i++; break;
                        case 'r': sb.Append('\r'); i++; break;
                        case 't': sb.Append('\t'); i++; break;
                        case '"': sb.Append('"'); i++; break;
                        case '\\': sb.Append('\\'); i++; break;
                        case '/': sb.Append('/'); i++; break;
                        case 'u' when i + 5 < s.Length:
                            string hex = s.Substring(i + 2, 4);
                            sb.Append((char)Convert.ToInt32(hex, 16));
                            i += 5;
                            break;
                        default:
                            sb.Append(s[i]);
                            break;
                    }
                }
                else
                {
                    sb.Append(s[i]);
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Loads and caches colonist dialogue lines parsed from the LLM's dialogue output
    /// file. Parsing happens once (when the narrative pipeline finishes), not per
    /// keypress or per proximity check — callers just consume from the in-memory cache.
    /// </summary>
    public static class DialogueManager
    {
        private static readonly Dictionary<string, List<string>> cachedLines = new Dictionary<string, List<string>>();

        /// <summary>
        /// Parses a dialogue file of the form [{"colonist":"...","line":"..."}]  into the
        /// in-memory cache, replacing whatever was cached before. Call this once, right
        /// after the narrative pipeline writes the file — not from input handlers.
        /// </summary>
        public static void LoadFromFile(string path)
        {
            cachedLines.Clear();

            if (!File.Exists(path))
            {
                Log.Warning($"[IGN_P] [DialogueManager] Dialogue file not found: {path}");
                return;
            }


            string rawText = File.ReadAllText(path);

            Log.Warning($"[IGN_P] [DialogueManager] Loading dialogue: {rawText}");

            var regex = new Regex(
            @"\\?""colonist\\?""\s*:\s*\\?""(?<colonist>.*?)\\?""\s*,\s*\\?""line\\?""\s*:\s*\\?""(?<line>.*?)\\?""",
                RegexOptions.Singleline);

            foreach (Match match in regex.Matches(rawText))
            {
                string colonist = match.Groups["colonist"].Value;
                string line = match.Groups["line"].Value;

                if (!cachedLines.TryGetValue(colonist, out List<string> lines))
                    cachedLines[colonist] = lines = new List<string>();

                lines.Add(line);
            }

            Log.Warning($"[IGN_P] [DialogueManager] Loaded dialogue for {cachedLines.ToString()}.");
        }

        /// <summary>Whether pawn has an unconsumed dialogue line waiting — cheap check for proximity scans.</summary>
        public static bool HasDialogueAvailable(Pawn pawn)
        {
            return pawn != null
                && cachedLines.TryGetValue(pawn.Name.ToStringFull, out List<string> lines)
                && lines.Count > 0;
        }

        /// <summary>Shows and consumes (removes) pawn's next cached line, if any. Returns false if none available.</summary>
        public static bool TryShowDialogue(Pawn pawn)
        {
            if (!HasDialogueAvailable(pawn)) return false;

            List<string> lines = cachedLines[pawn.Name.ToStringFull];
            string dialogue = lines[0];
            lines.RemoveAt(0); // consume so it isn't repeated

            Current.Game.GetComponent<SpeechBubbleManager>()
                .ShowBubble(pawn, dialogue, durationTicks: 60 + dialogue.Length * 10);


            string info = $"SL_Timestamp_{Find.TickManager.TicksGame}_Location_{pawn.Position}_ID_S{Find.TickManager.TicksGame}_Actors_{pawn.Name.ToStringShort}_FullInfo_{pawn.Name} said '{dialogue}'";
            MainEventLogGatherer.LogTagProcessingAndStoring(info, MainEventLogGatherer.IsOnScreen(pawn.Position));
            Log.Message(info);

            return true;
        }
    }

}
