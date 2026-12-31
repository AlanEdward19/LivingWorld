using LivingWorld.Api.Multiverse;
using LivingWorld.Api.World;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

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
        Assert.Equal(("foreign", true, $"{host.World.Seed}"), (only.Kind, only.IsCurrent, only.Seed));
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
        Assert.False(host.Library.Waits!()); // e o mundo aberto volta a andar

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

    /// <summary>#856: a ninhada e o bicho morto de um mundo salvo antes não são da linha do tempo, nem no universo aberto nem no guardado.</summary>
    [Fact]
    public void Timeline_never_shows_the_animals_of_an_old_world_as_people()
    {
        using var host = new MultiverseHost();
        void Old(long id, WorldEventKind kind, string payload) => host.World.AddFact(
            new Fact(new FactId(id), host.World.CurrentDate.TotalHours, kind, [new NpcId(1)], null, 0.5, payload));
        host.Live(5);
        Old(901, WorldEventKind.Birth, "1|2|3");
        Old(902, WorldEventKind.Starvation, "1");
        Old(903, WorldEventKind.Starvation, $"{host.World.NextNpcId + 5}");
        Old(904, WorldEventKind.Birth, "1|2|3|0");
        var hungry = host.World.Npcs.Last(n => n.IsAlive);
        Old(905, WorldEventKind.Starvation, $"{hungry.Id.Value}"); // o bicho de mesmo número morreu antes dela, sem ela por perto
        host.LiveHours(1);
        NpcDeath.Apply(host.World, new TickContext(host.World, host.World.Rng, host.World.Scheduler), hungry, WorldEventKind.Starvation);
        Old(906, WorldEventKind.Starvation, $"{hungry.Id.Value}"); // a dela
        host.LiveHours(4 * 24 + 23);
        var motherId = host.Library.CurrentId;
        Assert.Equal([904, 906], host.Service.Timeline(null, 500)!.Facts.Select(f => f.Id).Where(f => f is > 900 and < 910));
        Assert.True(host.Service.Jump(8 * DayMs, enter: true, "Outra vila", "admin").Ok);
        Assert.NotEqual(motherId, host.Library.CurrentId);
        // guardado, quem diz é o instante gravado, sem montar o mundo
        Assert.DoesNotContain(host.Service.Timeline(motherId, 500)!.Facts, f => f.Id is 901 or 902 or 903 or 905);
        Assert.Contains(host.Service.Timeline(motherId, 500)!.Facts, f => f.Id == 906);
        Assert.Contains(host.Service.Timeline(motherId, 500)!.Facts, f => f.Id == 904);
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
    public void Forgotten_line_stays_until_someone_asks_for_the_collection()
    {
        using var host = new MultiverseHost(rules: new MultiverseRules { AbandonDays = 5 });
        host.Live(3);
        var motherId = host.Library.CurrentId;
        string hash = WorldSnapshot.CanonicalHash(host.World);
        var loose = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!;
        var pinned = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!;
        Assert.Equal((0, false), (loose.Anchors, loose.Collectable));
        Assert.True(host.Service.Pin(pinned.Id, true).Ok);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(host.World));
        host.Live(2);
        Assert.InRange(host.View(loose.Id).Stability, 0.5, 0.7);
        Assert.Equal(1, host.View(pinned.Id).Stability);
        Assert.Empty(host.Service.Collect().Value!.Removed); // ainda não passou o prazo
        host.Live(10);
        Assert.True(host.View(loose.Id).Collectable);
        Assert.False(host.View(pinned.Id).Collectable);

        Assert.Equal([loose.Id], host.Service.Collect().Value!.Removed);
        Assert.Equal([motherId, pinned.Id], host.Service.Universes().Select(u => u.Id));
        Assert.Null(host.Library.Info(loose.Id));
        Assert.Contains(host.Service.Timeline(motherId, 1)!.Events, e => e.Kind == "collapsed");
    }

    [Fact]
    public void Full_multiverse_refuses_a_new_line_and_deletes_nothing()
    {
        using var host = new MultiverseHost(rules: new MultiverseRules { MaxUniverses = 3, AbandonDays = 0 });
        host.Live(2);
        host.Service.Jump(0, enter: false, null, "admin");
        host.Service.Jump(0, enter: false, null, "admin");
        var before = host.Service.Universes().Select(u => u.Id).ToArray();
        string hash = WorldSnapshot.CanonicalHash(host.World);

        var refused = host.Service.Jump(0, enter: false, null, "admin");
        Assert.Equal(409, refused.Status);
        Assert.Contains("Multiverse.MaxUniverses", refused.Error);
        Assert.Equal(refused.Error, host.Service.Preview(MultiverseHost.DayMs, null, null).Value!.Full); // a tela diz antes de confirmar
        Assert.Equal(before, host.Service.Universes().Select(u => u.Id));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(host.World));

        Assert.True(host.Service.Remove(before[1]).Ok); // apagar é uma ordem
        Assert.True(host.Service.Jump(0, enter: false, null, "admin").Ok);
    }

    [Fact]
    public void Disk_limit_refuses_a_new_line_and_every_line_shows_its_bytes()
    {
        using var host = new MultiverseHost(rules: new MultiverseRules { MaxMegabytes = 1, MaxUniverses = 256 }, population: 60);
        host.Live(1);
        Outcome<JumpResponse> jump;
        int lines = 0;
        while ((jump = host.Service.Jump(DayMs, enter: true, null, "admin")).Ok && ++lines < 60) host.Live(6);
        Assert.Equal(409, jump.Status);
        Assert.Contains("Multiverse.MaxMegabytes", jump.Error);
        var branches = host.Service.Universes().Where(u => u.Kind == "branch").ToList();
        Assert.Equal(lines, branches.Count);
        Assert.All(branches, u => Assert.True(u.Bytes > 0));
        Assert.True(branches.Sum(u => u.Bytes) >= 1 << 20);
    }

    [Fact]
    public void Removing_refuses_what_something_still_holds()
    {
        using var host = new MultiverseHost();
        host.Live(3);
        var root = host.Library.CurrentId;
        var child = host.Service.Jump(DayMs, enter: true, null, "admin").Value!.Universe!;
        host.Live(1);
        var grandchild = host.Service.Jump(DayMs + DayMs, enter: false, null, "admin").Value!.Universe!;
        Assert.Equal(409, host.Service.Remove(root).Status);
        Assert.Equal(409, host.Service.Remove(child.Id).Status); // aberto, e com filha
        Assert.Equal(404, host.Service.Remove(Guid.NewGuid()).Status);
        Assert.True(host.Service.Remove(grandchild.Id).Ok);
        Assert.True(host.Enter(root).Entered);
        Assert.True(host.Service.Remove(child.Id).Ok);
        Assert.Equal([root], host.Service.Universes().Select(u => u.Id));
    }

    /// <summary>Trocar de save no meio de uma simulação sob demanda misturaria dois mundos: abrir e criar esperam por ela.</summary>
    [Fact]
    public void Another_world_cannot_be_opened_or_created_during_a_visit()
    {
        using var host = new MultiverseHost();
        host.Live(3);
        var motherId = host.Library.CurrentId;
        var child = host.Service.Jump(DayMs, enter: true, null, "admin").Value!.Universe!;
        host.Live(20);
        string hash = WorldSnapshot.CanonicalHash(host.World);
        var (other, _) = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(4242, initialPopulation: 8);
        lock (host.Library.Gate) // a simulação para na primeira virada de dia, à espera do portão
        {
            Assert.True(host.Service.Enter(motherId).Ok);
            Assert.Throws<WorldBusyException>(() => host.Library.Load(motherId, host.Host, host.Simulation, _ => host.Host.Clock));
            Assert.Throws<WorldBusyException>(() => host.Library.Create(host.Host, host.Simulation, other, host.Host.Clock));
            Assert.Equal(409, host.Service.Enter(motherId).Status);
            Assert.Equal(409, host.Service.Jump(DayMs, enter: false, null, "admin").Status);
            Assert.Equal(409, host.Service.Remove(child.Id).Status);
            Assert.Equal(409, host.Library.Delete(child.Id));
            Assert.True(host.Library.Waits!());
            Assert.Equal((child.Id, hash), (host.Library.CurrentId, WorldSnapshot.CanonicalHash(host.World)));
        }
        host.Wait();
        Assert.Equal(motherId, host.Library.CurrentId);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(host.Library.LoadDormant(child.Id)));
        Assert.True(host.Library.Create(host.Host, host.Simulation, other, host.Host.Clock)); // acabou: pode
    }

    [Fact]
    public void Cancelled_visit_keeps_what_was_lived_and_enters_nowhere()
    {
        using var alone = new MultiverseHost();
        using var host = new MultiverseHost();
        alone.Live(3);
        host.Live(3);
        var motherId = host.Library.CurrentId;
        var child = host.Service.Jump(DayMs, enter: true, null, "admin").Value!.Universe!;
        host.Live(40);
        Guid jobId;
        lock (host.Library.Gate)
        {
            jobId = host.Service.Enter(motherId).Value!.JobId;
            Assert.Equal(404, host.Service.Cancel(Guid.NewGuid(), null).Status);
            Assert.Equal(403, host.Service.Cancel(jobId, "outro").Status);
            Assert.True(host.Service.Cancel(jobId, null).Ok);
        }
        host.Wait();
        var job = host.Service.Job(jobId)!;
        Assert.Equal(("cancelled", true, false, true, 4 * DayMs), (job.Stage, job.Done, job.Entered, job.Partial, job.AtMs));
        Assert.Equal((child.Id, 4 * DayMs), (host.Library.CurrentId, host.View(motherId).SimulatedToMs));
        Assert.Equal(409, host.Service.Cancel(jobId, null).Status);

        Assert.True(host.Enter(motherId).Entered);
        alone.Live(40);
        Assert.Equal(WorldSnapshot.CanonicalHash(alone.World), WorldSnapshot.CanonicalHash(host.World));
    }

    /// <summary>O registro é estado de hospedagem e pode se perder; o número já usado não volta, nem a seed que saiu dele.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lost_registry_never_reuses_a_number_or_a_seed(bool corrupt)
    {
        string directory = Path.Combine(Path.GetTempPath(), "lw-multiverse-" + Guid.NewGuid().ToString("N"));
        try
        {
            Guid kept;
            string goneSeed;
            using (var host = new MultiverseHost(directory))
            {
                host.Live(3);
                kept = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!.Id;
                var gone = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!;
                goneSeed = gone.Seed;
                Assert.True(host.Service.Remove(gone.Id).Ok);
            }
            string file = Assert.Single(Directory.GetFiles(directory, "*multiverse*", SearchOption.AllDirectories));
            if (corrupt) File.WriteAllText(file, "{ quebrado");
            else File.Delete(file);

            using var again = new MultiverseHost(directory);
            Assert.Contains(again.Service.Universes(), u => u.Id == kept);
            var next = again.Service.Jump(DayMs, enter: false, null, "admin");
            Assert.True(next.Ok, next.Error);
            Assert.NotEqual(goneSeed, next.Value!.Universe!.Seed);
            Assert.EndsWith("3ª mudança", next.Value.Universe.Name, StringComparison.Ordinal);
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>A mãe gravada por cima, ou a linha que já existe, não viram erro interno: nada nasce e a mãe fica como estava.</summary>
    [Fact]
    public void Line_built_over_an_instant_that_changed_or_already_born_is_not_added()
    {
        using var host = new MultiverseHost();
        host.Live(2);
        var root = host.Library.CurrentId;
        var first = host.Library.PlanFork(root, 24, 1, "x", "um")!.Build();
        var twin = host.Library.PlanFork(root, 24, 1, "x", "dois")!.Build();
        var late = host.Library.PlanFork(root, 48, 2, "y", "três")!.Build();
        Assert.NotNull(host.Library.AddFork(first));
        Assert.Null(host.Library.AddFork(twin));
        host.World.Npcs[0].SetHealth(41);
        host.Library.Save(host.World);
        Assert.Null(host.Library.AddFork(late));
        Assert.Equal(2, host.Library.List().Count);
        Assert.Null(host.Library.PlanFork(root, 25, 3, "z", "quatro"));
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
        Assert.Equal(foreign.Seed, $"{host.World.Seed}");
        Assert.Equal(3 * DayMs, host.World.CurrentDate.TotalMilliseconds);
        Assert.True(host.Enter(motherId).Entered);
    }

    /// <summary>As linhas da mesma origem dividem o céu; o universo de outra seed tem o dele; sem o bloco, nenhum.</summary>
    [Fact]
    public void Lines_of_the_same_origin_share_the_cosmos_and_a_foreign_one_does_not()
    {
        using var host = new MultiverseHost();
        host.World.UseCosmos(new LivingWorld.Domain.Cosmos.CosmosRules());
        host.Live(2);
        var line = host.Service.Jump(DayMs, enter: true, null, "admin").Value!.Universe!;
        var scenario = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json")))!;
        var bare = host.Service.CreateForeign(new(scenario.ToJsonString(), "Sem céu")).Value!;
        (scenario["Seed"], scenario["Cosmos"]) = (991, new System.Text.Json.Nodes.JsonObject());
        var foreign = host.Service.CreateForeign(new(scenario.ToJsonString(), "Longe"));
        Assert.True(foreign.Ok, foreign.Error);

        var root = host.Service.Universes()[0];
        Assert.Equal(host.World.Cosmos!.UniverseId, root.CosmosId);
        Assert.StartsWith("u-", root.CosmosId, StringComparison.Ordinal);
        Assert.Equal(root.CosmosId, host.View(line.Id).CosmosId);
        Assert.Null(bare.CosmosId);
        Assert.StartsWith("u-", foreign.Value!.CosmosId, StringComparison.Ordinal);
        Assert.NotEqual(root.CosmosId, foreign.Value.CosmosId);
    }

    /// <summary>#695: quem joga deixa o universo no meio de uma hora; a volta vive o que falta a partir dali (antes a simulação falhava e
    /// não se voltava mais para casa).</summary>
    [Fact]
    public void A_universe_left_in_the_middle_of_an_hour_can_be_entered_again()
    {
        using var host = new MultiverseHost();
        host.Live(3);
        var home = host.Service.Universes()[0].Id;
        host.ClockFor(host.World).Run(host.World, 13, 50);
        long left = host.World.CurrentDate.TotalMilliseconds;
        Assert.NotEqual(0, host.World.CurrentDate.MillisecondOfHour);
        Assert.True(host.Service.Jump(MultiverseHost.DayMs, enter: true, null, "admin").Ok);
        host.Live(2);

        var job = host.Enter(home);

        Assert.True(job.Entered, job.Error);
        Assert.Equal(home, host.Service.Universes().Single(u => u.IsCurrent).Id);
        Assert.InRange(host.World.CurrentDate.TotalMilliseconds, left + MultiverseHost.DayMs, left + 3 * MultiverseHost.DayMs);
        Assert.Equal(0, host.World.CurrentDate.MillisecondOfHour);
    }

    /// <summary>#106: o universo próprio nasce com os pacotes pedidos já aplicados; a linha que sai de um mundo com pacote herda os pacotes e o
    /// bloco Presentation dele. A ficha diz o que o mundo tem, não o que o pedido escreveu.</summary>
    [Fact]
    public void Packs_are_applied_to_a_foreign_universe_and_inherited_by_a_line()
    {
        const string pack = "vigia-do-farol";
        string scenario = File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json"));
        using var host = new MultiverseHost();
        host.Live(1);
        var refused = host.Service.CreateForeign(new(scenario, "Sem pacote", null, ["nao-existe"]));
        Assert.Equal(400, refused.Status);
        Assert.Contains("nao-existe", refused.Error, StringComparison.Ordinal);
        Assert.Single(host.Service.Universes());

        var foreign = host.Service.CreateForeign(new(scenario, "Farol", null, [pack]));
        Assert.True(foreign.Ok, foreign.Error);
        Assert.Equal([pack], foreign.Value!.PackIds);
        Assert.Empty(host.Service.Universes()[0].PackIds);
        host.Enter(foreign.Value.Id);
        Assert.Equal([pack], host.World.Packs!.Select(p => p.Id));
        string look = System.Text.Json.JsonSerializer.Serialize(host.World.Presentation);
        Assert.Contains("lume-aura", look, StringComparison.Ordinal);

        host.Live(2);
        var line = host.Service.Jump(host.World.CurrentDate.TotalMilliseconds - DayMs, enter: true, null, "admin").Value!.Universe!;
        Assert.Equal([pack], host.View(line.Id).PackIds);
        Assert.Equal([pack], host.World.Packs!.Select(p => p.Id));
        Assert.Equal(look, System.Text.Json.JsonSerializer.Serialize(host.World.Presentation));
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
