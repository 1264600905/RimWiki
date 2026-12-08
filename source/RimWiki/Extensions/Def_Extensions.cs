using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public static class Def_Extensions
{
    /// <summary>
    ///     hold a cached list of icons per def
    /// </summary>
    private static readonly Dictionary<Def, Texture2D> _cachedDefIcons = new();

    private static readonly Dictionary<Def, Color> _cachedIconColors = new();

    /// <summary>
    ///     hold a cached list of def -> helpdef links
    /// </summary>
    private static readonly Dictionary<Def, HelpDef> _cachedDefHelpDefLinks = new();
    private static readonly HashSet<string> _iconWarnings = [];

    internal static void ClearCaches()
    {
        _cachedDefIcons.Clear();
        _cachedIconColors.Clear();
        _cachedDefHelpDefLinks.Clear();
        _iconWarnings.Clear();
    }

    /// <param name="def"></param>
    extension(Def def)
    {
        /// <summary>
        ///     Get the label, capitalized and given appropriate styling  bold if def has a helpdef, italic if def has no helpdef
        ///     but does have description.
        /// </summary>
        /// <returns></returns>
        public string LabelStyled()
        {
            if (def.label.NullOrEmpty())
            {
                return string.Empty;
            }

            if (!def.description.NullOrEmpty())
            {
                return "<i>" + def.LabelCap + "</i>";
            }

            return def.LabelCap;
        }

        public void DrawColouredIcon(Rect canvas)
        {
            if (def == null) return;
            Texture2D icon = def.IconTexture();
            if (icon == null || icon == BaseContent.BadTex) return;

            Color previousColor = GUI.color;
            try
            {
                GUI.color = def.IconColor();
                GUI.DrawTexture(canvas, icon, ScaleMode.ScaleToFit);
            }
            finally
            {
                GUI.color = previousColor;
            }
        }

        /// <summary>
        ///     Gets an appropriate drawColor for this def.
        ///     Will use a default stuff or DrawColor, if defined.
        /// </summary>
        /// <returns></returns>
        private Color IconColor()
        {
            if (def == null) return Color.white;

            // check cache
            if (_cachedIconColors.TryGetValue(def, out var color))
            {
                return color;
            }

            // otherwise try to determine icon
            var tdef = def as ThingDef;

            // get product color for recipes
            if (def is RecipeDef rdef && !rdef.products.NullOrEmpty())
            {
                ThingDef product = rdef.products.FirstOrDefault(item => item?.thingDef != null)?.thingDef;
                if (product != null)
                {
                    _cachedIconColors[def] = product.IconColor();
                    return _cachedIconColors[def];
                }
            }

            // get color from final lifestage for pawns
            if (def is PawnKindDef pdef)
            {
                var stage = pdef.lifeStages?.LastOrDefault(item => item?.bodyGraphicData != null);
                if (stage?.bodyGraphicData != null)
                {
                    _cachedIconColors[def] = stage.bodyGraphicData.color;
                    return _cachedIconColors[def];
                }
            }

            if (def is not BuildableDef bdef)
            {
                // if we reach this point, def.IconTexture() would return null. Just store and return white to make sure we don't get weird errors down the line.
                _cachedIconColors.Add(def, Color.white);
                return _cachedIconColors[def];
            }

            // built def != listed def
            if (
                tdef is { entityDefToBuild: not null }
            )
            {
                _cachedIconColors.Add(def, tdef.entityDefToBuild.IconColor());
                return _cachedIconColors[def];
            }

            // graphic.color set?
            if (bdef.graphic != null)
            {
                _cachedIconColors.Add(def, bdef.graphic.color);
                return _cachedIconColors[def];
            }

            // stuff used?
            if (
                tdef is { MadeFromStuff: true }
            )
            {
                try
                {
                    Color stuffColor = GenStuff.DefaultStuffFor(tdef)?.stuffProps?.color ?? Color.white;
                    return _cachedIconColors[def] = stuffColor;
                }
                catch (Exception exception)
                {
                    ReportIconFailure(def, "default material color", exception);
                }
            }

            // all else failed.
            _cachedIconColors.Add(def, Color.white);
            return _cachedIconColors[def];
        }

        /// <summary>
        ///     Get a texture for the def, where defined.
        /// </summary>
        /// <returns></returns>
        public Texture2D IconTexture()
        {
            if (def == null) return null;

            // check cache
            if (_cachedDefIcons.TryGetValue(def, out var texture))
            {
                return texture;
            }

            if (def is GeneDef gene)
            {
                _cachedDefIcons.Add(def, gene.Icon);
                return gene.Icon;
            }

            if (def is AbilityDef ability)
            {
                Texture2D icon = ability.uiIcon == BaseContent.BadTex ? null : ability.uiIcon;
                _cachedDefIcons.Add(def, icon);
                return icon;
            }

            // recipes will be passed icon of first product, if defined.
            if (
                def is RecipeDef rdef &&
                !rdef.products.NullOrEmpty()
            )
            {
                ThingDef product = rdef.products.FirstOrDefault(item => item?.thingDef != null)?.thingDef;
                Texture2D icon = product?.IconTexture();
                _cachedDefIcons[def] = icon;
                return icon;
            }

            // animals need special treatment ( this will still only work for animals, pawns are a whole different can o' worms ).
            if (def is PawnKindDef pdef)
            {
                try
                {
                    var stage = pdef.lifeStages?.LastOrDefault(item => item?.bodyGraphicData != null);
                    Texture2D icon = stage?.bodyGraphicData?.Graphic?.MatSouth?.mainTexture as Texture2D;
                    return _cachedDefIcons[def] = icon == BaseContent.BadTex ? null : icon;
                }
                catch (Exception exception)
                {
                    _cachedDefIcons[def] = null;
                    ReportIconFailure(def, "pawn icon", exception);
                    return null;
                }
            }

            // if not buildable it probably doesn't have an icon.
            if (def is not BuildableDef bdef)
            {
                _cachedDefIcons.Add(def, null);
                return null;
            }

            // if def built != def listed.
            if (
                def is ThingDef tdef
            )
            {
                if (tdef.entityDefToBuild != null)
                {
                    return _cachedDefIcons[def] = tdef.entityDefToBuild.IconTexture();
                }

                // corpses don't have icon
                if (tdef.IsCorpse)
                {
                    _cachedDefIcons[def] = null;
                    return null;
                }
            }

            Texture2D result = bdef.uiIcon == BaseContent.BadTex ? null : bdef.uiIcon;
            _cachedDefIcons[def] = result;
            return result;
        }

        public float StyledLabelAndIconSize()
        {
            var WW = Text.WordWrap;
            Text.WordWrap = false;
            try
            {
                return Text.CalcSize(def.LabelStyled()).x + (def.IconTexture() == null ? 0 : 20);
            }
            finally
            {
                Text.WordWrap = WW;
            }
        }

        /// <summary>
        ///     Get the helpdef associated with the current def, or null if none exists.
        /// </summary>
        /// <returns></returns>
        public HelpDef GetHelpDef()
        {
            if (def == null) return null;

            if (_cachedDefHelpDefLinks.TryGetValue(def, out var helpDef))
            {
                return helpDef;
            }

            _cachedDefHelpDefLinks.Add(def,
                DefDatabase<HelpDef>.AllDefsListForReading.FirstOrDefault(hd => !hd.IsActionVerb && hd.keyDef == def));
            return _cachedDefHelpDefLinks[def];
        }
    }

    private static void ReportIconFailure(Def def, string phase, Exception exception)
    {
        string key = $"{def.defName}/{phase}";
        if (!_iconWarnings.Add(key)) return;
        string message = $"[RimWiki] Failed to read {phase} for {def.defName}, mod={def.modContentPack?.PackageId}";
        Log.Warning(Prefs.DevMode ? $"{message}: {exception}" : $"{message}: {exception.Message}");
    }
}
