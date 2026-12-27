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
    public void A_fact_at_the_very_hour_of_a_recorded_instant_opens_the_line_one_instant_earlier()
    {
        using var host = new MultiverseHost();
        host.Live(3, wait: true);
        var fact = Remember(host.World);
        host.Live(1, wait: true);
        Assert.Contains(host.Library.Instants(host.Library.CurrentId), i => i.Tick == fact.Tick);
        Assert.Equal(2 * DayMs, host.Service.Rewrite(fact.Id, "ana", null, enter: false).Value!.AtMs);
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

    /// <summary>Enquanto outra travessia corre, o pedido volta com o motivo, exista o fato ou não, e nada é aberto; quando ela acaba, ele vale.</summary>
    [Fact]
    public void While_another_crossing_runs_the_order_is_refused_and_opens_nothing()
    {
        using var host = new MultiverseHost();
        host.Live(3, wait: true);
        var fact = Remember(host.World);
        host.Live(1, wait: true);
        var other = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!.Id;
        host.Live(5, wait: true); // a linha parada fica devendo dias, e entrar nela leva tempo
        lock (host.Library.Gate) // o portão preso segura a travessia no meio, até as recusas serem conferidas
        {
            Assert.True(host.Service.Enter(other).Ok);
            foreach (var id in new[] { fact.Id, new FactId(99999) })
            {
                var refused = host.Service.Rewrite(id, "ana", null, enter: false);
                Assert.Equal((409, MultiverseService.BusyError), (refused.Status, refused.Error));
            }
            Assert.Empty(host.Service.Rewrites());
            Assert.Equal(2, host.Service.Universes().Count);
        }
        host.Wait();
        var after = Remember(host.World, 901);
        Assert.True(host.Service.Rewrite(after.Id, "ana", null, enter: false).Ok);
    }

    /// <summary>A linha do console é marco: esquecida, a coleta leva a outra e deixa ela. Só a ordem que solta a marca a apaga, e nunca se outra
    /// coisa a segura.</summary>
    [Fact]
    public void The_line_is_a_protected_mark_that_only_an_explicit_order_deletes()
    {
        using var host = new MultiverseHost(rules: new MultiverseRules { AbandonDays = 2 });
        host.Live(3, wait: true);
        var fact = Remember(host.World);
        host.Live(1, wait: true);
        var common = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!.Id;
        var line = host.Service.Rewrite(fact.Id, "ana", null, enter: false).Value!.Universe;
        Assert.Equal(["pinned"], line.AnchorKinds);
        var held = host.Library.Held;
        host.Library.Held = _ => "presa";
        Assert.Equal(409, host.Service.Remove(common, evenPinned: true).Status);
        host.Library.Held = held;
        Assert.Empty(host.View(common).AnchorKinds); // recusada, a linha comum não sai marcada
        host.Live(5, wait: true);
        Assert.Equal([common], host.Service.Collect().Value!.Removed);
        Assert.Equal(409, host.Service.Remove(line.Id).Status);

        var mother = host.Library.CurrentId;
        host.Enter(line.Id);
        Assert.Equal(409, host.Service.Remove(line.Id, evenPinned: true).Status); // aberta
        Assert.Contains("pinned", host.View(line.Id).AnchorKinds); // recusada, a marca fica
        host.Enter(mother);
        host.Library.Held = _ => throw new IOException("disco");
        Assert.Throws<IOException>(() => host.Service.Remove(line.Id, evenPinned: true));
        host.Library.Held = held;
        Assert.Contains("pinned", host.View(line.Id).AnchorKinds); // o erro no meio também não tira a proteção
        Assert.True(host.Service.Remove(line.Id, evenPinned: true).Ok);
        Assert.Equal((0, null), (host.Service.Rewrites().Count, host.Library.Info(line.Id)));
    }

    /// <summary>O menu de mundos salvos não troca o mundo aberto enquanto o fato é procurado: a linha nasceria do mundo errado.</summary>
    [Fact]
    public async Task Another_save_cannot_be_opened_between_finding_the_fact_and_opening_the_line()
    {
        using var host = new MultiverseHost();
        host.Live(3, wait: true);
        var fact = Remember(host.World);
        host.Live(1, wait: true);
        var mother = host.Library.CurrentId;
        var other = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!.Id;
        Task<Outcome<RewriteResponse>> rewriting;
        lock (host.Library.Gate)
        {
            rewriting = Task.Factory.StartNew(() => host.Service.Rewrite(fact.Id, "ana", null, enter: false), TaskCreationOptions.LongRunning);
            Assert.True(SpinWait.SpinUntil(() => host.Library.Moving!() is not null, TimeSpan.FromSeconds(10)), "a troca de mundo não está presa");
            Assert.Throws<WorldBusyException>(() => host.Library.Load(other, host.Host, host.Simulation, host.ClockFor));
        }
        Assert.Equal(mother, (await rewriting).Value!.Universe.ParentId);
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

        string line = $"/multiverse/universes/{lines[0]!["universeId"]!.GetValue<string>()}";
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync(line)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await factory.CreateClient().DeleteAsync($"{line}?pinned=true")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"{line}?pinned=true")).StatusCode);

        var audit = await admin.GetFromJsonAsync<List<AdminAuditRecord>>("/admin/audit");
        Assert.Equal(["event.rewrite", "rewrites", "multiverse.delete", "multiverse.delete"], audit!.Where(a => a.Actor == "ana-do-console").Select(a => a.Action));
    }
}
