using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

// Only suppress random traits while constructing our own unspawned numerical preview.
// The original Def and every real weapon retain their normal generation/stat behavior.
internal static class WikiPreviewScope
{
    [ThreadStatic] private static int depth;
    internal static bool Active => depth > 0;
    internal static Thing MakeThing(ThingDef def, ThingDef stuff)
    {
        depth++;
        try { return ThingMaker.MakeThing(def, stuff); }
        finally { depth--; }
    }
}

[HarmonyPatch]
internal static class WikiPreviewTraitsPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(CompUniqueWeapon), nameof(CompUniqueWeapon.PostPostMake));
        yield return AccessTools.Method(typeof(CompBladelinkWeapon), nameof(CompBladelinkWeapon.PostPostMake));
    }
    private static bool Prefix() => !WikiPreviewScope.Active;
}

[HarmonyPatch(typeof(MainTabWindow_Inspect), nameof(MainTabWindow_Inspect.DoInspectPaneButtons))]
internal static class WikiInspectButtonPatch
{
    private static Thing lastSelection;
    private static Game lastGame;
    private static int lastGeneration = -1;
    private static HelpDef target;
    private static Thing pendingSource;
    private static HelpDef pendingHelp;

    internal static HelpDef ResolveSelection()
    {
        Thing selected = Find.Selector?.SingleSelectedThing;
        if (selected == null || selected.Destroyed) return null;
        if (selected == lastSelection && lastGame == Current.Game &&
            lastGeneration == MainTabWindow_RimWiki.CacheGeneration) return target;
        lastSelection = selected;
        lastGame = Current.Game;
        lastGeneration = MainTabWindow_RimWiki.CacheGeneration;
        target = null;
        Thing inner = selected.GetInnerIfMinified();
        target = inner is Pawn pawn
            ? pawn.kindDef?.GetHelpDef() ?? pawn.def.GetHelpDef()
            : (inner.def.entityDefToBuild ?? inner.def).GetHelpDef();
        return target;
    }

    // Reserve the new slot immediately left of i. The original i stays in place,
    // while rename/hostility/etc. use the shifted starting position automatically.
    private static float StartingOffset(ref float lineEndWidth)
    {
        if (ResolveSelection() == null) return 48f;
        lineEndWidth += 24f;
        return 72f;
    }

    internal static bool DrawButtons(float x, float y, Thing selected)
    {
        HelpDef help = ResolveSelection();
        if (help != null && DrawWikiButton(new Rect(x, y, 24f, 24f), selected, help)) return false;
        return Widgets.InfoCardButton(x + (help != null ? 24f : 0f), y, selected);
    }

    internal static bool DrawWikiButton(Rect button, Thing selected, HelpDef help)
    {
        TooltipHandler.TipRegion(button, "RimWiki_OpenSelectedThing".Translate());
        if (!Widgets.ButtonImage(button, ResourceBank.Icon.Wiki)) return false;
        // Capture now, navigate only after the enclosing inspect pane has finished.
        pendingSource = selected;
        pendingHelp = help;
        if (Event.current.type != EventType.Used) Event.current.Use();
        return true;
    }

    [HarmonyPriority(Priority.Last)]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var info = AccessTools.Method(typeof(Widgets), nameof(Widgets.InfoCardButton),
            new[] { typeof(float), typeof(float), typeof(Thing) });
        int offsets = code.Count(i => i.opcode == OpCodes.Ldc_R4 && Equals(i.operand, 48f));
        int calls = code.Count(i => i.Calls(info));
        int offsetIndex = code.FindIndex(i => i.opcode == OpCodes.Ldc_R4 && Equals(i.operand, 48f));
        int infoIndex = code.FindIndex(i => i.Calls(info));
        if (offsets != 1 || calls != 1 || offsetIndex >= infoIndex)
        {
            Log.WarningOnce("[RimWiki] Inspect button layout changed; optional Wiki shortcut skipped.", 19302052);
            return code;
        }

        CodeInstruction offset = code[offsetIndex];
        var computeOffset = new CodeInstruction(OpCodes.Call,
            AccessTools.Method(typeof(WikiInspectButtonPatch), nameof(StartingOffset)));
        // Keep branches targeting the old constant on the new argument load.
        computeOffset.blocks.AddRange(offset.blocks.FindAll(block => block.blockType == ExceptionBlockType.EndExceptionBlock));
        offset.blocks.RemoveAll(block => block.blockType == ExceptionBlockType.EndExceptionBlock);
        offset.opcode = OpCodes.Ldarg_2;
        offset.operand = null;
        code[infoIndex].opcode = OpCodes.Call;
        code[infoIndex].operand = AccessTools.Method(typeof(WikiInspectButtonPatch), nameof(DrawButtons));
        code.Insert(offsetIndex + 1, computeOffset);
        return code;
    }

    internal static void FinishNavigation()
    {
        Thing source = pendingSource;
        HelpDef help = pendingHelp;
        pendingSource = null;
        pendingHelp = null;
        if (source == null || source.Destroyed || help == null) return;
        try
        {
            var button = DefDatabase<MainButtonDef>.GetNamedSilentFail("RimWiki");
            if (button?.TabWindow is MainTabWindow_RimWiki wiki) wiki.OpenForThing(source, help);
        }
        catch (Exception exception)
        {
            Log.ErrorOnce($"[RimWiki] Could not open selected thing: {exception}", 19302051);
        }
    }
}

// RimHUD replaces InspectPaneUtility.InspectPaneOnGUI, so the vanilla patch above
// is bypassed while its custom inspect pane is active. Keep this optional and
// reflection-based: RimHUD is not a compile-time dependency of RimWiki.
[HarmonyPatch]
internal static class RimHudWikiInspectButtonsPatch
{
    private static readonly MethodInfo InfoCard = AccessTools.Method(typeof(Widgets), nameof(Widgets.InfoCardButton),
        new[] { typeof(float), typeof(float), typeof(Thing) });
    private static readonly MethodInfo RimHudDraw = ResolveRimHudDraw();

    private static MethodInfo ResolveRimHudDraw()
    {
        Type buttons = AccessTools.TypeByName("RimHUD.Interface.Screen.InspectPaneButtons");
        if (buttons == null) return null;
        MethodInfo draw = buttons.GetMethods(AccessTools.all)
            .FirstOrDefault(method => method.Name == "Draw" && method.IsStatic && method.ReturnType == typeof(void) &&
                method.GetParameters() is { Length: 3 } parameters &&
                parameters[0].ParameterType == typeof(Rect) &&
                parameters[1].ParameterType == typeof(IInspectPane) &&
                parameters[2].ParameterType == typeof(float).MakeByRefType());
        if (draw != null && draw.ReturnType == typeof(void)) return draw;
        Log.WarningOnce("[RimWiki] RimHUD Draw signature changed; optional Wiki shortcut skipped.", 19302053);
        return null;
    }

    [HarmonyPrepare]
    private static bool Prepare()
    {
        return RimHudDraw != null;
    }

    [HarmonyTargetMethod]
    private static MethodBase TargetMethod() => RimHudDraw;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        List<CodeInstruction> code = instructions.ToList();
        if (code.Count(instruction => instruction.Calls(InfoCard)) != 1)
        {
            Log.WarningOnce("[RimWiki] RimHUD info-card layout changed; optional Wiki shortcut skipped.", 19302054);
            return code;
        }
        List<CodeInstruction> result = [];
        MethodInfo replacement = AccessTools.Method(typeof(RimHudWikiInspectButtonsPatch), nameof(DrawInfoAndWiki));
        foreach (CodeInstruction instruction in code)
        {
            if (instruction.Calls(InfoCard))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = replacement;
                result.Add(instruction);
                // GetRowRect has already charged the info-card slot. Charge the
                // extra 24 px icon plus 4 px spacing after the wrapper call.
                result.Add(new CodeInstruction(OpCodes.Ldarg_2));
                result.Add(new CodeInstruction(OpCodes.Call,
                    AccessTools.Method(typeof(RimHudWikiInspectButtonsPatch), nameof(ReserveWikiSlot))));
                continue;
            }
            result.Add(instruction);
        }
        Log.Message("[RimWiki] RimHUD Pawn Wiki shortcut installed (one info-card call, shared navigation queue).");
        return result;
    }

    private static bool DrawInfoAndWiki(float x, float y, Thing selected)
    {
        HelpDef help = selected is Pawn ? WikiInspectButtonPatch.ResolveSelection() : null;
        if (help != null)
        {
            if (WikiInspectButtonPatch.DrawWikiButton(new Rect(x - 28f, y, 24f, 24f), selected, help)) return false;
        }
        return Widgets.InfoCardButton(x, y, selected);
    }

    private static void ReserveWikiSlot(ref float offset)
    {
        if (Find.Selector?.SingleSelectedThing is Pawn && WikiInspectButtonPatch.ResolveSelection() != null)
            offset += 28f;
    }
}

// Run only after InspectPaneOnGUI's finally has ended its GUI group.
[HarmonyPatch(typeof(InspectPaneUtility), nameof(InspectPaneUtility.InspectPaneOnGUI))]
internal static class WikiInspectNavigationPatch
{
    private static void Postfix() => WikiInspectButtonPatch.FinishNavigation();
}
