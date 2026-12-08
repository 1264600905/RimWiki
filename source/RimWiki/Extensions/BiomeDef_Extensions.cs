using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimWiki;

public static class BiomeDef_Extensions
{
    public static List<TerrainDef> AllTerrainDefs(this BiomeDef biome)
    {
        if (biome == null) return [];
        if (WikiDefRelationIndex.IsBuilt)
            return WikiDefRelationIndex.TerrainsFor(biome);
        var ret = new List<TerrainDef>();

        // map terrain
        if (!biome.terrainsByFertility.NullOrEmpty())
        {
            ret.AddRangeUnique(biome.terrainsByFertility.Select(t => t.terrain));
        }

        // patch maker terrain
        if (biome.terrainPatchMakers.NullOrEmpty())
        {
            return ret;
        }

        foreach (var patchMaker in biome.terrainPatchMakers)
        {
            ret.AddRangeUnique(patchMaker.thresholds.Select(t => t.terrain));
        }

        return ret;
    }
}
