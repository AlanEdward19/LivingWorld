using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Admin;
using LivingWorld.Api.Multiverse;
using LivingWorld.Api.World;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Integration.Visual;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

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

    /// <summary>#62, fatia E: o console vê de cada lado os fatos que o outro não viveu, os mais marcantes primeiro, e quantos são ao todo.</summary>
    [Fact]
    public void The_console_gets_a_sample_of_what_each_line_lived_alone_the_most_notable_first()
    {
        using var host = new MultiverseHost();
        host.Live(3, wait: true);
        Happen(host, 800, 0.9, "antes da separação");
        host.Live(2, wait: true);
        var mother = host.Library.CurrentId;
        host.LiveHours(5, wait: true);
        foreach (var (id, weight) in new[] { (901, 0.4), (902, 0.8), (903, 0.6) }) Happen(host, id, weight, $"da mãe {id}");
        Happen(host, 950, 0.5, "dos dois");
        host.Live(1, wait: true);
        var child = host.Service.Jump(5 * DayMs, enter: true, null, "admin").Value!.Universe!.Id;
        host.LiveHours(5, wait: true);
        Happen(host, 950, 0.5, "dos dois"); // vivido igual, na mesma hora: não separa
        Happen(host, 960, 0.7, "da filha");
        host.Live(1, wait: true);

        string hash = WorldSnapshot.CanonicalHash(host.World);
        var diff = host.Service.DiffWithFacts(mother, child, null, 2).Value!;
        Assert.Equal((3, 1), (diff.InA.Total, diff.InB.Total));
        Assert.Equal(["da mãe 902", "da mãe 903"], diff.InA.Items.Select(f => f.Payload));
        Assert.Equal(["da filha"], diff.InB.Items.Select(f => f.Payload));
        Assert.Equal(host.Service.Diff(mother, child, null, 2).Value!.InA.FirstDivergence!.AtMs, diff.Lines.InA.FirstDivergence!.AtMs);
        Assert.Equal(3, host.Service.DiffWithFacts(mother, child, null, 500).Value!.InA.Items.Count); // cabe tudo: a comparação é exata
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(host.World));
        Assert.Equal(404, host.Service.DiffWithFacts(null, Guid.NewGuid(), null, 10).Status);

        static void Happen(MultiverseHost host, long id, double significance, string what) => host.World.AddFact(
            new Fact(new FactId(id), host.World.CurrentDate.TotalHours, WorldEventKind.Homicide, [host.World.Npcs[0].Id], null, significance, what));
    }

    /// <summary>A linha que parou antes não "deixou de viver" o que veio depois: só conta a hora a que as duas chegaram.</summary>
    [Fact]
    public void What_only_the_older_line_had_time_to_live_is_not_a_difference()
    {
        using var host = new MultiverseHost();
        host.Live(4, wait: true);
        host.World.AddFact(new Fact(new FactId(900), host.World.CurrentDate.TotalHours, WorldEventKind.Homicide, [host.World.Npcs[0].Id], null, 0.9, "depois"));
        host.Live(1, wait: true);
        var child = host.Service.Jump(3 * DayMs, enter: false, null, "admin").Value!.Universe!.Id;
        var diff = host.Service.DiffWithFacts(host.Library.CurrentId, child, 5 * DayMs, 10).Value!;
        Assert.Equal((5 * DayMs, 3 * DayMs), (diff.Lines.InA.AtMs, diff.Lines.InB.AtMs));
        Assert.Equal((0, 0), (diff.InA.Total, diff.InB.Total));
    }

    [Fact]
    public async Task Only_the_console_reads_the_sample_and_every_reading_is_audited()
    {
        using var factory = new LivingWorldApiFactory();
        var admin = factory.CreateAdminClient();
        admin.DefaultRequestHeaders.Add(AdminEndpoints.ActorHeader, "ana-do-console");
        var host = factory.Services.GetRequiredService<WorldHost>();
        var world = host.Current;
        if (world.Multiverse is null) world.UseMultiverse(new MultiverseRules());
        var library = factory.Services.GetRequiredService<SavedWorldLibrary>();
        library.Save(world);
        var mother = library.CurrentId;
        host.Clock.Tick(world);
        world.AddFact(new Fact(new FactId(900), world.CurrentDate.TotalHours, WorldEventKind.Homicide, [world.Npcs[0].Id], null, 0.9, "segredo"));
        library.Save(world);
        var rewritten = await admin.PostAsJsonAsync("/admin/events/900/rewrite", new { enter = true });
        string line = JsonNode.Parse(await rewritten.Content.ReadAsStringAsync())!["universe"]!["id"]!.GetValue<string>();

        while (host.Current.CurrentDate < world.CurrentDate) host.Clock.Tick(host.Current); // a filha vive a mesma hora
        library.Save(host.Current);

        string route = $"/admin/diff?a={mother}&b={line}&atMs={world.CurrentDate.TotalMilliseconds}";
        Assert.Equal(HttpStatusCode.Forbidden, (await factory.CreateClient().GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(route + "&take=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(route + "&take=501")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/admin/diff")).StatusCode); // sem dizer com quem comparar
        var answer = JsonNode.Parse(await admin.GetStringAsync(route))!;
        Assert.Equal("segredo", answer["inA"]!["items"]![0]!["payload"]!.GetValue<string>());
        ApiContractTests.AssertMatchesContract("shape.admin-diff.json", ApiContractTests.ShapeOf(answer)!);
        Assert.DoesNotContain("segredo", await factory.CreateClient().GetStringAsync($"/multiverse/diff?a={mother}&b={line}")); // o jogo não recebe o fato por extenso
        var audit = await admin.GetFromJsonAsync<List<AdminAuditRecord>>("/admin/audit");
        Assert.Single(audit!, a => a.Actor == "ana-do-console" && a.Action == "diff");
    }
}
