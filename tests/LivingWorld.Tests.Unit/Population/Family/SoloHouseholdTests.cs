using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>#908: quem não tem domicílio nenhum passa a ter o seu, de um só e sem teto, na primeira necessidade urgente; vale para qualquer pessoa, conduzida ou não, e o domicílio
/// some quando ela casa.</summary>
public class SoloHouseholdTests(ITestOutputHelper output)
{
    private static (WorldState World, WorldClock Clock) Village(ulong seed)
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed);
        clock.Run(world, 34);
        return (world, clock);
    }

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static List<Npc> Singles(WorldState world) => [.. world.Npcs.Where(n => n.IsAlive && n.Spouse is null && n.Household is { } h && world.FindHousehold(h)!.Members.Count > 1
        && n.AgeYears(world.CurrentDate) is >= 18 and <= 45).OrderBy(n => n.Id.Value)];

    /// <summary>Tira a pessoa de casa sem lhe dar outra: o estado em que o motor a deixava.</summary>
    private static Npc WithoutHousehold(WorldState world, Npc npc)
    {
        world.FindHousehold(npc.Household!.Value)!.RemoveMember(npc.Id);
        npc.LeaveHousehold(world.CurrentDate);
        return npc;
    }

    /// <summary>Alguém de outro lugar, posto no mundo já adulto, sem casa nem parente (como a cápsula de #697 e a travessia de #704 fazem).</summary>
    private static Npc FromOutside(WorldState world, Npc like)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "Vindo de fora", Sex.Male, world.CurrentDate.AddYears(-25), like.Culture, like.CurrentLocation, motherId: null, fatherId: null,
            household: null, health: 100, personality: like.Personality, profession: ProfessionType.None, currentLocation: like.CurrentLocation, city: like.City);
        npc.ConfigureNeedDecay(world.NeedsRules, world.CurrentDate.TotalHours);
        world.AddNpc(npc);
        npc.MarkArrived(world.CurrentDate.TotalHours);
        LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ScheduleWake(world, Ctx(world), npc.Id.Value, world.CurrentDate.TotalHours + 1);
        return npc;
    }

    /// <summary>Um morador comum sem domicílio, alguém de fora e a cópia de alguém, sem jogador nenhum: bebem, comem e passam dos dez dias.</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("morador")]
    [InlineData("de fora")]
    [InlineData("cópia")]
    public void Anyone_without_a_household_lives_through_ten_days(string who)
    {
        var (world, clock) = Village(3);
        var like = Singles(world)[0];
        var npc = who switch
        {
            "morador" => WithoutHousehold(world, like),
            "de fora" => FromOutside(world, like),
            _ => NpcInstantiationMechanic.InstantiateCopy(world, Ctx(world), like, "clone"),
        };
        npc.CreditWallet(new Money(500)); // com dinheiro no bolso: antes morria de sede assim mesmo
        Assert.Null(npc.Household);

        int hours = 0;
        for (; hours < 240 && npc.IsAlive; hours++) clock.Run(world, 1);
        output.WriteLine($"{who}: {(npc.IsAlive ? "vivo" : "morto")} na hora {hours}, sede {npc.ThirstAt(world.CurrentDate.TotalHours)}, fome {npc.HungerAt(world.CurrentDate.TotalHours)}");

        Assert.True(npc.IsAlive, $"{who} morreu na hora {hours}");
        Assert.Contains(npc.Id, world.FindHousehold(npc.Household!.Value)!.Members);
    }

    [Fact]
    public void Ensuring_a_household_gives_one_of_a_single_person_without_a_roof_and_only_once()
    {
        var (world, _) = Village(3);
        var npc = WithoutHousehold(world, Singles(world)[0]);

        SoloHousehold.EnsureFor(world, npc);
        var home = world.FindHousehold(npc.Household!.Value)!;
        SoloHousehold.EnsureFor(world, npc);

        Assert.Equal([npc.Id], home.Members);
        Assert.True(home.IsHomeless);
        Assert.Empty(home.Stock);
        Assert.Equal(npc.City, home.City);
        Assert.Equal(home.Id, npc.Household);
    }

    /// <summary>#583: a última pessoa da casa morre de sede na hora em que ia decidir. A casa se desfaz com ela, e a mesma decisão não funda outra para quem morreu.</summary>
    [Fact]
    public void Who_died_in_the_hour_of_deciding_gets_no_new_household()
    {
        var (world, _) = Village(3);
        var npc = WithoutHousehold(world, Singles(world)[0]);
        SoloHousehold.EnsureFor(world, npc);
        var alone = npc.Household!.Value;
        NpcDeath.Apply(world, Ctx(world), npc, WorldEventKind.Death);
        Assert.Null(world.FindHousehold(alone));
        int homes = world.Households.Count;

        SoloHousehold.EnsureFor(world, npc);

        Assert.Null(npc.Household);
        Assert.Equal(homes, world.Households.Count);
        Assert.DoesNotContain(world.Households, h => h.Members.Contains(npc.Id));
    }

    [Fact]
    public void Marrying_dissolves_the_household_of_one()
    {
        var (world, _) = Village(3);
        var resident = Singles(world)[0];
        var npc = FromOutside(world, resident);
        SoloHousehold.EnsureFor(world, npc);
        var alone = npc.Household!.Value;

        MarriageSystem.Marry(world, Ctx(world), npc, resident);

        Assert.True(world.FindHousehold(alone) is null or { IsEmpty: true });
        Assert.NotEqual(alone, npc.Household);
        Assert.Equal(resident.Household, npc.Household);
    }

    [Fact]
    public void Only_a_household_of_a_single_conducted_person_is_left_for_the_player_to_decide()
    {
        var (world, _) = Village(3);
        var npc = Singles(world)[0];
        var family = world.FindHousehold(npc.Household!.Value)!;
        Assert.True(npc.Incarnate("alan").IsSuccess);
        Assert.False(SoloHousehold.IsConductedAlone(world, family)); // com família, a casa segue as regras do motor

        SoloHousehold.EnsureFor(world, WithoutHousehold(world, npc));
        var alone = world.FindHousehold(npc.Household!.Value)!;
        Assert.True(SoloHousehold.IsConductedAlone(world, alone));

        npc.ReleaseController();
        Assert.False(SoloHousehold.IsConductedAlone(world, alone));
    }
}
