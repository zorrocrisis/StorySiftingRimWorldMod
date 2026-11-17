using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using StoryRecognition.Generation;
using Xunit;

namespace StoryRecognition.Tests
{
    public class JsonReaderTests
    {
        private static Dictionary<string, object> ParseObject(string json) =>
            Assert.IsType<Dictionary<string, object>>(JsonReader.Parse(json));

        [Fact]
        public void Maps_every_value_type()
        {
            var obj = ParseObject(@"{""i"":1,""neg"":-7,""d"":-2.5,""e"":1e3,""s"":""x"",""t"":true,""f"":false,""n"":null,""a"":[1,""two""],""o"":{}}");

            Assert.Equal(1L, obj["i"]);
            Assert.Equal(-7L, obj["neg"]);
            Assert.Equal(-2.5, obj["d"]);
            Assert.Equal(1000.0, obj["e"]);
            Assert.Equal("x", obj["s"]);
            Assert.Equal(true, obj["t"]);
            Assert.Equal(false, obj["f"]);
            Assert.Null(obj["n"]);
            Assert.Equal(new List<object> { 1L, "two" }, obj["a"]);
            Assert.Empty(Assert.IsType<Dictionary<string, object>>(obj["o"]));
        }

        [Fact]
        public void Decodes_escapes_and_surrogate_pairs()
        {
            var obj = ParseObject(@"{""s"":""q\""b\\s\/n\nt\tué e😀""}");

            Assert.Equal("q\"b\\s/n\nt\tué e\U0001F600", obj["s"]);
        }

        [Fact]
        public void Keeps_raw_unicode_as_is()
        {
            // sipport.exe writes JSON with ensure_ascii=False
            Assert.Equal("Olá — ✓ 😀", ParseObject("{\"s\":\"Olá — ✓ 😀\"}")["s"]);
        }

        [Fact]
        public void Brackets_and_quotes_inside_strings_are_text()
        {
            var obj = ParseObject(@"{""k]"":""a]}b,[{""}");
            Assert.Equal("a]}b,[{", obj["k]"]);
        }

        [Fact]
        public void Tolerates_whitespace_and_keeps_last_duplicate_key()
        {
            var obj = ParseObject(" \r\n\t{ \"a\" : 1 ,\n \"a\" : 2 } \n");
            Assert.Equal(2L, obj["a"]);
        }

        [Fact]
        public void Parses_numbers_the_same_in_any_culture()
        {
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("pt-PT");
                Assert.Equal(0.5, ParseObject(@"{""x"":0.5}")["x"]);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("{")]
        [InlineData(@"{""a"":1,}")]
        [InlineData(@"{""a"" 1}")]
        [InlineData("[1 2]")]
        [InlineData("[1,]")]
        [InlineData(@"{""a"":1} x")]
        [InlineData(@"""abc")]
        [InlineData(@"{""a"":tru}")]
        [InlineData(@"{""a"":""\x""}")]
        [InlineData(@"{""a"":""\u12""}")]
        [InlineData(@"{a:1}")]
        public void Rejects_invalid_json(string json)
        {
            Assert.Throws<FormatException>(() => JsonReader.Parse(json));
        }

        [Fact]
        public void Rejects_null()
        {
            Assert.Throws<ArgumentNullException>(() => JsonReader.Parse(null));
        }
    }
}
