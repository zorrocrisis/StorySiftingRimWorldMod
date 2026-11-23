using System;
using StoryRecognition.Dialogue;
using Xunit;

namespace StoryRecognition.Tests
{
    public class DialogueFileTests
    {
        private const string Entry1 =
            "{ \"colonist\": \"Tico Petersen\", \"line\": \"[N], did you see that wolf?\", " +
            "\"reported\": \"Tico said he saw a wolf.\", \"reply\": \"Yeah, it kept its distance.\" }";

        private const string Entry2 =
            "{ \"colonist\": \"Lidia Schmitt\", \"line\": \"[N], my shot dropped that walrus.\", " +
            "\"reported\": \"Stench said she dropped a walrus.\", \"reply\": \"Nice shot.\" }";

        [Fact]
        public void Reads_a_fenced_llm_answer()
        {
            var entries = DialogueFile.Parse("```json\n[\n  " + Entry1 + "\n]\n```");

            var e = Assert.Single(entries);
            Assert.Equal("Tico Petersen", e.Colonist);
            Assert.Equal("[N], did you see that wolf?", e.Line);
            Assert.Equal("Tico said he saw a wolf.", e.Reported);
            Assert.Equal("Yeah, it kept its distance.", e.Reply);
        }

        [Fact]
        public void Reads_generations_merged_into_one_array()
        {
            // What GeneralUtils.AppendJsonArrayAsync leaves after a second generation
            string merged = "```json\n[\n  " + Entry1 + "\n,\r\n\n  " + Entry2 + "\n]\n```\r\n";

            var entries = DialogueFile.Parse(merged);

            Assert.Equal(new[] { "Tico Petersen", "Lidia Schmitt" }, entries.ConvertAll(e => e.Colonist));
        }

        [Fact]
        public void Quotes_inside_a_line_are_kept()
        {
            // The old regex reader cut the line at the first inner quote
            var e = Assert.Single(DialogueFile.Parse(
                "[{\"colonist\":\"Tico Petersen\",\"line\":\"[N], he yelled \\\"run!\\\" and ran.\",\"reported\":\"r\",\"reply\":\"ok\"}]"));

            Assert.Equal("[N], he yelled \"run!\" and ran.", e.Line);
        }

        [Fact]
        public void Field_order_does_not_matter_and_missing_optional_fields_are_empty()
        {
            var e = Assert.Single(DialogueFile.Parse("[{\"line\":\"[N], hi.\",\"colonist\":\" Tico Petersen \"}]"));

            Assert.Equal("Tico Petersen", e.Colonist);   // trimmed
            Assert.Equal("", e.Reported);
            Assert.Equal("", e.Reply);
        }

        [Fact]
        public void Entries_without_a_colonist_or_line_are_skipped()
        {
            var entries = DialogueFile.Parse("[{\"line\":\"no speaker\"}, {\"colonist\":\"Tico\"}, \"text\", " + Entry2 + "]");

            Assert.Equal("Lidia Schmitt", Assert.Single(entries).Colonist);
        }

        [Theory]
        [InlineData("")]
        [InlineData("Sorry, I can't help with that.")]
        [InlineData("```json\n[ { \"colonist\": \"Tico\", \"line\": \"cut off")]
        [InlineData("[ {\"colonist\": \"Tico\", \"line\": \"x\" ]")]
        public void Rejects_text_without_a_valid_array(string text)
        {
            Assert.Throws<FormatException>(() => DialogueFile.Parse(text));
        }
    }
}
