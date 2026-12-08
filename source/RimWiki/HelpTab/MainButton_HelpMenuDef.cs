using RimWorld;
using UnityEngine;

namespace RimWiki;

public class MainButton_RimWikiDef : MainButtonDef
{
    public readonly float listWidth = MainTabWindow_RimWiki.MinListWidth;
    public readonly bool pauseGame = false;

    public Vector2 windowSize = new(MainTabWindow_RimWiki.MinWidth, MainTabWindow_RimWiki.MinHeight);
}