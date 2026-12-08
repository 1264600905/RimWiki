using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace RimWiki;

internal sealed class WikiCombatExtended
{
    private const string PackageId = "ceteam.combatextended";
    internal const float PenetrationScale = 20f;

    internal sealed record AmmoLink(ThingDef Ammo, ThingDef Projectile);
    private sealed record AmmoIndex(
        Dictionary<ThingDef, AmmoLink> DefaultAmmo, Dictionary<ThingDef, List<ThingDef>> WeaponsByAmmo);

    private static readonly Lazy<WikiCombatExtended> compatibility = new(Bind);
    internal static WikiCombatExtended Active => compatibility.Value;

    private readonly Type ammoUserType;
    private readonly FieldInfo ammoSet;
    private readonly FieldInfo ammoTypes;
    private readonly FieldInfo linkedAmmo;
    private readonly FieldInfo linkedProjectile;
    private readonly FieldInfo mortarAmmoSet;
    private readonly FieldInfo settings;
    private readonly PropertyInfo enableAmmo;
    private readonly Type projectileType;
    private readonly FieldInfo projectileSharp;
    private readonly FieldInfo projectileBlunt;
    private readonly Func<ProjectileProperties, float> explosionPenetration;
    private readonly Type meleeWorkerType;
    private readonly Type toolType;
    private readonly FieldInfo toolSharp;
    private readonly FieldInfo toolBlunt;
    private readonly MethodInfo meleePenetrationFactor;
    private readonly MethodInfo meleeSkillFactor;
    private readonly MethodInfo meleeOtherFactors;
    private AmmoIndex ammoIndex;
    private bool? ammoEnabled;

    private WikiCombatExtended(Assembly assembly)
    {
        Type GetType(string name) => assembly.GetType("CombatExtended." + name);

        ammoUserType = GetType("CompProperties_AmmoUser");
        ammoSet = ammoUserType?.GetField("ammoSet");
        ammoTypes = ammoSet?.FieldType.GetField("ammoTypes");
        mortarAmmoSet = ammoSet?.FieldType.GetField("isMortarAmmoSet");
        Type link = GetType("AmmoLink");
        linkedAmmo = link?.GetField("ammo");
        linkedProjectile = link?.GetField("projectile");
        settings = GetType("Controller")?.GetField("settings");
        enableAmmo = settings?.FieldType.GetProperty("EnableAmmoSystem");

        projectileType = GetType("ProjectilePropertiesCE");
        projectileSharp = projectileType?.GetField("armorPenetrationSharp");
        projectileBlunt = projectileType?.GetField("armorPenetrationBlunt");
        explosionPenetration = GetType("AmmoUtility")?
            .GetMethod("GetExplosionArmorPenetration", [typeof(ProjectileProperties)])?
            .CreateDelegate<Func<ProjectileProperties, float>>();

        meleeWorkerType = GetType("StatWorker_MeleeArmorPenetration");
        toolType = GetType("ToolCE");
        toolSharp = toolType?.GetField("armorPenetrationSharp");
        toolBlunt = toolType?.GetField("armorPenetrationBlunt");
        const BindingFlags InstancePrivate = BindingFlags.Instance | BindingFlags.NonPublic;
        meleePenetrationFactor = meleeWorkerType?.GetMethod("GetPenetrationFactor", InstancePrivate);
        meleeSkillFactor = meleeWorkerType?.GetMethod("GetSkillFactor", InstancePrivate);
        meleeOtherFactors = meleeWorkerType?.GetMethod("GetOtherFactors", InstancePrivate);
    }

    private static WikiCombatExtended Bind()
    {
        ModContentPack mod = LoadedModManager.RunningModsListForReading.FirstOrDefault(pack =>
            string.Equals(pack.PackageIdPlayerFacing, PackageId, StringComparison.OrdinalIgnoreCase));
        if (mod == null) return null;

        try
        {
            Assembly assembly = mod.assemblies.loadedAssemblies.FirstOrDefault(candidate =>
                candidate.GetType("CombatExtended.ProjectilePropertiesCE") != null);
            if (assembly != null) return new WikiCombatExtended(assembly);
        }
        catch (Exception exception)
        {
            Log.Warning($"[RimWiki] Combat Extended compatibility binding failed: {exception}");
            return null;
        }

        Log.Warning("[RimWiki] Combat Extended is active but its compatibility assembly could not be found.");
        return null;
    }

    // CE can rewrite ammo links during loading and can toggle the ammo system from its settings.
    internal void RefreshAmmoSetting()
    {
        object currentSettings = settings?.GetValue(null);
        bool enabled = currentSettings == null || enableAmmo?.GetValue(currentSettings) is not false;
        if (enabled == ammoEnabled) return;
        ammoEnabled = enabled;
        ammoIndex = null;
    }

    internal static void InvalidateAmmoRelations()
    {
        if (compatibility.IsValueCreated && compatibility.Value is { } ce) ce.ammoIndex = null;
    }

    internal AmmoLink DefaultAmmoFor(ThingDef weapon) =>
        (ammoIndex ??= BuildAmmoIndex()).DefaultAmmo.GetValueOrDefault(weapon);

    internal IReadOnlyList<ThingDef> WeaponsUsing(ThingDef ammo) =>
        (ammoIndex ??= BuildAmmoIndex()).WeaponsByAmmo.GetValueOrDefault(ammo);

    private AmmoIndex BuildAmmoIndex()
    {
        AmmoIndex result = new([], []);
        if (ammoUserType == null || ammoSet == null || ammoTypes == null ||
            linkedAmmo == null || linkedProjectile == null) return result;

        try
        {
            var defs = DefDatabase<ThingDef>.AllDefsListForReading;
            var documented = DefDatabase<HelpDef>.AllDefsListForReading
                .Where(help => !help.IsActionVerb && help.keyDef is ThingDef)
                .Select(help => (ThingDef)help.keyDef).ToHashSet();
            var turretsByGun = defs.Where(def => def?.building?.turretGunDef != null && documented.Contains(def))
                .ToLookup(def => def.building.turretGunDef);

            foreach (ThingDef weapon in defs)
            {
                if (weapon == null) continue;
                try
                {
                    AddWeaponAmmoRelations(weapon, turretsByGun, documented, result);
                }
                catch (Exception exception)
                {
                    string package = weapon.modContentPack?.PackageId;
                    Log.WarningOnce($"[RimWiki] Could not read Combat Extended ammo for {weapon.defName} " +
                        $"(mod={package}): {exception}",
                        GenText.StableStringHash($"RimWiki:CE:Ammo:{package}:{weapon.defName}"));
                }
            }
        }
        catch (Exception exception)
        {
            Log.WarningOnce($"[RimWiki] Combat Extended ammo relations could not be read: {exception}",
                GenText.StableStringHash("RimWiki:CE:AmmoIndex"));
        }

        return result;
    }

    private void AddWeaponAmmoRelations(ThingDef weapon, ILookup<ThingDef, ThingDef> turretsByGun,
        HashSet<ThingDef> documented, AmmoIndex result)
    {
        if (!weapon.IsRangedWeapon && !turretsByGun.Contains(weapon)) return;
        CompProperties comp = weapon.comps?.FirstOrDefault(ammoUserType.IsInstanceOfType);
        object set = comp == null ? null : ammoSet.GetValue(comp);
        if (set == null || ammoEnabled == false && mortarAmmoSet?.GetValue(set) is not true ||
            ammoTypes.GetValue(set) is not IList links) return;

        ThingDef defaultProjectile = PrimaryVerb(weapon)?.defaultProjectile;
        ThingDef[] targets = turretsByGun[weapon].ToArray();
        if (targets.Length == 0 && documented.Contains(weapon)) targets = [weapon];

        AmmoLink first = null;
        AmmoLink matchingDefault = null;
        bool ambiguousDefault = false;
        HashSet<ThingDef> seenAmmo = [];
        for (int index = 0; index < links.Count; index++)
        {
            object link = links[index];
            if (link == null || linkedAmmo.GetValue(link) is not ThingDef ammo ||
                linkedProjectile.GetValue(link) is not ThingDef { projectile: not null } projectile) continue;

            if (index == 0) first = new AmmoLink(ammo, projectile);
            if (projectile == defaultProjectile)
            {
                if (matchingDefault == null) matchingDefault = new AmmoLink(ammo, projectile);
                else if (matchingDefault.Ammo != ammo) ambiguousDefault = true;
            }
            if (targets.Length > 0 && documented.Contains(ammo)) seenAmmo.Add(ammo);
        }

        // Publish both directions only after all of this weapon's reflected data has been read.
        AmmoLink standard = ambiguousDefault ? first : matchingDefault ?? first;
        if (standard != null) result.DefaultAmmo.Add(weapon, standard);
        foreach (ThingDef ammo in seenAmmo)
        {
            if (!result.WeaponsByAmmo.TryGetValue(ammo, out List<ThingDef> weapons))
                result.WeaponsByAmmo[ammo] = weapons = [];
            weapons.AddRange(targets);
        }
    }

    internal static VerbProperties PrimaryVerb(ThingDef weapon) =>
        weapon.Verbs?.FirstOrDefault(verb => verb?.isPrimary == true)
        ?? weapon.Verbs?.FirstOrDefault(verb => verb?.defaultProjectile != null);

    internal bool TryReadProjectile(ProjectileProperties projectile, StatRequest request,
        out float? sharp, out float? blunt)
    {
        sharp = blunt = null;
        if (projectile == null || projectileType?.IsInstanceOfType(projectile) != true) return false;

        if (projectile.damageDef is not { } damage || damage.armorCategory?.defName is "Heat" or "Electric" ||
            damage == DamageDefOf.Stun || damage == DamageDefOf.Extinguish || damage == DamageDefOf.Smoke ||
            projectile.GetDamageAmount(request.Thing) == 0) return true;

        if (projectile.explosionRadius > 0f)
        {
            blunt = explosionPenetration?.Invoke(projectile);
            return true;
        }

        float multiplier = StatDefOf.RangedWeapon_ArmorPenetrationMultiplier.Worker.GetValue(request);
        if (projectileSharp?.GetValue(projectile) is float sharpBase) sharp = sharpBase * multiplier;
        if (projectileBlunt?.GetValue(projectile) is float bluntBase) blunt = bluntBase * multiplier;
        return true;
    }

    internal bool TryReadMelee(ThingDef weapon, StatWorker worker, StatRequest request, out float sharp, out float blunt)
    {
        sharp = blunt = 0f;
        if (meleeWorkerType?.IsInstanceOfType(worker) != true || toolType == null || toolSharp == null ||
            toolBlunt == null || meleePenetrationFactor == null || meleeSkillFactor == null ||
            meleeOtherFactors == null || weapon.tools is not { Count: > 0 } tools) return false;

        float totalWeight = 0f, weightedSharp = 0f, weightedBlunt = 0f;
        foreach (Tool tool in tools)
        {
            if (tool == null || !toolType.IsInstanceOfType(tool) ||
                toolSharp.GetValue(tool) is not float toolSharpValue ||
                toolBlunt.GetValue(tool) is not float toolBluntValue) return false;
            totalWeight += tool.chanceFactor;
            weightedSharp += tool.chanceFactor * toolSharpValue;
            weightedBlunt += tool.chanceFactor * toolBluntValue;
        }
        if (totalWeight <= 0f) return false;

        // Reuse the worker's factors with the same request used for its own display text.
        object[] args = [request];
        if (meleePenetrationFactor.Invoke(worker, args) is not float penetrationFactor ||
            meleeSkillFactor.Invoke(worker, args) is not float skillFactor ||
            meleeOtherFactors.Invoke(worker, args) is not IEnumerable<float> otherFactors) return false;
        float factor = otherFactors.Aggregate(penetrationFactor * skillFactor, (product, value) => product * value);
        sharp = weightedSharp / totalWeight * factor;
        blunt = weightedBlunt / totalWeight * factor;
        return float.IsFinite(sharp) && float.IsFinite(blunt);
    }
}
