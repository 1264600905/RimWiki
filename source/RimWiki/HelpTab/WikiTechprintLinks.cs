using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private static readonly Dictionary<ResearchProjectDef, List<ThingDef>> techprintsByResearch = [];
    private static readonly Dictionary<ThingDef, ResearchProjectDef> researchByTechprint = [];

    internal static void RebuildTechprintLinks()
    {
        techprintsByResearch.Clear();
        researchByTechprint.Clear();
        foreach (ThingDef thing in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            ResearchProjectDef project = thing.GetCompProperties<CompProperties_Techprint>()?.project;
            if (project == null) continue;
            if (!techprintsByResearch.TryGetValue(project, out List<ThingDef> blueprints))
                techprintsByResearch[project] = blueprints = [];
            blueprints.Add(thing);
            researchByTechprint.TryAdd(thing, project);
        }
    }

    private static bool TryGetTechprintProject(Def def, out ResearchProjectDef project)
    {
        project = def is ThingDef thing && researchByTechprint.TryGetValue(thing, out var value) ? value : null;
        return project != null;
    }

    private void DrawTechprintLinks(ref Vector2 cur, float width, HelpDef help)
    {
        if (help.keyDef is ResearchProjectDef project && techprintsByResearch.TryGetValue(project, out List<ThingDef> blueprints))
        {
            DrawDetailHeading(ref cur, width, "RimWiki_TechprintLinkTitle".Translate());
            DrawDetailRows(ref cur, width, blueprints.Where(thing => thing != null).Distinct()
                .Select(thing => new DetailRow(thing.LabelCap, "RimWiki_TechprintLinkTechprint".Translate(),
                    thing.description, thing)).ToList());
            cur.y += ParagraphMargin;
        }
        else if (TryGetTechprintProject(help.keyDef, out ResearchProjectDef linkedProject))
        {
            DrawDetailHeading(ref cur, width, "RimWiki_TechprintLinkTitle".Translate());
            DrawDetailRows(ref cur, width, [new DetailRow(linkedProject.LabelCap,
                "RimWiki_TechprintLinkTechprint".Translate(), linkedProject.description, linkedProject)]);
            cur.y += ParagraphMargin;
        }
    }
}
