using System.Collections.Generic;
using System.Linq;
using System;
using UnityEngine;
using Verse;

namespace RimWiki;

public sealed class WikiModFilterDialog : Window
{
    private const float RowHeight = 32f;
    private readonly List<ModEntry> entries;
    private readonly RimWikiSettings settings;
    private readonly Action onSelectionChanged;
    private Vector2 scrollPosition;
    private string search = "";

    public override Vector2 InitialSize => new(620f, 700f);

    public WikiModFilterDialog(RimWikiSettings settings, Action onSelectionChanged)
    {
        this.settings = settings;
        this.onSelectionChanged = onSelectionChanged;
        entries = DefDatabase<HelpDef>.AllDefsListForReading
            .Where(help => help.keyDef?.modContentPack != null)
            .GroupBy(help => help.keyDef.modContentPack.PackageId)
            .Select(group => new ModEntry(
                group.Key,
                group.First().keyDef.modContentPack.Name,
                group.Count()))
            .OrderBy(entry => entry.Name)
            .ToList();

        doCloseX = true;
        closeOnCancel = true;
        closeOnClickedOutside = true;
        absorbInputAroundWindow = true;
        forcePause = false;
    }

    public override void DoWindowContents(Rect inRect)
    {
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0f, 0f, inRect.width, 32f), "RimWiki_ModFilterTitle".Translate());
        Text.Font = GameFont.Small;

        float controlY = 38f;
        float buttonWidth = (inRect.width - 8f) / 2f;
        if (Widgets.ButtonText(new Rect(0f, controlY, buttonWidth, 30f), "RimWiki_SelectAll".Translate()))
        {
            settings.HiddenModPackageIds.Clear();
            settings.Write();
            onSelectionChanged?.Invoke();
        }

        if (Widgets.ButtonText(new Rect(buttonWidth + 8f, controlY, buttonWidth, 30f), "RimWiki_ClearAll".Translate()))
        {
            settings.HiddenModPackageIds = entries.Select(entry => entry.PackageId).ToList();
            settings.Write();
            onSelectionChanged?.Invoke();
        }

        controlY += 36f;
        search = Widgets.TextField(new Rect(0f, controlY, inRect.width, 30f), search);
        controlY += 36f;

        Rect outRect = new(0f, controlY, inRect.width, inRect.height - controlY - 8f);
        float visibleCount = entries.Count(entry => MatchesSearch(entry));
        Rect viewRect = new(0f, 0f, outRect.width - 16f, visibleCount * RowHeight);
        Widgets.BeginScrollView(outRect, ref scrollPosition, viewRect);

        float y = 0f;
        foreach (ModEntry entry in entries.Where(MatchesSearch))
        {
            bool selected = settings.IncludesMod(entry.PackageId);
            Rect row = new(0f, y, viewRect.width, RowHeight);
            Widgets.CheckboxLabeled(row, $"{entry.Name} ({entry.Count})", ref selected);
            if (selected != settings.IncludesMod(entry.PackageId))
            {
                if (selected)
                {
                    settings.HiddenModPackageIds.Remove(entry.PackageId);
                }
                else if (!settings.HiddenModPackageIds.Contains(entry.PackageId))
                {
                    settings.HiddenModPackageIds.Add(entry.PackageId);
                }

                settings.Write();
                onSelectionChanged?.Invoke();
            }

            y += RowHeight;
        }

        Widgets.EndScrollView();
    }

    private bool MatchesSearch(ModEntry entry)
    {
        return string.IsNullOrEmpty(search) ||
               entry.Name.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               entry.PackageId.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private sealed record ModEntry(string PackageId, string Name, int Count);
}
