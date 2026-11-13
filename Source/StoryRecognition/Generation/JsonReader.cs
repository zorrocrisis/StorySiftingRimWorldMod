using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace StoryRecognition.Generation
{
    /// <summary>
    /// Minimal, dependency-free JSON reader (RFC 8259) for the output of sipport.exe.
    /// Written in-house because a bundled JSON library can clash with other mods' copies
    /// under RimWorld's Mono / .NET Framework 4.7.2.
    /// </summary>
    /// <remarks>
    /// Values map to: object -> Dictionary&lt;string, object&gt;, array -> List&lt;object&gt;,
    /// string -> string, integer -> long, other numbers -> double, true/false -> bool,
    /// null -> null.
    /// </remarks>
    public static class JsonReader
    {
        /// <summary>Parses a JSON document. Throws <see cref="FormatException"/> if it's invalid.</summary>
        public static object Parse(string json)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));

            var parser = new Parser(json);
            parser.SkipWhitespace();
            object value = parser.ParseValue();
            parser.SkipWhitespace();

            if (!parser.AtEnd)
                throw parser.Error("Unexpected text after the JSON value");

            return value;
        }

        private class Parser
        {
            private readonly string text;
            private int pos;

            public Parser(string text)
            {
                this.text = text;
            }

            public bool AtEnd => pos >= text.Length;

            public FormatException Error(string message) =>
                new FormatException($"{message} at position {pos}.");

            public void SkipWhitespace()
            {
                while (pos < text.Length && (text[pos] == ' ' || text[pos] == '\t' || text[pos] == '\n' || text[pos] == '\r'))
                    pos++;
            }

            public object ParseValue()
            {
                if (AtEnd)
                    throw Error("Unexpected end of JSON");

                char c = text[pos];
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return ParseString();
                    case 't': ExpectWord("true"); return true;
                    case 'f': ExpectWord("false"); return false;
                    case 'n': ExpectWord("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                            return ParseNumber();
                        throw Error($"Unexpected character '{c}'");
                }
            }

            private Dictionary<string, object> ParseObject()
            {
                var result = new Dictionary<string, object>();
                pos++; // '{'
                SkipWhitespace();

                if (Peek() == '}')
                {
                    pos++;
                    return result;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (Peek() != '"')
                        throw Error("Expected a string key");

                    string key = ParseString();
                    SkipWhitespace();
                    Expect(':');
                    SkipWhitespace();
                    result[key] = ParseValue();
                    SkipWhitespace();

                    char next = Next();
                    if (next == '}')
                        return result;
                    if (next != ',')
                        throw Error("Expected ',' or '}' in object");
                }
            }

            private List<object> ParseArray()
            {
                var result = new List<object>();
                pos++; // '['
                SkipWhitespace();

                if (Peek() == ']')
                {
                    pos++;
                    return result;
                }

                while (true)
                {
                    SkipWhitespace();
                    result.Add(ParseValue());
                    SkipWhitespace();

                    char next = Next();
                    if (next == ']')
                        return result;
                    if (next != ',')
                        throw Error("Expected ',' or ']' in array");
                }
            }

            private string ParseString()
            {
                pos++; // opening quote
                var sb = new StringBuilder();

                while (true)
                {
                    if (AtEnd)
                        throw Error("Unterminated string");

                    char c = text[pos++];

                    if (c == '"')
                        return sb.ToString();

                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }

                    if (AtEnd)
                        throw Error("Unterminated escape sequence");

                    char escaped = text[pos++];
                    switch (escaped)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            // Each \uXXXX is one UTF-16 unit, so surrogate pairs (e.g. emoji)
                            // come out right when appended one after the other.
                            if (pos + 4 > text.Length ||
                                !ushort.TryParse(text.Substring(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code))
                                throw Error("Invalid \\u escape");
                            sb.Append((char)code);
                            pos += 4;
                            break;
                        default:
                            throw Error($"Invalid escape '\\{escaped}'");
                    }
                }
            }

            private object ParseNumber()
            {
                int start = pos;
                bool isInteger = true;

                if (Peek() == '-') pos++;
                while (pos < text.Length && char.IsDigit(text[pos])) pos++;

                if (Peek() == '.')
                {
                    isInteger = false;
                    pos++;
                    while (pos < text.Length && char.IsDigit(text[pos])) pos++;
                }

                if (Peek() == 'e' || Peek() == 'E')
                {
                    isInteger = false;
                    pos++;
                    if (Peek() == '+' || Peek() == '-') pos++;
                    while (pos < text.Length && char.IsDigit(text[pos])) pos++;
                }

                string number = text.Substring(start, pos - start);

                if (isInteger && long.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out long whole))
                    return whole;

                if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double real))
                    return real;

                throw Error($"Invalid number '{number}'");
            }

            private void ExpectWord(string word)
            {
                if (string.CompareOrdinal(text, pos, word, 0, word.Length) != 0)
                    throw Error($"Expected '{word}'");
                pos += word.Length;
            }

            private void Expect(char c)
            {
                if (Next() != c)
                    throw Error($"Expected '{c}'");
            }

            private char Peek() => AtEnd ? '\0' : text[pos];

            private char Next()
            {
                if (AtEnd)
                    throw Error("Unexpected end of JSON");
                return text[pos++];
            }
        }
    }
}
