using System.Net;
using System.Text.Json.Nodes;
using LivingWorld.Api.Admin;
using LivingWorld.Api.Narrative;
using LivingWorld.Api.Players;
using LivingWorld.Api.Trajectory;
using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.World;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using Microsoft.AspNetCore.Http;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Books;
using LivingWorld.Simulation.History.Trajectory;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Integration.Visual;
using LivingWorld.Tests.Shared;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Trajectory;

/// <summary>#125 fatia B: <c>GET /cities/{id}/trajectory</c> e a leitura do log que a alimenta.</summary>
public class CityTrajectoryEndpointTests
{
    private const string Token = "trajetoria-motor";

    private static WebApplicationFactory<Program> NewFactory() => new LivingWorldApiFactory().WithWebHostBuilder(b => b.ConfigureAppConfiguration(
        (_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["HISTORY_ENGINE_SCOPE_TOKEN"] = Token })));

    private static City NewCity(WorldState world, CityId? mother = null, string name = "")
    {
        var city = new City(world.NextCityId(), new CellCoord(2, 2), 0, mother, AggregatePopulationPool.Empty, name: name);
        world.AddCity(city);
        return city;
    }

    [Fact]
    public async Task Truth_joins_the_saved_log_to_what_is_still_in_memory_and_belief_tells_only_what_the_city_tells()
    {
        using var factory = NewFactory();
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        var library = factory.Services.GetRequiredService<SavedWorldLibrary>();
        var sink = factory.Services.GetRequiredService<BufferingWorldEventSink>();
        var mother = NewCity(world);
        var city = NewCity(world, mother.Id);
        sink.Record(new WorldEvent(8, WorldEventKind.Fired, "7|1", 900_001, null, "EmploymentSystem"));
        sink.Record(new WorldEvent(9, WorldEventKind.Starvation, $"7|fome|{city.Id.Value}", 900_002, 900_001, "NpcDeath"));
        library.SaveNow(world); // a fome vai para o banco; a partida ainda espera na memória
        sink.Record(new WorldEvent(10, WorldEventKind.Emigrated, $"8|{mother.Id.Value}|{city.Id.Value}", 900_003, 900_002, "emigration"));
        var known = new Fact(world.NextFactIdAndAdvance(), 9, WorldEventKind.Death, [], city.Id, 0.9, "p");
        var secret = new Fact(world.NextFactIdAndAdvance(), 9, WorldEventKind.Homicide, [], city.Id, 0.9, "p");
        world.AddFact(known);
        world.AddFact(secret);
        CanonSlotManager.Admit(city, new ReportState(world.NextReportIdAndAdvance(), known.Id, city.Id, TransmissionMediumType.OralTradition, 0, 0.9, 9, 9), world.HistoryRules, 9);
        string hash = WorldSnapshot.CanonicalHash(world);

        var client = factory.CreateClient();
        var belief = JsonNode.Parse(await client.GetStringAsync($"/cities/{city.Id.Value}/trajectory"))!;
        client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, Token);
        var truth = JsonNode.Parse(await client.GetStringAsync($"/cities/{city.Id.Value}/trajectory?view=truth"))!;

        Assert.Equal(["Death"], belief["tales"]!.AsArray().Select(t => t!["kind"]!.GetValue<string>()));
        Assert.Null(belief["milestones"]);
        Assert.Equal(["founded", "famine", "emigration"], truth["milestones"]!.AsArray().Select(m => m!["kind"]!.GetValue<string>()));
        Assert.Equal([900_002L, 900_001L], truth["milestones"]![2]!["causes"]!.AsArray().Select(c => c!["eventId"]!.GetValue<long>()));
        Assert.Null(truth["milestones"]![0]!["eventId"]); // a cidade diz que foi fundada; nenhum evento contou
        Assert.Null(truth["tales"]);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));

        ApiContractTests.AssertMatchesContract("shape.city-trajectory-belief.json", ApiContractTests.ShapeOf(belief));
        truth["milestones"]!.AsArray().RemoveAt(0); // a forma é a do marco que tem causas
        var shape = ApiContractTests.ShapeOf(truth)!;
        shape.AsObject().Remove("cities"); // provada com o legado, no teste da cidade absorvida
        shape["cities"] = JsonNode.Parse("""[{"id":"string","name":"string"}]""");
        var emptyCity = JsonNode.Parse("""{"heir?":"string","endedAtMs?":"number","daughters":[{"city":"string","foundedAtMs":"number","livesOnIn?":"string"}],"technologies":[{"category":"string","cultureId":"number","fromHere":"boolean","key":"string","passedToHeir":"boolean","usedBy":["string"]}],"founderDescendants?":"number"}""")!;
        shape.AsObject().Remove("legacy");
        shape["legacy?"] = emptyCity; // cidade viva não tem legado
        foreach (string key in new[] { "before", "after" }) ApiContractTests.Optional(shape["milestones"]![0]!, key, "null"); // indicador → número: os nomes vêm do observatório
        ApiContractTests.Optional(shape["milestones"]![0]!, "otherCity", "string");
        ApiContractTests.Optional(shape["milestones"]![0]!, "eventId", "number"); // nulo na fundação sem evento
        ApiContractTests.AssertMatchesContract("shape.city-trajectory-truth.json", shape);
    }

    /// <summary>#827: a fome do ano é de muita gente; a morte de uma pessoa, contada na mesma cidade, segue sendo de uma. Quem lê não recebe a contagem verdadeira.</summary>
    [Theory]
    [InlineData(WorldEventKind.Starvation, SocietyMilestones.Famine, "A fome matou várias pessoas no mesmo ano", "A fome causou uma morte")]
    [InlineData(WorldEventKind.Dehydration, SocietyMilestones.Thirst, "A sede matou várias pessoas no mesmo ano", "A sede causou uma morte")]
    [InlineData(WorldEventKind.Emigrated, SocietyMilestones.Emigration, "Várias pessoas foram embora no mesmo ano", "Alguém sem trabalho foi embora buscar a vida")]
    [InlineData(WorldEventKind.Emigrated, SocietyMilestones.Arrival, "Várias pessoas chegaram no mesmo ano", "Alguém sem trabalho foi embora buscar a vida")]
    public async Task The_bad_year_of_a_city_is_not_told_as_the_story_of_one_person(WorldEventKind kind, string milestone, string ofTheYear, string ofOne)
    {
        using var factory = NewFactory();
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        var city = NewCity(world);
        var person = world.Npcs[0].Id;
        Tell(new Fact(world.NextFactIdAndAdvance(), 9, kind, [], city.Id, 0.9, $"{milestone}|{city.Id.Value}|37|1|9"));
        Tell(new Fact(world.NextFactIdAndAdvance(), 10, kind, [person], city.Id, 0.9, $"{person.Value}|x|{city.Id.Value}"));

        string body = await factory.CreateClient().GetStringAsync($"/cities/{city.Id.Value}/trajectory");

        Assert.Equal([ofTheYear, ofOne], JsonNode.Parse(body)!["tales"]!.AsArray().Select(t => t!["text"]!.GetValue<string>()));
        Assert.DoesNotContain("37", string.Concat(JsonNode.Parse(body)!["tales"]!.AsArray().Select(t => t!["text"]!.GetValue<string>())));

        void Tell(Fact fact)
        {
            world.AddFact(fact);
            CanonSlotManager.Admit(city, new ReportState(world.NextReportIdAndAdvance(), fact.Id, city.Id, TransmissionMediumType.OralTradition, 0, 0.9, fact.Tick, fact.Tick), world.HistoryRules, fact.Tick);
        }
    }

    /// <summary>A causa já foi gravada, não é marco, e só o que ainda espera na memória aponta para ela, passando por outro que também espera.</summary>
    [Fact]
    public async Task What_still_waits_in_memory_keeps_its_saved_causes_and_saving_changes_nothing()
    {
        using var factory = NewFactory();
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        var library = factory.Services.GetRequiredService<SavedWorldLibrary>();
        var sink = factory.Services.GetRequiredService<BufferingWorldEventSink>();
        var city = NewCity(world);
        sink.Record(new WorldEvent(7, WorldEventKind.WorkplaceBankrupt, "1|7|0", 900_001, null, "BankruptcySystem"));
        sink.Record(new WorldEvent(8, WorldEventKind.Fired, "7|1", 900_002, 900_001, "EmploymentSystem"));
        library.SaveNow(world);
        sink.Record(new WorldEvent(9, WorldEventKind.RentUnpaid, "1|1|5", 900_003, 900_002, "careers"));
        sink.Record(new WorldEvent(9, WorldEventKind.Starvation, $"7|fome|{city.Id.Value}", 900_004, 900_003, "NpcDeath"));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, Token);
        async Task<JsonNode> Famine() => JsonNode.Parse(await client.GetStringAsync($"/cities/{city.Id.Value}/trajectory?view=truth"))!["milestones"]!.AsArray()
            .Single(m => (string?)m!["kind"] == "famine")!;

        var waiting = await Famine();
        Assert.Equal([900_003L, 900_002L, 900_001L], waiting["causes"]!.AsArray().Select(c => (long)c!["eventId"]!));
        Assert.True((bool)waiting["chainComplete"]!);
        Assert.Equal(LivingEventPresentationCatalog.Describe(WorldEventKind.RentUnpaid), (string?)waiting["causes"]![0]!["text"]); // frase de quem joga, não o nome interno
        library.SaveNow(world);
        Assert.Equal(waiting.ToJsonString(), (await Famine()).ToJsonString());
    }

    [Fact]
    public async Task A_city_absorbed_by_another_still_answers_with_its_real_legacy_and_the_names_of_the_others()
    {
        using var factory = NewFactory();
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        var heir = NewCity(world, name: "Herdeira");
        world.Npcs[0].JoinCity(heir.Id);
        var city = NewCity(world, heir.Id);
        var daughter = NewCity(world, city.Id, "Filha");
        world.AddTechnology(new Domain.Emergence.Technology(world.Npcs[0].Culture, "mobility", new Domain.Emergence.TechnologyVector([4, 2]), 5, city.Id, null, [city.Id, heir.Id]));
        world.MergeCityInto(city, heir);
        factory.Services.GetRequiredService<BufferingWorldEventSink>().Record(new WorldEvent(9, WorldEventKind.CityMerged, $"{city.Id.Value}|{heir.Id.Value}", 900_001, null, "x"));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, Token);

        var truth = JsonNode.Parse(await client.GetStringAsync($"/cities/{city.Id.Value}/trajectory?view=truth"))!;

        Assert.Equal((heir.Id.Value, daughter.Id.Value), ((Guid)truth["legacy"]!["heir"]!, (Guid)truth["legacy"]!["daughters"]![0]!["city"]!));
        Assert.Equal([heir.Id.Value], truth["legacy"]!["technologies"]![0]!["usedBy"]!.AsArray().Select(c => (Guid)c!));
        Assert.Equal(new[] { heir, daughter }.OrderBy(c => c.Id.Value).Select(c => (c.Id.Value, c.Name)), truth["cities"]!.AsArray().Select(c => ((Guid)c!["id"]!, (string)c["name"]!)));
        Assert.Null(JsonNode.Parse(await client.GetStringAsync($"/cities/{heir.Id.Value}/trajectory?view=truth"))!["legacy"]);
        Assert.Equal(["daughters", "endedAtMs", "founderDescendants", "heir", "technologies"], truth["legacy"]!.AsObject().Select(k => k.Key).Order()); // os campos do contrato
    }

    [Fact]
    public async Task Truth_needs_the_engine_scope_and_bad_requests_are_told_apart()
    {
        using var factory = NewFactory();
        var city = NewCity(factory.Services.GetRequiredService<WorldHost>().Current);
        var client = factory.CreateClient();
        Someone(factory).Incarnate("alan"); // alguém joga neste mundo: sem a credencial não há verdade
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/cities/{city.Id.Value}/trajectory?view=truth")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/cities/{city.Id.Value}/trajectory?view=tudo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/cities/{Guid.NewGuid()}/trajectory")).StatusCode);
        client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, Token);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/cities/{Guid.NewGuid()}/trajectory?view=truth")).StatusCode);
    }

    [Fact]
    public async Task Whoever_reads_the_truth_of_a_city_stays_in_the_audit_and_whoever_reads_the_tales_does_not()
    {
        using var factory = NewFactory();
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        var city = NewCity(world);
        var client = factory.CreateClient();
        string truth = $"/cities/{city.Id.Value}/trajectory?view=truth";
        var player = Someone(factory);
        player.Incarnate("alan");
        await client.GetAsync(truth); // sem credencial, num mundo com jogador
        player.ReleaseController();
        await client.GetAsync($"/cities/{city.Id.Value}/trajectory");
        client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, Token);
        await client.GetAsync($"/cities/{Guid.NewGuid()}/trajectory?view=truth"); // não leu nada
        client.DefaultRequestHeaders.Add(AdminEndpoints.ActorHeader, " ana ");
        int read = JsonNode.Parse(await client.GetStringAsync(truth))!["milestones"]!.AsArray().Count;
        client.DefaultRequestHeaders.Remove(AdminEndpoints.ActorHeader);
        await client.GetStringAsync(truth);

        using var scope = factory.Services.CreateScope();
        var entries = scope.ServiceProvider.GetRequiredService<AdminAuditStore>().Read(BranchId.Root, 0).Where(a => a.Action == CityTrajectoryEndpoints.AuditAction);
        string target = city.Id.Value.ToString();
        Assert.Equal([("ana", target, $"hits={read}"), (CityTrajectoryEndpoints.UnnamedReader, target, $"hits={read}")], entries.Select(a => (a.Actor, a.Target, a.Detail)));
        Assert.All(entries, a => Assert.Equal(world.CurrentDate.TotalHours, a.Tick));
    }

    private static Domain.Population.Npc Someone(WebApplicationFactory<Program> factory) =>
        factory.Services.GetRequiredService<WorldHost>().Current.Npcs.First(n => n.IsAlive);

    /// <summary>#1196: quem só assiste lê a verdade de um mundo que ninguém joga. Quem conduz alguém não a lê, nem logo depois de largar o corpo, nem dizendo que assiste.</summary>
    [Fact]
    public async Task Whoever_only_watches_reads_the_truth_and_whoever_plays_does_not()
    {
        using var factory = NewFactory();
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        var city = NewCity(world);
        var client = factory.CreateClient();
        string[] truths = [$"/cities/{city.Id.Value}/trajectory?view=truth", $"/cities/{city.Id.Value}/indicators/history"];
        async Task All(HttpStatusCode expected, string why)
        {
            foreach (string truth in truths) Assert.True(expected == (await client.GetAsync(truth)).StatusCode, $"{why}: {truth}");
        }

        await All(HttpStatusCode.OK, "ninguém joga");
        using (var scope = factory.Services.CreateScope())
            Assert.All(scope.ServiceProvider.GetRequiredService<AdminAuditStore>().Read(BranchId.Root, 0).TakeLast(2), a => Assert.Equal(CityTrajectoryEndpoints.Spectator, a.Actor));

        var body = Someone(factory);
        body.Incarnate("alan");
        await All(HttpStatusCode.Forbidden, "alguém conduz uma pessoa");
        body.ReleaseController();
        var log = factory.Services.GetRequiredService<PlayerCommandGateway>().Log;
        log.BeforeCommand(factory.Services.GetRequiredService<SavedWorldLibrary>().CurrentId.ToString("D"), world);
        log.Append(new PlayerCommandRecord(world.CurrentDate.TotalMilliseconds, 0, "alan", PlayerCommandKind.Logout, body.Id.Value));
        await All(HttpStatusCode.Forbidden, "acabou de largar o corpo");
        client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, Token);
        await All(HttpStatusCode.OK, "a credencial vale sempre");
        client.DefaultRequestHeaders.Remove(HistoryEndpoints.ScopeHeader);
        world.CurrentDate = world.CurrentDate.AddHours(CityTrajectoryEndpoints.SpectatorWaitDays * world.Calendar.HoursPerDay);
        await All(HttpStatusCode.OK, "ninguém joga há um mês do mundo");
    }

    /// <summary>#1194: enquanto se lê um registro grande, o mundo anda: quem quer a trava espera pouco, e o que ele grava não entra na leitura. Trocado o mundo no meio,
    /// quem pediu ouve isso em vez de receber dois mundos misturados, e o arquivo em leitura não se apaga. <c>LW_EVENTS</c> muda o tamanho do registro.</summary>
    [Fact]
    public async Task The_world_goes_on_while_a_long_log_is_read()
    {
        string directory = Directory.CreateTempSubdirectory("lw-1194").FullName;
        try
        {
            using var factory = NewFactory().WithWebHostBuilder(b => 
            {
                b.UseSetting("ConnectionStrings:World", $"Data Source={Path.Combine(directory, "legacy.db")};Pooling=False");
                b.UseSetting("WorldsDirectory", Path.Combine(directory, "worlds"));
            });
            var host = factory.Services.GetRequiredService<WorldHost>();
            var library = factory.Services.GetRequiredService<SavedWorldLibrary>();
            var sink = factory.Services.GetRequiredService<BufferingWorldEventSink>();
            var world = host.Current;
            var city = NewCity(world);
            library.SaveNow(world);
            int events = int.TryParse(Environment.GetEnvironmentVariable("LW_EVENTS"), out int asked) ? asked : 100_000;
            Fill(Path.Combine(directory, "worlds", $"{library.CurrentId:D}.db"), events, city.Id);
            var client = factory.CreateClient();
            client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, Token);
            string truth = $"/cities/{city.Id.Value}/trajectory?view=truth";
            await client.GetAsync(truth); // o primeiro pedido paga a subida do servidor

            var asking = Task.Run(() => client.GetStringAsync(truth));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double worst = 0;
            int turns = 0;
            for (; !asking.IsCompleted; turns++)
            {
                double before = clock.Elapsed.TotalMilliseconds;
                lock (library.Gate) worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds - before);
                Thread.Sleep(1);
            }
            string said = await asking;
            if (Environment.GetEnvironmentVariable("LW_EVENTS_OUT") is { Length: > 0 } path)
                File.AppendAllText(path, $"{events} eventos: leitura {clock.ElapsedMilliseconds} ms, pior espera pela trava {worst:F1} ms em {turns} voltas\n");
            Assert.Contains("famine", said);
            Assert.True(turns > 3, "a trava ficou presa durante a leitura");

            using (var reading = library.ReadEvents(SocietyMilestones.EventKinds))
            {
                sink.Record(new WorldEvent(world.CurrentDate.TotalHours, WorldEventKind.Starvation, $"7|fome|{city.Id.Value}", 9_900_001, null, "NpcDeath"));
                library.SaveNow(world); // o mundo grava no meio da leitura
                Assert.Equal(StatusCodes.Status409Conflict, library.Delete(library.CurrentId));
                Assert.DoesNotContain(reading.Events(), e => e.EventId == 9_900_001);
            }
            Assert.Contains(library.EventsWithCauses(SocietyMilestones.EventKinds), e => e.EventId == 9_900_001);

            var late = Task.Run(() => client.GetAsync(truth));
            Assert.True(SpinWait.SpinUntil(() => library.Reading > 0, TimeSpan.FromSeconds(20)));
            lock (library.Gate) host.Replace(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)), host.Clock);
            Assert.Equal(HttpStatusCode.Conflict, (await late).StatusCode);
        }
        finally { Directory.Delete(directory, recursive: true); }

        static void Fill(string file, int events, CityId city)
        {
            using var other = new SqliteConnection($"Data Source={file};Pooling=False");
            other.Open();
            using var command = other.CreateCommand();
            command.CommandText = $"""
                WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {events})
                INSERT INTO EventLog (BranchId, Tick, Sequence, Kind, Payload, EventId, CauseEventId, SourceSystem)
                SELECT 0, 0, 1000000 + i, CASE i % 10 WHEN 0 THEN 'Starvation' ELSE 'Trade' END, (i % 90) || '|fome|' || CASE i % 500 WHEN 0 THEN '{city.Value}' ELSE '{Guid.NewGuid()}' END, 1000000 + i, NULL, 'NpcDeath' FROM n
                """;
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Ninguém lê a verdade sem ficar registrado: se a auditoria não grava, a resposta não sai, e o mundo não fica preso.</summary>
    [Fact]
    public async Task When_the_audit_cannot_be_written_the_truth_is_not_told_and_the_tales_still_are()
    {
        using var factory = NewFactory();
        var city = NewCity(factory.Services.GetRequiredService<WorldHost>().Current);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, Token);
        using (var scope = factory.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<WorldDbContext>().Database.ExecuteSqlRaw("ALTER TABLE AdminAudit RENAME TO Broken");

        var truth = await client.GetAsync($"/cities/{city.Id.Value}/trajectory?view=truth");
        Assert.Equal(HttpStatusCode.InternalServerError, truth.StatusCode);
        Assert.DoesNotContain("milestones", await truth.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/cities/{city.Id.Value}/trajectory")).StatusCode);
    }

    /// <summary>O tick muda o mundo com a trava na mão: quem lê espera por ela já para achar a cidade, e não só para ler o log.</summary>
    [Theory]
    [InlineData("belief")]
    [InlineData("truth")]
    public async Task Both_views_wait_for_the_tick_before_looking_at_the_world(string view)
    {
        using var factory = NewFactory();
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, Token);
        await client.GetAsync($"/cities/{Guid.NewGuid()}/trajectory?view={view}"); // o primeiro pedido paga a subida do servidor
        Task<HttpResponseMessage> asking;
        lock (factory.Services.GetRequiredService<SavedWorldLibrary>().Gate)
        {
            var next = world.NextCityId();
            asking = Task.Run(() => client.GetAsync($"/cities/{next.Value}/trajectory?view={view}"));
            Assert.False(SpinWait.SpinUntil(() => asking.IsCompleted, TimeSpan.FromSeconds(1)), "respondeu com o mundo no meio de um tick");
            world.AddCity(new City(next, new CellCoord(2, 2), 0, null, AggregatePopulationPool.Empty));
        }
        Assert.Equal(HttpStatusCode.OK, (await asking).StatusCode);
    }

    [Fact]
    public void The_log_reader_brings_the_wanted_kinds_and_their_causes_up_to_the_depth_and_nothing_else()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        WorldEvent Event(long id, WorldEventKind kind, long? cause) => new(id, kind, $"p{id}", id, cause, "s");
        repository.SaveSnapshotWithEvents(BranchId.Root, 10, "", "", "",
        [
            Event(1, WorldEventKind.Birth, null), Event(2, WorldEventKind.Birth, 1), Event(3, WorldEventKind.Fired, 2),
            Event(4, WorldEventKind.Starvation, 3), Event(5, WorldEventKind.Starvation, null), Event(6, WorldEventKind.Fired, 1),
            Event(7, WorldEventKind.Starvation, 5), // a causa também é do tipo pedido: vem uma vez só
        ]);

        IEnumerable<(long?, string)> Read(int depth) =>
            repository.LoadEventsWithCauses(BranchId.Root, [nameof(WorldEventKind.Starvation)], depth).Select(e => (e.EventId, e.Kind));

        Assert.Equal([(4, "Starvation"), (5, "Starvation"), (7, "Starvation")], Read(0));
        Assert.Equal([(3, "Fired"), (4, "Starvation"), (5, "Starvation"), (7, "Starvation")], Read(1));
        Assert.Equal([(1, "Birth"), (2, "Birth"), (3, "Fired"), (4, "Starvation"), (5, "Starvation"), (7, "Starvation")], Read(9));
        Assert.Empty(repository.LoadEventsWithCauses(new BranchId(7), [nameof(WorldEventKind.Starvation)], 9));
    }
}
