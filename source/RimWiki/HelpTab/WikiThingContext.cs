using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimWiki;

public partial class MainTabWindow_RimWiki
{
    internal static int CacheGeneration => cacheGeneration;

    private sealed class ThingView
    {
        public Thing Source;
        public Thing Inner;
        public Game Game;
        public HelpDef Help;
        public ThingDef Stuff;
        public QualityCategory Quality;
        public bool HasQuality;
        public bool HasWeaponTraits;
        public string Report;
        public string Language;
        public List<WeaponTraitDef> Unique = [];
        public List<WeaponTraitDef> Persona = [];
        public float NextRefresh;
        public int Generation = -1;
        public List<DetailRow> Controls = [];
        public List<AbilityDef> AbilityDefs = [];
        public List<AbilityLink> AbilityLinks;
        public List<DetailRow> ActionChargeRows = [];
        public string ActionChargeText;
    }
    private ThingView thingView;
    private bool IsThingView => thingView != null && thingView.Help == SelectedHelpDef;

    internal void OpenForThing(Thing source, HelpDef help)
    {
        if (source == null || source.Destroyed || help == null) return;
        NavigationEntry previous = null;
        if (IsCurrentNavigationGame && SelectedHelpDef != null &&
            (SelectedHelpDef != help || !IsThingView || thingView.Source != source))
        {
            previous = CaptureNavigationEntry();
        }

        // PreOpen restores the last selection, so capture it before opening the tab.
        Find.MainTabsRoot.SetCurrentTab(def);

        if (previous != null) AddBackNavigation(previous);
        SetSelectedHelpDef(help, recordHistory: false);
        NavigationVisibleTarget = help;
        Filter(retainNavigation: true);
        _jump = true;
        if (help.category != null) help.category.Expanded = true;
        foreach (var category in CachedHelpCategories.Where(m => m.HelpCategories.Contains(help.category)))
            category.Expanded = true;
        ExpandStoragePath(CachedStorageItems, help);
        SetThingViewIfAvailable(source, help);
        DisplayScrollPos = Vector2.zero;
        selectionRowsDirty = true;
    }

    private void SetThingViewIfAvailable(Thing source, HelpDef help)
    {
        if (source == null || source.Destroyed) return;
        Thing inner = source.GetInnerIfMinified();
        if (inner == null || inner.Destroyed) return;

        thingView = new ThingView { Source = source, Inner = inner, Game = Current.Game, Help = help };
        PreviewHelpDef = null;
        RefreshThingView(true);
    }

    private void ClearThingView()
    {
        thingView = null;
        PreviewHelpDef = null;
        previewRequestDef = null;
    }

    private void RefreshThingView(bool force = false)
    {
        if (thingView == null) return;
        if (thingView.Help != SelectedHelpDef)
        {
            ClearThingView();
            return;
        }
        ThingView view = thingView;
        if (view.Game != Current.Game || view.Source.Destroyed || view.Inner.Destroyed)
        {
            ClearThingView();
            Messages.Message("RimWiki_ThingUnavailable".Translate(), MessageTypeDefOf.NeutralEvent, false);
            return;
        }
        if (!force && Time.realtimeSinceStartup < view.NextRefresh) return;
        view.NextRefresh = Time.realtimeSinceStartup + 1f;
        Thing inner = view.Inner;
        ThingDef stuff = inner is IConstructible constructible ? constructible.EntityToBuildStuff() : inner.Stuff;
        bool hasQuality = inner.TryGetQuality(out QualityCategory quality);
        var uniqueComp = inner.TryGetComp<CompUniqueWeapon>();
        var personaComp = inner.TryGetComp<CompBladelinkWeapon>();
        var unique = uniqueComp?.TraitsListForReading;
        var persona = personaComp?.TraitsListForReading;
        string language = LanguageDatabase.activeLanguage?.folderName;
        bool reportChanged = force || view.Generation != cacheGeneration || view.Language != language ||
            !SameTraits(view.Unique, unique) || !SameTraits(view.Persona, persona);
        RefreshThingAbilities(view, force || view.Generation != cacheGeneration || view.Language != language);
        RefreshActionCharges(view);
        bool valuesChanged = force || view.Stuff != stuff || view.Quality != quality || view.HasQuality != hasQuality;
        view.Stuff = stuff;
        view.Quality = quality;
        view.HasQuality = hasQuality;
        view.HasWeaponTraits = uniqueComp != null || personaComp != null;
        if (reportChanged)
        {
            view.Unique = unique?.ToList() ?? [];
            view.Persona = persona?.ToList() ?? [];
            // Use the same vanilla report formatter with only the actual saved traits.
            // Do not alter the original comp or use the real weapon as a stat preview.
            view.Report = string.Join("\n\n", new[] {
                ActualWeaponReport(uniqueComp, view.Unique, false),
                ActualWeaponReport(personaComp, view.Persona, true) }.Where(t => !t.NullOrEmpty()));
            view.Language = language;
            view.Generation = cacheGeneration;
        }
        if (valuesChanged)
        {
            previewRequestDef = null;
            ContentHeight = 9999f;
        }
        if (valuesChanged || reportChanged)
        {
            view.Controls.Clear();
            if (view.Stuff != null) view.Controls.Add(new DetailRow("RimWiki_MaterialLabel".Translate(), view.Stuff.LabelCap, null, null));
            if (view.HasQuality) view.Controls.Add(new DetailRow("RimWiki_QualityLabel".Translate(),
                view.Quality.GetLabel().CapitalizeFirst(), null, null));
        }
        ApplyThingPreview();
    }

    private string ActualWeaponReport(ThingComp comp, List<WeaponTraitDef> traits, bool persona)
    {
        if (comp == null || traits.Count == 0) return "";
        try
        {
            if (!persona || Find.FactionManager != null)
            {
                string label = (persona ? "Stat_Thing_PersonaWeaponTrait_Label" : "Stat_ThingUniqueWeaponTrait_Label")
                    .Translate().CapitalizeFirst();
                var entry = comp.SpecialDisplayStats().FirstOrDefault(e => e.LabelCap == label);
                if (entry != null) return entry.GetExplanationText(default);
            }
        }
        catch (System.Exception exception)
        {
            string key = comp.parent.def.defName + "/actual/" + persona;
            if (weaponReportWarnings.Add(key)) Log.Warning($"[RimWiki] Actual weapon report fallback {key}: {exception}");
        }
        return WeaponReport(comp.parent.def, traits, persona);
    }

    private static bool SameTraits(List<WeaponTraitDef> previous, List<WeaponTraitDef> current) =>
        current == null ? previous.Count == 0 : previous.SequenceEqual(current);

    private void ApplyThingPreview()
    {
        if (!IsThingView) return;
        PreviewHelpDef = SelectedHelpDef;
        PreviewStuff = thingView.Stuff;
        PreviewStuffExplicit = PreviewStuff != null;
        PreviewQuality = thingView.HasQuality ? thingView.Quality : QualityCategory.Normal;
    }

    private void DrawThingControls(ref Vector2 cur, float width)
    {
        if (thingView.Controls.Count == 0) return;
        DrawDetailRows(ref cur, width, thingView.Controls);
        cur.y += 10f;
    }
}
