using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private const int InlineAmmoWeaponCount = 5;
    private const float CombatExtendedLinkHeight = 36f;
    private readonly Dictionary<ThingDef, List<HelpDef>> combatExtendedAmmoTargets = [];

    private void DrawCombatExtendedAmmoLinks(ref Vector2 cur, float width, ThingDef thing, WikiCombatExtended ce)
    {
        ThingDef gun = thing.building?.turretGunDef ?? thing;
        ThingDef ammo = ce.DefaultAmmoFor(gun)?.Ammo;
        if (ammo?.GetHelpDef() is { } ammoHelp)
        {
            DrawDetailHeading(ref cur, width, "RimWiki_CEStandardAmmo".Translate());
            if (DrawCombatExtendedLink(ref cur, width, ammoHelp) && draggingProgressRow == null)
                QueueJump(ammoHelp);
            cur.y += ParagraphMargin;
        }

        IReadOnlyList<ThingDef> weapons = ce.WeaponsUsing(thing);
        if (weapons == null) return;
        if (!combatExtendedAmmoTargets.TryGetValue(thing, out List<HelpDef> targets))
        {
            targets = weapons.Select(weapon => weapon.GetHelpDef()).OfType<HelpDef>()
                .Distinct()
                .OrderBy(help => help.LabelCap.ToString(), StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(help => help.keyDef.defName, StringComparer.Ordinal).ToList();
            combatExtendedAmmoTargets.Add(thing, targets);
        }
        if (targets.Count == 0) return;

        DrawDetailHeading(ref cur, width, "RimWiki_CEAmmoWeapons".Translate(targets.Count));
        foreach (HelpDef target in targets.Take(InlineAmmoWeaponCount))
            if (DrawCombatExtendedLink(ref cur, width, target) && draggingProgressRow == null)
                QueueJump(target);
        if (targets.Count > InlineAmmoWeaponCount)
        {
            string allWeaponsLabel = "RimWiki_CEAllAmmoWeapons".Translate();
            float buttonWidth = Mathf.Min(width, Text.CalcSize(allWeaponsLabel).x + 24f);
            if (Widgets.ButtonText(new Rect(cur.x, cur.y + 2f, buttonWidth, 28f), allWeaponsLabel) &&
                draggingProgressRow == null)
                Find.WindowStack.Add(new AmmoWeaponsWindow(thing, targets, QueueJump));
            cur.y += 32f;
        }
        cur.y += ParagraphMargin;
    }

    private static bool DrawCombatExtendedLink(ref Vector2 cur, float width, HelpDef target)
    {
        Rect row = new(cur.x, cur.y, width, CombatExtendedLinkHeight - 3f);
        cur.y += CombatExtendedLinkHeight;
        Widgets.DrawBoxSolid(row, new Color(.14f, .18f, .20f, .8f));
        Widgets.DrawHighlightIfMouseover(row);

        Rect icon = new(row.x + 5f, row.y + 3f, 27f, 27f);
        target.keyDef.DrawColouredIcon(icon);

        Color previousColor = GUI.color;
        TextAnchor previousAnchor = Text.Anchor;
        bool previousWordWrap = Text.WordWrap;
        Text.Anchor = TextAnchor.MiddleLeft;
        Text.WordWrap = false;
        GUI.color = new Color(.55f, .81f, .88f);
        string label = target.LabelCap;
        Widgets.Label(new Rect(icon.xMax + 7f, row.y, Mathf.Max(0f, row.width - 62f), row.height), label);
        GUI.color = previousColor;
        Text.Anchor = previousAnchor;
        Text.WordWrap = previousWordWrap;

        GUI.DrawTexture(new Rect(row.xMax - 17f, row.center.y - 5f, 10f, 10f),
            ResourceBank.Icon.HelpMenuArrowRight, ScaleMode.ScaleToFit);
        TooltipHandler.TipRegion(row, label);
        return Widgets.ButtonInvisible(row);
    }

    private static bool AddCombatExtendedRangedRows(List<PreviewStatRow> rows, ThingDef weapon,
        StatRequest request, WikiCombatExtended ce)
    {
        WikiCombatExtended.AmmoLink standard = ce.DefaultAmmoFor(weapon);
        ThingDef projectile = standard?.Projectile ?? WikiCombatExtended.PrimaryVerb(weapon)?.defaultProjectile;
        if (!ce.TryReadProjectile(projectile?.projectile, request, out float? sharp, out float? blunt))
            return false;

        string tooltip = standard?.Ammo.LabelCap.ToString();
        AddCombatExtendedPenetrationRow(rows, "ce:ranged:sharp", "RimWiki_CERangedSharp", sharp, "CE_mmRHA", tooltip);
        AddCombatExtendedPenetrationRow(rows, "ce:ranged:blunt", "RimWiki_CERangedBlunt", blunt, "CE_MPa", tooltip);
        return true;
    }

    private static bool AddCombatExtendedMeleeRows(List<PreviewStatRow> rows, ThingDef weapon,
        StatRequest request, StatDrawEntry entry, WikiCombatExtended ce)
    {
        if (!ce.TryReadMelee(weapon, entry.stat.Worker, request, out float sharp, out float blunt)) return false;

        AddCombatExtendedPenetrationRow(rows, "ce:melee:sharp", "RimWiki_CEMeleeSharp", sharp, "CE_mmRHA");
        AddCombatExtendedPenetrationRow(rows, "ce:melee:blunt", "RimWiki_CEMeleeBlunt", blunt, "CE_MPa");
        return true;
    }

    private static void AddCombatExtendedPenetrationRow(List<PreviewStatRow> rows, string id, string label,
        float? value, string unit, string tooltip = null)
    {
        if (value is not float penetration || !float.IsFinite(penetration) || penetration < 0f) return;

        string valueLabel = $"{penetration:0.##} {unit.Translate()}";
        rows.Add(new PreviewStatRow(id, label.Translate(), valueLabel,
            ProgressRatio(penetration, WikiCombatExtended.PenetrationScale), false)
        {
            WideValue = true,
            Tooltip = tooltip == null ? valueLabel : $"{valueLabel}\n{tooltip}"
        });
    }

    private static bool IsCombatExtendedApparelArmor(StatDef stat, BuildableDef buildable) =>
        buildable is ThingDef { IsApparel: true } && stat?.defName is ("ArmorRating_Sharp" or "ArmorRating_Blunt") &&
        WikiCombatExtended.Active != null;

    private static void FormatCombatExtendedArmor(StatDef stat, float value, ref string label, out string tooltip)
    {
        string unit = (stat.defName == "ArmorRating_Sharp" ? "CE_mmRHA" : "CE_MPa").Translate();
        // Some CE reports contain a bare number or range without a unit.
        string trimmed = label.TrimEnd();
        if (trimmed.Length > 0 && char.IsDigit(trimmed[^1])) label = $"{trimmed} {unit}";
        tooltip = label + "\n" + "RimWiki_CEBaseArmor".Translate($"{value:0.##} {unit}");
    }

    private sealed class AmmoWeaponsWindow : Window
    {
        private readonly ThingDef ammo;
        private readonly List<HelpDef> weapons;
        private readonly Action<HelpDef> navigate;
        private List<HelpDef> filtered;
        private string query = string.Empty;
        private Vector2 scroll;

        public override Vector2 InitialSize => new(Mathf.Min(510f, UI.screenWidth - 32f),
            Mathf.Min(520f, UI.screenHeight - 32f));

        internal AmmoWeaponsWindow(ThingDef ammo, List<HelpDef> weapons, Action<HelpDef> navigate)
        {
            this.ammo = ammo;
            this.weapons = filtered = weapons;
            this.navigate = navigate;
            doCloseX = true;
            closeOnCancel = true;
            closeOnClickedOutside = true;
            absorbInputAroundWindow = true;
        }

        public override void DoWindowContents(Rect inRect)
        {
            ammo.DrawColouredIcon(new Rect(0f, 0f, 26f, 26f));
            Widgets.Label(new Rect(32f, 0f, inRect.width - 56f, 26f), ammo.LabelCap);
            Rect search = new(0f, 30f, inRect.width, 28f);
            string text = Widgets.TextField(search, query);
            if (text != query)
            {
                query = text;
                string term = query.Trim();
                filtered = weapons.Where(help => PinyinSearch.Matches(help.LabelCap, term) ||
                    help.keyDef.defName.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
                scroll = Vector2.zero;
            }
            TooltipHandler.TipRegion(search, "RimWiki_CESearchWeapons".Translate());
            Widgets.Label(new Rect(0f, 62f, inRect.width, 24f), "RimWiki_CEAmmoWeapons".Translate(filtered.Count));

            Rect viewport = new(0f, 88f, inRect.width, Mathf.Max(0f, inRect.height - 88f));
            Rect content = new(0f, 0f, viewport.width - 16f, filtered.Count * CombatExtendedLinkHeight);
            HelpDef selected = null;
            Widgets.BeginScrollView(viewport, ref scroll, content);
            int first = Mathf.Clamp(Mathf.FloorToInt(scroll.y / CombatExtendedLinkHeight), 0, filtered.Count);
            int last = Mathf.Min(filtered.Count, Mathf.CeilToInt((scroll.y + viewport.height) / CombatExtendedLinkHeight));
            Vector2 cur = new(0f, first * CombatExtendedLinkHeight);
            for (int index = first; index < last; index++)
                if (DrawCombatExtendedLink(ref cur, content.width, filtered[index]))
                    selected = filtered[index];
            Widgets.EndScrollView();

            if (selected == null) return;
            Close();
            navigate(selected);
        }
    }
}
