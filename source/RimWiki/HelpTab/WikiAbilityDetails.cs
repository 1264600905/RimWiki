using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    // Static descriptions are built once per Def/language generation, never on each UI frame.
    private readonly Dictionary<AbilityDef, List<DetailRow>> abilityDetails = [];
    private readonly HashSet<string> abilityDetailWarnings = [];

    private sealed class AbilityDetailBuilder(MainTabWindow_RimWiki window, Def ability)
    {
        public readonly List<DetailRow> Rows = [];
        private readonly HashSet<string> seen = [];
        public void Heading(string key) => HeadingText(key.Translate());
        public void HeadingText(string text) { Rows.Add(DetailRow.Heading(text)); seen.Clear(); }
        public void Add(string label, string value, string tip = null, Def link = null)
        {
            if (!value.NullOrEmpty() && seen.Add(label + "\n" + value)) Rows.Add(new DetailRow(label, value, tip, link));
        }
        public void Field(string key, string value, string tip = null) => Add(key.Translate(), value, tip);
        public void Number(string key, float value, bool allowZero = true)
        {
            if (float.IsFinite(value) && (allowZero || value > 0f)) Field(key, value.ToString("0.##"));
        }
        public void Safe(string source, Action read)
        {
            try { read(); }
            catch (Exception exception)
            {
                string key = ability.defName + "/" + source;
                if (window.abilityDetailWarnings.Add(key))
                    Log.Warning($"[RimWiki] Ability details fallback for {key}: {exception}");
            }
        }
        public void Stats(IEnumerable<StatDrawEntry> stats)
        {
            foreach (var entry in stats ?? [])
                Safe("stat/" + entry?.LabelCap, () =>
                {
                    if (entry != null && entry.ShouldDisplay()) Add(entry.LabelCap, entry.ValueString);
                });
        }
    }

    private static string Seconds(float seconds) => seconds.ToString("0.##") + " " + "LetterSecond".Translate();
    private static string Period(int ticks) => ticks.ToStringTicksToPeriod(allowSeconds: true, shortForm: false, canUseDecimals: true, allowYears: false);
    private static string PeriodRange(IntRange ticks) => ticks.min == ticks.max ? Period(ticks.min) : Period(ticks.min) + " – " + Period(ticks.max);

    private List<DetailRow> AbilityDetailsFor(AbilityDef ability)
    {
        if (abilityDetails.TryGetValue(ability, out var rows)) return rows;
        var b = new AbilityDetailBuilder(this, ability);
        b.Heading("RimWiki_AbilityRequirements");
        b.Safe("requirements", () =>
        {
            if (ability.IsPsycast) b.Add(StatDefOf.Ability_RequiredPsylink.LabelCap, ability.level.ToString());
            foreach (var meme in ability.requiredMemes ?? [])
                if (meme != null) b.Add(meme.LabelCap, "RimWiki_RequiredMeme".Translate(), meme.description, meme);
            if (ability.casterMustBeCapableOfViolence) b.Field("RimWiki_CasterRequirement", "RimWiki_CapableOfViolence".Translate());
        });
        bool costOverridden = false;
        foreach (var comp in ability.comps ?? [])
        {
            if (comp == null || costOverridden) continue;
            b.Safe("psyfocus/" + comp.GetType().FullName, () =>
            {
                if (!comp.OverridesPsyfocusCost) return;
                costOverridden = true;
                string explanation = comp.PsyfocusCostExplanation;
                var cost = comp.PsyfocusCostRange;
                b.Field("RimWiki_PsyfocusCost", !explanation.NullOrEmpty() ? explanation :
                    IsValidTemperatureRange(cost) ? cost.min.ToStringPercent() + " – " + cost.max.ToStringPercent() : "RimWiki_ContextDependent".Translate());
            });
        }
        b.Safe("costs", () =>
        {
            if (!costOverridden && ability.PsyfocusCost > 0f) b.Field("RimWiki_PsyfocusCost", ability.PsyfocusCost.ToStringPercent());
            b.Number("RimWiki_NeuralHeat", ability.EntropyGain, false);
        });
        b.Heading("RimWiki_AbilityCasting");
        // Keep the game's extra/overridden stat entries, but supply complete target information below.
        if (ability.verbProperties?.targetParams != null && ability.comps != null)
            b.Safe("official-stats", () => b.Stats(ability.SpecialDisplayStats(StatRequest.For(ability))
                .Where(entry => entry != null && entry.stat != StatDefOf.Ability_RequiredPsylink && entry.LabelCap != "Target".Translate())));
        b.Safe("verb", () =>
        {
            var verb = ability.verbProperties;
            if (verb == null) return;
            if (!b.Rows.Any(row => row.Label == StatDefOf.Ability_CastingTime.LabelCap))
                b.Add(StatDefOf.Ability_CastingTime.LabelCap, Seconds(verb.warmupTime));
            if (verb.range > 0f && !b.Rows.Any(row => row.Label == StatDefOf.Ability_Range.LabelCap))
                b.Add(StatDefOf.Ability_Range.LabelCap, verb.range.ToString("0.##"));
            if (verb.minRange > 0f) b.Number("RimWiki_MinRange", verb.minRange);
            if (verb.burstShotCount > 1) b.Number("burstShotCount", verb.burstShotCount);
            if (verb.burstShotCount > 1 && verb.ticksBetweenBurstShots > 0) b.Field("ticksBetweenBurstShots", Period(verb.ticksBetweenBurstShots));
            if (verb.defaultProjectile != null) AddAbilityProjectile(b, verb.defaultProjectile);
        });
        b.Safe("targeting", () => AddAbilityTargets(b, ability));
        b.Safe("area-duration", () =>
        {
            b.Number("RimWiki_AoeRadius", ability.EffectRadius, false);
            float duration = ability.EffectDuration(null);
            if (float.IsFinite(duration) && duration > 0f) b.Field("RimWiki_BaseDuration", Seconds(duration), "RimWiki_BaseValuesHint".Translate());
        });
        b.Heading("RimWiki_AbilityCooldowns");
        b.Safe("cooldown", () =>
        {
            if (ability.hasExternallyHandledCooldown) b.Field("RimWiki_CooldownRule", "RimWiki_ExternalCooldown".Translate());
            if (ability.groupDef != null)
            {
                b.Add(ability.groupDef.LabelCap, "RimWiki_SharedCooldown".Translate());
                if (!ability.overrideGroupCooldown) b.Field("RimWiki_Cooldown", Period(ability.groupDef.cooldownTicks));
            }
            if ((ability.groupDef == null || ability.overrideGroupCooldown) && ability.cooldownTicksRange.min >= 0 &&
                ability.cooldownTicksRange.max >= ability.cooldownTicksRange.min && ability.cooldownTicksRange.max > 0)
                b.Field("RimWiki_Cooldown", PeriodRange(ability.cooldownTicksRange));
            if (ability.charges > 0)
            {
                b.Number("RimWiki_Charges", ability.charges);
                if (ability.groupDef == null)
                    b.Field("RimWiki_CooldownRule", (ability.cooldownPerCharge ? "RimWiki_CooldownPerCharge" : "RimWiki_CooldownAfterCharges").Translate());
            }
        });
        b.Heading("RimWiki_AbilityEffects");
        b.Field("RimWiki_BaseValues", "RimWiki_BaseValuesHint".Translate());
        int index = 0;
        foreach (var comp in ability.comps ?? [])
        {
            int effectIndex = ++index;
            if (comp == null) continue;
            b.HeadingText("RimWiki_AbilityEffectIndex".Translate(effectIndex));
            b.Safe("effect/" + effectIndex, () => AddAbilityEffect(b, comp));
            b.Safe("summary/" + effectIndex, () =>
            {
                foreach (string text in comp.ExtraStatSummary() ?? [])
                {
                    if (text.NullOrEmpty()) continue;
                    int separator = text.IndexOf(':');
                    if (separator < 0) separator = text.IndexOf('：');
                    if (separator > 0) b.Add(text[..separator].Trim(), text[(separator + 1)..].Trim());
                    else b.Field("RimWiki_Effect", text);
                }
            });
        }
        // Empty sections should not leave headings behind; no arbitrary limit on displayed effects.
        for (int i = b.Rows.Count - 1; i >= 0; i--)
            if (b.Rows[i].IsHeading && (i == b.Rows.Count - 1 || b.Rows[i + 1].IsHeading)) b.Rows.RemoveAt(i);
        if (abilityDetails.Count >= 128) abilityDetails.Clear();
        abilityDetails[ability] = rows = b.Rows;
        return rows;
    }

    private static void AddAbilityTargets(AbilityDetailBuilder b, AbilityDef ability)
    {
        if (!ability.targetRequired) b.Field("RimWiki_Targets", "RimWiki_NoTarget".Translate());
        else if (ability.targetWorldCell) b.Field("RimWiki_Targets", "RimWiki_WorldCell".Translate());
        var t = ability.verbProperties?.targetParams;
        if (t == null) return;
        List<string> targets = [];
        void Target(bool enabled, string key) { if (enabled) targets.Add(key.Translate()); }
        Target(t.canTargetSelf, "TargetSelf");
        Target(t.canTargetLocations, "TargetGround");
        Target(t.canTargetPawns && t.canTargetHumans, "TargetHuman");
        Target(t.canTargetPawns && t.canTargetAnimals, "TargetAnimal");
        Target(t.canTargetPawns && t.canTargetMechs, "RimWiki_TargetMechs");
        Target(t.canTargetPawns && t.canTargetEntities, "RimWiki_TargetEntities");
        Target(t.canTargetPawns && t.canTargetSubhumans, "RimWiki_TargetSubhumans");
        Target(t.canTargetBuildings, "RimWiki_TargetBuildings");
        Target(t.canTargetItems, "RimWiki_TargetItems");
        Target(t.canTargetPlants, "RimWiki_TargetPlants");
        Target(t.canTargetCorpses, "RimWiki_TargetCorpses");
        Target(t.canTargetFires, "RimWiki_TargetFires");
        if (ability.targetRequired && !ability.targetWorldCell) b.Field("RimWiki_Targets", targets.ToCommaList());
        List<string> limits = [];
        void Limit(bool enabled, string key) { if (enabled) limits.Add(key.Translate()); }
        Limit(t.onlyTargetPsychicSensitive, "RimWiki_OnlyPsychicSensitive");
        Limit(t.onlyTargetIncapacitatedPawns, "RimWiki_OnlyDowned");
        Limit(t.neverTargetIncapacitated, "RimWiki_NoDowned");
        Limit(t.onlyTargetColonists, "RimWiki_OnlyColonists");
        Limit(t.onlyTargetPrisonersOfColony, "RimWiki_OnlyPrisoners");
        Limit(t.onlyTargetColonistsOrPrisoners, "RimWiki_ColonistsPrisoners");
        Limit(t.onlyTargetColonistsOrPrisonersOrSlaves || t.onlyTargetColonistsOrPrisonersOrSlavesAllowMinorMentalBreaks, "RimWiki_ColonistsPrisonersSlaves");
        Limit(t.onlyTargetControlledPawns, "RimWiki_OnlyControlled");
        Limit(t.onlyTargetFlammables, "RimWiki_OnlyFlammable");
        Limit(t.onlyTargetDamagedThings, "RimWiki_OnlyDamaged");
        Limit(t.onlyRepairableMechs, "RimWiki_OnlyRepairableMechs");
        Limit(t.onlyTargetDoors, "RimWiki_OnlyDoors");
        Limit(t.neverTargetDoors, "RimWiki_NoDoors");
        Limit(t.onlyTargetCorpses, "RimWiki_OnlyCorpses");
        Limit(t.neverTargetHostileFaction, "RimWiki_NoHostiles");
        Limit(t.onlyTargetSameIdeo, "RimWiki_SameIdeology");
        Limit(t.onlyTargetAnimaTrees, "RimWiki_OnlyAnima");
        Limit(!t.canTargetBloodfeeders, "RimWiki_NoBloodfeeders");
        Limit(t.validator != null, "RimWiki_CustomTargetRule");
        if (limits.Count > 0) b.Field("RimWiki_TargetRestrictions", limits.ToCommaList());
    }

    private static void AddAbilityEffect(AbilityDetailBuilder b, AbilityCompProperties comp)
    {
        if (comp is CompProperties_AbilityEffect effect)
        {
            if (!effect.applicableToMechs) b.Field("RimWiki_EffectRestrictions", "RimWiki_ExcludesMechs".Translate());
            if (!effect.canTargetBosses) b.Field("RimWiki_EffectRestrictions", "RimWiki_ExcludesBosses".Translate());
            if (effect.psychic) b.Field("RimWiki_EffectRules", "RimWiki_PsychicEffect".Translate());
        }
        if (comp is CompProperties_AbilityEffectWithDuration duration)
        {
            var range = duration.durationSecondsOverride;
            if (range != FloatRange.Zero && IsValidTemperatureRange(range) && range.min >= 0f)
                b.Field("RimWiki_EffectDuration", range.min == range.max ? Seconds(range.min) : Seconds(range.min) + " – " + Seconds(range.max));
            if (duration.durationMultiplier != null) b.Field("RimWiki_DurationMultiplier", duration.durationMultiplier.LabelCap);
        }
        if (comp is CompProperties_AbilityGiveHediff hediff && hediff.hediffDef != null)
        {
            List<string> recipients = [];
            if (hediff.applyToSelf || hediff.onlyApplyToSelf) recipients.Add("TargetSelf".Translate());
            if (!hediff.onlyApplyToSelf && hediff.applyToTarget) recipients.Add("RimWiki_SelectedTarget".Translate());
            b.Add(hediff.hediffDef.LabelCap, "RimWiki_GivesHediff".Translate() + " · " + recipients.ToCommaList(), hediff.hediffDef.description, hediff.hediffDef);
            if (hediff.onlyBrain) b.Field("RimWiki_EffectLocation", "RimWiki_Brain".Translate());
            if (hediff.ignoreSelf) b.Field("RimWiki_EffectRestrictions", "RimWiki_IgnoreSelf".Translate());
            if (hediff.replaceExisting) b.Field("RimWiki_EffectRules", "RimWiki_ReplaceExisting".Translate());
            if (hediff.severity >= 0f) b.Number("RimWiki_Severity", hediff.severity);
            AddAbilityHediff(b, hediff.hediffDef, hediff.severity);
        }
        if (comp is CompProperties_AbilityExplosion explosion && explosion.damageDef != null)
        {
            b.Field("RimWiki_DamageType", explosion.damageDef.LabelCap);
            int damage = explosion.damageAmount == -1 ? explosion.damageDef.defaultDamage : explosion.damageAmount;
            if (damage >= 0) b.Number("RimWiki_ExplosionDamage", damage);
            float penetration = explosion.armorPenetration == -1f ? explosion.damageDef.defaultArmorPenetration : explosion.armorPenetration;
            if (float.IsFinite(penetration) && penetration >= 0f) b.Field("armorPenetration", penetration.ToStringPercent());
            b.Number("RimWiki_ExplosionRadius", explosion.explosionRadius, false);
            if (explosion.explosionDamageFalloff) b.Field("RimWiki_EffectRules", "RimWiki_DamageFalloff".Translate());
            if (explosion.explosionChanceToStartFire > 0f) b.Field("RimWiki_FireChance", explosion.explosionChanceToStartFire.ToStringPercent());
            AddAbilitySpawn(b, explosion.preExplosionSpawnThingDef, explosion.preExplosionSpawnThingCount, explosion.preExplosionSpawnChance);
            AddAbilitySpawn(b, explosion.postExplosionSpawnThingDef, explosion.postExplosionSpawnThingCount, explosion.postExplosionSpawnChance);
        }
        if (comp is CompProperties_AbilityLaunchProjectile projectile && projectile.projectileDef != null) AddAbilityProjectile(b, projectile.projectileDef);
        if (comp is CompProperties_AbilitySpawn spawn && spawn.thingDef != null) AddAbilitySpawn(b, spawn.thingDef, 1, 1f);
        if (comp is CompProperties_AbilityGiveMentalState mental)
        {
            if (mental.stateDef != null) b.Add(mental.stateDef.LabelCap, "RimWiki_MentalState".Translate() + " · " + (mental.applyToSelf ? "TargetSelf" : "RimWiki_SelectedTarget").Translate(), mental.stateDef.description, mental.stateDef);
            if (mental.stateDefForMechs != null) b.Add(mental.stateDefForMechs.LabelCap, "RimWiki_MechMentalState".Translate(), mental.stateDefForMechs.description, mental.stateDefForMechs);
            if (mental.durationMultiplier != null) b.Field("RimWiki_DurationMultiplier", mental.durationMultiplier.LabelCap);
        }
        if (comp is CompProperties_AbilityGiveRandomHediff random)
            foreach (var option in random.options ?? [])
                if (option?.hediffDef != null)
                {
                    b.Add(option.hediffDef.LabelCap, "RimWiki_RandomHediff".Translate(), option.hediffDef.description, option.hediffDef);
                    if (option.bodyPart != null) b.Field("RimWiki_EffectLocation", option.bodyPart.LabelCap);
                }
    }

    private static void AddAbilityHediff(AbilityDetailBuilder b, HediffDef hediff, float severity)
    {
        if (!hediff.description.NullOrEmpty()) b.Field("RimWiki_EffectDescription", hediff.description);
        var stages = (hediff.stages ?? []).Where(stage => stage != null).ToList();
        // A configured severity identifies a stage; an unknown severity must not pretend to do so.
        if (severity >= 0f && stages.Count > 1)
        {
            var selected = stages.LastOrDefault(stage => stage.minSeverity <= severity);
            stages = selected == null ? [] : [selected];
        }
        foreach (var stage in stages)
            b.Safe("hediff/" + hediff.defName + "/" + stage.minSeverity, () =>
            {
                b.HeadingText("RimWiki_HediffStage".Translate() + ": " + (stage.label.NullOrEmpty() ? hediff.LabelCap.ToString() : stage.label) + $" (≥ {stage.minSeverity:0.##})");
                b.Stats(stage.SpecialDisplayStats());
                if (stage.multiplyStatChangesBySeverity || stage.statOffsetEffectMultiplier != null || stage.statFactorEffectMultiplier != null ||
                    stage.capacityFactorEffectMultiplier != null || !stage.statOffsetsBySeverity.NullOrEmpty() || !stage.statFactorsBySeverity.NullOrEmpty())
                    b.Field("RimWiki_EffectRules", "RimWiki_SeverityDependent".Translate());
                if (!stage.extraTooltip.NullOrEmpty()) b.Field("RimWiki_Effect", stage.extraTooltip);
            });
    }

    private static void AddAbilitySpawn(AbilityDetailBuilder b, ThingDef thing, int count, float chance)
    {
        if (thing == null || count <= 0 || !float.IsFinite(chance) || chance <= 0f) return;
        b.Add(thing.LabelCap, "RimWiki_Spawn".Translate() + $" ×{count} ({chance.ToStringPercent()})", thing.description, thing);
    }

    private static void AddAbilityProjectile(AbilityDetailBuilder b, ThingDef thing)
    {
        b.Add(thing.LabelCap, "RimWiki_Projectile".Translate(), thing.description, thing);
        var projectile = thing.projectile;
        if (projectile == null) return;
        if (projectile.damageDef != null)
        {
            b.Field("RimWiki_DamageType", projectile.damageDef.LabelCap);
            int damage = projectile.GetDamageAmount((Thing)null);
            if (damage >= 0) b.Number("RimWiki_BaseDamage", damage);
            float penetration = projectile.GetArmorPenetration();
            if (float.IsFinite(penetration) && penetration >= 0f) b.Field("armorPenetration", penetration.ToStringPercent());
        }
        b.Number("RimWiki_ExplosionRadius", projectile.explosionRadius, false);
        foreach (var extra in projectile.extraDamages ?? [])
            if (extra?.def != null) b.Add(extra.def.LabelCap, "RimWiki_ExtraDamage".Translate() + $": {extra.amount:0.##} ({extra.chance.ToStringPercent()})");
        AddAbilitySpawn(b, projectile.spawnsThingDef, 1, 1f);
        if (projectile.spawnsPawnKind != null) b.Add(projectile.spawnsPawnKind.LabelCap, "RimWiki_Spawn".Translate(), projectile.spawnsPawnKind.description, projectile.spawnsPawnKind);
    }

    private void DrawAbilityDetails(ref Vector2 cur, float width, AbilityDef ability)
    {
        DrawDetailRows(ref cur, width, AbilityDetailsFor(ability));
        cur.y += ParagraphMargin;
    }
}
