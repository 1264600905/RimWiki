using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RimWorld;
using Verse;

namespace RimWiki;

internal static class WikiDefRelationIndex
{
    private static readonly Dictionary<RecipeDef, List<ThingDef>> recipeUsers = [];
    private static readonly Dictionary<ThingDef, List<RecipeDef>> recipesByThing = [];
    private static readonly Dictionary<ThingDef, List<RecipeDef>> recipesByProduct = [];
    private static readonly Dictionary<ResearchProjectDef, List<ThingDef>> thingsByResearch = [];
    private static readonly Dictionary<ResearchProjectDef, List<TerrainDef>> terrainsByResearch = [];
    private static readonly Dictionary<ResearchProjectDef, List<RecipeDef>> recipesByResearch = [];
    private static readonly Dictionary<ResearchProjectDef, List<ThingDef>> plantsByResearch = [];
    private static readonly Dictionary<ResearchProjectDef, List<string>> sowTagsByResearch = [];
    private static readonly Dictionary<ResearchProjectDef, List<ResearchProjectDef>> researchChildren = [];
    private static readonly Dictionary<BiomeDef, List<TerrainDef>> terrainByBiome = [];

    internal static bool IsBuilt { get; private set; }
    internal static long LastBuildMilliseconds { get; private set; }
    internal static int RecipeUserRelationCount { get; private set; }
    internal static int ResearchRelationCount { get; private set; }
    internal static int BiomeRelationCount { get; private set; }

    internal static void Clear()
    {
        recipeUsers.Clear();
        recipesByThing.Clear();
        recipesByProduct.Clear();
        thingsByResearch.Clear();
        terrainsByResearch.Clear();
        recipesByResearch.Clear();
        plantsByResearch.Clear();
        sowTagsByResearch.Clear();
        researchChildren.Clear();
        terrainByBiome.Clear();
        IsBuilt = false;
        LastBuildMilliseconds = 0;
        RecipeUserRelationCount = 0;
        ResearchRelationCount = 0;
        BiomeRelationCount = 0;
    }

    internal static void Rebuild()
    {
        Stopwatch timer = Stopwatch.StartNew();
        Clear();

        foreach (RecipeDef recipe in DefDatabase<RecipeDef>.AllDefsListForReading)
        {
            if (recipe == null) continue;
            foreach (ThingDefCountClass product in recipe.products ?? [])
            {
                if (product?.thingDef == null) continue;
                Add(recipesByProduct, product.thingDef, recipe);
            }
            foreach (ThingDef user in recipe.recipeUsers ?? [])
                AddRecipeUser(recipe, user);
        }

        foreach (ThingDef thing in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            if (thing == null) continue;
            foreach (RecipeDef recipe in thing.recipes ?? [])
                AddRecipeUser(recipe, thing);
            foreach (RecipeDef recipe in thing.AllRecipes ?? [])
                AddRecipeUser(recipe, thing);
        }

        foreach (BuildableDef buildable in DefDatabase<BuildableDef>.AllDefsListForReading)
        {
            if (buildable == null) continue;
            foreach (ResearchProjectDef research in buildable.researchPrerequisites ?? [])
            {
                if (research == null) continue;
                if (buildable is ThingDef thing) Add(thingsByResearch, research, thing);
                if (buildable is TerrainDef terrain) Add(terrainsByResearch, research, terrain);
            }
        }

        foreach (RecipeDef recipe in DefDatabase<RecipeDef>.AllDefsListForReading)
            if (recipe != null)
                foreach (ResearchProjectDef project in recipe.DeclaredResearchRequirements())
                    Add(recipesByResearch, project, recipe);

        foreach (ThingDef plant in DefDatabase<ThingDef>.AllDefsListForReading)
            foreach (ResearchProjectDef research in plant?.plant?.sowResearchPrerequisites ?? [])
            {
                if (research == null) continue;
                Add(plantsByResearch, research, plant);
                foreach (string tag in plant.plant.sowTags ?? [])
                    Add(sowTagsByResearch, research, tag);
            }

        foreach (ResearchProjectDef child in DefDatabase<ResearchProjectDef>.AllDefsListForReading)
            foreach (ResearchProjectDef parent in child?.prerequisites ?? [])
                if (parent != null) Add(researchChildren, parent, child);

        foreach (BiomeDef biome in DefDatabase<BiomeDef>.AllDefsListForReading)
        {
            if (biome == null) continue;
            foreach (var terrain in biome.terrainsByFertility ?? [])
                if (terrain?.terrain != null) Add(terrainByBiome, biome, terrain.terrain);
            foreach (TerrainPatchMaker patchMaker in biome.terrainPatchMakers ?? [])
                foreach (TerrainThreshold threshold in patchMaker?.thresholds ?? [])
                    if (threshold?.terrain != null) Add(terrainByBiome, biome, threshold.terrain);
        }

        RecipeUserRelationCount = recipeUsers.Sum(pair => pair.Value.Count);
        ResearchRelationCount = thingsByResearch.Sum(pair => pair.Value.Count) +
                                terrainsByResearch.Sum(pair => pair.Value.Count) +
                                recipesByResearch.Sum(pair => pair.Value.Count) +
                                plantsByResearch.Sum(pair => pair.Value.Count);
        BiomeRelationCount = terrainByBiome.Sum(pair => pair.Value.Count);
        IsBuilt = true;
        timer.Stop();
        LastBuildMilliseconds = timer.ElapsedMilliseconds;
    }

    internal static List<ThingDef> RecipeUsersFor(RecipeDef recipe) => Copy(recipeUsers, recipe);
    internal static List<RecipeDef> RecipesFor(ThingDef thing) => Copy(recipesByThing, thing);
    internal static List<RecipeDef> RecipesForProduct(ThingDef product) => Copy(recipesByProduct, product);
    internal static List<ThingDef> ThingsUnlockedBy(ResearchProjectDef research) => Copy(thingsByResearch, research);
    internal static List<TerrainDef> TerrainsUnlockedBy(ResearchProjectDef research) => Copy(terrainsByResearch, research);
    internal static List<RecipeDef> RecipesUnlockedBy(ResearchProjectDef research) => Copy(recipesByResearch, research);
    internal static List<ThingDef> PlantsUnlockedBy(ResearchProjectDef research) => Copy(plantsByResearch, research);
    internal static List<string> SowTagsUnlockedBy(ResearchProjectDef research) => Copy(sowTagsByResearch, research);
    internal static List<ResearchProjectDef> ResearchChildrenOf(ResearchProjectDef research) => Copy(researchChildren, research);
    internal static List<TerrainDef> TerrainsFor(BiomeDef biome) => Copy(terrainByBiome, biome);

    internal static void ReportPerformance()
    {
        if (!Prefs.DevMode || !IsBuilt) return;
        Log.Message($"[RimWiki] Def relation indexes rebuilt: {LastBuildMilliseconds}ms, " +
                    $"recipeUsers={RecipeUserRelationCount}, researchRelations={ResearchRelationCount}, " +
                    $"biomeTerrainRelations={BiomeRelationCount}, recipeKeys={recipesByThing.Count}, " +
                    $"researchKeys={thingsByResearch.Count}");
    }

    private static void AddRecipeUser(RecipeDef recipe, ThingDef thing)
    {
        if (recipe == null || thing == null) return;
        Add(recipeUsers, recipe, thing);
        Add(recipesByThing, thing, recipe);
    }

    private static void Add<TKey, TValue>(Dictionary<TKey, List<TValue>> index, TKey key, TValue value)
    {
        if (key == null || value == null) return;
        if (!index.TryGetValue(key, out List<TValue> values))
            index[key] = values = [];
        if (!values.Contains(value)) values.Add(value);
    }

    private static List<TValue> Copy<TKey, TValue>(Dictionary<TKey, List<TValue>> index, TKey key) =>
        key != null && index.TryGetValue(key, out List<TValue> values) ? values.ToList() : [];
}
