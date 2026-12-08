using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using Verse;
using static RimWiki.WikiVpeCompatibility;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private sealed record VpeAbilityDetails(List<DetailRow> Rows, string Tooltip);
    private readonly Dictionary<Def, VpeAbilityDetails> vpeAbilityDetails = [];

    private VpeAbilityDetails VpeDetailsFor(Def ability)
    {
        if (vpeAbilityDetails.TryGetValue(ability, out var cached)) return cached;
        var builder = new AbilityDetailBuilder(this, ability);
        DefModExtension psycast = PsycastData(ability);

        builder.Heading("RimWiki_AbilityRequirements");
        if (Read(psycast, "path") is Def path) builder.Field("RimWiki_PsycastPath", path.LabelCap, path.description);
        if (Read(psycast, "level") is int level && level > 0) builder.Number("RimWiki_PsycastLevel", level);
        if (Read(psycast, "prerequisites") is IEnumerable prerequisites)
            foreach (Def prerequisite in prerequisites.OfType<Def>())
                builder.Add("RimWiki_PsycastPrerequisite".Translate(), prerequisite.LabelCap, prerequisite.description, prerequisite);
        if (Read(ability, "requiredTrait") is TraitDef trait)
            builder.Add("RimWiki_RequiredTrait".Translate(), trait.LabelCap, trait.description, trait);
        object requiredHediff = Read(ability, "requiredHediff");
        if (Read(requiredHediff, "hediffDef") is HediffDef hediff)
        {
            string requirement = hediff.LabelCap;
            if (Read(requiredHediff, "minimumLevel") is int minimumLevel && minimumLevel > 0)
                requirement += $" ≥ {minimumLevel}";
            builder.Add("RimWiki_CasterRequirement".Translate(), requirement, hediff.description, hediff);
        }
        if (Read(psycast, "psyfocusCost") is float focus && float.IsFinite(focus) && focus >= 0f)
            builder.Field("RimWiki_PsyfocusCost", focus.ToStringPercent(), "RimWiki_BaseValuesHint".Translate());
        if (Read(psycast, "entropyGain") is float heat && heat >= 0f)
            builder.Number("RimWiki_NeuralHeat", heat);

        builder.Heading("RimWiki_AbilityCasting");
        if (Read(ability, "castTime") is int cast && cast >= 0) builder.Add(StatDefOf.Ability_CastingTime.LabelCap, Period(cast));
        if (Read(ability, "range") is float range && float.IsFinite(range) && range > 0f)
            builder.Add(StatDefOf.Ability_Range.LabelCap, range.ToString("0.##"));
        if (Read(ability, "minRange") is float minimumRange) builder.Number("RimWiki_MinRange", minimumRange, false);
        if (Read(ability, "radius") is float radius) builder.Number("RimWiki_AoeRadius", radius, false);
        if (Read(ability, "durationTime") is int duration && duration > 0)
            builder.Field("RimWiki_BaseDuration", Period(duration), "RimWiki_BaseValuesHint".Translate());
        IEnumerable<object> modes = Read(ability, "targetModes") is IEnumerable multi ? multi.Cast<object>() : [];
        string[] targets = modes.DefaultIfEmpty(Read(ability, "targetMode")).Select(VpeTargetLabel)
            .Where(label => !label.NullOrEmpty()).Distinct().ToArray();
        if (targets.Length > 0) builder.Field("RimWiki_Targets", targets.ToCommaList());
        if (Read(ability, "targetCount") is int targetCount && targetCount > 1)
            builder.Number("RimWiki_TargetCount", targetCount);

        builder.Heading("RimWiki_AbilityCooldowns");
        if (Read(ability, "cooldownTime") is int cooldown && cooldown > 0)
            builder.Field("RimWiki_Cooldown", Period(cooldown), "RimWiki_BaseValuesHint".Translate());

        builder.Heading("RimWiki_AbilityEffects");
        if (Read(psycast, "psychic") is true) builder.Field("RimWiki_EffectRules", "RimWiki_PsychicEffect".Translate());
        if (Read(ability, "power") is float power) builder.Number("RimWiki_EffectPower", power, false);
        if (Read(ability, "casterHediff") is HediffDef casterEffect)
            builder.Add(casterEffect.LabelCap, "TargetSelf".Translate(), casterEffect.description, casterEffect);
        foreach (DefModExtension extension in ability.modExtensions ?? [])
        {
            switch (extension?.GetType().FullName)
            {
                case "VEF.Abilities.AbilityExtension_Hediff" when Read(extension, "hediff") is HediffDef effect:
                    string recipient = (Read(extension, "applyToCaster") is true ? "TargetSelf" : "RimWiki_SelectedTarget").Translate();
                    builder.Add(effect.LabelCap, "RimWiki_GivesHediff".Translate() + " · " + recipient, effect.description, effect);
                    if (Read(extension, "bodyPartToApply") is BodyPartDef bodyPart)
                        builder.Field("RimWiki_EffectLocation", bodyPart.LabelCap);
                    if (Read(extension, "durationMultiplier") is StatDef multiplier)
                        builder.Field("RimWiki_DurationMultiplier", multiplier.LabelCap);
                    break;
                case "VEF.Abilities.AbilityExtension_Projectile" when Read(extension, "projectile") is ThingDef projectile:
                    builder.Add(projectile.LabelCap, "RimWiki_Projectile".Translate(), projectile.description, projectile);
                    break;
                case "VEF.Abilities.AbilityExtension_Spawn" when Read(extension, "thing") is ThingDef spawned:
                    builder.Add(spawned.LabelCap, "RimWiki_Spawn".Translate(), spawned.description, spawned);
                    break;
            }
        }

        for (int i = builder.Rows.Count - 1; i >= 0; i--)
            if (builder.Rows[i].IsHeading && (i == builder.Rows.Count - 1 || builder.Rows[i + 1].IsHeading))
                builder.Rows.RemoveAt(i);
        StringBuilder tooltip = new(ability.LabelCap);
        tooltip.Append("\n\n").Append(ability.description);
        foreach (DetailRow row in builder.Rows)
            tooltip.Append('\n').Append(row.IsHeading ? "\n" + row.Label : row.Label + ": " + row.Value);
        if (vpeAbilityDetails.Count >= 128) vpeAbilityDetails.Clear();
        return vpeAbilityDetails[ability] = new(builder.Rows, tooltip.ToString());
    }

    private string VpeAbilityTooltip(Def ability) => VpeDetailsFor(ability).Tooltip;

    private static string VpeTargetLabel(object mode) => mode?.ToString() switch
    {
        "None" => "RimWiki_NoTarget".Translate(),
        "Self" => "TargetSelf".Translate(),
        "Location" => "TargetGround".Translate(),
        "Thing" => "RimWiki_TargetThing".Translate(),
        "Pawn" => "RimWiki_TargetPawn".Translate(),
        "Humanlike" => "RimWiki_TargetHumanlike".Translate(),
        "Tile" => "RimWiki_WorldCell".Translate(),
        "Random" => "RimWiki_RandomTarget".Translate(),
        _ => null
    };
}
