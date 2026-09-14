using HarmonyLib;
using RimWorld;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace StoryRecognition
{
    public static class ColonistsInfoUtils
    {

        private static readonly Dictionary<string, string> WorkTagMap = new Dictionary<string, string>()
        {
            { "None", "none" },
            { "ManualDumb", "dumb labor" },
            { "ManualSkilled", "skilled labor" },
            { "Violent", "violence" },
            { "Caring", "caring" },
            { "Social", "socializing" },
            { "Commoner", "dumb labor" },
            { "Intellectual", "skilled labor" },
            { "Animals", "animal handling" },
            { "Artistic", "art" },
            { "Crafting", "crafting" },
            { "Cooking", "cooking" },
            { "Firefighting", "firefighting" },
            { "Cleaning", "cleaning" },
            { "Hauling", "hauling" },
            { "PlantWork", "plant work" },
            { "Mining", "mining" },
            { "Hunting", "hunting" },
            { "Constructing", "construction" },
            { "Shooting", "shooting" },
            { "AllWork", "all work" }
        };


         /// <summary>
         /// Builds a full text block describing every current colonist — name, gender,
         /// age, backstories, incapable work types, traits, and relations — formatted
         /// for inclusion in the LLM narrative prompt.
         /// </summary>
        public static string GetCurrentColonistsFullInfo()
        {
            // Get current colonists
            List<Pawn> currentColonists = Find.ColonistBar.Entries.Select(c => c.pawn).ToList();

            string fullColonyInfo = "";

            foreach (Pawn p in currentColonists)
            {
                string name = p.Name.ToStringFull;
                string gender = p.gender.ToString().ToLower();
                string age = p.ageTracker.AgeBiologicalYears.ToString();
                string backstory = p.story.AllBackstories.Select(bs => bs.title).ToList().Join();
                string incapableOf = CleanWorkTags(p.CombinedDisabledWorkTags.ToString());
                string traits = p.story.traits.allTraits.Select(t => t.LabelCap.ToLower()).ToList().Join();
                string relations = GetAllRelationsForPawn(p, currentColonists);

                fullColonyInfo += $"Name: {name}\nGender: {gender}\nAge: {age}\nBackstories: {backstory}\nIncapable of: {incapableOf}\nTraits: {traits}\nRelations: {relations}\n\n";
            }

            return fullColonyInfo;
        }

         /// <summary>
         /// Converts RimWorld's internal WorkTags enum names (e.g. "ManualDumb") into
         /// the human-readable labels used in the LLM prompt, dropping any tag not
         /// present in WorkTagMap.
         /// </summary>
        private static string CleanWorkTags(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return string.Empty;

            return string.Join(", ",
                input
                    .Split(',')
                    .Select(t => t.Trim())
                    .Where(t => WorkTagMap.TryGetValue(t, out _))
                    .Select(t => WorkTagMap[t])
                    .Distinct()
            );
        }


         /// <summary>
         /// Builds a de-duplicated, human-readable relations list for a colonist:
         /// direct relations (family, bonds, etc.) plus anyone else with opinion >= 20
         /// labeled as "friend" — without listing the same pawn twice under both.
         /// </summary>
        private static string GetAllRelationsForPawn(Pawn p, IEnumerable<Pawn> allRelevantPawns)
        {
            if (p == null || p.relations == null) return string.Empty;

            var relationStrings = new List<string>();

            // Direct relations (spouse, parent, sibling, bond, etc.) take priority —
            // these are more specific/meaningful than the generic "friend" label.
            foreach (var rel in p.relations.DirectRelations)
            {
                if (rel.otherPawn == null) continue;

                relationStrings.Add($"{rel.otherPawn.Name.ToStringFull} ({rel.def.GetGenderSpecificLabel(rel.otherPawn).ToLower()})");
            }

            // Opinion-based "friend" label — only added for pawns that don't already
            // have a direct relation recorded above, so nobody appears twice.
            foreach (var other in allRelevantPawns)
            {
                if (other == null || other == p) continue;

                int opinion = p.relations.OpinionOf(other);
                if (opinion >= 20) relationStrings.Add($"{other.Name.ToStringFull} (friend)");
            }

            return string.Join(", ", relationStrings.OrderBy(s => s));
        }






    }
}
