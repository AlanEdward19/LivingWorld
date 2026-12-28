using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>Quem parte (#148) não leva a oficina nem o cargo consigo, e a festa (#149) não acontece sem quem é celebrado.</summary>
public class WhoLeavesTests
{
    private sealed class Log : IWorldEventSink
    {
        public readonly List<WorldEvent> All = [];
        public void Record(WorldEvent evt) => All.Add(evt);
    }

    private static (WorldState World, WorldClock Clock, TickContext Ctx, Log Log) Load(string period = "vila-pequena", int days = 8)
    {
        var (world, loaded) = MenuWorlds.Load(period, 5);
        var log = new Log();
        var clock = new WorldClock(loaded.Systems, sink: log);
        clock.Run(world, days * 24 + 12);
        return (world, clock, new TickContext(world, world.Rng, world.Scheduler, log), log);
    }

    private static IEnumerable<Npc> Adults(WorldState world) =>
        world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) >= 18 && n.Household is not null).OrderBy(n => n.Id.Value);

    // ---------------------------------------------------------------- a oficina

    /// <summary>O dono com um oficial na oficina: para fora do mundo ela é de quem herda; para outra cidade, de quem herda e vive nela, senão do oficial. Nunca segue de quem partiu, e nenhuma moeda some.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void The_shop_of_who_leaves_goes_to_an_heir_or_to_the_journeyman(bool outOfTheWorld, bool hasHeir)
    {
        var (world, _, ctx, _) = Load("cidade-media");
        var shop = world.Workplaces.First(w => w is { Closed: false, Employees.Count: >= 2 });
        var owner = Adults(world).First(n => n.City == shop.City && n.Service is null && !shop.Employees.Contains(n.Id) && hasHeir == EstateSystem.HeirsOf(world, n).Any(h => h.City == shop.City));
        shop.AssignOwner(owner.Id);
        shop.CreditTreasury(new Money(50));
        long coins = Coins();
        var home = HomeOf(world, owner).Members.ToList();

        if (outOfTheWorld) EmigrationSystem.LeaveWorld(world, ctx, owner);
        else EmigrationSystem.MoveTo(world, ctx, owner, new CityId(new Guid(9, 9, 9, new byte[8])));

        Assert.NotNull(shop.Owner);
        Assert.NotEqual(owner.Id, shop.Owner);
        var next = world.FindNpc(shop.Owner!.Value)!;
        Assert.True(next.IsAlive && next.City == shop.City);
        if (hasHeir) Assert.Contains(next, EstateSystem.HeirsOf(world, owner));
        else Assert.True(shop.Employees.Contains(next.Id) || home.Contains(next.Id), $"{next.Id}"); // o oficial, ou quem ficou na casa e guardou o dinheiro
        Assert.Equal(coins, Coins());

        long Coins() => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount);
    }

    /// <summary>Sem herdeiro nem oficial a oficina fica da cidade, que socorre as que não têm dono.</summary>
    [Fact]
    public void With_nobody_to_take_it_the_shop_becomes_the_towns()
    {
        var (world, _, ctx, _) = Load("cidade-media");
        var owner = Adults(world).First(n => n.Service is null && EstateSystem.HeirsOf(world, n).Count == 0);
        var shop = world.Workplaces.First(w => w.City == owner.City);
        foreach (var id in shop.Employees.ToList()) { shop.Fire(id); world.FindNpc(id)!.Fire(); }
        shop.AssignOwner(owner.Id);
        EmigrationSystem.MoveTo(world, ctx, owner, new CityId(new Guid(9, 9, 9, new byte[8])));
        Assert.Null(shop.Owner);
    }

    // ---------------------------------------------------------------- a festa

    private static Household HomeOf(WorldState world, Npc npc) => world.FindHousehold(npc.Household!.Value)!;

    private static List<Npc> Called(WorldState world, CustomKind kind) => [.. world.AliveNpcIndex.Alive.Where(n => n.Invitation?.Kind == kind || n.Invitation?.Next?.Kind == kind)];

    /// <summary>O bebê que morre antes do batizado: ninguém fica chamado para ele, e quem ia a ele está livre para o velório.</summary>
    [Fact]
    public void The_christening_of_a_baby_who_died_is_called_off_and_its_guests_go_to_the_wake()
    {
        var (world, _, ctx, _) = Load();
        var baby = world.AliveNpcIndex.Alive.OrderBy(n => n.AgeYears(world.CurrentDate)).First(n => n.Household is { } h && world.FindHousehold(h)!.Members.Count >= 3);
        var mother = HomeOf(world, baby).Members.Select(id => world.FindNpc(id)!).First(n => n.AgeYears(world.CurrentDate) >= 18);
        Customs.Call(world, ctx, CustomKind.Christening, mother, null, HomeOf(world, baby), 1, newborn: baby);
        var guests = Called(world, CustomKind.Christening);
        Assert.True(guests.Count >= 2);
        Assert.All(guests, n => Assert.Equal(baby.Id.Value, n.Invitation!.Of));

        NpcDeath.Apply(world, ctx, baby, WorldEventKind.Accident);
        Assert.Empty(Called(world, CustomKind.Christening));
        Assert.Contains(guests, n => n.Invitation?.Kind == CustomKind.Funeral);
    }

    /// <summary>Morre ou parte um dos noivos: a festa cai. Morre quem só era convidado: ela segue, e o velório do dia seguinte não apaga o convite dela.</summary>
    [Theory]
    [InlineData("noivo morre")]
    [InlineData("noiva parte")]
    [InlineData("noivo muda de cidade")]
    [InlineData("convidado morre")]
    public void A_wedding_party_needs_the_couple(string what)
    {
        var (world, _, ctx, _) = Load();
        var groom = Adults(world).First(n => n.Spouse is { } s && world.FindNpc(s) is { IsAlive: true } && n.Household is not null);
        var bride = world.FindNpc(groom.Spouse!.Value)!;
        Customs.Call(world, ctx, CustomKind.Wedding, groom, bride, HomeOf(world, groom), 1);
        var guests = Called(world, CustomKind.Wedding);
        Assert.True(guests.Count > 3);
        var other = guests.First(n => n != groom && n != bride && n.Household != groom.Household);

        if (what == "noivo morre") NpcDeath.Apply(world, ctx, groom, WorldEventKind.Accident);
        else if (what == "noiva parte") EmigrationSystem.LeaveWorld(world, ctx, bride);
        else if (what == "noivo muda de cidade") EmigrationSystem.MoveTo(world, ctx, groom, new CityId(new Guid(9, 9, 9, new byte[8])));
        else NpcDeath.Apply(world, ctx, other, WorldEventKind.Accident);

        if (what == "convidado morre") // o velório é amanhã e a festa depois: quem é chamado aos dois vai aos dois
        {
            Assert.Contains(guests, n => n.Invitation is { Kind: CustomKind.Funeral, Next.Kind: CustomKind.Wedding });
            Assert.All(guests.Where(n => n.IsAlive), n => Assert.True(n.Invitation!.Kind == CustomKind.Wedding || n.Invitation.Next?.Kind == CustomKind.Wedding));
        }
        else Assert.Empty(Called(world, CustomKind.Wedding));
    }

    /// <summary>Quem perdeu alguém da casa e tinha uma festa na mesma hora vai ao velório; o vizinho que só era chamado fica com a festa.</summary>
    [Fact]
    public void The_wake_of_ones_own_comes_before_the_party_of_another()
    {
        var (world, _, ctx, _) = Load();
        var dead = Adults(world).First(n => HomeOf(world, n).Members.Count(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) >= 16) >= 3);
        var kin = HomeOf(world, dead).Members.Select(id => world.FindNpc(id)!).First(n => n != dead && n.AgeYears(world.CurrentDate) >= 16);
        long day = world.CurrentDate.TotalHours / 24;
        var party = new Invitation(CustomKind.Wedding, 3, 3, (day + 1) * 24 + 14, (day + 1) * 24 + 19, 1, -1, -2);
        foreach (var n in world.AliveNpcIndex.Alive) if (n != dead) n.Invite(party);

        NpcDeath.Apply(world, ctx, dead, WorldEventKind.Accident);
        Assert.Equal(CustomKind.Funeral, kin.Invitation!.Kind);
        Assert.Contains(world.AliveNpcIndex.Alive, n => n.Invitation == party);
    }

    /// <summary>O convite some no dia seguinte ao costume, também de quem não foi e do corpo conduzido, e não segue no arquivo salvo.</summary>
    [Fact]
    public void A_past_invitation_is_not_kept_nor_saved()
    {
        var (world, clock, _, _) = Load();
        long now = world.CurrentDate.TotalHours;
        var people = Adults(world).Take(6).ToList();
        foreach (var n in people) n.Invite(new Invitation(CustomKind.Wedding, n.CurrentLocation.X, n.CurrentLocation.Y, now + 1, now + 4, 1));
        people[0].MarkPlayerCharacter("jogador");
        Assert.True(people[0].Incarnate("jogador").IsSuccess);
        people[0].SetControlledAction(ActionType.Idle);
        clock.Run(world, 48);
        // pode haver outro convite, novo (um velório nestes dois dias); o que passou, não
        Assert.All(people.Where(n => n.IsAlive), n => Assert.True(n.Invitation is null || n.Invitation.FromTick > now + 4, $"{n.Invitation}"));
        Assert.DoesNotContain($"\"FromTick\":{now + 1},\"ToTick\":{now + 4}", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
    }

    /// <summary>A proposta que o personagem conduzido ainda não respondeu sai da mesa quando não há mais quem celebrar.</summary>
    [Fact]
    public void The_offer_to_a_driven_guest_is_withdrawn()
    {
        var (world, _, ctx, _) = Load();
        var groom = Adults(world).First(n => n.Spouse is { } s && world.FindNpc(s) is { IsAlive: true } && n.Household is not null);
        var driven = Adults(world).First(n => n != groom && n.Id != groom.Spouse && n.City == groom.City);
        world.GetOrCreateRelationship(new RelationshipKey(driven.Id, groom.Id), 0).CopyAxesFrom(Relationship.FromAxes(50, 95, 50, 0, 0));
        driven.MarkPlayerCharacter("jogador");
        Assert.True(driven.Incarnate("jogador").IsSuccess);
        Customs.Call(world, ctx, CustomKind.Wedding, groom, world.FindNpc(groom.Spouse!.Value), HomeOf(world, groom), 1);
        Assert.Contains(LifeOffers.For(world, driven), o => o.Kind == "custom");
        NpcDeath.Apply(world, ctx, groom, WorldEventKind.Accident);
        Assert.DoesNotContain(LifeOffers.For(world, driven), o => o.Kind == "custom" && !o.Text.Contains("velório", StringComparison.Ordinal));
        driven.ReleaseController();
        Assert.NotEqual(CustomKind.Wedding, driven.Invitation?.Kind);
    }
}
