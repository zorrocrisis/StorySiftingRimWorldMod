using System;
using System.IO;
using StoryRecognition.Sifting;
using Xunit;

namespace StoryRecognition.Tests
{
    public class SiftingChannelsUtilsTests
    {
        [Fact]
        public void Dedup_key_is_the_id_or_the_whole_line()
        {
            Assert.Equal("J4", SiftingChannelsUtils.GetDedupKey(LogLines.Make(1, "J4", "did a job")));
            Assert.Equal("no id here", SiftingChannelsUtils.GetDedupKey("no id here"));
        }

        [Fact]
        public void Sift_merges_sorts_dedups_and_reduces_to_descriptions()
        {
            using (var dir = new TempDir())
            {
                string reference = dir.File("reference.txt"), anomaly = dir.File("anomaly.txt"), output = dir.File("out.txt");

                File.WriteAllLines(reference, new[]
                {
                    LogLines.Make(300, "S1", "third"),
                    LogLines.Make(100, "b2", "first"),
                    "",
                });
                File.WriteAllLines(anomaly, new[]
                {
                    LogLines.Make(200, "J7", "second"),
                    LogLines.Make(100, "b2", "first, seen again"),   // same ID: dropped
                });

                SiftingChannelsUtils.SiftLogs(reference, anomaly, output, SiftingChannelsUtils.SortOrder.OldestFirst);

                Assert.Equal(new[] { "first", "second", "third" }, File.ReadAllLines(output));
                Assert.Equal(new[] { "anomaly.txt", "out.txt", "reference.txt" }, FileNames(dir));   // temp files cleaned up
            }
        }

        [Fact]
        public void Sift_can_sort_newest_first()
        {
            using (var dir = new TempDir())
            {
                string a = dir.File("a.txt"), b = dir.File("b.txt"), output = dir.File("out.txt");
                File.WriteAllLines(a, new[] { LogLines.Make(1, "x1", "old") });
                File.WriteAllLines(b, new[] { LogLines.Make(9, "x2", "new") });

                SiftingChannelsUtils.SiftLogs(a, b, output, SiftingChannelsUtils.SortOrder.NewestFirst);

                Assert.Equal(new[] { "new", "old" }, File.ReadAllLines(output));
            }
        }

        [Fact]
        public void A_line_without_timestamp_fails_and_leaves_no_temp_files()
        {
            using (var dir = new TempDir())
            {
                string a = dir.File("a.txt"), b = dir.File("b.txt"), output = dir.File("out.txt");
                File.WriteAllLines(a, new[] { LogLines.Make(1, "x1", "fine") });
                File.WriteAllLines(b, new[] { "no timestamp at all" });

                Assert.Throws<FormatException>(() =>
                    SiftingChannelsUtils.SiftLogs(a, b, output, SiftingChannelsUtils.SortOrder.OldestFirst));

                Assert.Equal(new[] { "a.txt", "b.txt" }, FileNames(dir));
            }
        }

        private static string[] FileNames(TempDir dir)
        {
            string[] names = Array.ConvertAll(Directory.GetFiles(dir.Path), Path.GetFileName);
            Array.Sort(names, StringComparer.Ordinal);
            return names;
        }
    }
}
