using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoryRecognition
{
     /// <summary>
    /// Builds a hierarchical clustering dendrogram from a pairwise distance matrix
    /// (average-linkage), and provides a way to sample a target number of
    /// representative logs from it by descending random subtrees.
    /// </summary>
    public static class HierarchicalClusteringUtils
    {
        /// <summary>Descends from node to a random leaf, choosing left/right with 50/50 odds at each branch.</summary>

        public static int RandomDescentToLeaf(TreeNode node, Random rng)
        {
            while (!node.IsLeaf)
            {
                node = rng.NextDouble() < 0.5 ? node.Left : node.Right;
            }
            return node.Id;
        }

        /// <summary>
        /// Picks targetCount representative leaf IDs from the dendrogram by growing a
        /// "frontier" of subtrees (splitting the largest/most-recently-picked node
        /// until there are enough subtrees, or pruning back if there are too many),
        /// then taking one random leaf per subtree. This spreads the selection across
        /// the tree's structure rather than picking targetCount leaves uniformly at
        /// random, so the sample better represents distinct clusters.
        /// </summary>
        public static List<int> RandomLogsByTargetCount(
            TreeNode root,
            int targetCount,
            int seed = 42)
        {
            Random rng = new Random(seed);

            // Active subtrees (each will produce exactly one leaf)
            List<TreeNode> frontier = new List<TreeNode> { root };

            // Step 1: Expand until we have at least X subtrees
            while (frontier.Count < targetCount)
            {
                List<TreeNode> expandable = frontier
                    .Where(n => !n.IsLeaf)
                    .ToList();

                if (expandable.Count == 0)
                    break;

                TreeNode node = expandable[rng.Next(expandable.Count)];
                frontier.Remove(node);
                frontier.Add(node.Left);
                frontier.Add(node.Right);
            }

            // Step 2: Prune if we exceeded X
            while (frontier.Count > targetCount)
            {
                TreeNode node = frontier[rng.Next(frontier.Count)];
                if (node.IsLeaf)
                    continue;

                frontier.Remove(node);
                TreeNode chosenChild = rng.NextDouble() < 0.5 ? node.Left : node.Right;
                frontier.Add(chosenChild);
            }

            // Step 3: From each subtree, pick one leaf
            List<int> selectedLeafIds = frontier
                .Select(n => RandomDescentToLeaf(n, rng))
                .ToList();

            return selectedLeafIds;
        }

        /// <summary>
        /// End-to-end: computes the NCD distance matrix, builds the dendrogram, and
        /// samples targetCount representative logs from it (order not preserved —
        /// callers typically re-sort by timestamp afterward, as NarrativeGenerator does).
        /// </summary>
        public static async Task<List<LogEvent>> ClusterByTargetCountAsync(
            List<LogEvent> logEvents,
            int seed = 42,
            int targetCount = 3)
        {

            (int[,] binaryMatrix, double[,] distances) = await Task.Run(() => CompressionUtils.ComputeNCDDistanceMatrixThresholdAsync(logEvents, 0.0f));

            TreeNode root = await Task.Run(() => HierarchicalClusteringAverage(distances));



            List<int> selectedLeafIds = await Task.Run(() => RandomLogsByTargetCount(
                             root,
                             targetCount,
                             seed
                         ));

            List < LogEvent > selectedLogs = selectedLeafIds.Select(i => logEvents[i]).ToList();

            return selectedLogs;

        }


        /// <summary>
        /// Builds an average-linkage hierarchical clustering dendrogram from a distance
        /// matrix: repeatedly merges the two closest clusters (via a min-heap over all
        /// pairwise distances) until one root cluster remains, recomputing merged-cluster
        /// distances as a size-weighted average (UPGMA) after each merge.
        /// </summary>
        public static TreeNode HierarchicalClusteringAverage(double[,] inputDistances)
        {
            int n = inputDistances.GetLength(0);

            // Active clusters
            Dictionary<int, Cluster> clusters = new Dictionary<int, Cluster>();

            // Distance matrix (dynamic)
            Dictionary<(int, int), double> distances = new Dictionary<(int, int), double>();

            // Min-heap
            PriorityQueue<ClusterPair, double> pq =
                new PriorityQueue<ClusterPair, double>();

            // Initialize clusters
            for (int i = 0; i < n; i++)
            {
                clusters[i] = new Cluster
                {
                    Id = i,
                    Size = 1,
                    Node = new TreeNode { Id = i }
                };
            }

            // Initialize distances + heap
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    double d = inputDistances[i, j];
                    distances[(i, j)] = d;
                    pq.Enqueue(new ClusterPair(i, j, d), d);
                }

            int nextClusterId = n;

            while (clusters.Count > 1)
            {
                ClusterPair pair;

                // Find valid closest pair
                while (true)
                {
                    pair = pq.Dequeue();
                    if (clusters.ContainsKey(pair.A) &&
                        clusters.ContainsKey(pair.B))
                        break;
                }

                Cluster A = clusters[pair.A];
                Cluster B = clusters[pair.B];

                // Merge
                Cluster merged = new Cluster
                {
                    Id = nextClusterId++,
                    Size = A.Size + B.Size,
                    Node = new TreeNode
                    {
                        Left = A.Node,
                        Right = B.Node
                    }
                };

                clusters.Remove(A.Id);
                clusters.Remove(B.Id);

                // Update distances
                foreach (var other in clusters.Values)
                {
                    double dAX = GetDistance(distances, A.Id, other.Id);
                    double dBX = GetDistance(distances, B.Id, other.Id);

                    double dCX =
                        (A.Size * dAX + B.Size * dBX) / merged.Size;

                    int a = Math.Min(merged.Id, other.Id);
                    int b = Math.Max(merged.Id, other.Id);

                    distances[(a, b)] = dCX;
                    pq.Enqueue(new ClusterPair(merged.Id, other.Id, dCX), dCX);
                }

                clusters[merged.Id] = merged;
            }

            // Last remaining cluster is root
            return clusters.Values.First().Node;
        }

        /// <summary>
        /// Looks up the (possibly merged-cluster) distance between clusters a and b, order-independent.
        /// </summary>

        private static double GetDistance(
            Dictionary<(int, int), double> distances,
            int a,
            int b)
        {
            if (a == b) return 0.0;

            int x = Math.Min(a, b);
            int y = Math.Max(a, b);

            if (!distances.TryGetValue((x, y), out double d))
                throw new InvalidOperationException(
                    $"Distance missing for cluster pair ({x},{y})");

            return d;
        }
    }

}

    /// <summary>Node in the hierarchical clustering dendrogram. Leaves carry the original log index in Id.</summary>
    public class TreeNode
    {
        public int Id;              // Leaf index if leaf
        public TreeNode Left;
        public TreeNode Right;

        public bool IsLeaf => Left == null && Right == null;
    }

    /// <summary>An active cluster during dendrogram construction — tracks its size (for UPGMA weighting) and dendrogram subtree.</summary>
    public class Cluster
    {
        public int Id;
        public int Size;
        public TreeNode Node;
    }

    /// <summary>A candidate merge pair with its distance, used as the priority queue entry during clustering.</summary>

    public struct ClusterPair
    {
        public int A;
        public int B;
        public double Distance;

        public ClusterPair(int a, int b, double d)
        {
            A = a;
            B = b;
            Distance = d;
        }
    }