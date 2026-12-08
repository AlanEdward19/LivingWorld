using LivingWorld.Api.Visual.Projection;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#314: quem o motor punha para dormir deitava na célula do último uso (o vaso, a mesa da cozinha, a TV): a ocupação horária só levava à cama quem estava fora do prédio,
/// e o cliente, sem achar a "primeira cama do tipo de prédio" (a casa trocou pela cama boa), desenhava o corpo deitado no piso. Antes: ~50 de ~55 começos de sono fora da cama em 7 dias.</summary>
public class SleepPlace314Tests
{
    /// <summary>As células (andar, célula local) das peças onde se dorme na casa: a que delega a dormir (a cama) ou a que tem <c>sleeps</c> (o sofá). Conta independente da do motor.</summary>
    private static HashSet<(int Floor, int X, int Y)> SleepCells(WorldState world, Building home)
    {
        var catalog = world.ObjectCatalog!;
        var cells = new HashSet<(int, int, int)>();
        foreach (var piece in HomeFurniture.Of(home, catalog))
            if (piece.Spot is { } spot && catalog.Find(piece.Id) is { Uses: { } uses } d && uses.Any(u => u.Action == (int)ActionType.Sleep || u.Sleeps > 0))
                foreach (var c in FurnitureBody.Of(d, spot.Cell, spot.Facing).Cells) cells.Add((spot.Floor, c.X, c.Y));
        return cells;
    }

    private static bool OnSleepPiece(WorldState world, Npc npc) =>
        HomeLife.HomeOf(world, npc) is { } home && npc.Interior is { } inside && inside.Building == home.Id
        && SleepCells(world, home).Contains((inside.Floor.Value, inside.LocalCell.X, inside.LocalCell.Y));

    [Theory]
    [InlineData(275UL, false)]
    [InlineData(1UL, false)]
    [InlineData(2UL, false)]
    [InlineData(275UL, true)]
    public void Every_sleep_in_fourteen_days_of_the_sandbox_starts_and_stays_on_a_bed_or_the_sofa_never_on_the_floor(ulong seed, bool body)
    {
        var run = Couple(body, 7, seed);
        var asleep = new HashSet<long>();
        var off = new List<string>();
        var starts = new Dictionary<string, int>();
        int samples = 0, wrongPiece = 0;
        Live(run, 14, w =>
        {
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.CurrentAction != ActionType.Sleep || HomeLife.HomeOf(w, n) is not { } home || PlayerGround.InsideBuilding(w, n) != home.Id.Value) // em casa: dentro da planta (não só na célula da porta)
                {
                    asleep.Remove(n.Id.Value);
                    continue;
                }

                bool start = asleep.Add(n.Id.Value);
                if (start) starts[n.Name] = starts.GetValueOrDefault(n.Name) + 1;
                samples++;
                if (!OnSleepPiece(w, n)) off.Add($"{n.Name} {(start ? "deitou" : "dormia")} em {n.Interior?.LocalCell} às {w.CurrentDate.TotalHours % 24}h do dia {w.CurrentDate.TotalHours / 24}");
                if (start && InteriorProjector.BuildOccupants(w, home.Id)?.FirstOrDefault(o => o.Npc == n.Id) is { } seen
                    && !HomeFurniture.Of(home, w.ObjectCatalog!).Any(p => p.Id == seen.UsingObject)) wrongPiece++; // o cliente acha a peça em que a pessoa deita
            }
        });

        var residents = run.World.Npcs.Where(n => n.IsAlive && HomeLife.HomeOf(run.World, n) is not null).Select(n => n.Name).ToList();
        Assert.All(residents, name => Assert.True(starts.GetValueOrDefault(name) >= 14, $"{name}: só {starts.GetValueOrDefault(name)} começos de sono em casa em 14 dias")); // toda noite (o vigia de dia) cada morador dorme em casa
        Assert.True(off.Count == 0, $"{off.Count} de {samples} amostras de sono fora da cama e do sofá: {string.Join("; ", off.Take(5))}");
        Assert.Equal(0, wrongPiece);
    }

    private static (WorldState World, Npc Marina, Npc Rafael, Building Home, IReadOnlyList<HomePiece> Pieces) House()
    {
        var run = Couple(body: false, 21, 275);
        var home = HomeLife.HomeOf(run.World, run.Rafael)!;
        return (run.World, run.Marina, run.Rafael, home, HomeFurniture.Of(home, run.World.ObjectCatalog!));
    }

    private static void SitOnSofa(WorldState world, Npc npc, Building home, IReadOnlyList<HomePiece> pieces)
    {
        int sofa = pieces.ToList().FindIndex(p => p.Id == "sofa");
        var seat = ObjectUsage.Resolve(world, home.Id.Value, sofa, "relax").Value!;
        Assert.True(InteriorEntry.TryEnter(world, npc, home.Id, new FloorLevel(seat.Floor), new(seat.Cell.X - home.Position!.Value.X, seat.Cell.Y - home.Position!.Value.Y)).IsSuccess);
    }

    private static string? PieceUnder(WorldState world, Npc npc, IReadOnlyList<HomePiece> pieces) =>
        pieces.FirstOrDefault(p => p.Spot is { } s && s.Floor == npc.Interior!.Floor.Value && FurnitureBody.Of(world.ObjectCatalog!.Find(p.Id), s.Cell, s.Facing).Cells.Contains(npc.Interior.LocalCell))?.Id;

    private static void FallAsleep(WorldState world, Npc npc, double sleep)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        npc.MoveTo(world.FindHousehold(npc.Household!.Value)!.Location, world.CurrentDate.TotalHours); // em casa (a hora de partida não importa)
        HomeLife.Add(world, npc, "sleep", sleep - (HomeLife.Value(world, npc, "sleep", now) ?? 0), now);
        npc.SetCurrentActionAtMs(ActionType.Sleep, now);
        Assert.True(SleepPlace.Settle(world, npc), $"{npc.Name} não achou onde dormir");
    }

    [Fact]
    public void Who_is_sitting_on_the_sofa_and_only_tired_gets_up_and_goes_to_the_double_bed_and_the_spouse_lies_down_beside()
    {
        var (world, marina, rafael, home, pieces) = House();
        SitOnSofa(world, rafael, home, pieces);
        FallAsleep(world, rafael, 40);
        FallAsleep(world, marina, 40);

        Assert.Equal("bed", PieceUnder(world, rafael, pieces));
        Assert.Equal("bed", PieceUnder(world, marina, pieces)); // a cama de casal leva dois (sleeps: 2 no dado), ninguém vai para o piso
    }

    [Fact]
    public void Who_the_critical_sleep_catches_on_the_sofa_dozes_there_sitting_and_the_client_sees_the_sofa_use()
    {
        var (world, _, rafael, home, pieces) = House();
        SitOnSofa(world, rafael, home, pieces);
        FallAsleep(world, rafael, 5); // abaixo de NeedCritical.below.sleep (12): não levanta

        Assert.Equal("sofa", PieceUnder(world, rafael, pieces));
        var seen = InteriorProjector.BuildOccupants(world, home.Id)!.Single(o => o.Npc == rafael.Id);
        Assert.Equal(("sofa", "relax"), (seen.UsingObject, seen.UsingUse)); // a pose do assento (recostado), não deitado
    }
}
