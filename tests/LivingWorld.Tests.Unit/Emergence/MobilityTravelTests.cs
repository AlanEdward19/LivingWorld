using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Unit.Invention;

namespace LivingWorld.Tests.Unit.Emergence;

/// <summary>#175: quem anda menos tempo é quem tem com que atravessar, não quem mora numa cidade que "adotou" algo. O par é a mesma semente
/// com e sem a peça nas casas.</summary>
public class MobilityTravelTests
{
    private static int Give(WorldState world, IReadOnlyList<Npc> owners)
    {
        var ledger = world.Invention!;
        var design = InventionWorldTests.GiveCraft(world, owners[0]);
        foreach (var home in owners.Where(n => n.Household != owners[0].Household).GroupBy(n => n.Household!.Value))
        {
            ledger.Learn(new KnownDesign(home.First().Id.Value, design.Id, 1000, DesignOrigin.Invented, 1));
            ledger.Items.Add(new CraftedItem(ledger.NextItemId++, design.Id, home.Key.Value, home.First().City, 1, long.MaxValue, 1000));
        }
        ledger.Touch();
        return design.Id;
    }

    [Fact]
    public void Knowing_how_is_not_enough_the_trip_shortens_only_for_the_house_that_has_the_piece()
    {
        var (world, _) = ScenarioRunner.Create(1, costWeights: ScenarioRunner.RegionalCostWeights);
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null);
        var (from, to) = InventionWorldTests.WaterTrip(world);
        long before = Mobility.TravelMs(world, npc, from, to, 1.0);

        int design = Give(world, [npc]);
        long with = Mobility.TravelMs(world, npc, from, to, 1.0);
        world.Invention!.Items.Clear();
        world.Invention.Touch();
        long knowing = Mobility.TravelMs(world, npc, from, to, 1.0);

        Assert.True(with < before, $"com {with} sem {before}");
        Assert.Equal(before, knowing);
        Assert.Contains(world.Invention.Known, k => k.DesignId == design);
        Assert.Equal(0, Mobility.TravelTicks(world, npc, from, from, 1.0));
    }

    /// <summary>As casas ficam do outro lado da água de onde se trabalha e se compra. No mapa como nasce, quase ninguém precisa cruzar: o barco
    /// poupa de 0 a 12 horas por mês entre 100 pessoas, menos que o ruído de uma decisão que muda.</summary>
    private static void SettleAcrossTheWater(WorldState world)
    {
        var work = world.Workplaces.OrderBy(w => w.Id.Value).First().Location;
        var bank = world.Map.Cells.Where(c => !c.HasWater && StreetRoutes.WaterCells(world, c.Coord, work) > 0).Select(c => c.Coord)
            .OrderBy(c => Math.Max(Math.Abs(c.X - work.X), Math.Abs(c.Y - work.Y))).ThenBy(c => c.Y).ThenBy(c => c.X).Take(10).ToList();
        Assert.NotEmpty(bank);
        int i = 0;
        foreach (var home in world.Households.OrderBy(h => h.Id.Value).ToList()) home.JoinCity(home.City, bank[i++ % bank.Count]);
        foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.Household is not null)) npc.MoveTo(world.FindHousehold(npc.Household!.Value)!.Location, 0);
    }

    /// <summary>Horas em viagem por pessoa viva em 30 dias.</summary>
    private static double TravelHoursPerPerson(ulong seed, bool vehicle)
    {
        var (world, clock) = ScenarioRunner.Create(seed, costWeights: ScenarioRunner.RegionalCostWeights);
        SettleAcrossTheWater(world);
        if (vehicle) Give(world, [.. world.Npcs.Where(n => n.IsAlive && n.Household is not null)]);
        long travel = 0, alive = 0;
        int hours = world.Calendar.HoursPerDay * 30;
        for (int i = 0; i < hours; i++)
        {
            clock.Run(world, 1);
            foreach (var npc in world.Npcs)
            {
                if (!npc.IsAlive) continue;
                alive++;
                if (npc.CurrentAction == ActionType.Travel) travel++;
            }
        }
        return (double)travel * hours / Math.Max(1, alive);
    }

    [Trait("Category", "Scenario")]
    [Fact]
    public void People_whose_house_has_the_vehicle_spend_fewer_hours_travelling_in_at_least_18_of_20_seeds()
    {
        var pairs = ParallelSeeds.Map([.. Enumerable.Range(1, 20).Select(i => (ulong)i)],
            seed => (Seed: seed, With: TravelHoursPerPerson(seed, true), Without: TravelHoursPerPerson(seed, false)));

        int fewer = pairs.Count(p => p.With < p.Without);
        Assert.True(fewer >= 18, $"{fewer}/20\n{string.Join('\n', pairs.Select(p => $"seed {p.Seed}: com {p.With:F2} h, sem {p.Without:F2} h"))}");
    }
}
