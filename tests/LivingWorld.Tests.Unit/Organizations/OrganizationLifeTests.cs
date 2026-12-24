using System.Text.Json.Nodes;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Organizations;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Organizations.OrganizationWorlds;

namespace LivingWorld.Tests.Unit.Organizations;

/// <summary>#116: o ciclo de vida de uma organização em mundos pequenos.</summary>
public class OrganizationLifeTests
{
    [Fact]
    public void Without_the_block_nothing_about_organizations_reaches_the_snapshot_and_a_disabled_block_is_the_same_world()
    {
        var absent = ScenarioRunner.Create(5, initialPopulation: 30);
        var disabled = ScenarioRunner.Create(5, initialPopulation: 30, organizationRules: new OrganizationRules { Enabled = false });
        absent.Clock.Run(absent.World, 720);
        disabled.Clock.Run(disabled.World, 720);
        string json = WorldSnapshot.Serialize(absent.World);
        Assert.Equal((false, false), (json.Contains("\"Organizations\""), json.Contains("\"OrganizationRules\"")));
        Assert.Equal(WorldSnapshot.CanonicalHash(absent.World), WorldSnapshot.CanonicalHash(disabled.World));
    }

    // --- Fundação e admissão ---

    [Fact]
    public void Practitioners_who_trust_each_other_found_a_guild_and_strangers_do_not()
    {
        (int Count, List<WorldEvent> Founded) After(double trust, int people)
        {
            var (world, city) = Empty();
            AllTrust(world, [.. Enumerable.Range(0, people).Select(_ => AddPerson(world, city))], trust);
            var sink = new Sink();
            Month(world, sink);
            return (world.Organizations!.All.Count, [.. sink.Of(WorldEventKind.OrganizationFounded)]);
        }
        var type = MedievalOrganizations.Types[0];
        var (count, founded) = After(80, type.FoundingMembers);
        Assert.Equal(1, count);
        Assert.EndsWith($"|{type.FoundingMembers}", Assert.Single(founded).Payload);
        Assert.Equal(0, After(type.FoundingTrust - 1, type.FoundingMembers).Count);
        Assert.Equal(0, After(80, type.FoundingMembers - 1).Count);
    }

    [Fact]
    public void Each_trade_of_a_city_has_its_own_guild_and_only_one()
    {
        var (world, city) = Empty();
        AllTrust(world, [.. Enumerable.Range(0, 5).Select(_ => AddPerson(world, city, profession: 1))]);
        AllTrust(world, [.. Enumerable.Range(0, 5).Select(_ => AddPerson(world, city, profession: Smith))]);
        for (int i = 0; i < 3; i++) Month(world);
        Assert.Equal([1, Smith], world.Organizations!.All.Select(o => o.Profession!.Value));
        Assert.All(world.Organizations.All, o => Assert.All(o.Members, m => Assert.Equal(o.Profession, world.FindNpc(new NpcId(m.Npc))!.Profession.Id)));
    }

    [Fact]
    public void Refusing_whoever_cannot_be_a_member_leaves_the_hash_untouched()
    {
        var (world, city, people, guild) = WithGuild();
        var elsewhere = AddCity(world, 8, 8);
        var refused = new[] { AddPerson(world, city, age: 8), AddPerson(world, city, profession: 1), AddPerson(world, elsewhere), people[0] };
        string before = WorldSnapshot.CanonicalHash(world);

        Assert.All(refused, npc => Assert.False(OrganizationMechanic.Admit(world, Ctx(world), guild.Id, npc).IsSuccess));
        Assert.False(OrganizationMechanic.Admit(world, Ctx(world), 999, people[0]).IsSuccess);
        Assert.False(OrganizationMechanic.Found(world, Ctx(world), "nao-declarado", city.Id, people).IsSuccess);
        Assert.False(OrganizationMechanic.Found(world, Ctx(world), Guild, city.Id, [people[0]]).IsSuccess);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));

        Assert.True(OrganizationMechanic.Admit(world, Ctx(world), guild.Id, AddPerson(world, city)).IsSuccess);
        Assert.NotEqual(before, WorldSnapshot.CanonicalHash(world));
    }

    [Fact]
    public void Whoever_the_members_trust_gets_in_and_whoever_they_distrust_or_do_not_know_stays_out()
    {
        var (world, city, people, guild) = WithGuild(rules: Rules(t => t with { JoinPerMonth = 1 }));
        var (trusted, distrusted, unknown) = (AddPerson(world, city), AddPerson(world, city), AddPerson(world, city));
        Trusts(world, people[0], trusted, 60);
        Trusts(world, people[0], distrusted, 5);
        Month(world);
        Assert.Equal((true, false, false), (guild.Has(trusted.Id.Value), guild.Has(distrusted.Id.Value), guild.Has(unknown.Id.Value)));
    }

    [Fact]
    public void A_good_name_brings_more_people_in()
    {
        int Joined(double standing)
        {
            var (world, city, people, guild) = WithGuild();
            var fans = Enumerable.Range(0, 200).Select(_ => AddPerson(world, city)).ToList();
            foreach (var fan in fans) { Trusts(world, people[0], fan, 60); Trusts(world, fan, people[0], standing); }
            Trusts(world, fans[0], fans[1], 50); // os outros da cidade, a régua
            Month(world);
            return guild.Members.Count;
        }
        Assert.True(Joined(90) > Joined(10));
    }

    // --- Saída, sucessão e fim ---

    [Fact]
    public void When_the_leader_dies_another_takes_over_and_the_cause_is_the_death()
    {
        var (world, _, people, guild) = WithGuild();
        var leader = world.FindNpc(new NpcId(guild.CurrentLeader!.Value))!;
        var sink = new Sink();
        NpcDeath.Apply(world, Ctx(world, sink), leader, WorldEventKind.Death);

        Assert.True(guild.IsActive);
        Assert.False(guild.Has(leader.Id.Value));
        Assert.Empty(world.Organizations!.Of(leader.Id.Value));
        var next = guild.CurrentLeader!.Value;
        Assert.Contains(people, p => p.Id.Value == next && p.IsAlive);
        Assert.Equal(2, guild.Leaders.Count);
        Assert.NotNull(guild.Leaders[0].UntilTick);
        Assert.Equal(OrganizationMember.Leader, guild.Members.Single(m => m.Npc == next).Role);

        var change = Assert.Single(sink.Of(WorldEventKind.OrganizationLeaderChanged));
        Assert.Equal(Assert.Single(sink.Of(WorldEventKind.Death)).EventId, change.CauseEventId);
    }

    [Fact]
    public void The_type_says_who_succeeds_the_longest_in_the_ablest_or_the_most_trusted()
    {
        long Next(string rule)
        {
            var (world, city, people, guild) = WithGuild(4, Rules(t => t with { Succession = rule, FoundingMembers = 4 }));
            guild.Lead(people[0].Id.Value, 0);
            var skill = ScenarioRunner.DefaultSkillsRules.SkillByProfession[Smith];
            people[2].GainSkill(skill, 40, 100);
            foreach (var other in people) if (other != people[3]) Trusts(world, other, people[3], 90);
            NpcDeath.Apply(world, Ctx(world), people[0], WorldEventKind.Death);
            return guild.CurrentLeader!.Value - people[0].Id.Value;
        }
        Assert.Equal((1, 2, 3), (Next(SuccessionRules.Oldest), Next(SuccessionRules.Skilled), Next(SuccessionRules.Trusted)));
    }

    [Fact]
    public void Who_moves_away_or_changes_trade_leaves_at_the_turn_of_the_month_with_an_event_that_causes_the_succession()
    {
        var (world, _, people, guild) = WithGuild();
        var leader = world.FindNpc(new NpcId(guild.CurrentLeader!.Value))!;
        leader.JoinCity(AddCity(world, 8, 8).Id);
        var other = people.First(p => p.Id != leader.Id);
        other.SwitchProfession(new ProfessionType(1));
        var sink = new Sink();
        Month(world, sink);

        Assert.Equal(3, guild.Members.Count);
        var left = sink.Of(WorldEventKind.OrganizationLeft).ToList();
        Assert.Equal(2, left.Count);
        Assert.Equal(left.Single(e => e.Payload.Contains($"|{leader.Id.Value}|")).EventId,
            Assert.Single(sink.Of(WorldEventKind.OrganizationLeaderChanged)).CauseEventId);
    }

    [Fact]
    public void Below_the_minimum_it_ends_as_a_tombstone_and_the_cash_goes_to_whoever_is_left()
    {
        var (world, _, people, guild) = WithGuild(4);
        guild.Credit(new Money(101));
        long coin = Coin(world);
        var sink = new Sink();
        NpcDeath.Apply(world, Ctx(world, sink), people[0], WorldEventKind.Death);
        Assert.True(guild.IsActive);
        NpcDeath.Apply(world, Ctx(world, sink), people[1], WorldEventKind.Death);

        Assert.False(guild.IsActive);
        Assert.Equal((0, 0L, (long?)null), (guild.Members.Count, guild.Treasury.Amount, guild.CurrentLeader));
        Assert.Equal((51, 50), (people[2].Wallet.Amount, people[3].Wallet.Amount));
        Assert.Equal(coin, Coin(world));
        Assert.Same(guild, world.Organizations!.Find(guild.Id));
        Assert.NotNull(Assert.Single(sink.Of(WorldEventKind.OrganizationDissolved)).CauseEventId);
        Month(world);
        Assert.Empty(world.Organizations.Of(people[2].Id.Value));
    }

    [Fact]
    public void The_last_member_to_go_leaves_the_cash_to_the_city()
    {
        var (world, city, people, guild) = WithGuild(1, Rules(t => t with { FoundingMembers = 1, MinMembers = 1 }));
        guild.Credit(new Money(70));
        NpcDeath.Apply(world, Ctx(world), people[0], WorldEventKind.Death);
        Assert.Equal((false, 70L), (guild.IsActive, city.Treasury.Amount));
    }

    [Fact]
    public void When_the_seat_merges_into_another_city_the_guild_goes_with_its_people()
    {
        var (world, city, _, guild) = WithGuild();
        var mother = AddCity(world, 6, 6);
        world.MergeCityInto(city, mother);
        Month(world);
        Assert.Equal((true, mother.Id, 5), (guild.IsActive, guild.City, guild.Members.Count));
    }

    [Fact]
    public void One_person_can_be_in_several_organizations_and_death_takes_them_out_of_all()
    {
        var rules = new OrganizationRules { Types = [.. MedievalOrganizations.Types, new OrganizationType { Id = "irmandade", FoundingMembers = 3 }] };
        var (world, city, people, guild) = WithGuild(rules: rules);
        var other = OrganizationMechanic.Found(world, Ctx(world), "irmandade", city.Id, people).Value!;
        Assert.Equal([guild, other], world.Organizations!.Of(people[2].Id.Value));
        NpcDeath.Apply(world, Ctx(world), people[2], WorldEventKind.Death);
        Assert.False(guild.Has(people[2].Id.Value) || other.Has(people[2].Id.Value));
    }

    // --- Caixa e nome ---

    [Fact]
    public void Dues_come_out_of_what_is_left_over_and_never_out_of_the_reserve()
    {
        var (world, _, people, guild) = WithGuild(wallet: 10_000);
        var poor = people[0];
        poor.TryDebitWallet(new Money(9_999));
        long coin = Coin(world);
        Month(world);
        Assert.Equal(1, poor.Wallet.Amount);
        Assert.True(guild.Treasury.Amount > 0);
        Assert.Equal(coin, Coin(world));
        Assert.False(guild.TryDebit(new Money(guild.Treasury.Amount + 1)));
    }

    [Fact]
    public void Dues_stop_when_the_cash_covers_the_target_and_everyone_paid_the_same_share()
    {
        var (world, _, people, guild) = WithGuild(wallet: 1_000_000);
        long target = 2 * guild.Members.Count * MedievalOrganizations.Types[0].TreasuryTargetDays;
        Month(world);
        Assert.InRange(guild.Treasury.Amount, target - guild.Members.Count, target);
        Assert.Single(people.Select(p => p.Wallet.Amount).Distinct());
        for (int i = 0; i < 6; i++) Month(world);
        Assert.InRange(guild.Treasury.Amount, target - guild.Members.Count, target);
    }

    /// <summary>Numa cidade em que todo mundo mal se conhece (confiança 10), 25 num membro é bom nome, não meio nome.</summary>
    [Fact]
    public void The_reputation_is_how_much_more_outsiders_of_the_city_trust_members_than_they_trust_the_others()
    {
        var (world, city, people, guild) = WithGuild();
        AllTrust(world, people, 100); // os membros não votam
        var town = Enumerable.Range(0, 3).Select(_ => AddPerson(world, city, profession: 1)).ToList();
        Month(world);
        Assert.Equal(Organization.NeutralReputation, guild.Reputation); // ninguém de fora os conhece
        AllTrust(world, town, 10);
        Trusts(world, people[0], town[0], 90);
        Trusts(world, town[0], people[0], 10);
        Trusts(world, AddPerson(world, AddCity(world, 8, 8), profession: 1), people[1], 100); // de outra cidade
        Month(world);
        Assert.Equal(Organization.NeutralReputation, guild.Reputation); // vistos como qualquer um
        Trusts(world, town[1], people[1], 25);
        Trusts(world, town[2], people[2], 25);
        Month(world);
        Assert.Equal(60, guild.Reputation);
        foreach (var npc in town) foreach (var member in people.Take(3)) Trusts(world, npc, member, 0);
        Month(world);
        Assert.Equal(40, guild.Reputation);
    }

    // --- Fusão de cidades, jogador e agregado ---

    [Fact]
    public void When_both_cities_have_the_same_guild_the_two_become_one_with_everyone_and_all_the_cash()
    {
        var (world, city, people, guild) = WithGuild();
        var mother = AddCity(world, 6, 6);
        var hosts = Enumerable.Range(0, 5).Select(i => AddPerson(world, mother, 30 + i)).ToList();
        var other = OrganizationMechanic.Found(world, Ctx(world), Guild, mother.Id, hosts).Value!;
        guild.Credit(new Money(300));
        other.Credit(new Money(40));
        long? leader = other.CurrentLeader;
        world.MergeCityInto(city, mother);
        var sink = new Sink();
        Month(world, sink);
        Assert.Equal((false, 0, 0L), (guild.IsActive, guild.Members.Count, guild.Treasury.Amount));
        Assert.Equal((true, 340L, leader), (other.IsActive, other.Treasury.Amount, other.CurrentLeader));
        Assert.Equal(people.Concat(hosts).Select(n => n.Id.Value).Order(), other.Members.Select(m => m.Npc).Order());
        Assert.Single(other.Members, m => m.Role == OrganizationMember.Leader);
        Assert.All(people, n => Assert.Equal([other], world.Organizations!.Of(n.Id.Value)));
        long ended = Assert.Single(sink.Of(WorldEventKind.OrganizationDissolved)).EventId;
        Assert.Equal(5, sink.Of(WorldEventKind.OrganizationJoined).Count(e => e.CauseEventId == ended));
    }

    [Fact]
    public void The_character_of_a_player_neither_joins_founds_pays_nor_leads_without_choosing()
    {
        var always = Rules(t => t with { JoinPerMonth = 1 });
        var (world, city, people, guild) = WithGuild(rules: always, wallet: 10_000);
        var player = AddPerson(world, city, wallet: 10_000);
        var twin = AddPerson(world, city, wallet: 10_000);
        AllTrust(world, [.. people, player, twin]);
        Assert.True(player.Incarnate("p1").IsSuccess);
        Assert.True(people[0].Incarnate("p2").IsSuccess); // já era membro quando foi conduzido
        for (int i = 0; i < 6; i++) Month(world);
        Assert.Equal((false, true), (guild.Has(player.Id.Value), guild.Has(twin.Id.Value)));
        Assert.Equal((10_000L, 10_000L), (player.Wallet.Amount, people[0].Wallet.Amount));
        Assert.True(twin.Wallet.Amount < 10_000);
        // quem escolhe entrar entra pela mesma porta de todos
        Assert.True(OrganizationMechanic.Admit(world, Ctx(world), guild.Id, player).IsSuccess);

        var (lonely, town) = Empty(rules: always);
        var circle = Enumerable.Range(0, MedievalOrganizations.Types[0].FoundingMembers).Select(_ => AddPerson(lonely, town)).ToList();
        AllTrust(lonely, circle);
        circle[0].Incarnate("p1");
        Month(lonely);
        Assert.Empty(lonely.Organizations!.All); // faltou um que quisesse
        circle[0].Disappear(0);
        Month(lonely);
        Assert.Single(lonely.Organizations.All);

        circle[1].Incarnate("p1");
        var led = lonely.Organizations.All[0];
        while (led.CurrentLeader is { } now && led.Members.Count > 3 && now != circle[1].Id.Value)
            NpcDeath.Apply(lonely, Ctx(lonely), lonely.FindNpc(new NpcId(now))!, WorldEventKind.Death);
        Assert.NotEqual(circle[1].Id.Value, led.CurrentLeader);
    }

    [Fact]
    public void Who_leads_does_not_go_back_to_the_aggregate_population_and_a_plain_member_may()
    {
        var (world, _, people, guild) = WithGuild();
        var leader = people.Single(n => n.Id.Value == guild.CurrentLeader);
        var member = people.First(n => n != leader);
        Assert.Equal((true, false), (MaterializationSystem.HasFormalRole(world, leader.Id), MaterializationSystem.HasFormalRole(world, member.Id)));
    }

    // --- Snapshot e cenário ---

    [Fact]
    public void Organizations_survive_the_snapshot_and_go_on_the_same()
    {
        var (world, _, people, _) = WithGuild(wallet: 5_000);
        NpcDeath.Apply(world, Ctx(world), people[0], WorldEventKind.Death);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
        foreach (var w in new[] { world, back })
        {
            Month(w);
            NpcDeath.Apply(w, Ctx(w), w.FindNpc(people[1].Id)!, WorldEventKind.Death);
        }
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
    }

    [Fact]
    public void The_scenario_block_turns_organizations_on_and_refuses_what_it_does_not_know_naming_the_field()
    {
        var scenario = JsonNode.Parse(File.ReadAllText(Path.Combine(OrganizationArchitectureTests.RepoRoot(), "scenarios", "default.json")))!.AsObject();
        Result<(WorldState World, WorldClock Clock)> Load(string? block)
        {
            var copy = scenario.DeepClone().AsObject();
            if (block is not null) copy[OrganizationScenarioBlock.BlockName] = JsonNode.Parse(block);
            return ScenarioLoaderV2.LoadWorld(copy.ToJsonString());
        }
        Assert.Null(Load(null).Value.World.Organizations);
        Assert.Null(Load("""{"Enabled":false}""").Value.World.Organizations);
        Assert.Single(Load("{}").Value.World.OrganizationRules!.Types);
        Assert.Equal("confraria", Assert.Single(Load("""{"Types":[{"Id":"confraria","FoundingMembers":5}]}""").Value.World.OrganizationRules!.Types).Id);
        Assert.Contains("Succession", Load("""{"Types":[{"Id":"x","Succession":"sorteio"}]}""").Error);
        Assert.Contains("DuesShare", Load("""{"Types":[{"Id":"x","DuesShare":2}]}""").Error);
        Assert.Contains("FoundingMembers", Load("""{"Types":[{"Id":"x","FoundingMembers":1}]}""").Error);
        Assert.Contains("Id repetido", Load("""{"Types":[{"Id":"x"},{"Id":"x"}]}""").Error);
        Assert.Contains("Preco", Load("""{"Types":[{"Id":"x","Preco":2}]}""").Error);
    }
}
