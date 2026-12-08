using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private sealed record DetailRow(string Label, string Value, string Tooltip, Def Link, bool IsHeading = false)
    {
        public static DetailRow Heading(string label) => new(label, null, null, null, true);
        public float LayoutWidth;
        public float LayoutHeight;
        public Color Tint { get; init; } = Color.white;
    }
    private sealed record ResearchPanel(List<DetailRow> Rows, IReadOnlyList<ResearchProjectDef> DisplayedRoute, bool Unlocked)
    {
        public ResearchProjectDef Startable;
        public float NextEligibilityCheck;
    }
    private readonly Dictionary<HelpDef, ResearchPanel> researchPanels = [];

    private static bool ExpandStoragePath(StorageCategoryNode node, HelpDef help)
    {
        if (node == null) return false;
        bool found = node.Entries.Contains(help);
        foreach (var child in node.Children) found |= ExpandStoragePath(child, help);
        if (found) node.Expanded = true;
        return found;
    }

    private static string ResearchStatus(ResearchProjectDef project) =>
        (Current.ProgramState != ProgramState.Playing || Find.ResearchManager == null
            ? "RimWiki_StatusUnknown" : project.IsFinished ? "RimWiki_Completed" : "RimWiki_NotCompleted").Translate();

    private void DrawDetailHeading(ref Vector2 cur, float width, string label)
    {
        Text.Font = GameFont.Small;
        GUI.color = new Color(.85f, .78f, .55f);
        Widgets.Label(new Rect(cur.x, cur.y, width, 24f), label);
        GUI.color = Color.white;
        cur.y += 22f;
    }

    private void DrawDetailRows(ref Vector2 cur, float width, List<DetailRow> rows)
    {
        foreach (DetailRow row in rows)
        {
            if (row.IsHeading) { DrawDetailHeading(ref cur, width, row.Label); continue; }
            if (row.LayoutWidth != width)
            {
                row.LayoutWidth = width;
                row.LayoutHeight = Mathf.Max(28f, Mathf.Max(Text.CalcHeight(row.Label ?? "", width * .38f - 12f),
                    Text.CalcHeight(row.Value ?? "", width * .62f - 12f)) + 8f);
            }
            Rect line = new(cur.x, cur.y, width, row.LayoutHeight);
            Widgets.DrawBoxSolid(line, new Color(.14f, .16f, .18f, .55f));
            GUI.color = row.Tint == Color.white && row.Link != null ? new Color(.55f, .81f, .88f) : row.Tint;
            Rect label = new(line.x + 6f, line.y + 4f, width * .38f - 12f, line.height - 8f);
            Widgets.Label(label, row.Label);
            GUI.color = Color.white;
            Widgets.Label(new Rect(line.x + width * .38f, line.y + 4f, width * .62f - 6f, line.height - 8f), row.Value);
            if (!row.Tooltip.NullOrEmpty()) TooltipHandler.TipRegion(line, row.Tooltip);
            if (row.Link != null)
            {
                Widgets.DrawHighlightIfMouseover(label);
                if (Widgets.ButtonInvisible(label))
                    PendingDefJump = row.Link.GetHelpDef();
            }
            cur.y += line.height + 1f;
        }
    }

    private ResearchPanel ResearchPanelFor(HelpDef help)
    {
        if (researchPanels.TryGetValue(help, out var panel)) return panel;
        List<DetailRow> rows = [];
        WikiResearchInfo info = help.ResearchInfo;
        // MaxBy keeps the first route when several routes require the same number of projects.
        IReadOnlyList<ResearchProjectDef> displayedRoute = info?.UnlockRoutes.MaxBy(route => route.Count) ?? [];
        if (help.keyDef is ResearchProjectDef research)
        {
            HashSet<ResearchProjectDef> seen = [research];
            foreach (var project in research.prerequisites ?? [])
                if (project != null && seen.Add(project))
                    rows.Add(ResearchRow(project));
            foreach (var project in research.hiddenPrerequisites ?? [])
                if (project != null && seen.Add(project))
                    rows.Add(ResearchRow(project, true));
        }
        else
        {
            foreach (var project in displayedRoute)
                rows.Add(ResearchRow(project));
        }
        if (researchPanels.Count >= 128) researchPanels.Clear();
        researchPanels[help] = panel = new ResearchPanel(rows, displayedRoute, info?.IsUnlocked == true);
        return panel;
    }

    private static DetailRow ResearchRow(ResearchProjectDef project, bool hidden = false)
    {
        bool known = Current.ProgramState == ProgramState.Playing && Find.ResearchManager != null;
        return new DetailRow(project.LabelCap, ResearchStatus(project) + (hidden ? " · " + "RimWiki_HiddenPrerequisite".Translate() : ""),
            project.description, project)
        { Tint = known && project.IsFinished ? new Color(.45f, .9f, .55f) : new Color(.9f, .72f, .38f) };
    }

    private static string TechprintStatus(ResearchProjectDef project)
    {
        if (project.TechprintCount <= 0) return null;
        if (Current.ProgramState != ProgramState.Playing || Find.ResearchManager == null)
            return "RimWiki_TechprintRequirementUnknown".Translate(project.TechprintCount);
        return "RimWiki_TechprintRequirement".Translate(project.TechprintsApplied, project.TechprintCount);
    }

    private void DrawResearchBanner(ref Vector2 cur, float width, HelpDef help)
    {
        if (help.ResearchInfo is not { HasResearchRequirement: true }) return;
        ResearchPanel panel = ResearchPanelFor(help);
        if (Time.realtimeSinceStartup >= panel.NextEligibilityCheck)
        {
            panel.NextEligibilityCheck = Time.realtimeSinceStartup + 1f;
            panel.Startable = !panel.Unlocked && Current.ProgramState == ProgramState.Playing && Find.ResearchManager != null
                ? panel.DisplayedRoute.FirstOrDefault(project => !project.IsFinished && project.CanStartNow)
                : null;
        }
        string techprintStatus = help.keyDef is ResearchProjectDef research ? TechprintStatus(research) : null;
        float labelWidth = width - (panel.Startable != null ? 154f : 24f);
        bool compact = !techprintStatus.NullOrEmpty() && labelWidth < 210f;
        float bannerHeight = techprintStatus.NullOrEmpty() ? 40f : compact ? 88f : 58f;
        Rect banner = new(cur.x, cur.y, width, bannerHeight);
        Color accent = panel.Unlocked ? new Color(.32f, .82f, .45f) : new Color(.95f, .64f, .22f);
        Widgets.DrawBoxSolid(banner, panel.Unlocked ? new Color(.12f, .28f, .17f, .92f) : new Color(.32f, .23f, .10f, .92f));
        GUI.color = accent;
        Widgets.DrawBox(banner);
        Widgets.DrawBoxSolid(new Rect(banner.x, banner.y, 4f, banner.height), accent);
        Text.Anchor = TextAnchor.MiddleLeft;
        float textWidth = compact ? width - 24f : labelWidth;
        Widgets.Label(new Rect(banner.x + 12f, banner.y, textWidth, 30f),
            (panel.Unlocked ? "RimWiki_ResearchUnlocked" : "RimWiki_ResearchLocked").Translate());
        if (!techprintStatus.NullOrEmpty())
            Widgets.Label(new Rect(banner.x + 12f, banner.y + 28f, textWidth, 24f), techprintStatus);
        GUI.color = Color.white;
        Text.Anchor = TextAnchor.UpperLeft;
        Rect startResearchRect = compact
            ? new Rect(banner.x + 12f, banner.y + 56f, 128f, 26f)
            : new Rect(banner.xMax - 136f, banner.y + 6f, 128f, 28f);
        if (panel.Startable != null && Find.ResearchManager != null &&
            Widgets.ButtonText(startResearchRect, "RimWiki_AddResearch".Translate()))
        {
            // Recheck live eligibility: navigation itself never starts research.
            if (panel.Startable.CanStartNow)
            {
                Find.ResearchManager.currentProj = panel.Startable;
                SoundDef.Named("ResearchStart").PlayOneShotOnCamera();
                TutorSystem.Notify_Event("StartResearchProject");
            }
            researchPanels.Clear();
        }
        cur.y += bannerHeight + 4f;
        if (help.keyDef is not ResearchProjectDef)
            DrawDetailRows(ref cur, width, panel.Rows);
    }

    private void DrawResearchPrerequisites(ref Vector2 cur, float width, ResearchProjectDef research)
    {
        var panel = ResearchPanelFor(SelectedHelpDef);
        if (panel.Rows.Count == 0) return;
        DrawDetailHeading(ref cur, width, "RimWiki_Prerequisites".Translate());
        DrawDetailRows(ref cur, width, panel.Rows);
        cur.y += ParagraphMargin;
    }
}
