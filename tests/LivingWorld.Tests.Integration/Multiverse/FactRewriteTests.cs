using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Admin;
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

/// <summary>#62, fatia D: reescrever um fato abre uma linha que ainda não o viveu, sem tocar na linha em que ele aconteceu.</summary>
public class FactRewriteTests
{
    private const long DayMs = MultiverseHost.DayMs;

    private static Fact Remember(WorldState world, long id = 900)
    {
        var fact = new Fact(new FactId(id), world.CurrentDate.TotalHours, WorldEventKind.Starvation, [world.Npcs[0].Id], null, 0.9, $"{world.Npcs[0].Id.Value}|reescrever");
        world.AddFact(fact);
        return fact;
    }

    private static string Stored(MultiverseHost host, Guid id, long untilTick) => string.Join('\n', host.Library.Instants(id).Where(i => i.Tick <= untilTick).Select(i =>
    {
        var record = host.Library.ReadBlocks(id, i.Tick * WorldMillis.PerHour)!.Record;
        return $"{i.Tick} {record.CanonicalHash} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(record.Binary!))}";
    }));

    [Fact]
    public void Rewriting_a_fact_opens_a_line_that_has_not_lived_it_and_leaves_the_mother_as_she_was()
    {
        using var host = new MultiverseHost();
        host.LiveHours(5 * 24 + 7, wait: true);
        var fact = Remember(host.World);
        host.LiveHours(4 * 24, wait: true);
        var mother = host.Library.CurrentId;
        long now = host.World.CurrentDate.TotalHours, last = host.Library.Instants(mother)[^1].Tick;
        string hash = WorldSnapshot.CanonicalHash(host.World), stored = Stored(host, mother, last);

        var done = host.Service.Rewrite(fact.Id, "ana", "Sem a fome", enter: false);
        Assert.True(done.Ok, done.Error);
        Assert.Equal((5 * DayMs, fact.Tick * WorldMillis.PerHour), (done.Value!.AtMs, done.Value.FactMs));
        Assert.Equal((mother, hash, stored), (host.Library.CurrentId, WorldSnapshot.CanonicalHash(host.World), Stored(host, mother, last)));

        host.Enter(done.Value.Universe.Id);
        host.LiveHours((int)(now - host.World.CurrentDate.TotalHours), wait: true);
        Assert.DoesNotContain(host.World.Facts, f => f.Id == fact.Id && f.Payload == fact.Payload);
        Assert.NotEqual(hash, WorldSnapshot.CanonicalHash(host.World));
        Assert.Equal(stored, Stored(host, mother, last)); // viver a filha também não mexe na mãe
    }

    [Fact]
    public void The_new_line_keeps_who_ordered_it_when_and_which_fact_even_after_reopening()
    {
        string directory = Directory.CreateTempSubdirectory("lw-rewrite").FullName;
        try
        {
            Guid mother, child;
            FactRewrite? genesis;
            using (var host = new MultiverseHost(directory))
            {
                host.Live(3, wait: true);
                var fact = Remember(host.World);
                host.Live(2, wait: true);
                mother = host.Library.CurrentId;
                child = host.Service.Rewrite(fact.Id, "ana", null, enter: false).Value!.Universe.Id;
                Assert.True(host.Service.Jump(DayMs, enter: false, null, "admin").Ok); // um salto comum não é reescrita
                genesis = host.Service.Registry()!.Find(child)!.Rewrite;
                Assert.Equal(new FactRewrite("ana", 5 * DayMs, fact.Id.Value, "Starvation", fact.Tick * WorldMillis.PerHour), genesis);
            }

            using var reopened = new MultiverseHost(directory);
            var line = Assert.Single(reopened.Service.Rewrites());
            Assert.Equal((child, (Guid?)mother, "ana", 5 * DayMs, 900L), (line.UniverseId, line.ParentId, line.Actor, line.OrderedAtMs, line.FactId));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void What_cannot_be_rewritten_says_why_and_opens_nothing()
    {
        using var off = new MultiverseHost(on: false);
        Assert.Equal(409, off.Service.Rewrite(new FactId(1), "ana", null, false).Status);

        using var host = new MultiverseHost();
        var first = Remember(host.World); // aconteceu na primeira hora: não há o que abrir antes dele
        host.Live(2, wait: true);
        Assert.Equal(404, host.Service.Rewrite(new FactId(99999), "ana", null, false).Status);
        Assert.Equal(409, host.Service.Rewrite(first.Id, "ana", null, false).Status);
        Assert.Single(host.Service.Universes());
        Assert.Empty(host.Service.Rewrites());
    }

    [Fact]
    public async Task The_console_rewrites_and_lists_and_the_game_never_sees_who_ordered_it()
    {
        using var factory = new LivingWorldApiFactory();
        var admin = factory.CreateAdminClient();
        admin.DefaultRequestHeaders.Add(AdminEndpoints.ActorHeader, "ana-do-console");
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        if (world.Multiverse is null) world.UseMultiverse(new MultiverseRules());
        var library = factory.Services.GetRequiredService<SavedWorldLibrary>();
        library.Save(world);
        factory.Services.GetRequiredService<WorldHost>().Clock.Tick(world);
        var fact = Remember(world);

        Assert.Equal(HttpStatusCode.Forbidden, (await factory.CreateClient().PostAsJsonAsync($"/admin/events/{fact.Id.Value}/rewrite", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/admin/events/99999/rewrite", new { })).StatusCode);
        var answer = await admin.PostAsJsonAsync($"/admin/events/{fact.Id.Value}/rewrite", new { name = "Sem a fome" });
        string body = await answer.Content.ReadAsStringAsync();
        Assert.True(answer.StatusCode == HttpStatusCode.OK, body);
        ApiContractTests.AssertMatchesContract("shape.admin-rewrite.json", ApiContractTests.ShapeOf(JsonNode.Parse(body)!)!);

        var lines = JsonNode.Parse(await admin.GetStringAsync("/admin/rewrites"))!;
        Assert.Equal(("ana-do-console", fact.Id.Value), (lines[0]!["actor"]!.GetValue<string>(), lines[0]!["factId"]!.GetValue<long>()));
        ApiContractTests.AssertMatchesContract("shape.admin-rewrites.json", ApiContractTests.ShapeOf(lines)!);
        foreach (string open in new[] { "/multiverse/universes", "/multiverse/timeline" })
            Assert.DoesNotContain("ana-do-console", await factory.CreateClient().GetStringAsync(open));

        var audit = await admin.GetFromJsonAsync<List<AdminAuditRecord>>("/admin/audit");
        Assert.Equal(["event.rewrite", "rewrites"], audit!.Where(a => a.Actor == "ana-do-console").Select(a => a.Action));
    }
}
