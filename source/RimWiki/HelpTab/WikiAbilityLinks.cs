using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private enum AbilitySourceKind { Weapon, Apparel, PawnKind, Gene, Neurotrainer }
    private sealed record AbilitySource(Def Source, HelpDef Help, AbilitySourceKind Kind);
    private sealed record AbilityLink(HelpDef Target, string Label, string Subtitle, string Tooltip, Def Icon = null)
    {
        public float Width;
        public float Height;
    }

    private static readonly Dictionary<Def, List<Def>> abilitiesBySource = [];
    private static readonly Dictionary<Def, List<AbilitySource>> sourcesByAbility = [];
    private static readonly Dictionary<Def, HelpDef> abilityHelpByDef = [];
    private static readonly HashSet<string> abilityLinkWarnings = [];
    private readonly Dictionary<AbilityDef, string> abilityTooltips = [];
    private readonly Dictionary<HelpDef, List<AbilityLink>> grantedAbilityLinks = [];
    private readonly Dictionary<Def, List<AbilityLink>> abilitySourceLinks = [];

    internal static void RebuildAbilityLinks()
    {
        abilitiesBySource.Clear();
        sourcesByAbility.Clear();
        abilityHelpByDef.Clear();
        foreach (HelpDef help in DefDatabase<HelpDef>.AllDefsListForReading)
            if (help.keyDef != null && !help.IsActionVerb) abilityHelpByDef.TryAdd(help.keyDef, help);

        int vpeTrainerLinks = 0;
        void Add(Def source, AbilitySourceKind kind, IEnumerable<Def> abilities)
        {
            if (source == null || abilities == null) return;
            List<Def> valid = abilities.Where(ability => ability != null).Distinct().ToList();
            if (valid.Count == 0) return;
            if (abilitiesBySource.TryGetValue(source, out List<Def> existing))
                existing.AddRange(valid.Where(ability => !existing.Contains(ability)));
            else
            {
                abilitiesBySource[source] = valid;
            }
            if (!abilityHelpByDef.TryGetValue(source, out HelpDef sourceHelp)) return;
            foreach (Def ability in valid)
            {
                if (!sourcesByAbility.TryGetValue(ability, out List<AbilitySource> sources))
                    sourcesByAbility[ability] = sources = [];
                sources.Add(new AbilitySource(source, sourceHelp, kind));
                if (kind == AbilitySourceKind.Neurotrainer && WikiVpeCompatibility.IsPsycast(ability)) vpeTrainerLinks++;
            }
        }

        foreach (ThingDef thing in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            if (thing.IsWeapon)
                Add(thing, AbilitySourceKind.Weapon, thing.comps?.OfType<CompProperties_EquippableAbility>()
                    .Select(properties => properties.abilityDef));
            if (thing.apparel != null) Add(thing, AbilitySourceKind.Apparel, thing.apparel.abilities);
            // Neurotrainers are generated ThingDefs whose use-effect component carries
            // the exact AbilityDef granted when the item is consumed. Keep this path
            // independent from weapon/apparel links so dynamic or modded ThingDefs are
            // still safe when either comps or the ability reference is absent.
            Add(thing, AbilitySourceKind.Neurotrainer, thing.comps?.OfType<CompProperties_UseEffect_GainAbility>()
                .Where(properties => properties != null && properties.ability != null)
                .Select(properties => properties.ability));
            if (WikiVpeCompatibility.HasAbilities)
                Add(thing, AbilitySourceKind.Neurotrainer, WikiVpeCompatibility.TrainerAbilities(thing));
        }
        foreach (PawnKindDef kind in DefDatabase<PawnKindDef>.AllDefsListForReading)
            Add(kind, AbilitySourceKind.PawnKind, kind.abilities);
        foreach (GeneDef gene in DefDatabase<GeneDef>.AllDefsListForReading)
            Add(gene, AbilitySourceKind.Gene, gene.abilities);
        if (WikiVpeCompatibility.HasAbilities)
            Log.Message($"[RimWiki] VPE ability pages: {WikiVpeCompatibility.Abilities.Count(abilityHelpByDef.ContainsKey)}, trainer links: {vpeTrainerLinks}");

        foreach (List<AbilitySource> sources in sourcesByAbility.Values)
            sources.Sort((left, right) =>
            {
                int kind = left.Kind.CompareTo(right.Kind);
                int label = string.Compare(left.Help.label, right.Help.label, StringComparison.CurrentCultureIgnoreCase);
                return kind != 0 ? kind : label != 0 ? label : string.CompareOrdinal(left.Help.defName, right.Help.defName);
            });
    }

    private static void ReportAbilityLinkFailure(string key, Exception exception)
    {
        if (abilityLinkWarnings.Add(key)) Log.Warning($"[RimWiki] Ability link fallback {key}: {exception}");
    }

    private string AbilityTooltip(AbilityDef ability)
    {
        if (abilityTooltips.TryGetValue(ability, out string tooltip)) return tooltip;
        string vanilla;
        try { vanilla = ability.GetTooltip(); }
        catch (Exception exception)
        {
            ReportAbilityLinkFailure(ability.defName + "/tooltip", exception);
            vanilla = ability.LabelCap + "\n\n" + ability.description;
        }
        // Reuse the safe detail builder for cooldown, targets and effects absent from vanilla's summary.
        StringBuilder text = new(vanilla);
        foreach (DetailRow row in AbilityDetailsFor(ability))
            text.Append('\n').Append(row.IsHeading ? "\n" + row.Label : row.Label + ": " + row.Value);
        tooltip = text.ToString();
        if (abilityTooltips.Count >= 128) abilityTooltips.Clear();
        return abilityTooltips[ability] = tooltip;
    }

    private List<AbilityLink> MakeAbilityLinks(IEnumerable<Def> abilities)
    {
        List<AbilityLink> links = [];
        foreach (Def ability in abilities.Where(ability => ability != null).Distinct()
                     .OrderBy(ability => (ability as AbilityDef)?.displayOrder ?? 0).ThenBy(ability => ability.label, StringComparer.CurrentCultureIgnoreCase)
                     .ThenBy(ability => ability.defName, StringComparer.Ordinal))
        {
            if (!abilityHelpByDef.TryGetValue(ability, out HelpDef target)) continue;
            links.Add(new AbilityLink(target, ability.LabelCap, ability.modContentPack?.Name ?? "RimWiki_Core".Translate().ToString(),
                ability is AbilityDef vanilla ? AbilityTooltip(vanilla) : VpeAbilityTooltip(ability), ability));
        }
        return links;
    }

    private List<AbilityLink> GrantedAbilitiesFor(HelpDef help)
    {
        if (grantedAbilityLinks.TryGetValue(help, out var links)) return links;
        IEnumerable<Def> abilities = [];
        if (help.keyDef != null && abilitiesBySource.TryGetValue(help.keyDef, out var direct)) abilities = direct;
        else if (help.keyDef is XenotypeDef xenotype)
            abilities = (xenotype.genes ?? []).Where(gene => gene != null).SelectMany(gene => gene.abilities ?? []);
        else if (help.IsGeneCollection)
            abilities = cachedIndexedGenes.SelectMany(gene => gene.abilities ?? []);
        links = MakeAbilityLinks(abilities);
        if (grantedAbilityLinks.Count >= 128) grantedAbilityLinks.Clear();
        return grantedAbilityLinks[help] = links;
    }

    private void RefreshThingAbilities(ThingView view, bool force)
    {
        if (view.Inner is not Apparel && !view.Inner.def.IsWeapon) return;
        try
        {
            // At most once per second via RefreshThingView, never per UI event. These getters
            // are the vanilla read paths; no equipping, casting, Pawn generation or callbacks.
            IEnumerable<Ability> actual = view.Inner is Apparel apparel ? apparel.AllAbilitiesForReading :
                view.Inner.TryGetComp<CompEquippableAbility>() is { } comp ? [comp.AbilityForReading] : [];
            List<AbilityDef> defs = actual.Where(ability => ability?.def != null).Select(ability => ability.def).Distinct().ToList();
            if (!force && view.AbilityDefs.SequenceEqual(defs)) return;
            view.AbilityDefs = defs;
            view.AbilityLinks = MakeAbilityLinks(defs);
        }
        catch (Exception exception)
        {
            ReportAbilityLinkFailure(view.Inner.def.defName + "/actual", exception);
            view.AbilityLinks = null; // Fall back to configured abilities if a mod's getter fails.
        }
    }

    private void DrawGrantedAbilities(ref Vector2 cur, float width, HelpDef help)
    {
        List<AbilityLink> links = IsThingView && thingView.AbilityLinks != null
            ? thingView.AbilityLinks : GrantedAbilitiesFor(help);
        if (links.Count == 0) return;
        DrawDetailHeading(ref cur, width, "RimWiki_SkillAbilities".Translate());
        DrawAbilityLinkButtons(ref cur, width, links);
    }

    private void DrawAbilitySources(ref Vector2 cur, float width, Def ability)
    {
        if (!sourcesByAbility.TryGetValue(ability, out var sources) || sources.Count == 0) return;
        if (!abilitySourceLinks.TryGetValue(ability, out var links))
        {
            links = [];
            foreach (AbilitySource source in sources)
                links.Add(new AbilityLink(source.Help, source.Help.LabelCap,
                    SourceKindLabel(source.Kind) + " · " + (source.Source.modContentPack?.Name ?? "RimWiki_Core".Translate().ToString()), source.Source.description));
            if (abilitySourceLinks.Count >= 128) abilitySourceLinks.Clear();
            abilitySourceLinks[ability] = links;
        }
        DrawDetailHeading(ref cur, width, "RimWiki_AbilitySources".Translate());
        DrawAbilityLinkButtons(ref cur, width, links);
    }

    private void DrawAbilityLinkButtons(ref Vector2 cur, float width, List<AbilityLink> links)
    {
        foreach (AbilityLink link in links)
        {
            Texture2D vpeIcon = WikiVpeCompatibility.Icon(link.Icon);
            bool hasVanillaIcon = link.Icon is AbilityDef vanilla && HasAbilityIcon(vanilla);
            float iconWidth = hasVanillaIcon || vpeIcon != null ? 38f : 0f;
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
            Rect iconRect = new(button.x + 4f, button.y + 4f, 32f, 32f);
            if (hasVanillaIcon) DrawAbilityIcon(iconRect, (AbilityDef)link.Icon);
            else if (vpeIcon != null) GUI.DrawTexture(iconRect, vpeIcon, ScaleMode.ScaleToFit);
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = new Color(.55f, .81f, .88f);
            Widgets.Label(new Rect(button.x + iconWidth + 6f, button.y + 4f, width * .62f - iconWidth - 12f, button.height - 8f), link.Label);
            GUI.color = new Color(.72f, .75f, .77f);
            Widgets.Label(new Rect(button.x + width * .62f, button.y + 4f, width * .38f - 6f, button.height - 8f), link.Subtitle);
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            if (!link.Tooltip.NullOrEmpty()) TooltipHandler.TipRegion(button, link.Tooltip);
            if (draggingProgressRow == null && Widgets.ButtonInvisible(button)) QueueJump(link.Target);
            cur.y += button.height + 4f;
        }
        cur.y += ParagraphMargin;
    }

    private static string SourceKindLabel(AbilitySourceKind kind) => kind switch
    {
        AbilitySourceKind.Weapon => "RimWiki_AbilitySourceWeapons".Translate(),
        AbilitySourceKind.Apparel => "RimWiki_AbilitySourceApparel".Translate(),
        AbilitySourceKind.PawnKind => "RimWiki_AbilitySourcePawnKinds".Translate(),
        AbilitySourceKind.Gene => "RimWiki_AbilitySourceGenes".Translate(),
        _ => "RimWiki_AbilitySourceNeurotrainers".Translate()
    };
}
