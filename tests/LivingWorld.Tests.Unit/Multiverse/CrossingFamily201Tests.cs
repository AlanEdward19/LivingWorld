using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#201, #192, #173 e #1186 com a travessia (#691): a criança nos braços, quem a acolheu, o contrato, o noivado e o pai social quando alguém muda de universo.</summary>
public class CrossingFamily201Tests
{
    private static readonly Personality Kind = Personality.Create(50, 50, 50, 50, 50, 50, 50, 90, 50, 50).Value!;

    private static (WorldState World, WorldClock Clock, TickContext Ctx) Village(ulong seed)
    {
        var (world, clock) = ScenarioRunner.Create(seed, familyRules: ScenarioRunner.DefaultFamilyRules with { SmallChild = SmallChildRules.Default });
        if (world.Multiverse is null) world.UseMultiverse(new MultiverseRules());
        return (world, clock, new TickContext(world, world.Rng, world.Scheduler));
    }

    private static Npc Person(WorldState world, Sex sex, int age, Household? home, CellCoord at, Npc? mother = null)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(1), at, mother?.Id, null, household: null, health: 100,
            personality: Kind, profession: new ProfessionType(1), currentLocation: at, city: world.ActiveCities().First().Id);
        npc.SetBody(age < 5 ? 0.8 : 1.7, age < 5 ? 10 : 65, age < 5 ? 3 : 28);
        npc.ConfigureNeedDecay(world.NeedsRules, world.CurrentDate.TotalHours);
        world.AddNpc(npc);
        world.ReplaceNpcWake(npc.Id.Value, world.CurrentDate.TotalHours + 1);
        if (home is null) return npc;
        home.AddMember(npc.Id);
        npc.JoinHousehold(home.Id);
        return npc;
    }

    private static (Household Home, Npc Mother, Npc Father, Npc Baby) Family(WorldState world)
    {
        var at = world.Households.First(h => !h.IsEmpty).Location;
        var mother = Person(world, Sex.Female, 30, null, at);
        var home = new Household(world.NextHouseholdIdAndAdvance(), at, mother.Id, [mother.Id],
            new Dictionary<ResourceType, long> { [new ResourceType(1)] = 200, [new ResourceType(2)] = 200 }, city: mother.City);
        world.AddHousehold(home);
        mother.JoinHousehold(home.Id);
        return (home, mother, Person(world, Sex.Male, 35, home, at), Person(world, Sex.Male, 1, home, at, mother));
    }

    /// <summary>A caminho, longe de casa, com a pequena nos braços.</summary>
    private static CellCoord Out(WorldState world, Npc carrier, Npc baby)
    {
        var street = new CellCoord(carrier.CurrentLocation.X + 6, carrier.CurrentLocation.Y);
        carrier.MoveTo(street, world.CurrentDate.TotalHours);
        baby.MoveTo(street, world.CurrentDate.TotalHours);
        ChildCare.Lift(world, carrier, baby, world.CurrentDate.TotalHours);
        return street;
    }

    /// <summary>O mundo deles acaba e a família foge junta: a pequena chega nos braços de um dos pais daqui, e nunca anda sozinha até a casa nova.</summary>
    [Fact]
    public void The_baby_of_a_family_that_flees_arrives_in_the_arms_of_its_own()
    {
        var (from, _, ctx) = Village(7);
        var (to, clock) = LivingWorld.Tests.Shared.Cities.MenuWorlds.Load("vila-pequena", 7);
        if (to.Multiverse is null) to.UseMultiverse(new MultiverseRules());
        var there = new TickContext(to, to.Rng, to.Scheduler);
        Assert.NotNull(ChildCare.RulesOf(to));
        to.Households.First(h => h is { IsEmpty: false, Dwelling: not null } && to.FindBuilding(h.Dwelling.Value) is { UnderWork: null, Position: not null }).Evict(there.CurrentTick); // há uma casa vaga
        var (_, mother, _, baby) = Family(from);
        Out(from, mother, baby);
        var family = Crossing.Families(from, ctx).Single(f => f.Contains(baby));
        var capsules = family.Select(n => Crossing.Leave(from, ctx, n, to.Seed)).ToList();
        Assert.True(baby.CarriedBy is null && mother.Arms is null);

        var bodies = Crossing.ArriveTogether(to, there, [capsules]);
        Npc Here(Npc was) => to.FindNpc(bodies[capsules.Single(c => c.FromBody == was.Id).CrossingId])!;
        var arrived = Here(baby);
        Assert.False(to.FindHousehold(arrived.Household!.Value)!.IsHomeless);
        Assert.False(ChildCare.IsHome(to, arrived));
        Assert.Contains(family.Select(Here), n => n.Id != arrived.Id && n.Id.Value == arrived.CarriedBy && n.Arms!.Children.Contains(arrived.Id.Value));

        for (int h = 0; h < 48 && !ChildCare.IsHome(to, arrived); h++)
        {
            var (before, by) = (arrived.CurrentLocation, arrived.CarriedBy);
            clock.Run(to, 1);
            if (arrived.CurrentLocation != before) Assert.True(by is not null || arrived.CarriedBy is not null, $"andou só na hora {h}");
        }
        Assert.True(arrived.IsAlive && ChildCare.IsHome(to, arrived));
    }

    /// <summary>Só a pequena chega: ninguém daqui a leva sem saber, e ela espera ser achada.</summary>
    [Fact]
    public void The_baby_that_comes_with_nobody_able_to_carry_it_waits_to_be_found()
    {
        var (world, _, ctx) = Village(7);
        var (_, _, _, baby) = Family(world);
        baby.MoveTo(new CellCoord(baby.CurrentLocation.X + 6, baby.CurrentLocation.Y), ctx.CurrentTick);
        ChildCare.Regroup(world, [baby], ctx.CurrentTick);
        Assert.Null(baby.CarriedBy);
        Assert.NotNull(StrandedChildren.Of(world, baby.Id));
    }

    /// <summary>Quem a levava atravessa: a da família fica com os seus; a que ele achou na rua fica ali, e outro pode ir buscá-la. A pequena que parte não é mais procurada.</summary>
    [Fact]
    public void Who_crosses_leaves_the_children_in_the_arms_behind()
    {
        var (world, _, ctx) = Village(7);
        var (home, mother, father, baby) = Family(world);
        Out(world, mother, baby);
        Crossing.Leave(world, ctx, mother, 99);
        Assert.True(baby.CarriedBy is null || baby.CarriedBy == father.Id.Value);
        Assert.True(ChildCare.IsHome(world, baby));
        Assert.Equal(home.Id, baby.Household);

        var stranger = Person(world, Sex.Male, 30, world.Households.First(h => !h.IsEmpty && h.Id != home.Id), home.Location);
        var street = new CellCoord(home.Location.X + 6, home.Location.Y);
        baby.MoveTo(street, ctx.CurrentTick);
        stranger.MoveTo(street, ctx.CurrentTick);
        Assert.True(StrandedChildren.Open(world, baby, mother.Id.Value, ctx.CurrentTick));
        StrandedChildren.Take(world, ctx, StrandedChildren.Of(world, baby.Id)!, stranger);
        Crossing.Leave(world, ctx, stranger, 99);
        Assert.Null(baby.CarriedBy);
        Assert.Equal(street, baby.CurrentLocation);
        StrandedChildren.Keep(world, ctx, baby, ctx.CurrentTick);
        Assert.False(StrandedChildren.Of(world, baby.Id)!.Carried);

        Crossing.Leave(world, ctx, baby, 99);
        Assert.Null(StrandedChildren.Of(world, baby.Id));
    }

    /// <summary>O contrato, o noivado e os braços falam de gente de lá pelo número: num universo sem história comum seriam de outra pessoa. De volta, valem os que ficaram.</summary>
    [Fact]
    public void The_contract_the_betrothal_and_the_father_who_raises_do_not_point_at_strangers_elsewhere()
    {
        var (from, clock, ctx) = Village(7);
        var (to, _, there) = Village(11);
        var (home, mother, father, _) = Family(from);
        var youth = Person(from, Sex.Male, 17, home, home.Location);
        long now = ctx.CurrentTick;
        youth.SetService(new ServiceState(1, now, now + 5000, now));
        youth.SetEngagement(new EngagementState(mother.Id.Value, 40, 20, EngagementStage.Asked, now, now));
        youth.SetSocialFather(new SocialFather(father.Id.Value, now, ByMarriage: false));

        var abroad = Crossing.Arrive(to, there, Crossing.Leave(from, ctx, youth, to.Seed));
        Assert.True(abroad.Service is null && abroad.Engagement is null && abroad.SocialFather is null && abroad.Arms is null && abroad.CarriedBy is null);

        clock.Run(from, 240);
        var back = Crossing.Arrive(from, ctx, Crossing.Leave(to, there, abroad, from.Seed));
        Assert.Equal(youth.Id, back.Id);
        Assert.Equal((1, now + 240), (back.Service!.Origin, back.Service.PaidUntilTick)); // os dias fora não rendem soldada
        Assert.Equal(mother.Id.Value, back.Engagement!.With);
        Assert.Equal(father.Id.Value, back.SocialFather!.Father);
    }

    /// <summary>A mãe em cativeiro atravessa: a criança acolhida fica com quem a acolheu, e não numa casa vazia à espera dela.</summary>
    [Fact]
    public void The_captive_who_crosses_does_not_pull_the_child_from_who_took_it_in()
    {
        var (world, _, ctx) = Village(7);
        var (home, mother, father, baby) = Family(world);
        var host = world.AliveNpcIndex.Alive.First(n => n.AgeYears(world.CurrentDate) >= 25 && n.Household is { } h && h != home.Id);
        world.Crime!.AddCaptivity(new Captivity { Victim = mother.Id.Value, Offender = father.Id.Value, Motive = "resgate", HoldX = home.Location.X, HoldY = home.Location.Y });
        Assert.True(IncursionSystem.AloneWithChild(world, father)); // e, com ela em cativeiro, ele é o único que pode ficar com a criança
        OrphanCareSystem.Move(world, ctx, baby, host, "comunidade", detach: true);
        Assert.NotNull(world.Crime.WardOf(baby.Id.Value));

        Crossing.Leave(world, ctx, mother, 99);

        Assert.Equal(host.Household, baby.Household);
        Assert.Null(world.Stranded);
    }

    /// <summary>A fenda não leva quem tem uma criança nos braços, nem o único adulto que está de fato em casa.</summary>
    [Fact]
    public void The_rift_does_not_take_who_carries_a_child()
    {
        var (world, _, _) = Village(7);
        var (_, mother, _, baby) = Family(world);
        Assert.False(IncursionSystem.AloneWithChild(world, mother));
        Assert.True(IncursionSystem.Drifts(world, mother));
        Out(world, mother, baby);
        Assert.False(IncursionSystem.Drifts(world, mother));
    }
}
