using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private sealed record SelectionRow(int Depth, string Label, object Node, HelpDef Help = null);
    private sealed record UnitModGroup(string Key, string PackageId, string Label, List<HelpDef> Entries)
    {
        public bool Expanded;
        public int VisibleCount => Entries.Count(help => help.ShouldDraw);
    }

    private const int UnitModGroupThreshold = 50;
    private static readonly Dictionary<HelpCategoryDef, List<UnitModGroup>> unitModGroups = [];
    private static IEnumerable<UnitModGroup> UnitModGroups => unitModGroups.Values.SelectMany(groups => groups);
    private readonly List<SelectionRow> selectionRows = [];
    private bool selectionRowsDirty = true;

    private static void RebuildUnitModGroups()
    {
        var expandedKeys = UnitModGroups
            .Where(group => group.Expanded).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        unitModGroups.Clear();
        foreach (var category in CachedHelpCategories.Where(root => root.ModName == ResourceBank.String.AutoHelpCategoryFloraAndFauna)
                     .SelectMany(root => root.HelpCategories).Where(category => category.HelpDefs.Count > UnitModGroupThreshold))
        {
            unitModGroups[category] = category.HelpDefs.GroupBy(help => help.SourcePackageId, StringComparer.OrdinalIgnoreCase)
                .Select(group => new UnitModGroup($"unit-mod:{category.defName}:{group.Key.ToLowerInvariant()}", group.Key,
                    group.First().keyDef?.modContentPack?.Name ?? group.Key, group.ToList()))
                .OrderBy(group => group.Label, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(group => group.PackageId, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (UnitModGroup group in unitModGroups[category]) group.Expanded = expandedKeys.Contains(group.Key);
        }
    }

    private static void ExpandUnitPath(HelpDef help)
    {
        if (!unitModGroups.TryGetValue(help.category, out var groups)) return;
        UnitModGroup group = groups.FirstOrDefault(group =>
            string.Equals(group.PackageId, help.SourcePackageId, StringComparison.OrdinalIgnoreCase));
        if (group != null) group.Expanded = true;
    }

    private static void SetVisibleUnitGroupsExpanded(bool expanded)
    {
        foreach (UnitModGroup group in UnitModGroups)
            if (group.VisibleCount > 0) group.Expanded = expanded;
    }

    private void EnsureSelectionRows()
    {
        if (!selectionRowsDirty) return;
        selectionRowsDirty = false;
        selectionRows.Clear();
        List<HelpDef> favorites = RimWikiMod.Settings.FavoriteHelpDefNames
            .Select(name => DefDatabase<HelpDef>.GetNamedSilentFail(name))
            .Where(help => help != null && (string.IsNullOrWhiteSpace(_filterString) || help.MatchesFilter(_filterString)))
            .OrderBy(help => help.LabelCap.ToString(), StringComparer.CurrentCultureIgnoreCase).ToList();
        if (favorites.Count > 0)
        {
            selectionRows.Add(new(0, "RimWiki_PageFavorites".Translate(), "favorites"));
            if (favoriteCategoryExpanded)
                foreach (HelpDef help in favorites) selectionRows.Add(new(1, help.LabelCap, "favoritePage", help));
        }
        foreach (var mod in CachedHelpCategories)
        {
            // Ability-only groups are rendered once, after the ordinary roots.
            if (!mod.HelpCategories.Any(category => category.AbilityBranch.NullOrEmpty())) continue;
            bool isItems = mod.ModName == ResourceBank.String.AutoHelpCategoryItems;
            if (!(isItems ? CachedStorageItems.ShouldDraw : mod.ShouldDraw)) continue;
            bool isGeneMod = mod.HelpCategories.FirstOrDefault()?.ModName == "RimWiki_Genes".Translate();
            bool skipTop = ViewMode == ContentView.Genes && isGeneMod || isItems &&
                ViewMode is ContentView.MeleeWeapons or ContentView.RangedWeapons or ContentView.Apparel;
            if (!skipTop) selectionRows.Add(new(0, mod.ModName, mod));
            if (!skipTop && !mod.Expanded) continue;
            if (isGeneMod)
            {
                foreach (var child in CachedGeneTree.Children) AddGeneRows(child, skipTop ? 0 : 1);
            }
            else if (isItems)
            {
                foreach (var child in CachedStorageItems.Children) AddStorageRows(child, skipTop ? 0 : 1);
                foreach (var help in CachedStorageItems.Entries)
                    if (help.ShouldDraw) selectionRows.Add(new(skipTop ? 0 : 1, help.LabelCap, null, help));
            }
            else foreach (var category in mod.HelpCategories.Where(category => category.AbilityBranch.NullOrEmpty()))
            {
                if (!category.ShouldDraw) continue;
                selectionRows.Add(new(1, $"{category.LabelCap} ({category.VisibleHelpDefCount})", category));
                if (!category.Expanded) continue;
                if (unitModGroups.TryGetValue(category, out var groups))
                {
                    foreach (UnitModGroup group in groups)
                    {
                        int visible = group.VisibleCount;
                        if (visible == 0) continue;
                        selectionRows.Add(new(2, $"{group.Label} ({visible})", group));
                        if (group.Expanded) AddCategoryEntries(group.Entries, 3);
                    }
                }
                else AddCategoryEntries(category.HelpDefs, 2);
            }
        }
        if (AbilityVisibleCount > 0)
        {
            selectionRows.Add(new(0, "RimWiki_Skills".Translate(), "ability-root"));
            if (abilityRootExpanded) AddAbilityRows();
        }
    }

    private void AddCategoryEntries(List<HelpDef> entries, int depth)
    {
        foreach (HelpDef help in entries)
            if (help.ShouldDraw) selectionRows.Add(new(depth, help.LabelCap, null, help));
    }

    private void AddStorageRows(StorageCategoryNode node, int depth)
    {
        if (!node.ShouldDraw) return;
        bool skip = (ViewMode is ContentView.MeleeWeapons or ContentView.RangedWeapons) && node.Key == "Weapons" ||
                    ViewMode == ContentView.Apparel && node.Key == "Apparel";
        if (skip)
        {
            foreach (var child in node.Children) AddStorageRows(child, depth);
            foreach (var help in node.Entries)
                if (help.ShouldDraw) selectionRows.Add(new(depth, help.LabelCap, null, help));
            return;
        }
        selectionRows.Add(new(depth, $"{node.Label} ({node.VisibleEntryCount})", node));
        if (!node.Expanded) return;
        foreach (var child in node.Children) AddStorageRows(child, depth + 1);
        foreach (var help in node.Entries)
            if (help.ShouldDraw) selectionRows.Add(new(depth + 1, help.LabelCap, null, help));
    }

    private void AddGeneRows(GeneCategoryNode node, int depth)
    {
        if (!node.ShouldDraw) return;
        if (node.Page != null)
        {
            selectionRows.Add(new(depth, node.Page.LabelCap, null, node.Page));
            return;
        }
        selectionRows.Add(new(depth, $"{node.Label} ({node.VisibleEntryCount})", node));
        if (!node.Expanded) return;
        foreach (var child in node.Children) AddGeneRows(child, depth + 1);
        foreach (var help in node.Entries)
            if (help.ShouldDraw) selectionRows.Add(new(depth + 1, help.LabelCap, null, help));
    }

    private bool Expanded(object node) => node switch
    {
        ModCategory mod => mod.Expanded,
        HelpCategoryDef category => category.Expanded,
        StorageCategoryNode storage => storage.Expanded,
        GeneCategoryNode gene => gene.Expanded,
        AbilityBranchNode ability => ability.Expanded,
        UnitModGroup unitMod => unitMod.Expanded,
        "ability-root" => abilityRootExpanded,
        "favorites" => favoriteCategoryExpanded,
        _ => false
    };

    private void ToggleNode(object node)
    {
        switch (node)
        {
            case ModCategory mod: mod.Expanded = !mod.Expanded; break;
            case HelpCategoryDef category: category.Expanded = !category.Expanded; break;
            case StorageCategoryNode storage: storage.Expanded = !storage.Expanded; break;
            case GeneCategoryNode gene: gene.Expanded = !gene.Expanded; break;
            case AbilityBranchNode ability: ability.Expanded = !ability.Expanded; break;
            case UnitModGroup unitMod: unitMod.Expanded = !unitMod.Expanded; break;
            case "ability-root": abilityRootExpanded = !abilityRootExpanded; break;
            case "favorites": favoriteCategoryExpanded = !favoriteCategoryExpanded; break;
        }
        selectionRowsDirty = true;
    }

    private void DrawVisibleSelection(Rect viewRect, float visibleHeight)
    {
        EnsureSelectionRows();
        if (_jump)
        {
            int index = selectionRows.FindIndex(row => row.Help == SelectedHelpDef);
            if (index >= 0) SelectionScrollPos.y = index * EntryHeight;
            _jump = false;
        }
        SelectionHeight = selectionRows.Count * EntryHeight;
        if (selectionRows.Count == 0)
        {
            Widgets.Label(new Rect(0, 0, viewRect.width, 60), "NoHelpDefs".Translate());
            return;
        }
        int first = Mathf.Max(0, Mathf.FloorToInt(SelectionScrollPos.y / EntryHeight) - 1);
        int last = Mathf.Min(selectionRows.Count, first + Mathf.CeilToInt(visibleHeight / EntryHeight) + 3);
        for (int i = first; i < last; i++)
        {
            selectionRowIndex = i;
            var row = selectionRows[i];
            Vector2 cur = new(0f, i * EntryHeight);
            if (row.Help != null)
            {
                if (Equals(row.Node, "favoritePage"))
                {
                    if (DrawEntryWithIcon(ref cur, row.Depth, viewRect, row.Help, row.Help == SelectedHelpDef))
                        QueueJump(row.Help);
                }
                else DrawHelpEntry(ref cur, row.Depth, viewRect, row.Help);
            }
            else
            {
                bool clicked = row.Node is ModCategory mod
                    ? DrawModEntry(ref cur, row.Depth, viewRect, mod)
                    : DrawEntry(ref cur, row.Depth, viewRect, row.Label,
                        Expanded(row.Node) ? State.Expanded : State.Closed, marquee: true);
                if (clicked) ToggleNode(row.Node);
            }
        }
    }

    private void AutoExpandSmallFilteredTree()
    {
        int count = CachedHelpCategories.SelectMany(mod => mod.HelpCategories)
            .SelectMany(category => category.HelpDefs)
            .Where(help => help.ShouldDraw)
            .Select(help => help.defName)
            .Distinct(StringComparer.Ordinal)
            .Count();
        if (count >= 30) return;
        SetVisibleUnitGroupsExpanded(true);
        if (AbilityVisibleCount > 0) abilityRootExpanded = true;
        foreach (AbilityBranchNode branch in AbilityBranches)
            if (branch.VisibleCount > 0) branch.Expanded = true;
        foreach (var mod in CachedHelpCategories.Where(mod => mod.ShouldDraw ||
                     mod.ModName == ResourceBank.String.AutoHelpCategoryItems && CachedStorageItems.ShouldDraw))
        {
            mod.Expanded = true;
            if (mod.ModName == ResourceBank.String.AutoHelpCategoryItems)
                SetStorageNodesExpanded(CachedStorageItems, true);
            else if (mod.HelpCategories.FirstOrDefault()?.ModName == "RimWiki_Genes".Translate())
                SetGeneNodesExpanded(CachedGeneTree, true);
            else foreach (var category in mod.HelpCategories.Where(category => category.ShouldDraw)) category.Expanded = true;
        }
        selectionRowsDirty = true;
    }

    private static void SetGeneNodesExpanded(GeneCategoryNode node, bool expanded)
    {
        node.Expanded = expanded;
        foreach (var child in node.Children) SetGeneNodesExpanded(child, expanded);
    }
}
