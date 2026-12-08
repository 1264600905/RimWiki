using System.Collections.Generic;
using System.Linq;
using Verse;

namespace RimWiki;

[StaticConstructorOnStartup]
public static class ResearchProjectDef_Extensions
{
    private static readonly Dictionary<ushort, List<Pair<Def, string>>> _unlocksCache;

    static ResearchProjectDef_Extensions()
    {
        _unlocksCache = new Dictionary<ushort, List<Pair<Def, string>>>();
    }

    internal static void ClearCache() => _unlocksCache.Clear();

    extension(ResearchProjectDef research)
    {
        public List<ResearchProjectDef> ExclusiveDescendants()
        {
            var descendants = new List<ResearchProjectDef>();

            // recursively go through all children
            // populate initial queue
            var queue = new Queue<ResearchProjectDef>(
                (WikiDefRelationIndex.IsBuilt
                    ? WikiDefRelationIndex.ResearchChildrenOf(research)
                    : DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(res =>
                        res?.prerequisites?.Contains(research) == true)).Where(def => def != null));
            HashSet<ResearchProjectDef> visited = [];

            // for each item in queue, determine if there's something unlocking it
            // if not, add to the list, and queue up children.
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();

                if (!visited.Add(current))
                {
                    continue;
                }

                descendants.Add(current);
                foreach (ResearchProjectDef descendant in
                         (WikiDefRelationIndex.IsBuilt
                             ? WikiDefRelationIndex.ResearchChildrenOf(current)
                             : DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(res =>
                                 res?.prerequisites?.Contains(current) == true)))
                {
                    queue.Enqueue(descendant);
                }
            }

            return descendants;
        }

        public List<ResearchProjectDef> GetPrerequisitesRecursive()
        {
            var result = new List<ResearchProjectDef>();
            if (research.prerequisites.NullOrEmpty())
            {
                return result;
            }

            var stack = new Stack<ResearchProjectDef>(
                research.prerequisites.Where(parent => parent != null && parent != research));
            HashSet<ResearchProjectDef> visited = [];

            while (stack.Count > 0)
            {
                var parent = stack.Pop();
                if (!visited.Add(parent)) continue;
                result.Add(parent);

                if (parent.prerequisites.NullOrEmpty())
                {
                    continue;
                }

                foreach (var grandparent in parent.prerequisites.Where(grandparent =>
                             grandparent != null && grandparent != parent))
                {
                    stack.Push(grandparent);
                }
            }

            return result.Distinct().ToList();
        }

        public List<Pair<Def, string>> GetUnlockDefsAndDescs()
        {
            if (_unlocksCache.TryGetValue(research.shortHash, out var descs))
            {
                return descs;
            }

            var unlocks = new List<Pair<Def, string>>();

            // dumps recipes/plants unlocked, because of the peculiar way CCL helpdefs are done.
            var dump = new List<ThingDef>();

            unlocks.AddRange(research.GetThingsUnlocked()
                .Where(d => d.IconTexture() != null)
                .Select(d => new Pair<Def, string>(d, "RimWiki_AllowsBuilding".Translate(d.LabelCap))));
            unlocks.AddRange(research.GetTerrainUnlocked()
                .Where(d => d.IconTexture() != null)
                .Select(d => new Pair<Def, string>(d, "RimWiki_AllowsBuilding".Translate(d.LabelCap))));
            unlocks.AddRange(research.GetRecipesUnlocked(ref dump)
                .Where(d => d.IconTexture() != null)
                .Select(d => new Pair<Def, string>(d, "RimWiki_AllowsCrafting".Translate(d.LabelCap))));
            var sowTags = research.GetSowTagsUnlocked(ref dump).ToCommaList();
            unlocks.AddRange(dump.Where(d => d.IconTexture() != null)
                .Select(d => new Pair<Def, string>(d, "RimWiki_AllowsSowing".Translate(d.LabelCap, sowTags))));

            _unlocksCache.Add(research.shortHash, unlocks);
            return unlocks;
        }

        public List<ThingDef> GetThingsUnlocked()
        {
            // Buildings it unlocks
            var thingsOn = new List<ThingDef>();
            var researchThings = WikiDefRelationIndex.IsBuilt
                ? WikiDefRelationIndex.ThingsUnlockedBy(research)
                : DefDatabase<ThingDef>.AllDefsListForReading.Where(t =>
                {
                    var r = t.GetResearchRequirements();
                    return r != null && r.Contains(research);
                }).ToList();

            if (!researchThings.NullOrEmpty())
            {
                thingsOn.AddRangeUnique(researchThings);
            }

            return thingsOn;
        }

        public List<TerrainDef> GetTerrainUnlocked()
        {
            // Buildings it unlocks
            var thingsOn = new List<TerrainDef>();
            var researchThings = WikiDefRelationIndex.IsBuilt
                ? WikiDefRelationIndex.TerrainsUnlockedBy(research)
                : DefDatabase<TerrainDef>.AllDefsListForReading.Where(t =>
                {
                    var r = t.GetResearchRequirements();
                    return r != null && r.Contains(research);
                }).ToList();

            if (!researchThings.NullOrEmpty())
            {
                thingsOn.AddRangeUnique(researchThings);
            }

            return thingsOn;
        }

        public List<RecipeDef> GetRecipesUnlocked(ref List<ThingDef> thingDefs)
        {
            // Recipes on buildings it unlocks
            var recipes = new List<RecipeDef>();
            thingDefs?.Clear();

            // Add all recipes using this research projects
            var researchRecipes = WikiDefRelationIndex.IsBuilt
                ? WikiDefRelationIndex.RecipesUnlockedBy(research)
                : DefDatabase<RecipeDef>.AllDefsListForReading.Where(d =>
                    d != null && d.DeclaredResearchRequirements().Contains(research)).ToList();

            if (!researchRecipes.NullOrEmpty())
            {
                recipes.AddRangeUnique(researchRecipes);
            }

            if (thingDefs == null)
            {
                return recipes;
            }

            // Add buildings for those recipes
            foreach (var r in recipes)
            {
                if (!r.recipeUsers.NullOrEmpty())
                {
                    thingDefs.AddRangeUnique(r.recipeUsers);
                }

                var recipeThings = WikiDefRelationIndex.IsBuilt
                    ? WikiDefRelationIndex.RecipeUsersFor(r)
                    : DefDatabase<ThingDef>.AllDefsListForReading.Where(d =>
                        !d.recipes.NullOrEmpty() && d.recipes.Contains(r)).ToList();
                if (!recipeThings.NullOrEmpty())
                {
                    thingDefs.AddRangeUnique(recipeThings);
                }
            }

            return recipes;
        }

        public List<string> GetSowTagsUnlocked(ref List<ThingDef> thingDefs)
        {
            var sowTags = new List<string>();
            thingDefs?.Clear();

            // Add all plants using this research project
            var researchPlants = WikiDefRelationIndex.IsBuilt
                ? WikiDefRelationIndex.PlantsUnlockedBy(research)
                : DefDatabase<ThingDef>.AllDefsListForReading.Where(d =>
                    d?.plant != null &&
                    !d.plant.sowResearchPrerequisites.NullOrEmpty() &&
                    d.plant.sowResearchPrerequisites.Contains(research)).ToList();

            if (researchPlants.NullOrEmpty())
            {
                return sowTags;
            }

            foreach (var plant in researchPlants)
            {
                sowTags.AddRangeUnique(plant.plant?.sowTags);
            }

            thingDefs?.AddRangeUnique(researchPlants);

            return sowTags;
        }

        public List<Def> GetResearchRequirements()
        {
            var researchDefs = new List<Def>();

            if (research.prerequisites != null)
            {
                researchDefs.AddRangeUnique(research.prerequisites.ConvertAll<Def>(def => def));
            }

            // Return the list of research required
            return researchDefs;
        }

        public List<Def> GetResearchUnlocked()
        {
            var researchDefs = new List<Def>();
            IEnumerable<ResearchProjectDef> children = WikiDefRelationIndex.IsBuilt
                ? WikiDefRelationIndex.ResearchChildrenOf(research)
                : DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(rd =>
                    !rd.prerequisites.NullOrEmpty() && rd.prerequisites.Contains(research));
            researchDefs.AddRangeUnique(children.ToList().ConvertAll<Def>(def => def));
            return researchDefs;
        }
    }
}
