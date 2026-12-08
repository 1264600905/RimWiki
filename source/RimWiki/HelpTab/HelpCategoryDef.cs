using System.Collections.Generic;
using System.Linq;
using Verse;

namespace RimWiki;

public class HelpCategoryDef : Def
{
    public string ModName;
    public string keyDef;
    // Only used by the two-level Ability projection. Empty means a normal category.
    public string AbilityBranch;

    [field: Unsaved] public List<HelpDef> HelpDefs { get; } = [];

    public bool ShouldDraw { get; private set; }
    public int VisibleHelpDefCount { get; private set; }

    public bool Expanded { get; set; }

    private bool MatchesFilter(string filter)
    {
        return filter == "" || LabelCap.ToString().ToUpper().Contains(filter.ToUpper()) ||
               PinyinSearch.Matches(LabelCap.ToString(), filter);
    }

    public bool ThisOrAnyChildMatchesFilter(string filter)
    {
        return MatchesFilter(filter) || HelpDefs.Any(hd => hd.MatchesFilter(filter));
    }

    public void Filter(string filter, bool force = false)
    {
        string branchLabel = AbilityBranch == "SkillAbility" ? "RimWiki_SkillAbilities".Translate().ToString() :
            AbilityBranch == "ActionVerb" ? "RimWiki_ActionAbilities".Translate().ToString() : null;
        bool branchMatches = branchLabel != null && (branchLabel.IndexOf(filter, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            PinyinSearch.Matches(branchLabel, filter));
        foreach (var hd in HelpDefs)
        {
            hd.Filter(filter, force || branchMatches || MatchesFilter(filter));
        }

        ShouldDraw = HelpDefs.Any(hd => hd.ShouldDraw);
        VisibleHelpDefCount = HelpDefs.Count(hd => hd.ShouldDraw);

    }


    public override void ResolveReferences()
    {
        base.ResolveReferences();
        Recache();
    }

    public void Recache()
    {
        HelpDefs.Clear();
        foreach (var def in
                 from t in DefDatabase<HelpDef>.AllDefs
                 where t.category == this
                 select t)
        {
            HelpDefs.Add(def);
        }

        HelpDefs.Sort();
    }
}
