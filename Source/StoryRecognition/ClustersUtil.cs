using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

/// <summary>
/// Utilities for writing cluster contents to disk (for debugging/pipeline inspection)
/// and a generic Union-Find (disjoint set) implementation used during clustering.
/// </summary>
namespace StoryRecognition
{

    public static class ClustersUtil
    {
        public static readonly object fileLock = new object();

        public enum FinalStoryCriteria
        {
            BiggestCluster
        };

        /// <summary>
        /// Overwrites printDestination with a full dump of every cluster's contents.
        /// Intended for one-shot debug output (see WriteClustersAfterPipelineStep for
        /// the append-per-step variant used during an actual pipeline run).
        /// </summary>
        public static void WriteClusters(List<List<LogEvent>> clusters, string printDestination)
        {
            StringBuilder sb = new StringBuilder();

            sb.AppendLine($"Number of clusters: {clusters.Count}");
            sb.AppendLine();

            for (int i = 0; i < clusters.Count; i++)
            {
                sb.AppendLine($"--- Cluster {i + 1} ---");

                foreach (var ev in clusters[i])
                {
                    sb.AppendLine($"- {ev}");
                }

                sb.AppendLine(); // Separate clusters
            }

            File.WriteAllText(printDestination, sb.ToString());
        }


        /// <summary>
        /// Appends a pipeline-name header line to writeDestination — marks the start
        /// of a new pipeline run in a debug log file.
        /// </summary>
        public static void WriteStartOfPipeline(string pipelineName, string writeDestination)
        {
            File.AppendAllText(writeDestination, $"{pipelineName.ToUpper()} PIPELINE\n");
        }


        /// <summary>
        /// Appends a labeled snapshot of the current clusters to printDestination —
        /// used to trace how clusters evolve after each pipeline step (dedup,
        /// thresholding, clustering, etc.) for debugging.
        /// </summary>
        public static void WriteClustersAfterPipelineStep(List<List<LogEvent>> clusters, string printDestination, string stepName)
        {
            StringBuilder sb = new StringBuilder();

            sb.AppendLine($"--- After {stepName} ---");
            sb.AppendLine();

            sb.AppendLine($"Number of clusters: {clusters.Count}");
            sb.AppendLine();

            for (int i = 0; i < clusters.Count; i++)
            {
                sb.AppendLine($"--- Cluster {i + 1} ---");

                foreach (var ev in clusters[i])
                {
                    sb.AppendLine($"- {ev}");
                }

                sb.AppendLine(); // Separate clusters
            }

            File.AppendAllText(printDestination, sb.ToString());
        }


    }

     /// <summary>
    /// Generic disjoint-set (union-find) structure with path compression on Find.
    /// Used to group items into clusters by repeatedly unioning related pairs, then
    /// reading back the final groups via GetClusters().
    /// </summary>
    public class UnionFind<T>
    {
        private readonly Dictionary<T, T> parent;

        /// <summary>Initializes one singleton set per item, each its own root.</summary>
        public UnionFind(IEnumerable<T> items)
        {
            parent = new Dictionary<T, T>();
            foreach (var item in items)
                parent[item] = item;
        }

        public UnionFind()
        {
        }

        /// <summary>Finds the root representative of x's set, compressing the path as it goes.</summary>
        public T Find(T x)
        {
            if (!parent[x].Equals(x))
                parent[x] = Find(parent[x]);
            return parent[x];
        }

        /// <summary>Merges the sets containing x and y.</summary>
        public void Union(T x, T y)
        {
            T rootX = Find(x);
            T rootY = Find(y);
            if (!rootX.Equals(rootY))
                parent[rootY] = rootX;
        }

        /// <summary>Returns the final groups, one list per distinct root.</summary>
        public List<List<T>> GetClusters()
        {
            var groups = new Dictionary<T, List<T>>();
            var items = parent.Keys.ToList(); // Clone keys to avoid modification during iteration

            foreach (var item in items)
            {
                var root = Find(item);
                if (!groups.ContainsKey(root))
                    groups[root] = new List<T>();
                groups[root].Add(item);
            }

            return groups.Values.ToList();
        }
    }


}
