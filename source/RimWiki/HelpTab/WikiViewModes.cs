using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    // Value 1 was the deleted combined Weapons view. Keep old Apparel/Genes values.
    private enum ContentView { All = 0, Apparel = 2, Genes = 3, MeleeWeapons = 4, RangedWeapons = 5 }
    private static ContentView ActiveView => RimWikiMod.Settings?.ContentViewMode switch
    {
        2 => ContentView.Apparel, 3 => ContentView.Genes,
        4 => ContentView.MeleeWeapons, 5 => ContentView.RangedWeapons,
        _ => ContentView.All
    };
    private ContentView ViewMode => ActiveView;
    private Dictionary<string, bool> preFilterTree;
    private readonly Dictionary<ContentView, Dictionary<string, bool>> viewTreeStates = [];
    private string lastProjectionSignature;
    private static readonly (ContentView Mode, string Key)[] ViewOptions =
    [
        (ContentView.All, "RimWiki_ViewAll"),
        (ContentView.MeleeWeapons, "RimWiki_ViewMeleeWeapons"),
        (ContentView.RangedWeapons, "RimWiki_ViewRangedWeapons"),
        (ContentView.Apparel, "RimWiki_ViewApparel"),
        (ContentView.Genes, "RimWiki_ViewGenes")
    ];

    internal static bool IsHelpInCurrentView(HelpDef help) => help.IsActionVerb ? ActiveView == ContentView.All : RimWikiMod.Settings == null ? true :
        ActiveView switch
    {
        ContentView.MeleeWeapons => help.keyDef is ThingDef { IsMeleeWeapon: true } melee &&
            !WikiWeaponClassification.IsTurret(melee),
        ContentView.RangedWeapons => help.keyDef is ThingDef { IsRangedWeapon: true } ranged &&
            !WikiWeaponClassification.IsTurret(ranged),
        ContentView.Apparel => help.keyDef is ThingDef { IsApparel: true },
        ContentView.Genes => help.keyDef is GeneDef or XenotypeDef || help.IsGeneCollection,
        _ => true
    };

    private Dictionary<string, bool> CaptureTree()
    {
        Dictionary<string, bool> state = [];
        foreach (var mod in CachedHelpCategories)
        {
            state["top:" + TopLevelKey(mod)] = mod.Expanded;
            foreach (var category in mod.HelpCategories) state["cat:" + category.defName] = category.Expanded;
        }
        CaptureStorage(CachedStorageItems, state);
        CaptureGenes(CachedGeneTree, state);
        foreach (AbilityBranchNode branch in AbilityBranches) state[branch.Key] = branch.Expanded;
        foreach (UnitModGroup group in UnitModGroups) state[group.Key] = group.Expanded;
        state["ability-root"] = abilityRootExpanded;
        return state;
    }

    private static void CaptureStorage(StorageCategoryNode node, Dictionary<string, bool> state)
    {
        state["storage:" + node.Key] = node.Expanded;
        foreach (var child in node.Children) CaptureStorage(child, state);
    }

    private static void CaptureGenes(GeneCategoryNode node, Dictionary<string, bool> state)
    {
        state["gene:" + node.Key] = node.Expanded;
        foreach (var child in node.Children) CaptureGenes(child, state);
    }

    private void RestoreTree(Dictionary<string, bool> state)
    {
        if (state == null) return;
        foreach (var mod in CachedHelpCategories)
        {
            if (state.TryGetValue("top:" + TopLevelKey(mod), out bool top)) mod.Expanded = top;
            foreach (var category in mod.HelpCategories)
                if (state.TryGetValue("cat:" + category.defName, out bool expanded)) category.Expanded = expanded;
        }
        RestoreStorage(CachedStorageItems, state);
        RestoreGenes(CachedGeneTree, state);
        foreach (AbilityBranchNode branch in AbilityBranches)
            if (state.TryGetValue(branch.Key, out bool expanded)) branch.Expanded = expanded;
        foreach (UnitModGroup group in UnitModGroups)
            if (state.TryGetValue(group.Key, out bool expanded)) group.Expanded = expanded;
        if (state.TryGetValue("ability-root", out bool rootExpanded)) abilityRootExpanded = rootExpanded;
        selectionRowsDirty = true;
    }

    private static void RestoreStorage(StorageCategoryNode node, Dictionary<string, bool> state)
    {
        if (state.TryGetValue("storage:" + node.Key, out bool expanded)) node.Expanded = expanded;
        foreach (var child in node.Children) RestoreStorage(child, state);
    }

    private static void RestoreGenes(GeneCategoryNode node, Dictionary<string, bool> state)
    {
        if (state.TryGetValue("gene:" + node.Key, out bool expanded)) node.Expanded = expanded;
        foreach (var child in node.Children) RestoreGenes(child, state);
    }

    private void SetAllExpanded(bool expanded)
    {
        favoriteCategoryExpanded = expanded;
        foreach (var mod in CachedHelpCategories.Where(mod => mod.ShouldDraw ||
                     mod.ModName == ResourceBank.String.AutoHelpCategoryItems && CachedStorageItems.ShouldDraw))
        {
            mod.Expanded = expanded;
            foreach (var category in mod.HelpCategories.Where(category => category.ShouldDraw)) category.Expanded = expanded;
        }
        SetVisibleStorageExpanded(CachedStorageItems, expanded);
        SetVisibleGenesExpanded(CachedGeneTree, expanded);
        SetVisibleUnitGroupsExpanded(expanded);
        foreach (AbilityBranchNode branch in AbilityBranches)
            if (branch.VisibleCount > 0) branch.Expanded = expanded;
        if (AbilityVisibleCount > 0) abilityRootExpanded = expanded;
        selectionRowsDirty = true;
    }

    private static void SetVisibleStorageExpanded(StorageCategoryNode node, bool expanded)
    {
        if (node.ShouldDraw) node.Expanded = expanded;
        foreach (var child in node.Children) SetVisibleStorageExpanded(child, expanded);
    }
    private static void SetVisibleGenesExpanded(GeneCategoryNode node, bool expanded)
    {
        if (node.ShouldDraw) node.Expanded = expanded;
        foreach (var child in node.Children) SetVisibleGenesExpanded(child, expanded);
    }

    private void DrawViewToolbar(Rect row)
    {
        Rect button = row;
        if (Widgets.ButtonText(button, ViewOptions.First(option => option.Mode == ViewMode).Key.Translate()))
        {
            List<FloatMenuOption> options = [];
            foreach (var option in ViewOptions)
            {
                int mode = (int)option.Mode;
                options.Add(new FloatMenuOption(option.Key.Translate(), () =>
                {
                    var position = CurrentFilterPosition();
                    SaveViewState();
                    RimWikiMod.Settings.ContentViewMode = mode;
                    var destinationState = LoadViewState();
                    if (destinationState != null) RestoreTree(destinationState);
                    preFilterTree = null;
                    lastProjectionSignature = null;
                    Filter();
                    if (destinationState != null) RestoreTree(destinationState);
                    RestoreFilteredPosition(position);
                    RimWikiMod.Settings.Write();
                }));
            }
            Find.WindowStack.Add(new FloatMenu(options));
        }
    }

    private void SaveViewState()
    {
        var state = CaptureTree();
        viewTreeStates[ViewMode] = state;
        string prefix = ((int)ViewMode).ToString() + "|";
        var settings = RimWikiMod.Settings;
        settings.ViewTreeStates.RemoveAll(key => key.StartsWith(prefix, System.StringComparison.Ordinal));
        foreach (var pair in state)
            if (pair.Value) settings.ViewTreeStates.Add(prefix + pair.Key);
        if (!settings.SavedTreeViews.Contains((int)ViewMode)) settings.SavedTreeViews.Add((int)ViewMode);
    }

    private Dictionary<string, bool> LoadViewState()
    {
        if (viewTreeStates.TryGetValue(ViewMode, out var state)) return state;
        var settings = RimWikiMod.Settings;
        if (!settings.SavedTreeViews.Contains((int)ViewMode)) return null;
        string prefix = ((int)ViewMode).ToString() + "|";
        var expanded = settings.ViewTreeStates.Where(key => key.StartsWith(prefix, System.StringComparison.Ordinal))
            .Select(key => key.Substring(prefix.Length)).ToHashSet();
        state = CaptureTree().Keys.ToDictionary(key => key, key => expanded.Contains(key));
        viewTreeStates[ViewMode] = state;
        return state;
    }

}
