using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Verse;

namespace RimWiki;

internal static class WikiVpeCompatibility
{
    private const string PackageId = "VanillaExpanded.VPsycastsE";
    private static readonly Dictionary<Def, DefModExtension> psycasts = [];
    private static readonly Dictionary<(Type, string), FieldInfo> fields = [];
    private static Type trainerType;

    internal static IEnumerable<Def> Abilities => psycasts.Keys;
    internal static bool HasAbilities => psycasts.Count > 0;
    internal static bool IsPsycast(Def def) => def != null && psycasts.ContainsKey(def);
    internal static DefModExtension PsycastData(Def def) => psycasts.GetValueOrDefault(def);

    internal static void Rebuild()
    {
        psycasts.Clear();
        fields.Clear();
        trainerType = null;
        if (!ModsConfig.IsActive(PackageId)) return;

        try
        {
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            Assembly framework = loaded.FirstOrDefault(assembly => assembly.GetName().Name == "VEF");
            Assembly vpe = loaded.FirstOrDefault(assembly => assembly.GetName().Name == "VanillaPsycastsExpanded");
            Type abilityType = framework?.GetType("VEF.Abilities.AbilityDef");
            Type extensionType = vpe?.GetType("VanillaPsycastsExpanded.AbilityExtension_Psycast");
            if (abilityType == null || extensionType == null || !typeof(Def).IsAssignableFrom(abilityType))
            {
                Log.WarningOnce("[RimWiki] VPE is active but its ability Def types could not be resolved.", 153547230);
                return;
            }

            Type database = typeof(DefDatabase<>).MakeGenericType(abilityType);
            if (database.GetProperty(nameof(DefDatabase<Def>.AllDefsListForReading))?.GetValue(null) is not IEnumerable defs)
            {
                Log.WarningOnce("[RimWiki] VPE is active but the ability Def database could not be read.", 153547231);
                return;
            }

            foreach (object entry in defs)
            {
                if (entry is not Def ability || string.IsNullOrEmpty(ability.defName)) continue;
                DefModExtension extension = ability.modExtensions?.FirstOrDefault(extensionType.IsInstanceOfType);
                if (extension != null) psycasts.TryAdd(ability, extension);
            }
            trainerType = vpe.GetType("VanillaPsycastsExpanded.CompProperties_UseEffect_Psytrainer");
            if (psycasts.Count == 0 || trainerType == null)
                Log.WarningOnce($"[RimWiki] VPE returned {psycasts.Count} psycast Defs, trainer type available: {trainerType != null}.", 153547232);
        }
        catch (Exception exception)
        {
            Log.WarningOnce($"[RimWiki] VPE compatibility data unavailable: {exception.Message}", 153547229);
        }
    }

    internal static IEnumerable<Def> TrainerAbilities(ThingDef trainer)
    {
        if (trainerType == null || !HasAbilities || trainer.comps == null) yield break;
        foreach (CompProperties comp in trainer.comps)
            if (trainerType.IsInstanceOfType(comp) && Read(comp, "ability") is Def ability && IsPsycast(ability))
                yield return ability;
    }

    internal static Texture2D Icon(Def ability) => IsPsycast(ability) &&
        Read(ability, "icon") is Texture2D icon && icon != null && icon != BaseContent.BadTex ? icon : null;

    // Only read fields. VPE ability properties and callbacks can require a live caster.
    internal static object Read(object source, string name)
    {
        if (source == null) return null;
        Type type = source.GetType();
        var key = (type, name);
        try
        {
            if (!fields.TryGetValue(key, out FieldInfo field))
            {
                for (Type current = type; current != null && field == null; current = current.BaseType)
                    field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public |
                        BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                fields[key] = field;
            }
            return field?.GetValue(source);
        }
        catch (Exception)
        {
            fields[key] = null;
            return null;
        }
    }
}
