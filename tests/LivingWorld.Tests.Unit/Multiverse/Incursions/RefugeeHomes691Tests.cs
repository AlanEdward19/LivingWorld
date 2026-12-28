using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Afterlife;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Multiverse.Incursions;

/// <summary>#691: onde mora quem fugiu de um universo que acabou, numa vila do menu que já tem gente, camas (#516, #894) e, às vezes, uma casa assombrada (#217).</summary>
public class RefugeeHomes691Tests
{
    private static (WorldState World, TickContext Ctx) Village(ulong seed)
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", seed);
        if (world.Multiverse is null) world.UseMultiverse(new MultiverseRules());
        return (world, new TickContext(world, world.Rng, world.Scheduler));
    }

    /// <summary>Oito famílias da vila <paramref name="seed"/> chegam a <paramref name="to"/>; devolve as casas que elas formaram.</summary>
    private static List<Household> Flee(ulong seed, WorldState to, TickContext there)
    {
        var (from, ctx) = Village(seed);
        var families = Crossing.Families(from, ctx).Where(f => f.Count > 1).Take(8).ToList();
        var capsules = families.Select(f => (IReadOnlyList<TravelerCapsule>)[.. f.Select(n => Crossing.Leave(from, ctx, n, to.Seed))]).ToList();
        var bodies = Crossing.ArriveTogether(to, there, capsules);
        return [.. bodies.Values.Select(id => to.FindNpc(id)!.Household!.Value).Distinct().Select(id => to.FindHousehold(id)!)];
    }

    private static List<Building> Empty(WorldState world)
    {
        var lived = world.Households.Where(h => h is { IsEmpty: false, Dwelling: not null }).Select(h => h.Dwelling!.Value).ToHashSet();
        return [.. world.Buildings.Where(b => BuildWorks.IsHouseType(world, b.BuildingTypeId) && !lived.Contains(b.Id))];
    }

    /// <summary>Um fantasma de que alguém tem pavor em cada uma das casas.</summary>
    private static void Haunt(WorldState world, IEnumerable<Building> houses) => world.RestoreAfterlife(new AfterlifeLedger
    {
        Hauntings = [.. houses.Select((b, i) => new HauntingEntry { Ghost = 900_000 + i, Building = b.Id.Value, EveryHours = 6, Strength = 50, Dread = [new() { Household = 1, Value = 10 }] })],
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Refugees_take_the_empty_house_unless_it_is_haunted(bool haunted)
    {
        var (world, ctx) = Village(7);
        var left = world.Households.First(h => h is { IsEmpty: false, Dwelling: not null } && world.FindBuilding(h.Dwelling.Value) is { UnderWork: null, Position: not null });
        left.Evict(ctx.CurrentTick); // ao menos uma casa pronta e vazia
        var empty = Empty(world);
        Assert.NotEmpty(empty);
        if (haunted) Haunt(world, empty);

        var homes = Flee(42, world, ctx);

        Assert.True(homes.Count >= 8, $"{homes.Count}");
        bool taken = homes.Any(h => h.Dwelling is { } roof && empty.Any(b => b.Id == roof));
        Assert.Equal(!haunted, taken);
    }

    [Fact]
    public void Refugees_do_not_move_into_a_house_the_fire_ruined()
    {
        var (world, ctx) = Village(7);
        var left = world.Households.First(h => h is { IsEmpty: false, Dwelling: not null } && world.FindBuilding(h.Dwelling.Value) is { UnderWork: null, Position: not null });
        left.Evict(ctx.CurrentTick);
        var empty = Empty(world);
        foreach (var house in empty) world.Fire!.SetDamage(house.Id.Value, 1000); // #210

        var homes = Flee(42, world, ctx);

        Assert.True(empty.Count > 0 && homes.Count >= 8, $"{empty.Count} {homes.Count}");
        Assert.DoesNotContain(homes, h => h.Dwelling is { } roof && empty.Any(b => b.Id == roof));
    }

    [Fact]
    public void Refugees_taken_in_never_come_before_the_family_of_the_house_in_the_beds()
    {
        int lodged = 0;
        foreach (ulong seed in new ulong[] { 7, 42, 11 })
        {
            var (world, ctx) = Village(seed);
            Haunt(world, Empty(world)); // sem casa vaga, só resta o favor ou a rua
            var beds = world.Households.Where(h => h is { IsEmpty: false, Dwelling: not null }).ToDictionary(h => h.Id, h =>
                h.Members.ToDictionary(m => m, m => FamilyBeds.SpotOf(world, world.FindNpc(m)!, world.FindBuilding(h.Dwelling!.Value)!)));

            foreach (var guest in Flee(seed + 100, world, ctx).Where(h => h.Dwelling is not null))
            {
                var living = world.HouseholdsIn(guest.Dwelling!.Value);
                Assert.True(living.Count > 1 && beds.ContainsKey(living[0].Id), $"{seed}: {living.Count} famílias, a primeira é {living[0].Id.Value}");
                if (world.ObjectCatalog?.FamilyBedsFor(world.FindBuilding(guest.Dwelling.Value)!.BuildingTypeId) is null) continue;
                Assert.Equal(world.CurrentDate.TotalHours, guest.JoinedHomeAtTick);
                foreach (var (id, bed) in beds[living[0].Id]) Assert.Equal(bed, FamilyBeds.SpotOf(world, world.FindNpc(id)!, world.FindBuilding(guest.Dwelling.Value)!));
                lodged++;
            }
        }

        Assert.True(lodged > 0, "ninguém foi acolhido numa casa com camas por família");
    }
}
