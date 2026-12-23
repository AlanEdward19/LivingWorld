using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Population.Archive;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#690: <c>GET /multiverse/diff</c>, duas linhas lado a lado no mesmo instante.</summary>
public class LineDiffTests
{
    private const long DayMs = MultiverseHost.DayMs;

    [Fact]
    public void Lines_compare_at_the_last_instant_both_lived_and_tell_who_lives_only_in_one()
    {
        using var host = new MultiverseHost();
        host.Live(10);
        var mother = host.Library.CurrentId;
        var child = host.Service.Jump(4 * DayMs, true, null, "admin").Value!.Universe!.Id;

        var twins = host.Service.Diff(mother, child, null, 100).Value!;
        Assert.Equal((4 * DayMs, 4 * DayMs, 4 * DayMs), (twins.SharedUntilMs!.Value, twins.InA.AtMs, twins.InB.AtMs));
        Assert.Equal((0, 0), (twins.InA.OnlyHereCount, twins.InB.OnlyHereCount));
        Assert.Null(twins.InA.FirstDivergence);
        Assert.Equal((twins.InA.Population, twins.InA.Wealth), (twins.InB.Population, twins.InB.Wealth));

        host.Live(1);
        var dead = host.World.Npcs.First(n => n.IsAlive);
        dead.Die(host.World.CurrentDate);
        host.Live(2);
        string hash = WorldSnapshot.CanonicalHash(host.World);
        var diff = host.Service.Diff(mother, child, null, 100).Value!;

        Assert.Equal((7 * DayMs, 7 * DayMs), (diff.InA.AtMs, diff.InB.AtMs));
        var only = Assert.Single(diff.InA.OnlyHere, p => p.NpcId == dead.Id.Value);
        Assert.Equal((dead.Name, "dead"), (only.Name, only.Elsewhere));
        Assert.DoesNotContain(diff.InB.OnlyHere, p => p.NpcId == dead.Id.Value);
        Assert.True(diff.InB.Deaths >= 1);
        Assert.Equal(diff.InA.Population - diff.InA.OnlyHereCount, diff.SameInBoth);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(host.World)); // comparar não mexe em nada
        Assert.Equal(10 * DayMs, host.View(mother).SimulatedToMs);
    }

    [Fact]
    public void A_player_is_told_which_of_them_they_know_and_those_come_first()
    {
        using var host = new MultiverseHost();
        host.Live(6);
        var mother = host.Library.CurrentId;
        var child = host.Service.Jump(2 * DayMs, true, null, "admin").Value!.Universe!.Id;
        var world = host.World;
        var alive = world.Npcs.Where(n => n.IsAlive).ToList();
        var me = alive.First(n => alive.Any(o => IsStranger(n, o)));
        var stranger = alive.First(o => IsStranger(me, o));
        var friend = alive.Last(o => o != me && o != stranger);
        world.GetOrCreateRelationship(new RelationshipKey(me.Id, friend.Id), world.CurrentDate.TotalHours);
        me.MarkPlayerCharacter("viajante");
        Assert.True(host.Gateway.Embody("viajante", me.Id, PossessionMode.Common));
        friend.Rename(friend.Name + " Outro"); // casou depois da separação: na outra linha guarda o nome de solteiro
        friend.Die(world.CurrentDate);
        stranger.Die(world.CurrentDate);
        host.Live(2);

        var lost = host.Service.Diff(mother, child, null, 100, "viajante").Value!.InA.OnlyHere;

        Assert.True(Assert.Single(lost, p => p.NpcId == friend.Id.Value).Known);
        Assert.False(Assert.Single(lost, p => p.NpcId == stranger.Id.Value).Known);
        Assert.Equal(lost.OrderByDescending(p => p.Known).Select(p => p.NpcId), lost.Select(p => p.NpcId));
        Assert.True(host.Service.Diff(mother, child, null, 1, "viajante").Value!.InA.OnlyHere[0].Known); // o corte do limite não tira um conhecido
        Assert.DoesNotContain(host.Service.Diff(mother, child, null, 100).Value!.InA.OnlyHere, p => p.Known); // sem dizer quem joga, ninguém

        bool IsStranger(Npc from, Npc to) => from != to && !world.Relationships.ContainsKey(new RelationshipKey(from.Id, to.Id));
    }

    [Fact]
    public void Traveler_counts_as_someone_of_the_line_where_they_are()
    {
        using var host = new MultiverseHost();
        host.Live(6);
        var mother = host.Library.CurrentId;
        var npc = host.World.Npcs.First(n => n.IsAlive);
        var jump = host.Service.Jump(3 * DayMs, true, null, "admin", new Voyager(npc.Id, ByOrder: true)).Value!;
        var diff = host.Service.Diff(mother, jump.Universe!.Id, null, 100).Value!;
        Assert.Contains(diff.InB.OnlyHere, p => p.NpcId == jump.NpcId && p.Elsewhere == "away"); // chegou adulto: não "nasceu só aqui"
        Assert.DoesNotContain(diff.InB.OnlyHere, p => p.Elsewhere == "neverBorn");
        Assert.Equal(diff.InA.Population + 1, diff.InB.Population);
    }

    [Fact]
    public void Someone_who_traveled_and_came_back_is_the_same_person_in_both_lines()
    {
        using var host = new MultiverseHost();
        host.Live(6);
        var mother = host.Library.CurrentId;
        var npc = host.World.Npcs.First(n => n.IsAlive);
        host.ClockFor(host.World).Run(host.World, 13, 50); // sai no meio da hora: volta com outra data de nascimento
        var born = npc.BirthDate;
        var jump = host.Service.Jump(3 * DayMs, true, null, "admin", new Voyager(npc.Id, ByOrder: true)).Value!;
        host.Live(2);
        var back = host.Service.Enter(mother, new Voyager(new NpcId(jump.NpcId!.Value), ByOrder: true));
        Assert.True(back.Ok, back.Error);
        host.Wait();
        host.Live(1);
        Assert.NotEqual(born, host.World.FindNpc(npc.Id)!.BirthDate); // senão o teste não prova nada

        var diff = host.Service.Diff(mother, jump.Universe!.Id, host.World.CurrentDate.TotalMilliseconds, 100).Value!;

        Assert.DoesNotContain(diff.InA.OnlyHere, p => p.NpcId == npc.Id.Value);
        Assert.DoesNotContain(diff.InB.OnlyHere, p => p.NpcId == npc.Id.Value);
    }

    [Fact]
    public void A_child_born_in_both_lines_is_not_only_here()
    {
        using var host = new MultiverseHost();
        host.Live(4);
        var mother = host.World.Npcs.First(n => n.IsAlive && n.Sex == Sex.Female);
        var here = host.World;
        host.Service.Jump(2 * DayMs, true, null, "admin");
        var there = host.World;
        Born(here, 900, mother, "Criança Esperada", dayOfBirth: 3);
        Born(there, 901, there.FindNpc(mother.Id)!, "Criança Esperada", dayOfBirth: 4); // a mesma gravidez, parto noutro dia e noutro número
        Born(there, 902, there.FindNpc(mother.Id)!, "Outra Criança", dayOfBirth: 4);

        var diff = LineComparison.Between(new LineDigest(here), new LineDigest(there));

        Assert.DoesNotContain(diff.OnlyInA, p => p.Name == "Criança Esperada");
        Assert.DoesNotContain(diff.OnlyInB, p => p.Name == "Criança Esperada");
        Assert.Equal("neverBorn", Assert.Single(diff.OnlyInB, p => p.Name == "Outra Criança").Elsewhere);

        static void Born(WorldState world, long id, Npc mother, string name, int dayOfBirth) => world.AddNpc(new Npc(
            new NpcId(id), name, Sex.Male, WorldDate.FromMilliseconds(world.Calendar, dayOfBirth * DayMs), mother.Culture, mother.CurrentLocation, mother.Id, null, null, 100,
            mother.Personality, mother.Profession, mother.CurrentLocation));
    }

    [Fact]
    public void An_old_instant_does_not_count_who_dies_only_later()
    {
        using var host = new MultiverseHost();
        host.Live(2);
        var someone = host.World.Npcs.First(n => n.IsAlive);
        var died = host.World.CurrentDate.AddHours(-5);
        var summary = ColdTierArchive.NpcSummary.From(someone) with { Id = new NpcId(90_001), BirthDate = died, DeathDate = died };
        var later = host.World.CurrentDate.AddHours(500);
        host.World.ColdArchive.RestoreNpcSummaries(new Dictionary<long, ColdTierArchive.NpcSummary>
        {
            [90_001] = summary,
            [90_002] = summary with { Id = new NpcId(90_002), BirthDate = later, DeathDate = later }, // o arquivo da linha é o de hoje; este instante, não
        });

        var figures = new LineDigest(host.World).Figures(died.TotalMilliseconds - 1);

        Assert.Equal((1L, 1L), (figures.Births, figures.Deaths));
    }

    [Fact]
    public void Unrelated_universes_compare_only_in_numbers_and_unknown_ids_are_refused()
    {
        using var host = new MultiverseHost();
        host.Live(2);
        var foreign = host.Service.CreateForeign(new CreateUniverseRequest(File.ReadAllText(Path.Combine(MultiverseServiceTests.RepoRoot(), "scenarios", "default.json")))).Value!;
        var diff = host.Service.Diff(null, foreign.Id, null, 100).Value!;
        Assert.Null(diff.SharedUntilMs);
        Assert.Empty(diff.InA.OnlyHere);
        Assert.True(diff.InA.Population > 0 && diff.InB.Population > 0);
        Assert.Equal(404, host.Service.Diff(null, Guid.NewGuid(), null, 10).Status);
        Assert.Equal(404, host.Service.Diff(null, host.Library.CurrentId, -1, 10).Status);
    }
}
