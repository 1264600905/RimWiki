using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private sealed record PreviewStatRow(string Id, string Label, string ValueLabel, float Fill, bool Negative)
    {
        public FloatRange? TemperatureRange { get; init; }
        public FloatRange? OptimalTemperatureRange { get; init; }
        public RangedWeaponTiming WeaponTiming { get; init; }
        public string Tooltip { get; init; }
        public Def Link { get; init; }
        public bool WideValue { get; init; }
        public ProgressAppearance Progress { get; set; }
        public float Height => WeaponTiming != null ? 44f : TemperatureRange.HasValue ? 38f : 26f;
    }
    private static int cacheGeneration;
    private int observedGeneration = -1;
    private string cacheLanguage;
    private TemperatureDisplayMode cacheTemperatureMode;
    private Map cacheMap;
    private int researchFingerprint;
    private float nextContextCheck;
    private readonly Dictionary<(HelpDef, BuildableDef, ThingDef, QualityCategory, Thing), List<PreviewStatRow>> previewRows = [];
    private readonly Dictionary<BuildableDef, List<ThingDef>> allowedStuffCache = [];
    private readonly Dictionary<Def, List<BillTarget>> billTargetsCache = [];
    private float nextBillRefresh;
    private BuildableDef cachedDesignatorDef;
    private Designator_Build cachedDesignator;
    private float nextDesignatorRefresh;
    private int visibleModsCount;
    private string cachedModQuery;
    private List<ModFilterEntry> cachedVisibleMods;
    private List<GeneDef> cachedIndexedGenes = [];
    private sealed record GeneGroup(string Label, List<GeneDef> Genes);
    private sealed record GeneTile(GeneDef Gene, Rect Rect);
    private sealed record GeneLayout(List<GeneTile> Tiles, float Height);
    private readonly List<GeneGroup> cachedGeneGroups = [];
    private readonly Dictionary<GeneDef, GeneGroup> geneGroupsByDef = [];
    private readonly Dictionary<(string, float), GeneLayout> geneLayouts = [];
    private static readonly Dictionary<ThingDef, List<RecipeDef>> recipesByProduct = [];
    private static readonly Dictionary<ResearchProjectDef, Def> researchIconDefs = [];
    private GeneLayout CachedGeneLayout(string key, List<GeneDef> genes, float width)
    {
        var cacheKey = (key, width);
        if (geneLayouts.TryGetValue(cacheKey, out var layout)) return layout;
        int columns = Mathf.Max(1, Mathf.FloorToInt(width / 72f));
        float tileWidth = width / columns;
        List<GeneTile> tiles = new(genes.Count);
        float y = 28f;
        for (int start = 0; start < genes.Count; start += columns)
        {
            Text.Font = GameFont.Tiny;
            float labelHeight = 0f;
            int end = Mathf.Min(genes.Count, start + columns);
            for (int index = start; index < end; index++)
                labelHeight = Mathf.Max(labelHeight, CachedGeneLabelHeight(genes[index], tileWidth - 4f));
            Text.Font = GameFont.Small;
            float tileHeight = tileWidth - Text.LineHeight + labelHeight + 6f;
            for (int index = start; index < end; index++)
            {
                int column = index - start;
                tiles.Add(new GeneTile(genes[index], new Rect(column * tileWidth, y, tileWidth - 4f, tileHeight)));
            }
            y += tileHeight + 6f;
        }
        if (geneLayouts.Count >= 256) geneLayouts.Clear();
        geneLayouts[cacheKey] = layout = new GeneLayout(tiles, y);
        return layout;
    }
    private readonly Dictionary<string, List<GeneDef>> sortedGeneGroups = [];
    private readonly Dictionary<(GeneDef, float), float> geneLabelHeights = [];
    private readonly Dictionary<GeneDef, string> geneDescriptions = [];
    private readonly Dictionary<(string, float, GameFont), float> textHeights = [];
    private HelpDef cachedTraitHelp;
    private Pawn cachedTraitPawn;
    private string cachedTraitText;
    private float nextTraitRefresh;
    private long previewBuildTicks, previewBuildBytes, previewHits, previewBuilds;
    private string draggingProgressRow;

    // Preserve the pre-grouping Research root key even when source mods are
    // added/removed. A child package ID must never decide this root's identity.
    private const string ResearchTreeKey = "Research_HelpCategoryDef";
    private static bool IsResearchCategory(HelpCategoryDef category) =>
        category.defName == ResearchTreeKey || IsResearchSourceKey(category.defName);
    private static bool IsResearchSourceKey(string key) =>
        key?.StartsWith("RimWiki_Research_", StringComparison.Ordinal) == true;

    private static string TopLevelKey(ModCategory mod) => mod.HelpCategories.Any(IsResearchCategory)
        ? ResearchTreeKey
        : mod.HelpCategories.Select(category => category.defName)
            .OrderBy(name => name, StringComparer.Ordinal).FirstOrDefault() ?? mod.ModName;

    private static void MigrateResearchTreeState()
    {
        List<string> childKeys = CachedHelpCategories.SelectMany(mod => mod.HelpCategories)
            .Where(IsResearchCategory).Select(category => category.defName).ToList();
        var settings = RimWikiMod.Settings;
        if (settings.ExpandedCategoryDefNames.Remove(ResearchTreeKey))
            foreach (string key in childKeys)
                if (!settings.ExpandedCategoryDefNames.Contains(key)) settings.ExpandedCategoryDefNames.Add(key);

        // Also accept root keys saved by the first implementation batch.
        if (settings.ExpandedTopLevelCategoryNames.RemoveAll(IsResearchSourceKey) > 0 &&
            !settings.ExpandedTopLevelCategoryNames.Contains(ResearchTreeKey))
            settings.ExpandedTopLevelCategoryNames.Add(ResearchTreeKey);

        MigrateResearchSnapshot(settings.SearchTreeSnapshot, string.Empty, childKeys);
        foreach (int view in settings.SavedTreeViews)
            MigrateResearchSnapshot(settings.ViewTreeStates, view + "|", childKeys);
    }

    private static void MigrateResearchSnapshot(List<string> expanded, string prefix, List<string> childKeys)
    {
        if (expanded.Remove(prefix + "cat:" + ResearchTreeKey))
            foreach (string key in childKeys)
                if (!expanded.Contains(prefix + "cat:" + key)) expanded.Add(prefix + "cat:" + key);
        string rootPrefix = prefix + "top:";
        if (expanded.RemoveAll(key => key.StartsWith(rootPrefix, StringComparison.Ordinal) &&
                IsResearchSourceKey(key.Substring(rootPrefix.Length))) > 0 &&
            !expanded.Contains(rootPrefix + ResearchTreeKey))
            expanded.Add(rootPrefix + ResearchTreeKey);
    }

    private static void SaveStorageState(StorageCategoryNode node, List<string> expanded)
    {
        if (node == null) return;
        if (node.Expanded) expanded.Add(node.Key);
        foreach (var child in node.Children) SaveStorageState(child, expanded);
    }

    private static void RestoreStorageState(StorageCategoryNode node)
    {
        if (node == null) return;
        node.Expanded = node == CachedStorageItems ||
            RimWikiMod.Settings.ExpandedStorageDefNames.Contains(node.Key);
        foreach (var child in node.Children) RestoreStorageState(child);
    }

    private void RefreshCacheContext(bool force = false)
    {
        float now = Time.realtimeSinceStartup;
        if (!force && now < nextContextCheck && observedGeneration == cacheGeneration && cacheMap == Find.CurrentMap) return;
        nextContextCheck = now + 2f;
        string language = LanguageDatabase.activeLanguage?.folderName;
        bool metadataChanged = observedGeneration != cacheGeneration || cacheLanguage != language;
        int fingerprint = 17;
        if (Current.ProgramState == ProgramState.Playing && Find.ResearchManager != null)
            foreach (var research in DefDatabase<ResearchProjectDef>.AllDefsListForReading)
                fingerprint = unchecked(fingerprint * 31 + (research.IsFinished ? 1 : 0));
        bool changed = force || observedGeneration != cacheGeneration || cacheLanguage != language ||
            cacheTemperatureMode != Prefs.TemperatureMode ||
            cacheMap != Find.CurrentMap || fingerprint != researchFingerprint;
        if (!changed) return;
        observedGeneration = cacheGeneration;
        cacheLanguage = language;
        cacheTemperatureMode = Prefs.TemperatureMode;
        cacheMap = Find.CurrentMap;
        researchFingerprint = fingerprint;
        previewRows.Clear();
        researchPanels.Clear();
        if (metadataChanged)
        {
            marqueeLayouts.Clear();
            marqueeHoveredLabel = null;
            abilityDetails.Clear();
            vpeAbilityDetails.Clear();
            abilityTooltips.Clear();
            grantedAbilityLinks.Clear();
            abilitySourceLinks.Clear();
            actionDetails.Clear();
            actionLinks.Clear();
            WikiActionVerbs.ClearCache();
            weaponTraitReports.Clear();
            combatExtendedAmmoTargets.Clear();
            researchIconDefs.Clear();
        }
        allowedStuffCache.Clear();
        billTargetsCache.Clear();
        sortedGeneGroups.Clear();
        geneLabelHeights.Clear();
        geneLayouts.Clear();
        geneDescriptions.Clear();
        textHeights.Clear();
        cachedTraitHelp = null;
        cachedDesignatorDef = null;
        previewRequestDef = null;
        cachedVisibleMods = null;
        WikiResearchInfo.Invalidate();
        if (metadataChanged)
            foreach (var help in DefDatabase<HelpDef>.AllDefsListForReading)
            {
                help.InvalidateSearchIndex();
                help.PrepareSearchIndex();
            }
        // On PreOpen state is restored first; subsequent context changes refresh the active projection.
        if (!force && CachedHelpCategories != null) Filter(retainNavigation: true);
    }

    private List<PreviewStatRow> GetPreviewRows(BuildableDef def, StatRequest request)
    {
        var key = (SelectedHelpDef, def, PreviewStuff, PreviewQuality, TimingWeaponInstance(def));
        if (previewRows.TryGetValue(key, out var rows))
        {
            previewHits++;
            return rows;
        }
        long ticks = Stopwatch.GetTimestamp();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        rows = BuildUnifiedRows(def, request);
        previewBuildTicks += Stopwatch.GetTimestamp() - ticks;
        previewBuildBytes += GC.GetAllocatedBytesForCurrentThread() - bytes;
        previewBuilds++;
        // Bounded by recently visited previews, never material × quality × all defs.
        if (previewRows.Count >= 24) previewRows.Clear();
        previewRows[key] = rows;
        return rows;
    }

    private List<ThingDef> AllowedStuffs(BuildableDef def)
    {
        if (allowedStuffCache.TryGetValue(def, out var stuffs)) return stuffs;
        stuffs = [];
        try
        {
            if (def.MadeFromStuff)
                foreach (ThingDef stuff in GenStuff.AllowedStuffsFor(def))
                    if (stuff?.stuffProps != null) stuffs.Add(stuff);
        }
        catch (Exception exception)
        {
            ReportPreviewStatFailure(def, null, "allowed materials", exception);
        }
        return allowedStuffCache[def] = stuffs;
    }

    private Designator_Build CachedBuildDesignator(BuildableDef def)
    {
        if (cachedDesignatorDef != def || Time.realtimeSinceStartup >= nextDesignatorRefresh)
        {
            cachedDesignatorDef = def;
            nextDesignatorRefresh = Time.realtimeSinceStartup + 1f;
            cachedDesignator = BuildCopyCommandUtility.FindAllowedDesignator(def) as Designator_Build;
        }
        return cachedDesignator;
    }

    private List<BillTarget> CachedBillTargets(Def def)
    {
        if (Time.realtimeSinceStartup >= nextBillRefresh)
        {
            nextBillRefresh = Time.realtimeSinceStartup + 1f;
            billTargetsCache.Clear();
        }
        if (!billTargetsCache.TryGetValue(def, out var targets))
            billTargetsCache[def] = targets = def is RecipeDef recipe ? GetBillTargets(recipe) : GetBillTargets(def is HelpDef help ? help.keyDef as ThingDef ?? (help.keyDef as PawnKindDef)?.race : def as ThingDef);
        return targets;
    }

    private List<ModFilterEntry> VisibleModEntries()
    {
        if (cachedVisibleMods == null || cachedModQuery != modFilterSearch)
        {
            cachedModQuery = modFilterSearch;
            cachedVisibleMods = CachedModFilterEntries.Where(MatchesModFilterSearch).ToList();
        }
        return cachedVisibleMods;
    }

    private void RebuildGeneCaches()
    {
        foreach (var help in grantedAbilityLinks.Keys.Where(help => help.IsGeneCollection).ToList())
            grantedAbilityLinks.Remove(help);
        cachedIndexedGenes = DefDatabase<HelpDef>.AllDefsListForReading
            .Where(help => help.keyDef is GeneDef && RimWikiMod.IncludesPackage(help.SourcePackageId) &&
                (!RimWikiMod.Settings.OnlyShowUnlockedResearchItems || help.ResearchInfo is { IsUnlocked: true }))
            .Select(help => (GeneDef)help.keyDef).ToList();
        sortedGeneGroups.Clear();
        geneLayouts.Clear();
        cachedGeneGroups.Clear();
        geneGroupsByDef.Clear();
        var archite = new GeneGroup("RimWiki_ArchiteGenes".Translate(), cachedIndexedGenes.Where(IsArchiteGene).ToList());
        cachedGeneGroups.Add(archite);
        foreach (var gene in archite.Genes) geneGroupsByDef[gene] = archite;
        foreach (var group in cachedIndexedGenes.Where(gene => !IsArchiteGene(gene)).GroupBy(gene => gene.displayCategory)
                     .OrderBy(group => group.Key, Comparer<GeneCategoryDef>.Create(CompareGeneCategories)))
        {
            var cached = new GeneGroup(group.Key?.LabelCap ?? "RimWiki_UncategorizedGenes".Translate(), group.ToList());
            cachedGeneGroups.Add(cached);
            foreach (var gene in cached.Genes) geneGroupsByDef[gene] = cached;
        }
    }

    private static void RebuildRecipeIndex()
    {
        recipesByProduct.Clear();
        foreach (var recipe in DefDatabase<RecipeDef>.AllDefsListForReading)
            foreach (var product in recipe.products ?? [])
            {
                if (product?.thingDef == null) continue;
                if (!recipesByProduct.TryGetValue(product.thingDef, out var recipes))
                    recipesByProduct[product.thingDef] = recipes = [];
                if (!recipes.Contains(recipe)) recipes.Add(recipe);
            }
    }

    private List<GeneDef> SortedGenes(string groupKey, IEnumerable<GeneDef> source)
    {
        if (!sortedGeneGroups.TryGetValue(groupKey, out var genes))
            sortedGeneGroups[groupKey] = genes = (source ?? []).Where(gene => gene != null).Distinct()
                .OrderBy(gene => gene, Comparer<GeneDef>.Create(CompareGenes)).ToList();
        return genes;
    }

    private static int CompareGeneCategories(GeneCategoryDef left, GeneCategoryDef right)
    {
        if (left == right) return 0;
        if (left == null) return 1;
        if (right == null) return -1;
        int order = right.displayPriorityInXenotype.CompareTo(left.displayPriorityInXenotype);
        if (order == 0) order = StringComparer.CurrentCulture.Compare(left.label, right.label);
        return order != 0 ? order : StringComparer.Ordinal.Compare(left.defName, right.defName);
    }

    private static int CompareGenes(GeneDef left, GeneDef right)
    {
        int order = CompareGeneCategories(left.displayCategory, right.displayCategory);
        if (order == 0) order = left.displayOrderInCategory.CompareTo(right.displayOrderInCategory);
        if (order == 0) order = StringComparer.CurrentCulture.Compare(left.label, right.label);
        return order != 0 ? order : StringComparer.Ordinal.Compare(left.defName, right.defName);
    }

    private float CachedGeneLabelHeight(GeneDef gene, float width)
    {
        if (!geneLabelHeights.TryGetValue((gene, width), out float height))
            geneLabelHeights[(gene, width)] = height = Text.CalcHeight(gene.LabelCap, width);
        return height;
    }

    private void DrawCachedText(ref Vector2 cur, float width, string text)
    {
        text ??= string.Empty;
        var key = (text, width, Text.Font);
        if (!textHeights.TryGetValue(key, out float height))
        {
            if (textHeights.Count > 512) textHeights.Clear();
            textHeights[key] = height = Text.CalcHeight(text, width);
        }
        Widgets.Label(new Rect(cur.x, cur.y, width, height), text);
        cur.y += height - 6f;
    }

    private void ReportCachePerformance()
    {
        if (!Prefs.DevMode || previewBuilds == 0) return;
        double ms = previewBuildTicks * 1000.0 / Stopwatch.Frequency;
        Log.Message($"[RimWiki] Preview cache: builds={previewBuilds}, hits={previewHits}, " +
            $"cold/build total={ms:F3}ms, allocated={previewBuildBytes}B, entries={previewRows.Count}/24. " +
            "Hits reuse formatted rows; no StatWorker or SpecialDisplayStats calls. Measurements exclude drawing.");
        previewBuildTicks = previewBuildBytes = previewHits = previewBuilds = 0;
    }
}

