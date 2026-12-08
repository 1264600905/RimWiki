using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private sealed record ActionDetails(List<DetailRow> Rows, string Tooltip, Texture2D Icon);
    private readonly Dictionary<HelpDef, ActionDetails> actionDetails = [];
    private static readonly HashSet<string> actionReadWarnings = [];

    private sealed class ActionDetailBuilder(HelpDef help)
    {
        public readonly List<DetailRow> Rows = [];
        public void Field(string key, Func<string> read, Def link = null, string tooltip = null)
        {
            Safe(key, () =>
            {
                string value = read();
                if (!value.NullOrEmpty()) Rows.Add(new DetailRow(key.Translate(), value, tooltip, link));
            });
        }
        public void Number(string key, Func<float> read, bool positiveOnly = false)
        {
            Field(key, () =>
            {
                float value = read();
                return float.IsFinite(value) && (!positiveOnly || value > 0f) ? value.ToString("0.##") : null;
            });
        }
        public void Reference(string key, Def target)
        {
            if (target == null) return;
            Safe(key + "/" + target.defName, () => Rows.Add(new DetailRow(key.Translate(), target.LabelCap,
                target.description, target)));
        }
        public void Heading(string key) => Rows.Add(DetailRow.Heading(key.Translate()));
        public void Safe(string field, Action read)
        {
            try { read(); }
            catch (Exception exception) { ReportActionReadFailure(help, field, exception); }
        }
    }

    private static void ReportActionReadFailure(HelpDef help, string field, Exception exception)
    {
        string key = $"{help.ActionSourceDef?.defName}/{help.ActionVerbClass}/{field}";
        if (actionReadWarnings.Add(key)) Log.Warning($"[RimWiki] Action detail skipped {key}: {exception}");
    }

    private ActionDetails ActionDetailsFor(HelpDef help)
    {
        if (actionDetails.TryGetValue(help, out ActionDetails result)) return result;
        ActionDetailBuilder b = new(help);
        VerbProperties verb = WikiActionVerbs.Properties(help);
        Texture2D icon = null;
        if (verb != null)
        {
            b.Heading("RimWiki_ActionDetails");
            b.Field("RimWiki_ActionType", () => WikiActionVerbs.Kind(verb));
            b.Field("RimWiki_Targets", () => verb.targetable ? ActionTargets(verb.targetParams) : "RimWiki_NoTarget".Translate());
            b.Field("RimWiki_TargetRestrictions", () => ActionTargetRestrictions(verb.targetParams));
            b.Number("RimWiki_Range", () => typeof(Verb_Jump).IsAssignableFrom(verb.verbClass)
                ? help.ActionSourceDef.GetStatValueAbstract(StatDefOf.JumpRange) : verb.range, true);
            b.Number("RimWiki_MinRange", () => verb.minRange, true);
            b.Field("RimWiki_CastTime", () => float.IsFinite(verb.warmupTime) && verb.warmupTime >= 0f ? Seconds(verb.warmupTime) : null);
            b.Field("RimWiki_Cooldown", () => float.IsFinite(verb.defaultCooldownTime) && verb.defaultCooldownTime > 0f ? Seconds(verb.defaultCooldownTime) : null);
            b.Number("forcedMissRadius", () => verb.ForcedMissRadius, true);
            b.Number("burstShotCount", () => verb.burstShotCount > 1 ? verb.burstShotCount : 0, true);
            if (verb.burstShotCount > 1)
                b.Field("RimWiki_ActionBurstInterval", () => verb.ticksBetweenBurstShots > 0 ? Period(verb.ticksBetweenBurstShots) : null);
            b.Field("RimWiki_LineOfSight", () => (verb.requireLineOfSight ? "Yes" : "No").Translate());
            b.Field("RimWiki_ActionManualOnly", () => verb.onlyManualCast ? "Yes".Translate() : null);

            CompProperties_ApparelVerbOwnerCharged charged = help.ActionSourceDef.comps?
                .OfType<CompProperties_ApparelVerbOwnerCharged>().FirstOrDefault();
            if (charged != null)
            {
                b.Heading("RimWiki_ActionUseRules");
                b.Number("RimWiki_ActionCharges", () => charged.maxCharges, true);
                b.Field("RimWiki_ActionDestroyOnEmpty", () => (charged.destroyOnEmpty ? "Yes" : "No").Translate());
            }
            if (charged is CompProperties_ApparelReloadable reload)
            {
                b.Reference("RimWiki_ActionAmmo", reload.ammoDef);
                b.Number("RimWiki_ActionPerUse", () => reload.ammoCountPerCharge, true);
                b.Number("RimWiki_ActionRefill", () => reload.ammoCountToRefill, true);
                b.Field("RimWiki_ActionReloadTime", () => reload.baseReloadTicks > 0 ? Period(reload.baseReloadTicks) : null);
                b.Field("RimWiki_CooldownRule", () => reload.replenishAfterCooldown ? "RimWiki_ActionAutoReplenish".Translate() : null);
            }

            b.Heading("RimWiki_AbilityEffects");
            if (verb.defaultProjectile is { } projectile) AddActionProjectile(b, projectile);
            b.Reference("RimWiki_ActionSpawn", verb.spawnDef);
            if (verb.verbClass == typeof(Verb_DeployBroadshield))
            {
                b.Reference("RimWiki_ActionSpawn", ThingDefOf.BroadshieldProjector);
                b.Field("RimWiki_ActionDeployment", () => "RimWiki_ActionNearWearer".Translate());
            }
            if (verb.verbClass != null && typeof(Verb_CastTargetEffect).IsAssignableFrom(verb.verbClass))
                foreach (CompProperties comp in help.ActionSourceDef.comps ?? [])
                {
                    if (comp == null) continue;
                    if (comp.compClass == typeof(CompTargetEffect_PsychicShock)) b.Reference("RimWiki_GivesHediff", HediffDefOf.PsychicShock);
                    if (comp.compClass == typeof(CompTargetEffect_Berserk)) b.Reference("RimWiki_MentalState", MentalStateDefOf.Berserk);
                    if (comp is CompProperties_TargetEffect_BrainDamageChance brain)
                        b.Field("RimWiki_ActionBrainDamageChance", () => float.IsFinite(brain.brainDamageChance) ? brain.brainDamageChance.ToStringPercent() : null);
                }
            b.Safe("icon", () => icon = WikiActionVerbs.Icon(help));
        }
        // Do not leave empty section headers for unknown effects.
        for (int index = b.Rows.Count - 1; index >= 0; index--)
            if (b.Rows[index].IsHeading && (index == b.Rows.Count - 1 || b.Rows[index + 1].IsHeading)) b.Rows.RemoveAt(index);
        StringBuilder tooltip = new(help.LabelCap + "\n\n" + help.description);
        foreach (DetailRow row in b.Rows)
            tooltip.Append('\n').Append(row.IsHeading ? "\n" + row.Label : row.Label + ": " + row.Value);
        result = new ActionDetails(b.Rows, tooltip.ToString(), icon);
        if (actionDetails.Count >= 128) actionDetails.Clear();
        return actionDetails[help] = result;
    }

    private static void AddActionProjectile(ActionDetailBuilder b, ThingDef thing)
    {
        b.Reference("RimWiki_Projectile", thing);
        ProjectileProperties projectile = thing.projectile;
        if (projectile == null) return;
        b.Reference("RimWiki_DamageType", projectile.damageDef);
        if (projectile.damageDef != null)
        {
            b.Number("RimWiki_BaseDamage", () => projectile.GetDamageAmount((Thing)null));
            b.Field("armorPenetration", () =>
            {
                float value = projectile.GetArmorPenetration();
                return float.IsFinite(value) && value >= 0f ? value.ToStringPercent() : null;
            });
        }
        b.Number("RimWiki_ExplosionRadius", () => projectile.explosionRadius, true);
        b.Number("projectileStoppingPower", () => projectile.stoppingPower, true);
        foreach (var extra in projectile.extraDamages ?? [])
            if (extra?.def != null) b.Field("RimWiki_ExtraDamage", () =>
                $"{extra.def.LabelCap}: {extra.amount:0.##} ({extra.chance.ToStringPercent()})");
        b.Reference("RimWiki_ActionSpawn", projectile.spawnsThingDef);
        b.Reference("RimWiki_ActionSpawn", projectile.spawnsPawnKind);
    }

    private static string ActionTargets(TargetingParameters target)
    {
        if (target == null) return null;
        List<string> names = [];
        void Add(bool condition, string key) { if (condition) names.Add(key.Translate()); }
        Add(target.canTargetSelf, "TargetSelf");
        Add(target.canTargetLocations, "TargetGround");
        Add(target.canTargetPawns && target.canTargetHumans, "TargetHuman");
        Add(target.canTargetPawns && target.canTargetAnimals, "TargetAnimal");
        Add(target.canTargetPawns && target.canTargetMechs, "RimWiki_TargetMechs");
        Add(target.canTargetPawns && target.canTargetEntities, "RimWiki_TargetEntities");
        Add(target.canTargetPawns && target.canTargetSubhumans, "RimWiki_TargetSubhumans");
        Add(target.canTargetBuildings, "RimWiki_TargetBuildings");
        Add(target.canTargetItems, "RimWiki_TargetItems");
        Add(target.canTargetPlants, "RimWiki_TargetPlants");
        Add(target.canTargetCorpses, "RimWiki_TargetCorpses");
        Add(target.canTargetFires, "RimWiki_TargetFires");
        return names.ToCommaList();
    }

    private static string ActionTargetRestrictions(TargetingParameters target)
    {
        if (target == null) return null;
        List<string> names = [];
        void Add(bool condition, string key) { if (condition) names.Add(key.Translate()); }
        Add(target.onlyTargetPsychicSensitive, "RimWiki_OnlyPsychicSensitive");
        Add(target.onlyTargetIncapacitatedPawns, "RimWiki_OnlyDowned");
        Add(target.neverTargetIncapacitated, "RimWiki_NoDowned");
        Add(target.onlyTargetColonists, "RimWiki_OnlyColonists");
        Add(target.onlyTargetPrisonersOfColony, "RimWiki_OnlyPrisoners");
        Add(target.onlyTargetColonistsOrPrisoners, "RimWiki_ColonistsPrisoners");
        Add(target.onlyTargetColonistsOrPrisonersOrSlaves || target.onlyTargetColonistsOrPrisonersOrSlavesAllowMinorMentalBreaks, "RimWiki_ColonistsPrisonersSlaves");
        Add(target.onlyTargetControlledPawns, "RimWiki_OnlyControlled");
        Add(target.onlyTargetFlammables, "RimWiki_OnlyFlammable");
        Add(target.onlyTargetDamagedThings, "RimWiki_OnlyDamaged");
        Add(target.onlyRepairableMechs, "RimWiki_OnlyRepairableMechs");
        Add(target.onlyTargetDoors, "RimWiki_OnlyDoors");
        Add(target.neverTargetDoors, "RimWiki_NoDoors");
        Add(target.onlyTargetCorpses, "RimWiki_OnlyCorpses");
        Add(target.neverTargetHostileFaction, "RimWiki_NoHostiles");
        Add(target.onlyTargetSameIdeo, "RimWiki_SameIdeology");
        Add(target.onlyTargetAnimaTrees, "RimWiki_OnlyAnima");
        Add(!target.canTargetBloodfeeders, "RimWiki_NoBloodfeeders");
        Add(target.validator != null, "RimWiki_CustomTargetRule");
        return names.ToCommaList();
    }

    private void DrawActionVerbDetails(ref Vector2 cur, float width, HelpDef help)
    {
        DrawDetailRows(ref cur, width, ActionDetailsFor(help).Rows);
        cur.y += ParagraphMargin;
    }
}
