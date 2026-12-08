using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    // Session-only references; none of these become persistent page identities.
    private sealed class ActionThingContext(Thing source, Thing inner)
    {
        public readonly Thing Source = source;
        public readonly Thing Inner = inner;
        public readonly Game Game = Current.Game;
        public float NextRefresh;
        public string Text;
        public List<DetailRow> Rows = [];
    }
    private ActionThingContext actionThingContext;

    private static string ReadActionCharges(Thing inner)
    {
        CompApparelVerbOwner_Charged charged = inner.TryGetComp<CompApparelVerbOwner_Charged>();
        return charged == null ? null : "RimWiki_ActionCurrentCharges".Translate(charged.RemainingCharges, charged.MaxCharges);
    }

    private void RefreshActionCharges(ThingView view)
    {
        try
        {
            string text = ReadActionCharges(view.Inner);
            if (view.ActionChargeText == text) return;
            view.ActionChargeText = text;
            view.ActionChargeRows = text == null ? [] : [new DetailRow("RimWiki_ActionRemaining".Translate(), text, null, null)];
        }
        catch (Exception exception) { ReportAbilityLinkFailure(view.Inner.def.defName + "/action-charges", exception); }
    }

    private void PrepareActionThingJump(HelpDef destination)
    {
        if (!destination.IsActionVerb) { actionThingContext = null; return; }
        if (IsThingView && thingView.Inner.def == destination.ActionSourceDef)
            actionThingContext = new ActionThingContext(thingView.Source, thingView.Inner);
        else if (actionThingContext?.Inner.def != destination.ActionSourceDef) actionThingContext = null;
    }

    private void DrawActualActionCharges(ref Vector2 cur, float width, HelpDef help)
    {
        ActionThingContext context = actionThingContext;
        if (context == null || context.Inner.def != help.ActionSourceDef) return;
        if (context.Game != Current.Game || context.Source.Destroyed || context.Inner.Destroyed)
        {
            actionThingContext = null;
            return;
        }
        if (Time.realtimeSinceStartup >= context.NextRefresh)
        {
            context.NextRefresh = Time.realtimeSinceStartup + 1f;
            try
            {
                string text = ReadActionCharges(context.Inner);
                if (context.Text != text)
                {
                    context.Text = text;
                    context.Rows = text == null ? [] : [new DetailRow("RimWiki_ActionRemaining".Translate(), text, null, null)];
                }
            }
            catch (Exception exception) { ReportActionReadFailure(help, "actual-charges", exception); }
        }
        DrawDetailRows(ref cur, width, context.Rows);
    }
}
