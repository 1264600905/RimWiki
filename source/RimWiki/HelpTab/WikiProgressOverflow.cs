using System;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    private sealed record ProgressAppearance(float Fill, Color Color, Color? PreviousColor,
        string Badge, string Tooltip);

    // Keep the full ratio in cached rows. Clamp only the final visible layer, not the source value.
    private static float ProgressRatio(float value, float maximum)
    {
        if (!float.IsFinite(value) || !float.IsFinite(maximum) || maximum <= 0f) return 0f;
        return (float)Math.Min(Math.Abs((double)value) / maximum, float.MaxValue);
    }

    private static Color OverflowColor(int tube, bool negative)
    {
        if (negative) return new Color(.86f, .24f, .22f);
        return ((tube - 2) % 3) switch
        {
            0 => new Color(100f / 255f, 184f / 255f, 199f / 255f),
            1 => new Color(174f / 255f, 135f / 255f, 210f / 255f),
            _ => new Color(226f / 255f, 197f / 255f, 110f / 255f)
        };
    }

    private static ProgressAppearance BuildProgressAppearance(PreviewStatRow row)
    {
        double ratio = float.IsFinite(row.Fill) ? Math.Abs((double)row.Fill) : 0d;
        string tooltip = row.Tooltip ?? row.ValueLabel;
        tooltip += "\n" + "RimWiki_ProgressRatio".Translate((ratio * 100d).ToString("0.##"));
        if (ratio <= 1d)
            return new ProgressAppearance((float)ratio, ProgressColor((float)ratio, row.Negative), null, null, tooltip);

        // Each tube is an absolute five-fold scale: X1=100%, X2=500%,
        // X3=2500%, X4=12500%, X5=62500%. The next tube's first cell
        // therefore equals the complete previous tube.
        int tube = 1;
        double capacity = 1d;
        while (ratio > capacity && tube < 5)
        {
            capacity *= 5d;
            tube++;
        }

        float fill = Mathf.Clamp01((float)(ratio / capacity));
        Color color = OverflowColor(tube, row.Negative);
        Color previous = tube == 2 ? ProgressColor(1f, row.Negative) : OverflowColor(tube - 1, row.Negative);
        string tubeNumber = tube.ToString();
        string badge = "RimWiki_ProgressTubeBadge".Translate(tubeNumber);
        tooltip += "\n" + "RimWiki_ProgressOverflowHint".Translate(tubeNumber, (capacity * 100d).ToString("0.##"));
        return new ProgressAppearance(fill, color, previous, badge, tooltip);
    }
}
