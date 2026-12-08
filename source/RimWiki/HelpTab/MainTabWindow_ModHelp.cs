using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimWiki;

public partial class MainTabWindow_RimWiki : MainTabWindow, IHelpDefView
{
    private sealed class StorageCategoryNode
    {
        public ThingCategoryDef Category;
        public bool IsOther;
        public string SyntheticKey;
        public string LabelKey;
        public string Key => SyntheticKey ?? (IsOther ? "RimWiki:Storage:Other" : Category.defName);
        public string Label => LabelKey != null ? LabelKey.Translate().ToString() :
            IsOther ? "RimWiki_StorageOther".Translate().ToString() : Category.LabelCap.ToString();
        public int Order;
        public bool Expanded;
        public readonly List<StorageCategoryNode> Children = [];
        public readonly List<HelpDef> Entries = [];
        public bool ShouldDraw;
        public int VisibleEntryCount;
    }

    private sealed class GeneCategoryNode(string key, string label)
    {
        public readonly string Key = key;
        public readonly string Label = label;
        public GeneCategoryDef Category;
        public bool Expanded;
        public HelpDef Page;
        public readonly List<GeneCategoryNode> Children = [];
        public readonly List<HelpDef> Entries = [];
        public bool ShouldDraw;
        public int VisibleEntryCount;
    }

    private sealed class ModCategory(string modName)
    {
        private readonly List<HelpCategoryDef> helpCategories = [];
        public readonly string ModName = modName;
        public bool Expanded;
        public bool ShouldDraw { get; private set; }
        public List<HelpCategoryDef> HelpCategories => helpCategories;

        public void AddCategory(HelpCategoryDef category)
        {
            helpCategories.Add(category);
            helpCategories.Sort((a, b) => string.Compare(a.label, b.label, System.StringComparison.CurrentCulture));
        }

        public void Filter(string filter)
        {
            bool matchesMod = string.IsNullOrEmpty(filter) || ModName.Contains(filter, System.StringComparison.OrdinalIgnoreCase) ||
                              PinyinSearch.Matches(ModName, filter) || CachedModFilterEntries.Any(entry => entry.Name == ModName &&
                                  (PinyinSearch.Matches(entry.PackageId, filter) || entry.PackageId.Contains(filter, System.StringComparison.OrdinalIgnoreCase)));
            foreach (HelpCategoryDef category in HelpCategories)
                category.Filter(filter, matchesMod);
            ShouldDraw = HelpCategories.Any(category => category.ShouldDraw);

        }
    }
    private const float WindowMargin = 6f; // 15 is way too much.
    private const float EntryHeight = 30f;
    private const float EntryIndent = 15f;
    public const float ParagraphMargin = 8f;
    public const float LineHeigthOffset = 6f; // CalcSize overestimates required height by roughly this much.

    public const float MinWidth = 960f;
    public const float MinHeight = 700f;
    public const float MinListWidth = 200f;

    private static List<ModCategory> CachedHelpCategories;
    private static List<ModFilterEntry> CachedModFilterEntries;
    private static StorageCategoryNode CachedStorageItems;
    private static GeneCategoryNode CachedGeneTree;
    private static readonly Dictionary<StatDef, float> StatProgressMaxima = new();
    private static readonly Dictionary<StatDef, bool> StatProgressMaximaResolved = new();
    private static float? FoodMoodMaximum;
    private static readonly Vector2 ArrowImageSize = new(10f, 10f);

    // 这些是百科进度条使用的玩家可读基准。未列出的属性继续使用当前游戏
    // Def 集合推导的最大值，避免为第三方模组属性凭空设定单位。
    private static readonly (string DefName, float Maximum)[] FixedStatProgressMaxima =
    {
        ("MarketValue", 2000f),
        ("Nutrition", 1f),
        ("MaxHitPoints", 400f),
        ("Mass", 100f),
        ("Flammability", 2f),
        ("AgeRate", 10f),
        ("WorkToMake", 1000f),
        ("WorkToBuild", 200f),
        ("MeleeWeapon_AverageDPS", 50f),
        ("RangedWeapon_AverageDPS", 50f),
        // Weapon penetration and sharp/blunt armor use 200% as the first full tube.
        ("MeleeWeapon_AverageArmorPenetration", 2f),
        ("ArmorRating_Sharp", 2f),
        ("ArmorRating_Blunt", 2f)
    };

    private static string _filterString = "";
    private float ContentHeight = 9999f;
    private Rect DisplayRect;
    private Vector2 DisplayScrollPos;
    private HelpDef SelectedHelpDef;
    private HelpDef PendingDefJump;
    private sealed record NavigationEntry(string HelpDefName, int ContentViewMode, string Filter,
        Vector2 SelectionScroll, Vector2 DetailScroll, List<string> HiddenMods, bool OnlyUnlocked,
        List<string> ExpandedTree, bool FavoriteExpanded, System.WeakReference<Thing> ThingReference)
    {
        public Thing Source => ThingReference?.TryGetTarget(out var source) == true ? source : null;
    }
    private readonly List<NavigationEntry> backHistory = [];
    private readonly List<NavigationEntry> forwardHistory = [];
    private System.WeakReference<Game> navigationGame;
    private bool IsCurrentNavigationGame => navigationGame?.TryGetTarget(out var game) == true && game == Current.Game;
    private bool restoringNavigation;
    private bool favoriteCategoryExpanded = true;
    private bool pendingBackNavigation;
    private bool pendingForwardNavigation;
    internal static HelpDef NavigationVisibleTarget { get; private set; }
    public void QueueJump(HelpDef target) => PendingDefJump = target;
    private HelpDef PreviewHelpDef;
    private ThingDef PreviewStuff;
    private bool PreviewStuffExplicit;
    private QualityCategory PreviewQuality = QualityCategory.Normal;
    private BuildableDef previewRequestDef;
    private ThingDef previewRequestStuff;
    private QualityCategory previewRequestQuality;
    private StatRequest previewRequest;
    private readonly HashSet<string> previewDiagnostics = [];
    private float SelectionHeight = 9999f;

    private Rect SelectionRect;

    private Vector2 SelectionScrollPos;
    private bool _filtered;
    private bool _jump;
    private string _lastFilterString = "";
    private float searchChangedAt;
    private int selectionRowIndex;

    private bool modFilterExpanded;
    private string modFilterSearch = "";
    private Vector2 modFilterScroll;
    private Rect modFilterButtonRect;

    public MainTabWindow_RimWiki()
    {
        layer = WindowLayer.GameUI;
        soundAppear = null;
        soundClose = null;
        doCloseButton = false;
        doCloseX = true;
        closeOnCancel = true;
        forcePause = true;
    }

    private MainButton_RimWikiDef TabDef => def as MainButton_RimWikiDef;

    public override MainTabWindowAnchor Anchor => MainTabWindowAnchor.Right;

    public override Vector2 RequestedTabSize
    {
        get
        {
            float requestedWidth = TabDef?.windowSize.x ?? MinWidth;
            float requestedHeight = TabDef?.windowSize.y ?? MinHeight;
            float availableWidth = Mathf.Max(1f, UI.screenWidth - 40f);
            float availableHeight = Mathf.Max(1f, UI.screenHeight - 80f);
            return new Vector2(
                Mathf.Clamp(requestedWidth, Mathf.Min(360f, availableWidth), availableWidth),
                Mathf.Clamp(requestedHeight, Mathf.Min(320f, availableHeight), availableHeight));
        }
    }

    public void JumpTo(Def def)
    {
        JumpTo(def.GetHelpDef());
    }

    public void JumpTo(HelpDef def)
    {
        if (def == null) return;
        PushCurrentNavigation(def);
        ClearThingView();
        Find.MainTabsRoot.SetCurrentTab(this.def);
        ResetFilter();
        if (!def.ShouldDraw)
        {
            NavigationVisibleTarget = def;
            Filter(retainNavigation: true);
        }
        _jump = true;
        SetSelectedHelpDef(def, recordHistory: false);
        var cat = def.category;
        if (cat == null) return;
        cat.Expanded = true;
        ModCategory parent = CachedHelpCategories.FirstOrDefault(category => category.HelpCategories.Contains(cat));
        if (parent != null) parent.Expanded = true;
        if (def.keyDef is GeneDef gene) ExpandGenePath(CachedGeneTree, gene);
        ExpandStoragePath(CachedStorageItems, def);
        ExpandUnitPath(def);
        if (def.IsActionVerb || def.IsAbilityEntry) ExpandAbilityPath(def);
        selectionRowsDirty = true;
    }

    public bool Accept(HelpDef def)
    {
        return true;
    }

    private void PushCurrentNavigation(HelpDef target)
    {
        if (restoringNavigation || SelectedHelpDef == null || (SelectedHelpDef == target && !IsThingView)) return;
        AddBackNavigation(CaptureNavigationEntry());
        forwardHistory.Clear();
    }

    private void AddBackNavigation(NavigationEntry entry)
    {
        if (backHistory.Count > 0 && backHistory[^1].HelpDefName == entry.HelpDefName &&
            backHistory[^1].Source == entry.Source) return;
        backHistory.Add(entry);
        if (backHistory.Count > 20) backHistory.RemoveAt(0);
    }

    private static (int Index, HelpDef Target) FindHistoryDestination(List<NavigationEntry> history)
    {
        for (int index = history.Count - 1; index >= 0; index--)
        {
            HelpDef target = DefDatabase<HelpDef>.GetNamedSilentFail(history[index].HelpDefName);
            if (target != null) return (index, target);
        }
        return (-1, null);
    }

    private void NavigateHistory(List<NavigationEntry> from, List<NavigationEntry> to)
    {
        var (index, target) = FindHistoryDestination(from);
        if (target == null)
        {
            from.Clear();
            return;
        }

        NavigationEntry destination = from[index];
        from.RemoveRange(index, from.Count - index);
        if (SelectedHelpDef != null) to.Add(CaptureNavigationEntry());
        while (to.Count > 20) to.RemoveAt(0);
        restoringNavigation = true;
        try
        {
            RestoreNavigationEntry(destination, target);
        }
        finally { restoringNavigation = false; }
    }

    private NavigationEntry CaptureNavigationEntry()
    {
        Dictionary<string, bool> tree = CaptureTree();
        var source = IsThingView && thingView.Game == Current.Game ? new System.WeakReference<Thing>(thingView.Source) : null;
        return new NavigationEntry(SelectedHelpDef.defName, (int)ViewMode, _filterString, SelectionScrollPos, DisplayScrollPos,
            RimWikiMod.Settings.HiddenModPackageIds.ToList(), RimWikiMod.Settings.OnlyShowUnlockedResearchItems,
            tree.Where(pair => pair.Value).Select(pair => pair.Key).ToList(), favoriteCategoryExpanded, source);
    }

    private void RestoreNavigationEntry(NavigationEntry entry, HelpDef target)
    {
        RimWikiSettings settings = RimWikiMod.Settings;
        settings.ContentViewMode = entry.ContentViewMode;
        settings.HiddenModPackageIds = entry.HiddenMods?.ToList() ?? [];
        settings.OnlyShowUnlockedResearchItems = entry.OnlyUnlocked;
        _filterString = entry.Filter ?? "";
        _lastFilterString = _filterString;
        favoriteCategoryExpanded = entry.FavoriteExpanded;
        NavigationVisibleTarget = target;
        preFilterTree = null;
        lastProjectionSignature = null;
        Filter(retainNavigation: true);
        Dictionary<string, bool> tree = CaptureTree().Keys.ToDictionary(key => key,
            key => entry.ExpandedTree?.Contains(key, System.StringComparer.Ordinal) == true);
        RestoreTree(tree);
        SetSelectedHelpDef(target, recordHistory: false);
        SetThingViewIfAvailable(entry.Source, target);
        SelectionScrollPos = entry.SelectionScroll;
        DisplayScrollPos = entry.DetailScroll;
        selectionRowsDirty = true;
        settings.Write();
    }

    private bool IsPageFavorite(HelpDef help) => help != null && RimWikiMod.Settings.FavoriteHelpDefNames.Contains(help.defName);

    private void TogglePageFavorite(HelpDef help)
    {
        if (help == null) return;
        if (IsPageFavorite(help)) RimWikiMod.Settings.FavoriteHelpDefNames.RemoveAll(name => name == help.defName);
        else RimWikiMod.Settings.FavoriteHelpDefNames.Add(help.defName);
        RimWikiMod.Settings.Write();
        selectionRowsDirty = true;
    }

    public IHelpDefView SecondaryView(HelpDef def)
    {
        return null;
    }

    public override void PreOpen()
    {
        base.PreOpen();
        if (!IsCurrentNavigationGame)
        {
            backHistory.Clear();
            forwardHistory.Clear();
            navigationGame = Current.Game is { } game ? new System.WeakReference<Game>(game) : null;
        }
        favoriteCategoryExpanded = RimWikiMod.Settings.FavoriteCategoryExpanded;
        var settings = RimWikiMod.Settings;
        settings.SelectedHelpDefName = HelpBuilder.MigrateSavedRecipePageName(settings.SelectedHelpDefName);
        settings.PreviewSelectionDefName = HelpBuilder.MigrateSavedRecipePageName(settings.PreviewSelectionDefName);
        settings.FavoriteHelpDefNames = settings.FavoriteHelpDefNames
            .Select(HelpBuilder.MigrateSavedRecipePageName)
            .Where(name => name != null && DefDatabase<HelpDef>.GetNamedSilentFail(name) != null)
            .Distinct(System.StringComparer.Ordinal)
            .ToList();

        // Set whether the window forces a pause
        // Not entirely sure why force pause warrants an xml setting? - Fluffy.
        if (TabDef != null)
        {
            forcePause = TabDef.pauseGame;
        }

        // Build the help system
        if (CachedHelpCategories == null) Recache();
        WikiCombatExtended.Active?.RefreshAmmoSetting();
        combatExtendedAmmoTargets.Clear();
        MigrateResearchTreeState();
        RefreshCacheContext(force: true);

        _filterString = RimWikiMod.Settings.SearchText ?? "";
        _lastFilterString = _filterString;
        SelectionScrollPos = RimWikiMod.Settings.SelectionScrollPosition;
        DisplayScrollPos = RimWikiMod.Settings.DetailScrollPosition;
        SelectedHelpDef = DefDatabase<HelpDef>.AllDefsListForReading.FirstOrDefault(help =>
            help.defName == RimWikiMod.Settings.SelectedHelpDefName);
        foreach (HelpCategoryDef category in CachedHelpCategories.SelectMany(mod => mod.HelpCategories))
        {
            category.Expanded = RimWikiMod.Settings.ExpandedCategoryDefNames.Contains(category.defName);
        }
        foreach (ModCategory mod in CachedHelpCategories)
            mod.Expanded = RimWikiMod.Settings.ExpandedTopLevelCategoryNames.Contains(TopLevelKey(mod));
        abilityRootExpanded = !RimWikiMod.Settings.ExpandedCategoryDefNames.Contains("ability-root:collapsed");
        foreach (AbilityBranchNode branch in AbilityBranches)
            branch.Expanded = !RimWikiMod.Settings.ExpandedCategoryDefNames.Contains(branch.Key + ":collapsed");
        RestoreStorageState(CachedStorageItems);
        RestoreGeneTreeState(CachedGeneTree);
        foreach (UnitModGroup group in UnitModGroups)
            group.Expanded = RimWikiMod.Settings.ExpandedCategoryDefNames.Contains(group.Key);
        modFilterExpanded = RimWikiMod.Settings.ModDropdownOpen;
        modFilterSearch = RimWikiMod.Settings.ModDropdownSearch ?? "";
        modFilterScroll = RimWikiMod.Settings.ModDropdownScroll;
        PreviewHelpDef = null;
        var savedTree = CaptureTree();
        if (RimWikiMod.Settings.HasSearchTreeSnapshot)
        {
            var expanded = RimWikiMod.Settings.SearchTreeSnapshot.ToHashSet();
            preFilterTree = savedTree.Keys.ToDictionary(key => key, key => expanded.Contains(key));
        }
        else preFilterTree = null;
        Filter();
        if (SelectedHelpDef != null && !SelectedHelpDef.ShouldDraw)
        {
            NavigationVisibleTarget = SelectedHelpDef;
            Filter(retainNavigation: true);
        }
        RestoreTree(savedTree);
        RestoreFilteredPosition(CurrentFilterPosition());
        RefreshThingView(true);
    }

    public override void PostClose()
    {
        CancelProgressDrag();
        SaveWindowState();
        ReportCachePerformance();
        billTargetsCache.Clear();
        previewRows.Clear();
        previewRequestDef = null;
        previewRequest = default;
        cacheMap = null;
        base.PostClose();
    }

    private void SaveWindowState()
    {
        RimWikiSettings settings = RimWikiMod.Settings;
        settings.SearchText = _filterString;
        settings.SelectedHelpDefName = SelectedHelpDef?.defName;
        settings.FavoriteCategoryExpanded = favoriteCategoryExpanded;
        settings.SelectionScrollPosition = SelectionScrollPos;
        settings.DetailScrollPosition = DisplayScrollPos;
        settings.ExpandedCategoryDefNames = CachedHelpCategories.SelectMany(mod => mod.HelpCategories)
            .Where(category => category.Expanded)
            .Select(category => category.defName)
            .Distinct()
            .ToList();
        SaveGeneTreeState(CachedGeneTree, settings.ExpandedCategoryDefNames);
        settings.ExpandedCategoryDefNames.AddRange(UnitModGroups
            .Where(group => group.Expanded).Select(group => group.Key));
        settings.ExpandedTopLevelCategoryNames = CachedHelpCategories.Where(mod => mod.Expanded).Select(TopLevelKey).ToList();
        settings.ExpandedCategoryDefNames.RemoveAll(key => key == "ability-root:collapsed" ||
            AbilityBranches.Any(branch => key == branch.Key + ":collapsed"));
        if (!abilityRootExpanded) settings.ExpandedCategoryDefNames.Add("ability-root:collapsed");
        foreach (AbilityBranchNode branch in AbilityBranches)
            if (!branch.Expanded) settings.ExpandedCategoryDefNames.Add(branch.Key + ":collapsed");
        settings.ExpandedStorageDefNames.Clear();
        SaveStorageState(CachedStorageItems, settings.ExpandedStorageDefNames);
        settings.ModDropdownOpen = modFilterExpanded;
        settings.ModDropdownSearch = modFilterSearch;
        settings.ModDropdownScroll = modFilterScroll;
        SaveViewState();
        settings.HasSearchTreeSnapshot = preFilterTree != null;
        settings.SearchTreeSnapshot = preFilterTree?.Where(pair => pair.Value).Select(pair => pair.Key).ToList() ?? [];
        if (SelectedHelpDef != null && !IsThingView)
        {
            settings.PreviewSelectionDefName = SelectedHelpDef.defName;
            settings.PreviewStuffDefName = PreviewStuff?.defName;
            settings.PreviewQualityName = PreviewQuality.ToString();
            settings.PreviewStuffExplicit = PreviewStuffExplicit;
        }

        settings.Write();
    }

    public static void Recache(bool rebuildRelationIndexes = true)
    {
        cacheGeneration++;
        WikiCombatExtended.InvalidateAmmoRelations();
        Def_Extensions.ClearCaches();
        ResearchProjectDef_Extensions.ClearCache();
        if (rebuildRelationIndexes || !WikiDefRelationIndex.IsBuilt)
            WikiDefRelationIndex.Rebuild();
        WikiDefRelationIndex.ReportPerformance();
        StatProgressMaxima.Clear();
        StatProgressMaximaResolved.Clear();
        FoodMoodMaximum = null;
        CachedHelpCategories = [];
        foreach (HelpCategoryDef category in DefDatabase<HelpCategoryDef>.AllDefsListForReading)
        {
            ModCategory parent = CachedHelpCategories.FirstOrDefault(mod => mod.ModName == category.ModName);
            if (parent == null)
            {
                parent = new ModCategory(category.ModName);
                CachedHelpCategories.Add(parent);
            }
            parent.AddCategory(category);
        }
        Dictionary<string, int> loadOrder = ModsConfig.ActiveModsInLoadOrder
            .Select((mod, index) => (mod.PackageId, index))
            .ToDictionary(item => item.PackageId, item => item.index);
        CachedModFilterEntries = DefDatabase<HelpDef>.AllDefsListForReading
            .Where(help => help.keyDef != null)
            .GroupBy(help => help.SourcePackageId)
            .Select(group => new ModFilterEntry(
                group.Key,
                group.First().keyDef.modContentPack?.Name ?? "RimWiki_Core".Translate().ToString(),
                group.Count(),
                loadOrder.TryGetValue(group.Key, out int index) ? index : int.MaxValue))
            .OrderBy(entry => entry.LoadOrder)
            .ThenBy(entry => entry.Name, System.StringComparer.OrdinalIgnoreCase)
            .ToList();
        WikiWeaponClassification.Rebuild();
        CachedStorageItems = BuildStorageItemTree();
        CachedGeneTree = BuildGeneTree();
        RebuildAbilityTree();
        RebuildUnitModGroups();
        RebuildRecipeIndex();
        foreach (HelpDef help in DefDatabase<HelpDef>.AllDefsListForReading)
        {
            help.InvalidateSearchIndex();
            help.PrepareSearchIndex();
        }
    }

    private static GeneCategoryNode BuildGeneTree()
    {
        GeneCategoryNode root = new("root", "")
        {
            Expanded = true,
            Children =
            {
                new GeneCategoryNode("race", "RimWiki_RaceGenes".Translate()),
                new GeneCategoryNode("normal", "RimWiki_NormalGenes".Translate()),
                new GeneCategoryNode("archite", "RimWiki_ArchiteGenes".Translate()),
                new GeneCategoryNode("collection", "RimWiki_GeneCollection".Translate())
                {
                    Page = DefDatabase<HelpDef>.GetNamed("RimWiki_GeneCollection_Help", false)
                }
            }
        };

        Dictionary<string, HelpDef> genes = DefDatabase<HelpDef>.AllDefsListForReading
            .Where(help => help.keyDef is GeneDef)
            .ToDictionary(help => ((GeneDef)help.keyDef).defName);
        GeneCategoryNode race = root.Children[0];
        GeneCategoryNode normal = root.Children[1];
        GeneCategoryNode archite = root.Children[2];

        foreach (HelpDef xenotype in DefDatabase<HelpDef>.AllDefsListForReading.Where(help => help.keyDef is XenotypeDef))
            race.Entries.Add(xenotype);

        foreach (GeneDef gene in DefDatabase<GeneDef>.AllDefsListForReading)
        {
            if (!genes.TryGetValue(gene.defName, out HelpDef help)) continue;
            if (IsArchiteGene(gene))
            {
                archite.Entries.Add(help);
                continue;
            }
            GeneCategoryNode parent = normal;
            string categoryName = gene.displayCategory?.LabelCap ?? "RimWiki_UncategorizedGenes".Translate();
            string key = $"{parent.Key}:{gene.displayCategory?.defName ?? "Uncategorized"}";
            GeneCategoryNode category = parent.Children.FirstOrDefault(node => node.Key == key);
            if (category == null)
            {
                category = new GeneCategoryNode(key, categoryName) { Category = gene.displayCategory };
                parent.Children.Add(category);
            }
            category.Entries.Add(help);
        }

        SortGeneTree(root);
        RefreshGeneTree(root);
        return root;
    }

    private static void SortGeneTree(GeneCategoryNode node)
    {
        if (node.Key == "normal")
            node.Children.Sort((left, right) => CompareGeneCategories(left.Category, right.Category));
        node.Entries.Sort((left, right) => left.keyDef is GeneDef a && right.keyDef is GeneDef b
            ? CompareGenes(a, b) : left.CompareTo(right));
        foreach (GeneCategoryNode child in node.Children) SortGeneTree(child);
    }

    private static void RefreshGeneTree(GeneCategoryNode node)
    {
        node.VisibleEntryCount = node.Entries.Count(help => help.ShouldDraw);
        foreach (GeneCategoryNode child in node.Children)
        {
            RefreshGeneTree(child);
            node.VisibleEntryCount += child.VisibleEntryCount;
        }
        node.ShouldDraw = node.Page?.ShouldDraw == true || node.VisibleEntryCount > 0;
    }

    private static void RestoreGeneTreeState(GeneCategoryNode node)
    {
        if (node == null) return;
        if (node.Key != "root")
            node.Expanded = RimWikiMod.Settings.ExpandedCategoryDefNames.Contains($"GeneTree:{node.Key}");
        foreach (GeneCategoryNode child in node.Children) RestoreGeneTreeState(child);
    }

    private static bool ExpandGenePath(GeneCategoryNode node, GeneDef gene)
    {
        if (node.Entries.Any(help => help.keyDef == gene))
        {
            node.Expanded = true;
            return true;
        }
        foreach (GeneCategoryNode child in node.Children)
        {
            if (!ExpandGenePath(child, gene)) continue;
            node.Expanded = true;
            return true;
        }
        return false;
    }

    private static void SaveGeneTreeState(GeneCategoryNode node, List<string> expanded)
    {
        if (node == null) return;
        if (node.Key != "root" && node.Expanded) expanded.Add($"GeneTree:{node.Key}");
        foreach (GeneCategoryNode child in node.Children) SaveGeneTreeState(child, expanded);
    }

    private static StorageCategoryNode BuildStorageItemTree()
    {
        StorageCategoryNode root = new() { Category = ThingCategoryDefOf.Root, Order = -1, Expanded = true };
        ModCategory itemsMod = CachedHelpCategories.FirstOrDefault(mod =>
            string.Equals(mod.ModName, ResourceBank.String.AutoHelpCategoryItems, System.StringComparison.Ordinal));
        if (itemsMod == null) return root;

        Dictionary<ThingCategoryDef, int> categoryOrders = new();
        List<TreeNode_ThingCategory> allNodes = ThingCategoryNodeDatabase.allThingCategoryNodes;
        if (allNodes != null)
        {
            for (int i = 0; i < allNodes.Count; i++)
            {
                ThingCategoryDef category = allNodes[i]?.catDef;
                if (category != null && !categoryOrders.ContainsKey(category)) categoryOrders[category] = i;
            }
        }

        Dictionary<ThingCategoryDef, StorageCategoryNode> nodes = new();
        StorageCategoryNode other = new() { IsOther = true, Order = int.MaxValue };
        StorageCategoryNode turrets = new() { SyntheticKey = "RimWiki:Storage:Turrets", LabelKey = "RimWiki_StorageTurrets", Order = 1 };
        StorageCategoryNode guns = new() { SyntheticKey = "RimWiki:Storage:TurretGuns", LabelKey = "RimWiki_StorageTurretGuns", Order = 0 };
        ThingFilter storageFilter = StorageSettings.EverStorableFixedSettings().filter;
        var itemEntries = itemsMod.HelpCategories.SelectMany(category => category.HelpDefs);
        var turretEntries = DefDatabase<HelpDef>.AllDefsListForReading.Where(help =>
            help.keyDef is ThingDef def && WikiWeaponClassification.IsTurret(def));
        foreach (HelpDef help in itemEntries.Concat(turretEntries).Distinct())
        {
            if (help.keyDef is not ThingDef thing) continue;
            if (WikiWeaponClassification.TurretBuildings.Contains(thing))
            {
                (thing.building?.turretGunDef != null ? turrets : other).Entries.Add(help);
                continue;
            }
            if (WikiWeaponClassification.TurretGuns.Contains(thing))
            {
                guns.Entries.Add(help);
                continue;
            }
            ThingCategoryDef storageCategory = FindStorageCategory(thing, storageFilter);
            if (storageCategory == null)
            {
                if (!other.Entries.Contains(help)) other.Entries.Add(help);
                continue;
            }

            List<ThingCategoryDef> path = [];
            for (ThingCategoryDef current = storageCategory;
                 current != null && current != ThingCategoryDefOf.Root;
                 current = current.parent)
            {
                path.Add(current);
            }
            path.Reverse();

            StorageCategoryNode parent = root;
            foreach (ThingCategoryDef pathCategory in path)
            {
                if (!nodes.TryGetValue(pathCategory, out StorageCategoryNode node))
                {
                    node = new StorageCategoryNode
                    {
                        Category = pathCategory,
                        Order = categoryOrders.TryGetValue(pathCategory, out int order) ? order : int.MaxValue
                    };
                    nodes[pathCategory] = node;
                    parent.Children.Add(node);
                }

                parent = node;
            }

            if (!parent.Entries.Contains(help)) parent.Entries.Add(help);
        }

        if (guns.Entries.Count > 0) other.Children.Add(guns);
        if (turrets.Entries.Count > 0) other.Children.Add(turrets);
        if (other.Entries.Count > 0 || other.Children.Count > 0) root.Children.Add(other);
        SortStorageNodes(root);
        RefreshStorageNode(root);
        return root;
    }

    private static ThingCategoryDef FindStorageCategory(ThingDef thing, ThingFilter storageFilter)
    {
        // Match the ordinary stockpile's fixed parent filter and Listing_TreeThingFilter.Visible.
        // A player's current checkboxes must not change encyclopedia classification.
        if (thing == null || !thing.PlayerAcquirable || thing.virtualDefParent != null ||
            !storageFilter.Allows(thing) || storageFilter.IsAlwaysDisallowedDueToSpecialFilters(thing)) return null;
        return FindInStorageTree(storageFilter.DisplayRootCategory, thing);
    }

    private static ThingCategoryDef FindInStorageTree(TreeNode_ThingCategory node, ThingDef thing)
    {
        if (node == null) return null;
        foreach (var child in node.ChildCategoryNodes)
        {
            var found = FindInStorageTree(child, thing);
            if (found != null) return found;
        }
        return node.catDef != ThingCategoryDefOf.Root && node.catDef.SortedChildThingDefs.Contains(thing) ? node.catDef : null;
    }

    private static void SortStorageNodes(StorageCategoryNode node)
    {
        node.Children.Sort((left, right) =>
        {
            if (left.IsOther != right.IsOther) return left.IsOther ? 1 : -1;
            int order = left.Order.CompareTo(right.Order);
            return order != 0 ? order : string.Compare(left.Category?.defName, right.Category?.defName, System.StringComparison.Ordinal);
        });
        node.Entries.Sort();
        foreach (StorageCategoryNode child in node.Children) SortStorageNodes(child);
    }

    private static void RefreshStorageNode(StorageCategoryNode node)
    {
        node.VisibleEntryCount = node.Entries.Count(help => help.ShouldDraw);
        foreach (StorageCategoryNode child in node.Children)
        {
            RefreshStorageNode(child);
            node.VisibleEntryCount += child.VisibleEntryCount;
        }

        node.ShouldDraw = node.VisibleEntryCount > 0;
    }

    private static void SetStorageNodesExpanded(StorageCategoryNode node, bool expanded)
    {
        node.Expanded = expanded;
        foreach (StorageCategoryNode child in node.Children) SetStorageNodesExpanded(child, expanded);
    }

    private void FilterUpdate()
    {
        if (_filterString != _lastFilterString)
        {
            _lastFilterString = _filterString;
            searchChangedAt = Time.realtimeSinceStartup;
            _filtered = false;
        }
        else if (!_filtered && Time.realtimeSinceStartup - searchChangedAt >= 0.35f)
        {
            Filter();
        }
    }

    private void Filter(bool preserveTreeState = true, bool retainNavigation = false)
    {
        if (!retainNavigation) NavigationVisibleTarget = null;
        bool searching = !string.IsNullOrWhiteSpace(_filterString);
        bool filtering = searching || RimWikiMod.Settings.HiddenModPackageIds.Count > 0 ||
                         RimWikiMod.Settings.OnlyShowUnlockedResearchItems;
        if (filtering) preFilterTree ??= CaptureTree();
        bool restoreSearchTree = !filtering && preFilterTree != null;
        foreach (ModCategory category in CachedHelpCategories) category.Filter(_filterString);
        RefreshStorageNode(CachedStorageItems);
        RefreshGeneTree(CachedGeneTree);
        string signature = $"{_filterString}|{ViewMode}|{RimWikiMod.Settings.OnlyShowUnlockedResearchItems}|" +
            string.Join(",", RimWikiMod.Settings.HiddenModPackageIds.OrderBy(id => id, System.StringComparer.Ordinal)) + "|" +
            string.Join(",", DefDatabase<HelpDef>.AllDefsListForReading.Where(help => help.ShouldDraw).Select(help => help.defName));
        bool changed = signature != lastProjectionSignature;
        lastProjectionSignature = signature;
        if (restoreSearchTree)
        {
            RestoreTree(preFilterTree);
            preFilterTree = null;
        }
        else if (changed)
        {
            if (searching)
            {
                foreach (ModCategory mod in CachedHelpCategories.Where(mod => mod.ShouldDraw))
                {
                    mod.Expanded = true;
                    foreach (HelpCategoryDef category in mod.HelpCategories.Where(category => category.ShouldDraw)) category.Expanded = true;
                }
                ExpandMatchingStorage(CachedStorageItems);
                ExpandMatchingGenes(CachedGeneTree);
                SetVisibleUnitGroupsExpanded(true);
                if (AbilityVisibleCount > 0) abilityRootExpanded = true;
                foreach (AbilityBranchNode branch in AbilityBranches.Where(branch => branch.VisibleCount > 0)) branch.Expanded = true;
            }
            AutoExpandSmallFilteredTree();
        }
        RebuildGeneCaches();
        selectionRowsDirty = true;
        visibleModsCount = CachedModFilterEntries.Count(entry => RimWikiMod.Settings.IncludesMod(entry.PackageId));
        selectionRowsDirty = true;
        _filtered = true;
    }

    private static bool ExpandMatchingStorage(StorageCategoryNode node)
    {
        bool hasMatch = node.Entries.Any(help => help.ShouldDraw);
        foreach (StorageCategoryNode child in node.Children.Where(child => child.ShouldDraw))
            hasMatch |= ExpandMatchingStorage(child);
        if (hasMatch && (node.Children.Count > 0 || node.Entries.Count > 0)) node.Expanded = true;
        return hasMatch;
    }

    private static bool ExpandMatchingGenes(GeneCategoryNode node)
    {
        bool hasMatch = node.Entries.Any(help => help.ShouldDraw) || node.Page?.ShouldDraw == true;
        foreach (GeneCategoryNode child in node.Children.Where(child => child.ShouldDraw))
            hasMatch |= ExpandMatchingGenes(child);
        if (hasMatch && (node.Children.Count > 0 || node.Entries.Count > 0)) node.Expanded = true;
        return hasMatch;
    }

    private void ResetFilter()
    {
        _filterString = "";
        _lastFilterString = "";
        Filter();
    }

    public override void DoWindowContents(Rect inRect)
    {
        Text.Font = GameFont.Small;
        progressDragInputType = Event.current.type;
        if (draggingProgressRow != null && Event.current.type is
            EventType.MouseDown or EventType.MouseUp or EventType.MouseDrag or EventType.KeyDown)
            Event.current.Use();
        RefreshCacheContext();

        GUI.BeginGroup(inRect);

        if (!modFilterExpanded || Event.current.type is EventType.Repaint or EventType.Layout)
            DrawTopToolbar(new Rect(0f, 0f, inRect.width, 54f));
        const float toolbarHeight = 54f;
        float selectionWidth;
        if (TabDef != null)
        {
            selectionWidth = TabDef.listWidth >= MinListWidth ? TabDef.listWidth : MinListWidth;
        }
        else
        {
            selectionWidth = MinListWidth;
        }

        SelectionRect = new Rect(0f, toolbarHeight, selectionWidth, inRect.height - toolbarHeight);
        DisplayRect = new Rect(
            SelectionRect.width + WindowMargin, toolbarHeight,
            inRect.width - SelectionRect.width - WindowMargin, inRect.height - toolbarHeight
        );

        bool processUnderlyingInput = !modFilterExpanded ||
                                     Event.current.type is EventType.Repaint or EventType.Layout;
        if (processUnderlyingInput)
        {
            DrawSelectionArea(SelectionRect);
            DrawDisplayArea(DisplayRect);
            if (pendingBackNavigation || pendingForwardNavigation)
            {
                bool back = pendingBackNavigation;
                pendingBackNavigation = pendingForwardNavigation = false;
                NavigateHistory(back ? backHistory : forwardHistory, back ? forwardHistory : backHistory);
            }
        }
        if (modFilterExpanded)
        {
            DrawModFilterDropdown(inRect);
        }

        GUI.EndGroup();
    }

    private void DrawDisplayArea(Rect rect)
    {
        Widgets.DrawMenuSection(rect);

        if (SelectedHelpDef == null)
        {
            return;
        }

        RefreshThingView();
        EnsurePreviewSelection();

        Rect iconRect = new(rect.xMin + 12f, rect.yMin + 12f, 52f, 52f);
        const float actionWidth = 128f;
        const float actionRightMargin = WindowMargin + 96f;
        Rect titleRect = new(rect.xMin + 76f, rect.yMin + 8f,
            rect.width - 76f - actionWidth - actionRightMargin, 34f);
        Rect sourceRect = new(titleRect.xMin, titleRect.yMax, titleRect.width, 24f);
        float actionX = rect.xMax - actionWidth - actionRightMargin;
        bool drawIcon = SelectedHelpDef.category?.keyDef != "Humanoids_HelpCategoryDef";
        Def iconDef = drawIcon ? IconDefFor(SelectedHelpDef.keyDef) : null;
        if (iconDef is XenotypeDef xenotypeIcon && HasXenotypeIcon(xenotypeIcon))
        {
            DrawXenotypeIcon(iconRect, xenotypeIcon);
        }
        else if (iconDef is GeneDef geneIcon)
        {
            DrawGeneIcon(iconRect, geneIcon);
        }
        else if (SelectedHelpDef.IsActionVerb && WikiActionVerbs.Icon(SelectedHelpDef) is { } actionIcon)
        {
            GUI.DrawTexture(iconRect, actionIcon, ScaleMode.ScaleToFit);
        }
        else if (iconDef is AbilityDef abilityIcon && HasAbilityIcon(abilityIcon))
        {
            DrawAbilityIcon(iconRect, abilityIcon);
        }
        else if (WikiVpeCompatibility.Icon(iconDef) is { } psycastIcon)
        {
            GUI.DrawTexture(iconRect, psycastIcon, ScaleMode.ScaleToFit);
        }
        else if (iconDef != null && iconDef.IconTexture() != null)
        {
            if (PreviewStuff == null || SelectedHelpDef.keyDef is not BuildableDef buildableIcon ||
                !TryDrawMaterialIcon(iconRect, buildableIcon))
            {
                iconDef.DrawColouredIcon(iconRect);
            }
        }

        if (SelectedHelpDef.keyDef is ResearchProjectDef research)
        {
            Rect researchRect = new(actionX, rect.yMin + 10f, actionWidth, 28f);

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;

            if (Current.ProgramState != ProgramState.Playing || Find.ResearchManager == null)
            {
                Widgets.DrawMenuSection(researchRect);
                Widgets.Label(researchRect, "RimWiki_StatusUnknown".Translate());
            }
            else if (research.IsFinished)
            {
                Widgets.DrawMenuSection(researchRect);
                Widgets.Label(researchRect, ResourceBank.String.Finished);
            }
            else if (research == Find.ResearchManager.currentProj)
            {
                Widgets.DrawMenuSection(researchRect);
                Widgets.Label(researchRect, ResourceBank.String.InProgress);
            }
            else if (!research.CanStartNow)
            {
                Widgets.DrawMenuSection(researchRect);
                Widgets.Label(researchRect, ResourceBank.String.Locked);
            }
            else if (Current.ProgramState == ProgramState.Playing && Find.ResearchManager != null &&
                     Widgets.ButtonText(researchRect, ResourceBank.String.Research, true, false))
            {
                SoundDef.Named("ResearchStart").PlayOneShotOnCamera();
                Find.ResearchManager.currentProj = research;
                TutorSystem.Notify_Event("StartResearchProject");
            }
        }

        if (!SelectedHelpDef.IsActionVerb && SelectedHelpDef.keyDef is BuildableDef buildable && Find.CurrentMap != null &&
            CachedBuildDesignator(buildable) is Designator_Build buildDesignator &&
            (SelectedHelpDef.ResearchInfo is not { HasResearchRequirement: true, IsUnlocked: false }))
        {
            Rect actionRect = new(actionX, rect.yMin + 44f, actionWidth, 28f);
            if (Widgets.ButtonText(actionRect, "RimWiki_Place".Translate()))
            {
                WikiResearchInfo.Invalidate();
                buildDesignator = BuildCopyCommandUtility.FindAllowedDesignator(buildable) as Designator_Build;
                if (buildDesignator == null || SelectedHelpDef.ResearchInfo is { HasResearchRequirement: true, IsUnlocked: false }) return;
                if (buildDesignator is Designator_Build buildingDesignator)
                {
                    if (PreviewStuffExplicit) buildingDesignator.SetStuffDef(PreviewStuff);
                    else buildingDesignator.ResetStuffToDefault();
                }
                Find.DesignatorManager.Select(buildDesignator);
                Close();
            }
        }
        Def infoCardDef = SelectedHelpDef.keyDef is PawnKindDef kindDef ? kindDef.race : SelectedHelpDef.keyDef;
        if (!SelectedHelpDef.IsActionVerb && infoCardDef != null && infoCardDef is not (ResearchProjectDef or BiomeDef))
        {
            Widgets.InfoCardButton(rect.xMax - WindowMargin - 30f, rect.yMin + WindowMargin, infoCardDef);
        }

        if (Prefs.DevMode && SelectedHelpDef.keyDef != null)
        {
            Rect copyRect = new(rect.xMax - WindowMargin - 60f, rect.yMin + WindowMargin, 24f, 24f);
            TooltipHandler.TipRegion(copyRect, "RimWiki_CopyDefInfo".Translate());
            if (Widgets.ButtonImage(copyRect, TexButton.Copy))
            {
                CopyDefInfo(SelectedHelpDef.keyDef);
            }
        }

        Rect favoriteRect = new(rect.xMax - WindowMargin - 90f, rect.yMin + WindowMargin, 24f, 24f);
        TooltipHandler.TipRegion(favoriteRect, "RimWiki_TogglePageFavorite".Translate(SelectedHelpDef.LabelCap));
        Widgets.DrawTextureFitted(favoriteRect, IsPageFavorite(SelectedHelpDef)
            ? ResourceBank.Icon.FavoriteOn
            : ResourceBank.Icon.FavoriteOff, 1f);
        if (Widgets.ButtonInvisible(favoriteRect)) TogglePageFavorite(SelectedHelpDef);

        Text.Font = GameFont.Medium;
        Text.Anchor = TextAnchor.MiddleLeft;
        Text.WordWrap = false;
        Widgets.Label(titleRect, SelectedHelpDef.LabelCap);
        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.UpperLeft;
        Text.WordWrap = true;

        string sourceName = SelectedHelpDef.keyDef?.modContentPack?.Name ?? "RimWiki_Core".Translate().ToString();
        string styledSourceName = $"<color=#70DED6>{sourceName}</color>";
        if (!SelectedHelpDef.IsGeneCollection)
            Widgets.Label(sourceRect, "RimWiki_SourceMod".Translate(styledSourceName));

        var outRect = rect.ContractedBy(WindowMargin);
        outRect.yMin += 82f;
        var viewRect = outRect;
        viewRect.width -= 16f;
        viewRect.height = ContentHeight;

        UpdateProgressDragScroll(outRect);
        GUI.BeginGroup(outRect);
        Widgets.BeginScrollView(outRect.AtZero(), ref DisplayScrollPos, viewRect.AtZero());

        var cur = Vector2.zero;

        DrawResearchBanner(ref cur, viewRect.width, SelectedHelpDef);
        DrawTechprintLinks(ref cur, viewRect.width, SelectedHelpDef);
        if (!SelectedHelpDef.IsActionVerb) DrawPreviewControls(ref cur, viewRect.width, SelectedHelpDef);
        if (SelectedHelpDef.keyDef is not (TraitDef or GeneDef))
            DrawCachedText(ref cur, viewRect.width, SelectedHelpDef.description);

        cur.y += ParagraphMargin;

        if (SelectedHelpDef.keyDef is TraitDef traitDef)
        {
            DrawTraitDetails(ref cur, viewRect.width, traitDef);
        }
        else if (SelectedHelpDef.keyDef is GeneDef selectedGene)
        {
            DrawGeneDetails(ref cur, viewRect.width, selectedGene);
        }
        else if (SelectedHelpDef.keyDef is XenotypeDef xenotype)
        {
            DrawGeneGroup(ref cur, viewRect.width, "RimWiki_Genes".Translate(), xenotype.genes,
                xenotype.inheritable ? GeneType.Endogene : GeneType.Xenogene);
        }
        else if (SelectedHelpDef.IsGeneCollection)
        {
            DrawGeneCollection(ref cur, viewRect.width);
        }
        else if (SelectedHelpDef.keyDef is AbilityDef ability)
        {
            DrawAbilityDetails(ref cur, viewRect.width, ability);
            DrawAbilitySources(ref cur, viewRect.width, ability);
        }
        else if (WikiVpeCompatibility.IsPsycast(SelectedHelpDef.keyDef))
        {
            Def psycast = SelectedHelpDef.keyDef;
            DrawDetailRows(ref cur, viewRect.width, VpeDetailsFor(psycast).Rows);
            cur.y += ParagraphMargin;
            DrawAbilitySources(ref cur, viewRect.width, psycast);
        }
        if (SelectedHelpDef.keyDef is ResearchProjectDef researchDetails)
            DrawResearchPrerequisites(ref cur, viewRect.width, researchDetails);

        if (!SelectedHelpDef.IsActionVerb && SelectedHelpDef.keyDef is BuildableDef previewDef)
        {
            DrawPreviewStats(ref cur, viewRect.width, previewDef);
        }
        else if (!SelectedHelpDef.IsActionVerb && SelectedHelpDef.keyDef is PawnKindDef pawnKind && pawnKind.race != null)
        {
            DrawPreviewStats(ref cur, viewRect.width, pawnKind.race);
        }
        if (!SelectedHelpDef.IsActionVerb && SelectedHelpDef.keyDef is ThingDef ammoContext &&
            WikiCombatExtended.Active is { } ce)
            DrawCombatExtendedAmmoLinks(ref cur, viewRect.width, ammoContext, ce);
        if (!SelectedHelpDef.IsActionVerb && (SelectedHelpDef.keyDef is ThingDef or PawnKindDef or GeneDef or XenotypeDef || SelectedHelpDef.IsGeneCollection))
            DrawGrantedAbilities(ref cur, viewRect.width, SelectedHelpDef);
        if (SelectedHelpDef.keyDef is ThingDef weaponDetails)
            DrawWeaponTraits(ref cur, viewRect.width, weaponDetails);
        if (SelectedHelpDef.IsActionVerb || SelectedHelpDef.keyDef is ThingDef)
            DrawActionVerbLinks(ref cur, viewRect.width, SelectedHelpDef);
        if (SelectedHelpDef.IsActionVerb)
            DrawActualActionCharges(ref cur, viewRect.width, SelectedHelpDef);
        if (SelectedHelpDef.IsActionVerb)
            DrawActionVerbDetails(ref cur, viewRect.width, SelectedHelpDef);
        foreach (var section in SelectedHelpDef.HelpDetailSections)
        {
            if (SelectedHelpDef.keyDef is TraitDef or GeneDef) continue;
            if (section.PreviewableStats &&
                (SelectedHelpDef.keyDef is BuildableDef or PawnKindDef))
            {
                continue;
            }

            section.Draw(ref cur, viewRect.width, this);
        }

        ContentHeight = cur.y;

        Widgets.EndScrollView();
        GUI.EndGroup();
        // 绘制结束后再切页，避免本帧把旧页面高度和滚动位置写入新页面。
        if (PendingDefJump != null)
        {
            HelpDef target = PendingDefJump;
            PendingDefJump = null;
            JumpTo(target);
        }
    }

    private static Def IconDefFor(Def def)
    {
        if (def is PawnKindDef pawnKind) return pawnKind.race;
        if (def is ResearchProjectDef research) return ResearchIconDefFor(research);
        return def;
    }

    private static Def ResearchIconDefFor(ResearchProjectDef research)
    {
        if (research == null) return null;
        if (researchIconDefs.TryGetValue(research, out Def cached)) return cached;

        // Preserve the native unlock order within each priority. The selected
        // Def is only the icon source; the page itself remains the research Def.
        Def icon = research.UnlockedDefs?.FirstOrDefault(def => def is ThingDef thing &&
            thing.category == ThingCategory.Item && !thing.IsCorpse && HasResearchIcon(thing));
        icon ??= research.UnlockedDefs?.FirstOrDefault(def => def is ThingDef thing &&
            thing.category is ThingCategory.Building or ThingCategory.Plant && !thing.IsCorpse && HasResearchIcon(thing));
        icon ??= research.UnlockedDefs?.FirstOrDefault(def => def is TerrainDef && HasResearchIcon(def));
        researchIconDefs[research] = icon;
        return icon;
    }

    private static bool HasResearchIcon(Def def) =>
        def.IconTexture() is { } texture && texture != BaseContent.BadTex;

    private static void CopyDefInfo(Def def)
    {
        string modName = def.modContentPack?.Name ?? "RimWiki_Core".Translate().ToString();
        GUIUtility.systemCopyBuffer = "RimWiki_CopyDefInfoFormat".Translate(def.LabelCap, def.defName, def.GetType().Name, modName);
        Messages.Message("RimWiki_DefInfoCopied".Translate(), MessageTypeDefOf.NeutralEvent, historical: false);
    }

    private static bool HasAbilityIcon(AbilityDef ability) =>
        ability.uiIcon != null && ability.uiIcon != BaseContent.BadTex;

    private static bool HasXenotypeIcon(XenotypeDef xenotype) =>
        xenotype?.Icon != null && xenotype.Icon != BaseContent.BadTex;

    private static void DrawXenotypeIcon(Rect rect, XenotypeDef xenotype)
    {
        GUI.DrawTexture(rect, xenotype.Icon, ScaleMode.ScaleToFit);
    }

    private static void DrawAbilityIcon(Rect rect, AbilityDef ability)
    {
        GUI.DrawTexture(rect, Command.BGTex, ScaleMode.StretchToFill);
        GUI.DrawTexture(rect.ContractedBy(6f), ability.uiIcon, ScaleMode.ScaleToFit);
    }

    private bool TryDrawMaterialIcon(Rect rect, BuildableDef def)
    {
        Texture2D icon;
        Color color;
        try
        {
            if (PreviewStuff?.stuffProps == null) return false;
            icon = def.GetUIIconForStuff(PreviewStuff);
            if (icon == null || icon == BaseContent.BadTex) return false;
            color = def.GetColorForStuff(PreviewStuff);
        }
        catch (System.Exception exception)
        {
            ReportPreviewStatFailure(def, null, "material icon", exception);
            return false;
        }

        Color previousColor = GUI.color;
        try
        {
            GUI.color = color;
            GUI.DrawTexture(rect, icon, ScaleMode.ScaleToFit);
        }
        finally
        {
            GUI.color = previousColor;
        }
        return true;
    }

    private static void DrawGeneIcon(Rect rect, GeneDef gene)
    {
        string backgroundPath = gene.biostatArc != 0
            ? "UI/Icons/Genes/GeneBackground_ArchiteGene"
            : "UI/Icons/Genes/GeneBackground_Xenogene";
        Texture2D background = ContentFinder<Texture2D>.Get(backgroundPath, false);
        if (background != null && background != BaseContent.BadTex)
            GUI.DrawTexture(rect, background, ScaleMode.ScaleToFit);
        Widgets.DefIcon(rect.ContractedBy(rect.width * 0.16f), gene, null, 0.9f, null,
            drawPlaceholder: false, gene.IconColor);
    }

    private void DrawGeneDetails(ref Vector2 cur, float width, GeneDef selectedGene)
    {
        // DescriptionFull 包含原生描述、代谢/复杂度和影响，始终放在分组表格前面。
        if (!geneDescriptions.TryGetValue(selectedGene, out string description))
            geneDescriptions[selectedGene] = description = selectedGene.DescriptionFull;
        DrawCachedText(ref cur, width, description);
        cur.y += ParagraphMargin * 2f;
        if (geneGroupsByDef.TryGetValue(selectedGene, out var group))
            DrawGeneGroup(ref cur, width, group.Label, group.Genes);
    }

    private static bool IsArchiteGene(GeneDef gene) =>
        gene.biostatArc > 0 || gene.displayCategory == GeneCategoryDefOf.Archite;

    private IEnumerable<GeneDef> IndexedGenes() => cachedIndexedGenes;

    private void DrawGeneCollection(ref Vector2 cur, float width)
    {
        foreach (var group in cachedGeneGroups)
            DrawGeneGroup(ref cur, width, group.Label, group.Genes);
    }

    private void DrawGeneGroup(ref Vector2 cur, float width, string label, IEnumerable<GeneDef> group,
        GeneType geneType = GeneType.Xenogene)
    {
        string groupKey = $"{SelectedHelpDef.defName}/{label}/{geneType}";
        List<GeneDef> genes = SortedGenes(groupKey, group);
        if (genes.Count == 0) return;

        GeneLayout layout = CachedGeneLayout(groupKey, genes, width);
        Widgets.Label(new Rect(0f, cur.y, width, 24f), $"{label} ({genes.Count})");
        foreach (GeneTile tile in layout.Tiles)
        {
            Rect geneRect = new(tile.Rect.x, cur.y + tile.Rect.y, tile.Rect.width, tile.Rect.height);
            if (geneRect.yMax < DisplayScrollPos.y || geneRect.yMin > DisplayScrollPos.y + DisplayRect.height) continue;
            if (tile.Gene == SelectedHelpDef.keyDef) Widgets.DrawHighlightSelected(geneRect);
            GeneUIUtility.DrawGeneDef(tile.Gene, geneRect, geneType, doBackground: false, clickable: false);
            Widgets.DrawHighlightIfMouseover(geneRect);
            if (Widgets.ButtonInvisible(geneRect)) PendingDefJump = tile.Gene.GetHelpDef();
        }
        cur.y += layout.Height + ParagraphMargin;
    }

    private void DrawTraitDetails(ref Vector2 cur, float width, TraitDef traitDef)
    {
        Pawn pawn = Find.CurrentMap?.mapPawns.FreeColonists.FirstOrDefault() ??
                    Find.CurrentMap?.mapPawns.AllPawnsSpawned.FirstOrDefault(candidate => candidate.RaceProps.Humanlike);
        TraitDegreeData degree = traitDef.degreeDatas.FirstOrDefault(data => data.degree == SelectedHelpDef.TraitDegree);
        if (degree == null) return;
        string example = pawn == null ? "" : "RimWiki_TraitExample".Translate(pawn.LabelShortCap).ToString();
        if (!example.NullOrEmpty())
        {
            DrawCachedText(ref cur, width, example);
            cur.y += ParagraphMargin;
        }

        if (cachedTraitHelp != SelectedHelpDef || cachedTraitPawn != pawn || Time.realtimeSinceStartup >= nextTraitRefresh)
        {
            cachedTraitHelp = SelectedHelpDef;
            cachedTraitPawn = pawn;
            nextTraitRefresh = Time.realtimeSinceStartup + 1f;
            cachedTraitText = pawn != null ? new Trait(traitDef, degree.degree) { pawn = pawn }.TipString(pawn) : degree.description;
        }
        string text = cachedTraitText;
        if (!text.NullOrEmpty())
        {
            DrawCachedText(ref cur, width, text);
            cur.y += ParagraphMargin;
        }
    }

    private void DrawSelectionArea(Rect rect)
    {
        selectionRowIndex = 0;
        Widgets.DrawMenuSection(rect);

        FilterUpdate();
        const float toolbarButtonSize = 20f;
        var filterRect = new Rect(rect.xMin + WindowMargin, rect.yMin + WindowMargin,
            rect.width - (3 * WindowMargin) - 62f, 30f);
        var clearRect = new Rect(filterRect.xMax + 3f, rect.yMin + WindowMargin + 5f,
            toolbarButtonSize, toolbarButtonSize);
        var collapseRect = new Rect(clearRect.xMax + 3f, clearRect.y, toolbarButtonSize, toolbarButtonSize);
        var expandRect = new Rect(collapseRect.xMax + 3f, collapseRect.y, toolbarButtonSize, toolbarButtonSize);
        _filterString = Widgets.TextField(filterRect, _filterString);
        if (_filterString != "" && Widgets.ButtonImage(clearRect, Widgets.CheckboxOffTex))
        {
            _filterString = "";
            Filter();
        }
        TooltipHandler.TipRegion(collapseRect, "RimWiki_CollapseAll".Translate());
        if (Widgets.ButtonImage(collapseRect, ResourceBank.Icon.CollapseAll)) SetAllExpanded(false);
        TooltipHandler.TipRegion(expandRect, "RimWiki_ExpandAll".Translate());
        if (Widgets.ButtonImage(expandRect, ResourceBank.Icon.ExpandAll)) SetAllExpanded(true);

        var outRect = rect;
        outRect.yMin += 40f;
        outRect.xMax -= 2f; // some spacing around the scrollbar

        var viewWidth = SelectionHeight > outRect.height ? outRect.width - 16f : outRect.width;
        var viewRect = new Rect(0f, 0f, viewWidth, SelectionHeight);

        GUI.BeginGroup(outRect);
        Widgets.BeginScrollView(outRect.AtZero(), ref SelectionScrollPos, viewRect);

        DrawVisibleSelection(viewRect, outRect.height);

        Widgets.EndScrollView();
        GUI.EndGroup();

    }

    private static bool DrawHistoryButton(Rect rect, List<NavigationEntry> history, bool mirrored)
    {
        var (_, target) = FindHistoryDestination(history);
        bool enabled = GUI.enabled && target != null;
        if (enabled) TooltipHandler.TipRegion(rect, target.LabelCap.ToString());

        Color previousColor = GUI.color;
        if (!enabled)
            GUI.color = previousColor * new Color(1f, 1f, 1f, .45f);
        else if (Mouse.IsOver(rect))
            GUI.color = previousColor * GenUI.MouseoverColor;

        Rect textureCoordinates = mirrored ? new Rect(1f, 0f, -1f, 1f) : new Rect(0f, 0f, 1f, 1f);
        GUI.DrawTextureWithTexCoords(rect, ResourceBank.Icon.NavigationArrow, textureCoordinates);
        GUI.color = previousColor;
        return enabled && Widgets.ButtonInvisible(rect);
    }

    private void DrawTopToolbar(Rect rect)
    {
        Widgets.DrawMenuSection(rect);
        Rect row = new(rect.xMin + WindowMargin, rect.yMin + 9f, rect.width - WindowMargin * 2f, 34f);
        Widgets.DrawBoxSolid(row, new Color(0.08f, 0.09f, 0.10f, 0.96f));
        Widgets.DrawBox(row);

        Rect back = new(row.x + 5f, row.y + 3f, 28f, 28f);
        Rect forward = new(back.xMax + 3f, back.y, 28f, 28f);
        if (DrawHistoryButton(back, backHistory, mirrored: false)) pendingBackNavigation = true;
        if (DrawHistoryButton(forward, forwardHistory, mirrored: true)) pendingForwardNavigation = true;
        row.xMin = forward.xMax + 4f;

        string filterLabel = "RimWiki_ModFilter".Translate();
        string unlockLabel = "RimWiki_OnlyUnlocked".Translate();
        float unlockWidth = Text.CalcSize(unlockLabel).x + 34f;
        float sourceWidth = Text.CalcSize(filterLabel).x;
        float viewWidth = Mathf.Max(115f, ViewOptions.Max(option => Text.CalcSize(option.Key.Translate()).x) + 24f);
        float modWidth = Mathf.Min(210f, Mathf.Max(140f, row.width - sourceWidth - viewWidth - unlockWidth - 54f));
        Rect modFilterLabelRect = new(row.xMin + 8f, row.yMin, sourceWidth, row.height);
        Text.Anchor = TextAnchor.MiddleLeft;
        Widgets.Label(modFilterLabelRect, filterLabel);
        modFilterButtonRect = new Rect(modFilterLabelRect.xMax + 6f, row.yMin + 3f, modWidth, 28f);
        int includedModCount = visibleModsCount;
        if (Widgets.ButtonText(modFilterButtonRect, "RimWiki_SelectedMods".Translate(includedModCount, CachedModFilterEntries.Count)))
        {
            modFilterExpanded = !modFilterExpanded;
        }

        Rect viewButton = new(modFilterButtonRect.xMax + 8f, row.yMin + 3f, viewWidth, 28f);
        DrawViewToolbar(viewButton);
        Rect unlockRect = new(viewButton.xMax + 10f, row.yMin + 3f, unlockWidth, 28f);
        bool onlyUnlocked = RimWikiMod.Settings.OnlyShowUnlockedResearchItems;
        Widgets.CheckboxLabeled(unlockRect, unlockLabel, ref onlyUnlocked, placeCheckboxNearText: true);
        if (onlyUnlocked != RimWikiMod.Settings.OnlyShowUnlockedResearchItems)
        {
            var previousPosition = CurrentFilterPosition();
            RimWikiMod.Settings.OnlyShowUnlockedResearchItems = onlyUnlocked;
            RimWikiMod.Settings.Write();
            Filter(preserveTreeState: true);
            RestoreFilteredPosition(previousPosition);
        }

        Text.Anchor = TextAnchor.MiddleRight;
        float titleWidth = row.xMax - unlockRect.xMax - 18f;
        if (titleWidth >= Text.CalcSize("RimWiki_Title".Translate()).x)
            Widgets.Label(new Rect(unlockRect.xMax + 10f, row.yMin, titleWidth, row.height), "RimWiki_Title".Translate());
        Text.Anchor = TextAnchor.UpperLeft;

    }

    private void DrawModFilterDropdown(Rect windowRect)
    {
        if (Event.current.type == EventType.MouseDown && modFilterButtonRect.Contains(Event.current.mousePosition))
        {
            modFilterExpanded = false;
            Event.current.Use();
            return;
        }
        const float panelWidth = 310f;
        float x = Mathf.Clamp(modFilterButtonRect.xMin, 0f, windowRect.width - panelWidth);
        float y = modFilterButtonRect.yMax + 4f;
        Rect panel = new(x, y, panelWidth, Mathf.Min(350f, windowRect.height - y));
        if (Event.current.type == EventType.MouseDown && !panel.Contains(Event.current.mousePosition) &&
            !modFilterButtonRect.Contains(Event.current.mousePosition))
        {
            modFilterExpanded = false;
            Event.current.Use();
            return;
        }

        Widgets.DrawWindowBackground(panel);
        Widgets.DrawBox(panel);

        Rect searchRect = new(panel.x + 8f, panel.y + 8f, panel.width - 16f, 28f);
        modFilterSearch = Widgets.TextField(searchRect, modFilterSearch);
        Rect buttonsRect = new(panel.x + 8f, searchRect.yMax + 6f, (panel.width - 20f) / 2f, 26f);
        if (Widgets.ButtonText(buttonsRect, "RimWiki_SelectAll".Translate()))
        {
            var previousPosition = CurrentFilterPosition();
            RimWikiMod.Settings.HiddenModPackageIds.Clear();
            RimWikiMod.Settings.Write();
            Filter(preserveTreeState: true);
            RestoreFilteredPosition(previousPosition);
        }

        Rect clearRect = new(buttonsRect.xMax + 4f, buttonsRect.y, buttonsRect.width, buttonsRect.height);
        if (Widgets.ButtonText(clearRect, "RimWiki_ClearAll".Translate()))
        {
            RimWikiMod.Settings.HiddenModPackageIds = CachedModFilterEntries
                .Select(entry => entry.PackageId)
                .ToList();
            RimWikiMod.Settings.Write();
            Filter();
            RestoreFilteredPosition(CurrentFilterPosition());
        }

        Rect outRect = new(panel.x + 8f, buttonsRect.yMax + 6f, panel.width - 16f, panel.height - 84f);
        List<ModFilterEntry> visibleEntries = VisibleModEntries();
        Rect viewRect = new(0f, 0f, outRect.width - 16f, visibleEntries.Count * 30f);
        Widgets.BeginScrollView(outRect, ref modFilterScroll, viewRect);

        float rowY = 0f;
        foreach (ModFilterEntry entry in visibleEntries)
        {
            Rect row = new(0f, rowY, viewRect.width, 30f);
            bool included = RimWikiMod.Settings.IncludesMod(entry.PackageId);
            Widgets.Checkbox(new Vector2(row.x + 2f, row.y + 6f), ref included, 18f);
            if (Widgets.ButtonInvisible(new Rect(row.x + 24f, row.y, row.width - 24f, row.height)))
            {
                included = !included;
            }

            DrawMarqueeLabel(new Rect(row.x + 26f, row.y, row.width - 28f, row.height),
                $"{entry.Name} ({entry.Count})");
            if (included != RimWikiMod.Settings.IncludesMod(entry.PackageId))
            {
                var previousPosition = CurrentFilterPosition();
                if (included)
                {
                    RimWikiMod.Settings.HiddenModPackageIds.Remove(entry.PackageId);
                }
                else if (!RimWikiMod.Settings.HiddenModPackageIds.Contains(entry.PackageId))
                {
                    RimWikiMod.Settings.HiddenModPackageIds.Add(entry.PackageId);
                }

                RimWikiMod.Settings.Write();
                Filter(preserveTreeState: true);
                RestoreFilteredPosition(previousPosition);
            }

            rowY += 30f;
        }

        Widgets.EndScrollView();
        if (panel.Contains(Event.current.mousePosition) && Event.current.type is not (EventType.Repaint or EventType.Layout or EventType.Used))
        {
            Event.current.Use();
        }
        if (panel.Contains(Event.current.mousePosition) &&
            Event.current.type is EventType.MouseDown or EventType.MouseUp or EventType.ScrollWheel)
            Event.current.Use();
    }

    private bool MatchesModFilterSearch(ModFilterEntry entry)
    {
        return string.IsNullOrEmpty(modFilterSearch) ||
               entry.Name.IndexOf(modFilterSearch, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               entry.PackageId.IndexOf(modFilterSearch, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               PinyinSearch.Matches(entry.Name, modFilterSearch);
    }

    private void RestoreFilteredPosition((string helpDefName, Vector2 selectionScroll, Vector2 detailScroll) state)
    {
        HelpDef restoredHelpDef = DefDatabase<HelpDef>.AllDefsListForReading
            .FirstOrDefault(help => help.defName == state.helpDefName && help.ShouldDraw);
        SelectedHelpDef = restoredHelpDef ?? CachedHelpCategories.Where(category => category.ShouldDraw)
                .SelectMany(category => category.HelpCategories)
                .SelectMany(category => category.HelpDefs)
                .FirstOrDefault(help => help.ShouldDraw);
        bool selectionChanged = restoredHelpDef == null;
        SelectionScrollPos = selectionChanged ? Vector2.zero : state.selectionScroll;
        DisplayScrollPos = selectionChanged ? Vector2.zero : state.detailScroll;
    }

    private (string helpDefName, Vector2 selectionScroll, Vector2 detailScroll) CurrentFilterPosition()
    {
        return (SelectedHelpDef?.defName, SelectionScrollPos, DisplayScrollPos);
    }

    private void EnsurePreviewSelection()
    {
        if (IsThingView)
        {
            ApplyThingPreview();
            return;
        }
        if (PreviewHelpDef == SelectedHelpDef)
        {
            return;
        }

        PreviewHelpDef = SelectedHelpDef;
        PreviewStuff = null;
        PreviewStuffExplicit = false;
        if (SelectedHelpDef.keyDef is BuildableDef buildable && buildable.MadeFromStuff)
        {
            string savedStuff = RimWikiMod.Settings.PreviewSelectionDefName == SelectedHelpDef.defName
                ? RimWikiMod.Settings.PreviewStuffDefName
                : null;
            ThingDef savedMaterial = savedStuff.NullOrEmpty() ? null :
                AllowedStuffs(buildable).FirstOrDefault(stuff => stuff.defName == savedStuff);
            PreviewStuffExplicit = savedMaterial != null && RimWikiMod.Settings.PreviewStuffExplicit;
            PreviewStuff = savedMaterial ?? DefaultPreviewStuff(buildable);
        }

        string savedQuality = RimWikiMod.Settings.PreviewSelectionDefName == SelectedHelpDef.defName
            ? RimWikiMod.Settings.PreviewQualityName
            : null;
        PreviewQuality = System.Enum.TryParse(savedQuality, out QualityCategory quality)
            ? quality
            : QualityCategory.Normal;
    }

    private ThingDef DefaultPreviewStuff(BuildableDef buildable)
    {
        try
        {
            return GenStuff.DefaultStuffFor(buildable) is { stuffProps: not null } stuff
                ? stuff : AllowedStuffs(buildable).FirstOrDefault();
        }
        catch (System.Exception exception)
        {
            ReportPreviewStatFailure(buildable, null, "default material", exception);
            return AllowedStuffs(buildable).FirstOrDefault();
        }
    }

    private void DrawPreviewControls(ref Vector2 cur, float width, HelpDef helpDef)
    {
        if (IsThingView)
        {
            DrawThingControls(ref cur, width);
            DrawProductionControl(ref cur, width, helpDef,
                helpDef.keyDef as BuildableDef ?? (helpDef.keyDef as PawnKindDef)?.race);
            return;
        }
        if (helpDef.keyDef is RecipeDef selectedRecipe && Find.CurrentMap != null)
        {
        if (helpDef.ResearchInfo is not { HasResearchRequirement: true, IsUnlocked: false })
            {
                List<BillTarget> recipeTargets = CachedBillTargets(selectedRecipe);
                if (recipeTargets.Count > 0)
                {
                    Rect recipeBillButton = new(0f, cur.y, Mathf.Min(width, 280f), 32f);
                    if (Widgets.ButtonText(recipeBillButton, "RimWiki_AddProductionBill".Translate()))
                    {
                    AddProductionBill(recipeTargets, helpDef);
                    }

                    cur.y += 38f;
                }
            }

            return;
        }

        BuildableDef buildable = helpDef.keyDef as BuildableDef ?? (helpDef.keyDef as PawnKindDef)?.race;
        if (buildable == null)
        {
            return;
        }

        List<ThingDef> stuffs = AllowedStuffs(buildable);
        float buttonWidth = Mathf.Min(240f, (width - 12f) / 2f);
        bool drewPreviewControls = false;
        if (stuffs.Count > 0)
        {
            drewPreviewControls = true;
            Rect materialButton = new(0f, cur.y, buttonWidth, 32f);
            string materialLabel = PreviewStuffExplicit
                ? PreviewStuff?.LabelCap ?? "-"
                : "RimWiki_DefaultMaterial".Translate();
            bool openStuffMenu = Widgets.ButtonText(materialButton, "RimWiki_Material".Translate(materialLabel));
            if (openStuffMenu)
            {
                List<FloatMenuOption> options =
                [
                    new FloatMenuOption("RimWiki_DefaultMaterial".Translate(), () =>
                    {
                        PreviewStuffExplicit = false;
                        PreviewStuff = DefaultPreviewStuff(buildable);
                        SavePreviewChoice(helpDef);
                        ContentHeight = 0f;
                    })
                ];
                options.AddRange(stuffs.Select(stuff => new FloatMenuOption(
                    stuff.LabelCap,
                    () =>
                    {
                        PreviewStuffExplicit = true;
                        PreviewStuff = stuff;
                        SavePreviewChoice(helpDef);
                        ContentHeight = 0f;
                    }, stuff)));
                Find.WindowStack.Add(new FloatMenu(options));
            }
        }

        if (buildable is ThingDef thingDef && thingDef.HasComp<CompQuality>())
        {
            drewPreviewControls = true;
            Rect qualityButton = new(buttonWidth + 8f, cur.y, buttonWidth, 32f);
            if (Widgets.ButtonText(qualityButton, "RimWiki_Quality".Translate(PreviewQuality.GetLabel())))
            {
                Find.WindowStack.Add(new FloatMenu(QualityUtility.AllQualityCategories.Select(quality =>
                    new FloatMenuOption(quality.GetLabel().CapitalizeFirst(), () =>
                    {
                        PreviewQuality = quality;
                        SavePreviewChoice(helpDef);
                        ContentHeight = 0f;
                    })).ToList()));
            }
        }

        if (drewPreviewControls)
            cur.y += 38f;

        DrawProductionControl(ref cur, width, helpDef, buildable);
    }

    private void DrawProductionControl(ref Vector2 cur, float width, HelpDef helpDef, BuildableDef buildable)
    {
        ThingDef billProduct = buildable as ThingDef;
        if (billProduct != null && Find.CurrentMap != null &&
            (helpDef.ResearchInfo is not { HasResearchRequirement: true, IsUnlocked: false }))
        {
                List<BillTarget> targets = CachedBillTargets(helpDef);
            if (targets.Count > 0)
            {
                Rect addBillButton = new(0f, cur.y, Mathf.Min(width, 260f), 32f);
                if (Widgets.ButtonText(addBillButton, "RimWiki_AddProductionBill".Translate()))
                {
                    AddProductionBill(targets, helpDef);
                }

                cur.y += 38f;
            }
        }
    }

    private static List<BillTarget> GetBillTargets(ThingDef product)
    {
        if (Find.CurrentMap == null)
        {
            return [];
        }

        List<BillTarget> targets = [];
        if (product == null || !recipesByProduct.TryGetValue(product, out var productRecipes)) return targets;
        List<RecipeDef> recipes = productRecipes
            .Where(recipe => recipe.AvailableNow &&
                             (recipe.GetResearchRequirements().OfType<ResearchProjectDef>().Count() == 0 ||
                              recipe.GetResearchRequirements().OfType<ResearchProjectDef>()
                                  .All(project => project.IsFinished)))
            .ToList();

        foreach (IBillGiver billGiver in BillUtility.MapBillGivers(Find.CurrentMap))
        {
            if (!billGiver.CurrentlyUsableForBills() || billGiver.BillStack == null ||
                billGiver.BillStack.Count >= BillStack.MaxCount || billGiver is not Thing building)
            {
                continue;
            }

            foreach (RecipeDef recipe in recipes.Where(recipe => recipe.AllRecipeUsers.Contains(building.def)))
            {
                targets.Add(new BillTarget(recipe, billGiver, building.LabelShort));
            }
        }

        return targets;
    }

    private static List<BillTarget> GetBillTargets(RecipeDef recipe)
    {
        if (Find.CurrentMap == null || !recipe.AvailableNow ||
            recipe.GetResearchRequirements().OfType<ResearchProjectDef>().Any(project => !project.IsFinished))
        {
            return [];
        }

        List<BillTarget> targets = [];
        foreach (IBillGiver billGiver in BillUtility.MapBillGivers(Find.CurrentMap))
        {
            if (!billGiver.CurrentlyUsableForBills() || billGiver.BillStack == null ||
                billGiver.BillStack.Count >= BillStack.MaxCount || billGiver is not Thing building ||
                !recipe.AllRecipeUsers.Contains(building.def))
            {
                continue;
            }

            targets.Add(new BillTarget(recipe, billGiver, building.LabelShort));
        }

        return targets;
    }

    private void AddProductionBill(List<BillTarget> targets, HelpDef helpDef)
    {
        // Dynamic legality must be checked at execution, even when the button used cached availability.
        WikiResearchInfo.Invalidate();
        targets = helpDef.keyDef is RecipeDef recipe ? GetBillTargets(recipe) :
            GetBillTargets(helpDef.keyDef as ThingDef ?? (helpDef.keyDef as PawnKindDef)?.race);
        if (targets.NullOrEmpty()) return;
        BillTarget target = targets.Count == 1 ? targets[0] : targets.RandomElement();
        Bill bill = target.Recipe.MakeNewBill();
        if (PreviewStuffExplicit && PreviewStuff != null && bill is Bill_Production productionBill)
        {
            foreach (ThingDef stuff in AllowedStuffs(helpDef.keyDef as BuildableDef ?? (helpDef.keyDef as PawnKindDef)?.race))
                productionBill.ingredientFilter.SetAllow(stuff, stuff == PreviewStuff);
        }
        target.BillGiver.BillStack.AddBill(bill);
        Messages.Message("RimWiki_ProductionBillAdded".Translate(target.Recipe.LabelCap, target.BuildingLabel),
            MessageTypeDefOf.PositiveEvent, historical: false);
        if (target.BillGiver is Thing building)
        {
            Close();
            CameraJumper.TryJumpAndSelect(building);
        }
    }

    private void SavePreviewChoice(HelpDef helpDef)
    {
        RimWikiSettings settings = RimWikiMod.Settings;
        settings.PreviewSelectionDefName = helpDef.defName;
        settings.PreviewStuffDefName = PreviewStuff?.defName;
        settings.PreviewStuffExplicit = PreviewStuffExplicit;
        settings.PreviewQualityName = PreviewQuality.ToString();
        settings.Write();
    }

    private void DrawPreviewStats(ref Vector2 cur, float width, BuildableDef buildable)
    {
        StatRequest request = GetPreviewRequest(buildable);
        Widgets.Label(new Rect(0f, cur.y, width, 24f), "RimWiki_PreviewStats".Translate());
        cur.y += 26f;
        DrawUnifiedProgressRows(ref cur, width, GetPreviewRows(buildable, request));

        cur.y += 8f;
    }

    private List<PreviewStatRow> BuildPreviewRows(BuildableDef buildable, StatRequest request)
    {
        WikiCombatExtended ce = WikiCombatExtended.Active;
        Dictionary<StatDef, StatDrawEntry> entriesByStat = new();
        List<StatDef> statDefs = buildable.statBases?.Select(modifier => modifier?.stat).ToList() ?? [];
        // Race defaults can supply these even when a mod omits explicit statBases.
        // Keep independent rows available as a fallback if a range cannot be built.
        if (buildable is ThingDef { race: not null })
            statDefs.AddRange(new[] { StatDefOf.ComfyTemperatureMin, StatDefOf.ComfyTemperatureMax });
        if (buildable is ThingDef { IsApparel: true })
            statDefs.AddRange(new[] { StatDefOf.Insulation_Cold, StatDefOf.Insulation_Heat });
        if (PreviewStuff?.stuffProps?.statFactors is { } factors)
        {
            statDefs.AddRange(factors.Select(modifier => modifier?.stat));
        }

        if (PreviewStuff?.stuffProps?.statOffsets is { } offsets)
        {
            statDefs.AddRange(offsets.Select(modifier => modifier?.stat));
        }

        if (buildable is ThingDef thingDef && thingDef.equippedStatOffsets != null)
        {
            statDefs.AddRange(thingDef.equippedStatOffsets.Select(modifier => modifier?.stat));
        }

        statDefs.AddRange(new[]
        {
            StatDefOf.MarketValue,
            StatDefOf.WorkToMake,
            StatDefOf.WorkToBuild,
            StatDefOf.MaxHitPoints,
            StatDefOf.ArmorRating_Sharp,
            StatDefOf.ArmorRating_Blunt,
            StatDefOf.ArmorRating_Heat,
            StatDefOf.MeleeWeapon_AverageDPS
        });
        StatDef meleeArmorPenetration = DefDatabase<StatDef>.GetNamedSilentFail("MeleeWeapon_AverageArmorPenetration");
        if (meleeArmorPenetration != null) statDefs.Add(meleeArmorPenetration);

        // 某些原版属性并不总是出现在 statBases 中，但只要该对象支持它，
        // 就应和其他属性使用同一套进度条排版。
        foreach (string defName in FixedStatProgressMaxima.Select(item => item.DefName)
                     .Concat(new[] { "Beauty" })
                     .Distinct())
        {
            StatDef knownStat = DefDatabase<StatDef>.GetNamedSilentFail(defName);
            if (knownStat != null) statDefs.Add(knownStat);
        }

        foreach (StatDef stat in statDefs.Where(stat => stat != null).Distinct())
        {
            try
            {
                if (!stat.Worker.ShouldShowFor(request)) continue;
                entriesByStat[stat] = new StatDrawEntry(stat.category, stat, stat.Worker.GetValue(request), request);
            }
            catch (System.Exception exception)
            {
                ReportPreviewStatFailure(buildable, stat, "collect", exception);
            }
        }

        StatDrawEntry rangedPenetration = null;
        string penetrationLabel = "ArmorPenetration".Translate().CapitalizeFirst();
        int specialIndex = 0;
        try
        {
            foreach (StatDrawEntry entry in buildable.SpecialDisplayStats(request) ?? [])
            {
                specialIndex++;
                if (entry == null) continue;
                try
                {
                    if (!entry.ShouldDisplay()) continue;
                    if (entry.stat != null) entriesByStat[entry.stat] = entry;
                    else if (entry.LabelCap == penetrationLabel) rangedPenetration ??= entry;
                }
                catch (System.Exception exception)
                {
                    ReportPreviewStatFailure(buildable, entry.stat, $"special entry {specialIndex}", exception);
                }
            }
        }
        catch (System.Exception exception)
        {
            ReportPreviewStatFailure(buildable, null, "special stats", exception);
        }

        List<StatDrawEntry> entries = entriesByStat.Values
            .OrderBy(entry => entry.category?.displayOrder ?? int.MaxValue)
            .ThenBy(entry => entry.DisplayPriorityWithinCategory)
            .ToList();
        List<PreviewStatRow> rows = [];
        if (buildable is ThingDef { IsWeapon: true } weapon)
        {
            try
            {
                if (GetNiceBillDps(weapon, request) is float dps && float.IsFinite(dps))
                {
                    rows.Add(new PreviewStatRow(weapon.IsRangedWeapon ? "dps:ranged" : "dps:melee",
                        (weapon.IsRangedWeapon ? "RimWiki_AverageRangedDps" : "RimWiki_AverageMeleeDps").Translate(),
                        dps.ToString("F1"), ProgressRatio(dps, 50f), dps < 0f));
                }
            }
            catch (System.Exception exception)
            {
                ReportPreviewStatFailure(weapon, null, "DPS", exception);
            }

            try
            {
                if (ce == null || !AddCombatExtendedRangedRows(rows, weapon, request, ce))
                    AddRangedArmorPenetrationRow(rows, weapon, request, rangedPenetration);
            }
            catch (System.Exception exception)
            {
                ReportPreviewStatFailure(weapon, null, "armor penetration", exception);
            }
        }
        else if (ce != null && buildable is ThingDef { building.turretGunDef: { } turretGun })
        {
            try
            {
                AddCombatExtendedRangedRows(rows, turretGun, StatRequest.For(turretGun, null), ce);
            }
            catch (System.Exception exception)
            {
                ReportPreviewStatFailure(turretGun, null, "CE turret armor penetration", exception);
            }
        }
        foreach (StatDrawEntry entry in entries)
        {
            StatDef stat = entry.stat;
            if (buildable is ThingDef { race.IsFlesh: true } && SelectedHelpDef.keyDef is PawnKindDef &&
                stat.defName is "MeatAmount" or "LeatherAmount") continue;
            if (stat == StatDefOf.MeleeWeapon_AverageDPS && buildable is ThingDef { IsWeapon: true }) continue;
            try
            {
                if (!stat.Worker.ShouldShowFor(request)) continue;
                if (ce != null && buildable is ThingDef { IsWeapon: true } meleeWeapon &&
                    stat == meleeArmorPenetration && AddCombatExtendedMeleeRows(rows, meleeWeapon, request, entry, ce))
                    continue;
                float value = stat.Worker.GetValue(request);
                if (ShouldHideZeroStat(stat, value) || !float.IsFinite(value)) continue;
                bool ceApparelArmor = IsCombatExtendedApparelArmor(stat, buildable);
                string valueLabel = entry.ValueString;
                string tooltip = null;
                if (ceApparelArmor)
                    FormatCombatExtendedArmor(stat, value, ref valueLabel, out tooltip);
                rows.Add(new PreviewStatRow("stat:" + stat.defName, entry.LabelCap, valueLabel,
                    StatProgressFill(stat, value, buildable), value < 0f)
                {
                    WideValue = ceApparelArmor,
                    Tooltip = tooltip
                });
            }
            catch (System.Exception exception)
            {
                ReportPreviewStatFailure(buildable, stat, "row", exception);
            }
        }
        return rows;
    }

    private static void AddRangedArmorPenetrationRow(List<PreviewStatRow> rows, ThingDef weapon,
        StatRequest request, StatDrawEntry entry)
    {
        if (!weapon.IsRangedWeapon || weapon.Verbs.NullOrEmpty()) return;

        // ThingDef.SpecialDisplayStats creates this as a string-only StatDrawEntry.
        // Reuse the same projectile/beam calculation here so the Wiki keeps material,
        // quality and modded StatPart effects from the preview Thing.
        VerbProperties verb = weapon.Verbs.FirstOrDefault(item => item?.isPrimary == true);
        if (verb == null) return;

        float penetration;
        if (verb.defaultProjectile?.projectile is { } projectile &&
            projectile.damageDef is { harmsHealth: true, armorCategory: not null })
        {
            penetration = projectile.GetArmorPenetration(request.HasThing ? request.Thing : null);
        }
        else if (verb.defaultProjectile == null && verb.beamDamageDef != null)
        {
            penetration = verb.beamDamageDef.defaultArmorPenetration;
        }
        else return;

        if (float.IsNaN(penetration) || float.IsInfinity(penetration) ||
            Mathf.Approximately(penetration, 0f)) return;

        rows.Add(new PreviewStatRow("stat:RangedWeapon_ArmorPenetration", entry?.LabelCap ?? "ArmorPenetration".Translate(),
            entry?.ValueString ?? penetration.ToStringPercent(), ProgressRatio(penetration, 2f), penetration < 0f)
            { Tooltip = entry?.GetExplanationText(request) ?? "ArmorPenetrationExplanation".Translate() });

    }

    private StatRequest GetPreviewRequest(BuildableDef buildable)
    {
        if (previewRequestDef == buildable && previewRequestStuff == PreviewStuff &&
            previewRequestQuality == PreviewQuality) return previewRequest;

        previewRequestDef = buildable;
        previewRequestStuff = PreviewStuff;
        previewRequestQuality = PreviewQuality;
        previewRequest = StatRequest.For(buildable, PreviewStuff, PreviewQuality);
        // The abstract melee worker drops quality when calling the ThingDef/tool overloads.
        // Use an unspawned, unequipped example so vanilla and modded workers see CompQuality.
        // Never instantiate a pawn/building or retain references to a map object for this preview.
        if (buildable is ThingDef thingDef && (thingDef.IsWeapon || thingDef.IsApparel))
        {
            try
            {
                ThingDef stuff = thingDef.MadeFromStuff ? PreviewStuff ?? DefaultPreviewStuff(thingDef) : null;
                if (!thingDef.MadeFromStuff || stuff != null)
                {
                    Thing example = WikiPreviewScope.MakeThing(thingDef, stuff);
                    example.TryGetComp<CompQuality>()?.SetQuality(PreviewQuality, null);
                    previewRequest = StatRequest.For(example);
                }
            }
            catch (System.Exception exception)
            {
                string key = $"{thingDef.defName}/{PreviewStuff?.defName}/{PreviewQuality}/create";
                if (previewDiagnostics.Add(key))
                    Log.Warning($"[RimWiki] Preview fallback {key}, mod={thingDef.modContentPack?.PackageId}: {exception}");
            }
        }

        if (Prefs.DevMode && buildable is ThingDef { IsWeapon: true } weapon)
        {
            string key = $"{weapon.defName}/{PreviewStuff?.defName}/{PreviewQuality}";
            if (previewDiagnostics.Add(key))
            {
                try
                {
                    StatRequest abstractRequest = StatRequest.For(buildable, PreviewStuff, PreviewQuality);
                    Log.Message($"[RimWiki] Preview {key}, mod={weapon.modContentPack?.PackageId}, " +
                        $"worker={StatDefOf.MeleeWeapon_AverageDPS.Worker.GetType().FullName}, " +
                        $"hasThing={previewRequest.HasThing}, quality={previewRequest.QualityCategory}, " +
                        $"damageMultiplier={StatDefOf.MeleeWeapon_DamageMultiplier.Worker.GetValue(previewRequest)}, " +
                        $"abstractDps={GetNiceBillDps(weapon, abstractRequest)}, previewDps={GetNiceBillDps(weapon, previewRequest)}");
                }
                catch (System.Exception exception)
                {
                    ReportPreviewStatFailure(weapon, null, "diagnostic", exception);
                }
            }
        }
        return previewRequest;
    }

    private static float? GetNiceBillDps(ThingDef weapon, StatRequest request)
    {
        if (weapon.IsMeleeWeapon)
        {
            return StatDefOf.MeleeWeapon_AverageDPS.Worker.GetValue(request);
        }

        if (!weapon.IsRangedWeapon || weapon.Verbs.NullOrEmpty())
        {
            return 0f;
        }

        VerbProperties primaryVerb = weapon.Verbs.FirstOrDefault(verb => verb?.isPrimary == true);
        VerbProperties rangedVerb = weapon.Verbs.FirstOrDefault(verb => verb != null && !verb.IsMeleeAttack);
        if (primaryVerb?.defaultProjectile?.projectile == null || rangedVerb == null)
        {
            return 0f;
        }

        ProjectileProperties projectile = primaryVerb.defaultProjectile.projectile;
        float baseDamage = projectile.damageDef != null && projectile.damageDef.harmsHealth
            ? projectile.GetDamageAmount(null, null)
            : 0f;
        float damageMultiplier = StatDefOf.RangedWeapon_DamageMultiplier.Worker.GetValue(request);
        int burstCount = rangedVerb.burstShotCount;
        float cycleTime = rangedVerb.warmupTime *
                          StatDefOf.RangedWeapon_WarmupMultiplier.Worker.GetValue(request) +
                          StatDefOf.RangedWeapon_Cooldown.Worker.GetValue(request) +
                          GenTicks.TicksToSeconds((burstCount - 1) * rangedVerb.ticksBetweenBurstShots);
        if (cycleTime <= 0f)
        {
            return 0f;
        }

        float dps = baseDamage * damageMultiplier * burstCount / cycleTime;
        if (IsNiceBillIgnitingWeapon(weapon))
        {
            dps += 12f;
        }

        return dps > 0.1f ? dps : 0f;
    }

    private static bool IsNiceBillIgnitingWeapon(ThingDef weapon)
    {
        return weapon.Verbs.Any(verb => verb != null && (verb.flammabilityAttachFireChanceCurve != null || verb.beamChanceToAttachFire > 0f)) ||
               weapon.defName is "Weapon_GrenadeMolotov" or "Gun_IncendiaryLauncher" or "Gun_BeamGraser" or
                   "Gun_InfernoCannon" or "Gun_MiniFlameblaster";
    }

    private static bool ShouldHideZeroStat(StatDef stat, float value)
    {
        if (Mathf.Approximately(value, 0f))
        {
            return stat == StatDefOf.Insulation_Cold || stat == StatDefOf.Insulation_Heat ||
                   stat.defName.StartsWith("ArmorRating_");
        }

        return false;
    }

    private float StatProgressFill(StatDef stat, float value, BuildableDef buildable)
    {
        // WorkToMake/WorkToBuild 的 StatWorker 返回游戏内部工作 tick，
        // 而右侧 WorkAmount 文本按 60 tick = 1 显示单位格式化。满格标准
        // 采用玩家看到的 1000/200，因此填充计算必须先完成同样的换算。
        float progressValue = stat?.defName is "WorkToMake" or "WorkToBuild" ? value / 60f : value;
        float fixedMaximum = FixedStatMaximum(stat, buildable);
        if (fixedMaximum > 0f)
        {
            return ProgressRatio(progressValue, fixedMaximum);
        }

        if (!StatProgressMaximaResolved.TryGetValue(stat, out bool resolved) || !resolved)
        {
            float max = 0f;
            foreach (BuildableDef candidate in DefDatabase<BuildableDef>.AllDefsListForReading)
            {
                try
                {
                    // Insulation depends on material power, not same-name stuff modifiers.
                    bool insulation = stat == StatDefOf.Insulation_Cold || stat == StatDefOf.Insulation_Heat;
                    if (insulation && candidate is not ThingDef { IsApparel: true }) continue;
                    ThingDef stuff = insulation && candidate.MadeFromStuff ? GenStuff.DefaultStuffFor(candidate) : null;
                    StatRequest candidateRequest = StatRequest.For(candidate, stuff, QualityCategory.Normal);
                    if (!stat.Worker.ShouldShowFor(candidateRequest)) continue;
                    float candidateValue = stat.Worker.GetValue(candidateRequest);
                    if (float.IsFinite(candidateValue)) max = Mathf.Max(max, Mathf.Abs(candidateValue));
                }
                catch (System.Exception exception)
                {
                    ReportPreviewStatFailure(candidate, stat, "scale", exception);
                }
            }

            StatProgressMaxima[stat] = Mathf.Max(max, Mathf.Abs(progressValue), 0.0001f);
            StatProgressMaximaResolved[stat] = true;
        }

        return ProgressRatio(progressValue, StatProgressMaxima[stat]);
    }

    private void ReportPreviewStatFailure(BuildableDef def, StatDef stat, string phase, System.Exception exception)
    {
        if (!Prefs.DevMode) return;
        string key = $"{def.defName}/{PreviewStuff?.defName}/{PreviewQuality}/{stat?.defName}/{phase}";
        if (previewDiagnostics.Add(key))
            Log.Warning($"[RimWiki] Preview stat skipped {key}, mod={def.modContentPack?.PackageId}: {exception}");
    }

    private static float FixedStatMaximum(StatDef stat, BuildableDef buildable)
    {
        if (stat == null) return 0f;
        if (IsCombatExtendedApparelArmor(stat, buildable)) return WikiCombatExtended.PenetrationScale;
        if (stat.defName == "Beauty")
        {
            return buildable is TerrainDef ? 5f : buildable is ThingDef { building: not null } ? 400f : 10f;
        }

        foreach ((string defName, float maximum) in FixedStatProgressMaxima)
        {
            if (stat.defName == defName || (defName == "AgeRate" && stat.defName.Contains("AgeRate")))
                return maximum;
        }

        return 0f;
    }

    private static Color ProgressColor(float fill, bool negative)
    {
        if (negative) return new Color(0.86f, 0.24f, 0.22f);
        fill = Mathf.Clamp01(Mathf.Abs(fill));
        return fill < 0.20f ? new Color(0.42f, 0.45f, 0.48f)
            : fill < 0.40f ? new Color(0.82f, 0.84f, 0.86f)
            : fill < 0.60f ? new Color(0.32f, 0.72f, 0.48f)
            : fill < 0.80f ? new Color(0.68f, 0.42f, 0.86f)
            : new Color(0.94f, 0.58f, 0.20f);
    }

    private static void DrawSegmentedProgressBar(Rect bar, float fill, Color color, Color? previousColor = null)
    {
        const int segmentCount = 5;
        const float segmentGap = 2f;
        float segmentWidth = (bar.width - segmentGap * (segmentCount - 1)) / segmentCount;
        float normalized = Mathf.Clamp01(fill);
        for (int index = 0; index < segmentCount; index++)
        {
            Rect segment = new(bar.x + index * (segmentWidth + segmentGap), bar.y, segmentWidth, bar.height);
            Widgets.DrawBoxSolid(segment, previousColor ?? new Color(0.08f, 0.09f, 0.10f));
            float segmentFill = Mathf.Clamp01(normalized * segmentCount - index);
            if (segmentFill > 0f)
            {
                Widgets.DrawBoxSolid(new Rect(segment.x, segment.y, segment.width * segmentFill, segment.height), color);
            }

            GUI.color = new Color(0.28f, 0.30f, 0.32f);
            Widgets.DrawBox(segment);
            GUI.color = Color.white;
        }
    }

    private sealed record BillTarget(RecipeDef Recipe, IBillGiver BillGiver, string BuildingLabel);
    private sealed record ModFilterEntry(string PackageId, string Name, int Count, int LoadOrder);

    /// <summary>
    ///     Generic method for drawing the squares.
    /// </summary>
    /// <param name="cur">Current x,y vector</param>
    /// <param name="nestLevel">Level of nesting for indentation</param>
    /// <param name="view">Size of viewing area (assumed vertically scrollable)</param>
    /// <param name="label">Label to show</param>
    /// <param name="state">State of collapsing icon to show</param>
    /// <param name="selected">For leaf entries, is this entry selected?</param>
    /// <returns></returns>
    private bool DrawEntry(ref Vector2 cur, int nestLevel, Rect view, string label, State state,
        bool selected = false, bool marquee = false)
    {
        int rowIndex = selectionRowIndex++;
        cur.x = nestLevel * EntryIndent;
        var iconOffset = ArrowImageSize.x + (2 * WindowMargin);
        var width = view.width - cur.x - iconOffset - WindowMargin;
        var height = EntryHeight;

        Rect rowBackground = new(view.xMin, cur.y, view.width, height);
        GUI.color = rowIndex % 2 == 0
            ? new Color(0.12f, 0.13f, 0.14f, 0.58f)
            : new Color(0.20f, 0.21f, 0.22f, 0.34f);
        Widgets.DrawBoxSolid(rowBackground, GUI.color);
        GUI.color = new Color(0.42f, 0.43f, 0.44f, 0.30f);
        Widgets.DrawLineHorizontal(rowBackground.xMin, rowBackground.yMax - 1f, rowBackground.width);
        GUI.color = Color.white;

        if (state != State.Leaf)
        {
            var iconRect = new Rect(cur.x + WindowMargin, cur.y + (height / 2) - (ArrowImageSize.y / 2),
                ArrowImageSize.x, ArrowImageSize.y);
            GUI.DrawTexture(iconRect,
                state == State.Expanded
                    ? ResourceBank.Icon.HelpMenuArrowDown
                    : ResourceBank.Icon.HelpMenuArrowRight);
        }

        var labelRect = new Rect(cur.x + iconOffset, cur.y, width, height);
        if (marquee) DrawMarqueeLabel(labelRect, label);
        else
        {
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(labelRect, label);
            Text.Anchor = TextAnchor.UpperLeft;
        }
        Text.Font = GameFont.Small;

        // full viewRect width for overlay and button
        var buttonRect = view;
        buttonRect.yMin = cur.y;
        cur.y += height;
        buttonRect.yMax = cur.y;
        GUI.color = Color.grey;
        Widgets.DrawLineHorizontal(view.xMin, cur.y, view.width);
        GUI.color = Color.white;
        if (selected)
        {
            Widgets.DrawHighlightSelected(buttonRect);
        }
        else
        {
            Widgets.DrawHighlightIfMouseover(buttonRect);
        }

        return Widgets.ButtonInvisible(buttonRect);
    }

    private sealed record MarqueeLayout(string Text, string ShortText, float Width);
    private readonly Dictionary<(string Label, float Width, GameFont Font), MarqueeLayout> marqueeLayouts = [];
    private string marqueeHoveredLabel;
    private Rect marqueeHoveredRect;
    private float marqueeHoverStarted;
    private float marqueeLastHover;

    private void DrawMarqueeLabel(Rect rect, string label, bool tipOnlyWhenTruncated = false)
    {
        if (rect.width <= 0f) return;
        label ??= string.Empty;
        var key = (label, rect.width, Text.Font);
        if (!marqueeLayouts.TryGetValue(key, out MarqueeLayout layout))
        {
            string singleLine = label.Replace('\r', ' ').Replace('\n', ' ');
            float textWidth = Text.CalcSize(singleLine).x;
            string shortText = singleLine;
            if (textWidth > rect.width)
            {
                int low = 0, high = singleLine.Length;
                while (low < high)
                {
                    int mid = (low + high + 1) / 2;
                    if (Text.CalcSize(singleLine.Substring(0, mid) + "…").x <= rect.width) low = mid;
                    else high = mid - 1;
                }
                if (low > 0 && char.IsHighSurrogate(singleLine[low - 1])) low--;
                shortText = singleLine.Substring(0, low) + "…";
            }
            if (marqueeLayouts.Count >= 256) marqueeLayouts.Clear();
            marqueeLayouts[key] = layout = new MarqueeLayout(singleLine, shortText, textWidth);
        }
        float overflow = Mathf.Max(0f, layout.Width - rect.width);
        if (!tipOnlyWhenTruncated || overflow > 0f) TooltipHandler.TipRegion(rect, label);
        bool hovered = Mouse.IsOver(rect);
        float now = Time.realtimeSinceStartup;
        float offset = 0f;
        if (hovered)
        {
            if (marqueeHoveredLabel != label || marqueeHoveredRect != rect || now - marqueeLastHover > .5f)
            {
                marqueeHoveredLabel = label;
                marqueeHoveredRect = rect;
                marqueeHoverStarted = now;
            }
            marqueeLastHover = now;
            if (overflow > 0f)
            {
                const float pause = .75f;
                float travel = overflow / 32f;
                float phase = (now - marqueeHoverStarted) % (2f * (pause + travel));
                offset = phase < pause + travel
                    ? Mathf.Clamp((phase - pause) * 32f, 0f, overflow)
                    : overflow - Mathf.Clamp((phase - 2f * pause - travel) * 32f, 0f, overflow);
            }
        }
        else if (marqueeHoveredLabel == label && marqueeHoveredRect == rect) marqueeHoveredLabel = null;

        TextAnchor previousAnchor = Text.Anchor;
        bool previousWrap = Text.WordWrap;
        Text.Anchor = TextAnchor.MiddleLeft;
        Text.WordWrap = false;
        GUI.BeginGroup(rect);
        try
        {
            Widgets.Label(new Rect(-offset, 0f, Mathf.Max(rect.width, layout.Width + 2f), rect.height),
                hovered ? layout.Text : layout.ShortText);
        }
        finally
        {
            GUI.EndGroup();
            Text.WordWrap = previousWrap;
            Text.Anchor = previousAnchor;
        }
    }

    private void DrawCategoryEntry(ref Vector2 cur, int nestLevel, Rect view, HelpCategoryDef category)
    {
        var curState = category.Expanded ? State.Expanded : State.Closed;
        string label = $"{category.LabelCap} ({category.HelpDefs.Count(help => help.ShouldDraw)})";
        if (DrawEntry(ref cur, nestLevel, view, label, curState))
        {
            category.Expanded = !category.Expanded;
        }
    }

    private void DrawStorageCategoryEntry(ref Vector2 cur, int nestLevel, Rect view, StorageCategoryNode category)
    {
        var curState = category.Expanded ? State.Expanded : State.Closed;
        string label = $"{category.Label} ({category.VisibleEntryCount})";
        if (DrawEntry(ref cur, nestLevel, view, label, curState))
        {
            category.Expanded = !category.Expanded;
        }

        if (!category.Expanded) return;

        foreach (StorageCategoryNode child in category.Children.Where(node => node.ShouldDraw))
        {
            DrawStorageCategoryEntry(ref cur, nestLevel + 1, view, child);
        }

        foreach (HelpDef help in category.Entries.Where(help => help.ShouldDraw))
        {
            DrawHelpEntry(ref cur, nestLevel + 1, view, help);
        }
    }

    private void DrawGeneCategoryEntry(ref Vector2 cur, int nestLevel, Rect view, GeneCategoryNode category)
    {
        if (category.Page != null)
        {
            DrawHelpEntry(ref cur, nestLevel, view, category.Page);
            return;
        }
        string label = $"{category.Label} ({category.VisibleEntryCount})";
        bool expandable = category.Children.Count > 0 || category.Entries.Count > 0;
        State state = expandable ? (category.Expanded ? State.Expanded : State.Closed) : State.Leaf;
        if (DrawEntry(ref cur, nestLevel, view, label, state)) category.Expanded = !category.Expanded;
        if (!category.Expanded) return;
        foreach (GeneCategoryNode child in category.Children.Where(node => node.ShouldDraw))
            DrawGeneCategoryEntry(ref cur, nestLevel + 1, view, child);
        foreach (HelpDef help in category.Entries.Where(help => help.ShouldDraw))
        {
            DrawHelpEntry(ref cur, nestLevel + 1, view, help);
        }
    }

    private bool DrawModEntry(ref Vector2 cur, int nestLevel, Rect view, ModCategory category)
    {
        return DrawEntry(ref cur, nestLevel, view, category.ModName,
            category.Expanded ? State.Expanded : State.Closed, marquee: true);
    }

    private void DrawHelpEntry(ref Vector2 cur, int nestLevel, Rect view, HelpDef helpDef)
    {
        var selected = SelectedHelpDef == helpDef;
        if (selected && _jump)
        {
            SelectionScrollPos.y = cur.y;
            _jump = false;
        }

        if (helpDef.ResearchInfo is { HasResearchRequirement: true })
        {
            Rect background = new(view.xMin, cur.y, view.width, EntryHeight);
            GUI.color = helpDef.ResearchInfo.IsUnlocked
                ? new Color(0.25f, 0.55f, 0.32f, 0.42f)
                : new Color(0.68f, 0.48f, 0.18f, 0.42f);
            Widgets.DrawBoxSolid(background, GUI.color);
            GUI.color = Color.white;
        }

        if (DrawEntryWithIcon(ref cur, nestLevel, view, helpDef, selected))
        {
            SetSelectedHelpDef(helpDef);
        }
    }

    private void SetSelectedHelpDef(HelpDef helpDef, bool recordHistory = true)
    {
        if (recordHistory) PushCurrentNavigation(helpDef);
        if (thingView != null) ClearThingView();
        if (SelectedHelpDef == helpDef)
        {
            return;
        }

        CancelProgressDrag();
        SelectedHelpDef = helpDef;
        RimWikiMod.Settings.PreviewSelectionDefName = null;
        RimWikiMod.Settings.PreviewStuffDefName = null;
        RimWikiMod.Settings.PreviewQualityName = null;
        PreviewHelpDef = null;
        PreviewStuff = null;
        PreviewQuality = QualityCategory.Normal;
        DisplayScrollPos = Vector2.zero;
        ContentHeight = 9999f;
        RimWikiMod.Settings.Write();
    }

    private bool DrawEntryWithIcon(ref Vector2 cur, int nestLevel, Rect view, HelpDef helpDef, bool selected)
    {
        int rowIndex = selectionRowIndex++;
        Rect hit = new(view.xMin, cur.y, view.width, EntryHeight);
        // 保留完整列表高度，只绘制可见行，避免固定条数截断使后面的阶段和基因不可达。
        if (cur.y + EntryHeight < SelectionScrollPos.y ||
            cur.y > SelectionScrollPos.y + SelectionRect.height)
        {
            cur.y += EntryHeight;
            return false;
        }
        cur.x = nestLevel * EntryIndent;
        GUI.color = rowIndex % 2 == 0
            ? new Color(0.12f, 0.13f, 0.14f, 0.58f)
            : new Color(0.20f, 0.21f, 0.22f, 0.34f);
        Widgets.DrawBoxSolid(hit, GUI.color);
        GUI.color = new Color(0.42f, 0.43f, 0.44f, 0.30f);
        Widgets.DrawLineHorizontal(hit.xMin, hit.yMax - 1f, hit.width);
        GUI.color = Color.white;
        float iconOffset = 28f;
        bool drawIcon = helpDef.category?.keyDef != "Humanoids_HelpCategoryDef";
        Def iconDef = drawIcon ? IconDefFor(helpDef.keyDef) : null;
        if (iconDef is XenotypeDef xenotypeIcon && HasXenotypeIcon(xenotypeIcon))
        {
            DrawXenotypeIcon(new Rect(cur.x + 4f, cur.y + 5f, 20f, 20f), xenotypeIcon);
        }
        else if (iconDef is GeneDef geneIcon)
        {
            DrawGeneIcon(new Rect(cur.x + 4f, cur.y + 5f, 20f, 20f), geneIcon);
        }
        else if (helpDef.IsActionVerb && WikiActionVerbs.Icon(helpDef) is { } actionIcon)
        {
            GUI.DrawTexture(new Rect(cur.x + 4f, cur.y + 5f, 20f, 20f), actionIcon, ScaleMode.ScaleToFit);
        }
        else if (iconDef is AbilityDef abilityIcon && HasAbilityIcon(abilityIcon))
        {
            DrawAbilityIcon(new Rect(cur.x + 4f, cur.y + 5f, 20f, 20f), abilityIcon);
        }
        else if (WikiVpeCompatibility.Icon(iconDef) is { } psycastIcon)
        {
            GUI.DrawTexture(new Rect(cur.x + 4f, cur.y + 5f, 20f, 20f), psycastIcon, ScaleMode.ScaleToFit);
        }
        else if (iconDef?.IconTexture() != null)
        {
            iconDef.DrawColouredIcon(new Rect(cur.x + 4f, cur.y + 5f, 20f, 20f));
        }
        else
        {
            iconOffset = 4f;
        }

        float labelX = cur.x + iconOffset;
        DrawMarqueeLabel(new Rect(labelX, cur.y, hit.xMax - WindowMargin - labelX, EntryHeight),
            helpDef.LabelCap, tipOnlyWhenTruncated: true);
        if (selected)
        {
            Widgets.DrawHighlightSelected(hit);
        }
        else
        {
            Widgets.DrawHighlightIfMouseover(hit);
        }

        cur.y += EntryHeight;
        return Widgets.ButtonInvisible(hit);
    }

    private enum State
    {
        Expanded,
        Closed,
        Leaf
    }

}
