using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#296: a ida em curso com o carro: quem dirige, a rota da vaga ao lugar onde ele para (ou, com <c>Off</c>, por onde deixa o mapa) e o relógio dela: sai em <c>OutMs</c>, anda uma célula a cada
/// <c>CellMs</c> e está de volta à vaga em <c>HomeMs</c>. Vem uma vez só, na saída: o cliente faz a conta da posição.</summary>
public sealed record CarTripVisual(long Driver, long OutMs, long HomeMs, long CellMs, bool Off)
{
    public IReadOnlyList<CellCoord> Route { get; init; } = ValueList<CellCoord>.Empty;
}

/// <summary>#296: o carro de uma casa: parado em <c>Location</c>, com o comprimento no eixo (<c>HeadX</c>, <c>HeadY</c>), ou numa ida (<c>Trip</c>). O desenho (<c>Color</c>, <c>SizeM</c>, <c>Style</c>) é o do dado, como em
/// <c>GET /players/{id}/home</c>. <c>Id</c>: a casa.</summary>
public sealed record CarVisual(long Id, CellCoord Location, int HeadX, int HeadY, string Color, CarTripVisual? Trip = null)
{
    public IReadOnlyList<double> SizeM { get; init; } = ValueList<double>.Empty;
    public IReadOnlyDictionary<string, string>? Style { get; init; }
}

public static class CarProjector
{
    public static IReadOnlyList<CarVisual> InCity(WorldState world, CityId city)
    {
        var cars = DailyCar.InCity(world, city);
        if (cars.Count == 0 || HomeFreight.HaulOf(world) is not { } haul || HomeFreight.VehicleOf(haul) is not { } look) return [];
        var size = ValueList<double>.Of(look.SizeM ?? []);
        return cars.Select(c => new CarVisual(c.Home, c.Cell, c.HeadX, c.HeadY, look.Color,
            c.Trip is { } t ? new CarTripVisual(t.Lost ? 0 : t.Driver, // quem foi preso no caminho não se desenha ao volante
                 t.OutMs, t.HomeMs, t.CellMs, t.Off)
            { Route = ValueList<CellCoord>.Of(t.Route) } : null)
        { SizeM = size, Style = look.Style }).ToList();
    }
}
