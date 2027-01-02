using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#296: a ida em curso com o carro: quem dirige, a rota da vaga ao lugar onde ele para (ou, com <c>Off</c>, por onde deixa o mapa) e o relógio dela: sai em <c>OutMs</c>, anda uma célula a cada
/// <c>CellMs</c> e está de volta à vaga em <c>HomeMs</c>. <c>Driver</c> negativo: ninguém (os ids começam em 0), e o carro está parado no fim da rota. Vem uma vez só, na saída: o cliente faz a conta da posição.</summary>
public sealed record CarTripVisual(long Driver, long OutMs, long HomeMs, long CellMs, bool Off)
{
    public IReadOnlyList<CellCoord> Route { get; init; } = ValueList<CellCoord>.Empty;

    /// <summary>#1432: os pontos exatos de <c>Route</c>, em meias células (o meio da célula 3 é 7). Nulo numa ida guardada antes: o meio de cada célula.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<CellCoord>? Line { get; init; }

    /// <summary>#1433: em que pontos de <c>Route</c> ele espera outro carro passar, e quanto, na ida e na volta (<see cref="LivingWorld.Domain.Cities.Buildings.CarTrip.Along"/>). Nulo: não espera.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<LivingWorld.Domain.Cities.Buildings.CarWait>? Waits { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<LivingWorld.Domain.Cities.Buildings.CarWait>? WaitsBack { get; init; }
}

/// <summary>#296: o carro de uma casa: parado em <c>Location</c>, com o comprimento no eixo (<c>HeadX</c>, <c>HeadY</c>), ou numa ida (<c>Trip</c>). O desenho (<c>Color</c>, <c>SizeM</c>, <c>Style</c>) é o do dado, como em
/// <c>GET /players/{id}/home</c>. <c>Id</c>: a casa.</summary>
public sealed record CarVisual(long Id, CellCoord Location, int HeadX, int HeadY, string Color, CarTripVisual? Trip = null)
{
    public IReadOnlyList<double> SizeM { get; init; } = ValueList<double>.Empty;
    public IReadOnlyDictionary<string, string>? Style { get; init; }
    /// <summary>#1426: o modelo (<see cref="VehicleModelVisual"/>); nulo num mundo de um carro só.</summary>
    public string? Model { get; init; }
    /// <summary>#1426: o desgaste pela idade, de 0 (novo) a 100.</summary>
    public int Wear { get; init; }
    /// <summary>#1433: o amassado da batida, de 1 a 100; nulo com a lataria inteira.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? Dent { get; init; }

    /// <summary>#1369: quem o tem erguido nas mãos: enquanto dura, o cliente o desenha com essa pessoa.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? HeldBy { get; init; }

    /// <summary>#257: de passagem: sem casa nem dono aqui; antes de sair e depois de chegar, não está na rua.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Passing { get; init; }
}

/// <summary>#1426: a forma de um modelo de veículo, como está no dado (docs/domain/vehicle-shapes.md). O cliente a monta uma vez por modelo.</summary>
public sealed record VehicleModelVisual(string Id, string Name, IReadOnlyList<double> SizeM, IReadOnlyDictionary<string, string>? Style, IReadOnlyList<LivingWorld.Domain.Objects.ObjectUsePoint>? UsePoints,
    IReadOnlyList<LivingWorld.Domain.Objects.VehiclePart> Shape, bool Open);

public static class CarProjector
{
    /// <summary>Ninguém ao volante: o carro ficou onde quem dirigia foi pego.</summary>
    public const long NoDriver = -1;

    public static IReadOnlyList<CarVisual> InCity(WorldState world, CityId city)
    {
        var cars = DailyCar.InCity(world, city);
        if (cars.Count == 0 || HomeFreight.HaulOf(world) is not { } haul) return [];
        return cars.Select(c =>
        {
            var home = world.FindBuilding(new BuildingId(c.Home));
            var (look, color, wear) = Vehicles.Look(world, haul, home);
            return new CarVisual(c.Home, c.Cell, c.HeadX, c.HeadY, color,
            c.Trip is { } t ? new CarTripVisual(t.Lost ? NoDriver : t.Driver, t.Fetch ? t.OutMs - (t.Route.Count - 1) * t.CellMs : t.OutMs, // quem vai buscá-lo só o traz: a ida já passou
                 t.HomeMs, t.CellMs, t.Off)
            { Route = ValueList<CellCoord>.Of(t.Route), Line = t.Line is { } line ? ValueList<CellCoord>.Of(line) : null, Waits = t.Waits is { } waits ? ValueList<LivingWorld.Domain.Cities.Buildings.CarWait>.Of(waits) : null, WaitsBack = t.WaitsBack is { } rests ? ValueList<LivingWorld.Domain.Cities.Buildings.CarWait>.Of(rests) : null } : null)
            { SizeM = ValueList<double>.Of(look.SizeM ?? []), Style = look.Style, Model = look.Shape is null ? null : look.Id, Wear = wear, Dent = home?.Vehicle?.DamagePm is > 0 and var pm ? Math.Max(1, pm / 10) : null, HeldBy = home?.Edit?.Car?.By };
        }).ToList();
    }

    public static IReadOnlyList<VehicleModelVisual> Models(WorldState world) =>
        HomeFreight.HaulOf(world) is not { } haul ? [] : [.. haul.Vehicles.Where(v => v.Shape is not null).Select(v => new VehicleModelVisual(v.Id, v.Name, v.SizeM ?? [], v.Style, v.UsePoints, v.Shape!, v.Open == true))];
}
