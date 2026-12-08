using System.Collections.Generic;
using System.Linq;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private sealed class AbilityBranchNode(string kind, string key, string labelKey)
    {
        public readonly string Kind = kind;
        public readonly string Key = key;
        public string Label => LabelKey.Translate();
        private readonly string LabelKey = labelKey;
        public bool Expanded = true;
        public readonly List<HelpCategoryDef> Categories = [];
        public int VisibleCount => Categories.Sum(category => category.VisibleHelpDefCount);
    }

    private static readonly List<AbilityBranchNode> AbilityBranches =
    [
        new("SkillAbility", "ability:abilitydef", "RimWiki_SkillAbilities"),
        new("ActionVerb", "ability:action", "RimWiki_ActionAbilities")
    ];
    private bool abilityRootExpanded = true;
    private int AbilityVisibleCount => AbilityBranches.Sum(branch => branch.VisibleCount);

    private static void RebuildAbilityTree()
    {
        foreach (AbilityBranchNode branch in AbilityBranches)
        {
            branch.Categories.Clear();
            branch.Categories.AddRange(DefDatabase<HelpCategoryDef>.AllDefsListForReading
                .Where(category => category.AbilityBranch == branch.Kind)
                .OrderBy(category => category.label, System.StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(category => category.defName, System.StringComparer.Ordinal));
        }
    }

    private void AddAbilityRows()
    {
        foreach (AbilityBranchNode branch in AbilityBranches)
        {
            if (branch.VisibleCount == 0) continue;
            selectionRows.Add(new(1, $"{branch.Label} ({branch.VisibleCount})", branch));
            if (!branch.Expanded) continue;
            foreach (HelpCategoryDef category in branch.Categories.Where(category => category.ShouldDraw))
            {
                selectionRows.Add(new(2, $"{category.LabelCap} ({category.VisibleHelpDefCount})", category));
                if (!category.Expanded) continue;
                foreach (HelpDef help in category.HelpDefs.Where(help => help.ShouldDraw))
                    selectionRows.Add(new(3, help.LabelCap, null, help));
            }
        }
    }


    private void ExpandAbilityPath(HelpDef help)
    {
        abilityRootExpanded = true;
        if (help.category != null) help.category.Expanded = true;
        foreach (AbilityBranchNode branch in AbilityBranches)
            if (branch.Categories.Contains(help.category)) branch.Expanded = true;
    }
}
