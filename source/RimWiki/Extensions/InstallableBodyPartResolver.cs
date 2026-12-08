using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimWiki;

/// <summary>
/// Finds the surgery recipes that install a particular body-part item.
/// Ingredient membership alone is not sufficient here because medicine and
/// other surgery consumables are also ingredients of installation recipes.
/// </summary>
public static class InstallableBodyPartResolver
{
    public static List<RecipeDef> GetInstallationRecipes(ThingDef thingDef)
    {
        if (thingDef == null)
        {
            return [];
        }

        return DefDatabase<RecipeDef>.AllDefsListForReading
            .Where(recipe => IsInstallationRecipe(recipe, thingDef))
            .ToList();
    }

    public static List<Def> GetInstallationSites(ThingDef thingDef, IEnumerable<RecipeDef> recipes = null)
    {
        var sites = new List<Def>();
        var seen = new HashSet<Def>();
        recipes ??= GetInstallationRecipes(thingDef);

        foreach (var recipe in recipes)
        {
            if (recipe.appliedOnFixedBodyParts != null)
            {
                foreach (var bodyPart in recipe.appliedOnFixedBodyParts)
                {
                    if (bodyPart != null && seen.Add(bodyPart))
                    {
                        sites.Add(bodyPart);
                    }
                }
            }

            if (recipe.appliedOnFixedBodyPartGroups == null)
            {
                continue;
            }

            foreach (var bodyPartGroup in recipe.appliedOnFixedBodyPartGroups)
            {
                if (bodyPartGroup != null && seen.Add(bodyPartGroup))
                {
                    sites.Add(bodyPartGroup);
                }
            }
        }

        return sites;
    }

    public static bool IsInstallationRecipe(RecipeDef recipe, ThingDef thingDef)
    {
        if (recipe == null || thingDef == null || !IsSurgeryRecipe(recipe))
        {
            return false;
        }

        // Artificial parts and implants point back to their item through the
        // hediff they add. This excludes medicine and other consumables.
        if (recipe.addsHediff?.spawnThingOnRemoved == thingDef)
        {
            return true;
        }

        // Natural organs do not add a hediff. Their fixed body part points to
        // the organ item that is spawned when the part is removed.
        return IsNaturalBodyPartRecipe(recipe) &&
               recipe.appliedOnFixedBodyParts != null &&
               recipe.appliedOnFixedBodyParts.Any(part => part?.spawnThingOnRemoved == thingDef);
    }

    public static bool IsBodyPartThing(ThingDef thingDef)
    {
        if (thingDef?.thingCategories.NullOrEmpty() != false)
        {
            return false;
        }

        return thingDef.thingCategories.Any(category =>
            category == ThingCategoryDefOf.BodyParts ||
            category.Parents.Contains(ThingCategoryDefOf.BodyParts));
    }

    private static bool IsSurgeryRecipe(RecipeDef recipe)
    {
        return recipe.workerClass != null && typeof(Recipe_Surgery).IsAssignableFrom(recipe.workerClass);
    }

    private static bool IsNaturalBodyPartRecipe(RecipeDef recipe)
    {
        return recipe.workerClass != null &&
               typeof(Recipe_InstallNaturalBodyPart).IsAssignableFrom(recipe.workerClass);
    }
}
