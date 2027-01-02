using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Transit;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#1367: uma parada de ônibus na calçada: a linha, aonde ela vai, o número da parada no trajeto, a cor da placa, o preço e a tabela: o primeiro e o último ônibus que passam nela na ida (minutos do dia) e de quantos em
/// quantos minutos.</summary>
public sealed record TransitStopVisual(string Line, string Name, string Toward, int Stop, int X, int Y, string Color, long Price, int FromMin, int ToMin, int EveryMin);

public static class TransitProjector
{
    /// <summary>Os ônibus que estão numa viagem nesta cidade, como qualquer carro na rua: o cliente faz a conta de onde cada um está. O id é negativo: não é de casa nenhuma.</summary>
    public static IReadOnlyList<CarVisual> Buses(WorldState world, CityId city)
    {
        if (world.Transit is not { Runs.Count: > 0 } book) return [];
        List<CarVisual>? seen = null;
        foreach (var run in book.Runs)
        {
            if (run.City != city.Value || TransitBuses.LineOf(world, run.Line) is not { } line || book.RouteOf(run.Line, run.City) is not { } route || TransitRoutes.VehicleOf(world, line) is not { } model) continue;
            var trip = TransitRoutes.TripOf(world, line, route, run);
            (seen ??= []).Add(new CarVisual(TransitBuses.IdOf(world, line, run.City), trip.Route[0], 1, 0, line.Color ?? model.Color,
                new CarTripVisual(run.Driver, trip.OutMs, trip.HomeMs, trip.CellMs, true)
                {
                    Route = ValueList<CellCoord>.Of(trip.Route),
                    Line = ValueList<CellCoord>.Of(trip.Line!),
                    Waits = ValueList<LivingWorld.Domain.Cities.Buildings.CarWait>.Of(trip.Waits!),
                    WaitsBack = ValueList<LivingWorld.Domain.Cities.Buildings.CarWait>.Of(trip.WaitsBack!),
                    Riders = TransitRides.Riders(world, run) is { Count: > 0 } riders ? ValueList<long>.Of(riders) : null,
                })
            { SizeM = ValueList<double>.Of(model.SizeM ?? []), Style = model.Style, Model = model.Shape is null ? null : model.Id });
        }

        return (IReadOnlyList<CarVisual>?)seen ?? [];
    }

    /// <summary>Os modelos das linhas que não estão entre os das casas.</summary>
    public static IEnumerable<VehicleModelVisual> Models(WorldState world, IReadOnlyList<VehicleModelVisual> known) =>
        (world.TransitRules?.Vehicles ?? []).Where(v => v.Shape is not null && known.All(k => k.Id != v.Id)).Select(v => new VehicleModelVisual(v.Id, v.Name, v.SizeM ?? [], v.Style, v.UsePoints, v.Shape!, v.Open == true));

    public static IReadOnlyList<TransitStopVisual> Stops(WorldState world, CityId city)
    {
        if (world.Transit is not { Routes.Count: > 0 } book) return [];
        var list = new List<TransitStopVisual>();
        foreach (var route in book.Routes)
        {
            if (route.City != city.Value || route.Stops.Count == 0 || TransitBuses.LineOf(world, route.Line) is not { } line) continue;
            var shape = TransitRoutes.ShapeOf(world, line, route);
            int first = line.FromHour * 60 + line.FromMin, last = first + (line.ToHour * 60 - 1 - first) / line.EveryMin * line.EveryMin;
            for (int i = 0; i < route.Stops.Count; i++)
            {
                int after = (int)(shape.LeaveMs(route.Stops[i].At, false) / 60_000);
                list.Add(new TransitStopVisual(line.Id, line.Name, line.Toward, i, route.Stops[i].X, route.Stops[i].Y, line.Color ?? TransitRoutes.VehicleOf(world, line)?.Color ?? "5b7fa6", line.Price, first + after, last + after, line.EveryMin));
            }
        }

        return list;
    }
}
