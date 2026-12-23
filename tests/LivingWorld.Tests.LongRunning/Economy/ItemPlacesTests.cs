using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Economy;

/// <summary>#176: com <see cref="CargoRules"/>, cada peça inventada tem um dono e um lugar a cada tick (na casa, com uma pessoa, na banca
/// ou no chão) e a conta de cada recurso fecha contando o que vai nas mãos e no recipiente como um inventário só.</summary>
public class ItemPlacesTests
{
    private sealed class Losses : IWorldEventSink
    {
        public Dictionary<int, long> Lost { get; } = [];

        public void Record(WorldEvent evt)
        {
            if (evt.Kind != WorldEventKind.ResourceLost) return;
            var parts = evt.Payload!.Split('|');
            int id = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            Lost[id] = Lost.GetValueOrDefault(id) + long.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>O primeiro defeito de lugar ou de dono; nulo = todas as peças certas.</summary>
    private static string? Misplaced(WorldState world)
    {
        var ledger = world.Invention!;
        var items = ledger.Items.ToDictionary(i => i.Id);
        var places = new Dictionary<long, int>();
        foreach (var h in ledger.Held ?? [])
        {
            if (!items.TryGetValue(h.ItemId, out var held)) continue; // gastou: sai das mãos no fecho do mês
            if (world.FindNpc(new NpcId(h.NpcId)) is not { IsAlive: true }) return $"a peça {h.ItemId} está com {h.NpcId}, que não vive";
            if (held.ForSale) return $"a peça {h.ItemId} está à venda e com {h.NpcId}";
            places[h.ItemId] = places.GetValueOrDefault(h.ItemId) + 1;
        }
        foreach (var l in ledger.Leavings ?? [])
            if (l.ItemId != 0 && items.ContainsKey(l.ItemId)) places[l.ItemId] = places.GetValueOrDefault(l.ItemId) + 1;
        foreach (var (item, count) in places) if (count > 1) return $"a peça {item} está em {count} lugares";
        foreach (var item in items.Values)
            if (!places.ContainsKey(item.Id) && !item.ForSale && world.FindHousehold(new HouseholdId(item.HouseholdId)) is null)
                return $"a peça {item.Id} é da casa {item.HouseholdId}, que não existe";
        return null;
    }

    private static long Stocked(WorldState world, ResourceType resource) =>
        world.Workplaces.Sum(w => w.Stock.GetValueOrDefault(resource)) + world.Households.Sum(h => h.Stock.GetValueOrDefault(resource))
        + world.Cities.Sum(c => c.Stock.GetValueOrDefault(resource))
        + world.CropBatches.Where(c => c.CropResourceId == resource.Id).Sum(c => c.Barn + c.SeedReserve)
        + world.Invention!.CarriedTotal(resource.Id) + world.Invention.GroundTotal(resource.Id);

    [Trait("Category", "Scenario")]
    [Theory]
    [InlineData(42UL, false)]
    [InlineData(7UL, false)]
    [InlineData(42UL, true)] // #179: com a tração, o frete entre oficinas anda nas mãos do portador e a conta fecha igual
    [InlineData(7UL, true)]
    public void Cargo_ten_years_every_item_has_one_owner_and_one_place_and_resources_balance_at_every_tick(ulong seed, bool haul)
    {
        var losses = new Losses();
        var rules = new CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules);
        if (haul) rules = rules with { Haul = new HaulRules() };
        var (world, clock) = ScenarioRunner.Create(seed, inventionRules: rules, costWeights: ScenarioRunner.RegionalCostWeights);
        clock = new WorldClock(ScenarioRunner.DefaultSystems(), clock.MaxIterationsPerTick, losses);
        var resources = new[] { 1, 2, 4, rules.Cargo!.GravelResourceId, rules.Cargo.FishResourceId }.Concat(rules.Cargo.Materials.Select(m => m.Resource)).Select(id => new ResourceType(id)).ToArray();
        var initial = resources.ToDictionary(r => r, r => Stocked(world, r));
        long ticks = 10L * world.Calendar.HoursPerYear;
        int mostItems = 0, mostHeld = 0;
        for (long tick = 0; tick < ticks; tick++)
        {
            clock.Tick(world);
            if (Misplaced(world) is { } error) Assert.Fail($"seed {seed} tick {tick}: {error}");
            mostItems = Math.Max(mostItems, world.Invention!.Items.Count);
            mostHeld = Math.Max(mostHeld, world.Invention.Held?.Count ?? 0);
            var tally = world.InventionTally;
            long stored = world.Invention.Stored.Sum(s => s.Grams);
            Assert.True(tally.MaterialGramsIn + tally.SalvagedGrams == tally.MaterialGramsUsed + tally.MaterialGramsLost + stored,
                $"seed {seed} tick {tick} material: {tally.MaterialGramsIn} + {tally.SalvagedGrams} != {tally.MaterialGramsUsed} + {tally.MaterialGramsLost} + {stored}");
            foreach (var r in resources)
            {
                long left = initial[r] + world.ResourceProduced.GetValueOrDefault(r);
                long right = world.ResourceConsumed.GetValueOrDefault(r) + Stocked(world, r) + losses.Lost.GetValueOrDefault(r.Id);
                Assert.True(left == right, $"seed {seed} tick {tick} recurso {r.Id}: {left} != {right}");
            }
        }
        Assert.True(world.InventionTally.MaterialGramsUsed > 0, "nenhuma peça gastou material");
        Assert.True(mostItems > 0 && mostHeld > 0, $"o mundo precisa ter peças ({mostItems}) e gente com elas ({mostHeld}) para o teste dizer algo");
    }
}
