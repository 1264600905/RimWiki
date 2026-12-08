using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimWiki;

internal static class WikiWeaponClassification
{
    internal static readonly HashSet<ThingDef> TurretBuildings = [];
    internal static readonly HashSet<ThingDef> TurretGuns = [];

    internal static void Rebuild()
    {
        TurretBuildings.Clear();
        TurretGuns.Clear();
        foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            ThingDef gun = def.building?.turretGunDef;
            bool turret = gun != null || def.thingClass != null && typeof(Building_TurretGun).IsAssignableFrom(def.thingClass);
            if (!turret) continue;
            TurretBuildings.Add(def);
            if (gun != null) TurretGuns.Add(gun);
            else if (Prefs.DevMode)
                Log.WarningOnce($"[RimWiki] Turret {def.defName} has no turretGunDef; listed in Other.",
                    GenText.StableStringHash("RimWiki:Turret:" + def.defName));
        }
    }

    internal static bool IsTurret(ThingDef def) => TurretBuildings.Contains(def) || TurretGuns.Contains(def);
}
