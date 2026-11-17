using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

// ModLog.TestSink is static, so tests that capture log lines must not run in parallel
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace StoryRecognition.Tests
{
    /// <summary>Captures ModLog output for the duration of a test (instead of RimWorld's log).</summary>
    public sealed class LogCapture : IDisposable
    {
        public List<string> Lines { get; } = new List<string>();

        public LogCapture() => ModLog.TestSink = Lines.Add;

        public void Dispose() => ModLog.TestSink = null;
    }

    /// <summary>A fresh temporary folder, deleted afterwards.</summary>
    public sealed class TempDir : IDisposable
    {
        public string Path { get; } =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "StoryRecognitionTests_" + Guid.NewGuid().ToString("N"));

        public TempDir() => Directory.CreateDirectory(Path);

        public string File(string name) => System.IO.Path.Combine(Path, name);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>Builds event log lines in the mod's format.</summary>
    public static class LogLines
    {
        public static string Make(long timestamp, string id, string description, string tag = "CL") =>
            $"V._{tag}_Timestamp_{timestamp}_Location_(1, 0, 2)_ID_{id}_Actors_Thing_1_FullInfo_{description}";
    }
}
