using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Verse;

namespace StoryRecognition
{
    internal class SiftingChannelRunner
    {
        private readonly SiftingChannelManager manager;

        public SiftingChannelRunner(string eventLogPath, string dialogueLogPath)
        {
            manager = new SiftingChannelManager(eventLogPath, dialogueLogPath);
        }

        /// <summary>Coroutine form. Start it with StartCoroutine(...).</summary>
        public IEnumerator BuildPoolCoroutine(
            MergeSpec spec,
            Action<MergeResult> onComplete,
            string outputPath = null,
            Action<Exception> onError = null)
        {
            Task<MergeResult> task = BuildPoolAsync(spec, outputPath);

            while (!task.IsCompleted)
                yield return null;

            if (task.Exception != null)
            {
                Exception ex = task.Exception.Flatten().InnerException ?? task.Exception;
                Log.Warning("[IGN_P] [SiftingChannelRunner] Merge failed: " + ex);
                if (onError != null) onError(ex);
                yield break;
            }

            if (onComplete != null) onComplete(task.Result);
        }

        /// <summary>
        /// Async form. If outputPath is given, the merged pool is also written there,
        /// one log per line, and MergeResult.OutputPath is set.
        /// </summary>
        public async Task<MergeResult> BuildPoolAsync(MergeSpec spec, string outputPath = null)
        {
            if (spec == null) throw new ArgumentNullException("spec");
            MergeSpec snapshot = Clone(spec);

            MergeResult result = await Task.Run(() =>
            {
                MergeResult r = manager.BuildPool(snapshot);
                if (!string.IsNullOrEmpty(outputPath))
                {
                    WritePool(r.Pool, outputPath);
                    r.OutputPath = outputPath;
                }
                return r;
            });

            foreach (string warning in result.Warnings)
                Log.Warning("[IGN_P] [SiftingChannelRunner] " + warning);

            return result;
        }

        private static void WritePool(System.Collections.Generic.List<string> pool, string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllLines(path, pool);
        }

        private static MergeSpec Clone(MergeSpec s)
        {
            return new MergeSpec
            {
                EventCount = s.EventCount,
                DialogueCount = s.DialogueCount,
                DialoguePercent = s.DialoguePercent,
                Selection = s.Selection,
                Seed = s.Seed,
                Order = s.Order
            };
        }
        
    }
}
