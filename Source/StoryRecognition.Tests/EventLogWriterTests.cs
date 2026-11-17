using System.IO;
using Xunit;

namespace StoryRecognition.Tests
{
    public class EventLogWriterTests
    {
        [Fact]
        public void Lines_reach_disk_in_order_only_after_a_flush()
        {
            using (var dir = new TempDir())
            {
                string events = Path.Combine(dir.Path, "session", "event_logs.txt");   // folder doesn't exist yet
                string dialogue = dir.File("dialogue_logs.txt");

                EventLogWriter.AppendLine(events, "e1");
                EventLogWriter.AppendLine(dialogue, "d1");
                EventLogWriter.AppendLine(events, "e2");
                Assert.False(File.Exists(events));

                EventLogWriter.Flush();
                EventLogWriter.AppendLine(events, "e3");
                EventLogWriter.Flush();
                EventLogWriter.Flush();   // nothing new: no change

                Assert.Equal("e1\ne2\ne3\n", File.ReadAllText(events));
                Assert.Equal("d1\n", File.ReadAllText(dialogue));
            }
        }

        [Fact]
        public void A_big_buffer_is_written_without_waiting_for_a_flush()
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("event_logs.txt");
                string line = new string('x', 1000);

                for (int i = 0; i < 100; i++)   // ~100 KB, past the 64 KB limit
                    EventLogWriter.AppendLine(path, line);

                Assert.True(File.Exists(path));
                EventLogWriter.Flush();
                Assert.Equal(100, File.ReadAllLines(path).Length);
            }
        }

        [Fact]
        public void A_locked_file_keeps_its_lines_and_warns_once()
        {
            using (var log = new LogCapture())
            using (var dir = new TempDir())
            {
                string path = dir.File("event_logs.txt");
                File.WriteAllText(path, "");

                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    EventLogWriter.AppendLine(path, "kept 1");
                    EventLogWriter.Flush();
                    EventLogWriter.AppendLine(path, "kept 2");
                    EventLogWriter.Flush();
                }

                EventLogWriter.Flush();

                Assert.Equal(new[] { "kept 1", "kept 2" }, File.ReadAllLines(path));
                Assert.Single(log.Lines, l => l.StartsWith("Warn:"));
            }
        }
    }
}
