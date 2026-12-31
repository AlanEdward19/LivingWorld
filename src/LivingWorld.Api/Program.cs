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
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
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
// #303: o segredo local do usuário (dotnet user-secrets, fora do repositório) vale em qualquer ambiente, não só em Development.
builder.Configuration.AddUserSecrets(typeof(Program).Assembly, optional: true);

// Documento OpenAPI (/openapi/v1.json) — contrato para clientes externos (Godot).
// ADR-0050 (AD-197b): contrato v2, campos de tempo em milissegundos (LivingWorld.Api.Realtime.WireMillis); o v1 não é mantido.
builder.Services.AddOpenApi("v2");
builder.Services.ConfigureHttpJsonOptions(o => LivingWorld.Api.Realtime.WireMillis.Apply(o.SerializerOptions));

// Testes continuam isolados em memória quando não configuram conexão. O app iniciado por
// run.cmd injeta um SQLite em disco, portanto o último mundo sobrevive ao restart da API.
var worldConnectionString = builder.Configuration.GetConnectionString("World") ?? "Data Source=:memory:";
// #326 (ADR-0061): cada contexto abre a sua conexão (WAL no arquivo); nunca uma SqliteConnection dividida entre requisições.
var worldDatabase = WorldDatabase.Open(worldConnectionString);
var worldDbOptions = worldDatabase.Options;
using (var migrationContext = new WorldDbContext(worldDbOptions))
    migrationContext.Database.Migrate();

// Host canônico compartilhado — resolve o mundo efêmero recriado a cada start carregando o
// snapshot mais recente de um IWorldRepository real; sem snapshot salvo ainda (primeiro
// start), cria o cenário default e já persiste, para o host nunca ficar sem lastro no
// repositório. `historyRules: HistoryRules.Default` liga a separação Crença/Verdade que GET
// /narratives/reports precisa para calcular confiança.
var worldRepositoryContext = new WorldDbContext(worldDbOptions); // vive até o host parar (#351: descartado pelo WorldShutdown)
var worldRepository = new SqliteWorldRepository(worldRepositoryContext);
// Arquivo frio (ColdTierArchive) só persiste em disco quando o banco também é um arquivo real —
// ":memory:" (default de teste/dev) não ganha cold tier, mesmo comportamento de antes desta
// mudança; arquivo real (run.cmd) deriva o caminho do cold tier do mesmo arquivo do banco.
var worldDataSource = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(worldConnectionString).DataSource;
var worldColdTier = worldDataSource is (":memory:" or "") ? null : new ColdTierPersistence(worldDataSource + ".coldtier");
var worldRunner = new PersistentWorldRunner(worldRepository, BranchId.Root, snapshotIntervalTicks: 24, worldColdTier);
var worldSink = new BufferingWorldEventSink();

// Sessões e crônicas vivem em memória, mas a instância consultada pelos endpoints precisa ser
// a mesma dirigida pelo relógio para eventos agendados e publicações ficarem observáveis.
var sessions = new ConversationSessionStore();
var chronicles = new ChronicleGenerationSystem();
var world = worldRunner.LoadLatest();
if (world is null)
{
    // 20, não `DefaultInitialPopulation` (100, usado pelos testes) — no mapa 10x10 padrão do
    // bootstrap, 100 residentes todos materializados excede o footprint de cidade compacto
    // (CityBoundsResolver trava em metade do mapa = 5x5 = 25 células aqui), empilhando várias
    // famílias na mesma célula (LIVE-POLISH). 20 casa com o preset "Pequeno" do World Creator
    // pro mesmo tamanho de mapa.
    (world, _) = ScenarioRunner.Create(seed: 1, initialPopulation: 20, historyRules: HistoryRules.Default);
    world.UsePlayers(LivingWorld.Domain.Population.PlayerRules.ForNewWorld(null)); // #1383: como todo mundo novo

    // Bugfix real (usuário, 2026-08-15): o comentário acima sempre disse "já persiste", mas
    // nada chamava Snapshot aqui — só `PersistentWorldRunner.Run` salva, e só a cada 24 ticks
    // (`snapshotIntervalTicks`). Um mundo recém-criado, reiniciado antes do tick 24 (ou nunca
    // tickado, TICK_LOOP_ENABLED=false), perdia o "canônico compartilhado" que este host promete —
    // reiniciar sorteava outro mundo do zero. Salva o snapshot inicial imediatamente.
    worldRunner.Snapshot(world, worldSink);
}

var worldsDirectory = worldDataSource is (":memory:" or "") ? null :
    builder.Configuration["WorldsDirectory"] ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(worldDataSource))!, "worlds");
// #106: os pacotes do jogador, um por subpasta, ao lado do banco
var packLibrary = new LivingWorld.Api.Packs.PackLibrary(builder.Configuration["PacksDirectory"]
    ?? (worldDataSource is (":memory:" or "") ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(worldDataSource))!, "packs")));
var savedWorlds = new SavedWorldLibrary(worldsDirectory, worldSink);
world = savedWorlds.Initialize(world, worldRepository);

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
};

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
var playerGateway = new LivingWorld.Api.Players.PlayerCommandGateway(
    worldHost, simulationHost, playerService, savedWorlds, new LivingWorld.Api.Players.PlayerLogStore(savedWorlds.WorldsDirectory), sessions);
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
        worldRepositoryContext.Dispose();
        worldDatabase.Dispose();
    }
}, sp.GetRequiredService<ILogger<WorldShutdown>>()));

var app = builder.Build();
packLibrary.Log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger<LivingWorld.Api.Packs.PackLibrary>();
playerGateway.Names = app.Services.GetRequiredService<LivingWorld.Api.Visual.Observable.PresentationNameResolver>(); // AD-197q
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

// Calendário do cenário: o cliente não assume mais dia de 24 h nem mês de 30 dias (godot-server-deltas, contrato congelado).
// Identidade do mundo em andamento: o cliente descobre o período (nomes de catálogo) e os rótulos dos eixos de tecnologia sem
// depender de ter criado o mundo nesta sessão (ADR-0027). `periodId` vazio = mundo criado sem informar o período.
app.MapGet("/world/info", () =>
{
    var world = worldHost.Current;
    return Results.Ok(new
    {
        name = world.Name,
        periodId = world.PeriodId,
        packs = world.Packs ?? [], // #106: os pacotes que entraram na criação
        names = world.DeclaredNames, // #732: os nomes que o cenário deste mundo soma aos do período; nulo sem diferença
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
    });
}).WithDescription("`technologyAxes` está obsoleto: vem sempre vazio desde a #175 e só fica para não quebrar quem o lê.");

// #243: as árvores cortadas (em parte ou até o toco), com a madeira de cada uma: o cliente desenha o estado do motor
app.MapGet("/world/trees", () => Results.Ok(playerGateway.Trees()));

// #308 (ADR-0072): o relevo e o subsolo do mapa (alturas, rocha à mostra, grutas), as minas abertas e o corte do chão de uma célula
LivingWorld.Api.World.ReliefEndpoints.MapReliefEndpoints(app, worldHost, savedWorlds.Gate,
    app.Services.GetRequiredService<LivingWorld.Api.Visual.Observable.PresentationNameResolver>());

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

// LLM_PROVIDER escolhe o provider de diálogo (#237, #303, ADR-0056). Sem valor: "rules", o NPC responde por regra a partir do estado do
// motor. "claude" fala pela API da Anthropic com a conta Claude do dono deste servidor (#329: `ant auth login`, perfil lido pelo SDK; ou
// chave em ANTHROPIC_API_KEY/user-secrets) com reserva nas regras; "fake" é o eco determinístico de testes/gate; "ollama" a LLM local.
// Uma fonte de credencial registrada no DI substitui a cadeia do SDK (os testes registram uma falsa, sem rede).
var llm = LlmProviderFactory.Create(app.Configuration, app.Logger, app.Services.GetService<LivingWorld.AI.ILlmCredentialSource>());
var effects = new ConversationEffectsApplier();
var orchestrator = new ConversationOrchestrator(
    sessions, effects, llm.Provider,
    // União do vocabulário original (FakeLlmProvider) com o enum do schema Ollama — superset
    // nunca deixa passar uma emoção inválida, só evita rejeitar toda resposta real do Ollama
    // por causa de um vocabulário pensado só para o fake.
    knownEmotions: LlmProviderFactory.KnownEmotions,
    budgetPerInteraction: llm.Budget, fallbackProvider: llm.Fallback);
var playerPolicy = new LivingWorld.Api.Players.PlayerAuthPolicy( // AD-197e: token obrigatório quando o servidor escuta fora de loopback (público); PLAYER_AUTH=required|local força um ou outro
    builder.Configuration["PLAYER_AUTH"], app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>());
app.MapConversationEndpoints(worldHost, sessions, orchestrator, savedWorlds.Gate, llm.Name, llm.Claude, playerGateway, playerTokens, playerPolicy);
app.MapLlmStatusEndpoints(llm);
// #207: a mente presa fala com as frases do motor; uma LLM de verdade só as reescreve (o que sair do estado é recusado).
playerGateway.Mind.Provider = llm.Provider is LivingWorld.AI.RuleBasedLlmProvider ? null : llm.Provider;
playerGateway.Mind.ProviderName = llm.Name;
playerGateway.Mind.Emotions = LlmProviderFactory.KnownEmotions;
playerGateway.Mind.Budget = llm.Budget;
app.MapNarrativeEndpoints(worldHost, chronicles, savedWorlds.Gate);
app.MapHistoryEndpoints(worldHost, savedWorlds.Gate);
app.MapPeriodsEndpoints(packLibrary);
app.MapNameEndpoints(worldHost); // #61: como cada povo chama o que nasceu no mundo
app.MapWorldCatalogEndpoints(worldHost); // #96: o catálogo do mundo aberto, com os ofícios que nasceram nele
if (LivingWorld.Api.Naming.EmergentNamingService.Proposes(llm.Name))
{
    var naming = new LivingWorld.Api.Naming.EmergentNamingService(worldHost, savedWorlds,
        app.Services.GetRequiredService<LivingWorld.Api.Visual.Observable.PresentationNameResolver>(), llm.Provider, llm.Name, llm.Budget, app.Logger);
    app.Lifetime.ApplicationStarted.Register(() => _ = naming.RunAsync(app.Lifetime.ApplicationStopping));
}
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
LivingWorld.Api.Packs.PacksEndpoints.MapPacksEndpoints(app, worldHost, packLibrary);
LivingWorld.Api.Packs.PowerPrimitivesEndpoints.MapPowerPrimitivesEndpoints(app); // #64
var creatorTemplates = new LivingWorld.Api.Creator.CreatorTemplateLibrary(savedWorlds.WorldsDirectory);
LivingWorld.Api.Creator.CreatorTemplateEndpoints.MapCreatorTemplateEndpoints(app, creatorTemplates, playerPolicy); // #46
playerGateway.Catalog = new PowerCatalogService(packLibrary, creatorTemplates, playerPolicy); // #1368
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
LivingWorld.Api.Trajectory.CityTrajectoryEndpoints.MapCityTrajectoryEndpoints(app, worldHost); // #125: a história de uma cidade
app.MapPlayerEndpoints(playerGateway, playerTokens, playerPolicy);
LivingWorld.Api.Advance.AdvanceEndpoints.MapAdvanceEndpoints(app, app.Services.GetRequiredService<LivingWorld.Api.Advance.AdvanceService>(), worldHost, playerTokens, playerPolicy); // #1466
LivingWorld.Api.Players.PlayerChannelEndpoints.MapPlayerChannelEndpoints(app, playerGateway, playerTokens);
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
