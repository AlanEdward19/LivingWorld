using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#179: o aceite pareado, nas rotas e no tempo de verdade de 20 sementes: com animal, o mesmo carro leva mais por ida e vai mais
/// longe que puxado à mão; na mesma vila, a rua calçada encurta a viagem de quem puxa carga.</summary>
[Trait("Category", "Scenario")]
public class HaulPairTests
{
    private const int Seeds = 20, Needed = 18;
    private const double DayHours = 8;
    private static readonly HaulRules Haul = new();
    private static readonly InventionRules On = new CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules) with { Haul = Haul };

    private static List<DesignPart> CartParts()
    {
        var wood = On.Materials.First(m => !m.CoatingOnly && m.NaturalShape == PartShape.Cylinder && m.TensileMPa >= 30);
        var deck = new DesignPart(PartShape.Box, 1000, 600, 40, 0, (short)wood.Id, 0, JointKind.Fixed, -1, 0, 0, 0);
        var wheel = new DesignPart(PartShape.Cylinder, 60, 300, 300, 0, (short)wood.Id, 0, JointKind.Axle, 0, 470, 0, -300);
        return [deck, wheel, wheel with { OffsetXMm = -470 }];
    }

    /// <summary>A vila depois de um mês, com as rotas de cada oficina a cada casa que o carro percorre.</summary>
    private static (WorldState World, List<(CellCoord From, CellCoord To)> Routes) Village(ulong seed)
    {
        var (world, clock) = ScenarioRunner.Create(seed, inventionRules: On);
        clock.Run(world, world.Calendar.HoursPerMonth);
        var routes = new List<(CellCoord, CellCoord)>();
        foreach (var shop in world.Workplaces.OrderBy(w => w.Id.Value))
            foreach (var home in world.Households.Where(h => !h.IsEmpty && !h.IsHomeless && h.Location != shop.Location).OrderBy(h => h.Id.Value))
                routes.Add((shop.Location, home.Location));
        return (world, routes);
    }

    [Fact]
    public void Animal_pull_raises_the_load_per_trip_and_the_reach_of_a_day_against_pulling_by_hand_in_at_least_18_of_20_seeds()
    {
        var pull = PhysicsEvaluator.Pull(CartParts(), On);
        var hand = new Means(pull, 1000, 1, null, 1000, 0);
        var team = new Means(pull, 1000, 1, Haul.Animals[0], 1000, 1);
        int better = 0;
        var lines = new List<string>();
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            var (world, routes) = Village(seed);
            double handKg = 0, teamKg = 0, handKm = 0, teamKm = 0;
            foreach (var (from, to) in routes)
            {
                var way = Transport.WayOf(world, from, to);
                long byHand = Transport.CapacityG(On, hand, way), byTeam = Transport.CapacityG(On, team, way);
                handKg += byHand / 1000.0;
                teamKg += byTeam / 1000.0;
                handKm += DayHours * WorldScale.ReferenceWalkMps * 3.6 / Transport.PaceFactor(world, hand, way, byHand); // os dois com a carga que a mão leva
                teamKm += DayHours * WorldScale.ReferenceWalkMps * 3.6 / Transport.PaceFactor(world, team, way, byHand);
            }
            if (teamKg > handKg && teamKm > handKm) better++;
            lines.Add($"seed {seed}: {routes.Count} rotas, à mão {handKg / routes.Count:F0} kg {handKm / routes.Count:F1} km/dia, com boi {teamKg / routes.Count:F0} kg {teamKm / routes.Count:F1} km/dia");
        }
        Assert.True(better >= Needed, $"{better}/{Seeds}\n{string.Join('\n', lines)}");
    }

    [Fact]
    public void Paved_streets_shorten_the_trip_of_who_pulls_a_load_in_at_least_18_of_20_seeds()
    {
        int better = 0;
        var lines = new List<string>();
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            double dirt = Hours(seed, GroundSurface.Dirt), stone = Hours(seed, GroundSurface.Stone);
            if (stone < dirt) better++;
            lines.Add($"seed {seed}: terra {dirt:F0} s, pedra {stone:F0} s");
        }
        Assert.True(better >= Needed, $"{better}/{Seeds}\n{string.Join('\n', lines)}");
    }

    private static double Hours(ulong seed, GroundSurface surface)
    {
        var (world, routes) = Village(seed);
        var npc = world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20).OrderBy(n => n.Id.Value).First();
        var ground = world.Ground!;
        for (int cell = 0; cell < world.Map.Width * world.Map.Height; cell++)
            if (ground.SurfaceAt(cell) != GroundSurface.None) ground.SetSurface(cell, surface);
        ground.SurfaceVersion++;
        var ledger = world.Invention!;
        var design = Design.Create(CartParts(), npc.Id.Value, 1, 0, 0, DesignOrigin.Invented);
        ledger.AddDesign(design);
        ledger.MarkHaulDesign(design.Id);
        long id = ledger.NextItemId++;
        ledger.Items.Add(new CraftedItem(id, design.Id, npc.Household!.Value.Value, npc.City, 1, long.MaxValue, 1000));
        ledger.HoldAlso(npc.Id.Value, id);
        ledger.AddTripGrams(npc.Id.Value, 40_000);
        ledger.Touch();
        return routes.Average(r => Mobility.TravelMs(world, npc, r.From, r.To, 1.0)) / 1000.0;
    }
}
