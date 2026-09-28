using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Verse;

namespace StoryRecognition
{
     /// <summary>
     /// Orchestrates the full story pipeline: raw logs -> structured LogEvents ->
     /// deduplication -> clustering/selection -> LLM narrative request.
     /// </summary>

    public class NarrativeGenerator : MonoBehaviour
    {
        LLMClient llmRequester;
        GameInfoPreprocessingAsync preprocessor;

        public NarrativeGenerator()
        {
            llmRequester = new LLMClient();
            preprocessor = new GameInfoPreprocessingAsync();
        }

        /// <summary>
        /// Coroutine wrapper so this can be started from Unity's coroutine system
        /// (MonoBehaviour.StartCoroutine) while the actual work runs as an async Task.
        /// Polls Task.IsCompleted once per frame instead of blocking.
        /// </summary>
        public IEnumerator GenerateNarrativeContentCoroutine(string logFilePath,
                                                 string logFolder, bool writeToFile = true,
                                                 bool visibilityTag = false, bool countTag = false, bool dialogue_only = true)
        {

            Task task = GenerateNarrativeContentAsync(
                        logFilePath: logFilePath,
                        logFolder: logFolder,
                        visibilityTag: visibilityTag,
                        countTag: countTag,
                        writeToFile: writeToFile,
                        dialogue_only: dialogue_only);

            while (!task.IsCompleted)
                yield return null;

            if (task.Exception != null)
                Log.Warning(task.Exception.ToString());
        }

        /// <summary>
        /// Runs the full pipeline synchronously (as an awaitable Task):
        /// parse -> dedupe (exact string) -> dedupe (NCD threshold) -> select final
        /// logs via hierarchical clustering -> request narrative from the LLM.
        /// </summary>
        /// <param name="logFilePath">Path to the raw event log file for this session.</param>
        /// <param name="logFolder">Folder the narrative and intermediate files are written to.</param>
        /// <param name="visibilityTag">Whether to annotate output logs with [V]/[NV].</param>
        /// <param name="countTag">Whether to annotate output logs with [xCount].</param>
        /// <param name="writeToFile">Currently unused by the body — see note below.</param>
        public async Task GenerateNarrativeContentAsync(string logFilePath, string logFolder, bool visibilityTag, bool countTag, bool writeToFile = true, bool dialogue_only = true)
        {
            Log.Warning("[IGN_P] GenerateNarrativeContentAsync");

            // ELIMINATE - WIP
            // float startTime = Time.time;

            // Get structured logs from raw log data
            List<LogEvent> structuredLogs = await preprocessor.GetLogEventsAsync(logFilePath);

            Log.Warning("[IGN_P] Step1 - Get unique logs");

            // Deduplicate by exact Description string match
            List<LogEvent> uniqueStructuredLogs = await preprocessor.LoadUniqueLogsByStringAsync(structuredLogs);
            await preprocessor.WriteLogsWithTags(logFilePath, uniqueStructuredLogs, "_unique_logs.txt", visibilityTag: visibilityTag, countTag: countTag);

            Log.Warning("[IGN_P] Step2 - Get unique logs according to threshold");

            // Further deduplicate near-duplicate descriptions via NCD (compression distance)
            List<LogEvent> uniqueCompressedLogs  = await preprocessor.LoadUniqueLogsByThresholdAsync(uniqueStructuredLogs, NCDThreshold: 0.7f);
            await preprocessor.WriteLogsWithTags(logFilePath, uniqueCompressedLogs, "_unique_after_threshold.txt", visibilityTag: visibilityTag, countTag: countTag);

            Log.Warning("[IGN_P] Step3 - Selection of final logs");

            // Hierarchical clustering: pick a representative sample of `targetCount` logs
            int seed = System.DateTime.Now.GetHashCode();
            List<LogEvent> finalLogList = await HierarchicalClusteringUtils.ClusterByTargetCountAsync(uniqueCompressedLogs, targetCount: 7, seed: 40);


            Log.Warning("[IGN_P] Step4 - Reordering logs according to timestamps");

            // Log list may lose order during process -> order them according to timestamp
            finalLogList = finalLogList.OrderBy(log => log.Timestamp).ToList();

            // Printing of final logs
            await preprocessor.WriteLogsWithTags(logFilePath, finalLogList, "_final_logs.txt", visibilityTag: visibilityTag, countTag: countTag);

            // WIP
            //float nonLLMTime = Time.time;
            //Log.Warning($"Non-LLM time: {nonLLMTime - startTime} seconds");


            Log.Warning("[IGN_P] Step5 - Requesting narrative from logs");

            try
            {
                await PerformLLMNarrativeContentRequestAsync(finalLogList, logFolder, dialogue_only: dialogue_only);
            }
            catch (Exception ex)
            {
                Log.Warning($"Narrative generation failed: {ex}");
            }

            // WIP
            //float finishTime = Time.time;
            //Log.Warning($"Finish: {finishTime - startTime} seconds");

        }

        /// <summary>
        /// Flattens the selected logs into a single prompt string and sends it to the LLM,
        /// writing the resulting narrative to logFolder/final_narrative.txt.
        /// </summary>
        public async Task PerformLLMNarrativeContentRequestAsync(List<LogEvent> finalLogList, string logFolder, bool dialogue_only = true)
        {
            string finalInput = string.Join("\n", finalLogList.Select(log => log.ToShortString()));
            string dialogueFilePath = Path.Combine(logFolder, "final_narrative_content.txt");


            await llmRequester.GetLLMResponseAsync(finalInput, true, dialogueFilePath, dialogue_only: dialogue_only);
            
            // Parse the dialogue lines into the in-memory cache once, right after
            // they're written to disk — DialogueManager.TryShowDialogue (H-key handler,
            // proximity trigger, etc.) then just reads from memory, no per-call file I/O.
            Current.Game.GetComponent<DialogueManager>().LoadDialogueFromFile(dialogueFilePath);

        }


    }
}
