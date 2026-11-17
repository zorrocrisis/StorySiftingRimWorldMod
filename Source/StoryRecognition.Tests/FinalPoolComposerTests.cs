using System.Collections.Generic;
using System.Linq;
using StoryRecognition.Generation;
using Xunit;

namespace StoryRecognition.Tests
{
    public class FinalPoolComposerTests
    {
        private static string L(string id) => LogLines.Make(100, id, "log " + id);

        private static List<(string Event, string Reference)> Pairs(params string[] ids) =>
            ids.Select(p => p.Split('+')).Select(p => (L(p[0]), L(p[1]))).ToList();

        private static List<string> Logs(params string[] ids) => ids.Select(L).ToList();

        [Fact]
        public void Fills_exactly_total_with_the_reference_quota()
        {
            var (reference, anomaly) = FinalPoolComposer.Compose(
                Pairs("E1+R1", "E2+R2", "E3+R3"), Logs("A1", "A2", "A3", "A4", "A5", "A6"), total: 8, referenceQuota: 4);

            Assert.Equal(Logs("E1", "R1", "E2", "R2"), reference);
            Assert.Equal(Logs("A1", "A2", "A3", "A4"), anomaly);
        }

        [Fact]
        public void Pairs_are_taken_whole_and_an_overshooting_pair_is_skipped()
        {
            // Quota 3: first pair fits (2), every other pair would make it 4
            var (reference, anomaly) = FinalPoolComposer.Compose(
                Pairs("E1+R1", "E2+R2"), Logs("A1", "A2", "A3", "A4"), total: 6, referenceQuota: 3);

            Assert.Equal(Logs("E1", "R1"), reference);
            Assert.Equal(Logs("A1", "A2", "A3", "A4"), anomaly);
        }

        [Fact]
        public void A_later_pair_that_fits_is_used_instead()
        {
            // Second pair shares its event log with the first, so it only adds R2 and fits quota 3
            var (reference, _) = FinalPoolComposer.Compose(
                Pairs("E1+R1", "E2+R9", "E1+R2"), Logs("A1"), total: 4, referenceQuota: 3);

            Assert.Equal(Logs("E1", "R1", "R2"), reference);
        }

        [Fact]
        public void Duplicates_across_channels_count_once()
        {
            // A1 has the same _ID_ as R1 (same event seen by both channels)
            var (reference, anomaly) = FinalPoolComposer.Compose(
                Pairs("E1+R1"), new List<string> { LogLines.Make(5, "R1", "same event, other text"), L("A2") },
                total: 3, referenceQuota: 2);

            Assert.Equal(Logs("E1", "R1"), reference);
            Assert.Equal(Logs("A2"), anomaly);
        }

        [Fact]
        public void A_pair_whose_two_lines_are_the_same_log_counts_as_one()
        {
            var (reference, _) = FinalPoolComposer.Compose(
                Pairs("E1+E1", "E2+R2"), Logs(), total: 3, referenceQuota: 3);

            Assert.Equal(Logs("E1", "E2", "R2"), reference);
        }

        [Fact]
        public void Lines_without_an_id_are_deduplicated_by_their_text()
        {
            var (_, anomaly) = FinalPoolComposer.Compose(
                Pairs(), new List<string> { "plain line", "plain line", "", "  ", "other line" }, total: 5, referenceQuota: 0);

            Assert.Equal(new[] { "plain line", "other line" }, anomaly);
        }

        [Fact]
        public void Tops_up_with_leftover_reference_lines_when_anomaly_runs_short()
        {
            var (reference, anomaly) = FinalPoolComposer.Compose(
                Pairs("E1+R1", "E2+R2", "E3+R3"), Logs("A1"), total: 6, referenceQuota: 2);

            Assert.Equal(Logs("A1"), anomaly);
            Assert.Equal(Logs("E1", "R1", "E2", "R2", "E3"), reference);
        }

        [Fact]
        public void Returns_fewer_than_total_when_there_are_not_enough_distinct_logs()
        {
            var (reference, anomaly) = FinalPoolComposer.Compose(
                Pairs("E1+R1"), Logs("A1", "E1"), total: 10, referenceQuota: 5);

            Assert.Equal(3, reference.Count + anomaly.Count);
        }

        [Fact]
        public void Quota_larger_than_total_is_capped()
        {
            var (reference, anomaly) = FinalPoolComposer.Compose(
                Pairs("E1+R1", "E2+R2"), Logs("A1"), total: 2, referenceQuota: 4);

            Assert.Equal(Logs("E1", "R1"), reference);
            Assert.Empty(anomaly);
        }

        [Fact]
        public void Empty_channels_give_an_empty_pool()
        {
            var (reference, anomaly) = FinalPoolComposer.Compose(Pairs(), Logs(), total: 12, referenceQuota: 6);

            Assert.Empty(reference);
            Assert.Empty(anomaly);
        }

        [Fact]
        public void Ranks_least_frequent_first_keeping_order_on_ties()
        {
            var shortLogs = new List<string> { "a", "b", "c", "d" };
            var fullLogs = new List<string> { "full a", "full b", "full c", "full d" };
            var counts = new Dictionary<string, int> { { "a", 3 }, { "b", 1 }, { "c", 1 } }; // d missing -> 0

            Assert.Equal(new[] { "full d", "full b", "full c", "full a" },
                FinalPoolComposer.RankByAnomaly(shortLogs, fullLogs, counts));
        }

        [Fact]
        public void Ranking_tolerates_fewer_short_logs_than_full_logs()
        {
            var ranked = FinalPoolComposer.RankByAnomaly(
                new List<string> { "a" }, new List<string> { "full a", "full b" }, new Dictionary<string, int> { { "a", 2 } });

            Assert.Equal(new[] { "full b", "full a" }, ranked);
        }
    }
}
