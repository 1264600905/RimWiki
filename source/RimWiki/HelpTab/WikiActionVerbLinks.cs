using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private sealed record ActionVerbLink(HelpDef Target, string Label, string Subtitle, string Tooltip, Texture2D Icon)
    {
        public float Width;
        public float Height;
    }

    private static readonly Dictionary<ThingDef, List<HelpDef>> actionPagesBySource = [];
    private readonly Dictionary<HelpDef, List<ActionVerbLink>> actionLinks = [];
    private readonly HashSet<string> actionLinkWarnings = [];

    internal static void RebuildActionVerbLinks()
    {
        actionPagesBySource.Clear();
        foreach (HelpDef help in DefDatabase<HelpDef>.AllDefsListForReading.Where(help => help.IsActionVerb && help.ActionSourceDef != null))
        {
            if (!actionPagesBySource.TryGetValue(help.ActionSourceDef, out List<HelpDef> pages))
                actionPagesBySource[help.ActionSourceDef] = pages = [];
            pages.Add(help);
        }
        foreach (List<HelpDef> pages in actionPagesBySource.Values)
            pages.Sort((left, right) => string.Compare(left.LabelCap, right.LabelCap, StringComparison.CurrentCultureIgnoreCase));
    }

    private List<ActionVerbLink> ActionLinksFor(HelpDef help)
    {
        if (actionLinks.TryGetValue(help, out List<ActionVerbLink> links)) return links;
        links = [];
        if (help.IsActionVerb && help.ActionSourceDef?.GetHelpDef() is { } sourceHelp)
        {
            links.Add(new ActionVerbLink(sourceHelp, sourceHelp.LabelCap,
                help.ActionSourceDef.modContentPack?.Name ?? "RimWiki_Core".Translate().ToString(), help.ActionSourceDef.description,
                help.ActionSourceDef.uiIcon));
        }
        else if (help.keyDef is ThingDef source && actionPagesBySource.TryGetValue(source, out List<HelpDef> pages))
        {
            foreach (HelpDef page in pages)
            {
                ActionDetails details = ActionDetailsFor(page);
                links.Add(new ActionVerbLink(page, page.LabelCap,
                    source.modContentPack?.Name ?? "RimWiki_Core".Translate().ToString(), details.Tooltip, details.Icon));
            }
        }
        if (actionLinks.Count >= 128) actionLinks.Clear();
        return actionLinks[help] = links;
    }

    private void DrawActionVerbLinks(ref Vector2 cur, float width, HelpDef help)
    {
        List<ActionVerbLink> links = ActionLinksFor(help);
        if (links.Count == 0) return;
        DrawDetailHeading(ref cur, width, (help.IsActionVerb ? "RimWiki_ActionSource" : "RimWiki_ActionAbilities").Translate());
        if (!help.IsActionVerb && IsThingView && thingView.ActionChargeRows.Count > 0)
            DrawDetailRows(ref cur, width, thingView.ActionChargeRows);
        foreach (ActionVerbLink link in links)
        {
            float iconWidth = link.Icon != null && link.Icon != BaseContent.BadTex ? 38f : 0f;
            if (link.Width != width)
            {
                link.Width = width;
                link.Height = Mathf.Max(40f, Mathf.Max(Text.CalcHeight(link.Label, Mathf.Max(40f, width * .62f - iconWidth - 12f)),
                    Text.CalcHeight(link.Subtitle, Mathf.Max(40f, width * .38f - 6f))) + 12f);
            }
            Rect button = new(cur.x, cur.y, width, link.Height);
            Widgets.DrawBoxSolid(button, new Color(.14f, .18f, .20f, .8f));
            GUI.color = new Color(.32f, .42f, .46f, .8f);
            Widgets.DrawBox(button);
            GUI.color = Color.white;
            Widgets.DrawHighlightIfMouseover(button);
            if (iconWidth > 0f) GUI.DrawTexture(new Rect(button.x + 4f, button.y + 4f, 32f, 32f), link.Icon, ScaleMode.ScaleToFit);
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = new Color(.55f, .81f, .88f);
            Widgets.Label(new Rect(button.x + iconWidth + 6f, button.y + 4f, width * .62f - iconWidth - 12f, button.height - 8f), link.Label);
            GUI.color = new Color(.72f, .75f, .77f);
            Widgets.Label(new Rect(button.x + width * .62f, button.y + 4f, width * .38f - 6f, button.height - 8f), link.Subtitle);
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            if (!link.Tooltip.NullOrEmpty()) TooltipHandler.TipRegion(button, link.Tooltip);
            if (draggingProgressRow == null && Widgets.ButtonInvisible(button))
            {
                if (link.Target.IsActionVerb) PrepareActionThingJump(link.Target);
                QueueJump(link.Target);
            }
            cur.y += button.height + 4f;
        }
        cur.y += ParagraphMargin;
    }
}
