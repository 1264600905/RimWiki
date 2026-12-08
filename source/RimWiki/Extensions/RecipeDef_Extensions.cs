using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace RimWiki;

[StaticConstructorOnStartup]
public static class RecipeDef_Extensions
{
    extension(RecipeDef recipeDef)
    {
        public bool HasResearchRequirement()
        {
            // Can't entirely rely on this one check as it's state may change mid-game
            if (recipeDef.researchPrerequisite != null ||
                recipeDef.researchPrerequisites?.Any(project => project != null) == true)
            {
                // Easiest check, do it first
                return true;
            }

            // Get list of things referencing
            var thingsOn = WikiDefRelationIndex.IsBuilt
                ? WikiDefRelationIndex.RecipeUsersFor(recipeDef)
                : DefDatabase<ThingDef>.AllDefsListForReading.Where(t =>
                    t.recipes != null && t.recipes.Contains(recipeDef)).ToList();

            thingsOn.AddRangeUnique(recipeDef.recipeUsers);

            // Now check for an absolute requirement
            return thingsOn.All(t => t.HasResearchRequirement());
        }

        internal IEnumerable<ResearchProjectDef> DeclaredResearchRequirements()
        {
            if (recipeDef.researchPrerequisite is { } prerequisite) yield return prerequisite;
            foreach (ResearchProjectDef project in recipeDef.researchPrerequisites ?? [])
                if (project != null && project != recipeDef.researchPrerequisite) yield return project;
        }

        public List<Def> GetResearchRequirements()
        {
            var researchDefs = recipeDef.DeclaredResearchRequirements().Distinct().Cast<Def>().ToList();

            // Get list of things recipe is used on
            var thingsOn = new List<ThingDef>();
            var recipeThings = WikiDefRelationIndex.IsBuilt
                ? WikiDefRelationIndex.RecipeUsersFor(recipeDef)
                : DefDatabase<ThingDef>.AllDefsListForReading.Where(t =>
                    t.recipes != null && t.recipes.Contains(recipeDef)).ToList();

            if (!recipeThings.NullOrEmpty())
            {
                thingsOn.AddRangeUnique(recipeThings);
            }

            // Add those linked via the recipe
            if (!recipeDef.recipeUsers.NullOrEmpty())
            {
                thingsOn.AddRangeUnique(recipeDef.recipeUsers);
            }

            // Make sure they all have hard requirements
            if (thingsOn.NullOrEmpty() || !thingsOn.All(t => t.HasResearchRequirement()))
            {
                return researchDefs;
            }

            foreach (var t in thingsOn)
            {
                researchDefs.AddRangeUnique(t.GetResearchRequirements());
            }

            // Return the list of research required
            return researchDefs;
        }

        public List<ThingDef> GetRecipeUsers()
        {
            if (WikiDefRelationIndex.IsBuilt)
                return WikiDefRelationIndex.RecipeUsersFor(recipeDef);
            var thingDefs = DefDatabase<ThingDef>.AllDefsListForReading.Where(t =>
                !t.AllRecipes.NullOrEmpty() &&
                t.AllRecipes.Contains(recipeDef)
            ).ToList();

            return !thingDefs.NullOrEmpty() ? thingDefs : [];
        }

        public List<ThingDef> GetThingsUnlocked(ref List<Def> researchDefs)
        {
            // Things it is unlocked on with research
            var thingDefs = new List<ThingDef>();
            researchDefs?.Clear();

            if (recipeDef.researchPrerequisite == null)
            {
                return thingDefs;
            }

            thingDefs.AddRangeUnique(recipeDef.recipeUsers);
            researchDefs?.AddUnique(recipeDef.researchPrerequisite);

            return thingDefs;
        }

        public bool TryFindBestRecipeIngredientsInSet_NoMix(List<Thing> availableThings, List<ThingCount> chosen)
        {
            if (recipeDef == null || availableThings == null || chosen == null) return false;
            chosen.Clear();
            var ingredientsOrdered = new List<IngredientCount>();
            var assignedThings = new HashSet<Thing>();
            var availableCounts = new DefCountList();
            availableCounts.GenerateFrom(availableThings);

            foreach (var ingredientCount in recipeDef.ingredients)
            {
                if (ingredientCount.filter.AllowedDefCount == 1)
                {
                    ingredientsOrdered.Add(ingredientCount);
                }
            }

            foreach (var ingredientCount in recipeDef.ingredients.Where(ic => !ingredientsOrdered.Contains(ic)))
            {
                ingredientsOrdered.Add(ingredientCount);
            }

            for (var orderedIndex = 0; orderedIndex < ingredientsOrdered.Count; ++orderedIndex)
            {
                var ingredientCount = ingredientsOrdered[orderedIndex];
                var hasAllRequired = false;
                for (var countsIndex = 0; countsIndex < availableCounts.Count; ++countsIndex)
                {
                    var countRequiredFor =
                        (float)ingredientCount.CountRequiredOfFor(availableCounts.GetDef(countsIndex), recipeDef);
                    if (!(countRequiredFor <= (double)availableCounts.GetCount(countsIndex)) ||
                        !ingredientCount.filter.Allows(availableCounts.GetDef(countsIndex)))
                    {
                        continue;
                    }

                    foreach (var thing in availableThings)
                    {
                        if (thing.def != availableCounts.GetDef(countsIndex) || assignedThings.Contains(thing))
                        {
                            continue;
                        }

                        var countToAdd = Mathf.Min(Mathf.FloorToInt(countRequiredFor),
                            thing.stackCount);
                        ThingCountUtility.AddToList(chosen, thing, countToAdd);
                        countRequiredFor -= countToAdd;
                        assignedThings.Add(thing);
                        if (!(countRequiredFor < 1.0 / 1000.0))
                        {
                            continue;
                        }

                        hasAllRequired = true;
                        var val = availableCounts.GetCount(countsIndex) - ingredientCount.GetBaseCount();
                        availableCounts.SetCount(countsIndex, val);
                        break;
                    }

                    if (hasAllRequired)
                    {
                        break;
                    }
                }

                if (!hasAllRequired)
                {
                    return false;
                }
            }

            return true;
        }

        public bool TryFindBestRecipeIngredientsInSet_AllowMix(List<Thing> availableThings, List<ThingCount> chosen)
        {
            if (recipeDef == null || availableThings == null || chosen == null) return false;
            chosen.Clear();
            foreach (var ingredientCount in recipeDef.ingredients)
            {
                var baseCount = ingredientCount.GetBaseCount();
                foreach (var thing in availableThings)
                {
                    if (!ingredientCount.filter.Allows(thing))
                    {
                        continue;
                    }

                    var ingredientValue = recipeDef.IngredientValueGetter.ValuePerUnitOf(thing.def);
                    if (!float.IsFinite(ingredientValue) || ingredientValue <= 0f)
                    {
                        continue;
                    }
                    var countToAdd = Mathf.Min(Mathf.CeilToInt(baseCount / ingredientValue), thing.stackCount);
                    ThingCountUtility.AddToList(chosen, thing, countToAdd);
                    baseCount -= countToAdd * ingredientValue;
                    if (baseCount <= 9.99999974737875E-05)
                    {
                        break;
                    }
                }

                if (baseCount > 9.99999974737875E-05)
                {
                    return false;
                }
            }

            return true;
        }
    }

    private sealed class DefCountList
    {
        private readonly List<float> counts = [];
        private readonly List<ThingDef> defs = [];

        public int Count => defs.Count;

        private float this[ThingDef def]
        {
            get
            {
                var index = defs.IndexOf(def);
                return index < 0 ? 0.0f : counts[index];
            }
            set
            {
                var index = defs.IndexOf(def);
                if (index < 0)
                {
                    defs.Add(def);
                    counts.Add(value);
                    index = defs.Count - 1;
                }
                else
                {
                    counts[index] = value;
                }

                CheckRemove(index);
            }
        }

        public float GetCount(int index)
        {
            return counts[index];
        }

        public void SetCount(int index, float val)
        {
            counts[index] = val;
            CheckRemove(index);
        }

        public ThingDef GetDef(int index)
        {
            return defs[index];
        }

        private void CheckRemove(int index)
        {
            if (counts[index] > 0.0)
            {
                return;
            }

            Log.Message($"Removing {defs[index].defName} as it is invalid");
            counts.RemoveAt(index);
            defs.RemoveAt(index);
        }

        private void Clear()
        {
            defs.Clear();
            counts.Clear();
        }

        public void GenerateFrom(List<Thing> things)
        {
            Clear();
            foreach (var thing in things)
            {
                this[thing.def] += thing.stackCount;
            }
        }
    }
}
