using System.Text.Json;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Books;
using LivingWorld.Simulation.History.Distortion;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Workers;
using Microsoft.EntityFrameworkCore;

// #60: benchmark da conversa pela conta Claude do jogador, fora do gate (scripts/llm-benchmark.sh):
// `dotnet <dll> llm-benchmark [--base-url URL] [--model ID] [--rounds N] [--json saida.json]`.
if (args.Length >= 1 && args[0] == "llm-benchmark")
{
    Console.OutputEncoding = System.Text.Encoding.UTF8; // o relatório tem acento e "·" também no console do Windows
    return LlmBenchmarkCommand.Run(args, Console.Out);
}

// Ofícios que nascem (#96): `dotnet <dll> trade-probe <seed-inicial> <seeds> <anos> [off] [pessoas]`.
if (args.Length is >= 4 and <= 6 && args[0] == "trade-probe")
    return TradeProbeCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), !args.Contains("off"),
        int.TryParse(args[^1], out int people) && args.Length > 4 ? people : LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultInitialPopulation, Console.Out);

// Nomes do que nasce (#61): `dotnet <dll> names-probe <seed> <anos> [on|off|unnamed|labels]`.
if (args.Length is 3 or 4 && args[0] == "names-probe")
{
    Console.WriteLine(NamesProbeCommand.Digest(ulong.Parse(args[1]), int.Parse(args[2]), args.Length == 4 ? args[3] : "on"));
    return 0;
}

// Observatório de civilização (issue #112): série anual por seed, sem persistência.
// `dotnet <dll> civ-report <scenario-path> <seed-inicial> <seeds> <anos> <saida.json>`.
if (args.Length == 6 && args[0] == "civ-report")
    return CivilizationReportCommand.Run(args[1], ulong.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]), args[5]);

// Régua de vivacidade (#143): `dotnet <dll> liveliness-record <motivo ou -> <relatorio.json>...`, usado por refresh-world-hashes.sh.
if (args.Length >= 3 && args[0] == "liveliness-record")
    return CivilizationReportCommand.RecordLiveliness(args[1], args[2..]);

// Demografia do cenário padrão de código (AD-130): `dotnet <dll> demography-report <seed-inicial> <seeds> <anos> <aquecimento>`.
// #162: `... <cenario.json> [pacote.json...]` mede o mundo de um cenário.
if (args.Length >= 5 && args[0] == "demography-report")
    return DemographyReportCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]),
        args.Length > 5 ? ScenarioSource.Read(args[5], args.Skip(6)) : null);

// Traço neutro (AD-163, 08 item 2): `dotnet <dll> trait-drift <seed-inicial> <seeds> <anos>`.
if (args.Length == 4 && args[0] == "trait-drift")
    return TraitDriftCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]));

// Vida interior (AD-138): `dotnet <dll> cognition-report <seed-inicial> <seeds> <anos>`.
if (args.Length == 4 && args[0] == "cognition-report")
    return CognitionReportCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]));

// Mortes de fome e sede de um cenário JSON (AD-135): `dotnet <dll> scenario-deaths <cenario.json> <seed-inicial> <seeds> <anos>`.
if (args.Length >= 5 && args[0] == "scenario-deaths")
    return ScenarioDeathsCommand.Run(ScenarioSource.Read(args[1], args.Skip(5)), ulong.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]));

// Mortes de fome com a situação da casa (AD-140): `dotnet <dll> starvation-trace <seed-inicial> <seeds> <anos>`.
if (args.Length == 4 && args[0] == "starvation-trace")
    return StarvationTraceCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]));

// Sonda das mortes de sede (AD-147): `dotnet <dll> thirst-trace <seed> <anos>`.
if (args.Length == 3 && args[0] == "thirst-trace")
    return ThirstTraceCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]));

// Sonda do cérebro (AD-160): `dotnet <dll> brain-trace <seed-inicial> <seeds> <anos>`.
if (args.Length == 4 && args[0] == "brain-trace")
    return BrainTraceCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]));

// Sonda do abastecimento das casas (AD-148): `dotnet <dll> provision-trace <seed> <ano-inicial> <ano-final>`.
if (args.Length == 4 && args[0] == "provision-trace")
    return ProvisionTraceCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]));

// Exercício do espólio (AD-182, 08c item 155): `dotnet <dll> leavings-exercise <seed-inicial> <seeds> <anos> <horas>`.
if (args.Length == 5 && args[0] == "leavings-exercise")
    return LeavingsExerciseCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]));

// Sonda de uma pessoa (AD-182): `dotnet <dll> person-trace <seed> <npc> <anos>`.
if (args.Length == 4 && args[0] == "person-trace")
    return PersonTraceCommand.Run(ulong.Parse(args[1]), long.Parse(args[2]), int.Parse(args[3]));

// Sonda da quebra de colheita (AD-166): `dotnet <dll> famine-trace <seed> <anos>`.
if (args.Length == 3 && args[0] == "famine-trace")
    return FamineTraceCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]));

// Traço mensal da comida do cenário padrão (AD-135): `dotnet <dll> food-trace <seed> <anos>`.
if (args.Length is 3 or 4 && args[0] == "food-trace")
    return FoodTraceCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]), args.Length == 4 ? args[3] : null);

// #106 (ADR-0070): o mundo com pacotes, também para quem escreve um: `dotnet <dll> pack-hash <cenario.json> <horas> [pack.json...]`.
if (args.Length >= 3 && args[0] == "pack-hash")
    return PackHashCommand.Run(args[1], long.Parse(args[2]), args[3..]);

// Sensor da issue #91: usa o mesmo carregador dos mundos criados pelo menu.
if (args.Length == 3 && args[0] == "catalog-history-hash")
{
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LivingWorld.sln"))) directory = directory.Parent;
    var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(
        Path.Combine(directory!.FullName, "scenarios", "periods", "medieval.json")))!;
    root["Seed"] = ulong.Parse(args[1]);
    var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
    if (!result.IsSuccess) throw new InvalidOperationException(result.Error);
    var (world, clock) = result.Value;
    clock.Run(world, long.Parse(args[2]));
    Console.WriteLine($"{WorldSnapshot.CanonicalHash(world)};{world.Facts.Count};{world.Reports.Count}");
    return 0;
}

// Sensor entre processos com aluguel, preço dinâmico e diária ativos.
if (args.Length == 2 && args[0] == "furniture-digest") // #182: o lugar de cada peça de cada prédio de um cenário (arquivo JSON)
{
    Console.WriteLine(FurnitureDigestCommand.Run(args[1]));
    return 0;
}

if (args.Length == 3 && args[0] == "lodging-hash")
{
    Console.WriteLine(LodgingProbe.Run(ulong.Parse(args[1]), long.Parse(args[2])));
    return 0;
}

// Modo CLI usado pelo teste de determinismo entre processos: calcula os
// hashes de um cenário e sai, sem subir o host. `dotnet <dll> hash <seed> <ticks> [cena, ou regra desligada, ex.: Marriage]`.
if (args.Length is 3 or 4 && args[0] == "hash")
{
    var seed = ulong.Parse(args[1]);
    var ticks = long.Parse(args[2]);
    if (args.Length == 4)
    {
        var (canonical, volatileHash) = ScenarioRunner.RunAndHash(seed, ticks, args[3]);
        Console.WriteLine($"{canonical};{volatileHash}");
        return 0;
    }
    // #165: com LW_CRIME_OFF, o mesmo mundo com regras de crime desligadas (a prova de que desligada a regra o hash é o de antes)
    var (hashed, hashClock) = ScenarioRunner.Create(seed, crimeRules: CrimeSwitch.CrimeRules());
    hashClock.Run(hashed, ticks);
    Console.WriteLine($"{WorldSnapshot.CanonicalHash(hashed)};{WorldSnapshot.VolatileHash(hashed)}");
    return 0;
}

// #166: as doenças que nasceram no mundo (mutação e salto de bicho), em ordem, com todos os parâmetros. O teste de dois processos
// exige o mesmo texto. `dotnet <dll> disease-ledger <seed> <ticks>`.
if (args.Length == 3 && args[0] == "disease-ledger")
{
    var (world, clock) = ScenarioRunner.Create(ulong.Parse(args[1]));
    clock.Run(world, long.Parse(args[2]));
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(world.Diseases));
    return 0;
}

// SHA-256 do bloco binário posicional (formato v2) do mundo depois de <ticks>: o teste de dois processos exige bytes
// idênticos. `dotnet <dll> snapshot-bytes <seed> <ticks>`.
if (args.Length == 3 && args[0] == "snapshot-bytes")
{
    var (world, clock) = ScenarioRunner.Create(ulong.Parse(args[1]), initialPopulation: 20);
    clock.Run(world, long.Parse(args[2]));
    var block = LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _);
    Console.WriteLine(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(block)));
    return 0;
}

// SHA-256 das linhas que o PersistentWorldRunner grava em <ticks>, a cada <intervalo> (codificação ao lado do relógio, #156): o
// teste de dois processos exige as mesmas linhas. `dotnet <dll> snapshot-rows <seed> <ticks> <intervalo>`.
if (args.Length == 4 && args[0] == "snapshot-rows")
{
    Console.WriteLine(SnapshotRowsDigest.Compute(ulong.Parse(args[1]), long.Parse(args[2]), long.Parse(args[3])));
    return 0;
}

if (args.Length == 6 && args[0] == "branch-hash")
{
    Console.WriteLine(LivingWorld.Workers.BranchHashCommand.Run(ulong.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]), args[5]));
    return 0;
}

// SHA-256 do event log compactado (lotes mensais) depois de <ticks>: o teste de dois processos exige o mesmo agregado.
// `dotnet <dll> eventlog-digest <seed> <ticks>`.
if (args.Length == 3 && args[0] == "eventlog-digest")
{
    var (world, baseClock) = ScenarioRunner.Create(ulong.Parse(args[1]), initialPopulation: 40);
    var buffer = new BufferingWorldEventSink();
    var clock = new WorldClock(baseClock.Systems, baseClock.MaxIterationsPerTick, buffer);
    var lines = new List<string>();
    long total = long.Parse(args[2]);
    for (long t = 1; t <= total; t++)
    {
        clock.Tick(world);
        if (t % world.Calendar.HoursPerMonth == 0 || t == total)
            lines.AddRange(LivingWorld.Infrastructure.EventLog.EventLogCompactor.Compact(buffer.DrainAll(), world.Calendar)
                .Select(e => $"{e.Tick}|{e.Kind}|{e.Payload}|{e.SourceSystem}"));
    }

    Console.WriteLine(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join((char)10, lines)))));
    return 0;
}

// Hash canônico de uma vila em que o jogador vive as duas saídas da #63 (AD-366): toma a vida de um NPC da vila e sai (a pessoa
// retoma a vida pela regra da posse: segue a rotina ou fica atordoada até a vontade voltar), depois cria o personagem próprio e
// sai com ele (desaparecimento: sai do mundo). O teste de dois processos exige o mesmo hash. `dotnet <dll> player-hash <seed> <ticks>`
// imprime `hash;saída do próprio (tick);fora desde (ms);saída da vida tomada (tick, vazio);vida tomada fora;atordoada ao sair;
// atordoada no fim` (quem fica atordoada volta a si quando a vontade se recupera).
if (args.Length == 3 && args[0] == "player-hash")
{
    var (world, _) = ScenarioRunner.Create(ulong.Parse(args[1]));
    world.UsePlayers(LivingWorld.Workers.Ad196.Rules); // LW_AD196=off: o desaparecimento do AD-111 nas duas saídas
    var sink = new BufferingWorldEventSink();
    var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
    clock.Run(world, 96);
    var players = new LivingWorld.Simulation.Players.PlayerService(sink);

    var taken = world.Npcs.First(n => n.IsAlive && n.Employer is not null && n.Household is not null);
    players.Incarnate(world, taken.Id, "alan");
    players.Act(world, "alan", LivingWorld.Domain.Behavior.ActionType.Idle);
    clock.Run(world, 48);
    players.Logout(world, "alan");
    var (takenDisappeared, takenAway, takenDazed) = (taken.DisappearedAtTick, taken.IsAway, taken.Will is { Dazed: true });

    var city = world.ActiveCities().First();
    var own = players.Character(world, "alan", new LivingWorld.Simulation.Players.CharacterSpec(city.Id.Value, "Alan Viajante", Seed: 0));
    if (!own.IsSuccess) throw new InvalidOperationException($"player-hash: o personagem próprio não foi criado: {own.Error}");
    players.Act(world, "alan", LivingWorld.Domain.Behavior.ActionType.Idle);
    clock.Run(world, 48);
    players.Logout(world, "alan");
    var me = own.Value!;
    long? disappeared = me.DisappearedAtTick; // o tick fica o da saída
    long? awaySince = me.AwaySinceMs;
    clock.Run(world, long.Parse(args[2]));
    Console.WriteLine($"{WorldSnapshot.CanonicalHash(world)};{disappeared};{awaySince};{takenDisappeared};{takenAway};{takenDazed};{taken.Will is { Dazed: true }}");
    return 0;
}

// Hash canônico de uma vila com doença ligada (surto por densidade, contágio, cura e morte): o teste de dois processos exige o
// mesmo hash. `dotnet <dll> disease-hash <seed> <ticks>`.
if (args.Length == 3 && args[0] == "disease-hash")
{
    var disease = new LivingWorld.Domain.Health.DiseaseRules(
        true, [new LivingWorld.Domain.Health.DiseaseProfile(1, 0.08, 0.15, 6, 180)], OutbreakPopulationThreshold: 20, OutbreakDailyChance: 0.02);
    var (world, clock) = ScenarioRunner.Create(ulong.Parse(args[1]), diseaseRules: disease);
    clock.Run(world, long.Parse(args[2]));
    Console.WriteLine($"{WorldSnapshot.CanonicalHash(world)};{world.Infections.Count};{world.Npcs.Count(n => !n.IsAlive)}");
    return 0;
}

// #115: vila com cultura ligada; o teste de dois processos exige as mesmas culturas, na mesma ordem, e o mesmo hash.
// `dotnet <dll> culture-hash <seed> <ticks>`: hash canônico, depois `id:cultura-mãe:cidade:tick` de cada cultura.
if (args.Length == 3 && args[0] == "culture-hash")
{
    // limiar baixo e uma virada só: a cisão cabe no horizonte do teste
    var cultures = new LivingWorld.Domain.Cultures.CultureRules { SplitDistance = 0.05, SplitYears = 1, PersonalSpread = 10 };
    var (world, clock) = ScenarioRunner.Create(ulong.Parse(args[1]), initialPopulation: 100, cultureRules: cultures);
    clock.Run(world, long.Parse(args[2]));
    Console.WriteLine($"{WorldSnapshot.CanonicalHash(world)};{string.Join(',', world.Cultures!.Cultures.Select(c => $"{c.Id}:{c.Parent}:{c.City}:{c.FoundedAtTick}"))}");
    return 0;
}

// AD-180: diagnóstico do tempo — `weather-diag calib <anos>` (gerador sozinho, calibração do índice da safra) ou
// `weather-diag world <seed>` (um ano do mundo de código, por mês, contra a fonte).
if (args.Length == 3 && args[0] == "weather-diag")
    return LivingWorld.Workers.WeatherDiagCommand.Run(args[1], args[2]);

// Hash canônico de uma vila com clima ligado (anos de safra por região): o teste de dois processos exige o mesmo hash.
// `dotnet <dll> climate-hash <seed> <ticks>`.
if (args.Length == 3 && args[0] == "climate-hash")
{
    var (world, clock) = ScenarioRunner.Create(ulong.Parse(args[1]), climateRules: new LivingWorld.Domain.Climate.ClimateRules(true, 300, 1500));
    clock.Run(world, long.Parse(args[2]));
    Console.WriteLine($"{WorldSnapshot.CanonicalHash(world)};{world.ClimateYears.Count}");
    return 0;
}

// Hash canônico de uma vila com furto ligado (desespero, temperamento, sorteio, descoberta): o teste de dois processos exige o
// mesmo hash e os mesmos furtos (contados todos, vistos ou não). `dotnet <dll> theft-hash <seed> <ticks>`.
if (args.Length == 3 && args[0] == "theft-hash")
{
    // AD-135: vila dura sem rio por perto (a água de graça tiraria o desespero que leva ao furto); AD-140: e sem dízimo, que
    // financia a esmola e tiraria o desespero do primeiro ano
    var (world, _) = ScenarioRunner.Create(ulong.Parse(args[1]), theftRules: new LivingWorld.Domain.Crime.TheftRules(true, 90, 0.9, 0.6, 0.5, 0.5, -1, 0.25),
        naturalWaterRules: LivingWorld.Domain.Economy.NaturalWaterRules.Disabled,
        economyRules: ScenarioRunner.DefaultEconomyRules with { SurplusDrawShare = 0 });
    int thefts = 0;
    var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: new TheftCounter(() => thefts++));
    clock.Run(world, long.Parse(args[2]));
    Console.WriteLine($"{WorldSnapshot.CanonicalHash(world)};{thefts}");
    return 0;
}

// Hash canônico de uma vila com emergência ligada (pressão de trajeto, protótipo, vetor, adoção): o teste de dois processos exige o
// mesmo hash e as mesmas tecnologias. `dotnet <dll> emergence-hash <seed> <ticks>`.
if (args.Length == 3 && args[0] == "emergence-hash")
{
    Console.WriteLine(EmergenceProbeCommand.Run(ulong.Parse(args[1]), long.Parse(args[2]))); // #291: no mapa de região (AD-197o2)
    return 0;
}

// #47: a descrição de objeto de cada invenção de uma vila que inventa cedo: o teste de dois processos exige a mesma. `dotnet <dll> design-objects-digest <seed> <ticks>`.
if (args.Length == 3 && args[0] == "design-objects-digest")
{
    Console.WriteLine(DesignObjectsDigestCommand.Run(ulong.Parse(args[1]), long.Parse(args[2])));
    return 0;
}

// Hash canônico de um mundo em que se tenta ir pelo ar (#178): o teste de dois processos exige o mesmo hash e as mesmas peças.
// `dotnet <dll> air-hash <seed> <ticks>`.
if (args.Length == 3 && args[0] == "air-hash")
{
    Console.WriteLine(AirProbeCommand.Run(ulong.Parse(args[1]), long.Parse(args[2])));
    return 0;
}

// Hash canônico de uma vila com aparência herdada ligada: o teste de dois processos exige o mesmo hash. Imprime também quantos
// nascidos têm genes de aparência. `dotnet <dll> appearance-hash <seed> <ticks>`.
if (args.Length == 3 && args[0] == "appearance-hash")
{
    var (world, clock) = ScenarioRunner.Create(
        ulong.Parse(args[1]), appearanceRules: new LivingWorld.Domain.Population.AppearanceRules(0.6));
    clock.Run(world, long.Parse(args[2]));
    Console.WriteLine($"{WorldSnapshot.CanonicalHash(world)};{world.Npcs.Count(n => n.MotherId is not null && n.Appearance is not null)}");
    return 0;
}

// Hash canônico de um mundo em que uma família e um local de trabalho autorados chegam em andamento (#46 fatia 4): o teste de dois
// processos exige o mesmo hash. `dotnet <dll> live-creation-hash <seed> <ticks>`.
if (args.Length == 3 && args[0] == "live-creation-hash")
{
    var (world, clock) = ScenarioRunner.Create(ulong.Parse(args[1]));
    clock.Run(world, 240);
    var live = new LivingWorld.Simulation.Authoring.WorldAuthoringService(new BufferingWorldEventSink());
    var family = System.Text.Json.Nodes.JsonNode.Parse(
        "{\"Members\":[{\"Name\":\"Ana\",\"Sex\":\"Female\",\"AgeYears\":30,\"ProfessionId\":1},{\"Name\":\"Cai\",\"Sex\":\"Male\",\"AgeYears\":5,\"ProfessionId\":1,\"Mother\":0}]}")!.AsObject();
    var workplace = System.Text.Json.Nodes.JsonNode.Parse(
        "{\"LocationTypeId\":1,\"X\":5,\"Y\":5,\"MaxVacancies\":4,\"Treasury\":1000,\"Stock\":{},\"Prices\":{}}")!.AsObject();
    var arrived = live.CreateHousehold(world, family);
    var founded = live.CreateWorkplace(world, workplace);
    clock.Run(world, long.Parse(args[2]));
    Console.WriteLine($"{WorldSnapshot.CanonicalHash(world)};{(arrived.IsSuccess ? arrived.Value!.NpcIds.Count : -1)};{(founded.IsSuccess ? 1 : 0)}");
    return 0;
}

// `dotnet <dll> history-significance-digest <seed> <ticks>`.
if (args.Length == 3 && args[0] == "history-significance-digest")
{
    var seed = ulong.Parse(args[1]);
    var ticks = long.Parse(args[2]);
    Console.WriteLine(HistorySimulationDigest.SignificanceDigest(seed, ticks, HistoryRules.Default));
    return 0;
}

// `dotnet <dll> history-living-memory-digest <seed> <ticks>`.
if (args.Length == 3 && args[0] == "history-living-memory-digest")
{
    var seed = ulong.Parse(args[1]);
    var ticks = long.Parse(args[2]);
    Console.WriteLine(HistorySimulationDigest.LivingMemoryDigest(seed, ticks, HistoryRules.Default));
    return 0;
}

// `dotnet <dll> history-distortion-digest <seed>`.
if (args.Length == 2 && args[0] == "history-distortion-digest")
{
    var seed = ulong.Parse(args[1]);
    Console.WriteLine(HistoryDistortionDigest.Compute(seed, HistoryRules.Default));
    return 0;
}

// `dotnet <dll> history-book-digest <seed>`.
if (args.Length == 2 && args[0] == "history-book-digest")
{
    var seed = ulong.Parse(args[1]);
    Console.WriteLine(HistoryBookDigest.Compute(seed, HistoryRules.Default));
    return 0;
}

// `dotnet <dll> history-index-digest <seed> <ticks>`.
if (args.Length == 3 && args[0] == "history-index-digest")
{
    var seed = ulong.Parse(args[1]);
    var ticks = long.Parse(args[2]);
    Console.WriteLine(HistorySimulationDigest.HistoryIndexDigest(seed, ticks, HistoryRules.Default));
    return 0;
}

// `dotnet <dll> history-correction-digest <seed>`.
if (args.Length == 2 && args[0] == "history-correction-digest")
{
    var seed = ulong.Parse(args[1]);
    Console.WriteLine(HistoryCorrectionDigest.Compute(seed));
    return 0;
}

// Modo CLI do teste de persistência entre processos: roda até <ticks>,
// salva snapshot+log em <dbPath> e sai — simula o processo terminando de verdade.
// `dotnet <dll> persist-save <seed> <dbPath> <ticks>`.
if (args.Length == 4 && args[0] == "persist-save")
{
    var seed = ulong.Parse(args[1]);
    var dbPath = args[2];
    var ticks = long.Parse(args[3]);

    using var context = OpenDb(dbPath);
    var repository = new SqliteWorldRepository(context);
    var runner = new PersistentWorldRunner(repository, BranchId.Root, snapshotIntervalTicks: ticks, coldTier: OpenColdTier(dbPath));
    var sink = new BufferingWorldEventSink();
    var (world, _) = ScenarioRunner.Create(seed);
    var clock = new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: world.Extraordinary), sink: sink);
    runner.Run(world, clock, sink, ticks);
    return 0;
}

// Continua do último snapshot salvo em <dbPath> por mais <extraTicks> e imprime o hash
// canônico final. `dotnet <dll> persist-resume <dbPath> <extraTicks>`.
if (args.Length == 3 && args[0] == "persist-resume")
{
    var dbPath = args[1];
    var extraTicks = long.Parse(args[2]);

    using var context = OpenDb(dbPath);
    var repository = new SqliteWorldRepository(context);
    var runner = new PersistentWorldRunner(repository, BranchId.Root, snapshotIntervalTicks: extraTicks, coldTier: OpenColdTier(dbPath));
    var world = runner.LoadLatest() ?? throw new InvalidOperationException("nenhum snapshot salvo em " + dbPath);
    var sink = new BufferingWorldEventSink();
    var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
    runner.Run(world, clock, sink, extraTicks);
    Console.WriteLine(WorldSnapshot.CanonicalHash(world));
    return 0;
}

// Inspeciona um NPC: mesma NpcInspectionQuery da API, nenhuma lógica duplicada. `dotnet <dll>
// inspect-npc <id>`. Ferramenta de debug ad-hoc de processo único, sem concorrência de leitores —
// materializar sob demanda continua o comportamento útil aqui.
if (args.Length == 2 && args[0] == "inspect-npc")
{
    var id = long.Parse(args[1]);
    var (world, _) = ScenarioRunner.Create(seed: 1);
    var result = NpcInspectionQuery.MaterializeAndInspect(world, new NpcId(id));
    if (!result.IsSuccess)
    {
        Console.Error.WriteLine(result.Error);
        return 1;
    }

    Console.WriteLine(JsonSerializer.Serialize(result.Value));
    return 0;
}

// Job de compactação de memória batch, fora do caminho crítico do tick (`WorldClock`) — CLI
// separado, mesmo padrão de `hash`/`persist-resume`.
// `dotnet <dll> compact-memory <seed>`.
if (args.Length == 2 && args[0] == "compact-memory")
{
    var seed = ulong.Parse(args[1]);
    var (world, _) = ScenarioRunner.Create(seed);
    MemoryCompactionJob.Compact(world);
    Console.WriteLine(WorldSnapshot.CanonicalHash(world));
    return 0;
}

static WorldDbContext OpenDb(string dbPath)
{
    var options = new DbContextOptionsBuilder<WorldDbContext>().UseSqlite($"Data Source={dbPath}").Options;
    var context = new WorldDbContext(options);
    context.Database.Migrate();
    return context;
}

// Arquivo frio (ColdTierArchive) vive ao lado do .db, mesma convenção de nome — sem parâmetro de
// CLI novo. dbPath do CLI é sempre um arquivo real (nunca :memory:), então sempre há cold tier.
static ColdTierPersistence OpenColdTier(string dbPath) => new(dbPath + ".coldtier");

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
return 0;

internal sealed class TheftCounter(Action onTheft) : LivingWorld.Simulation.Core.IWorldEventSink
{
    public void Record(LivingWorld.Simulation.Core.WorldEvent evt)
    {
        if (evt.Kind == LivingWorld.Domain.History.WorldEventKind.TheftCommitted) onTheft(); // AD-150: todo furto (o descoberto é raro: precisa de quem viu)
    }
}
