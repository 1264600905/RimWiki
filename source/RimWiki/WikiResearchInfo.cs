using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimWiki;

public sealed class WikiResearchInfo
{
    public bool HasResearchRequirement => Routes.Count > 0;
    private static int revision;
    private int cachedRevision = -1;
    private bool cachedUnlocked;
    private List<ResearchProjectDef> cachedMissing = [];
    public static void Invalidate() => revision++;
    public bool IsUnlocked { get { Refresh(); return cachedUnlocked; } }
    public IReadOnlyList<ResearchProjectDef> MissingResearch { get { Refresh(); return cachedMissing; } }

    private void Refresh()
    {
        if (cachedRevision == revision) return;
        cachedRevision = revision;
        bool canReadStatus = Current.ProgramState == ProgramState.Playing && Find.ResearchManager != null;
        cachedUnlocked = canReadStatus && HasResearchRequirement && Routes.Any(route =>
            route.Any(project => project != null) && route.Where(project => project != null).All(project => project.IsFinished));
        cachedMissing = Routes.SelectMany(route => route).Where(project => project != null &&
            (!canReadStatus || !project.IsFinished)).Distinct().ToList();
    }

    private readonly List<List<ResearchProjectDef>> Routes = [];
    public IReadOnlyList<List<ResearchProjectDef>> UnlockRoutes => Routes;

    public static WikiResearchInfo For(Def def)
    {
        WikiResearchInfo info = new();
        if (def is ResearchProjectDef research)
        {
            info.Routes.Add([research]);
            return info;
        }

        if (def is BuildableDef buildable)
        {
            List<ResearchProjectDef> directRequirements = buildable.GetResearchRequirements()
                .OfType<ResearchProjectDef>()
                .Distinct()
                .ToList();
            if (buildable.designationCategory?.researchPrerequisites != null)
            {
                directRequirements.AddRange(buildable.designationCategory.researchPrerequisites.OfType<ResearchProjectDef>());
                directRequirements = directRequirements.Distinct().ToList();
            }

            if (directRequirements.Count > 0)
            {
                info.Routes.Add(directRequirements);
                return info;
            }
        }

        if (def is RecipeDef recipe)
        {
            info.SetRecipeRoutes([recipe]);
            return info;
        }

        ThingDef product = def switch
        {
            ThingDef thingDef => thingDef,
            PawnKindDef { race.race.IsMechanoid: true } mechKind => mechKind.race,
            _ => null
        };
        if (product != null)
        {
            List<RecipeDef> recipes = product.GetRecipeDefs();
            if (recipes.Count > 0)
            {
                info.SetRecipeRoutes(recipes);
                return info;
            }
        }

        foreach (ResearchProjectDef project in DefDatabase<ResearchProjectDef>.AllDefsListForReading)
        {
            if (project.UnlockedDefs.Contains(def))
            {
                info.Routes.Add([project]);
            }
        }

        if (info.HasResearchRequirement)
        {
            return info;
        }

        ThingDef thing = def switch
        {
            ThingDef thingDef => thingDef,
            PawnKindDef pawnKind => pawnKind.race,
            _ => null
        };
        if (thing == null)
        {
            return info;
        }

        List<ResearchProjectDef> thingRequirements = thing.GetResearchRequirements()
            .OfType<ResearchProjectDef>()
            .Distinct()
            .ToList();
        if (thingRequirements.Count > 0)
        {
            info.Routes.Add(thingRequirements);
            return info;
        }

        return info;
    }

    private void SetRecipeRoutes(IEnumerable<RecipeDef> recipes)
    {
        List<HashSet<ResearchProjectDef>> seen = [];
        foreach (RecipeDef recipe in recipes)
        {
            List<ResearchProjectDef> requirements = recipe.DeclaredResearchRequirements().Distinct().ToList();

            // The recipe's own research conditions apply as a single route.
            if (requirements.Count > 0)
            {
                AddRoute(requirements);
                continue;
            }

            List<ThingDef> users = recipe.GetRecipeUsers();
            if (users.Count == 0)
            {
                Routes.Clear();
                return;
            }
            foreach (ThingDef user in users)
            {
                List<ResearchProjectDef> workbenchRequirements = (user.researchPrerequisites ?? [])
                    .Concat(user.designationCategory?.researchPrerequisites ?? [])
                    .OfType<ResearchProjectDef>().Distinct().ToList();
                if (workbenchRequirements.Count == 0)
                {
                    Routes.Clear();
                    return;
                }
                AddRoute(workbenchRequirements);
            }
        }

        void AddRoute(List<ResearchProjectDef> route)
        {
            if (seen.Any(existing => existing.SetEquals(route))) return;
            seen.Add(route.ToHashSet());
            Routes.Add(route);
        }
    }
}
