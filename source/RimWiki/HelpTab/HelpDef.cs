using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using Verse;

namespace RimWiki;

public class HelpDef : Def, IComparable
{
    private static HashSet<ThingDef> specialWeaponDefs = [];
    private string searchIndex;
    private string pinyinIndex;
    public readonly List<HelpDetailSection> HelpDetailSections = [];
    public HelpCategoryDef category;

    [Unsaved] public Def keyDef;
    [Unsaved] public int? TraitDegree;
    [Unsaved] public bool IsGeneCollection;
    // Action entries are virtual wiki pages backed by a source ThingDef Verb.
    [Unsaved] public bool IsActionVerb;
    [Unsaved] public ThingDef ActionSourceDef;
    [Unsaved] public int ActionVerbIndex = -1;
    [Unsaved] public string ActionVerbClass;
    public Def secondaryKeyDef;
    [Unsaved] public WikiResearchInfo ResearchInfo;
    public string SourcePackageId => (ActionSourceDef ?? keyDef)?.modContentPack?.PackageId ?? "ludeon.rimworld";

    public bool IsAbilityEntry => keyDef is AbilityDef || WikiVpeCompatibility.IsPsycast(keyDef);

    public string Description
    {
        get
        {
            var s = new StringBuilder();
            s.AppendLine(description);
            foreach (var section in HelpDetailSections)
            {
                s.AppendLine(section.GetString());
            }

            return s.ToString();
        }
    }

    public bool ShouldDraw { get; private set; }

    public int CompareTo(object obj)
    {
        if (obj is not HelpDef other)
        {
            return 1;
        }

        if (category?.keyDef == "Weapon_HelpCategoryDef" && other.category?.keyDef == "Weapon_HelpCategoryDef" &&
            keyDef is ThingDef weapon && other.keyDef is ThingDef otherWeapon)
        {
            int weaponGroupOrder = specialWeaponDefs.Contains(weapon).CompareTo(specialWeaponDefs.Contains(otherWeapon));
            if (weaponGroupOrder != 0)
            {
                return weaponGroupOrder;
            }
        }

        if (keyDef is AbilityDef ability && other.keyDef is AbilityDef otherAbility)
        {
            int abilityOrder = ability.displayOrder.CompareTo(otherAbility.displayOrder);
            if (abilityOrder != 0) return abilityOrder;
        }

        int storageOrder = CompareStorageOrder(keyDef, other.keyDef);
        return storageOrder != 0 ? storageOrder :
            string.Compare(label, other.label, StringComparison.OrdinalIgnoreCase);
    }

    internal static void SetSpecialWeaponDefs(HashSet<ThingDef> defs)
    {
        specialWeaponDefs = defs;
    }

    private static int CompareStorageOrder(Def left, Def right)
    {
        if (left is ThingDef leftThing && right is ThingDef rightThing)
        {
            (int category, int entry) leftOrder = StorageOrderOf(leftThing);
            (int category, int entry) rightOrder = StorageOrderOf(rightThing);
            int categoryOrder = leftOrder.category.CompareTo(rightOrder.category);
            return categoryOrder != 0 ? categoryOrder : leftOrder.entry.CompareTo(rightOrder.entry);
        }

        return 0;
    }

    private static (int category, int entry) StorageOrderOf(ThingDef thing)
    {
        List<TreeNode_ThingCategory> categories = ThingCategoryNodeDatabase.allThingCategoryNodes;
        if (categories == null)
        {
            return (int.MaxValue, int.MaxValue);
        }

        for (int categoryIndex = 0; categoryIndex < categories.Count; categoryIndex++)
        {
            List<ThingDef> entries = categories[categoryIndex].catDef.SortedChildThingDefs;
            int entryIndex = entries?.IndexOf(thing) ?? -1;
            if (entryIndex >= 0)
            {
                return (categoryIndex, entryIndex);
            }
        }

        return (int.MaxValue, int.MaxValue);
    }

    public void Filter(string filter, bool force = false)
    {
        if (MainTabWindow_RimWiki.NavigationVisibleTarget == this)
        {
            ShouldDraw = true;
            return;
        }
        if (IsGeneCollection)
        {
            ShouldDraw = DefDatabase<HelpDef>.AllDefsListForReading.Exists(help =>
                help.keyDef is GeneDef && RimWikiMod.IncludesPackage(help.SourcePackageId) &&
                (RimWikiMod.Settings?.OnlyShowUnlockedResearchItems != true || help.ResearchInfo is { IsUnlocked: true }));
            ShouldDraw &= IsContentViewMatch(this) &&
                          (force || MatchesFilter(filter) || DefDatabase<HelpDef>.AllDefsListForReading
                              .Any(help => help.keyDef is GeneDef && help.MatchesFilter(filter) &&
                                           RimWikiMod.IncludesPackage(help.SourcePackageId) &&
                                           (RimWikiMod.Settings?.OnlyShowUnlockedResearchItems != true || help.ResearchInfo is { IsUnlocked: true })));
            return;
        }

        bool includedByFilters = RimWikiMod.IncludesPackage(SourcePackageId);
        if (RimWikiMod.Settings?.OnlyShowUnlockedResearchItems == true)
        {
            includedByFilters &= ResearchInfo is { IsUnlocked: true };
        }

        ShouldDraw = includedByFilters && IsContentViewMatch(this) && (force || MatchesFilter(filter));
    }

    private static bool IsContentViewMatch(HelpDef help) => MainTabWindow_RimWiki.IsHelpInCurrentView(help);

    public bool MatchesFilter(string filter)
    {
        if (string.IsNullOrEmpty(filter))
        {
            return true;
        }

        if (string.IsNullOrEmpty(label))
        {
            return false;
        }

        if (label.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        PrepareSearchIndex();
        return PinyinSearch.MatchesPrepared(searchIndex, pinyinIndex, filter);
    }

    internal void PrepareSearchIndex()
    {
        if (searchIndex != null) return;
        Def searchDef = ActionSourceDef ?? keyDef;
        searchIndex = string.Join(" ", label, searchDef?.defName, searchDef?.modContentPack?.Name,
            searchDef?.modContentPack?.PackageId, category?.LabelCap, ActionVerbClass,
            IsActionVerb ? "RimWiki_ActionAbilities".Translate() : IsAbilityEntry ? "RimWiki_SkillAbilities".Translate() : "",
            (keyDef as GeneDef)?.displayCategory?.LabelCap, StorageSearchText(keyDef as ThingDef));
        pinyinIndex = PinyinSearch.BuildIndex(searchIndex);
    }

    private static string StorageSearchText(ThingDef thing)
    {
        if (thing?.thingCategories == null) return "";
        StringBuilder text = new();
        foreach (var category in thing.thingCategories)
            for (var current = category; current != null; current = current.parent)
                text.Append(' ').Append(current.LabelCap);
        return text.ToString();
    }

    internal void InvalidateSearchIndex() { searchIndex = null; pinyinIndex = null; }
}
