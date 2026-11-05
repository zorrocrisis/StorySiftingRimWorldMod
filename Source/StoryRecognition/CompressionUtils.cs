using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Verse;


namespace StoryRecognition
{
     /// <summary>
    /// Computes pairwise Normalized Compression Distance (NCD) between log event
    /// descriptions, used as a similarity metric for deduplication and clustering.
    /// NCD approximates how much two strings share by comparing compressed sizes of
    /// each individually vs. compressed together — near-duplicate text compresses
    /// much better combined than unrelated text does.
    /// </summary>
    public static class CompressionUtils
    {

        /// <summary>
        /// Async wrapper around ComputeNCDDistanceMatrixThresholdPrivate — offloads the
        /// O(n^2) compression work to a background thread.
        /// </summary>
        /// <returns>
        /// A tuple of (binaryMatrix, distMatrix): distMatrix[i,j] is the raw NCD distance;
        /// binaryMatrix[i,j] is 0 if that distance is below NCDThreshold (i.e. "duplicate"),
        /// 1 otherwise.
        /// </returns>
        public static async Task<(int[,], double[,])> ComputeNCDDistanceMatrixThresholdAsync(List<LogEvent> logEvents, float NCDThreshold = 0.0f)
        {

            return await Task.Run(() => ComputeNCDDistanceMatrixThresholdPrivate(logEvents, NCDThreshold));


        }
       
        /// <summary>
        /// Synchronous core: computes the full pairwise NCD distance matrix (upper
        /// triangle, mirrored) and its thresholded binary form. O(n^2) compression calls.
        /// </summary>
        public static (int[,], double[,]) ComputeNCDDistanceMatrixThresholdPrivate(List<LogEvent> logEvents, float NCDThreshold)
        {
            float startTime = Time.time;

            int n = logEvents.Count;

            var distMatrix = new double[n, n];
            var binaryMatrix = new int[n, n];

            int[] compressedSizes = new int[n];

            // Calculate all the compressed sizes first, to avoid recompressing the same string multiple times.
            for (int i = 0; i < n; i++)
            {
                compressedSizes[i] = CompressDeflate(
                    logEvents[i].Description,
                    CompressionLevel.Optimal);
            }

            /*
            // Go through string pairs and compute NCD using the precomputed compressed sizes.
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    double d = NCDText_faster(logEvents[i].Description, compressedSizes[i], logEvents[j].Description, compressedSizes[j]);

                    distMatrix[i, j] = d;
                    distMatrix[j, i] = d;
                }
            }
            */

            Parallel.For(0, n, i =>
            {
                for (int j = i + 1; j < n; j++)
                {
                    double d = NCDText_faster(logEvents[i].Description, compressedSizes[i], logEvents[j].Description, compressedSizes[j]);

                    distMatrix[i, j] = d;
                    distMatrix[j, i] = d;
                }
            });

            // Apply threshold:
            // Python:
            // binary_matrix = dist_matrix < threshold
            // binary_matrix = (~binary_matrix).astype(int)
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    binaryMatrix[i, j] = distMatrix[i, j] < NCDThreshold ? 0 : 1;
                }
            }

            Log.Warning("NCD Computation Time: " + (Time.time - startTime).ToString("F7") + "s");

            return (binaryMatrix, distMatrix);
        }
       

        /// <summary>
        /// Computes NCD between two strings using Deflate-compressed sizes:
        /// (size(A+B) - min(size(A), size(B))) / max(size(A), size(B)).
        /// Lower values indicate more similar/redundant text.
        /// </summary>
        private static double NCDText(
            string A,
            string B,
            bool switched = false)
        {

            //int aSize = CompressGzip(A, CompressionLevel.Optimal);
            int aSize = CompressDeflate(A, CompressionLevel.Optimal);
            //int bSize = CompressGzip(B, CompressionLevel.Optimal);
            int bSize = CompressDeflate(B, CompressionLevel.Optimal);


            int abSize = switched
                ? CompressDeflate(B + A, CompressionLevel.Optimal)
                : CompressDeflate(A + B, CompressionLevel.Optimal);

            return (abSize - Math.Min(aSize, bSize))
                   / (double)Math.Max(aSize, bSize);
        }

        /// <summary>
        /// Computes NCD between two strings using Deflate-compressed sizes:
        /// (size(A+B) - min(size(A), size(B))) / max(size(A), size(B)).
        /// Lower values indicate more similar/redundant text. Is faster version
        /// since it doesn't recalculate compression sizes every time.
        /// </summary>
        private static double NCDText_faster(
            string A,
            int aSize,
            string B,
            int bSize)
        {
                int abSize = CompressDeflate(A + B, CompressionLevel.Optimal);

                return (abSize - Math.Min(aSize, bSize))
                       / (double)Math.Max(aSize, bSize);
        }


        /// <summary>Compressed byte size of text using GZip. Currently unused in favor of Deflate — see CompressDeflate.</summary>
        private static int CompressGzip(string text, CompressionLevel compressionLevel = CompressionLevel.Optimal)
        {
            // In Python:
            // CompressionLevel.Optimal ≈ level 9
            // CompressionLevel.Fastest ≈ level 1

            byte[] inputBytes = Encoding.UTF8.GetBytes(text);

            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, compressionLevel, leaveOpen: true))
                {
                    gzip.Write(inputBytes, 0, inputBytes.Length);
                }

                // Equivalent to bio.getbuffer().nbytes
                return (int)output.Length;
            }
        }

        /// <summary>Compressed byte size of text using raw Deflate (no gzip header overhead) — used by NCDText.</summary>
        private static int CompressDeflate(string text, CompressionLevel compressionLevel = CompressionLevel.Optimal)
        {
            // Convert the input text to bytes
            byte[] inputBytes = Encoding.UTF8.GetBytes(text);

            using (var output = new MemoryStream())
            {
                // Use DeflateStream instead of GZipStream
                using (var deflate = new DeflateStream(output, compressionLevel, leaveOpen: true))
                {
                    deflate.Write(inputBytes, 0, inputBytes.Length);
                }

                // Return compressed size in bytes
                return (int)output.Length;
            }
        }

    }
}