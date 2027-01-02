using System.Runtime.CompilerServices;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Background;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#257: os moradores de fundo e os carros de passagem no retrato da cidade em foco. Cada ida vai ao cliente uma vez só, na saída, com a rota e o relógio (como a de qualquer pessoa em viagem), e sai na
/// chegada: o registro é o mesmo de um tick ao outro, então o delta não a repete.</summary>
public static class BackgroundProjector
{
    private const long GraceMs = 2_000; // o boneco acaba de entrar pela porta antes de sumir
    private const long AheadMs = 15_000; // o carro entra no retrato antes de sair: o cliente já tem a malha quando ele anda

    private sealed class Shown
    {
        public Dictionary<(long Id, long OutMs), NpcVisual> Walks = [];
        public Dictionary<long, CarVisual> Cars = [];
    }

    private static readonly ConditionalWeakTable<BackgroundPeople, Shown> Known = new();

    public static IReadOnlyList<NpcVisual> Walkers(ObservableContext ctx, City city)
    {
        if (city.Background is not { } people) return [];
        var world = ctx.World;
        var shown = Known.GetOrCreateValue(people);
        lock (shown)
        {
            var now = new Dictionary<(long, long), NpcVisual>();
            var seen = new Dictionary<long, NpcVisual>(); // quem chega e logo sai de novo: vale a ida mais nova
            foreach (var walk in BackgroundCrowd.Walking(world, city, world.CurrentDate.TotalMilliseconds, GraceMs))
            {
                var key = (walk.Id.Value, walk.OutMs);
                seen[walk.Id.Value] = now[key] = shown.Walks.GetValueOrDefault(key) ?? Visual(ctx, city, walk);
            }
            shown.Walks = now;
            return [.. seen.Values];
        }
    }

    private static NpcVisual Visual(ObservableContext ctx, City city, BackgroundWalk walk)
    {
        var person = BackgroundPromotion.Person(ctx.World, city, walk.Id, walk.Route[0], 0);
        return new NpcVisual(walk.Id, walk.Route[0], ActionType.Travel, city.Id, Appearance: person.Appearance)
        {
            Route = ValueList<CellCoord>.Of(walk.Route),
            RouteDepartedAtMs = walk.OutMs,
            RouteArrivalAtMs = walk.ArriveMs,
            ActionStartedAtTick = WorldMillis.ToHourFloor(walk.OutMs),
            Observable = ObservableProjector.Npc(ctx, person, null),
            Background = true,
        };
    }

    public static IReadOnlyList<CarVisual> Cars(WorldState world, City? city)
    {
        if (city?.Background is not { CarsPerHour: > 0 } people) return [];
        var shown = Known.GetOrCreateValue(people);
        long now = world.CurrentDate.TotalMilliseconds;
        lock (shown)
        {
            var cars = new Dictionary<long, CarVisual>();
            foreach (var car in BackgroundTraffic.Between(world, city, now, now + AheadMs))
                cars[car.Id] = shown.Cars.GetValueOrDefault(car.Id) ?? Visual(car);
            shown.Cars = cars;
            return [.. cars.Values];
        }
    }

    private static CarVisual Visual(BackgroundCar car) => new(car.Id, car.Route[0], 1, 0, car.Color,
        new CarTripVisual(-car.Id, car.OutMs, car.ArriveMs + 24L * WorldMillis.PerHour, car.CellMs, Off: true) { Route = ValueList<CellCoord>.Of(car.Route), Line = ValueList<CellCoord>.Of(car.Line) })
    {
        SizeM = ValueList<double>.Of(car.Model.SizeM ?? []),
        Style = car.Model.Style,
        Model = car.Model.Shape is null ? null : car.Model.Id,
        Passing = true,
    };
}
