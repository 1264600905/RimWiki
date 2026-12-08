using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimWiki;

public class RimWikiSettings : ModSettings
{
    public List<string> HiddenModPackageIds = [];
    public List<string> ExpandedTopLevelCategoryNames = [];
    public List<string> ExpandedCategoryDefNames = [];
    public bool OnlyShowUnlockedResearchItems;
    public string SelectedHelpDefName;
    public string SearchText = "";
    public Vector2 SelectionScrollPosition;
    public Vector2 DetailScrollPosition;
    public string PreviewSelectionDefName;
    public string PreviewStuffDefName;
    public bool PreviewStuffExplicit;
    public string PreviewQualityName;
    public List<string> ExpandedStorageDefNames = [];
    public bool ModDropdownOpen;
    public string ModDropdownSearch = "";
    public Vector2 ModDropdownScroll;
    public int ContentViewMode;
    public List<string> ProgressRowOrder = [];
    public List<string> FavoriteProgressRows = [];
    public List<string> FavoriteHelpDefNames = [];
    public bool FavoriteCategoryExpanded = true;
    public List<string> ViewTreeStates = [];
    public List<int> SavedTreeViews = [];
    public List<string> SearchTreeSnapshot = [];
    public bool HasSearchTreeSnapshot;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Collections.Look(ref HiddenModPackageIds, "hiddenModPackageIds", LookMode.Value);
        Scribe_Collections.Look(ref ExpandedTopLevelCategoryNames, "expandedTopLevelCategoryNames", LookMode.Value);
        Scribe_Collections.Look(ref ExpandedCategoryDefNames, "expandedCategoryDefNames", LookMode.Value);
        Scribe_Values.Look(ref OnlyShowUnlockedResearchItems, "onlyShowUnlockedResearchItems", false);
        Scribe_Values.Look(ref SelectedHelpDefName, "selectedHelpDefName");
        Scribe_Values.Look(ref SearchText, "searchText", "");
        Scribe_Values.Look(ref SelectionScrollPosition, "selectionScrollPosition");
        Scribe_Values.Look(ref DetailScrollPosition, "detailScrollPosition");
        Scribe_Values.Look(ref PreviewSelectionDefName, "previewSelectionDefName");
        Scribe_Values.Look(ref PreviewStuffDefName, "previewStuffDefName");
        Scribe_Values.Look(ref PreviewStuffExplicit, "previewStuffExplicit", false);
        Scribe_Values.Look(ref PreviewQualityName, "previewQualityName");
        Scribe_Collections.Look(ref ExpandedStorageDefNames, "expandedStorageDefNames", LookMode.Value);
        Scribe_Values.Look(ref ModDropdownOpen, "modDropdownOpen", false);
        Scribe_Values.Look(ref ModDropdownSearch, "modDropdownSearch", "");
        Scribe_Values.Look(ref ModDropdownScroll, "modDropdownScroll");
        Scribe_Values.Look(ref ContentViewMode, "contentViewMode", 0);
        Scribe_Collections.Look(ref ProgressRowOrder, "progressRowOrder", LookMode.Value);
        Scribe_Collections.Look(ref FavoriteProgressRows, "favoriteProgressRows", LookMode.Value);
        Scribe_Collections.Look(ref FavoriteHelpDefNames, "favoriteHelpDefNames", LookMode.Value);
        Scribe_Values.Look(ref FavoriteCategoryExpanded, "favoriteCategoryExpanded", true);
        Scribe_Collections.Look(ref ViewTreeStates, "viewTreeStates", LookMode.Value);
        Scribe_Collections.Look(ref SavedTreeViews, "savedTreeViews", LookMode.Value);
        Scribe_Collections.Look(ref SearchTreeSnapshot, "searchTreeSnapshot", LookMode.Value);
        Scribe_Values.Look(ref HasSearchTreeSnapshot, "hasSearchTreeSnapshot", false);

        if (Scribe.mode == LoadSaveMode.PostLoadInit && HiddenModPackageIds == null)
        {
            HiddenModPackageIds = [];
        }

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            ExpandedTopLevelCategoryNames ??= [];
            ExpandedCategoryDefNames ??= [];
            ExpandedStorageDefNames ??= [];
            ModDropdownSearch ??= "";
            ProgressRowOrder ??= [];
            FavoriteProgressRows ??= [];
            FavoriteHelpDefNames ??= [];
            FavoriteHelpDefNames = new List<string>(new HashSet<string>(FavoriteHelpDefNames, System.StringComparer.Ordinal));
            ViewTreeStates ??= [];
            SavedTreeViews ??= [];
            SearchTreeSnapshot ??= [];
            SearchText ??= "";
            // Delete the combined weapon view without shifting saved Apparel/Genes IDs.
            if (ContentViewMode == 1 || ContentViewMode < 0 || ContentViewMode > 5) ContentViewMode = 0;
            SavedTreeViews.RemoveAll(view => view == 1);
            ViewTreeStates.RemoveAll(key => key.StartsWith("1|", System.StringComparison.Ordinal));
        }
    }

    public bool IncludesMod(string packageId)
    {
        return string.IsNullOrEmpty(packageId) || !HiddenModPackageIds.Contains(packageId);
    }

}
