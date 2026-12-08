using System;
using Verse;
using HarmonyLib;

namespace RimWiki;

public class RimWikiMod : Mod
{
    public static RimWikiSettings Settings { get; private set; }

    public RimWikiMod(ModContentPack mcp) : base(mcp)
    {
        Settings = GetSettings<RimWikiSettings>();
        LongEventHandler.QueueLongEvent(HelpBuilder.ResolveImpliedDefs, "BuildingHelpDatabase", false, null);

        var harmony = new Harmony("trigger.RimWiki.InspectAndPreview");
        TryInstallPatch(harmony, typeof(WikiPreviewTraitsPatch));
        if (TryInstallPatch(harmony, typeof(WikiInspectNavigationPatch)))
        {
            TryInstallPatch(harmony, typeof(WikiInspectButtonPatch));
            TryInstallPatch(harmony, typeof(RimHudWikiInspectButtonsPatch));
        }
    }

    private static bool TryInstallPatch(Harmony harmony, Type patch)
    {
        try
        {
            harmony.CreateClassProcessor(patch).Patch();
            return true;
        }
        catch (Exception exception)
        {
            Log.Warning($"[RimWiki] Could not install {patch.Name}: {exception}");
            return false;
        }
    }

    public static bool IncludesPackage(string packageId)
    {
        return Settings == null || Settings.IncludesMod(packageId);
    }
}
