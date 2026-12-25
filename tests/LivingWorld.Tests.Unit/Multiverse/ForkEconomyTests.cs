using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Tenure;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#691 com #168, #170 e #171: a linha nova leva a economia da mãe (donos, parcelas, cotas, salários, cofres). Dela só mudam o ramo, a
/// semente e a linhagem; com os três de volta, a cópia anda igual ao original.</summary>
public class ForkEconomyTests
{
    private static readonly string[] Identity = [nameof(WorldState.Seed), nameof(WorldState.BranchId), nameof(WorldState.Multiverse)];

    private static (WorldState World, WorldClock Clock) Village()
    {
        var (world, clock) = ScenarioRunner.Create(691, initialPopulation: 60);
        world.UseMultiverse(new MultiverseRules());
        clock.Run(world, world.Calendar.HoursPerYear + 7);
        var shop = world.Workplaces.First(w => w.Owner is not null && !w.Closed);
        shop.SetPartners([new WorkplaceStake(world.Npcs.First(n => n.IsAlive && n.Id != shop.Owner).Id, 2500)]);
        return (world, clock);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Line_opened_from_a_world_with_owners_wages_and_vaults_carries_them_and_walks_the_same()
    {
        var (world, clock) = Village();
        Assert.Contains(world.Titles!.Homes, t => t.Owner != HomeTitle.Commune);
        Assert.NotEmpty(world.Titles.Parcels);
        Assert.Contains(world.Workplaces, w => w.WageShares is not null);
        Assert.Contains(world.Workplaces, w => w.WageOffPm != 0);
        Assert.Contains(world.Cities, c => c.Treasury.Amount > 0);

        string saved = WorldSnapshot.Serialize(world);
        var mother = JsonNode.Parse(saved)!.AsObject();
        var tree = JsonNode.Parse(saved)!.AsObject();
        WorldFork.Rewrite(tree, new BranchId(1), "teste");
        Assert.Equal(mother.Select(p => p.Key).Order(), tree.Select(p => p.Key).Order());
        foreach (var (key, value) in mother)
            if (!Identity.Contains(key)) Assert.True(JsonNode.DeepEquals(value, tree[key]), $"a linha nova mudou {key}");

        var child = WorldSnapshot.Deserialize(tree.ToJsonString());
        Assert.Equal(Owned(world), Owned(child));

        foreach (string key in Identity) tree[key] = mother[key]?.DeepClone();
        var copy = WorldSnapshot.Deserialize(tree.ToJsonString());
        int days = 2 * world.Calendar.DaysPerMonth; // duas folhas, dois aluguéis e dois preços
        clock.Run(world, days * world.Calendar.HoursPerDay);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(copy, days * world.Calendar.HoursPerDay);
        Assert.Equal(Owned(world), Owned(copy));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
    }

    /// <summary>Com #1191: um corpo no ar no instante da cópia segue o mesmo trajeto na linha nova e cai no mesmo lugar; com a identidade de volta, tudo anda igual.</summary>
    [Fact]
    public void Line_opened_with_a_body_in_the_air_lands_it_in_the_same_place()
    {
        const int step = 100;
        var (world, clock) = ScenarioRunner.Create(691, initialPopulation: 20);
        world.UseMultiverse(new MultiverseRules());
        world.UsePlayers(PlayerRules.Default with { Impact = new BodyImpactRules() });
        clock.Run(world, 5 * world.Calendar.HoursPerDay + 10);
        clock.Tick(world, step);
        var grown = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is > 20 and < 60).Take(2).ToList();
        var (thrown, by) = (grown[0], grown[1]);
        if (thrown.Interior is not null) thrown.ExitBuilding();
        thrown.MoveTo(ArrivalSpot.For(world, thrown).Cell, world.CurrentDate.TotalHours);
        thrown.SetHealth(100);
        Impacts.Push(world, new TickContext(world, world.Rng, world.Scheduler), thrown, 1, 0, Impacts.MassKg(world, thrown) * 12, Impacts.Blow, by, defended: false);
        clock.Tick(world, step);
        Assert.True(PowerMobility.HeightM(world, thrown) > 0);

        var mother = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        var tree = mother.DeepClone().AsObject();
        WorldFork.Rewrite(tree, new BranchId(1), "teste");
        var child = WorldSnapshot.Deserialize(tree.ToJsonString());
        foreach (string key in Identity) tree[key] = mother[key]?.DeepClone();
        var copy = WorldSnapshot.Deserialize(tree.ToJsonString());
        Assert.Equal(PlayerCombat.Where(world, thrown), PlayerCombat.Where(child, child.FindNpc(thrown.Id)!));

        long land = thrown.Combat!.Thrown!.LandMs, up = thrown.Combat.Thrown.UpMs;
        void Walk(WorldState line, WorldClock own, long until) { while (line.CurrentDate.TotalMilliseconds < until) own.Tick(line, step); }
        var (childClock, copyClock) = (new WorldClock(ScenarioRunner.DefaultSystems()), new WorldClock(ScenarioRunner.DefaultSystems()));
        Walk(world, clock, land);
        Walk(child, childClock, land);
        Assert.True(thrown.Combat!.Thrown!.Landed);
        Assert.Equal((thrown.CurrentLocation, thrown.Health), (child.FindNpc(thrown.Id)!.CurrentLocation, child.FindNpc(thrown.Id)!.Health));
        Walk(world, clock, up + 1000);
        Walk(copy, copyClock, up + 1000);
        Assert.Null(thrown.Combat?.Thrown);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
    }

    private static string Owned(WorldState world) => string.Join('\n',
    [
        .. world.Titles!.Homes.Select(t => $"casa {t.Building} {t.Owner} {t.Occupant} {t.Rent} {t.LeaveBy}"),
        .. world.Titles.Parcels.Select(p => $"terra {p.Id} {p.Farm} {p.Owner} {p.Hectares:R} {string.Join(',', p.Cells)}"),
        .. world.Workplaces.Select(w => $"oficina {w.Id.Value} {w.Owner?.Value} {w.Treasury.Amount} {w.WagePm} {w.SlackMonths} {w.UsualFoodPrice:R} "
            + $"{string.Join(',', w.WageShares?.Select(s => $"{s.Key}={s.Value:R}") ?? [])} {string.Join(',', w.Partners?.Select(s => $"{s.Npc.Value}={s.Basis}") ?? [])}"),
        .. world.Cities.Select(c => $"cidade {c.Id.Value} {c.Treasury.Amount} {c.Commons?.WareOrders} {c.Commons?.OreLeft} {c.Commons?.OreTick}"),
    ]);
}
