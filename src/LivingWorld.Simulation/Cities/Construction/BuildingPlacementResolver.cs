using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Founding;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Construction;

// SPEC_DEVIATION: movido de LivingWorld.Domain para
// LivingWorld.Simulation -- design.md mantém este arquivo em src/LivingWorld.Domain/Cities/, mas
// a nova assinatura precisa de WorldState (para consultar CityOccupancy/OverflowPlacer) e
// WorldState só existe em Simulation (Domain não referencia Simulation, ver os .csproj). Mesmo
// motivo/precedente de CityOccupancy.cs/OverflowPlacer.cs e de CityPopulationQuery.cs.
// Todo call site já importava LivingWorld.Simulation (verificado por grep antes desta mudança),
// então a migração de namespace não exige nenhum using novo.

/// <summary>Resolve posição/orientação de um prédio: autoria (<see cref="Building.Position"/>
/// não nulo) tem precedência. Sem autoria, tenta primeiro uma célula livre dentro dos bounds
/// atuais da cidade
/// (<see cref="CityOccupancy.FindFreeCellInBounds"/> — nunca mais sobrepõe silenciosamente outro
/// prédio) e só cai no anel de overflow (<see
/// cref="OverflowPlacer.ResolveOverflowPosition"/>) quando os bounds estão
/// totalmente ocupados.
///
/// <c>null</c> quando nem os bounds nem o anel de
/// overflow acham uma célula livre em lugar nenhum do mapa -- escassez de terra real. Chamadores
/// tratam isso deixando o prédio sem posição resolvida por esta chamada (sem fila, sem retry
/// especial -- tenta de novo na próxima vez que alguém pedir, mesmo espírito de "sempre re-derivado,
/// nunca persistido" que o resto deste tipo já segue), nunca um crash.</summary>
public static class BuildingPlacementResolver
{
    public static (CellCoord Position, int Orientation, bool IsDerived)? Resolve(
        Building building, City city, WorldState world, CityBounds bounds) =>
        ResolveLot(building, city, world, bounds) is { } lot ? (lot.Position, lot.Orientation, lot.IsDerived) : null;

    /// <summary>AD-173: a posição, a orientação e o quintal (croft) do lote. <paramref name="chooseOrientation"/>: quem
    /// constrói e grava a posição vira a porta para a rua (sem ele, a orientação da identidade, a de um prédio derivado). <paramref name="profile"/> é quem constrói (sem ele, o
    /// lote que o motor escolhe pelo tipo do prédio); os degraus vão de <paramref name="firstLevel"/> a
    /// <paramref name="lastLevel"/> (ver <see cref="PlacementPolicy.LevelCount"/>). Prédio autorado devolve o que tem. <paramref name="seedingPopulation"/>
    /// (#251): a população que está nascendo, para o alcance dos lotes na semeadura (0 = a da cidade agora).</summary>
    internal static (CellCoord Position, int Orientation, bool IsDerived, int Croft)? ResolveLot(
        Building building, City city, WorldState world, CityBounds bounds, LotProfile? profile = null,
        int firstLevel = 0, int lastLevel = PlacementPolicy.LevelCount - 1, bool chooseOrientation = false, long seedingPopulation = 0)
    {
        if (building.Position is { } position)
            return (position, building.Orientation ?? 0, false, building.CroftCells ?? 0);

        int orientation = BuildingFootprintGenerator.DerivedOrientation(building.Id, building.BuildingTypeId);
        // Degraus de relaxamento (PlacementPolicy.LevelCount): o lote escolhido na rua; sem quintal; parede-meia; depois os
        // degraus antigos sem rua. Desce só quando o degrau anterior não achou terra em nenhum lugar do mapa.
        var lot = CityOccupancy.FindPlacement(
            world, city, bounds, building.Id, building.BuildingTypeId, orientation,
            profile ?? CityOccupancy.DerivedProfile(world, building.BuildingTypeId), firstLevel, lastLevel, chooseOrientation, building.Shape,
            seedingPopulation);
        return lot is { } found ? (found.Origin, found.Orientation, true, found.Croft) : null;
    }

    /// <summary>#214: o lote e a forma de um prédio dimensionado ainda sem posição. A forma que se quer no chão seco e fora da rua (todos os
    /// degraus menos o último); sem lugar no mapa, a menor do mesmo uso (<see cref="BuildingSizes.CompactOf"/>) nos mesmos degraus; só então a
    /// que se quer no último degrau (o que pode cobrir rua e água), como antes. Sem forma (a planta antiga) é o <see cref="ResolveLot"/> de sempre.</summary>
    internal static ((CellCoord Position, int Orientation, bool IsDerived, int Croft) Lot, BuildingShape? Shape)? ResolveSized(
        Building candidate, City city, WorldState world, CityBounds bounds, LotProfile? profile = null, bool chooseOrientation = false)
    {
        if (candidate.Shape is not { } shape || candidate.Position is not null)
            return ResolveLot(candidate, city, world, bounds, profile, chooseOrientation: chooseOrientation) is { } plain ? (plain, candidate.Shape) : null;
        const int lastDry = PlacementPolicy.LevelCount - 2, last = PlacementPolicy.LevelCount - 1;
        if (ResolveLot(candidate, city, world, bounds, profile, 0, lastDry, chooseOrientation) is { } wanted) return (wanted, shape);
        if (BuildingSizes.CompactOf(world, candidate.BuildingTypeId, shape) is { } compact
            && ResolveLot(new Building(candidate.Id, candidate.City, candidate.BuildingTypeId, candidate.CompletedAtTick, shape: compact),
                city, world, bounds, profile, 0, lastDry, chooseOrientation) is { } small)
            return (small, compact);
        return ResolveLot(candidate, city, world, bounds, profile, last, last, chooseOrientation) is { } loose ? (loose, shape) : null;
    }

    /// <summary>Canteiro de obra ainda sem <see cref="BuildingId"/> — estável por índice da fila.
    /// Não é o cell final do prédio concluído; nunca passou pela ocupação
    /// real, só o anel fixo de sempre, por isso não precisa de <see cref="WorldState"/>.</summary>
    public static CellCoord ResolveQueuedSite(City city, int queueIndex) =>
        CityOccupancy.LegacyRingFallback(new BuildingId(-(queueIndex + 1)), city.Location);
}
