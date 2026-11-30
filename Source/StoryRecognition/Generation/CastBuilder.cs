// CastBuilder.cs
// Builds a "cast list" (who is a colonist, raider, animal, ...) from the actor ids
// that appear in the final log pool, so it can be added to the narrative and
// dialogue prompts.
//
// Written against RimWorld 1.5 / C# 7.3 conventions, but NOT compiled against your
// assemblies. Check member names in dnSpy if something does not resolve
// (marked with "VERIFY" below).
//
// Log format assumed:
//   NV._JOB_Timestamp_615053_Location_(57, 0, 137)_ID_J6_Actors_Ibex23957_FullInfo_A(n) ibex doe wandering.
// The Actors field holds Thing.ThingID values (def name + number), e.g. "Ibex23957".

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using RimWorld;
using Verse;

namespace StoryRecognition.Generation
{
    public class CastMember
    {
        public string ThingId;
        public string Name;         // short label, as it appears in the logs ("Stench", "Walrus")
        public string FullName;     // full name if different ("Lidia 'Stench' Schmitt")
        public string Description;  // what it is, worded for the LLM
        public string Faction;      // faction name, if any
        public string Species;      // kind label ("ibex", "colonist", ...)
        public string Gender;       // humans only
        public string Owner;        // master of a tamed animal
        public string Status;       // alive / downed / dead
        public bool Stale;          // true if built from the cache, not from a live pawn

        public string ToPromptLine()
        {
            var parts = new List<string> { Description };
            if (!string.IsNullOrEmpty(Faction)) parts.Add("from faction " + Faction);
            if (!string.IsNullOrEmpty(Gender)) parts.Add(Gender);
            if (!string.IsNullOrEmpty(Owner)) parts.Add("belongs to " + Owner);
            if (Status != "alive") parts.Add(Status);

            string label = string.IsNullOrEmpty(FullName) ? Name : Name + " (" + FullName + ")";
            return "- " + label + ": " + string.Join(", ", parts.ToArray());
        }
    }

    public static class CastBuilder
    {
        private const string FullInfoMarker = "_FullInfo_";

        // Non-greedy: everything between "_Actors_" and "_FullInfo_".
        private static readonly Regex ActorsRx =
            new Regex(@"_Actors_(?<actors>.*?)_FullInfo_", RegexOptions.Compiled);

        // How several actors are separated inside the Actors field. CONFIRM against your logger.
        private static readonly char[] ActorSeparators = { ',', ';', '|' };

        // Survives pawns being discarded (e.g. dead raiders from an earlier session).
        // Cleared on game load; fine for experiments.
        private static readonly Dictionary<string, CastMember> Registry =
            new Dictionary<string, CastMember>();

        // ------------------------------------------------------------------
        // Public API
        // ------------------------------------------------------------------

        /// <summary>
        /// Call this where the mod writes a log, for each actor pawn. It snapshots the
        /// pawn so the cast can still be built after the pawn is gone.
        /// </summary>
        public static void Remember(Pawn pawn)
        {
            if (pawn == null) return;
            Registry[pawn.ThingID] = FromPawn(pawn);
        }

        /// <summary>
        /// Convenience: logs in, ready-to-paste prompt block out. Run on the MAIN thread,
        /// then hand the resulting string to your (async) LLM request.
        /// Set matchNames to true if the Actors field lists only the initiator and
        /// targets (e.g. "Walrus" in "Stench hit Walrus") are missing from the cast.
        /// </summary>
        public static string BuildCastBlock(List<string> logs, bool matchNames = false)
        {
            
            var ids = ExtractActorIds(logs);

            if (matchNames)
            {
                foreach (var id in ExtractIdsMentionedByName(logs))
                    if (!ids.Contains(id)) ids.Add(id);
            }

            var cast = BuildCast(ids);
            if (cast.Count == 0) return string.Empty;

            var sb = new StringBuilder();
            // sb.AppendLine("### Secondary Cast (entities appearing in the events) ###");
            foreach (var line in cast.Select(c => c.ToPromptLine()).Distinct())
                sb.AppendLine(line);
            return sb.ToString();
        }

        /// <summary>Pulls the distinct actor ids out of the log strings, in order of appearance.</summary>
        public static List<string> ExtractActorIds(IEnumerable<string> logs)
        {
            var ids = new List<string>();
            var seen = new HashSet<string>();

            foreach (var log in logs)
            {
                if (string.IsNullOrEmpty(log)) continue;
                var match = ActorsRx.Match(log);
                if (!match.Success) continue; // e.g. letters or battle entries with no actors

                var raw = match.Groups["actors"].Value.Split(ActorSeparators, StringSplitOptions.RemoveEmptyEntries);
                foreach (var part in raw)
                {
                    var id = part.Trim();
                    if (id.Length == 0 || id.Equals("None", StringComparison.OrdinalIgnoreCase)) continue;
                    if (seen.Add(id)) ids.Add(id);
                }
            }
            return ids;
        }

        /// <summary>Resolves ids to cast entries: live pawn first, then the cache.</summary>
        public static List<CastMember> BuildCast(IEnumerable<string> actorIds)
        {
            var index = BuildPawnIndex();
            var cast = new List<CastMember>();

            foreach (var id in actorIds)
            {
                Pawn pawn;
                CastMember member;

                if (index.TryGetValue(id, out pawn))
                {
                    if (pawn.IsColonist) continue; // skip the player colony, it's not part of the cast as it's already known to the LLM
                    if (pawn.RaceProps.Animal && pawn.Faction != Faction.OfPlayer) continue; // skip wild animals, they are usually not named and don't have much narrative significance

                    member = FromPawn(pawn);
                    Registry[id] = member;
                }
                else if (Registry.TryGetValue(id, out member))
                {
                    member.Stale = true; // status may be out of date
                }
                else
                {
                    ModLog.Warn("Cast", "Unknown actor id, left out of the cast: " + id);
                    continue;
                }
                cast.Add(member);
            }
            return cast;
        }

        // ------------------------------------------------------------------
        // Classification
        // ------------------------------------------------------------------

        private static CastMember FromPawn(Pawn p)
        {
            var m = new CastMember
            {
                ThingId = p.ThingID,
                Name = p.LabelShort,
                Species = p.KindLabel,
                Faction = p.Faction != null ? p.Faction.Name : null,
                Status = p.Dead ? "dead" : (p.Downed ? "downed" : "alive")
            };

            if (p.Name != null)
            {
                string full = p.Name.ToStringFull;
                if (!string.Equals(full, m.Name, StringComparison.Ordinal)) m.FullName = full;
            }

            if (p.RaceProps.IsMechanoid) // VERIFY: RaceProperties.IsMechanoid
            {
                m.Description = p.HostileTo(Faction.OfPlayer) ? "hostile mechanoid" : "mechanoid";
            }
            else if (p.RaceProps.Animal)
            {
                if (p.Faction == Faction.OfPlayer)
                {
                    m.Description = "tamed animal (" + p.KindLabel + ")";
                    if (p.playerSettings != null && p.playerSettings.Master != null)
                        m.Owner = p.playerSettings.Master.LabelShort;
                }
                else
                {
                    // m.Description = "wild animal (" + p.KindLabel + ")";
                    // We ignore wild animals for now, as they are usually not named and don't have much narrative significance. If needed, we can add them later.
                }
            }
            else if (p.RaceProps.Humanlike)
            {
                m.Gender = p.gender == Gender.Male ? "male" : (p.gender == Gender.Female ? "female" : null);

                if (p.IsPrisonerOfColony) m.Description = "prisoner held by the colony";
                else if (p.IsSlaveOfColony) m.Description = "slave of the colony";   // VERIFY (1.4+)
                // else if (p.IsColonist) m.Description = "colonist (member of the player's colony)";
                else if (p.Faction == null) m.Description = "person with no faction";
                else if (p.HostileTo(Faction.OfPlayer))
                    m.Description = "hostile human";
                else m.Description = "non-hostile human visitor";
            }
            else
            {
                m.Description = "creature";
            }

            return m;
        }

        // ------------------------------------------------------------------
        // Lookup helpers
        // ------------------------------------------------------------------

        private static Dictionary<string, Pawn> BuildPawnIndex()
        {
            var index = new Dictionary<string, Pawn>();

            // VERIFY: PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead
            foreach (var p in PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead)
                if (p != null) index[p.ThingID] = p;

            // Dead pawns that were discarded can still be reachable through their corpse.
            foreach (var p in CorpsePawns())
                index[p.ThingID] = p;

            return index;
        }

        private static IEnumerable<Pawn> CorpsePawns()
        {
            foreach (var map in Find.Maps)
                foreach (var thing in map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse))
                {
                    var corpse = thing as Corpse;
                    if (corpse != null && corpse.InnerPawn != null) yield return corpse.InnerPawn;
                }
        }

        private static IEnumerable<Pawn> MapPawns()
        {
            foreach (var map in Find.Maps)
                foreach (var p in map.mapPawns.AllPawns)
                    yield return p;
        }

        // Find named pawns that are mentioned in the log text but are not in the Actors
        // field (e.g. "Gallo" in "Lumi burying Gallo": a job's Actors holds only the pawn
        // doing it). Only named pawns are matched (humans and named animals), so generic
        // labels like "hare" don't cause false hits.
        //
        // Pawns on a map (alive or as a corpse) come first; world pawns (visitors who left,
        // dead pawns kept by the world) are used only for names no map pawn has. A name a
        // colonist has is never matched (the mention is the colonist), and a name shared by
        // several pawns at the same level is skipped rather than guessed.
        private static List<string> ExtractIdsMentionedByName(List<string> logs)
        {
            var found = new List<string>();
            var candidates = NamedCandidates();

            foreach (var log in logs)
            {
                if (string.IsNullOrEmpty(log)) continue;
                int cut = log.IndexOf(FullInfoMarker, StringComparison.Ordinal);
                string text = cut >= 0 ? log.Substring(cut + FullInfoMarker.Length) : log;

                foreach (var pair in candidates)
                {
                    if (found.Contains(pair.Value.ThingID)) continue;
                    if (ContainsWord(text, pair.Key)) found.Add(pair.Value.ThingID);
                }
            }
            return found;
        }

        /// <summary>One pawn per short name that can be matched without ambiguity.</summary>
        private static Dictionary<string, Pawn> NamedCandidates()
        {
            var onMap = MapPawns().Concat(CorpsePawns()).Where(p => p != null && p.Name != null)
                                  .GroupBy(p => p.ThingID).Select(g => g.First()).ToList();
            var mapIds = new HashSet<string>(onMap.Select(p => p.ThingID));
            var inWorld = PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead
                                     .Where(p => p != null && p.Name != null && !mapIds.Contains(p.ThingID))
                                     .GroupBy(p => p.ThingID).Select(g => g.First()).ToList();

            var colonistNames = new HashSet<string>(onMap.Concat(inWorld).Where(p => p.IsColonist)
                                                         .Select(p => p.LabelShort));
            var result = new Dictionary<string, Pawn>();

            foreach (var tier in new[] { onMap, inWorld })
            {
                foreach (var group in tier.GroupBy(p => p.LabelShort))
                {
                    string name = group.Key;
                    if (string.IsNullOrEmpty(name) || colonistNames.Contains(name) || result.ContainsKey(name))
                        continue;
                    if (group.Count() > 1)
                    {
                        ModLog.Info("Cast", $"Several pawns are called {name}; mentions of that name are left out of the cast.");
                        result[name] = null;   // blocks the world tier from guessing too
                        continue;
                    }
                    result[name] = group.First();
                }
            }

            return result.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        private static bool ContainsWord(string text, string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            return Regex.IsMatch(text, @"\b" + Regex.Escape(word) + @"\b");
        }
    }
}
