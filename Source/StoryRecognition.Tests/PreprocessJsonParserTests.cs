using System.Collections.Generic;
using StoryRecognition.Generation;
using Xunit;

namespace StoryRecognition.Tests
{
    public class PreprocessJsonParserTests
    {
        // Shape of sipport.exe's "select" output (trimmed)
        private const string SelectJson =
            @"{""unique_logs"":[""a"",""b"",""c""],""unique_logs_after_filtering"":[""a"",""c""]," +
            @"""counts"":{""a"":3,""b"":1,""c"":2},""visibility"":{""a"":""V"",""b"":""NV"",""c"":""V""}," +
            @"""short_to_full"":{""a"":""full a"",""c"":""full c""}," +
            @"""final_log_pool_short"":[""c"",""a""],""final_log_pool_full"":[""full c"",""full a""]," +
            @"""final_log_pool_labels"":[""L1"",""L2""],""error"":null}";

        [Fact]
        public void Reads_select_output()
        {
            using (var log = new LogCapture())
            {
                Assert.Equal(new[] { "a", "b", "c" }, PreprocessJsonParser.ExtractUniqueLogs(SelectJson));
                Assert.Equal(new[] { "a", "c" }, PreprocessJsonParser.ExtractUniqueLogsAfterFiltering(SelectJson));
                Assert.Equal(new[] { "c", "a" }, PreprocessJsonParser.ExtractFinalLogPoolShort(SelectJson));
                Assert.Equal(new[] { "full c", "full a" }, PreprocessJsonParser.ExtractFinalLogPoolFull(SelectJson));
                Assert.Equal(new[] { "L1", "L2" }, PreprocessJsonParser.ExtractFinalLogPoolLabels(SelectJson));
                Assert.Equal(new Dictionary<string, int> { { "a", 3 }, { "b", 1 }, { "c", 2 } }, PreprocessJsonParser.ExtractCounts(SelectJson));
                Assert.Equal("NV", PreprocessJsonParser.ExtractVisibility(SelectJson)["b"]);
                Assert.Equal("full c", PreprocessJsonParser.ExtractShortToFullLogDict(SelectJson)["c"]);
                Assert.Null(PreprocessJsonParser.ExtractError(SelectJson));
                Assert.Empty(log.Lines);
            }
        }

        [Fact]
        public void Key_order_does_not_matter()
        {
            string reordered = @"{""final_log_pool_full"":[""x""],""error"":""none"",""unique_logs"":[""u""]}";

            Assert.Equal(new[] { "x" }, PreprocessJsonParser.ExtractFinalLogPoolFull(reordered));
            Assert.Equal(new[] { "u" }, PreprocessJsonParser.ExtractUniqueLogs(reordered));
            Assert.Equal("none", PreprocessJsonParser.ExtractError(reordered));
        }

        [Fact]
        public void Missing_field_gives_empty_result_and_one_warning()
        {
            using (var log = new LogCapture())
            {
                Assert.Empty(PreprocessJsonParser.ExtractUniqueLogs(@"{""other"":1}"));

                string line = Assert.Single(log.Lines);
                Assert.StartsWith("Warn:", line);
                Assert.Contains("'unique_logs'", line);
            }
        }

        [Fact]
        public void Optional_fields_are_null_when_absent_without_warning()
        {
            using (var log = new LogCapture())
            {
                string json = @"{""mode"":""dialogue""}";

                Assert.Equal("dialogue", PreprocessJsonParser.ExtractMode(json));
                Assert.Null(PreprocessJsonParser.ExtractStory(json));
                Assert.Null(PreprocessJsonParser.ExtractError(json));
                Assert.Empty(log.Lines);
            }
        }

        [Theory]
        [InlineData(@"{""unique_logs"":[""a""")]   // truncated
        [InlineData(@"[""a""]")]                   // not an object
        public void Bad_output_logs_an_error_and_gives_empty_results(string json)
        {
            using (var log = new LogCapture())
            {
                Assert.Empty(PreprocessJsonParser.ExtractUniqueLogs(json));
                Assert.Contains(log.Lines, l => l.StartsWith("Error:"));
            }
        }

        [Fact]
        public void Alternating_outputs_are_not_mixed_up_by_the_cache()
        {
            string first = @"{""unique_logs"":[""one""]}";
            string second = @"{""unique_logs"":[""two""]}";

            Assert.Equal(new[] { "one" }, PreprocessJsonParser.ExtractUniqueLogs(first));
            Assert.Equal(new[] { "two" }, PreprocessJsonParser.ExtractUniqueLogs(second));
            Assert.Equal(new[] { "one" }, PreprocessJsonParser.ExtractUniqueLogs(first));
        }

        [Fact]
        public void Selected_pairs_flatten_to_event_then_reference()
        {
            string json =
                @"{""selected_pairs"":[" +
                @"{""event_log_full"":""E1"",""r_log_full"":""R1"",""ncd"":0.1}," +
                @"{""event_log_full"":""E2"",""r_log_full"":""R2"",""ncd"":0.2}]}";

            List<Dictionary<string, object>> pairs = PreprocessJsonParser.ExtractSelectedPairs(json);

            Assert.Equal(2, pairs.Count);
            Assert.Equal(0.1, pairs[0]["ncd"]);
            Assert.Equal(new[] { "E1", "R1", "E2", "R2" }, PreprocessJsonParser.GetFullLogsFromSelectedPairs(pairs));
        }
    }
}
