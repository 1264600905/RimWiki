using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using Verse;

namespace RimWiki;

public class StringDescTriplet(string stringDesc, string prefix = null, string suffix = null)
{
    public readonly string StringDesc = stringDesc;
    public readonly string Prefix = prefix;
    public readonly string Suffix = suffix;

    private float _height = 0f;
    private bool _heightSet = false;
    private Vector3 _heightWidths;

    public override string ToString()
    {
        var s = new StringBuilder();
        if (Prefix != "")
        {
            s.Append($"{Prefix} ");
        }

        s.Append(StringDesc);
        if (Suffix != "")
        {
            s.Append($" {Suffix}");
        }

        return s.ToString();
    }

    public void Draw(ref Vector2 cur, Vector3 colWidths)
    {
        if (!_heightSet || _heightWidths != colWidths)
        {
            var heights = new List<float>();
            if (!Prefix.NullOrEmpty())
            {
                heights.Add(Text.CalcHeight(Prefix, colWidths.x));
            }

            heights.Add(Text.CalcHeight(StringDesc, colWidths.y));
            if (!Suffix.NullOrEmpty())
            {
                heights.Add(Text.CalcHeight(Suffix, colWidths.z));
            }

            _height = heights.Max();
            _heightSet = true;
            _heightWidths = colWidths;
        }

        if (!Prefix.NullOrEmpty())
        {
            var prefixRect = new Rect(cur.x, cur.y, colWidths.x, _height);
            Widgets.Label(prefixRect, Prefix);
        }

        if (!Suffix.NullOrEmpty())
        {
            var suffixRect = new Rect(cur.x + colWidths.x + colWidths.y + (2 * HelpDetailSection._columnMargin),
                cur.y, colWidths.z, _height);
            Widgets.Label(suffixRect, Suffix);
        }

        var labelRect =
            new Rect(cur.x + colWidths.x + (Prefix.NullOrEmpty() ? 0f : HelpDetailSection._columnMargin),
                cur.y,
                colWidths.y,
                _height);

        Widgets.Label(labelRect, StringDesc);
        cur.y += _height - MainTabWindow_RimWiki.LineHeigthOffset;
    }
}