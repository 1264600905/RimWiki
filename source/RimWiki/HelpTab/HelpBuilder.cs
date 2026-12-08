using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimWiki;

public static class HelpBuilder
{
    //[Unsaved]

    private static readonly string HelpPostFix = "_HelpCategoryDef",

        // items
        ApparelHelp = $"Apparel{HelpPostFix}",
        BodyPartHelp = $"BodyPart{HelpPostFix}",
        DrugHelp = $"Drug{HelpPostFix}",
        MealHelp = $"Meal{HelpPostFix}",
        WeaponHelp = $"Weapon{HelpPostFix}",
        StuffHelp = $"Stuff{HelpPostFix}",

        // flora and fauna
        TerrainHelp = $"Terrain{HelpPostFix}",
        Plants = $"Plants{HelpPostFix}",
        Animals = $"Animals{HelpPostFix}",
        Humanoids = $"Humanoids{HelpPostFix}",
        Mechanoids = $"Mechanoids{HelpPostFix}",
        Biomes = $"Biomes{HelpPostFix}",

        // recipes and research
        RecipeHelp = $"Recipe{HelpPostFix}";

    private static readonly Dictionary<string, string> legacyRecipePageNames = new(StringComparer.Ordinal);

    public static void ResolveImpliedDefs()
    {
        WikiDefRelationIndex.Rebuild();

        // Items
        ResolveApparel();
        ResolveBodyParts();
        ResolveDrugs();
        ResolveMeals();
        ResolveWeapons();
        ResolveRemainingItems();

        ResolveStuff();

        // Buildings
        ResolveBuildings();
        ResolveTurretEntries();
        ResolveMinifiableOnly();

        // Terrain
        ResolveTerrain();

        // flora and fauna
        ResolvePlants();
        ResolvePawnkinds();
        ResolveBiomes();

        // Recipes
        ResolveRecipes();

        // Research
        ResolveResearch();

        ResolveGenes();
        ResolveTraits();
        ResolveSkills();
        ResolveActionVerbs();

        // Rebuild help caches
        ResolveReferences();
    }

    private static void ResolveReferences()
    {
        HelpDef.SetSpecialWeaponDefs(FindWeaponsReservedForMechsAndTurrets());

        foreach (HelpDef helpDef in DefDatabase<HelpDef>.AllDefsListForReading)
        {
            helpDef.ResearchInfo = WikiResearchInfo.For(helpDef.keyDef);
        }

        foreach (var helpCategory in DefDatabase<HelpCategoryDef>.AllDefsListForReading)
        {
            helpCategory.Recache();
        }

        MainTabWindow_RimWiki.RebuildAbilityLinks();
        MainTabWindow_RimWiki.RebuildTechprintLinks();
        MainTabWindow_RimWiki.RebuildActionVerbLinks();
        MainTabWindow_RimWiki.Recache(rebuildRelationIndexes: false);
    }

    private static HashSet<ThingDef> FindWeaponsReservedForMechsAndTurrets()
    {
        HashSet<ThingDef> mechWeapons = [];
        foreach (PawnKindDef kind in DefDatabase<PawnKindDef>.AllDefsListForReading
                     .Where(kind => kind.race?.race?.IsMechanoid == true && !kind.weaponTags.NullOrEmpty()))
        {
            foreach (ThingDef weapon in DefDatabase<ThingDef>.AllDefsListForReading
                         .Where(thing => thing.IsWeapon && thing.weaponTags != null &&
                                         thing.weaponTags.Any(kind.weaponTags.Contains)))
            {
                mechWeapons.Add(weapon);
            }
        }

        HashSet<ThingDef> humanOrAnimalWeapons = DefDatabase<PawnKindDef>.AllDefsListForReading
            .Where(kind => kind.race?.race != null && !kind.race.race.IsMechanoid && !kind.weaponTags.NullOrEmpty())
            .SelectMany(kind => DefDatabase<ThingDef>.AllDefsListForReading.Where(thing =>
                thing.IsWeapon && thing.weaponTags != null && thing.weaponTags.Any(kind.weaponTags.Contains)))
            .ToHashSet();

        HashSet<ThingDef> turretWeapons = DefDatabase<ThingDef>.AllDefsListForReading
            .Where(thing => thing.category == ThingCategory.Building && thing.building?.turretGunDef != null)
            .Select(thing => thing.building.turretGunDef)
            .ToHashSet();

        mechWeapons.UnionWith(turretWeapons);
        mechWeapons.ExceptWith(humanOrAnimalWeapons);
        return mechWeapons;
    }

    private static void ResolveApparel()
    {
        // Get list of things
        var thingDefs =
            DefDatabase<ThingDef>.AllDefsListForReading.Where(t =>
                t.thingClass == typeof(Apparel)
            ).ToList();

        if (thingDefs.NullOrEmpty())
        {
            return;
        }

        // Get help category
        var helpCategoryDef = HelpCategoryForKey(ApparelHelp, ResourceBank.String.AutoHelpSubCategoryApparel,
            ResourceBank.String.AutoHelpCategoryItems);

        // Scan through all possible buildable defs and auto-generate help
        ResolveDefList(
            thingDefs,
            helpCategoryDef
        );
    }

    private static void ResolveBodyParts()
    {
        // Get list of things
        var thingDefs = (
            from thing in DefDatabase<ThingDef>.AllDefsListForReading
            where typeof(ThingWithComps).IsAssignableFrom(thing.thingClass) && thing.IsImplant()
            select thing
        ).ToList();

        if (thingDefs.NullOrEmpty())
        {
            return;
        }

        // Get help category
        var helpCategoryDef = HelpCategoryForKey(BodyPartHelp, ResourceBank.String.AutoHelpSubCategoryBodyParts,
            ResourceBank.String.AutoHelpCategoryItems);

        // Scan through all possible buildable defs and auto-generate help
        ResolveDefList(
            thingDefs,
            helpCategoryDef
        );
    }

    private static void ResolveDrugs()
    {
        // Get list of things
        var thingDefs = (
            from thing in DefDatabase<ThingDef>.AllDefsListForReading
            where thing.IsIngestible && thing.IsDrug
            select thing
        ).ToList();

        if (thingDefs.NullOrEmpty())
        {
            return;
        }

        // Get help category
        var helpCategoryDef = HelpCategoryForKey(DrugHelp, ResourceBank.String.AutoHelpSubCategoryDrugs,
            ResourceBank.String.AutoHelpCategoryItems);

        // Scan through all possible buildable defs and auto-generate help
        ResolveDefList(
            thingDefs,
            helpCategoryDef
        );
    }

    private static void ResolveMeals()
    {
        // Get list of things
        var thingDefs = (
            from thing in DefDatabase<ThingDef>.AllDefsListForReading
            where thing.IsNutritionGivingIngestible
                  && !thing.IsDrug && thing.category != ThingCategory.Plant
                  && !typeof(Corpse).IsAssignableFrom(thing.thingClass)
                  && !thing.IsCorpse
            select thing
        ).ToList();

        if (thingDefs.NullOrEmpty())
        {
            return;
        }

        // Get help category
        var helpCategoryDef = HelpCategoryForKey(MealHelp, ResourceBank.String.AutoHelpSubCategoryMeals,
            ResourceBank.String.AutoHelpCategoryItems);

        // Scan through all possible buildable defs and auto-generate help
        ResolveDefList(
            thingDefs,
            helpCategoryDef
        );
    }

    private static void ResolveRemainingItems()
    {
        HashSet<Def> documentedDefs = DefDatabase<HelpDef>.AllDefsListForReading
            .Where(help => help.keyDef != null)
            .Select(help => help.keyDef)
            .ToHashSet();
        List<ThingDef> remainingItems = DefDatabase<ThingDef>.AllDefsListForReading
            .Where(thing => thing.category == ThingCategory.Item &&
                            !typeof(Corpse).IsAssignableFrom(thing.thingClass) &&
                            !thing.IsCorpse &&
                            !documentedDefs.Contains(thing))
            .ToList();
        if (remainingItems.Count == 0)
        {
            return;
        }

        HelpCategoryDef category = HelpCategoryForKey(
            $"OtherItems{HelpPostFix}",
            "RimWiki_OtherItems".Translate(),
            ResourceBank.String.AutoHelpCategoryItems);
        ResolveDefList(remainingItems, category);
    }

    private static void ResolveWeapons()
    {
        // Get list of things
        var thingDefs = (
            from thing in DefDatabase<ThingDef>.AllDefsListForReading
            where thing.IsWeapon
            select thing
        ).ToList();

        if (thingDefs.NullOrEmpty())
        {
            return;
        }

        // Get help category
        var helpCategoryDef = HelpCategoryForKey(WeaponHelp, ResourceBank.String.AutoHelpSubCategoryWeapons,
            ResourceBank.String.AutoHelpCategoryItems);

        // Scan through all possible buildable defs and auto-generate help
        ResolveDefList(
            thingDefs,
            helpCategoryDef
        );
    }

    private static void ResolveStuff()
    {
        // Get list of things
        var thingDefs = (
            from thing in DefDatabase<ThingDef>.AllDefsListForReading
            where thing.IsStuff
            select thing
        ).ToList();

        if (thingDefs.NullOrEmpty())
        {
            return;
        }

        // Get help category
        var helpCategoryDef = HelpCategoryForKey(StuffHelp, ResourceBank.String.AutoHelpSubCategoryStuff,
            ResourceBank.String.AutoHelpCategoryItems);

        // Scan through all possible buildable defs and auto-generate help
        ResolveDefList(
            thingDefs,
            helpCategoryDef
        );
    }

    private static void ResolveBuildings()
    {
        // Go through buildings by designation categories
        foreach (var designationCategoryDef in DefDatabase<DesignationCategoryDef>.AllDefsListForReading)
        {
            // Get list of things
            var thingDefs = (
                from thing in DefDatabase<ThingDef>.AllDefsListForReading
                where thing.designationCategory == designationCategoryDef
                select thing
            ).ToList();

            if (thingDefs.NullOrEmpty())
            {
                continue;
            }

            // Get help category
            var helpCategoryDef = HelpCategoryForKey($"{designationCategoryDef.defName}_Building{HelpPostFix}",
                designationCategoryDef.label, ResourceBank.String.AutoHelpCategoryBuildings);

            // Scan through all possible buildable defs and auto-generate help
            ResolveDefList(
                thingDefs,
                helpCategoryDef
            );
        }
    }

    private static void ResolveMinifiableOnly()
    {
        // Get list of things
        var thingDefs = (
            from thing in DefDatabase<ThingDef>.AllDefsListForReading
            where thing.Minifiable && thing.designationCategory == null
            select thing
        ).ToList();

        if (thingDefs.NullOrEmpty())
        {
            return;
        }

        // Get help category
        var helpCategoryDef = HelpCategoryForKey($"Special_Building{HelpPostFix}",
            ResourceBank.String.AutoHelpSubCategorySpecial, ResourceBank.String.AutoHelpCategoryBuildings);

        // Scan through all possible buildable defs and auto-generate help
        ResolveDefList(
            thingDefs,
            helpCategoryDef
        );
    }

    private static void ResolveTerrain()
    {
        // Get list of terrainDefs without designation category that occurs as a byproduct of mining (rocky),
        // or is listed in biomes (natural terrain). This excludes terrains that are not normally visible (e.g. Underwall).
        var rockySuffixes = new[] { "_Rough", "_Smooth", "_RoughHewn" };

        var terrainDefs =
            DefDatabase<TerrainDef>.AllDefsListForReading
                .Where(
                    // not buildable
                    t => t.designationCategory == null
                         && (
                             // is a type generated from rock
                             rockySuffixes.Any(s => t.defName.EndsWith(s))

                             // or is listed in any biome
                             || DefDatabase<BiomeDef>.AllDefsListForReading.Any(b => b.AllTerrainDefs().Contains(t))
                         ))
                .ToList();

        if (!terrainDefs.NullOrEmpty())
        {
            // Get help category
            var helpCategoryDef = HelpCategoryForKey(TerrainHelp, ResourceBank.String.AutoHelpSubCategoryTerrain,
                ResourceBank.String.AutoHelpCategoryTerrain);

            // resolve the defs
            ResolveDefList(terrainDefs, helpCategoryDef);
        }

        // Get list of buildable floors per designation category
        foreach (var categoryDef in DefDatabase<DesignationCategoryDef>.AllDefsListForReading)
        {
            terrainDefs =
                DefDatabase<TerrainDef>.AllDefsListForReading.Where(t => t.designationCategory == categoryDef)
                    .ToList();

            if (terrainDefs.NullOrEmpty())
            {
                continue;
            }

            // Get help category
            var helpCategoryDef = HelpCategoryForKey(categoryDef.defName + HelpPostFix, categoryDef.LabelCap,
                ResourceBank.String.AutoHelpCategoryTerrain);

            // resolve the defs
            ResolveDefList(terrainDefs, helpCategoryDef);
        }
    }

    private static void ResolvePlants()
    {
        // plants
        var plants = DefDatabase<ThingDef>.AllDefsListForReading.Where(t => t.plant != null).ToList();
        var category = HelpCategoryForKey(Plants, ResourceBank.String.AutoHelpSubCategoryPlants,
            ResourceBank.String.AutoHelpCategoryFloraAndFauna);

        ResolveDefList(plants, category);
    }

    private static void ResolvePawnkinds()
    {
        // Keep the ThingDef help IDs used by the old Other units category, so
        // saved favorites/navigation survive moving an entity to its new group.
        var unitRaces = DefDatabase<ThingDef>.AllDefsListForReading.Where(IsUnitRace).ToList();
        var entityCategory = HelpCategoryForKey("RimWiki_Entities_HelpCategoryDef",
            "RimWiki_Entities".Translate(), ResourceBank.String.AutoHelpCategoryFloraAndFauna);
        ResolveDefList(unitRaces.Where(race => race.race.IsAnomalyEntity), entityCategory);
        // Mutants can share Human with ordinary humanoids; classify their kinds
        // independently rather than moving the entire Human race into Entities.
        ResolveDefList(DefDatabase<PawnKindDef>.AllDefsListForReading.Where(IsEntityMutantKind), entityCategory);

        // animals
        var pawnkinds = DefDatabase<PawnKindDef>.AllDefsListForReading
            .Where(kind => IsUnitRace(kind.race) && kind.race.race.Animal && !IsEntityMutantKind(kind)).ToList();
        var category = HelpCategoryForKey(Animals, ResourceBank.String.AutoHelpSubCategoryAnimals,
            ResourceBank.String.AutoHelpCategoryFloraAndFauna);
        ResolveDefList(pawnkinds, category);

        // mechanoids
        pawnkinds = DefDatabase<PawnKindDef>.AllDefsListForReading
            .Where(kind => IsUnitRace(kind.race) && kind.race.race.IsMechanoid &&
                           !kind.race.race.IsAnomalyEntity && !IsEntityMutantKind(kind)).ToList();
        category = HelpCategoryForKey(Mechanoids, ResourceBank.String.AutoHelpSubCategoryMechanoids,
            ResourceBank.String.AutoHelpCategoryFloraAndFauna);
        ResolveDefList(pawnkinds, category);

        // humanoids - new version based on race.
        var races = unitRaces.Where(race => race.race.Humanlike && !race.race.IsAnomalyEntity).ToList();

        category = HelpCategoryForKey(Humanoids, ResourceBank.String.AutoHelpSubCategoryHumanoids,
            ResourceBank.String.AutoHelpCategoryFloraAndFauna);

        ResolveDefList(races, category);

        // Every valid Pawn race needs a navigation target, including unusual
        // Anomaly/mod races outside Animal/Mechanoid/Humanlike. Reuse generic
        // buildable details rather than assuming animal life-stage/diet data.
        var documented = DefDatabase<HelpDef>.AllDefsListForReading
            .Where(help => help.keyDef != null).Select(help => help.keyDef).ToHashSet();
        var documentedRaces = DefDatabase<HelpDef>.AllDefsListForReading
            .Where(help => help.keyDef is PawnKindDef).Select(help => ((PawnKindDef)help.keyDef).race).ToHashSet();
        var otherRaces = unitRaces
            .Where(race => !documented.Contains(race) && !documentedRaces.Contains(race)).ToList();
        var kindsWithoutRace = DefDatabase<PawnKindDef>.AllDefsListForReading
            .Where(kind => kind != null && kind.race?.race == null).ToList();
        if (otherRaces.Count > 0 || kindsWithoutRace.Count > 0)
        {
            var other = HelpCategoryForKey("RimWiki_OtherUnits_HelpCategoryDef",
                "RimWiki_OtherUnits".Translate(), ResourceBank.String.AutoHelpCategoryFloraAndFauna);
            ResolveDefList(otherRaces, other);
            ResolveDefList(kindsWithoutRace, other);
        }
    }

    private static bool IsUnitRace(ThingDef race) =>
        race?.category == ThingCategory.Pawn && race.race != null && !race.IsCorpse;

    private static bool IsEntityMutantKind(PawnKindDef kind) =>
        ModsConfig.AnomalyActive && IsUnitRace(kind?.race) && kind.mutant != null &&
        (kind.defaultFactionDef ?? kind.mutant.defaultFaction) == FactionDefOf.Entities &&
        (!kind.race.race.Humanlike || kind.mutant.consideredSubhuman || kind.mutant == MutantDefOf.Shambler);

    private static void ResolveBiomes()
    {
        var biomes = DefDatabase<BiomeDef>.AllDefsListForReading;
        var category = HelpCategoryForKey(Biomes, ResourceBank.String.AutoHelpSubCategoryBiomes,
            ResourceBank.String.AutoHelpCategoryFloraAndFauna);
        ResolveDefList(biomes, category);
    }

    private static void ResolveRecipes()
    {
        legacyRecipePageNames.Clear();
        // Get the thing database of things which ever have recipes
        var thingDefs = (
            from thing in DefDatabase<ThingDef>.AllDefsListForReading
            where thing.EverHasRecipes()
                  && !typeof(Corpse).IsAssignableFrom(thing.thingClass)
                  && thing.category != ThingCategory.Pawn
            select thing
        ).ToList();

        // Get help database
        var helpDefs = DefDatabase<HelpDef>.AllDefsListForReading;

        // Scan through defs and auto-generate help
        foreach (var thingDef in thingDefs)
        {
            var recipeDefs = thingDef.GetRecipesAll();
            if (recipeDefs.NullOrEmpty())
            {
                continue;
            }

            // Get help category
            var helpCategoryDef = HelpCategoryForKey($"{thingDef.defName}_{RecipeHelp}", thingDef.label,
                ResourceBank.String.AutoHelpCategoryRecipes);

            foreach (var recipeDef in recipeDefs)
            {
                if (recipeDef == null) continue;
                try
                {
                    string legacyName = $"{recipeDef}_RecipeDef_Help";
                    var helpDef = helpDefs.Find(h => h.keyDef == recipeDef && h.secondaryKeyDef == thingDef);
                    if (helpDef == null)
                    {
                        helpDef = HelpForRecipe(thingDef, recipeDef, helpCategoryDef);
                        DefDatabase<HelpDef>.Add(helpDef);
                    }
                    // Older settings used the same name at every worktable and restored the first page.
                    legacyRecipePageNames.TryAdd(legacyName, helpDef.defName);
                }
                catch (Exception exception)
                {
                    Log.Warning($"[RimWiki] Could not build recipe page for {recipeDef.defName} " +
                        $"(mod={recipeDef.modContentPack?.PackageId}) at {thingDef.defName}: {exception}");
                }
            }
        }
    }

    internal static string MigrateSavedRecipePageName(string name) =>
        name == null ? null : legacyRecipePageNames.GetValueOrDefault(name, name);

    private static void ResolveResearch()
    {
        // Get research database
        var researchProjectDefs =
            DefDatabase<ResearchProjectDef>.AllDefsListForReading.ToList();

        if (researchProjectDefs.NullOrEmpty())
        {
            return;
        }

        // Keep research under the Research root, but split it by the source mod just
        // like traits and abilities.  Package IDs make the child keys stable when a
        // display name is localized or changed by a mod author.
        foreach (var group in researchProjectDefs
                     .GroupBy(research => research.modContentPack?.PackageId ?? "ludeon.rimworld",
                         StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            ResolveDefList(group.OrderBy(research => research.label, StringComparer.CurrentCultureIgnoreCase),
                SourceCategory(group.First(), "Research", "AutoHelpCategoryResearch"));
        }
    }

    private static void ResolveGenes()
    {
        if (!ModsConfig.BiotechActive) return;

        HelpCategoryDef xenotypes = HelpCategoryForKey("RimWiki_Xenotype_HelpCategoryDef",
            "RimWiki_RaceGenes".Translate(), "RimWiki_Genes".Translate());
        ResolveDefList(DefDatabase<XenotypeDef>.AllDefsListForReading, xenotypes);

        HelpCategoryDef collection = HelpCategoryForKey("RimWiki_GeneCollection_HelpCategoryDef",
            "RimWiki_GeneCollection".Translate(), "RimWiki_Genes".Translate());
        if (DefDatabase<HelpDef>.GetNamed("RimWiki_GeneCollection_Help", false) == null)
            DefDatabase<HelpDef>.Add(new HelpDef
            {
                defName = "RimWiki_GeneCollection_Help",
                label = "RimWiki_GeneCollection".Translate(),
                description = "RimWiki_GeneCollectionDescription".Translate(),
                category = collection,
                IsGeneCollection = true
            });

        foreach (IGrouping<GeneCategoryDef, GeneDef> group in DefDatabase<GeneDef>.AllDefsListForReading
                     .GroupBy(gene => gene.displayCategory))
        {
            string groupName = group.Key?.LabelCap ?? "RimWiki_UncategorizedGenes".Translate();
            bool architeGroup = group.Key == GeneCategoryDefOf.Archite || group.Any(gene => gene.biostatArc > 0);
            string className = architeGroup ? "RimWiki_ArchiteGenes".Translate() : "RimWiki_NormalGenes".Translate();
            HelpCategoryDef category = HelpCategoryForKey(
                $"RimWiki_GeneCategory_{group.Key?.defName ?? "Uncategorized"}_HelpCategoryDef",
                $"{className} - {groupName}", "RimWiki_Genes".Translate());
            ResolveDefList(group, category);
        }
    }

    private static void ResolveTraits()
    {
        // 每个 degree 都是独立条目；保留默认阶段的旧 ID，兼容已保存的选择和普通 TraitDef 链接。
        foreach (TraitDef trait in DefDatabase<TraitDef>.AllDefsListForReading)
        {
            if (trait.degreeDatas.NullOrEmpty()) continue;
            HelpCategoryDef category = SourceCategory(trait, "Trait", "RimWiki_Traits");
            TraitDegreeData defaultDegree = trait.degreeDatas.FirstOrDefault(degree => degree.degree == 0)
                                            ?? trait.degreeDatas[0];
            foreach (TraitDegreeData degree in trait.degreeDatas.OrderBy(degree => degree != defaultDegree))
            {
                HelpDef help = HelpForTrait(trait, category, degree);
                if (degree != defaultDegree)
                    help.defName += $"_Degree_{degree.degree.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                if (DefDatabase<HelpDef>.GetNamed(help.defName, false) == null)
                    DefDatabase<HelpDef>.Add(help);
            }
        }
    }

    private static void ResolveSkills()
    {
        foreach (var group in DefDatabase<AbilityDef>.AllDefsListForReading
                     .GroupBy(ability => ability.modContentPack?.PackageId ?? "ludeon.rimworld", StringComparer.OrdinalIgnoreCase))
            ResolveDefList(group.OrderBy(ability => ability.displayOrder).ThenBy(ability => ability.defName),
                SourceCategory(group.First(), "Ability", "RimWiki_Skills", "SkillAbility"));

        WikiVpeCompatibility.Rebuild();
        foreach (Def ability in WikiVpeCompatibility.Abilities)
        {
            string packageId = (ability.modContentPack?.PackageId ?? "ludeon.rimworld").ToLowerInvariant();
            string pageName = $"RimWiki_VEFAbility_{packageId}_{ability.defName}_Help";
            if (DefDatabase<HelpDef>.GetNamedSilentFail(pageName) != null) continue;
            DefDatabase<HelpDef>.Add(new HelpDef
            {
                defName = pageName,
                label = ability.label.NullOrEmpty() ? ability.defName : ability.label,
                description = ability.description,
                keyDef = ability,
                category = SourceCategory(ability, "Ability", "RimWiki_Skills", "SkillAbility")
            });
        }
    }

    private static void ResolveActionVerbs()
    {
        foreach (ThingDef source in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            if (source.Verbs.NullOrEmpty()) continue;
            // CompApparelVerbOwner is the verified player-command path; derived mod
            // components are supported without treating arbitrary AI verbs as actions.
            bool apparelOwner = source.comps?.Any(comp => comp?.compClass != null &&
                typeof(CompApparelVerbOwner).IsAssignableFrom(comp.compClass)) == true;
            bool equippable = source.comps?.Any(comp => comp?.compClass != null &&
                typeof(CompEquippable).IsAssignableFrom(comp.compClass)) == true;
            if (!apparelOwner && !equippable) continue;
            Dictionary<string, int> duplicateSignatures = new(StringComparer.Ordinal);
            for (int index = 0; index < source.Verbs.Count; index++)
            {
                VerbProperties verb = source.Verbs[index];
                if (verb == null || !verb.hasStandardCommand || verb.verbClass == null) continue;
                // CompEquippable exposes ordinary shooting too. Only secondary special
                // commands belong here; apparel commands are all extra equipment actions.
                if (!apparelOwner && (verb.isPrimary || typeof(Verb_MeleeAttack).IsAssignableFrom(verb.verbClass) ||
                    typeof(Verb_LaunchProjectile).IsAssignableFrom(verb.verbClass))) continue;
                string signature = ActionVerbSignature(verb);
                string token = StableActionVerbToken(signature);
                duplicateSignatures.TryGetValue(token, out int duplicateIndex);
                duplicateSignatures[token] = ++duplicateIndex;
                string pageName = $"RimWiki_ActionVerb_{source.defName}_{token}_{duplicateIndex}_Help";
                if (DefDatabase<HelpDef>.GetNamedSilentFail(pageName) != null) continue;

                HelpCategoryDef category = SourceCategory(source, "ActionVerb", "RimWiki_Skills", "ActionVerb");
                string label = WikiActionVerbs.Label(verb, index);
                HelpDef help = new()
                {
                    defName = pageName,
                    label = $"{source.LabelCap}: {label}",
                    description = source.description,
                    category = category,
                    keyDef = source,
                    IsActionVerb = true,
                    ActionSourceDef = source,
                    ActionVerbIndex = index,
                    ActionVerbClass = verb.verbClass.FullName
                };
                DefDatabase<HelpDef>.Add(help);
            }
        }
    }

    private static string ActionVerbSignature(VerbProperties verb) => string.Join("|",
        verb.verbClass?.FullName, verb.defaultProjectile?.defName, verb.spawnDef?.defName,
        verb.range.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        verb.minRange.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        verb.warmupTime.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        verb.burstShotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static string StableActionVerbToken(string signature)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (char character in signature) hash = (hash ^ character) * 16777619;
            return hash.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private static HelpCategoryDef SourceCategory(Def def, string type, string topLevelKey, string abilityBranch = null)
    {
        string packageId = (def.modContentPack?.PackageId ?? "ludeon.rimworld").ToLowerInvariant();
        HelpCategoryDef category = HelpCategoryForKey($"RimWiki_{type}_{packageId}_HelpCategoryDef",
            def.modContentPack?.Name ?? "RimWiki_Core".Translate().ToString(), topLevelKey.Translate());
        category.AbilityBranch = abilityBranch;
        return category;
    }

    private static void ResolveTurretEntries()
    {
        WikiWeaponClassification.Rebuild();
        HelpCategoryDef category = HelpCategoryForKey("RimWiki_TurretItems_HelpCategoryDef",
            "RimWiki_StorageOther".Translate(), ResourceBank.String.AutoHelpCategoryItems);
        // Reuse existing building HelpDefs; also cover hidden turrets/guns omitted by other builders.
        ResolveDefList(WikiWeaponClassification.TurretBuildings.Concat(WikiWeaponClassification.TurretGuns), category);
    }

    private static void ResolveDefList<T>(IEnumerable<T> defs, HelpCategoryDef category) where T : Def
    {
        // Get help database
        var processedDefs =
            new HashSet<Def>(DefDatabase<HelpDef>.AllDefsListForReading.Select(h => h.keyDef));

        // Scan through defs and auto-generate help
        foreach (var def in defs)
        {
            // Check if the def doesn't already have a help entry
            if (processedDefs.Contains(def))
            {
                continue;
            }

            // Make a new one
            HelpDef helpDef = null;
            try
            {
                helpDef = HelpForDef(def, category);
            }
            catch (Exception e)
            {
                Log.Warning($"HelpTab :: Failed to build help for: {def}\n\t{e}");
            }

            // Inject the def
            if (helpDef != null)
            {
                DefDatabase<HelpDef>.Add(helpDef);
            }
        }
    }

    private static HelpCategoryDef HelpCategoryForKey(string key, string label, string modname)
    {
        // Get help category
        var helpCategoryDef = DefDatabase<HelpCategoryDef>.GetNamed(key, false);

        if (helpCategoryDef != null)
        {
            return helpCategoryDef;
        }

        // Create new designation help category
        helpCategoryDef = new HelpCategoryDef
        {
            defName = key,
            keyDef = key,
            label = label,
            ModName = modname
        };

        DefDatabase<HelpCategoryDef>.Add(helpCategoryDef);

        return helpCategoryDef;
    }

    private static HelpDef HelpForDef<T>(T def, HelpCategoryDef category) where T : Def
    {
        if (category.keyDef == Humanoids)
        {
            return HelpForHumanoid(def as ThingDef, category);
        }

        // both thingdefs (buildings, items) and terraindefs (floors) are derived from buildableDef
        if (def is BuildableDef buildableDef)
        {
            return HelpForBuildable(buildableDef, category);
        }

        if (def is ResearchProjectDef projectDef)
        {
            return HelpForResearch(projectDef, category);
        }

        if (def is PawnKindDef kindDef)
        {
            return HelpForPawnKind(kindDef, category);
        }

        if (def is RecipeDef)
        {
            return null;
        }

        if (def is BiomeDef biomeDef)
        {
            return HelpForBiome(biomeDef, category);
        }

        if (def is GeneDef geneDef) return HelpForGene(geneDef, category);
        if (def is XenotypeDef xenotypeDef) return HelpForXenotype(xenotypeDef, category);
        if (def is AbilityDef abilityDef) return HelpForAbility(abilityDef, category);

        return null;
    }

    private static HelpDef HelpForGene(GeneDef gene, HelpCategoryDef category)
    {
        HelpDef help = NewDefHelp(gene, category);
        help.description = gene.DescriptionFull;
        return help;
    }

    private static HelpDef HelpForXenotype(XenotypeDef xenotype, HelpCategoryDef category)
    {
        return NewDefHelp(xenotype, category);
    }

    private static HelpDef HelpForTrait(TraitDef trait, HelpCategoryDef category, TraitDegreeData degree)
    {
        HelpDef help = NewDefHelp(trait, category);
        help.label = degree.LabelCap ?? degree.labelMale ?? degree.labelFemale ?? trait.label ?? trait.defName;
        help.description = degree.description;
        help.TraitDegree = degree.degree;
        return help;
    }

    private static HelpDef HelpForAbility(AbilityDef ability, HelpCategoryDef category) => NewDefHelp(ability, category);

    private static HelpDef NewDefHelp(Def def, HelpCategoryDef category) => new()
    {
        defName = $"{def.defName}_{def.GetType().Name}_Help",
        keyDef = def,
        label = def.label,
        category = category,
        description = def.description
    };

    private static HelpDef HelpForBuildable(BuildableDef buildableDef, HelpCategoryDef category)
    {
        // we need the thingdef in several places
        var thingDef = buildableDef as ThingDef;

        // set up empty helpdef
        var helpDef = new HelpDef
        {
            defName = $"{buildableDef.defName}_BuildableDef_Help",
            keyDef = buildableDef,
            label = buildableDef.label,
            category = category,
            description = buildableDef.description
        };

        var statParts = new List<HelpDetailSection>();
        var linkParts = new List<HelpDetailSection>();

        var baseModifiers = buildableDef.statBases?.Where(modifier => modifier?.stat != null).ToList();
        if (!baseModifiers.NullOrEmpty())
        {
            // Look at base stats
            var baseStats = new HelpDetailSection(
                null,
                baseModifiers.Select(sb => sb.stat).ToList().ConvertAll(def => (Def)def),
                null,
                baseModifiers.Select(sb =>
                    {
                        var numberSense = ToStringNumberSense.Absolute;
                        if (sb.stat.defName.Contains("Multiplier"))
                        {
                            numberSense = ToStringNumberSense.Factor;
                        }

                        return sb.stat.ValueToString(sb.value, numberSense);
                    })
                    .ToArray());
            baseStats.PreviewableStats = true;

            statParts.Add(baseStats);
        }

        // Stuff stats
        var stuffFactors = thingDef?.stuffProps?.statFactors?.Where(modifier => modifier?.stat != null).ToList();
        if (!stuffFactors.NullOrEmpty())
        {
            var statFactors = new HelpDetailSection(
                null,
                stuffFactors.Select(sb => sb.stat).ToList().ConvertAll(def => (Def)def),
                null,
                stuffFactors
                    .Select(sb => sb.stat.ValueToString(sb.value, ToStringNumberSense.Factor)).ToArray());
            statFactors.PreviewableStats = true;

            statParts.Add(statFactors);
        }

        // Add list of required research
        var researchDefs = buildableDef.GetResearchRequirements();
        if (!researchDefs.NullOrEmpty())
        {
            var reqResearch = new HelpDetailSection(
                ResourceBank.String.AutoHelpListResearchRequired,
                researchDefs.ConvertAll(def => def));
            linkParts.Add(reqResearch);
        }

        // specific thingdef costs (terrainDefs are buildable with costlist, but do not have stuff cost (oddly)).
        if (!buildableDef.costList.NullOrEmpty())
        {
            var costs = new HelpDetailSection(
                ResourceBank.String.AutoHelpCost,
                buildableDef.costList.Select(tc => tc.thingDef).ToList().ConvertAll(def => (Def)def),
                buildableDef.costList.Select(tc => tc.count.ToString()).ToArray());

            linkParts.Add(costs);
        }

        if (thingDef != null)
        {
            var equippedModifiers = thingDef.equippedStatOffsets?.Where(modifier => modifier?.stat != null).ToList();
            if (!equippedModifiers.NullOrEmpty())
            {
                var equippedOffsets = new HelpDetailSection(
                    ResourceBank.String.AutoHelpListStatOffsets,
                    equippedModifiers.Select(so => so.stat).ToList().ConvertAll(def => (Def)def),
                    null,
                    equippedModifiers
                        .Select(so => so.stat?.ValueToString(so.value, so.stat.toStringNumberSense))
                        .ToArray());

                statParts.Add(equippedOffsets);
            }

            if (thingDef.Verbs?.Any() == true)
            {
                foreach (var thingDefVerb in thingDef.Verbs)
                {
                    var listOfPropertyNames = new List<string>();
                    var listOfPropertyValues = new List<string>();

                    if (thingDefVerb.label != null)
                    {
                        listOfPropertyNames.Add("type".Translate());
                        listOfPropertyValues.Add(thingDefVerb.label.CapitalizeFirst());
                    }

                    if (thingDefVerb.range > 0)
                    {
                        listOfPropertyNames.Add("range".Translate());
                        listOfPropertyValues.Add(thingDefVerb.range.ToString("F1"));
                        if (thingDefVerb.minRange > 0)
                        {
                            listOfPropertyNames.Add("minRange".Translate());
                            listOfPropertyValues.Add(thingDefVerb.minRange.ToString("F1"));
                        }
                    }

                    if (thingDefVerb.ForcedMissRadius > 0)
                    {
                        listOfPropertyNames.Add("forcedMissRadius".Translate());
                        listOfPropertyValues.Add(thingDefVerb.ForcedMissRadius.ToString("F1"));
                    }

                    if (thingDefVerb.warmupTime > 0)
                    {
                        listOfPropertyNames.Add("warmupTime".Translate());
                        listOfPropertyValues.Add(thingDefVerb.warmupTime.ToString("F2"));
                    }

                    if (thingDefVerb.burstShotCount > 1)
                    {
                        listOfPropertyNames.Add("burstShotCount".Translate());
                        listOfPropertyValues.Add(thingDefVerb.burstShotCount.ToString());
                        if (thingDefVerb.ticksBetweenBurstShots > 0)
                        {
                            listOfPropertyNames.Add("ticksBetweenBurstShots".Translate());
                            listOfPropertyValues.Add(thingDefVerb.ticksBetweenBurstShots.ToString());
                        }
                    }

                    if (thingDefVerb.defaultProjectile != null)
                    {
                        listOfPropertyNames.Add("defaultProjectile".Translate());
                        listOfPropertyValues.Add(thingDefVerb.defaultProjectile.LabelCap);
                        if (thingDefVerb.defaultProjectile.projectile is { damageDef: not null } &&
                            thingDefVerb.defaultProjectile.projectile.GetDamageAmount(1f, null) > 0)
                        {
                            listOfPropertyNames.Add("projectileDamage".Translate());
                            listOfPropertyValues.Add(thingDefVerb.defaultProjectile.projectile
                                ?.GetDamageAmount(1f, null)
                                .ToString("F1"));
                        }

                        if (thingDefVerb.defaultProjectile.projectile?.stoppingPower > 0)
                        {
                            listOfPropertyNames.Add("projectileStoppingPower".Translate());
                            listOfPropertyValues.Add(
                                thingDefVerb.defaultProjectile.projectile?.stoppingPower.ToString("F1"));
                        }

                        if (thingDefVerb.defaultProjectile.projectile?.explosionRadius > 0)
                        {
                            listOfPropertyNames.Add("projectileExplosionRadius".Translate());
                            listOfPropertyValues.Add(
                                thingDefVerb.defaultProjectile.projectile?.explosionRadius.ToString("F1"));
                        }
                    }


                    statParts.Add(new HelpDetailSection(ResourceBank.String.AutoHelpListVerbs,
                        listOfPropertyNames.ToArray(), null, listOfPropertyValues.ToArray()));
                }
            }

            if (thingDef.tools?.Any() == true)
            {
                foreach (var tool in thingDef.tools)
                {
                    var listOfPropertyNames = new List<string>();
                    var listOfPropertyValues = new List<string>();

                    if (tool.label != null)
                    {
                        listOfPropertyNames.Add("type".Translate());
                        listOfPropertyValues.Add(tool.LabelCap);
                    }

                    if (tool.power > 0)
                    {
                        listOfPropertyNames.Add("power".Translate());
                        listOfPropertyValues.Add(tool.power.ToString("F1"));
                    }

                    if (tool.cooldownTime > 0)
                    {
                        listOfPropertyNames.Add("cooldownTime".Translate());
                        listOfPropertyValues.Add(tool.cooldownTime.ToString("F2"));
                    }

                    if (tool.armorPenetration > 0)
                    {
                        listOfPropertyNames.Add("armorPenetration".Translate());
                        listOfPropertyValues.Add(tool.armorPenetration.ToString("F1"));
                    }

                    statParts.Add(new HelpDetailSection(ResourceBank.String.AutoHelpListTools,
                        listOfPropertyNames.ToArray(), null, listOfPropertyValues.ToArray()));
                }
            }

            // What stuff can it be made from?
            if (
                thingDef.costStuffCount > 0 &&
                !thingDef.stuffCategories.NullOrEmpty()
            )
            {
                linkParts.Add(new HelpDetailSection(
                    "AutoHelpStuffCost".Translate(thingDef.costStuffCount.ToString()),
                    thingDef.stuffCategories.ToList().ConvertAll(def => (Def)def)));
            }

            var recipeDefs = buildableDef.GetRecipeDefs();
            if (!recipeDefs.NullOrEmpty())
            {
                var recipes = new HelpDetailSection(
                    ResourceBank.String.AutoHelpListRecipes,
                    recipeDefs.ConvertAll(def => (Def)def));
                linkParts.Add(recipes);

                var tableDefs = recipeDefs.SelectMany(r => r.GetRecipeUsers())
                    .ToList()
                    .ConvertAll(def => def as Def);

                if (!tableDefs.NullOrEmpty())
                {
                    var tables = new HelpDetailSection(
                        ResourceBank.String.AutoHelpListRecipesOnThingsUnlocked, tableDefs);
                    linkParts.Add(tables);
                }
            }

            // Look at base stats
            if (thingDef.IsIngestible)
            {
                // only show Joy if it's non-zero
                var needDefs = new List<Def>
                {
                    NeedDefOf.Food
                };
                if (Math.Abs(thingDef.ingestible.joy) > 1e-3)
                {
                    needDefs.Add(DefDatabase<NeedDef>.GetNamedSilentFail("Joy"));
                }

                var suffixes = new List<string>
                {
                    thingDef.ingestible.CachedNutrition.ToString("0.###")
                };
                if (Math.Abs(thingDef.ingestible.joy) > 1e-3)
                {
                    suffixes.Add(thingDef.ingestible.joy.ToString("0.###"));
                }

                // show different label for plants to show we're talking about the actual plant, not the grown veggie/fruit/etc.
                var statLabel = ResourceBank.String.AutoHelpListNutrition;
                if (thingDef.plant != null)
                {
                    statLabel = ResourceBank.String.AutoHelpListNutritionPlant;
                }

                statParts.Add(
                    new HelpDetailSection(statLabel, needDefs, null, suffixes.ToArray()));

                if (thingDef.IsAddictiveDrug)
                {
                    var addictionOutcomes = thingDef.ingestible.outcomeDoers
                        ?.OfType<IngestionOutcomeDoer_GiveHediff>()
                        .Where(outcome => outcome.toleranceChemical?.addictionHediff != null)
                        .GroupBy(outcome => outcome.toleranceChemical.addictionHediff)
                        .Select(group => new
                        {
                            Hediff = group.Key,
                            Chance = group.Max(outcome => outcome.chance)
                        })
                        .ToList() ?? [];
                    if (addictionOutcomes.Count > 0)
                    {
                        statParts.Add(new HelpDetailSection(ResourceBank.String.RimWikiAddiction,
                            addictionOutcomes.Select(outcome => (Def)outcome.Hediff).ToList(),
                            null,
                            addictionOutcomes.Select(outcome => outcome.Chance.ToStringPercent()).ToArray()));
                    }
                }

                var drugEffects = thingDef.ingestible.outcomeDoers
                    ?.OfType<IngestionOutcomeDoer_GiveHediff>()
                    .Where(outcome => outcome.hediffDef != null &&
                                      outcome.hediffDef != outcome.toleranceChemical?.addictionHediff)
                    .GroupBy(outcome => outcome.hediffDef)
                    .Select(group => new
                    {
                        Hediff = group.Key,
                        Chance = group.Max(outcome => outcome.chance),
                        Severity = group.Max(outcome => outcome.severity)
                    })
                    .ToList() ?? [];
                if (drugEffects.Count > 0)
                {
                    statParts.Add(new HelpDetailSection(
                        "RimWiki_DrugEffects".Translate(),
                        drugEffects.Select(effect => (Def)effect.Hediff).ToList(),
                        null,
                        drugEffects.Select(effect => $"{effect.Chance.ToStringPercent()} - {"RimWiki_Severity".Translate()}: {(effect.Severity > 0f ? effect.Severity : effect.Hediff.initialSeverity):0.##}").ToArray()));
                }
            }

            if (thingDef.IsBodyPartThing() && thingDef.IsImplant())
            {
                var hediffDef = thingDef.GetImplantHediffDef();

                if (hediffDef?.addedPartProps != null)
                {
                    statParts.Add(new HelpDetailSection(ResourceBank.String.BodyPartEfficiency,
                        [hediffDef.addedPartProps.partEfficiency.ToString("P0")], null, null));
                }

                if (hediffDef != null && !hediffDef.stages.NullOrEmpty() &&
                    hediffDef.stages.Exists(stage =>
                        !stage.capMods.NullOrEmpty()
                    )
                   )
                {
                    var capacityMods = new HelpDetailSection(
                        ResourceBank.String.AutoHelpListCapacityModifiers,
                        hediffDef.stages.Where(s => !s.capMods.NullOrEmpty())
                            .SelectMany(s => s.capMods)
                            .Select(cm => cm.capacity)
                            .ToList()
                            .ConvertAll(def => (Def)def),
                        null,
                        hediffDef.stages
                            .Where(s => !s.capMods.NullOrEmpty())
                            .SelectMany(s => s.capMods)
                            .Select(cm => (cm.offset > 0 ? "+" : "") + cm.offset.ToString("P0"))
                            .ToArray());

                    statParts.Add(capacityMods);
                }

                var implantRecipes = thingDef.GetImplantRecipeDefs();
                var installationSites = InstallableBodyPartResolver.GetInstallationSites(thingDef, implantRecipes);
                if (installationSites.NullOrEmpty())
                {
                    installationSites = thingDef.thingCategories
                        .Where(category => category == ThingCategoryDefOf.BodyParts ||
                                           category.Parents.Contains(ThingCategoryDefOf.BodyParts))
                        .Cast<Def>()
                        .ToList();
                }

                if (!installationSites.NullOrEmpty())
                {
                    linkParts.Add(new HelpDetailSection(
                        ResourceBank.String.RimWikiImplantParts,
                        installationSites));
                }
            }

            // Get list of recipes
            recipeDefs = thingDef.AllRecipes;
            if (!recipeDefs.NullOrEmpty())
            {
                var recipes = new HelpDetailSection(
                    ResourceBank.String.AutoHelpListRecipes,
                    recipeDefs.ConvertAll(def => (Def)def));
                linkParts.Add(recipes);
            }

            // Build help for unlocked recipes associated with building
            recipeDefs = thingDef.GetRecipesUnlocked(ref researchDefs);
            if (
                !recipeDefs.NullOrEmpty() &&
                !researchDefs.NullOrEmpty()
            )
            {
                var unlockRecipes = new HelpDetailSection(
                    ResourceBank.String.AutoHelpListRecipesUnlocked,
                    recipeDefs.ConvertAll<Def>(def => def));
                var researchBy = new HelpDetailSection(
                    ResourceBank.String.AutoHelpListResearchBy,
                    researchDefs.ConvertAll(def => def));
                linkParts.Add(unlockRecipes);
                linkParts.Add(researchBy);
            }

            var powerSectionList = new List<StringDescTriplet>();

            // Get power required or generated
            var compPowerTrader = thingDef.GetCompProperties<CompProperties_Power>();
            if (compPowerTrader != null)
            {
                if (compPowerTrader.basePowerConsumption > 0)
                {
                    powerSectionList.Add(new StringDescTriplet(ResourceBank.String.AutoHelpRequired, null,
                        compPowerTrader.basePowerConsumption.ToString()));
                }
                else if (compPowerTrader.basePowerConsumption < 0)
                {
                    // A14 - check this!
                    if (thingDef.HasComp(typeof(CompPowerPlantWind)))
                    {
                        powerSectionList.Add(new StringDescTriplet(ResourceBank.String.AutoHelpGenerates, null,
                            "1700"));
                    }
                    else
                    {
                        var basePowerConsumption = (int)-compPowerTrader.basePowerConsumption;
                        powerSectionList.Add(new StringDescTriplet(ResourceBank.String.AutoHelpGenerates, null,
                            basePowerConsumption.ToString()));
                    }
                }
            }

            var compBattery = thingDef.GetCompProperties<CompProperties_Battery>();
            if (compBattery != null)
            {
                var stored = (int)compBattery.storedEnergyMax;
                var efficiency = (int)(compBattery.efficiency * 100f);
                powerSectionList.Add(new StringDescTriplet(ResourceBank.String.AutoHelpStores, null,
                    stored.ToString()));
                powerSectionList.Add(new StringDescTriplet(ResourceBank.String.AutoHelpEfficiency, null,
                    $"{efficiency}%"));
            }

            if (!powerSectionList.NullOrEmpty())
            {
                var powerSection = new HelpDetailSection(
                    ResourceBank.String.AutoHelpPower,
                    null,
                    powerSectionList);
                statParts.Add(powerSection);
            }

            // Get list of buildings effected by it
            var facilityProperties = thingDef.GetCompProperties<CompProperties_Facility>();
            if (facilityProperties != null)
            {
                var effectsBuildings = DefDatabase<ThingDef>.AllDefsListForReading
                    .Where(f =>
                    {
                        var compProps = f.GetCompProperties<CompProperties_AffectedByFacilities>();
                        return compProps is { linkableFacilities: not null } &&
                               compProps.linkableFacilities.Contains(f);
                    }).ToList();
                if (!effectsBuildings.NullOrEmpty())
                {
                    var facilityDefs = new List<DefStringTriplet>();
                    var facilityStrings = new List<StringDescTriplet>
                    {
                        new(ResourceBank.String.AutoHelpMaximumAffected, null,
                            facilityProperties.maxSimultaneous.ToString())
                    };

                    // Look at stats modifiers if there is any
                    if (!facilityProperties.statOffsets.NullOrEmpty())
                    {
                        foreach (var stat in facilityProperties.statOffsets)
                        {
                            facilityDefs.Add(new DefStringTriplet(stat.stat, null,
                                $": {stat.stat.ValueToString(stat.value, stat.stat.toStringNumberSense)}"));
                        }
                    }

                    var facilityDetailSection = new HelpDetailSection(
                        ResourceBank.String.AutoHelpFacilityStats,
                        facilityDefs, facilityStrings);

                    var facilitiesAffected = new HelpDetailSection(
                        ResourceBank.String.AutoHelpListFacilitiesAffected,
                        effectsBuildings.ConvertAll<Def>(def => def));

                    statParts.Add(facilityDetailSection);
                    linkParts.Add(facilitiesAffected);
                }
            }

            // Get valid joy givers
            var joyGiverDefs = thingDef.GetJoyGiverDefsUsing();

            if (!joyGiverDefs.NullOrEmpty())
            {
                foreach (var jobDef in joyGiverDefs.Select(j => j.jobDef))
                {
                    // Get job driver stats
                    if (jobDef == null)
                    {
                        continue;
                    }

                    var defs = new List<DefStringTriplet>();
                    var strings = new List<StringDescTriplet>
                    {
                        new(jobDef.reportString),
                        new(jobDef.joyMaxParticipants.ToString(),
                            ResourceBank.String.AutoHelpMaximumParticipants)
                    };
                    defs.Add(new DefStringTriplet(jobDef.joyKind,
                        ResourceBank.String.AutoHelpJoyKind));
                    if (jobDef.joySkill != null)
                    {
                        defs.Add(new DefStringTriplet(jobDef.joySkill,
                            ResourceBank.String.AutoHelpJoySkill));
                    }

                    linkParts.Add(new HelpDetailSection(
                        ResourceBank.String.AutoHelpListJoyActivities,
                        defs, strings));
                }
            }
        }

        if (
            thingDef is { plant: not null }
        )
        {
            HelpPartsForPlant(thingDef, ref statParts, ref linkParts);
        }

        if (buildableDef is TerrainDef terrainDef)
        {
            HelpPartsForTerrain(terrainDef, ref statParts, ref linkParts);
        }

        helpDef.HelpDetailSections.AddRange(statParts);
        helpDef.HelpDetailSections.AddRange(linkParts);

        return helpDef;
    }

    private static HelpDef HelpForRecipe(ThingDef thingDef, RecipeDef recipeDef, HelpCategoryDef category)
    {
        var helpDef = new HelpDef
        {
            keyDef = recipeDef,
            secondaryKeyDef = thingDef
        };
        // The length distinguishes names containing underscores from the separator between the two Def names.
        string recipeName = recipeDef.defName;
        helpDef.defName = FormattableString.Invariant($"RimWiki_Recipe_{recipeName.Length}_{recipeName}_{thingDef.defName}_Help");
        helpDef.label = recipeDef.label;
        helpDef.category = category;
        helpDef.description = recipeDef.description;

        helpDef.HelpDetailSections.Add(new HelpDetailSection(null,
            [recipeDef.WorkAmountTotal(null).ToStringWorkAmount()],
            [$"{ResourceBank.String.WorkAmount} : "],
            null));

        if (!recipeDef.skillRequirements.NullOrEmpty())
        {
            try
            {
                helpDef.HelpDetailSections.Add(new HelpDetailSection(
                    ResourceBank.String.MinimumSkills,
                    recipeDef.skillRequirements.Select(sr => sr.skill).ToList().ConvertAll(sd => (Def)sd),
                    null,
                    recipeDef.skillRequirements.Select(sr => sr.minLevel.ToString("####0")).ToArray()));
            }
            catch
            {
                Log.Warning(
                    $"[RimWiki]: Failed to read the skillRequirements when creating the help definition for recipe {recipeDef.defName}");
            }
        }

        // List of ingredients
        if (!recipeDef.ingredients.NullOrEmpty())
        {
            List<Def> ingredients = recipeDef.ingredients
                .SelectMany(ingredient => ingredient.filter.AllowedThingDefs.Select(def => (Def)def))
                .Distinct()
                .ToList();
            if (ingredients.Count > 0)
            {
                var ingredientCounts = ingredients.Select(def =>
                {
                    float count = recipeDef.ingredients
                        .Where(ingredient => ingredient.filter.Allows((ThingDef)def))
                        .Sum(ingredient => ingredient.GetBaseCount());
                    return count.ToString("0.##");
                }).ToArray();
                var ingredientSection = new HelpDetailSection(ResourceBank.String.Ingredients,
                    ingredients, ingredientCounts);
                helpDef.HelpDetailSections.Add(ingredientSection);
            }

            try
            {
                string ingredientSummary = recipeDef.ingredients
                    .Select(ingredient => recipeDef.IngredientValueGetter.BillRequirementsDescription(recipeDef, ingredient))
                    .ToCommaList();
                helpDef.HelpDetailSections.Add(new HelpDetailSection(
                    "RimWiki_IngredientRequirements".Translate(),
                    [ingredientSummary], null, null));
            }
            catch (Exception exception)
            {
                Log.WarningOnce($"[RimWiki] Could not read ingredient requirements for {recipeDef.defName} " +
                    $"(mod={recipeDef.modContentPack?.PackageId}): {exception}",
                    GenText.StableStringHash($"RimWiki:RecipeIngredients:{recipeDef.defName}"));
            }
        }

        // List of products
        if (!recipeDef.products.NullOrEmpty())
        {
            var products = new HelpDetailSection(
                ResourceBank.String.AutoHelpListRecipeProducts,
                recipeDef.products.Select(tc => tc.thingDef).ToList().ConvertAll(def => (Def)def),
                recipeDef.products.Select(tc => tc.count.ToString()).ToArray());

            helpDef.HelpDetailSections.Add(products);
        }

        // Add things it's on
        var thingDefs = recipeDef.GetRecipeUsers();
        if (!thingDefs.NullOrEmpty())
        {
            var billgivers = new HelpDetailSection(
                ResourceBank.String.AutoHelpListRecipesOnThings,
                thingDefs.ConvertAll<Def>(def => def));

            helpDef.HelpDetailSections.Add(billgivers);
        }

        // Add research required
        var researchDefs = recipeDef.GetResearchRequirements();
        if (!researchDefs.NullOrEmpty())
        {
            var requiredResearch = new HelpDetailSection(
                ResourceBank.String.AutoHelpListResearchRequired,
                researchDefs);

            helpDef.HelpDetailSections.Add(requiredResearch);
        }

        // What things is it on after research
        thingDefs = recipeDef.GetThingsUnlocked(ref researchDefs);
        if (thingDefs.NullOrEmpty())
        {
            return helpDef;
        }

        var recipesOnThingsUnlocked = new HelpDetailSection(
            ResourceBank.String.AutoHelpListRecipesOnThingsUnlocked,
            thingDefs.ConvertAll<Def>(def => def));

        helpDef.HelpDetailSections.Add(recipesOnThingsUnlocked);

        if (researchDefs.NullOrEmpty())
        {
            return helpDef;
        }

        var researchBy = new HelpDetailSection(
            ResourceBank.String.AutoHelpListResearchBy,
            researchDefs.ConvertAll(def => def));

        helpDef.HelpDetailSections.Add(researchBy);

        return helpDef;
    }

    private static HelpDef HelpForResearch(ResearchProjectDef researchProjectDef, HelpCategoryDef category)
    {
        var helpDef = new HelpDef
        {
            defName = $"{researchProjectDef.defName}_ResearchProjectDef_Help",
            keyDef = researchProjectDef,
            label = researchProjectDef.label,
            category = category,
            description = researchProjectDef.description
        };

        var totalCost = new HelpDetailSection(null,
            [researchProjectDef.baseCost.ToString()],
            [ResourceBank.String.AutoHelpTotalCost],
            null);
        helpDef.HelpDetailSections.Add(totalCost);

        // Direct prerequisites and their live status are drawn by the research detail panel.
        List<Def> researchDefs;

        // Add research unlocked
        researchDefs = researchProjectDef.GetResearchUnlocked();
        if (!researchDefs.NullOrEmpty())
        {
            var reseachUnlocked = new HelpDetailSection(
                ResourceBank.String.AutoHelpListResearchLeadsTo,
                researchDefs.ConvertAll(def => def));

            helpDef.HelpDetailSections.Add(reseachUnlocked);
        }

        // Add buildables unlocked (items, buildings and terrain)
        var buildableDefs = new List<Def>();

        // items and buildings
        buildableDefs.AddRange(researchProjectDef.GetThingsUnlocked().ConvertAll<Def>(def => def));

        // terrain
        buildableDefs.AddRange(researchProjectDef.GetTerrainUnlocked().ConvertAll<Def>(def => def));

        // create help section
        if (!buildableDefs.NullOrEmpty())
        {
            var thingsUnlocked = new HelpDetailSection(
                ResourceBank.String.AutoHelpListThingsUnlocked,
                buildableDefs);

            helpDef.HelpDetailSections.Add(thingsUnlocked);
        }

        // filter down to thingdefs for recipes etc.
        var thingDefs =
            buildableDefs.Where(def => def is ThingDef)
                .ToList()
                .ConvertAll(def => (ThingDef)def);

        // Add recipes it unlocks
        var recipeDefs = researchProjectDef.GetRecipesUnlocked(ref thingDefs);
        if (
            !recipeDefs.NullOrEmpty() &&
            !thingDefs.NullOrEmpty()
        )
        {
            var recipesUnlocked = new HelpDetailSection(
                ResourceBank.String.AutoHelpListRecipesUnlocked,
                recipeDefs.ConvertAll<Def>(def => def));

            helpDef.HelpDetailSections.Add(recipesUnlocked);

            var recipesOnThingsUnlocked = new HelpDetailSection(
                ResourceBank.String.AutoHelpListRecipesOnThingsUnlocked,
                thingDefs.ConvertAll<Def>(def => def));

            helpDef.HelpDetailSections.Add(recipesOnThingsUnlocked);
        }

        // Look in advanced research to add plants and sow tags it unlocks
        var sowTags = researchProjectDef.GetSowTagsUnlocked(ref thingDefs);
        if (sowTags.NullOrEmpty() || thingDefs.NullOrEmpty())
        {
            return helpDef;
        }

        var plantsUnlocked = new HelpDetailSection(
            ResourceBank.String.AutoHelpListPlantsUnlocked,
            thingDefs.ConvertAll<Def>(def => def));

        helpDef.HelpDetailSections.Add(plantsUnlocked);

        var plantsIn = new HelpDetailSection(
            ResourceBank.String.AutoHelpListPlantsIn,
            sowTags.ToArray(), null, null);

        helpDef.HelpDetailSections.Add(plantsIn);

        return helpDef;
    }

    private static HelpDef HelpForBiome(BiomeDef biomeDef, HelpCategoryDef category)
    {
        var helpDef = new HelpDef
        {
            keyDef = biomeDef
        };
        helpDef.defName = $"{helpDef.keyDef}_RecipeDef_Help";
        helpDef.label = biomeDef.label;
        helpDef.category = category;
        helpDef.description = biomeDef.description;

        // we can't get to these stats. They seem to be hardcoded in RimWorld.Planet.WorldGenerator_Grid.BiomeFrom()
        // hacky solution would be to reverse-engineer them by taking a loaded world and 5th and 95th percentiles from worldsquares with this biome.
        // however, that requires a world to be loaded.

        var diseases = (
            from incident in DefDatabase<IncidentDef>.AllDefsListForReading
            where incident.diseaseBiomeRecords != null
            from record in incident.diseaseBiomeRecords
            where record.biome == biomeDef && record.commonality > 0
            select incident
        ).ToList();

        if (diseases.Count > 0)
        {
            var defs = new List<Def>(diseases.Count);
            var chances = new List<string>(diseases.Count);

            foreach (var disease in diseases)
            {
                var diseaseCommonality = biomeDef.CommonalityOfDisease(disease) /
                                         (biomeDef.diseaseMtbDays * GenDate.DaysPerYear);

                chances.Add(diseaseCommonality.ToStringPercent());
                defs.Add(disease.diseaseIncident);
            }

            helpDef.HelpDetailSections.Add(new HelpDetailSection(
                ResourceBank.String.AutoHelpListBiomeDiseases,
                defs, null, chances.ToArray()));
        }

        var terrains = biomeDef.AllTerrainDefs().ConvertAll(def => (Def)def);
        // commonalities unknown
        if (!terrains.NullOrEmpty())
        {
            helpDef.HelpDetailSections.Add(new HelpDetailSection(
                ResourceBank.String.AutoHelpListBiomeTerrain,
                terrains));
        }

        var plants = (
            from thing in DefDatabase<ThingDef>.AllDefsListForReading
            where thing.plant is { wildBiomes: not null }
            from record in thing.plant.wildBiomes
            where record.biome == biomeDef && record.commonality > 0
            select thing as Def
        ).ToList();

        if (!plants.NullOrEmpty())
        {
            helpDef.HelpDetailSections.Add(new HelpDetailSection(
                ResourceBank.String.AutoHelpListBiomePlants,
                plants));
        }

        var animals = (
            from pawnKind in DefDatabase<PawnKindDef>.AllDefs
            let wildBiomes = pawnKind?.race?.race?.wildBiomes
            where wildBiomes != null
            from record in wildBiomes
            where record.biome == biomeDef && record.commonality > 0
            select pawnKind as Def
        ).ToList();

        if (!animals.NullOrEmpty())
        {
            helpDef.HelpDetailSections.Add(new HelpDetailSection(
                ResourceBank.String.AutoHelpListBiomeAnimals,
                animals));
        }

        return helpDef;
    }

    private static HelpDef HelpForPawnKind(PawnKindDef kindDef, HelpCategoryDef category)
    {
        // we need the thingdef in several places
        var raceDef = kindDef.race;

        if (raceDef != null && category.keyDef == "RimWiki_Entities_HelpCategoryDef")
        {
            // Entity mutants have no animal graphics/lifeStages of their own.
            // Use the safe race detail path while retaining PawnKind identity.
            HelpDef entity = HelpForBuildable(raceDef, category);
            entity.defName = $"{kindDef.defName}_PawnKindDef_Help";
            entity.keyDef = kindDef;
            entity.label = kindDef.label;
            entity.description = kindDef.mutant?.description.NullOrEmpty() == false
                ? kindDef.mutant.description : raceDef.description;
            return entity;
        }

        // set up empty helpdef
        var helpDef = new HelpDef
        {
            defName = $"{kindDef.defName}_PawnKindDef_Help",
            keyDef = kindDef,
            label = kindDef.label ?? kindDef.defName,
            category = category,
            description = raceDef?.description ?? kindDef.description
        };

        var statParts = new List<HelpDetailSection>();
        var linkParts = new List<HelpDetailSection>();

        var raceStats = raceDef?.statBases?.Where(stat => stat?.stat != null).ToList();
        if (!raceStats.NullOrEmpty())
        {
            // Look at base stats
            var baseStats = new HelpDetailSection(
                null,
                raceStats.Select(sb => sb.stat).ToList().ConvertAll(def => (Def)def),
                null,
                raceStats.Select(sb => sb.stat.ValueToString(sb.value, sb.stat.toStringNumberSense))
                    .ToArray());
            baseStats.PreviewableStats = true;

            statParts.Add(baseStats);
        }

        if (raceDef?.race != null)
            HelpPartsForAnimal(kindDef, ref statParts, ref linkParts);

        helpDef.HelpDetailSections.AddRange(statParts);
        helpDef.HelpDetailSections.AddRange(linkParts);

        return helpDef;
    }

    private static HelpDef HelpForHumanoid(ThingDef def, HelpCategoryDef category)
    {
        // set up empty helpdef
        var helpDef = new HelpDef
        {
            defName = $"{def.defName}_PawnKindDef_Help",
            keyDef = def,
            label = def.label,
            category = category,
            description = def.description
        };

        var statParts = new List<HelpDetailSection>();
        var linkParts = new List<HelpDetailSection>();

        var raceStats = def.statBases?.Where(stat => stat?.stat != null).ToList();
        if (!raceStats.NullOrEmpty())
        {
            // Look at base stats
            var baseStats = new HelpDetailSection(
                null,
                raceStats.Select(sb => sb.stat).ToList().ConvertAll(thing => (Def)thing),
                null,
                raceStats.Select(sb => sb.stat.ValueToString(sb.value, sb.stat.toStringNumberSense))
                    .ToArray());
            baseStats.PreviewableStats = true;

            statParts.Add(baseStats);
        }

        if (def.race != null)
            HelpPartsForHumanoid(def, ref statParts, ref linkParts);

        helpDef.HelpDetailSections.AddRange(statParts);
        helpDef.HelpDetailSections.AddRange(linkParts);

        return helpDef;
    }

    private static void HelpPartsForTerrain(TerrainDef terrainDef, ref List<HelpDetailSection> statParts,
        ref List<HelpDetailSection> linkParts)
    {
        statParts.Add(new HelpDetailSection(null,
            [
                terrainDef.fertility.ToStringPercent(),
                terrainDef.pathCost.ToString()
            ],
            [
                $"{ResourceBank.String.AutoHelpListFertility}:",
                $"{ResourceBank.String.AutoHelpListPathCost}:"
            ],
            null));

        // wild biome tags
        var biomes = DefDatabase<BiomeDef>.AllDefsListForReading
            .Where(b => b.AllTerrainDefs().Contains(terrainDef))
            .ToList();
        if (!biomes.NullOrEmpty())
        {
            linkParts.Add(new HelpDetailSection(ResourceBank.String.AutoHelpListAppearsInBiomes,
                biomes.Select(r => r as Def).ToList()));
        }
    }

    private static void HelpPartsForPlant(ThingDef thingDef, ref List<HelpDetailSection> statParts,
        ref List<HelpDetailSection> linkParts)
    {
        var plant = thingDef.plant;

        // non-def stat part
        statParts.Add(new HelpDetailSection(null,
            [
                plant.growDays.ToString(),
                plant.fertilityMin.ToStringPercent(),
                $"{plant.growMinGlow.ToStringPercent()} - {plant.growOptimalGlow.ToStringPercent()}"
            ],
            [
                ResourceBank.String.AutoHelpGrowDays,
                ResourceBank.String.AutoHelpMinFertility,
                ResourceBank.String.AutoHelpLightRange
            ],
            null));

        if (plant.Harvestable)
        {
            // yield
            linkParts.Add(new HelpDetailSection(
                ResourceBank.String.AutoHelpListPlantYield,
                [plant.harvestedThingDef],
                [plant.harvestYield.ToString()]
            ));
        }

        // sowtags
        if (plant.Sowable)
        {
            linkParts.Add(new HelpDetailSection(ResourceBank.String.AutoHelpListCanBePlantedIn,
                plant.sowTags.ToArray(), null, null));
        }

        // biomes
        if (plant.wildBiomes.NullOrEmpty())
        {
            return;
        }

        var biomes = (
            from record in plant.wildBiomes
            where record.commonality > 0
            select record.biome as Def
        ).ToList();

        linkParts.Add(new HelpDetailSection(ResourceBank.String.AutoHelpListAppearsInBiomes, biomes));
    }

    private static void HelpPartsForAnimal(PawnKindDef kindDef, ref List<HelpDetailSection> statParts,
        ref List<HelpDetailSection> linkParts)
    {
        ThingDef raceDef = kindDef.race;
        var race = raceDef.race;

        var stages = ValidRaceStages(race);
        float? maxSize = stages.Count == 0 ? null :
            stages.Max(stage => stage.def.bodySizeFactor * race.baseBodySize);

        // set up vars
        var defs = new List<Def>();
        var stringDescs = new List<string>();
        var suffixes = new List<string>();

        AddRaceSummary(statParts, race, stages.LastOrDefault()?.def, race.trainability?.LabelCap.ToString() ?? "RimWiki_Sentient".Translate().ToString());

        if (race.Animal && maxSize.HasValue)
        {
            var DST = new List<DefStringTriplet>();
            foreach (var def in DefDatabase<TrainableDef>.AllDefsListForReading)
            {
                // skip if explicitly disallowed
                if (!race.untrainableTags.NullOrEmpty() &&
                    race.untrainableTags.Any(tag => def.MatchesTag(tag)))
                {
                    continue;
                }

                // explicitly allowed tags.
                if (!race.trainableTags.NullOrEmpty() &&
                    race.trainableTags.Any(tag => def.MatchesTag(tag)) &&
                    maxSize.Value >= def.minBodySize)
                {
                    DST.Add(new DefStringTriplet(def));
                    continue;
                }

                // normal proceedings
                if (maxSize.Value >= def.minBodySize
                    //   && race.TrainableIntelligence >= def.requiredTrainableIntelligence
                    && def.defaultTrainable)
                {
                    DST.Add(new DefStringTriplet(def));
                }
            }

            if (DST.Count > 0)
            {
                linkParts.Add(new HelpDetailSection(
                    ResourceBank.String.AutoHelpListTrainable,
                    DST, null));
            }

            defs.Clear();
        }

        for (var i = 0; i < stages.Count; i++)
        {
            defs.Add(stages[i].def);
            // final lifestage
            suffixes.Add(i == stages.Count - 1
                ? $"{stages[i].minAge.ToStringApproxAge()} - ~{race.lifeExpectancy.ToStringApproxAge()}"
                // other lifestages
                : $"{stages[i].minAge.ToStringApproxAge()} - {stages[i + 1].minAge.ToStringApproxAge()}");
        }

        // only print if interesting (i.e. more than one lifestage).
        if (defs.Count > 1)
        {
            statParts.Add(new HelpDetailSection(
                ResourceBank.String.AutoHelpListLifestages,
                defs,
                null,
                suffixes.ToArray()));
        }

        defs.Clear();
        suffixes.Clear();

        var eggComp = raceDef.GetCompProperties<CompProperties_EggLayer>();
        if (eggComp != null)
        {
            // egglayers
            var range = eggComp.eggCountRange.min == eggComp.eggCountRange.max
                ? eggComp.eggCountRange.min.ToString()
                : eggComp.eggCountRange.ToString();

            stringDescs.Add("AutoHelpEggLayer".Translate(range,
                (eggComp.eggLayIntervalDays * GenDate.TicksPerDay / GenDate.TicksPerYear).ToStringApproxAge()));

            statParts.Add(new HelpDetailSection(
                ResourceBank.String.AutoHelpListReproduction,
                stringDescs.ToArray(), null, null));
            stringDescs.Clear();
        }
        else if (race.hasGenders && race.gestationPeriodDays > 0 &&
                 stages.Any(stage => stage.def.reproductive))
        {
            // mammals
            var SDT = new List<StringDescTriplet>
            {
                new(
                    (race.gestationPeriodDays * GenDate.TicksPerDay / GenDate.TicksPerYear).ToStringApproxAge(),
                    ResourceBank.String.AutoHelpGestationPeriod)
            };

            if (race.litterSizeCurve is { PointsCount: >= 3 })
            {
                // if size is three, there is actually only one option (weird boundary restrictions by Tynan require a +/- .5 min/max)
                if (race.litterSizeCurve.PointsCount == 3)
                {
                    SDT.Add(new StringDescTriplet(race.litterSizeCurve[1].x.ToString(),
                        ResourceBank.String.AutoHelpLitterSize));
                }

                // for the same reason, if more than one choice, indeces are second and second to last.
                else
                {
                    SDT.Add(new StringDescTriplet(
                        $"{race.litterSizeCurve[1].x} - {race.litterSizeCurve[race.litterSizeCurve.PointsCount - 2].x}",
                        ResourceBank.String.AutoHelpLitterSize));
                    stringDescs.Add(ResourceBank.String.AutoHelpLitterSize);
                }
            }
            else
            {
                // if litterSize is not defined in XML, it's always 1
                SDT.Add(new StringDescTriplet("1", ResourceBank.String.AutoHelpLitterSize));
            }

            statParts.Add(new HelpDetailSection(ResourceBank.String.AutoHelpListReproduction, null, SDT));
        }

        if (race.Animal)
        {
            var kinds = DefDatabase<PawnKindDef>.AllDefsListForReading.Where(t => t.race == kindDef.race);
            foreach (var kind in kinds)
            {
                foreach (var biome in DefDatabase<BiomeDef>.AllDefsListForReading.Where(b =>
                             b.AllWildAnimals?.Contains(kind) == true))
                {
                    defs.Add(biome);
                }
            }

            defs = defs.Distinct().ToList();

            if (!defs.NullOrEmpty())
            {
                linkParts.Add(new HelpDetailSection(
                    ResourceBank.String.AutoHelpListAppearsInBiomes,
                    defs));
            }

            defs.Clear();
        }

        if (race.IsMechanoid)
            AddDisassemblyProducts(raceDef, linkParts);

        if (raceDef.comps?.Find(c => c?.compClass != null &&
                (c.compClass == typeof(CompMilkable) || c.compClass.IsSubclassOf(typeof(CompMilkable)))) is
            CompProperties_Milkable milkComp && milkComp.milkDef != null)
        {
            linkParts.Add(new HelpDetailSection(ResourceBank.String.AutoHelpListMilk,
                [(Def)milkComp.milkDef], [milkComp.milkAmount.ToString()],
                ["AutoHelpEveryX".Translate(((float)milkComp.milkIntervalDays * GenDate.TicksPerDay / GenDate.TicksPerYear)
                    .ToStringApproxAge())]));
        }

        if (raceDef.comps?.Find(c => c?.compClass != null &&
                (c.compClass == typeof(CompShearable) || c.compClass.IsSubclassOf(typeof(CompShearable)))) is
            CompProperties_Shearable shearComp && shearComp.woolDef != null)
        {
            linkParts.Add(new HelpDetailSection(ResourceBank.String.AutoHelpListShear,
                [(Def)shearComp.woolDef], [shearComp.woolAmount.ToString()],
                ["AutoHelpEveryX".Translate(((float)shearComp.shearIntervalDays * GenDate.TicksPerDay / GenDate.TicksPerYear)
                    .ToStringApproxAge())]));
        }
    }

    private static void HelpPartsForHumanoid(ThingDef raceDef, ref List<HelpDetailSection> statParts,
        ref List<HelpDetailSection> linkParts)
    {
        var race = raceDef.race;
        var stages = ValidRaceStages(race);
        float? maxSize = stages.Count == 0 ? null :
            stages.Max(stage => stage.def.bodySizeFactor * race.baseBodySize);

        // set up vars
        var defs = new List<Def>();
        var stringDescs = new List<string>();
        var prefixes = new List<string>();
        var suffixes = new List<string>();


        AddRaceSummary(statParts, race, stages.LastOrDefault()?.def, "RimWiki_Sentient".Translate());

        for (var i = 0; i < stages.Count; i++)
        {
            defs.Add(stages[i].def);
            // final lifestage
            suffixes.Add(i == stages.Count - 1
                ? $"{stages[i].minAge.ToStringApproxAge()} - ~{race.lifeExpectancy.ToStringApproxAge()}"
                // other lifestages
                : $"{stages[i].minAge.ToStringApproxAge()} - {stages[i + 1].minAge.ToStringApproxAge()}");
        }

        // only print if interesting (i.e. more than one lifestage).
        if (defs.Count > 1)
        {
            statParts.Add(new HelpDetailSection(
                ResourceBank.String.AutoHelpListLifestages,
                defs,
                null,
                suffixes.ToArray()));
        }

        defs.Clear();
        suffixes.Clear();


        var eggComp = raceDef.GetCompProperties<CompProperties_EggLayer>();
        if (eggComp != null)
        {
            // egglayers
            var range = eggComp.eggCountRange.min == eggComp.eggCountRange.max
                ? eggComp.eggCountRange.min.ToString()
                : eggComp.eggCountRange.ToString();

            stringDescs.Add("AutoHelpEggLayer".Translate(range,
                (eggComp.eggLayIntervalDays * GenDate.TicksPerDay / GenDate.TicksPerYear).ToStringApproxAge()));

            statParts.Add(new HelpDetailSection(
                ResourceBank.String.AutoHelpListReproduction,
                stringDescs.ToArray(), null, null));
            stringDescs.Clear();
        }
        else if (race.hasGenders && stages.Any(stage => stage.def.reproductive))
        {
            // mammals
            var SDT = new List<StringDescTriplet>
            {
                new(
                    (race.gestationPeriodDays * GenDate.TicksPerDay / GenDate.TicksPerYear).ToStringApproxAge(),
                    ResourceBank.String.AutoHelpGestationPeriod)
            };

            if (race.litterSizeCurve is { PointsCount: >= 3 })
            {
                // if size is three, there is actually only one option (weird boundary restrictions by Tynan require a +/- .5 min/max)
                if (race.litterSizeCurve.PointsCount == 3)
                {
                    SDT.Add(new StringDescTriplet(race.litterSizeCurve[1].x.ToString(),
                        ResourceBank.String.AutoHelpLitterSize));
                }

                // for the same reason, if more than one choice, indeces are second and second to last.
                else
                {
                    SDT.Add(new StringDescTriplet(
                        $"{race.litterSizeCurve[1].x} - {race.litterSizeCurve[race.litterSizeCurve.PointsCount - 2].x}",
                        ResourceBank.String.AutoHelpLitterSize));
                    stringDescs.Add(ResourceBank.String.AutoHelpLitterSize);
                }
            }
            else
            {
                // if litterSize is not defined in XML, it's always 1
                SDT.Add(new StringDescTriplet("1", ResourceBank.String.AutoHelpLitterSize));
            }

            statParts.Add(new HelpDetailSection(ResourceBank.String.AutoHelpListReproduction, null, SDT));
        }


        if (race.IsMechanoid && AddDisassemblyProducts(raceDef, linkParts)) return;

        if (maxSize is float size)
        {
            if (race.meatDef != null && StatDefOf.MeatAmount != null)
            {
                defs.Add(race.meatDef);
                prefixes.Add($"~{size * StatDefOf.MeatAmount.defaultBaseValue}");
            }

            if (race.leatherDef != null && StatDefOf.LeatherAmount != null &&
                raceDef.statBases?.Find(stat => stat?.stat == StatDefOf.LeatherAmount) is { } leather)
            {
                defs.Add(race.leatherDef);
                prefixes.Add($"~{size * leather.value}");
            }

            if (defs.Count > 0)
                statParts.Add(new HelpDetailSection(ResourceBank.String.AutoHelpListButcher, defs, prefixes.ToArray()));
        }
    }

    private static List<LifeStageAge> ValidRaceStages(RaceProperties race) =>
        race.lifeStageAges?.Where(stage => stage?.def != null).ToList() ?? [];

    private static void AddRaceSummary(List<HelpDetailSection> statParts, RaceProperties race,
        LifeStageDef finalStage, string intelligence)
    {
        List<string> values = [];
        List<string> labels = [];
        if (finalStage != null)
        {
            values.Add((race.baseHealthScale * finalStage.healthScaleFactor).ToStringPercent());
            labels.Add(ResourceBank.String.AutoHelpHealthScale);
        }
        values.AddRange([race.lifeExpectancy.ToStringApproxAge(), race.ResolvedDietCategory.ToStringHuman(), intelligence]);
        labels.AddRange([ResourceBank.String.AutoHelpLifeExpectancy, ResourceBank.String.AutoHelpDiet,
            ResourceBank.String.AutoHelpIntelligence]);
        statParts.Add(new HelpDetailSection(null, values.ToArray(), labels.ToArray(), null));
    }

    private static bool AddDisassemblyProducts(ThingDef raceDef, List<HelpDetailSection> linkParts)
    {
        var products = raceDef.butcherProducts?.Where(product => product?.thingDef != null).ToList();
        if (products.NullOrEmpty()) return false;
        linkParts.Add(new HelpDetailSection(ResourceBank.String.AutoHelpListDisassemble,
            products.Select(product => (Def)product.thingDef).ToList(),
            products.Select(product => product.count.ToString()).ToArray()));
        return true;
    }
}
