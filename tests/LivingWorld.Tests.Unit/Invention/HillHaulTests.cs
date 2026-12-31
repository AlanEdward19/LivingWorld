using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Invention;
using LivingWorld.Tests.Unit.Economy.Mining;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#1221: no relevo, o carro e o animal de carga sentem o sobe e desce do meio do caminho, e a rota de quem leva carga pode ser outra.</summary>
public class HillHaulTests
{
    private const int Apart = 48;
    private static readonly HaulRules Haul = new();
    private static Means Donkey => new(default, 0, 0, Haul.Animals[1], 1000, 1);
    private static Means Handcart => new(new PullProfile(FailureMode.None, GroundMode.Roll, 40_000, 400_000, 25_000, 5_000, 0, 600), 1000, 1, null, 0, 0);

    private static Means OxCart => Handcart with { AnimalId = 1, Animal = Haul.Animals[0], TrainedPm = 1000 };

    private static double Hours(WorldState world, in Means m, CellCoord from, CellCoord to, long grams) =>
        StreetRoutes.CostOf(world, from, to).Cost * Transport.PaceFactor(world, m, Transport.WayOf(world, from, to), grams);

    /// <summary>Pares à mesma distância e com as pontas quase na mesma altura, com o quanto a rota sobe no meio.</summary>
    private static List<(CellCoord A, CellCoord B, double Up)> Pairs(WorldState world)
    {
        var g = world.Map.Geology!;
        var found = new List<(CellCoord, CellCoord, double)>();
        for (int y = 4; y < g.Height - 4; y += 4)
            for (int x = 4; x < g.Width - Apart - 4; x += 4)
            {
                var (a, b) = (new CellCoord(x, y), new CellCoord(x + Apart, y));
                if (g.IsWater(a) || g.IsWater(b) || !world.Map.TryGetCell(a, out var ca) || !world.Map.TryGetCell(b, out var cb)) continue;
                if (Transport.WayOf(world, a, b) is not { Slope: { } slope, Ground.DepthMm: 0 } || Math.Abs(slope.UpM - slope.DownM) > 2) continue;
                found.Add((a, b, slope.UpM));
            }
        return found;
    }

    [Fact]
    public void The_same_load_takes_longer_over_the_hill_than_along_the_valley()
    {
        var (world, _) = MountainVillage.Load();
        var pairs = Pairs(world);
        var hill = pairs.MaxBy(p => p.Up);
        var valley = pairs.MinBy(p => p.Up);
        Assert.True(hill.Up > valley.Up + 10, $"morro {hill.Up} vale {valley.Up}");
        foreach (var m in new[] { Donkey, Handcart })
        {
            double walked = StreetRoutes.CostOf(world, hill.A, hill.B).Cost / StreetRoutes.CostOf(world, valley.A, valley.B).Cost;
            double hauled = Hours(world, m, hill.A, hill.B, 60_000) / Hours(world, m, valley.A, valley.B, 60_000);
            Assert.True(hauled > walked * 1.05, $"{m}: a pé {walked:F3}, com carga {hauled:F3}"); // o morro pesa mais em quem leva carga do que em quem anda
            var rules = world.InventionRules!;
            Assert.True(Transport.CapacityG(rules, m, Transport.WayOf(world, hill.A, hill.B)) < Transport.CapacityG(rules, m, Transport.WayOf(world, valley.A, valley.B)), $"{m}");
        }
    }

    [Fact]
    public void A_steep_descent_slows_the_loaded_cart_and_a_gentle_one_does_not()
    {
        var (world, _) = MountainVillage.Load();
        double Pace(double downM) => Transport.PaceFactor(world, Handcart, Transport.Plain(GroundSurface.Dirt) with { Slope = new RouteSlope(0, downM, 0, 1) }, 150_000);
        Assert.True(Pace(30) <= Pace(0), $"suave {Pace(30)} plano {Pace(0)}"); // 3%: o carro quase rola sozinho
        Assert.True(Pace(150) > Pace(0) * 1.2, $"íngreme {Pace(150)} plano {Pace(0)}"); // 15%: segura-se o carro
    }

    [Fact]
    public void Whoever_leads_a_loaded_animal_takes_the_gentler_way_when_it_is_quicker_and_walks_it()
    {
        var (world, _) = MountainVillage.Load();
        var npc = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20).MinBy(n => n.Id.Value)!;
        var ledger = world.Invention!;
        ledger.Herd ??= [];
        ledger.Herd.Add(new DraftAnimal(++ledger.LastAnimalId, Haul.Animals[1].Id, npc.Household!.Value.Value, npc.City, 0, false, 1000, 1000));
        ledger.Lead(npc.Id.Value, ledger.LastAnimalId);
        ledger.AddTripGrams(npc.Id.Value, 60_000);
        int gentler = 0;
        foreach (var (a, b, _) in Pairs(world))
        {
            npc.MoveTo(a, 0);
            if (Transport.PathFor(world, npc, a, b) is not { } by) { Assert.Null(Transport.CellsFor(world, npc, a, b, stairs: false)); continue; }
            gentler++;
            var way = Transport.WayOf(world, a, b);
            Assert.True(Transport.PaceFactor(world, Donkey, way, 60_000) < Transport.PaceFactor(world, Donkey, way with { Gentle = null }, 60_000));
            var usual = StreetRoutes.PathOf(world, a, b);
            var taken = Transport.CellsFor(world, npc, a, b, stairs: false)!;
            Assert.Equal((usual[0], usual[^1]), (taken[0], taken[^1]));
            Assert.NotEqual(usual, taken);
            Assert.Same(by, Transport.PathFor(world, npc, a, b)); // procurada uma vez, guardada com a rota
        }
        Assert.True(gentler > 0, "nenhum par com rota mais suave");
    }

    [Fact]
    public void With_two_roads_the_cart_takes_the_longer_and_less_steep_one_with_a_load_the_steep_one_does_not_allow()
    {
        var (world, _) = MountainVillage.Load();
        var rules = world.InventionRules!;
        var ground = world.Ground!;
        int around = 0;
        foreach (var (a, b, up) in Pairs(world).Where(p => p.Up > 3))
        {
            var state = StreetRoutes.StateOf(world);
            int from = a.Y * state.W + a.X, to = b.Y * state.W + b.X;
            if (HillTrail.FindGentle(state, from, to) is not { } trail) continue;
            var paved = new List<int>();
            for (int i = 1; i < trail.Length; i++) Pave(state.W, trail[i - 1], trail[i]);
            Pave(state.W, from, to);
            ground.SurfaceVersion++;
            var way = Transport.WayOf(world, a, b);
            long steep = Transport.CapacityG(rules, OxCart, way with { Gentle = null }), most = Transport.CapacityG(rules, OxCart, way);
            Assert.True(most >= steep, $"{a} {b}: {most} < {steep}");
            var other = way.Gentle!.FirstOrDefault(o => o.Route.ByStreets);
            if (other is not null && most > steep * 2 && other.Ratio > 1.1)
            {
                around++;
                double asUsual = Transport.PaceFactor(world, OxCart, way with { Gentle = null }, most), taken = Transport.PaceFactor(world, OxCart, way, most);
                Assert.True(taken > other.Ratio && Math.Abs(taken - asUsual) > 1e-6, $"{a} {b}: {taken} {asUsual}"); // foi pela mais longa
                Assert.Equal(Transport.PaceFactor(world, OxCart, way with { Gentle = null }, 1_000), Transport.PaceFactor(world, OxCart, way, 1_000)); // vazio, vai pela de sempre
                Assert.Equal(0, other.Route.OffNet); // não sai da rua
            }
            foreach (int c in paved) ground.SetSurface(c, GroundSurface.None);
            ground.SurfaceVersion++;

            void Pave(int w, int s, int e)
            {
                int n = Math.Max(Math.Abs(e % w - s % w), Math.Abs(e / w - s / w));
                for (int i = 0; i <= n; i++)
                {
                    int c = (int)Math.Round(s / w + (e / w - s / w) * (double)i / n) * w + (int)Math.Round(s % w + (e % w - s % w) * (double)i / n);
                    if (ground.SurfaceAt(c) != GroundSurface.None) continue;
                    ground.SetSurface(c, GroundSurface.Dirt);
                    paved.Add(c);
                }
            }
        }
        Assert.True(around > 0, "nenhuma subida com volta que valha");
    }

    [Fact]
    public void Without_relief_nothing_changes()
    {
        var (world, _) = MountainVillage.Load(root => { root.Remove("Relief"); foreach (var (_, r) in root["Recipes"]!.AsObject()) r!.AsObject().Remove("Mine"); });
        var way = Transport.WayOf(world, new CellCoord(20, 20), new CellCoord(80, 60));
        Assert.Null(way.Slope);
        Assert.Empty(way.Gentle!);
    }
}
