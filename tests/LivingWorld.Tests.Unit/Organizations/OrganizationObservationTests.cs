using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Organizations;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using static LivingWorld.Tests.Unit.Organizations.OrganizationWorlds;

namespace LivingWorld.Tests.Unit.Organizations;

/// <summary>#116: o socorro da caixa comum e a leitura das organizações (rota e observatório), que não muda o mundo.</summary>
public class OrganizationObservationTests
{
    [Fact]
    public void The_query_shows_members_the_line_of_leaders_and_the_cash_without_touching_the_world()
    {
        var (world, _, people, guild) = WithGuild();
        long first = guild.CurrentLeader!.Value;
        NpcDeath.Apply(world, Ctx(world), world.FindNpc(new NpcId(first))!, WorldEventKind.Death);
        guild.Credit(new Money(40));
        string before = WorldSnapshot.CanonicalHash(world);

        var view = OrganizationQuery.Of(world, guild.Id).Value!;
        Assert.Equal((40L, people.Count - 1, guild.CurrentLeader), (view.Treasury, view.Members.Count, view.LeaderId));
        Assert.Equal([first, view.LeaderId!.Value], view.Leaders.Select(l => l.NpcId));
        Assert.Equal((true, false), (view.Leaders[0].UntilTick is not null, view.Leaders[1].UntilTick is not null));
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));

        foreach (var npc in people) if (npc.IsAlive) NpcDeath.Apply(world, Ctx(world), npc, WorldEventKind.Death);
        Assert.Empty(OrganizationQuery.All(world).Value!);
        Assert.NotNull(Assert.Single(OrganizationQuery.All(world, ended: true).Value!).EndedAtTick);
        Assert.Equal(OrganizationQuery.Unknown, OrganizationQuery.Of(world, 99).Error);
        world.UseOrganizations(null);
        Assert.Equal(OrganizationQuery.Disabled, OrganizationQuery.All(world).Error);
    }

    [Fact]
    public void The_observatory_gains_organization_keys_only_with_the_block()
    {
        var (world, city, _, guild) = WithGuild();
        guild.Credit(new Money(30));
        var sample = new CivilizationObserver(world, new YearEventTally(world)).Sample(world);
        foreach (var metrics in new[] { sample.World, sample.Cities.Single(c => c.Id == city.Id.ToString()).Metrics })
            Assert.Equal((1d, 5d, 30d, 0d), (metrics["organizations"], metrics["organization_members"], metrics["organization_treasury"],
                metrics["organizations_past_first_leader"]));

        world.UseOrganizations(null);
        var none = new CivilizationObserver(world, new YearEventTally(world)).Sample(world);
        Assert.DoesNotContain(none.World.Keys.Concat(none.Cities.SelectMany(c => c.Metrics.Keys)), k => k.StartsWith("organization"));
    }

    [Fact]
    public void The_common_cash_covers_a_member_in_need_up_to_a_share_per_request_and_gives_nothing_to_strangers()
    {
        var (world, city, people, guild) = WithGuild();
        guild.Credit(new Money(100));
        var stranger = AddPerson(world, city);
        long coin = Coin(world);
        var sink = new Sink();

        Assert.Equal(20, OrganizationMechanic.Relieve(world, Ctx(world, sink), [stranger], stranger, 20, MutualAidSystem.SystemName));
        Assert.Equal(0, OrganizationMechanic.Relieve(world, Ctx(world, sink), [people[0]], people[0], 20, MutualAidSystem.SystemName));
        Assert.Equal(60, OrganizationMechanic.Relieve(world, Ctx(world, sink), [people[1]], people[1], 100, MutualAidSystem.SystemName));
        Assert.Equal((0, 20, 40, 40), (stranger.Wallet.Amount, people[0].Wallet.Amount, people[1].Wallet.Amount, guild.Treasury.Amount));
        Assert.Equal(coin, Coin(world));
        Assert.Equal(["org-1|" + people[0].Id.Value + "|20", "org-1|" + people[1].Id.Value + "|40"],
            sink.Of(WorldEventKind.AidGiven).Select(e => e.Payload));
    }
}
