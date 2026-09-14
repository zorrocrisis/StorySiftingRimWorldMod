using HarmonyLib;
using RimWorld;
using StoryRecognition;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using Verse;

/// <summary>
/// Handles requests to the LLM (via OpenRouter) to turn a selected list of log
/// events into a narrative, and delivers the result as an in-game letter.
/// </summary>
/// <remarks>
/// BUGFIX: previously inherited MonoBehaviour. Converted to a plain class since nothing
/// here needs Unity component lifecycle.
/// </remarks>


// NOT BEING USED RIGHT NOW!!
public class LLMClient
{
    // BUGFIX: API key is loaded from a local config file
    // that should NOT be committed to source control (add it to .gitignore).
    // File is expected to contain just the raw key, e.g.:
    //   sk-or-v1-xxxxxxxxxxxxxxxx
    private static readonly string API_KEY = LoadApiKey();
    private const string MODEL = "openai/gpt-oss-20b:free"; // DONE
    private const string URL = "https://openrouter.ai/api/v1/chat/completions";

    // System prompt files are loaded from the mod's Config folder
    private const string NARRATIVE_SYSTEM_PROMPT_FILE = "StoryRecognition_NarrativeSystemPrompt.txt";
    private const string DIALOGUE_SYSTEM_PROMPT_FILE = "StoryRecognition_DialogueSystemPrompt.txt";
    private static readonly string narrative_system_prompt = LoadPrompts(NARRATIVE_SYSTEM_PROMPT_FILE);
    private static readonly string dialogue_system_prompt = LoadPrompts(DIALOGUE_SYSTEM_PROMPT_FILE);

    /// <summary>
    /// Reads the OpenRouter API key from Config/StoryRecognition_ApiKey.txt.
    /// Adjust the path below if your mod's config layout differs.
    /// </summary>
    private static string LoadApiKey()
    {
        // API key file should be at 'C:/.../AppData/LocalLow/Ludeon Studios/RimWorld by Ludeon Studios\Config\StoryRecognition_ApiKey.txt
        string keyPath = Path.Combine(GenFilePaths.ConfigFolderPath, "StoryRecognition_ApiKey.txt");

        // WIP
        Log.Warning($"[IGN_P] [LLMClient] Loading API key from '{keyPath}'.");

        if (!File.Exists(keyPath))
        {
            Log.Error($"[IGN_P] [LLMClient] API key file not found at '{keyPath}'. " +
                       "Create this file containing only your OpenRouter API key. " +
                       "LLM requests will fail until this is set up.");
            return null;
        }

        return File.ReadAllText(keyPath).Trim();
    }


    private static string LoadPrompts(string promptFileName)
    {
        // File should be at 'C:/.../AppData/LocalLow/Ludeon Studios/RimWorld by Ludeon Studios\Config\XXX.txt
        string keyPath = Path.Combine(GenFilePaths.ConfigFolderPath, promptFileName);

        // WIP
        Log.Warning($"[IGN_P] [LLMClient] Loading {promptFileName} from '{keyPath}'.");

        if (!File.Exists(keyPath))
        {
            Log.Error($"[IGN_P] [LLMClient] {promptFileName} not found at '{keyPath}'. " +
                       "LLM requests will fail until this is set up.");
            return null;
        }

        return File.ReadAllText(keyPath).Trim();
    }

    /// <summary>
    /// Requests a narrative from the LLM for the given input text, delivers it as an
    /// in-game letter, and optionally stores it to disk.
    /// </summary>
    public async Task GetLLMResponseAsync(string inputText, bool storeStory = false, string storePath = "", bool dialogue_only = true)
    {
        if (string.IsNullOrEmpty(API_KEY))
        {
            Log.Warning("[LLMClient] No API key loaded, aborting LLM request.");
                    return;
        }

        Log.Warning(inputText);

        try
        {
            // API call done asynchronously to save resources and eliminate stutter
            string rawJson = await GenerateResponseAsync(inputText, dialogue_only: dialogue_only);
            OnResponseReceived(rawJson, storeStory, storePath, dialogue_only: dialogue_only);
        }
        catch (Exception ex)
        {
            OnResponseReceived($"[LLM ERROR] {ex.Message}", storeStory, storePath, dialogue_only: dialogue_only);
        }
    }


    /// <summary>
    /// Parses the raw API response, extracts the story text, delivers it as a letter,
    /// and optionally writes it to storePath.
    /// </summary>
    private void OnResponseReceived(string rawJson, bool storeStory = false, string storePath = "", bool dialogue_only = false)
    {

        string finalResponse = "";

        try
        {
            // For some reason, could not deserialize the raw JSON into a C# object, so we just edit the string...
            
            // Format the received json (replace escaped newlines with actual newlines and eliminate first empty space)
            Match match = Regex.Match(rawJson, @"""content"":""(.*?)"",""refusal""");
            finalResponse = match.Groups[1].Value.Replace("\\n", "\n").Substring(0);
        }
        catch (Exception ex)
        {

            finalResponse =  $"[IGN_P] [NARRATIVE ERROR] Failed to parse or format response: {ex.Message} \n [RAW RESPONSE] {rawJson}";
        }


        // Send formatted story to game as letter
        if (!dialogue_only)
        {
            Find.LetterStack.ReceiveLetter("Latest Story",
                finalResponse,
                LetterDefOf.PositiveEvent);
        }

        // Also store the narrative in a .txt file
        if (storeStory && storePath != "")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(storePath));
            File.WriteAllText(storePath, finalResponse);

            Log.Warning($"[IGN_P] [NARRATIVE] Story written to {storePath}");
        }
    }


    /// <summary>
    /// Builds the prompt (system + user messages, including current colonist bios and
    /// the selected event log) and sends it to the OpenRouter chat completions endpoint.
    /// Returns the raw JSON response body, or an "Error: ..." string on failure.
    /// </summary>
    public async Task<string> GenerateResponseAsync(string eventLog, bool dialogue_only = false)
    {
        // Pass the list of player colonists to the LLM so they can distinguish from enemies
        string colonistsInfo = ColonistsInfoUtils.GetCurrentColonistsFullInfo();
        string userPrompt = $"\n### Player Colonists ###\n{colonistsInfo}\n### Input Logs ###\n{eventLog}";
        
        
        string systemPrompt = "";

        // If narrative is requested, provide the LLM with context and instructions for generating a narrative summary of the logs
        if (!dialogue_only)
        {
            systemPrompt = narrative_system_prompt;
        }
        // If only dialogue is requested, provide the LLM with context and instructions for generating dialogue lines referencing the events
        else
        {
            systemPrompt = dialogue_system_prompt;
        }

        // Tried to use JsonUtility.ToJson but wasn't working...
        string jsonBody = $@"
                {{
                  ""model"": ""{MODEL}"",
                  ""messages"": [
                    {{
                      ""role"": ""system"",
                      ""content"": ""{systemPrompt}""
                    }},
                    {{
                      ""role"": ""user"",
                      ""content"": ""{userPrompt}""
                    }}
                  ]
                }}";


        Log.Warning(jsonBody);

        // Convey json to LLM model
        using (UnityWebRequest request = new UnityWebRequest(URL, "POST"))
        {
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonBody);
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("Authorization", $"Bearer {API_KEY}");

            var operation = request.SendWebRequest();

            // Await until request completes by polling
            while (!operation.isDone)
            {
                await Task.Yield();  // let Unity continue running frame updates
            }

            // Once the request is done, return response
            if (!request.isNetworkError && !request.isHttpError)
            {
                return request.downloadHandler.text;

            }
            else
            {
                return $"Error: {request.responseCode} - {request.error}\n{request.downloadHandler.text}";
            }
        }
    }
}