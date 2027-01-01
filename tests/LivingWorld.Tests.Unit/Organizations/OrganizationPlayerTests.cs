using LivingWorld.Domain.History;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Organizations;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Organizations.OrganizationWorlds;

namespace LivingWorld.Tests.Unit.Organizations;

/// <summary>#813: quem conduz alguém escolhe entrar, sair e pagar a cota da organização.</summary>
public class OrganizationPlayerTests
{
    private const string Player = "jogador";

    private sealed record Scene(WorldState World, Npc Body, List<Npc> Members, Organization Guild, PlayerService Service, Sink Log);

    private static Scene New(long wallet = 100_000)
    {
        var (world, city, people, guild) = WithGuild();
        world.UsePlayers(PlayerRules.Default);
        var body = AddPerson(world, city, wallet: wallet);
        var log = new Sink();
        var service = new PlayerService(log);
        Assert.True(service.Incarnate(world, body.Id, Player, PossessionMode.Full).IsSuccess);
        return new Scene(world, body, people, guild, service, log);
    }

    private static Result<InteractionResult> Do(Scene s, string verb) => s.Service.Interact(s.World, Player, PlayerInteractions.GuildKind, s.Guild.Id, verb);

    [Fact]
    public void The_members_who_know_the_character_decide_and_a_refusal_says_why_and_changes_nothing()
    {
        var s = New();
        string before = WorldSnapshot.CanonicalHash(s.World);
        Assert.Contains("ninguém de lá conhece você", Do(s, "ask").Error);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(s.World));

        Trusts(s.World, s.Members[0], s.Body, 5);
        before = WorldSnapshot.CanonicalHash(s.World);
        Assert.Contains("ainda não confia", Do(s, "ask").Error);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(s.World));

        Trusts(s.World, s.Members[0], s.Body, 80);
        Month(s.World); // conhecido e de confiança, mas ninguém entra por ele
        Assert.False(s.Guild.Has(s.Body.Id.Value));
        var entered = Do(s, "ask");
        Assert.True(entered.IsSuccess, entered.Error);
        Assert.True(s.Guild.Has(s.Body.Id.Value));
        Assert.Single(s.Log.Of(WorldEventKind.OrganizationJoined));
    }

    [Fact]
    public void He_leaves_when_he_wants_even_with_nobody_near()
    {
        var s = New();
        Assert.True(OrganizationMechanic.Admit(s.World, Ctx(s.World), s.Guild.Id, s.Body).IsSuccess);
        foreach (var member in s.Members) member.MoveTo(new(1, 1), s.World.CurrentDate.TotalHours);

        var left = Do(s, "leave");

        Assert.True(left.IsSuccess, left.Error);
        Assert.False(s.Guild.Has(s.Body.Id.Value));
        Assert.Contains(s.Log.Of(WorldEventKind.OrganizationLeft), e => e.Payload.StartsWith($"{s.Guild.Id}|{s.Body.Id.Value}|", StringComparison.Ordinal));
        Assert.False(Do(s, "ask").IsSuccess); // longe de todos, não há a quem pedir
    }

    [Fact]
    public void The_dues_are_paid_only_by_choice_and_the_coin_is_kept()
    {
        var s = New();
        Assert.True(OrganizationMechanic.Admit(s.World, Ctx(s.World), s.Guild.Id, s.Body).IsSuccess);
        long wallet = s.Body.Wallet.Amount, coin = Coin(s.World), chest = s.Guild.Treasury.Amount;
        Month(s.World);
        Assert.Equal(wallet, s.Body.Wallet.Amount);

        var paid = Do(s, "dues");

        Assert.True(paid.IsSuccess, paid.Error);
        Assert.True(paid.Value!.Value > 0);
        Assert.Equal((wallet - paid.Value.Value, chest + paid.Value.Value, coin), (s.Body.Wallet.Amount, s.Guild.Treasury.Amount, Coin(s.World)));
    }

    [Fact]
    public void The_news_tell_members_leader_and_chest_and_do_not_touch_the_world()
    {
        var s = New();
        string before = WorldSnapshot.CanonicalHash(s.World);

        var told = Do(s, "news");

        Assert.True(told.IsSuccess, told.Error);
        Assert.Contains($"{s.Guild.Members.Count} membros, quem lidera é", told.Value!.Note);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(s.World));
    }

    [Fact]
    public void Replaying_the_commands_gives_the_same_world()
    {
        var (world, city, people, guild) = WithGuild();
        world.UsePlayers(PlayerRules.Default);
        var body = AddPerson(world, city, wallet: 100_000);
        Trusts(world, people[0], body, 80);
        string start = WorldSnapshot.Serialize(world);
        var service = new PlayerService(new Sink());
        Assert.True(service.Incarnate(world, body.Id, Player, PossessionMode.Full).IsSuccess);
        foreach (string verb in new[] { "ask", "dues", "news", "leave" })
        {
            var done = service.Interact(world, Player, PlayerInteractions.GuildKind, guild.Id, verb);
            Assert.True(done.IsSuccess, $"{verb}: {done.Error}");
        }

        var again = PlayerReplay.Run(start, service.Log.Records, new WorldClock([]), new Sink(), world.CurrentDate.TotalMilliseconds);

        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
    }
}
