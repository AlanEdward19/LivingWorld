using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#690: voltar no tempo, entrar e viver sob demanda, com o relógio comum, as âncoras e a coleta.</summary>
public class MultiverseServiceTests
{
    private const long DayMs = MultiverseHost.DayMs;

    [Fact]
    public void Without_the_block_reads_show_the_open_world_and_writes_are_refused()
    {
        using var host = new MultiverseHost(on: false);
        var only = Assert.Single(host.Service.Universes());
        Assert.Equal(("foreign", true, host.World.Seed), (only.Kind, only.IsCurrent, only.Seed));
        Assert.Equal(409, host.Service.Jump(0, true, null, "admin").Status);
        Assert.Equal(409, host.Service.Enter(Guid.NewGuid()).Status);
        Assert.NotNull(host.Service.Timeline(null, 10));
    }

    [Fact]
    public void Jump_opens_a_line_at_the_last_saved_instant_and_leaves_the_mother_as_she_was()
    {
        using var host = new MultiverseHost();
        host.Live(10);
        var mother = host.World;
        string hash = WorldSnapshot.CanonicalHash(mother);
        var motherId = host.Library.CurrentId;

        var jump = host.Service.Jump(4 * DayMs + 5 * WorldMillis.PerHour, enter: true, null, "admin").Value!;

        Assert.Equal(4 * DayMs, jump.AtMs);
        Assert.Equal(jump.Universe!.Id, host.Library.CurrentId);
        Assert.Equal(4 * DayMs, host.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(("branch", motherId, 4 * DayMs), (jump.Universe.Kind, jump.Universe.ParentId, jump.Universe.DivergeMs));
        host.Live(20);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(host.Library.LoadDormant(motherId)));
    }

    /// <summary>A mãe parada devolve depois exatamente o mundo que teria sem nenhuma filha.</summary>
    [Fact]
    public void Returning_simulates_the_time_away_as_if_the_mother_had_never_stopped()
    {
        using var alone = new MultiverseHost();
        using var host = new MultiverseHost();
        alone.Live(10);
        host.Live(10);
        var motherId = host.Library.CurrentId;
        host.Service.Jump(2 * DayMs, enter: true, null, "admin");
        host.Live(35);
        Assert.Equal(45 * DayMs, host.View(motherId).NowMs);
        Assert.Equal(10 * DayMs, host.View(motherId).SimulatedToMs);

        var job = host.Enter(motherId);
        alone.Live(35);

        Assert.True(job.Entered);
        Assert.Equal(45 * DayMs, host.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(WorldSnapshot.CanonicalHash(alone.World), WorldSnapshot.CanonicalHash(host.World));
    }

    [Fact]
    public void Budget_stops_the_visit_keeps_what_was_lived_and_the_next_request_finishes()
    {
        using var host = new MultiverseHost(rules: new MultiverseRules { CatchUpMaxDays = 20 });
        host.Live(3);
        var motherId = host.Library.CurrentId;
        var child = host.Service.Jump(DayMs, enter: true, null, "admin").Value!.Universe!;
        host.Live(30);

        var first = host.Enter(motherId);
        Assert.Equal((true, false, 23 * DayMs), (first.Partial, first.Entered, first.AtMs));
        Assert.Equal(child.Id, host.Library.CurrentId);
        Assert.Equal(23 * DayMs, host.View(motherId).SimulatedToMs);
        Assert.False(host.Simulation.IsPaused);

        var second = host.Enter(motherId);
        Assert.True(second.Entered);
        Assert.Equal(33 * DayMs, host.World.CurrentDate.TotalMilliseconds);
    }

    [Fact]
    public void Forward_is_living_the_time_in_the_same_universe()
    {
        using var alone = new MultiverseHost();
        using var host = new MultiverseHost();
        var jump = host.Service.Jump(12 * DayMs, enter: true, null, "admin").Value!;
        Assert.NotNull(jump.Job);
        host.Wait();
        alone.Live(12);
        Assert.Single(host.Service.Universes());
        Assert.Equal(WorldSnapshot.CanonicalHash(alone.World), WorldSnapshot.CanonicalHash(host.World));
    }

    [Fact]
    public void Timeline_shows_instants_branches_shared_facts_and_what_crossed()
    {
        using var host = new MultiverseHost();
        for (int decade = 1; decade <= 4; decade++) // um fato notável a cada dez dias
        {
            host.Live(9);
            host.World.AddFact(new Fact(new FactId(900 + decade), host.World.CurrentDate.TotalHours, WorldEventKind.Marriage, [new NpcId(1)], null, decade, ""));
            host.Live(1);
        }
        var motherId = host.Library.CurrentId;
        var child = host.Service.Jump(30 * DayMs, enter: true, "Outra vila", "admin").Value!.Universe!;
        host.Live(10);

        var mother = host.Service.Timeline(motherId, 500)!;
        var line = host.Service.Timeline(null, 500)!;
        Assert.Equal(40 * DayMs, mother.Instants[^1].AtMs);
        Assert.Equal((child.Id, 30 * DayMs), (mother.Branches.Single().UniverseId, mother.Branches.Single().AtMs));
        Assert.Contains(mother.Events, e => e.Kind == "branched" && e.AtMs == 30 * DayMs);
        Assert.Contains(line.Events, e => e.Kind == "branched");
        Assert.Contains(line.Instants, i => i.AtMs == 10 * DayMs && i.UniverseId == motherId);
        Assert.Equal([901, 902, 903, 904], mother.Facts.Select(f => f.Id).Where(f => f > 900));
        Assert.Equal([901, 902, 903], line.Facts.Select(f => f.Id).Where(f => f > 900));
        Assert.Equal(mother.Facts.Where(f => f.AtMs <= 30 * DayMs).Select(f => (f.Id, f.Kind)), line.Facts.Where(f => f.Inherited).Select(f => (f.Id, f.Kind)));
        Assert.All(mother.Facts, f => Assert.False(f.Inherited));
        Assert.Equal([902, 903, 904], host.Service.Timeline(motherId, 3)!.Facts.Select(f => f.Id)); // os de maior peso, em ordem de data
    }

    [Fact]
    public void Abandoned_line_is_collected_and_a_pinned_one_stays()
    {
        using var host = new MultiverseHost(rules: new MultiverseRules { AbandonDays = 5 });
        host.Live(3);
        var motherId = host.Library.CurrentId;
        string hash = WorldSnapshot.CanonicalHash(host.World);
        var loose = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!;
        var pinned = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!;
        Assert.Equal(0, loose.Anchors);
        Assert.True(host.Service.Pin(pinned.Id, true).Ok);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(host.World));
        host.Live(2);
        Assert.InRange(host.View(loose.Id).Stability, 0.5, 0.7);
        Assert.Equal(1, host.View(pinned.Id).Stability);
        host.Live(4);

        Assert.Equal([motherId, pinned.Id], host.Service.Universes().Select(u => u.Id));
        Assert.Null(host.Library.Info(loose.Id));
        Assert.Contains(host.Service.Timeline(motherId, 1)!.Events, e => e.Kind == "collapsed");
    }

    [Fact]
    public void Full_multiverse_gives_way_to_the_oldest_loose_line_or_refuses()
    {
        using var host = new MultiverseHost(rules: new MultiverseRules { MaxUniverses = 3 });
        host.Live(2);
        var first = host.Service.Jump(0, enter: false, null, "admin").Value!.Universe!;
        var second = host.Service.Jump(0, enter: false, null, "admin").Value!.Universe!;
        var third = host.Service.Jump(0, enter: false, null, "admin").Value!.Universe!;
        Assert.Equal(3, host.Service.Universes().Count);
        Assert.Contains(host.Service.Universes(), u => u.Id == third.Id);
        foreach (var kept in host.Service.Universes()) host.Service.Pin(kept.Id, true);
        Assert.Equal(409, host.Service.Jump(0, enter: false, null, "admin").Status);
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public void Foreign_universe_has_its_own_seed_and_is_visited_like_the_others()
    {
        using var host = new MultiverseHost();
        host.Live(2);
        var motherId = host.Library.CurrentId;
        string scenario = File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json"));
        var created = host.Service.CreateForeign(new(scenario, "Longe"));
        Assert.True(created.Ok, created.Error);
        var foreign = created.Value!;
        Assert.Equal(("foreign", (Guid?)null, "Longe"), (foreign.Kind, foreign.ParentId, foreign.Name));
        Assert.Equal(409, host.Service.CreateForeign(new(scenario, "De novo")).Status);
        Assert.Equal(400, host.Service.CreateForeign(new("{}")).Status);
        host.Live(3);

        Assert.True(host.Enter(foreign.Id).Entered);
        Assert.Equal(foreign.Seed, host.World.Seed);
        Assert.Equal(3 * DayMs, host.World.CurrentDate.TotalMilliseconds);
        Assert.True(host.Enter(motherId).Entered);
    }

    [Fact]
    public void Everything_survives_a_restart_from_disk()
    {
        string directory = Path.Combine(Path.GetTempPath(), "lw-multiverse-" + Guid.NewGuid().ToString("N"));
        try
        {
            List<string> before;
            string hash;
            using (var host = new MultiverseHost(directory))
            {
                host.Live(6);
                host.Service.Jump(3 * DayMs, enter: true, "Desvio", "admin");
                host.Live(4);
                hash = WorldSnapshot.CanonicalHash(host.World);
                before = Describe(host);
            }

            using var again = new MultiverseHost(directory);
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(again.World));
            Assert.Equal(before, Describe(again));
            Assert.Equal(409, again.Library.Delete(again.Service.Universes()[0].Id)); // a raiz de uma linha aberta não se apaga
        }
        finally { Directory.Delete(directory, true); }
    }

    private static List<string> Describe(MultiverseHost host) => [.. host.Service.Universes().Select(u =>
        $"{u.Id} {u.ParentId} {u.Kind} {u.Name} {u.DivergeMs} {u.NowMs} {u.SimulatedToMs} {u.Seed} {u.Anchors} {u.IsCurrent} {string.Join(',', u.Position)}")];

    internal static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory!.FullName, "LivingWorld.sln"))) directory = directory.Parent;
        return directory.FullName;
    }
}
