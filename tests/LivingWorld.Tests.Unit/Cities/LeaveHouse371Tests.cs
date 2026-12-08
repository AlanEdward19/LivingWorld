using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#371: quem sai de casa não está mais dentro dela. A ida (ao posto, ao passeio, à visita, ao mercado) tirava o corpo da rua só na passada horária da ocupação: no passo de 5 min do admin
/// o viajante andava com o interior da casa até a hora cheia, e o passo à toa de quem estava no sofá levava a célula para fora da casa com o corpo lá dentro (a pose pulava para a rua no meio da TV).</summary>
public class LeaveHouse371Tests
{
    private sealed record Readings(long Steps, long TravelOutWithInterior, long InsideWithCellOutside, long UsingAwayFromPiece, long DeparturesFromInside, long StayingInside, int Absences);

    private static bool Covers(WorldState world, long building, CellCoord cell) =>
        world.FindBuilding(new BuildingId(building)) is { Position: { } origin } b && BuildingLayoutCache.Of(b).CoversGround(new CellCoord(cell.X - origin.X, cell.Y - origin.Y));

    /// <summary>Anda <paramref name="days"/> dias do sandbox e lê cada pessoa a cada passo: em viagem para fora do prédio com o interior dele, dentro de um prédio com a célula fora dele, usando a peça de um prédio
    /// com o corpo fora dele; e, para o controle, as partidas de dentro de um prédio e as leituras de quem segue em casa (à toa, dormindo) dentro dela.</summary>
    private static Readings Measure(bool body, ulong seed, int days)
    {
        var run = Couple(body, 7, seed);
        long steps = 0, travelOut = 0, cellOut = 0, awayUse = 0, departures = 0, staying = 0;
        var wasInside = new Dictionary<long, bool>();
        var outcome = Live(run, days, w =>
        {
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive) continue;
                steps++;
                bool travelling = n.CurrentAction == ActionType.Travel;
                if (travelling && n.Interior is { } inside && !Covers(w, inside.Building.Value, n.TravelLegTo ?? n.CurrentLocation)) travelOut++;
                if (!travelling && n.Interior is { } at && !Covers(w, at.Building.Value, n.CurrentLocation)) cellOut++;
                if (n.BodyTask is { Action: ObjectUsage.Action, Doing: true, Building: var used } && used != 0 && n.Interior?.Building.Value != used && !Covers(w, used, n.CurrentLocation)) awayUse++;
                if (travelling && n.ActionStartedAtMs == w.CurrentDate.TotalMilliseconds && wasInside.GetValueOrDefault(n.Id.Value)) departures++;
                if (!travelling && n.Interior is { } home && n.Household is { } h && w.FindHousehold(h)?.Dwelling == home.Building) staying++;
                wasInside[n.Id.Value] = n.Interior is not null;
            }
        });
        return new Readings(steps, travelOut, cellOut, awayUse, departures, staying, outcome.Absences);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(275UL)]
    [InlineData(2UL)]
    public void Whoever_leaves_a_building_is_outside_it_from_the_door_on_and_whoever_stays_home_stays_inside(ulong seed)
    {
        var r = Measure(body: false, seed, 14);

        Assert.True(r.DeparturesFromInside > 30, $"só {r.DeparturesFromInside} saídas de dentro de casa: a medida não viu a porta"); // a medida vê as idas que começam dentro de um prédio
        Assert.Equal(0, r.TravelOutWithInterior); // antes: 25–38 leituras por semente (o posto, o passeio, a conversa no vizinho)
        Assert.Equal(0, r.InsideWithCellOutside); // antes: 329–1076 (o passo à toa levava a célula para a rua com o corpo no sofá)
        Assert.Equal(0, r.UsingAwayFromPiece); // antes: 6–18 (a TV da sala com o corpo na rua, depois da passada horária)
        Assert.True(r.StayingInside > r.Steps / 10, $"quem fica em casa ficou dentro dela em só {r.StayingInside} de {r.Steps} leituras"); // controle: quem não sai continua dentro
        Assert.Equal(0, r.Absences); // o horário do turno segue (#258)
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_body_a_player_conducts_follows_the_same_door()
    {
        var r = Measure(body: true, 1, 7);

        Assert.True(r.DeparturesFromInside > 10, $"só {r.DeparturesFromInside} saídas de dentro de casa");
        Assert.Equal(0, r.TravelOutWithInterior);
        Assert.Equal(0, r.InsideWithCellOutside);
        Assert.Equal(0, r.Absences);
    }

    [Fact]
    public void Leaving_for_somewhere_outside_takes_the_body_out_and_walking_to_another_room_of_the_same_house_does_not()
    {
        var run = Couple(body: false);
        var world = run.World;
        var marina = run.Marina;
        var home = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var origin = home.Position!.Value;
        var cells = BuildingLayoutCache.Of(home).WalkableByFloor[0];
        var here = new CellCoord(origin.X + cells[0].Cell.X, origin.Y + cells[0].Cell.Y);
        var room = new CellCoord(origin.X + cells[^1].Cell.X, origin.Y + cells[^1].Cell.Y);
        marina.MoveTo(here, world.CurrentDate.TotalHours);
        Assert.True(InteriorEntry.TryEnter(world, marina, home.Id, new FloorLevel(0), cells[0].Cell).IsSuccess);

        BehaviorDecisionSystem.StepOutFor(world, marina, room);
        Assert.Equal(home.Id, marina.Interior?.Building); // controle: o outro cômodo é dentro da mesma casa

        var market = world.Workplaces.First().Location;
        Assert.False(Covers(world, home.Id.Value, market));
        BehaviorDecisionSystem.StepOutFor(world, marina, market);
        Assert.Null(marina.Interior); // a ida ao mercado começa na porta: fora de casa
    }
}
