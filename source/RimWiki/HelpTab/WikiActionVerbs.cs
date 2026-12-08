using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimWiki;

// Reads configuration only. Never constructs a Verb, Pawn, command or effect.
internal static class WikiActionVerbs
{
    private static readonly Dictionary<HelpDef, Texture2D> iconCache = [];
    internal static VerbProperties Properties(HelpDef help)
    {
        var verbs = help.ActionSourceDef?.Verbs;
        return verbs != null && help.ActionVerbIndex >= 0 && help.ActionVerbIndex < verbs.Count
            ? verbs[help.ActionVerbIndex] : null;
    }

    internal static string Kind(VerbProperties verb)
    {
        Type type = verb?.verbClass;
        if (type == null) return "RimWiki_ActionGeneric".Translate();
        string key = typeof(Verb_Jump).IsAssignableFrom(type) ? "RimWiki_ActionJump" :
            typeof(Verb_DeployBroadshield).IsAssignableFrom(type) ? "RimWiki_ActionShield" :
            typeof(Verb_CastTargetEffect).IsAssignableFrom(type) ? "RimWiki_ActionTargetEffect" :
            typeof(Verb_Spawn).IsAssignableFrom(type) ? "RimWiki_ActionSpawn" :
            typeof(Verb_LaunchProjectile).IsAssignableFrom(type) ? "RimWiki_ActionProjectile" : "RimWiki_ActionGeneric";
        return key.Translate();
    }

    internal static string Label(VerbProperties verb, int index) => !verb.label.NullOrEmpty()
        ? verb.label.CapitalizeFirst() : verb.spawnDef != null
            ? "RimWiki_ActionSpawnNamed".Translate(verb.spawnDef.LabelCap) : "RimWiki_ActionUnnamed".Translate(Kind(verb), index + 1);

    internal static Texture2D Icon(HelpDef help)
    {
        if (iconCache.TryGetValue(help, out Texture2D cached)) return cached;
        var verb = Properties(help);
        // Match CompApparelVerbOwner's native precedence without instantiating a Verb.
        Texture2D icon = verb != null && !verb.commandIcon.NullOrEmpty()
            ? ContentFinder<Texture2D>.Get(verb.commandIcon, false) : verb?.defaultProjectile?.uiIcon;
        if (icon == null || icon == BaseContent.BadTex) icon = help.ActionSourceDef?.uiIcon;
        if (icon == BaseContent.BadTex) icon = null;
        if (iconCache.Count >= 256) iconCache.Clear();
        return iconCache[help] = icon;
    }

    internal static void ClearCache() => iconCache.Clear();
}
