using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private const float RangedTimingHalfScale = 5f;
    private sealed record RangedWeaponTiming(float? Warmup, float? Cooldown);

    private List<PreviewStatRow> BuildUnifiedRows(BuildableDef buildable, StatRequest request)
    {
        List<PreviewStatRow> rows = BuildPreviewRows(buildable, request);
        if (buildable is ThingDef { IsRangedWeapon: true } rangedWeapon)
            AddRangedTimingRow(rows, rangedWeapon, TimingWeaponInstance(rangedWeapon) is { } actual ? StatRequest.For(actual) : request);
        bool mechanoid = buildable is ThingDef { race.IsMechanoid: true };
        if (mechanoid)
            rows.RemoveAll(row => row.Id is "stat:ComfyTemperatureMin" or "stat:ComfyTemperatureMax" or
                "stat:ToxicResistance" or "stat:ToxicEnvironmentResistance");
        if (buildable is ThingDef meal && SelectedHelpDef.category?.keyDef == "Meal_HelpCategoryDef")
        {
            ThoughtDef thought = meal.ingestible?.tasteThought;
            if (thought?.stages is { Count: 1 } stages && !Mathf.Approximately(stages[0].baseMoodEffect, 0f))
            {
                float mood = stages[0].baseMoodEffect;
                rows.Add(new("food:mood", "RimWiki_FoodMood".Translate(), mood > 0 ? $"+{mood:0.##}" : mood.ToString("0.##"),
                    ProgressRatio(mood, CachedFoodMoodMaximum()), mood < 0));
            }
        }
        bool hasTemperatureBounds = rows.Any(row => row.Id == "stat:ComfyTemperatureMin") &&
                                    rows.Any(row => row.Id == "stat:ComfyTemperatureMax");
        if (!mechanoid && hasTemperatureBounds && buildable is ThingDef { race: not null } race &&
            TryComfortableTemperatureRange(race, out FloatRange range))
        {
            rows.RemoveAll(row => row.Id is "stat:ComfyTemperatureMin" or "stat:ComfyTemperatureMax");
            rows.Add(new PreviewStatRow("unit:comfort-temperature", "RimWiki_ComfortTemperature".Translate(),
                $"{range.min:0.##}° - {range.max:0.##}°", 1f, false) { TemperatureRange = range });
        }
        if (buildable is ThingDef { plant: { isStump: false } plant })
        {
            FloatRange growth = new(plant.minGrowthTemperature, plant.maxGrowthTemperature);
            FloatRange optimal = new(plant.minOptimalGrowthTemperature, plant.maxOptimalGrowthTemperature);
            if (IsValidTemperatureRange(growth))
            {
                bool validOptimal = IsValidTemperatureRange(optimal) && optimal.min >= growth.min && optimal.max <= growth.max;
                string growthText = $"{growth.min:0.##}°C – {growth.max:0.##}°C";
                string tooltip = "RimWiki_GrowableTemperature".Translate() + ": " + growthText;
                if (validOptimal) tooltip += "\n" + "RimWiki_OptimalTemperature".Translate() + $": {optimal.min:0.##}°C – {optimal.max:0.##}°C";
                rows.Add(new PreviewStatRow("plant:growth-temperature", "RimWiki_ComfortTemperature".Translate(), growthText, 1f, false)
                {
                    TemperatureRange = growth,
                    OptimalTemperatureRange = validOptimal ? optimal : null,
                    Tooltip = tooltip
                });
            }
        }
        if (buildable is ThingDef { race.IsFlesh: true } raceDef && SelectedHelpDef.keyDef is PawnKindDef)
        {
            LifeStageDef mature = MatureStage(raceDef);
            float matureSize = raceDef.race.baseBodySize * (mature?.bodySizeFactor ?? 1f);
            if (raceDef.race.meatDef != null)
            {
                float meat = MatureYield(StatDefOf.MeatAmount, request, matureSize);
                rows.Add(new PreviewStatRow("unit:meat", StatDefOf.MeatAmount.LabelCap + " · " + raceDef.race.meatDef.LabelCap,
                    StatDefOf.MeatAmount.ValueToString(meat), ProgressRatio(meat, 300f), meat < 0f)
                    { Link = raceDef.race.meatDef });
            }
            StatDef leatherStat = DefDatabase<StatDef>.GetNamedSilentFail("LeatherAmount");
            if (raceDef.race.leatherDef != null && leatherStat != null)
            {
                float leather = MatureYield(leatherStat, request, matureSize);
                rows.Add(new PreviewStatRow("unit:leather", leatherStat.LabelCap + " · " + raceDef.race.leatherDef.LabelCap,
                    leatherStat.ValueToString(leather), ProgressRatio(leather, 300f), leather < 0f)
                    { Link = raceDef.race.leatherDef });
            }
        }
        if (SelectedHelpDef.keyDef is PawnKindDef pawnKind)
        {
            float combatPower = pawnKind.combatPower;
            rows.Add(new PreviewStatRow("unit:combat-power", "RimWiki_CombatPower".Translate(), combatPower.ToString("0.##"),
                ProgressRatio(combatPower, 1000f), combatPower < 0f));
        }
        if (buildable is ThingDef { race: not null } unit)
        {
            float health = MatureHealthEstimate(unit);
            if (health > 0f)
                rows.Add(new PreviewStatRow("unit:health-estimate", "RimWiki_HealthEstimate".Translate(), health.ToString("0"),
                    ProgressRatio(health, 2000f), false));
        }
        List<string> order = RimWikiMod.Settings.ProgressRowOrder;
        foreach (PreviewStatRow row in rows)
        {
            if (!row.TemperatureRange.HasValue && row.WeaponTiming == null) row.Progress = BuildProgressAppearance(row);
            if (!order.Contains(row.Id)) order.Add(row.Id);
        }
        return rows.OrderBy(row => order.IndexOf(row.Id) is int index && index >= 0 ? index : int.MaxValue).ToList();
    }

    private Thing TimingWeaponInstance(BuildableDef buildable) =>
        buildable is ThingDef { IsRangedWeapon: true } && IsThingView && thingView.Inner.def == buildable
            ? thingView.Inner : null;

    private void AddRangedTimingRow(List<PreviewStatRow> rows, ThingDef weapon, StatRequest request)
    {
        VerbProperties primary = weapon.Verbs?.FirstOrDefault(verb => verb?.isPrimary == true);
        VerbProperties ranged = primary is { IsMeleeAttack: false } ? primary : null;
        float? warmup = null;
        float? cooldown = null;
        if (ranged != null)
        {
            try
            {
                StatDef multiplier = StatDefOf.RangedWeapon_WarmupMultiplier;
                warmup = ClampDisplayedTiming(ranged.warmupTime * multiplier.Worker.GetValue(request));
            }
            catch (Exception exception)
            {
                ReportPreviewStatFailure(weapon, StatDefOf.RangedWeapon_WarmupMultiplier, "default mode warmup", exception);
            }
            try
            {
                cooldown = ClampDisplayedTiming(StatDefOf.RangedWeapon_Cooldown.Worker.GetValue(request));
            }
            catch (Exception exception)
            {
                ReportPreviewStatFailure(weapon, StatDefOf.RangedWeapon_Cooldown, "default mode cooldown", exception);
            }
        }

        // Preserve the position and favorite state of the previous standalone cooldown row.
        const string rowId = "stat:RangedWeapon_Cooldown";
        rows.RemoveAll(row => row.Id == rowId);
        string warmupText = TimingValue(warmup);
        string cooldownText = TimingValue(cooldown);
        string tooltip = "RimWiki_DefaultModeTimingTip".Translate(warmupText, cooldownText);
        rows.Add(new PreviewStatRow(rowId, "RimWiki_WeaponTiming".Translate(), $"{warmupText} / {cooldownText}", 0f, false)
        {
            WeaponTiming = new RangedWeaponTiming(warmup, cooldown),
            Tooltip = tooltip
        });
    }

    private static float? ClampDisplayedTiming(float value) =>
        float.IsFinite(value) && value >= 0f ? Mathf.Min(value, RangedTimingHalfScale) : null;
    private static string TimingValue(float? value) => value.HasValue ? Seconds(value.Value) : "RimWiki_WeaponTimingUnknown".Translate();

    private static bool IsValidTemperatureRange(FloatRange range) =>
        !float.IsNaN(range.min) && !float.IsInfinity(range.min) &&
        !float.IsNaN(range.max) && !float.IsInfinity(range.max) && range.min <= range.max;

    private bool TryComfortableTemperatureRange(ThingDef race, out FloatRange range)
    {
        try
        {
            // Abstract race stats only: no map pawn, apparel, genes or health modifiers.
            range = GenTemperature.ComfortableTemperatureRange(race);
            return IsValidTemperatureRange(range);
        }
        catch (Exception exception)
        {
            if (previewDiagnostics.Add(race.defName + "/comfort-temperature"))
                Log.Warning($"[RimWiki] Temperature range fallback for {race.defName}: {exception}");
            range = default;
            return false;
        }
    }

    private float CachedFoodMoodMaximum()
    {
        if (FoodMoodMaximum.HasValue) return FoodMoodMaximum.Value;
        float max = 1f;
        foreach (HelpDef help in DefDatabase<HelpDef>.AllDefsListForReading)
        {
            if (help.keyDef is not ThingDef thing) continue;
            ThoughtDef thought = thing.ingestible?.tasteThought;
            if (thought?.stages is { Count: 1 } stages) max = Mathf.Max(max, Mathf.Abs(stages[0].baseMoodEffect));
        }
        return (FoodMoodMaximum = max).Value;
    }

    private static LifeStageDef MatureStage(ThingDef race)
    {
        var stages = race?.race?.lifeStageAges?.Where(stage => stage?.def != null).ToList();
        if (stages.NullOrEmpty()) return null;
        // Prefer the first reproductive adult, excluding infancy even for animal stages
        // whose developmentalStage defaults to Adult. Asexual units use the largest adult scale.
        var adult = stages.Where(stage => (stage.def.developmentalStage & DevelopmentalStage.Adult) != 0).ToList();
        return adult.Where(stage => stage.def.reproductive).OrderBy(stage => stage.minAge).FirstOrDefault()?.def ??
            adult.OrderByDescending(stage => stage.def.healthScaleFactor).ThenBy(stage => stage.minAge).FirstOrDefault()?.def ??
            stages.OrderByDescending(stage => stage.def.healthScaleFactor).ThenBy(stage => stage.minAge).First().def;
    }

    private static float MatureHealthEstimate(ThingDef race)
    {
        if (race?.race?.body?.AllParts == null) return 0f;
        float scale = race.race.baseHealthScale * (MatureStage(race)?.healthScaleFactor ?? 1f);
        return race.race.body.AllParts.Where(part => part?.def != null).Sum(part => Mathf.CeilToInt(part.def.hitPoints * scale));
    }

    private static float MatureYield(StatDef stat, StatRequest request, float matureBodySize)
    {
        StatWorker worker = stat.Worker;
        float value = worker.GetValueUnfinalized(request, applyPostProcess: false);
        foreach (StatPart part in stat.parts ?? [])
        {
            if (part is StatPart_BodySize) value *= matureBodySize;
            else part.TransformValue(request, ref value);
        }
        if (stat.postProcessCurve != null) value = stat.postProcessCurve.Evaluate(value);
        if (!stat.postProcessStatFactors.NullOrEmpty() && request.HasThing)
            foreach (StatDef factor in stat.postProcessStatFactors) value *= request.Thing.GetStatValue(factor);
        if (Find.Scenario != null) value *= Find.Scenario.GetStatFactor(stat);
        if (Mathf.Abs(value) > stat.roundToFiveOver) value = Mathf.Round(value / 5f) * 5f;
        if (stat.roundValue) value = Mathf.RoundToInt(value);
        return Mathf.Clamp(value, stat.minValue, stat.maxValue);
    }

    private PreviewStatRow draggedRow;
    private Vector2 dragPointerOffset;
    private string insertionTarget;
    private bool insertAfter;
    private float insertionY, animatedInsertionY;
    private bool hasInsertionY;
    private EventType progressDragInputType;
    private float progressDragScrollTime;
    private bool progressDragPointerInside;

    private void DrawUnifiedProgressRows(ref Vector2 cur, float width, List<PreviewStatRow> rows)
    {
        Event input = Event.current;
        float origin = cur.y;
        bool wasDragging = draggingProgressRow != null;
        EventType inputType = wasDragging ? progressDragInputType : input.type;
        if (wasDragging)
        {
            // Resolve the destination before drawing controls: MouseUp must never reach a link/star.
            float y = origin;
            insertionTarget = null;
            foreach (PreviewStatRow candidate in rows)
            {
                Rect hit = new(0f, y, width, candidate.Height);
                if (progressDragPointerInside && hit.Contains(input.mousePosition))
                {
                    insertionTarget = candidate.Id;
                    insertAfter = input.mousePosition.y >= y + candidate.Height * .5f;
                    insertionY = insertAfter ? hit.yMax : hit.y;
                    break;
                }
                y += candidate.Height;
            }
            if (progressDragPointerInside && insertionTarget == null && rows.Count > 0)
            {
                // The visible edge can be above/below all rows (e.g. a long description).
                if (input.mousePosition.y < origin)
                {
                    insertionTarget = rows[0].Id;
                    insertAfter = false;
                    insertionY = origin;
                }
                else if (input.mousePosition.y >= y)
                {
                    insertionTarget = rows[rows.Count - 1].Id;
                    insertAfter = true;
                    insertionY = y;
                }
            }
            if (inputType == EventType.KeyDown && input.keyCode == KeyCode.Escape)
            {
                CancelProgressDrag();
                if (input.type != EventType.Used) input.Use();
            }
            else if (inputType == EventType.MouseUp)
            {
                if (insertionTarget != null && insertionTarget != draggingProgressRow)
                    MoveProgressRow(draggingProgressRow, insertionTarget, insertAfter);
                CancelProgressDrag();
                if (input.type != EventType.Used) input.Use();
            }
            else if (inputType is EventType.MouseDrag or EventType.MouseDown && input.type != EventType.Used) input.Use();
        }

        for (int index = 0; index < rows.Count; index++)
        {
            PreviewStatRow row = rows[index];
            Rect bounds = new(0f, cur.y, width, row.Height);
            bool favorite = RimWikiMod.Settings.FavoriteProgressRows.Contains(row.Id);
            if (favorite)
                Widgets.DrawBoxSolid(bounds, new Color(.58f, .44f, .16f, .17f));
            else if ((index & 1) == 1)
                Widgets.DrawBoxSolid(bounds, new Color(1f, 1f, 1f, .025f));
            if (draggingProgressRow == row.Id)
                Widgets.DrawBoxSolid(bounds, new Color(.2f, .5f, .65f, .14f));
            if (index > 0)
            {
                GUI.color = new Color(.35f, .38f, .40f, .55f);
                Widgets.DrawLineHorizontal(bounds.x, bounds.y, bounds.width);
                GUI.color = Color.white;
            }
            DrawProgressRowContent(bounds, row, interactive: !wasDragging);
            DrawProgressRowControl(bounds, row, interactive: !wasDragging);
            cur.y += row.Height;
        }

        if (draggingProgressRow != null && draggedRow != null && input.type == EventType.Repaint)
        {
            if (insertionTarget != null)
            {
                if (!hasInsertionY) { animatedInsertionY = insertionY; hasInsertionY = true; }
                animatedInsertionY = Mathf.Lerp(animatedInsertionY, insertionY, .35f);
                float pulse = .65f + .25f * Mathf.Sin(Time.realtimeSinceStartup * 8f);
                Widgets.DrawBoxSolid(new Rect(0f, animatedInsertionY - 2f, width, 4f), new Color(.25f, .78f, .92f, pulse));
            }
            Rect ghost = new(8f, input.mousePosition.y - dragPointerOffset.y, Mathf.Max(80f, width - 16f), draggedRow.Height);
            Widgets.DrawBoxSolid(ghost, new Color(.10f, .16f, .20f, .97f));
            GUI.color = new Color(.3f, .8f, .9f); Widgets.DrawBox(ghost); GUI.color = Color.white;
            DrawProgressRowContent(ghost, draggedRow, interactive: false);
        }
    }

    private void UpdateProgressDragScroll(Rect viewport)
    {
        if (draggingProgressRow == null) return;
        // Called outside BeginScrollView: pointer and viewport are in the same window space.
        // Updating before entering the scroll group also updates its content-space hit testing.
        Rect contentViewport = viewport;
        contentViewport.xMax -= 16f;
        Vector2 pointer = Event.current.mousePosition;
        progressDragPointerInside = contentViewport.Contains(pointer);
        if (Event.current.type != EventType.Repaint) return;
        float now = Time.realtimeSinceStartup;
        float dt = Mathf.Clamp(now - progressDragScrollTime, 0f, .05f);
        progressDragScrollTime = now;
        if (pointer.x < contentViewport.xMin || pointer.x > contentViewport.xMax) return;
        float edge = Mathf.Min(32f, viewport.height * .25f);
        if (edge <= 0f) return;
        float velocity = pointer.y < viewport.yMin + edge ? -Mathf.Clamp01((viewport.yMin + edge - pointer.y) / edge) :
            pointer.y > viewport.yMax - edge ? Mathf.Clamp01((pointer.y - viewport.yMax + edge) / edge) : 0f;
        float maxScroll = Mathf.Max(0f, ContentHeight - viewport.height);
        DisplayScrollPos.y = Mathf.Clamp(DisplayScrollPos.y + velocity * 520f * dt, 0f, maxScroll);
    }

    private void DrawProgressRowContent(Rect row, PreviewStatRow data, bool interactive)
    {
        float labelWidth = Mathf.Max(45f, row.width * .28f - 26f);
        Rect label = new(row.x + 24f, row.y, labelWidth, row.height);
        Text.Anchor = TextAnchor.MiddleLeft;
        if (data.Link != null)
        {
            Rect icon = new(label.x, row.y + 4f, 18f, 18f);
            if (data.Link.IconTexture() != null) data.Link.DrawColouredIcon(icon);
            label.xMin += 21f;
        }
        Widgets.Label(label, data.Label);
        TooltipHandler.TipRegion(label, data.Label);
        float valueStart = row.width * .80f;
        float trackWidth = row.width * .49f;
        float valueWidth = row.width * .20f - 22f;
        if (data.WideValue)
        {
            float requiredWidth = Mathf.Min(Text.CalcSize(data.ValueLabel).x + 26f, row.width * .43f);
            float extraWidth = Mathf.Max(0f, requiredWidth - row.width * .20f);
            valueStart -= extraWidth;
            trackWidth -= extraWidth;
            valueWidth += extraWidth;
        }
        Rect track = new(row.x + row.width * .30f, row.y + (row.height - 16f) * .5f, trackWidth, 16f);
        if (data.WeaponTiming is { } timing)
        {
            DrawRangedTimingTrack(row, track, timing);
            TooltipHandler.TipRegion(track, data.Tooltip);
        }
        else if (data.TemperatureRange is FloatRange range)
        {
            float axisMin = Mathf.Min(-100f, range.min), axisMax = Mathf.Max(100f, range.max);
            float start = Mathf.InverseLerp(axisMin, axisMax, range.min), end = Mathf.InverseLerp(axisMin, axisMax, range.max);
            Widgets.DrawBoxSolid(track, new Color(.10f, .11f, .12f));
            Widgets.DrawBoxSolid(new Rect(track.x + track.width * start, track.y,
                Mathf.Max(1f, track.width * (end - start)), track.height), new Color(.20f, .63f, .76f));
            if (data.OptimalTemperatureRange is FloatRange optimal)
                Widgets.DrawBoxSolid(new Rect(track.x + track.width * Mathf.InverseLerp(axisMin, axisMax, optimal.min), track.y + 3f,
                    Mathf.Max(1f, track.width * (optimal.max - optimal.min) / (axisMax - axisMin)), track.height - 6f),
                    new Color(.57f, .83f, .45f));
            TooltipHandler.TipRegion(track, data.Tooltip ?? data.ValueLabel);
            float zeroX = track.x + track.width * Mathf.InverseLerp(axisMin, axisMax, 0f);
            Widgets.DrawBoxSolid(new Rect(zeroX - 1f, track.y - 4f, 2f, track.height + 8f), new Color(.92f, .86f, .62f));
            Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(zeroX - 20f, row.y - 1f, 40f, 14f), "0°C");
            Text.Font = GameFont.Small;
        }
        else
        {
            ProgressAppearance appearance = data.Progress;
            // Reserve the same badge column for every numeric row so all five-cell tracks align.
            float badgeWidth = Mathf.Min(48f, track.width * .3f);
            Rect badge = new(track.xMax - badgeWidth, track.y - 1f, badgeWidth, track.height + 2f);
            track.xMax = badge.xMin - 4f;
            if (appearance.Badge != null)
            {
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleRight;
                GUI.color = appearance.Color;
                Widgets.Label(badge, appearance.Badge);
                GUI.color = Color.white;
                Text.Font = GameFont.Small;
                TooltipHandler.TipRegion(badge, appearance.Tooltip);
            }
            DrawSegmentedProgressBar(track, appearance.Fill, appearance.Color, appearance.PreviousColor);
            TooltipHandler.TipRegion(track, appearance.Tooltip);
        }
        Text.Anchor = TextAnchor.MiddleRight;
        Rect value = new(row.x + valueStart, row.y, Mathf.Max(20f, valueWidth), row.height);
        Widgets.Label(value, data.ValueLabel);
        TooltipHandler.TipRegion(value, data.Tooltip ?? data.Progress?.Tooltip ?? data.ValueLabel);
        Text.Anchor = TextAnchor.UpperLeft;
        if (interactive && data.Link != null && Widgets.ButtonInvisible(label))
            PendingDefJump = data.Link.GetHelpDef();
    }

    private static void DrawRangedTimingTrack(Rect row, Rect track, RangedWeaponTiming timing)
    {
        float zeroX = track.center.x;
        float halfWidth = track.width * .5f;
        float left = halfWidth * Mathf.Clamp01(timing.Warmup.GetValueOrDefault() / RangedTimingHalfScale);
        float right = halfWidth * Mathf.Clamp01(timing.Cooldown.GetValueOrDefault() / RangedTimingHalfScale);
        Widgets.DrawBoxSolid(track, new Color(.10f, .11f, .12f));
        if (left > 0f) Widgets.DrawBoxSolid(new Rect(zeroX - left, track.y, left, track.height), new Color(.86f, .58f, .24f));
        if (right > 0f) Widgets.DrawBoxSolid(new Rect(zeroX, track.y, right, track.height), new Color(.20f, .63f, .76f));
        Widgets.DrawBoxSolid(new Rect(zeroX - 1f, track.y - 2f, 2f, track.height + 4f), new Color(.92f, .86f, .62f));

        Text.Font = GameFont.Tiny;
        Text.Anchor = TextAnchor.MiddleLeft;
        Widgets.Label(new Rect(track.xMin, row.y, halfWidth, 14f), Seconds(RangedTimingHalfScale));
        Text.Anchor = TextAnchor.MiddleCenter;
        Widgets.Label(new Rect(zeroX - 20f, row.y, 40f, 14f), Seconds(0f));
        Text.Anchor = TextAnchor.MiddleRight;
        Widgets.Label(new Rect(zeroX, row.y, halfWidth, 14f), Seconds(RangedTimingHalfScale));
        Text.Font = GameFont.Small;
    }

    private void DrawProgressRowControl(Rect row, PreviewStatRow data, bool interactive)
    {
        bool favorite = RimWikiMod.Settings.FavoriteProgressRows.Contains(data.Id);
        Rect star = new(row.xMax - 18f, row.y + (row.height - 18f) / 2f, 18f, 18f);
        GUI.color = favorite ? new Color(.98f, .76f, .28f) : new Color(.48f, .50f, .52f, .65f);
        Text.Anchor = TextAnchor.MiddleCenter;
        Widgets.Label(star, favorite ? "★" : "☆"); GUI.color = Color.white;
        Rect handle = new(row.x + 2f, row.y, 18f, row.height);
        Widgets.Label(handle, "≡");
        Text.Anchor = TextAnchor.UpperLeft;
        TooltipHandler.TipRegion(star, "RimWiki_ToggleFavorite".Translate(data.Label));
        TooltipHandler.TipRegion(handle, "RimWiki_DragProgressRow".Translate(data.Label));
        if (interactive && Widgets.ButtonInvisible(star))
        {
            if (favorite) RimWikiMod.Settings.FavoriteProgressRows.RemoveAll(id => id == data.Id);
            else RimWikiMod.Settings.FavoriteProgressRows.Add(data.Id);
            RimWikiMod.Settings.Write();
        }
        if (interactive && Event.current.type == EventType.MouseDown && Event.current.button == 0 &&
            handle.Contains(Event.current.mousePosition))
        {
            draggingProgressRow = data.Id;
            draggedRow = data;
            progressDragScrollTime = Time.realtimeSinceStartup;
            dragPointerOffset = Event.current.mousePosition - new Vector2(row.x, row.y);
            Event.current.Use();
        }
    }

    private void CancelProgressDrag()
    {
        draggingProgressRow = null;
        draggedRow = null;
        insertionTarget = null;
        hasInsertionY = false;
        progressDragScrollTime = 0f;
        progressDragPointerInside = false;
    }

    private void MoveProgressRow(string dragged, string target, bool after)
    {
        List<string> order = RimWikiMod.Settings.ProgressRowOrder;
        if (dragged == target || !order.Contains(dragged) || !order.Contains(target)) return;
        order.RemoveAll(id => id == dragged);
        order.Insert(order.IndexOf(target) + (after ? 1 : 0), dragged);
        // Reordering never invalidates numeric/stat caches. Pages missing a row cannot erase its ID.
        foreach (var rows in previewRows.Values)
            rows.Sort((left, right) => order.IndexOf(left.Id).CompareTo(order.IndexOf(right.Id)));
        RimWikiMod.Settings.Write();
    }
}
