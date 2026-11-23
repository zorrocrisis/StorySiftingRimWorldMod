# StoryRecognition

A RimWorld 1.5 mod for **story sifting** and **story support**. It records what happens in a colony as an event log, picks out the events worth telling, and has an LLM turn them into a narrative and into lines of dialogue. Colonists then say those lines to each other in speech bubbles and pass them on as gossip.

The sifting and the LLM calls are done by a separate Python module, `sipport.exe`, from the [Sifting_Support_Python](https://github.com/zorrocrisis/Sifting_Support_Python) repository. The mod starts it as a background process and reads the JSON it prints.

---

## Contents

- [Requirements](#requirements)
- [Setup](#setup)
- [How it works](#how-it-works)
- [Hotkeys](#hotkeys)
- [Settings](#settings)
- [Session output](#session-output)
- [Event log format](#event-log-format)
- [Building](#building)
- [Testing](#testing)
- [Code layout](#code-layout)

---

## Requirements

- RimWorld 1.5
- [Harmony](https://github.com/pardeike/HarmonyRimWorld/releases/latest) and [HugsLib](https://github.com/UnlimitedHugs/RimworldHugsLib/releases/latest), loaded before this mod
- `sipport.exe`, built from Sifting_Support_Python
- An API key for the LLM in the `GEMINI_API_KEY` environment variable

---

## Setup

1. Put this folder in RimWorld's `Mods/` folder and enable it after Harmony and HugsLib.
2. Copy the built `sipport.exe` folder (`sipport.exe` and `_internal/`) to
   `RimWorldWin64_Data/StreamingAssets/Sipport_12_10_2026/`.
   The folder name is set in `ModPaths.PythonExeFolderName`.
3. Put `sifting_parameters.txt` in that same folder (see [Settings](#settings)).
4. Put the generic listener replies, one per line, in
   `RimWorldWin64_Data/StreamingAssets/Utterances/utterances.txt`.
5. Set `GEMINI_API_KEY` for your user account and restart RimWorld so it sees it.

The LLM model and provider URL are read from `models/model_URL.txt` and `models/provider_URL.txt` in Sifting_Support_Python, and are bundled into `sipport.exe` when it's built.

---

## How it works

```
 game events ──► event_logs.txt ──► formatted_event_logs.txt
 (Harmony patches)                   (colour tags removed)
                                            │
             ┌──────────────────────────────┴──────────────────────────────┐
             ▼                                                             ▼
   Anomaly channel (AC)                                       Reference channel (RC)
   least frequent events                                      events closest (lowest NCD)
   (sipport select)                                           to past dialogue
                                                              (sipport reference_sifting_channel)
             └──────────────────────────────┬──────────────────────────────┘
                                            ▼
                     final pool: exactly total_log_count distinct logs,
                     reference_share of them from RC (FinalPoolComposer)
                                            ▼
                     merge, sort by time, reduce to descriptions
                                            ▼
                 LLM: narrative ──► LLM: dialogue (from the narrative)
                                            ▼
               L: colonists speak the lines, and retell them as gossip
```

1. **Recording.** Harmony patches log battles, social interactions, archive messages (letters), health changes and finished jobs. Spoken dialogue is logged to its own file. Each line is buffered in memory and written to disk about every 2 seconds (`EventLogWriter`).
2. **Sifting.** Two channels each propose logs. The anomaly channel ranks events by how rare they are. The reference channel pairs events with past dialogue by similarity (normalised compression distance). Both channels over-request, and the mod then picks exactly `total_log_count` distinct logs, `reference_share` of them from the reference channel, removing duplicates that both channels found.
3. **Generation.** The final pool goes to the LLM together with the colonists' bios and a cast list, first for a narrative and then for dialogue lines based on that narrative.
4. **Story support.** After pressing L, two colonists within 4 tiles of each other, near the middle of the screen, exchange a line. This is checked every 15 seconds at normal speed, and at most one pair talks per check. Once a colonist has said a line, its retold ("reported") version enters a shared pool that other colonists can pass on. Dialogue is saved with the game.

---

## Hotkeys

Press these during a game. Which groups exist depends on the flags in `ModConfig`.

| Key | Action | Needs |
|---|---|---|
| **F1** | Whole story pipeline: AC → RC → final pool → merge → narrative → dialogue | `EnableSupport` |
| L | Load the generated dialogue so colonists start speaking it (do this after F1 or M) | `EnableSupport` |
| K | Print what each colonist knows (unique dialogue lines) to the log | `EnableSupport` |
| Left Ctrl | Narrative from `sifted_short_logs.txt` | `EnableSupport` |
| Left Alt | Dialogue from `sifted_short_logs.txt` | `EnableSupport` |
| P | Dialogue from the generated narrative (currently the same as M) | `EnableSupport` |
| F9 | Anomaly channel only | `EnableDemoTesting` |
| F10 | Anomaly channel selection over the dialogue logs only | `EnableDemoTesting` |
| X | Reference channel only | `EnableDemoTesting` |
| B | Merge both channels' outputs | `EnableDemoTesting` |
| N | Narrative from the merged logs | `EnableDemoTesting` |
| M | Dialogue from the generated narrative | `EnableDemoTesting` |
| F8 | Dendrogram explorer (interactive demo) | `EnableDemo` |

F9, X, B, N and M are the F1 steps one at a time, for testing a single step. All bindings are in `MainEventLogGatherer.BuildKeyBindings()`.

---

## Settings

Settings live in two places.

### `Source/StoryRecognition/Core/ModConfig.cs`: change and rebuild

| Setting | Default | What it does |
|---|---|---|
| `EnableDemo` | `false` | Demo build: F8, logs go to `DEMOLogs/` |
| `EnableDemoTesting` | `true` | Single-step hotkeys (F9, F10, X, B, N, M) |
| `EnableSupport` | `true` | F1 pipeline, dialogue hotkeys, proximity dialogue |
| `EnableSiftingChannelsTesting` | `true` | Allows pointing the session folder at a fixed test scenario (see `SetupFilePaths`) |
| `EnableBattleLogs`, `EnableSocialLogs`, `EnableArchiveLogs`, `EnableHealthLogs`, `EnableJobLogs` | `true` | Which game events are logged; a disabled patch isn't applied |
| `EnableVisibilityTags` | `true` | Prefix each line with `V._` (visible on screen) or `NV._` |
| `SeparateDialogueSift` | `true` | Write dialogue to `dialogue_logs.txt` instead of the main log |
| `UseCastBlock` | `true` | Build a cast list for the LLM from the final pool |
| `UseReferenceSifting` | `true` | Write the anomaly selection as full logs for the reference/merge steps |
| `SipportTimeout` | 5 min | A sipport command that runs longer is killed and treated as failed |
| `ShowSpeechBubbles` | `true` | Speech bubbles over talking colonists (can change at runtime) |
| `DialogueCheckIntervalTicks` | 900 (15 s) | How often proximity dialogue is tried |
| `PilotSessionMinutes` | 10 | Minutes of play before the "story support beginning" message |
| `VerboseLogging` | `true` | Progress and timing messages in RimWorld's log |
| `EchoPythonOutput` | `false` | Copy everything sipport prints into RimWorld's log |
| `CapTimeSpeed` | `false` | Stop the player from going faster than normal speed |

### `sifting_parameters.txt`: change between runs, no rebuild

One `key: value` per line; `#` and `//` start comments. Decimals use a dot (`0.5`, not `0,5`).

| Key | Example | What it does |
|---|---|---|
| `total_log_count` | `12` | Logs in the final pool, from both channels together |
| `reference_share` | `0.5` | Fraction of those from the reference channel (0 to 1) |
| `ncdThreshold` | `0.5` | NCD threshold for merging near-identical logs during deduplication |
| `control` | `target_count` | `fixed_depth` or `target_count` (F9 only; F1 always uses `target_count`) |
| `strategy` | `least_frequent` | `least_frequent` or `random` |
| `depth` | `1` | Tree depth for `fixed_depth` |
| `target_count` | `5` | Minimum logs for `target_count` (F9 only) |
| `seed` | `45` | Random seed |

If the file is missing, defaults are used and a warning is logged.

---

## Session output

Each map load gets a new folder:
`%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\SipportLogs\<date>_<time>\`

| File | Contents |
|---|---|
| `event_logs.txt` | Every recorded event, raw (may contain colour tags) |
| `dialogue_logs.txt` | Every line colonists said |
| `character_bios.txt` | Colony name and colonist bios, written at map load |
| `formatted_event_logs.txt` | The event log cleaned up for sifting |
| `formatted_event_logs_descriptionsonly.txt` | The same, descriptions only |
| `deduplicated_logs.txt`, `sifted_short_logs.txt`, `sifted_full_logs.txt` | Anomaly channel results |
| `reference_sifting_full_logs.txt` | Reference channel results |
| `pipeline_anomaly_candidates.txt`, `pipeline_reference_candidates.txt` | Everything each channel returned during F1, before the final pick |
| `sifting_channels_short_output.txt` | The merged final pool, descriptions only (what the LLM gets) |
| `generated_cast_block.txt` | Cast list given to the LLM |
| `generated_narrative.txt` | The narrative |
| `generated_dialogue.txt` | The dialogue lines (JSON) |
| `select_logs.txt` | sipport's raw JSON output from selection, for debugging |
| `PythonLogging_*.txt` | sipport's own logs of the generation steps |

Some steps run on their own write a few more debug files (for example `reference_sifting_debug.txt` from X).

All paths are defined in `Core/ModPaths.cs`.

---

## Event log format

```
V._JOB_Timestamp_386827_Location_(127, 0, 146)_ID_J29265_Actors_Stench_FullInfo_Stench burying Anteater (dead) in grave.
```

| Part | Meaning |
|---|---|
| `V.` / `NV.` | Visible on screen when it happened, or not |
| `CL`, `SL`, `ARC`, `HP`, `JOB` | Combat, social (and dialogue), archive/letter, health, job |
| `Timestamp` | Game tick |
| `Location` | Map cell |
| `ID` | Event ID; two lines with the same ID are the same event |
| `Actors` | Pawns involved |
| `FullInfo` | The description |

Battles also get a summary line when they go quiet. Between factions it uses RimWorld's own name (`Battle: New Arrivals vs Red Fang`); with wild animals involved it names the sides (`Battle: Stench vs. the turkey`).

---

## Building

Open `Source/StoryRecognition/StoryRecognition.csproj` in Visual Studio, or from that folder run:

```bash
dotnet build StoryRecognition.csproj
```

The DLL goes to `Assemblies/StoryRecognition.dll`. The project expects to sit in RimWorld's `Mods/` folder: it references the game's assemblies at `../../../../RimWorldWin64_Data/Managed/`, and Harmony and HugsLib in the neighbouring mod folders. Game assemblies are referenced with `Private=False` so they aren't copied into `Assemblies/`.

---

## Testing

From the repository root:

```bash
dotnet test Source/StoryRecognition.Tests
```

72 xUnit tests cover the parts that don't need the game: JSON parsing, the dialogue file reader, sifting parameters, final pool composition, the log merge and the buffered log writer. They run on .NET Framework 4.7.2, like the mod.

Anything that touches the game (patches, speech bubbles, saving) has to be checked in-game.

---

## Code layout

```
Source/StoryRecognition/
  Core/        entry point (MainEventLogGatherer), ModConfig, ModPaths, ModLog, EventLogWriter
  Patches/     Harmony patches that record game events
  Events/      formatting the event log, colonist bios
  Sifting/     merging the two channels' output
  Generation/  talking to sipport.exe (PythonBridge, SipportCli), JSON reading, final pool
  Dialogue/    proximity dialogue, gossip, speech bubbles
Source/StoryRecognition.Tests/
```

Logging goes through `ModLog`. Each line reads `[IGN_P] [Area] message`, so you can filter RimWorld's log by `[IGN_P]`.
