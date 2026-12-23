using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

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
    public void Traveler_counts_as_someone_of_the_line_where_they_are()
    {
        using var host = new MultiverseHost();
        host.Live(6);
        var mother = host.Library.CurrentId;
        var npc = host.World.Npcs.First(n => n.IsAlive);
        var jump = host.Service.Jump(3 * DayMs, true, null, "admin", new Voyager(npc.Id, ByOrder: true)).Value!;
        var diff = host.Service.Diff(mother, jump.Universe!.Id, null, 100).Value!;
        Assert.Contains(diff.InB.OnlyHere, p => p.NpcId == jump.NpcId && p.Elsewhere == "neverBorn");
        Assert.Equal(diff.InA.Population + 1, diff.InB.Population);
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
