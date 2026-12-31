using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;

namespace LivingWorld.Simulation.Cities;

/// <summary>#214 (AD-343): o motor dimensiona o prédio na hora da obra pelo que ele é (casa, oficina, celeiro, salão), por quem vai usá-lo
/// (moradores, meios, turma) e pelo material da parede, com o sorteio do mundo (semente e id). O resultado vai para
/// <see cref="Building.Shape"/> e não muda depois; o cliente desenha o que o motor diz. Nulo = sem dimensionamento no cenário
/// (<c>CityLayout.Sizes</c> nulo): a planta de antes pelo tipo.</summary>
internal static class BuildingSizes
{
    /// <summary>O uso de um tipo de prédio: a casa inicial e a receita só de moradia são casa (com diária ou aluguel de vaga, salão); o
    /// local de trabalho da lavoura é celeiro e o resto é oficina. O tipo de um local de trabalho autorado é o próprio tipo de local.</summary>
    public static BuildingUse UseOf(WorldState world, int buildingTypeId)
    {
        if (buildingTypeId == Population.PopulationSeeder.InitialHouseBuildingTypeId) return BuildingUse.Dwelling;
        int locationType = buildingTypeId;
        if (world.CityCatalog.BuildingRecipes.TryGetValue(buildingTypeId, out var recipe))
        {
            if (recipe.Workplace is null) return recipe.Lodging is not null ? BuildingUse.Hall : BuildingUse.Dwelling;
            locationType = recipe.Workplace.LocationTypeId;
        }
        return locationType == CropSystem.DefaultFarmLocationTypeId ? BuildingUse.Barn : BuildingUse.Workshop;
    }

    /// <summary>As vagas que a receita do tipo abre (0 sem receita de local de trabalho).</summary>
    public static int WorkersOf(WorldState world, int buildingTypeId) =>
        world.CityCatalog.BuildingRecipes.TryGetValue(buildingTypeId, out var recipe) && recipe.Workplace is { } w ? w.MaxVacancies : 0;

    /// <summary>A forma de um prédio novo de <paramref name="buildingTypeId"/> com id <paramref name="id"/>: moradores ou turma em
    /// <paramref name="occupants"/>, meios da família em <paramref name="poor"/>/<paramref name="rich"/>.</summary>
    public static BuildingShape? For(WorldState world, BuildingId id, int buildingTypeId, int occupants = -1, bool poor = false, bool rich = false)
    {
        if (buildingTypeId != Population.PopulationSeeder.InitialHouseBuildingTypeId && world.ObjectCatalog?.Rooms?.ShapeFor(buildingTypeId) is { } drawn) return drawn; // #1367: o tamanho que o dado dá ao tipo (o hospital de três andares)
        if (world.CityRules.EffectiveLayout().Sizes is not { } rules) return null;
        var use = UseOf(world, buildingTypeId);
        if (occupants < 0) occupants = use == BuildingUse.Dwelling ? 0 : WorkersOf(world, buildingTypeId);
        ulong roll = StableHash.Mix(unchecked((long)world.OriginSeed() * 0x2545F4914F6CDD1DL) ^ id.Value ^ ((long)buildingTypeId << 40));
        return BuildingSizing.ShapeFor(new BuildingNeed(use, occupants, poor, rich), BuildingFootprintGenerator.WallMaterialOf(buildingTypeId),
            BuildingLayoutGenerator.DefaultFloors(id, buildingTypeId), roll, rules);
    }

    /// <summary>A forma da casa de quem constrói (<see cref="LotProfile"/>: moradores e meios contra a mediana da cidade).</summary>
    public static BuildingShape? For(WorldState world, BuildingId id, int buildingTypeId, LotProfile profile)
    {
        if (!profile.Dwelling) return For(world, id, buildingTypeId);
        var layout = world.CityRules.EffectiveLayout();
        double median = profile.MedianMeansPerHead;
        bool poor = median > 0 && profile.MeansPerHead < median * layout.PoorMeansFraction;
        bool rich = median > 0 && profile.MeansPerHead > median * layout.RichMeansFactor;
        return For(world, id, buildingTypeId, profile.Members, poor, rich);
    }

    /// <summary>O prédio menor do mesmo uso (<see cref="BuildingSizing.Compact"/>) quando a forma é do dimensionamento; nulo sem o que encolher. #694: a casa térrea que o cenário mobília
    /// (<c>Rooms.shapes</c>), encolhida no lote estreito, ganha um andar: a mobília dela não cabe em 4 × 4, e a família vivia sem fogão nem mesa.</summary>
    public static BuildingShape? CompactOf(WorldState world, int buildingTypeId, BuildingShape? shape)
    {
        if (shape is not { } s || world.CityRules.EffectiveLayout().Sizes is not { } rules || BuildingSizing.Compact(s, rules, UseOf(world, buildingTypeId)) is not { } compact) return null;
        return compact.Floors == 1 && world.ObjectCatalog?.Rooms?.ShapeFor(buildingTypeId) == s ? new BuildingShape(compact.Width, compact.Depth, 2) : compact;
    }

    /// <summary>As formas que quem constrói tenta, em ordem: a que quer, depois a menor (<see cref="CompactOf"/>) se houver.</summary>
    public static IEnumerable<BuildingShape?> Choices(WorldState world, int buildingTypeId, BuildingShape? shape)
    {
        yield return shape;
        if (CompactOf(world, buildingTypeId, shape) is { } compact) yield return compact;
    }
}
