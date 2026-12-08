using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private readonly Dictionary<ThingDef, string> weaponTraitReports = [];
    private readonly HashSet<string> weaponReportWarnings = [];

    private string WeaponReport(ThingDef def, IEnumerable<WeaponTraitDef> traits, bool persona)
    {
        var list = traits?.Where(t => t != null).Distinct().ToList() ?? [];
        if (list.Count == 0) return "";
        try
        {
            // No ThingMaker, initialization, random generation, Setup or equipment callbacks.
            ThingWithComps parent = new() { def = def };
            IEnumerable<StatDrawEntry> entries;
            string labelKey;
            if (persona)
            {
                // Vanilla's persona report also enumerates faction title requirements.
                // Its textual branch is reproduced exactly when no faction context exists.
                if (Find.FactionManager == null)
                    return "Stat_Thing_PersonaWeaponTrait_Desc".Translate() + "\n\n" +
                        string.Join("\n\n", list.Select(t => t.LabelCap + ": " + t.description));
                CompBladelinkWeapon comp = new() { parent = parent };
                comp.TraitsListForReading.AddRange(list);
                entries = comp.SpecialDisplayStats();
                labelKey = "Stat_Thing_PersonaWeaponTrait_Label";
            }
            else
            {
                CompUniqueWeapon comp = new() { parent = parent };
                comp.TraitsListForReading.AddRange(list);
                entries = comp.SpecialDisplayStats();
                labelKey = "Stat_ThingUniqueWeaponTrait_Label";
            }
            return entries.FirstOrDefault(e => e.LabelCap == labelKey.Translate().CapitalizeFirst())
                ?.GetExplanationText(default) ?? "";
        }
        catch (Exception exception)
        {
            string key = def.defName + "/" + persona;
            if (weaponReportWarnings.Add(key)) Log.Warning($"[RimWiki] Weapon report fallback {key}: {exception}");
            return string.Join("\n\n", list.Select(t => t.LabelCap + ": " + t.description));
        }
    }

    private static bool HasWeaponComp<T>(ThingDef def) where T : ThingComp =>
        def.comps?.Any(p => p?.compClass != null && typeof(T).IsAssignableFrom(p.compClass)) == true;

    private string AllWeaponReports(ThingDef def)
    {
        if (weaponTraitReports.TryGetValue(def, out string text)) return text;
        List<string> reports = [];
        if (HasWeaponComp<CompUniqueWeapon>(def))
        {
            var categories = def.comps.OfType<CompProperties_UniqueWeapon>()
                .SelectMany(p => p.weaponCategories ?? []).ToHashSet();
            reports.Add(WeaponReport(def, DefDatabase<WeaponTraitDef>.AllDefsListForReading
                .Where(t => t.commonality > 0f && categories.Contains(t.weaponCategory)), false));
        }
        if (HasWeaponComp<CompBladelinkWeapon>(def))
            reports.Add(WeaponReport(def, DefDatabase<WeaponTraitDef>.AllDefsListForReading
                .Where(t => t.commonality > 0f && t.weaponCategory == WeaponCategoryDefOf.BladeLink), true));
        if (weaponTraitReports.Count >= 128) weaponTraitReports.Clear();
        return weaponTraitReports[def] = string.Join("\n\n", reports.Where(r => !r.NullOrEmpty()));
    }

    private void DrawWeaponTraits(ref Vector2 cur, float width, ThingDef def)
    {
        if (!def.IsWeapon) return;
        if (IsThingView && thingView.HasWeaponTraits)
        {
            DrawDetailHeading(ref cur, width, "RimWiki_CurrentWeaponTraits".Translate());
            DrawCachedText(ref cur, width, thingView.Report.NullOrEmpty()
                ? "RimWiki_NoCurrentWeaponTraits".Translate() : thingView.Report);
            cur.y += 14f;
        }
        string report = AllWeaponReports(def);
        if (report.NullOrEmpty()) return;
        DrawDetailHeading(ref cur, width, "RimWiki_AllWeaponTraits".Translate());
        DrawCachedText(ref cur, width, "RimWiki_WeaponTraitsTextOnly".Translate());
        cur.y += 10f;
        DrawCachedText(ref cur, width, report);
        cur.y += 14f;
    }
}
