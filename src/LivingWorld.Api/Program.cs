using LivingWorld.Api.Admin;
using LivingWorld.Api.Authoring;
using LivingWorld.Api.Conversation;
using LivingWorld.Api.Cosmos;
using LivingWorld.Api.Multiverse;
using LivingWorld.Api.Narrative;
using LivingWorld.Api.NpcDirectory;
using LivingWorld.Api.Observation;
using LivingWorld.Api.Periods;
using LivingWorld.Api.Players;
using LivingWorld.Api.Realtime;
using LivingWorld.Api.Sandbox;
using LivingWorld.Api.Simulation;
using LivingWorld.Api.Trade;
using LivingWorld.Api.Treasury;
using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.Watchlist;
using LivingWorld.Api.World;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Authoring;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Simulation.Scenarios;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Documento OpenAPI (/openapi/v1.json) — contrato para clientes externos (Godot).
// ADR-0050 (AD-197b): contrato v2, campos de tempo em milissegundos (LivingWorld.Api.Realtime.WireMillis); o v1 não é mantido.
builder.Services.AddOpenApi("v2");
builder.Services.ConfigureHttpJsonOptions(o => LivingWorld.Api.Realtime.WireMillis.Apply(o.SerializerOptions));

// Testes continuam isolados em memória quando não configuram conexão. O app iniciado por
// run.cmd injeta um SQLite em disco, portanto o último mundo sobrevive ao restart da API.
var worldConnectionString = builder.Configuration.GetConnectionString("World") ?? "Data Source=:memory:";
// Host canônico compartilhado: o mundo mais recente de um IWorldRepository real; sem nenhum (primeiro start), o cenário default já gravado.
// #326 (ADR-0061): cada contexto abre a sua conexão (WAL no arquivo); nunca uma SqliteConnection dividida entre requisições.
// #1437: um arquivo que não abre não impede a API de ligar (HostStore, SavedWorldLibrary.Initialize).
var worldSink = new BufferingWorldEventSink();
var worldStore = HostStore.Open(worldConnectionString, worldSink);
var worldDatabase = worldStore.Database;
var worldDataSource = worldStore.DataSource;

// Sessões e crônicas vivem em memória, mas a instância consultada pelos endpoints precisa ser
// a mesma dirigida pelo relógio para eventos agendados e publicações ficarem observáveis.
var sessions = new ConversationSessionStore();
var chronicles = new ChronicleGenerationSystem();

var worldsDirectory = worldDataSource is (":memory:" or "") ? null :
    builder.Configuration["WorldsDirectory"] ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(worldDataSource))!, "worlds");
// #106: os pacotes do jogador, um por subpasta, ao lado do banco
var packLibrary = new LivingWorld.Api.Packs.PackLibrary(builder.Configuration["PacksDirectory"]
    ?? (worldDataSource is (":memory:" or "") ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(worldDataSource))!, "packs")));
var savedWorlds = new SavedWorldLibrary(worldsDirectory, worldSink);
savedWorlds.ReportLoose(worldStore.Problems);
var world = savedWorlds.Initialize(worldStore.World, worldStore.Refused ? null : worldStore.Repository);

// Snapshot extraordinário ligado precisa reconstruir o mesmo registro seletivo; o relógio
// não pode ser composto antes de sabermos qual mundo persistido foi carregado.
var worldClock = new WorldClock(
    ScenarioRunner.DefaultSystems(
        conversationSessions: sessions, chronicles: chronicles, extraordinary: world.Extraordinary),
    sink: worldSink);

// Feature ad-hoc "criar mundo": wrapper mutável — antes dele `world` era capturado por
// closure em vários lugares (gateway realtime, endpoints de conversa/narrativa, GET /npcs/{id})
// e nada no processo conseguia trocar de instância em runtime. Troca real acontece em
// `WorldCreateEndpoints` via `host.Replace`.
var worldHost = new WorldHost(world, worldClock);
worldHost.Replaced = sessions.EndAll; // #690: ninguém segue conversando com quem ficou no outro mundo

// SimulationHost fica pronto no DI para pausa/velocidade/avanço e para o gateway realtime —
// este host ainda não ticka automaticamente (decisão explícita: troca a origem do mundo por
// persistência real primeiro, tick em tempo real fica para depois).
var simulationHost = new SimulationHost(worldHost)
{
    // AD-197c: LW_AD197C=off desliga o ritmo automático (o Δ é o que o admin pede, como na AD-197b) e o pulo de tempo do jogador
    AutoRhythm = builder.Configuration["LW_AD197C"] != "off",
    WaitsAtMenu = builder.Configuration["LW_WAITS_AT_MENU"] == "true", // ADR-0050 (adendo): o jogo liga o servidor e abre no menu
};
simulationHost.Empty();

// Gateway realtime lê o mesmo relógio do host canônico acima — nunca dirige tick nem escreve
// no mundo (Publish só é chamado pelos projectors futuros com o resultado de uma leitura já
// feita).
var realtimeGateway = new RealtimeGateway(() => worldHost.Current.CurrentDate.TotalHours);

// Registrados no DI (em vez de campos `static` em `Program`) para que cada instância de
// `WebApplicationFactory<Program>` (uma por classe de teste) tenha seu próprio `world`/
// `sessions` isolado — campos `static` eram compartilhados entre TODAS as factories do
// processo e colidiam quando classes de teste rodavam em paralelo (xUnit default).
builder.Services.AddSingleton(worldHost);
// Transient (não singleton fixo): lê `host.Current` a cada resolução, então reflete qualquer
// troca feita por `POST /worlds/create` sem precisar reiniciar o processo. Transient (não
// Scoped) porque alguns testes resolvem direto de `factory.Services` (root provider), que não
// consegue instanciar um serviço Scoped fora de um scope.
builder.Services.AddTransient(sp => sp.GetRequiredService<WorldHost>().Current);
builder.Services.AddSingleton(savedWorlds);
builder.Services.AddSingleton(packLibrary);
builder.Services.AddTransient<IWorldRepository>(_ => savedWorlds.Repository);
builder.Services.AddTransient(_ => savedWorlds.Runner);
builder.Services.AddTransient(_ => worldHost.Clock);
builder.Services.AddSingleton(worldSink);
builder.Services.AddSingleton(new WorldAuthoringService(worldSink));
var playerService = new LivingWorld.Simulation.Players.PlayerService(worldSink);
builder.Services.AddSingleton(playerService);
// ADR-0048 (AD-197a): sessão do jogador por token do hospedeiro (quando ela é exigida: PlayerAuthPolicy, AD-197e)
var playerTokens = new LivingWorld.Api.Players.PlayerSessionTokens(TimeProvider.System);
var playerLog = new LivingWorld.Api.Players.PlayerLogStore(savedWorlds.WorldsDirectory);
var playerGateway = new LivingWorld.Api.Players.PlayerCommandGateway(
    worldHost, simulationHost, playerService, savedWorlds, playerLog, sessions);
builder.Services.AddSingleton(playerTokens);
builder.Services.AddSingleton(playerGateway);
builder.Services.AddSingleton(simulationHost);
builder.Services.AddSingleton(realtimeGateway);
builder.Services.AddSingleton(sessions);
builder.Services.AddSingleton(chronicles);

// Registrado sempre (resolvível/testável direto via TickLoopService), mas só roda sozinho
// como IHostedService com TICK_LOOP_ENABLED=true — desabilitado por default pra nenhuma
// WebApplicationFactory de teste existente ganhar um mundo mudando sozinho embaixo dela (mesmo
// motivo documentado em WorldHost/Program.cs:71-74).
builder.Services.AddSingleton<LivingWorld.Api.Visual.Observable.PresentationNameResolver>(); // AD-170: nomes do período, uma vez por período
builder.Services.AddSingleton<TickLoopService>();
builder.Services.AddSingleton(builder.Configuration.GetSection("Advance").Get<LivingWorld.Api.Advance.AdvanceOptions>() ?? new LivingWorld.Api.Advance.AdvanceOptions()); // #1466
builder.Services.AddSingleton<LivingWorld.Api.Advance.AdvanceService>();
builder.Services.AddSingleton(builder.Configuration.GetSection("LongRun").Get<LongRunOptions>() ?? new LongRunOptions()); // #1466
// Heartbeat das fontes de observação no relógio do sistema; o teste troca por um relógio manual (sem espera de parede).
builder.Services.AddSingleton(sp => new ObservationHeartbeat(
    TimeProvider.System, TimeSpan.FromSeconds(sp.GetRequiredService<IConfiguration>().GetValue("Observation:HeartbeatTimeoutSeconds", 30))));
if (builder.Configuration["TICK_LOOP_ENABLED"] == "true")
    builder.Services.AddHostedService(sp => sp.GetRequiredService<TickLoopService>());
// #432: ligada pelo jogo exportado, a API para sozinha (salvando) se o jogo sumir sem desligá-la
if (int.TryParse(builder.Configuration["LW_OWNER_PID"], out int ownerPid) && ownerPid > 0)
    builder.Services.AddHostedService(sp => new LivingWorld.Api.World.OwnerProcessWatch(ownerPid,
        LivingWorld.Api.World.OwnerProcessWatch.IsAlive, sp.GetRequiredService<IHostApplicationLifetime>(), TimeSpan.FromSeconds(2)));

builder.Services.AddDbContext<WorldDbContext>(worldDatabase.Configure);
builder.Services.AddScoped<IPeriodTemplateRepository, SqlitePeriodTemplateRepository>();
builder.Services.AddScoped<AdminAuditStore>();

// #351 (WorldShutdown): ao parar, depois de todo serviço parado, salva o mundo e só então fecha todo banco que o host abriu. A
// biblioteca entra no DI como instância e o contêiner não descarta o que não criou: sem isto o arquivo de cada mundo salvo seguia
// aberto (no Windows, preso) até o processo sair.
builder.Services.AddHostedService(sp => new WorldShutdown(() =>
{
    try
    {
        playerGateway.Log.Settle();
        try { savedWorlds.Closing?.Invoke(); }
        catch (Exception error) { sp.GetRequiredService<ILogger<WorldShutdown>>().LogError(error, "O que estava em curso não acabou; fica para a próxima abertura"); }
        savedWorlds.Close(worldHost.Current, error => sp.GetRequiredService<ILogger<WorldShutdown>>()
            .LogError(error, "O save do dia não entrou no banco; tentando o save final"));
    }
    finally
    {
        worldStore.Context.Dispose();
        worldDatabase.Dispose();
    }
}, sp.GetRequiredService<ILogger<WorldShutdown>>()));

var app = builder.Build();
savedWorlds.Log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger<SavedWorldLibrary>();
foreach (var (file, error, _) in worldStore.Problems) app.Logger.LogError(error, "O banco {File} ou o mundo dele não abre; o arquivo fica como está", file);
packLibrary.Log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger<LivingWorld.Api.Packs.PackLibrary>();
playerGateway.Names = app.Services.GetRequiredService<LivingWorld.Api.Visual.Observable.PresentationNameResolver>(); // AD-197q
savedWorlds.Warming = world => Parallel.Invoke(() => playerGateway.Names.For(world), () => LivingWorld.Simulation.Objects.WorldWarmup.Run(world)); // #1585: os nomes do período levam segundos para conferir
playerGateway.ChosenLife = world => // #1442: a vida do Modo carreira é personagem de quem a joga, também no mundo salvo antes
{
    if (string.IsNullOrEmpty(world.PeriodId)) return [];
    using var scope = app.Services.CreateScope();
    return scope.ServiceProvider.GetRequiredService<IPeriodTemplateRepository>().FindLatestVersion(world.PeriodId) is { } period && PeriodCards.IsCareer(period.PayloadJson)
        ? CareerLives.LivesIn(world, period.PayloadJson, savedWorlds.LifeIdOf(savedWorlds.CurrentId)) : [];
};
// #542 (AD-382): processo novo, ninguém conectado: o corpo que o save trouxe conduzido sai pela regra da saída (sem jogador fantasma)
playerGateway.ReleaseBodiesOnOpen();

// UX pass 3: repositório de períodos começa vazio em todo processo novo — sem isso, o wizard de
// "criar mundo" não teria nenhum template real pra oferecer (ver DefaultPeriodSeeder.cs).
using (var seedScope = app.Services.CreateScope())
    DefaultPeriodSeeder.SeedIfEmpty(seedScope.ServiceProvider.GetRequiredService<IPeriodTemplateRepository>(), packLibrary, app.Logger);

// #271: todo pedido de jogador (a rota traz o id local ou o token a sessão) conta como sinal de vida; o prazo e a soltura são do laço (TickLoopService)
app.Use(async (http, next) =>
{
    var path = http.Request.Path;
    if (path.StartsWithSegments("/players", out var rest) && rest.HasValue)
    {
        string? who = playerTokens.PlayerOf(LivingWorld.Api.Players.PlayerEndpoints.BearerOf(http));
        if (who is null && rest.Value!.Split('/', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } parts && !long.TryParse(parts[0], out _) && parts[0] is not ("ws" or "origins"))
            who = parts[0];
        if (who is not null) playerGateway.Presence.Touch(who);
    }
    await next();
});

app.MapOpenApi();

app.MapGet("/", () => "Hello World!");

var playerPolicy = new LivingWorld.Api.Players.PlayerAuthPolicy( // AD-197e: token obrigatório quando o servidor escuta fora de loopback (público); PLAYER_AUTH=required|local força um ou outro
    builder.Configuration["PLAYER_AUTH"], app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>());

// Calendário do cenário: o cliente não assume mais dia de 24 h nem mês de 30 dias (godot-server-deltas, contrato congelado).
// Identidade do mundo em andamento: o cliente descobre o período (nomes de catálogo) e os rótulos dos eixos de tecnologia sem
// depender de ter criado o mundo nesta sessão (ADR-0027). `periodId` vazio = mundo criado sem informar o período.
app.MapGet("/world/info", (LivingWorld.Api.Visual.Observable.PresentationNameResolver resolver, HttpContext http, string? playerId) =>
{
    var world = worldHost.Current;
    return Results.Ok(new
    {
        worldId = savedWorlds.CurrentId, // #1447: cada linha do tempo é um mundo com o próprio número; #1369: e o cliente guarda por ele o filme que já passou
        name = world.Name,
        periodId = world.PeriodId,
        packs = world.Packs ?? [], // #106: os pacotes que entraram na criação
        veil = LivingWorld.Simulation.Extraordinary.Study.StudyVeil.Any(world) ? true : (bool?)null, // #1371: há lugar que nem todos acham: o cliente diz com que corpo olha
        own = playerId is not null && LivingWorld.Api.Players.PlayerEndpoints.Identify(http, playerTokens, playerPolicy.Required, playerId) is null ? playerGateway.OwnOf(playerId) : null, // #1442: o personagem de quem pergunta, também o que espera fora do mundo
        names = resolver.OwnNames(world), // #732: os nomes que o cenário deste mundo soma aos do período, e o da habilidade de obra (#205); nulo sem diferença
        technologyAxes = Array.Empty<string>(), // #175: obsoleto: os eixos saíram com a tecnologia antiga; fica, vazio, para não quebrar quem lê
        // ADR-0052: a escala do mundo (metros por célula e as medidas de prédio que o cliente desenha)
        scale = new
        {
            cellMeters = LivingWorld.Domain.Geography.WorldScale.CellMeters,
            floorMeters = LivingWorld.Domain.Geography.WorldScale.FloorMeters,
            doorMeters = LivingWorld.Domain.Geography.WorldScale.DoorMeters,
            doorWidthMeters = LivingWorld.Domain.Geography.WorldScale.DoorWidthMeters,
            windowSillMeters = LivingWorld.Domain.Geography.WorldScale.WindowSillMeters,
            windowMeters = LivingWorld.Domain.Geography.WorldScale.WindowMeters,
            // #214: a altura de cada árvore pela espécie e pela idade (o cliente faz a mesma conta com o sorteio da célula)
            trees = new
            {
                youngShare = LivingWorld.Domain.Geography.TreeGrowthRules.Default.YoungShare,
                oldYears = LivingWorld.Domain.Geography.TreeGrowthRules.Default.OldYears,
                // #639 (AD-411): o raio da copa pela altura (folhosa e conífera): o cliente desenha a copa com a largura que o motor usa
                broadleafSpread = LivingWorld.Domain.Geography.TreeGrowthRules.Default.BroadleafCrownSpread,
                coniferSpread = LivingWorld.Domain.Geography.TreeGrowthRules.Default.ConiferCrownSpread,
                species = LivingWorld.Domain.Geography.TreeGrowthRules.Default.Species.Select(s => new
                {
                    id = s.Id,
                    adultMinMeters = s.AdultMinMeters,
                    adultMaxMeters = s.AdultMaxMeters,
                    adultYears = s.AdultYears,
                    trunkFraction = s.TrunkFraction,
                    conifer = s.Conifer,
                    weight = s.Weight,
                }).ToList(),
            },
        },
        nature = LivingWorld.Api.World.NatureView.Of(world), // #1427: que cara têm os bichos e a flora de chão deste mundo
    });
}).WithDescription("`technologyAxes` está obsoleto: vem sempre vazio desde a #175 e só fica para não quebrar quem o lê.");

// #243: as árvores cortadas (em parte ou até o toco), com a madeira de cada uma: o cliente desenha o estado do motor
app.MapGet("/world/trees", (HttpContext http) => LivingWorld.Api.World.SameAnswer.Of(http, playerGateway.Trees()));

// #308 (ADR-0072): o relevo e o subsolo do mapa (alturas, rocha à mostra, grutas), as minas abertas e o corte do chão de uma célula
LivingWorld.Api.World.ReliefEndpoints.MapReliefEndpoints(app, worldHost, savedWorlds.Gate,
    app.Services.GetRequiredService<LivingWorld.Api.Visual.Observable.PresentationNameResolver>());

// #1600: o retrato simples de todas as cidades, para vê-las de longe; quem diz as versões que já tem só recebe de novo a cidade que mudou
app.MapGet("/world/far-cities", (string? known, long? playerNpcId, LivingWorld.Api.Visual.Observable.PresentationNameResolver names) =>
    Results.Ok(LivingWorld.Api.Visual.Far.FarCities.Of(worldHost, savedWorlds.Gate, names, LivingWorld.Api.Visual.Far.FarCities.Known(known), playerNpcId)));

app.MapGet("/world/calendar", () =>
{
    var calendar = worldHost.Current.CurrentDate.Calendar;
    return Results.Ok(new
    {
        hoursPerDay = calendar.HoursPerDay,
        daysPerMonth = calendar.DaysPerMonth,
        monthsPerYear = calendar.MonthsPerYear,
        hoursPerMonth = calendar.HoursPerMonth,
        hoursPerYear = calendar.HoursPerYear,
    });
});

app.MapGet("/npcs/{id:long}", (long id, LivingWorld.Api.Visual.Observable.PresentationNameResolver names) =>
{
    lock (savedWorlds.Gate) // #921: com o mundo parado, como o laço de tick
    {
        var result = NpcInspectionQuery.Inspect(worldHost.Current, new NpcId(id));
        return result.IsSuccess ? Results.Ok(LivingWorld.Api.Visual.Observable.EntityInspectionQuery.Named(result.Value!, names.For(worldHost.Current))) : Results.NotFound();
    }
});

// Comando explícito e nomeado — o GET acima nunca materializa; quem precisa do detalhe
// completo de um id ainda anônimo no pool agregado chama esta rota de propósito.
app.MapPost("/npcs/{id:long}/materialize", (long id, LivingWorld.Api.Visual.Observable.PresentationNameResolver names) =>
{
    lock (savedWorlds.Gate) // #921: com o mundo parado, como o laço de tick
    {
        var result = NpcInspectionQuery.MaterializeAndInspect(worldHost.Current, new NpcId(id));
        return result.IsSuccess ? Results.Ok(LivingWorld.Api.Visual.Observable.EntityInspectionQuery.Named(result.Value!, names.For(worldHost.Current))) : Results.NotFound();
    }
});

// #1458: o jogador que abriu este servidor fala com os moradores pelo Claude com a conta dele (ligada pela tela, chave no cofre do sistema); os
// outros, e quem não ligou nenhuma, pelo provedor de LLM_PROVIDER: "rules" sem valor (#237), "ollama" a LLM local, "fake" o eco dos testes.
var llm = LlmProviderFactory.Create(app.Configuration, app.Logger);
var claudeAccount = app.Services.GetService<LivingWorld.AI.ClaudeAccount>() // os testes registram uma, com a API falsa
    ?? LlmProviderFactory.Account(app.Configuration, app.Logger, HostStore.InMemory(worldDataSource) ? null : Path.GetDirectoryName(Path.GetFullPath(worldDataSource)));
var effects = new ConversationEffectsApplier();
var orchestrator = new ConversationOrchestrator(
    sessions, effects, llm.Provider,
    // União do vocabulário original (FakeLlmProvider) com o enum do schema Ollama — superset
    // nunca deixa passar uma emoção inválida, só evita rejeitar toda resposta real do Ollama
    // por causa de um vocabulário pensado só para o fake.
    knownEmotions: LlmProviderFactory.KnownEmotions,
    budgetPerInteraction: llm.Budget);
app.MapConversationEndpoints(worldHost, sessions, orchestrator, savedWorlds.Gate, llm.Name, claudeAccount, playerGateway, playerTokens, playerPolicy);
app.MapLlmStatusEndpoints(llm, claudeAccount);
// #207: a mente presa pensa com as frases do motor; uma LLM só reescreve a resposta dela à fala do jogador (o que sair do estado é recusado).
playerGateway.Mind.Provider = llm.Provider is LivingWorld.AI.RuleBasedLlmProvider ? null : llm.Provider;
playerGateway.Mind.ProviderName = llm.Name;
playerGateway.Mind.Emotions = LlmProviderFactory.KnownEmotions;
playerGateway.Mind.Budget = llm.Budget;
app.MapNarrativeEndpoints(worldHost, chronicles, savedWorlds.Gate, new ChronicleRetelling(claudeAccount));
app.MapHistoryEndpoints(worldHost, savedWorlds.Gate);
app.MapPeriodsEndpoints(packLibrary);
app.MapNameEndpoints(worldHost); // #61: como cada povo chama o que nasceu no mundo
app.MapWorldCatalogEndpoints(worldHost); // #96: o catálogo do mundo aberto, com os ofícios que nasceram nele
app.MapWorldStartEndpoints(packLibrary);
app.MapWorldCreateEndpoints(worldHost, savedWorlds, simulationHost, packLibrary, new HostedSystems(sessions, chronicles));
WorldClock ClockFor(WorldState restored) => new(
    ScenarioRunner.DefaultSystems(conversationSessions: sessions, chronicles: chronicles, extraordinary: restored.Extraordinary), sink: worldSink);
app.MapSavedWorldEndpoints(worldHost, savedWorlds, simulationHost, ClockFor);
// #690: linhas do tempo e universos (desligado sem o bloco `Multiverse` no cenário)
var multiverse = new MultiverseService(worldHost, savedWorlds, simulationHost, playerGateway, packLibrary,
    app.Services.GetRequiredService<LivingWorld.Api.Visual.Observable.PresentationNameResolver>(), ClockFor, app.Services.GetRequiredService<ILogger<MultiverseService>>());
app.MapMultiverseEndpoints(multiverse, worldHost, playerTokens, playerPolicy);
app.MapWorldPreviewEndpoints(packLibrary);
LivingWorld.Api.Packs.PacksEndpoints.MapPacksEndpoints(app, worldHost, packLibrary, savedWorlds.Gate);
LivingWorld.Api.Visual.Observable.PicturesEndpoint.MapPicturesEndpoint(app, worldHost, app.Services.GetRequiredService<LivingWorld.Api.Visual.Observable.PresentationNameResolver>(), savedWorlds.Gate); // #1371
LivingWorld.Api.Packs.PowerPrimitivesEndpoints.MapPowerPrimitivesEndpoints(app); // #64
var creatorTemplates = new LivingWorld.Api.Creator.CreatorTemplateLibrary(savedWorlds.WorldsDirectory);
LivingWorld.Api.Creator.CreatorTemplateEndpoints.MapCreatorTemplateEndpoints(app, creatorTemplates, playerPolicy); // #46
playerGateway.Catalog = new PowerCatalogService(packLibrary, creatorTemplates, playerPolicy, builder.Configuration["PLAYER_POWERS_MAX"]); // #1368
if (playerGateway.Catalog.ArrivalProblem(worldHost.Current) is { } powersMax) app.Logger.LogWarning("{Problem}", powersMax); // #1435
LivingWorld.Api.Creator.PowerMakerEndpoints.MapPowerMakerEndpoints(app, playerGateway.Catalog); // #1440
app.MapCultureTechnologyEndpoints(worldHost);
app.MapCultureEndpoints(worldHost); // #115
app.MapOrganizationEndpoints(worldHost); // #116
app.MapDesignEndpoints(worldHost);
LivingWorld.Api.Planet.PlanetEndpoints.MapPlanetEndpoints(app, worldHost); // #311, #312: o planeta vivo (contrato do #687)
LivingWorld.Api.Visual.Observable.EntityEndpoints.MapEntityEndpoints(app, worldHost, playerTokens, playerPolicy); // AD-170: ficha genérica por tipo
app.MapSimulationControlEndpoints();
app.MapRealtimeEndpoints();
app.MapActionLabelEndpoints();
app.MapNpcDirectoryEndpoints(worldHost);
app.MapTradeEndpoints(worldHost);
app.MapTreasuryEndpoints(worldHost);
LivingWorld.Api.Trajectory.CityTrajectoryEndpoints.MapCityTrajectoryEndpoints(app, worldHost, playerLog); // #125: a história de uma cidade
app.MapPlayerEndpoints(playerGateway, playerTokens, playerPolicy);
LivingWorld.Api.Advance.AdvanceEndpoints.MapAdvanceEndpoints(app, app.Services.GetRequiredService<LivingWorld.Api.Advance.AdvanceService>(), worldHost, playerTokens, playerPolicy); // #1466
LivingWorld.Api.Players.PlayerChannelEndpoints.MapPlayerChannelEndpoints(app, playerGateway, playerTokens, claudeAccount);
app.MapAuthoringEndpoints(playerGateway.Catalog);
app.MapWatchlistEndpoints(worldHost);
app.MapDecisionSandboxEndpoints(worldHost);
app.MapBrainEndpoints(worldHost); // AD-160b: ler o cérebro
app.MapCosmosEndpoints(worldHost); // #688: o universo do mundo (só com o bloco Cosmos)
app.MapVoyageEndpoints(worldHost); // #1179: as viagens a caminho, para quem administra
app.MapObservationScopeEndpoints(worldHost);
app.MapAdminDiseaseEndpoints(); // #166: soltar doença e o "e se" em cópia
app.MapAdminEndpoints(worldHost, simulationHost, chronicles, multiverse);
simulationHost.OnPauseExpired = pause =>
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AdminAuditStore>().Append(
        BranchId.Root, worldHost.Current.CurrentDate.TotalHours, "system", "world.pause-expired", "world",
        $"actor={pause.Actor};reason={pause.Reason};maxTicks={pause.MaxTicks}");
};

app.Run();

namespace LivingWorld.Api
{
    public partial class Program;
}
