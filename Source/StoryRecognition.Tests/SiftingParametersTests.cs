using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using StoryRecognition.Generation;
using Xunit;

namespace StoryRecognition.Tests
{
    public class SiftingParametersTests
    {
        private static Dictionary<string, string> Params(string total = null, string share = null)
        {
            var p = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (total != null) p[SiftingParameters.TotalLogCountKey] = total;
            if (share != null) p[SiftingParameters.ReferenceShareKey] = share;
            return p;
        }

        [Theory]
        [InlineData(null, null, 12, 6)]      // defaults
        [InlineData("10", "0.5", 10, 5)]
        [InlineData("7", "0.5", 7, 4)]       // 3.5 rounds away from zero
        [InlineData("5", "0.3", 5, 2)]       // 1.5 -> 2
        [InlineData("10", "0", 10, 0)]
        [InlineData("10", "1", 10, 10)]
        [InlineData("10", "1.7", 10, 10)]    // share clamped to 1
        [InlineData("10", "-0.2", 10, 0)]    // share clamped to 0
        [InlineData("-3", "0.5", 0, 0)]      // total clamped to 0
        public void Pipeline_targets(string total, string share, int expectedTotal, int expectedQuota)
        {
            Assert.Equal((expectedTotal, expectedQuota), SiftingParameters.GetPipelineTargets(Params(total, share)));
        }

        [Theory]
        [InlineData("12", "0.5", 6, 3)]
        [InlineData("7", "0.5", 3, 2)]       // 1.75 pairs -> 2
        [InlineData("10", "1", 0, 5)]
        [InlineData("10", "0", 10, 0)]
        public void Channel_sizes(string total, string share, int expectedAnomaly, int expectedPairs)
        {
            Assert.Equal((expectedAnomaly, expectedPairs), SiftingParameters.GetChannelSizes(Params(total, share)));
        }

        [Theory]
        [InlineData("ten", "0.5", 12, 6)]
        [InlineData("10", "1,5", 10, 5)]     // comma decimal (pt-PT habit) falls back to 0.5
        public void Invalid_values_fall_back_to_defaults_with_a_warning(string total, string share, int expectedTotal, int expectedQuota)
        {
            using (var log = new LogCapture())
            {
                Assert.Equal((expectedTotal, expectedQuota), SiftingParameters.GetPipelineTargets(Params(total, share)));

                string line = Assert.Single(log.Lines);
                Assert.StartsWith("Warn:", line);
            }
        }

        [Fact]
        public async Task Reads_the_parameters_file()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("sifting_parameters.txt");
                File.WriteAllLines(path, new[]
                {
                    "# comment",
                    "// another comment",
                    "",
                    "ncdThreshold:0.5",
                    "  strategy : least_frequent  ",
                    "reference_log: C:\\logs\\ref.txt",
                    "not a setting",
                    ":no key",
                });

                Dictionary<string, string> p = await SiftingParameters.ReadAsync(path);

                Assert.Equal("0.5", p["ncdThreshold"]);
                Assert.Equal("least_frequent", p["STRATEGY"]);          // keys ignore case
                Assert.Equal("C:\\logs\\ref.txt", p["reference_log"]);  // only the first colon splits
                Assert.Equal(3, p.Count);
            }
        }

        [Fact]
        public async Task Missing_file_gives_defaults_and_a_warning()
        {
            using (var log = new LogCapture())
            using (var dir = new TempDir())
            {
                Dictionary<string, string> p = await SiftingParameters.ReadAsync(dir.File("missing.txt"));

                Assert.Equal((12, 6), SiftingParameters.GetPipelineTargets(p));
                Assert.Contains("target_count", p.Keys);
                Assert.StartsWith("Warn:", Assert.Single(log.Lines));
            }
        }
    }
}
