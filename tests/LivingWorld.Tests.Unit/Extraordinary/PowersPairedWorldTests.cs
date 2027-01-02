using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Packs;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Behavior;
using LivingWorld.Tests.Unit.Extraordinary.Afterlife;
using LivingWorld.Tests.Unit.Extraordinary.Engine;
using LivingWorld.Tests.Unit.Extraordinary.Mechanics;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Extraordinary;

/// <summary>#64, o cenário pareado da Fase 16: a vila do menu com um poder para <b>cada</b> primitiva do catálogo público, montado a partir da resposta da rota,
/// e a mesma vila com o extraordinário desligado. Uma mecânica nova entra aqui sozinha.</summary>
public class PowersPairedWorldTests(ITestOutputHelper output)
{
    private static IReadOnlyList<PowerPrimitiveResponse> Catalog { get; } = PowerPrimitivesEndpoints.Build(ExtraordinaryMechanicRegistry.Default).Primitives;

    /// <summary>Um token válido de cada primitiva que a rota publica; a tabela dos casos já reprova quando falta um.</summary>
    private static IReadOnlyList<(string Id, string Token, bool Cost)> Tokens { get; } =
        [.. Catalog.Select((p, i) => ($"p{i}", ExtraordinaryPrimitiveCatalogTests.CaseFor(p.Prefix).Valid, p.Kind == "cost"))];

    /// <summary>Golpe, movimento e o alívio de uma doença (#305) só saem por vontade: a carga não os aceita num poder que age sozinho.</summary>
    private static bool ActsAlone(string token) => !token.StartsWith("combat.", StringComparison.Ordinal) && !token.StartsWith("movement.", StringComparison.Ordinal) && !token.StartsWith("illness.", StringComparison.Ordinal);

    /// <summary>#217: o que a carga exige no mesmo poder (o que volta e em que prazo; o que passa a outra vida; o fantasma que assombra e parte).</summary>
    private static readonly Dictionary<string, string[]> Partners = new()
    {
        ["soul.restore"] = ["soul.restore-within"],
        ["soul.restore-within"] = ["soul.restore"],
        ["soul.keep-memories"] = ["npc.reincarnate"],
        ["soul.keep-bonds"] = ["npc.reincarnate"],
        ["soul.haunt"] = ["soul.persist-as-ghost"],
        ["soul.depart-after"] = ["soul.haunt", "soul.persist-as-ghost"],
    };

    private static JsonArray EffectsOf(string token) =>
        new([token, .. Partners.GetValueOrDefault(token.Split(':')[0], []).Select(p => (JsonNode)ExtraordinaryPrimitiveCatalogTests.CaseFor(p).Valid)]);

    private static string Scenario(ulong seed, bool? enabled, string mode, Func<string, bool>? only = null)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
        root["Seed"] = seed;
        root["Multiverse"] = new JsonObject(); // nas três vilas, para o par só diferir no extraordinário; as primitivas de travessia pedem o bloco
        if (enabled is null) root.Remove("Extraordinary"); // #697: a vila do menu já tem os poderes dela; aqui, o bloco que nunca foi escrito
        else if (enabled is { } on)
            root["Extraordinary"] = new JsonObject
            {
                ["Enabled"] = on,
                ["Prevalence"] = 0.5,
                ["Descriptors"] = new JsonArray([.. Tokens.Where(t => (mode == "Active" || ActsAlone(t.Token)) && only?.Invoke(t.Token) != false).Select(t => new JsonObject
                {
                    ["Id"] = t.Id,
                    ["Source"] = "teste",
                    ["Effects"] = t.Cost ? new JsonArray("npc.social:1") : EffectsOf(t.Token),
                    ["Costs"] = new JsonArray(t.Cost ? t.Token : "carrier.sleep:1"),
                    ["Mode"] = mode,
                    ["ManifestationCondition"] = t.Token.StartsWith("bond.oath:", StringComparison.Ordinal) ? "carrier:action:Idle" : null, // o juramento só pesa em quem o quebra
                    ["Reliability"] = "Guaranteed",
                    ["Energy"] = new JsonObject { ["Max"] = 100, ["Start"] = 1 }, // as primitivas de energia só valem num poder que a tem
                })]),
            };
        return root.ToJsonString();
    }

    private sealed class Heard : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) { if (evt.SourceSystem.StartsWith("Extraordinary") || evt.Kind.ToString().StartsWith("Extraordinary")) Events.Add(evt); }
    }

    private static (WorldState World, WorldClock Clock, Heard Heard) Load(ulong seed, bool? enabled, string mode = "Active", Func<string, bool>? only = null)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(seed, enabled, mode, only));
        Assert.True(loaded.IsSuccess, loaded.Error);
        var heard = new Heard();
        return (loaded.Value.World, new WorldClock(loaded.Value.Clock.Systems, sink: heard), heard);
    }

    /// <summary>Carteiras, caixas, cofres e fundos das cidades, e o que o fundador deixou guardado na obra, menos o cunhado e mais o destruído.</summary>
    private static long Money(WorldState world) =>
        world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount + c.AggregatePool.WealthSum)
        + (world.Ground?.Builds.Sum(b => b.Escrow) ?? 0) - world.MoneyMinted.Amount + world.MoneyDestroyed.Amount;

    /// <summary>Casas, locais de trabalho e o bolso dimensional: guardar ali é mudar de lugar, não sumir.</summary>
    private static long Stock(WorldState world) =>
        world.Households.Sum(h => h.Stock.Values.Sum()) + world.Workplaces.Sum(w => w.Stock.Values.Sum())
        + world.ExtraordinaryCarriers.Sum(c => c.DimensionalPocket?.Sum(p => p.Quantity) ?? 0);

    /// <summary>O que cada morador é, para ver quem mudou.</summary>
    private static Dictionary<NpcId, string> People(WorldState world, long tick) => world.Npcs.ToDictionary(n => n.Id, n =>
        $"{n.IsAlive}|{n.Health}|{n.HungerAt(tick)}|{n.ThirstAt(tick)}|{n.SleepAt(tick)}|{n.SocialAt(tick)}|{n.CurrentLocation}|{n.Wallet.Amount}|{n.Personality}");

    private static readonly string BlankMind = JsonSerializer.SerializeToNode(LivingWorld.Domain.Cognition.PsycheState.Empty, WorldSnapshot.SnapshotJsonOptions)!.ToJsonString();

    /// <summary>Uma pessoa, campo a campo, como ela é gravada. O que ela sabe que aconteceu (#144) fica de fora: a volta de um morto ou uma briga é
    /// história que quem viu tem para contar, e não obra da primitiva na mente dela.</summary>
    private static Dictionary<string, string> Traits(Npc npc)
    {
        var saved = JsonSerializer.SerializeToNode(npc, WorldSnapshot.SnapshotJsonOptions)!.AsObject();
        (saved["Psyche"] as System.Text.Json.Nodes.JsonObject)?.Remove("Heard");
        if (saved["Psyche"]?.ToJsonString() == BlankMind) saved.Remove("Psyche");
        return saved.ToDictionary(f => f.Key, f => f.Value?.ToJsonString() ?? "");
    }

    private static string Changed(Dictionary<string, string> before, Dictionary<string, string> after) =>
        string.Join(",", after.Where(f => before.GetValueOrDefault(f.Key) != f.Value).Select(f => f.Key).Order(StringComparer.Ordinal));

    /// <summary>O que cada primitiva muda no corpo de quem usa e de quem recebe (campos gravados da pessoa). Fora da lista: nada, o efeito é no mundo
    /// ou no estado do portador, e a prova dele é o teste da mecânica. <c>InnerNeeds</c> (#147): quem sente algo relê as necessidades no despertar seguinte, e o tempo
    /// de morto não as gasta. As de travessia (<c>multiverse.</c>) também não mudam ninguém: só deixam o pedido (de atravessar, de juntar dois universos ou de tirar
    /// força da fenda), e quem o cumpre é o hospedeiro.</summary>
    private static readonly Dictionary<string, (string Carrier, string Target)> Declared = new()
    {
        ["bond.oath:"] = ("", "Health"),
        ["spell.move"] = ("", "Combat,CurrentLocation"), // #1371: empurra, e quem é empurrado sabe por quem
        ["spell.torment"] = ("", "Combat,CurrentLocation,Health,InnerNeeds,Personality,Psyche,TraitDrift"),
        ["spell.compel"] = ("Wallet", "Combat,Wallet"),
        ["spell.waykey"] = ("CurrentLocation", ""), // leva quem usa para casa; o par, que não é de casa nem amigo, fica
        ["bond.share:health"] = ("", "Health"),
        ["bond.share:hunger"] = ("", "HungerNeed"),
        ["bond.share:sleep"] = ("", "SleepNeed"),
        ["bond.share:social"] = ("", "SocialNeed"),
        ["bond.share:thirst"] = ("", "ThirstNeed"),
        ["carrier.health"] = ("Health", ""),
        ["carrier.hunger"] = ("HungerNeed", ""),
        ["carrier.sleep"] = ("SleepNeed", ""),
        ["carrier.social"] = ("SocialNeed", ""),
        ["carrier.thirst"] = ("ThirstNeed", ""),
        ["combat.beam"] = ("", "Combat,Health,InnerNeeds,Personality,Psyche,TraitDrift"),
        ["combat.burst"] = ("", "Combat,Health,InnerNeeds,Personality,Psyche,TraitDrift"),
        ["combat.grab"] = ("", "Combat"),
        ["combat.projectile"] = ("", "Combat,Health,InnerNeeds,Personality,Psyche,TraitDrift"),
        ["combat.strike:"] = ("", "Combat,Health,InnerNeeds,Personality,Psyche,TraitDrift"),
        ["control.body-swap"] = ("Personality", "Personality"),
        ["control.possess"] = ("", "Will"),
        ["mind.alter-trait:"] = ("", "Personality"),
        ["npc.force-action"] = ("", "ActionStartedAtTick,CurrentAction"),
        ["npc.health"] = ("", "Health"),
        ["npc.hunger"] = ("", "HungerNeed"),
        ["npc.sleep"] = ("", "SleepNeed"),
        ["npc.social"] = ("", "SocialNeed"),
        ["npc.teleport"] = ("", "CurrentLocation"),
        ["npc.thirst"] = ("", "ThirstNeed"),
        ["skill.copy:"] = ("Skills", ""),
        ["soul.hold-age"] = ("", "BirthDate"),
        ["soul.release"] = ("", "IsGhost"),
        ["soul.restore"] = ("", "DeathDate,Health,HungerNeed,InnerNeeds,SleepNeed,SocialNeed,ThirstNeed"),
        ["soul.restore-within"] = ("", "DeathDate,Health,HungerNeed,InnerNeeds,SleepNeed,SocialNeed,ThirstNeed"),
        ["transfer.health"] = ("Health", "Health"),
        ["transfer.hunger"] = ("HungerNeed", "HungerNeed"),
        ["transfer.lifespan-years"] = ("LifespanOffsetHours", "LifespanOffsetHours"),
        ["transfer.sleep"] = ("", "SleepNeed"),
        ["transfer.social"] = ("SocialNeed", "SocialNeed"),
        ["transfer.thirst"] = ("ThirstNeed", "ThirstNeed"),
    };

    /// <summary>O mundo fora das pessoas, sem o que todo uso mexe (o contador de usos e o de eventos, o sorteio).</summary>
    private static string Rest(WorldState world)
    {
        var root = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        foreach (string key in new[] { "Npcs", "NextHistoryEventId", "RngStreams" }) root.Remove(key);
        foreach (var carrier in root["ExtraordinaryCarriers"]!.AsArray()) carrier!.AsObject().Remove("UseCount");
        return root.ToJsonString();
    }

    private static long Energy(WorldState world) => world.ExtraordinaryCarriers.Sum(c => PowerEnergy.NowMilli(world, c));

    /// <summary>As que o uso não aplica: valem enquanto a pessoa as porta. Ao lado, quem as lê no motor e o teste que mostra a diferença.</summary>
    private static readonly Dictionary<string, (string ReadBy, Type Proof)> Passive = new()
    {
        ["area:radius:"] = ("AreaTargetResolver: quem os outros efeitos do poder alcançam", typeof(AreaTargetResolverTests)),
        ["area:region:"] = ("AreaTargetResolver: quem os outros efeitos do poder alcançam", typeof(AreaTargetResolverTests)),
        ["attribute.fertility"] = ("NatalitySystem: a chance de gravidez", typeof(FertilityMechanicTests)),
        ["attribute.lift"] = ("CarLift: quanto peso a pessoa ergue", typeof(Players.CarLift1369Tests)),
        ["attribute.perception"] = ("BehaviorDecisionSystem: a que distância percebe os outros", typeof(BehaviorPerceptionTests)),
        ["attribute.reaction-speed"] = ("NpcWakeScheduler: em quanto tempo volta a decidir", typeof(BehaviorPerceptionTests)),
        ["attribute.strength"] = ("ProductionSystem, CropSystem e o combate: a força do trabalho e do golpe", typeof(AttributeStrengthProductionTests)),
        ["body.native"] = ("PowerBody: o corpo de outra gravidade ou estrela", typeof(PowerOriginsTests)),
        ["combat.danger-sense"] = ("PowerCombat: esquiva do que vem", typeof(PowerCombatTests)),
        ["combat.resist"] = ("PowerCombat: a parte do dano que não entra", typeof(PowerCombatTests)),
        ["combat.weak"] = ("PowerCombat: o que entra a mais do dano a que o corpo é fraco", typeof(LivingWorld.Tests.Unit.Packs.HeroPacksTests)),
        ["perception.see-through"] = ("PowerWitness: quem enxerga o poder e o crime por trás da parede", typeof(PowerSightTests)),
        ["fauna.dominate:"] = ("FaunaPowerSystem: o animal que segue", typeof(FaunaMechanicTests)),
        ["fauna.infect-vector:"] = ("FaunaPowerSystem: o animal que leva a doença", typeof(FaunaMechanicTests)),
        ["flora.growth-rate:"] = ("FloraLifecycleSystem: o quanto a planta cresce", typeof(FloraMechanicTests)),
        ["gravity.self"] = ("ExtraordinaryLocomotion: o passo de quem pesa menos", typeof(GravityMechanicTests)),
        ["luck.capacity-bonus:"] = ("ExtraordinaryInvocationEngine e o combate: a chance de acertar", typeof(LuckMechanicTests)),
        ["movement.flight"] = ("ExtraordinaryLocomotion: a viagem sem estrada", typeof(ExtraordinaryLocomotionTests)),
        ["movement.speed-multiplier"] = ("ExtraordinaryLocomotion: a velocidade da viagem", typeof(ExtraordinaryLocomotionTests)),
        ["movement.trail"] = ("ObservableProjector: a aparência da corrida, só para a tela", typeof(LivingWorld.Tests.Unit.Packs.PresentationLoaderTests)),
        ["time.focus"] = ("PlayerService.Focus: o ritmo do relógio enquanto quem joga sozinho quer", typeof(PowerFocusTests)),
        ["time.scale"] = ("SimulationHost: o ritmo do relógio de quem joga sozinho", typeof(LivingWorld.Tests.Unit.Players.HighSpeedTests)),
        ["movement.sprint"] = ("PowerMobility e PlayerWalk: a corrida", typeof(PowerMobilityTests)),
        ["npc.reincarnate"] = ("NpcDeath e NatalitySystem: volta num recém-nascido", typeof(NpcInstantiationMechanicTests)),
        ["npc.split-on-death"] = ("NpcDeath: quem morre vira cópias", typeof(NpcInstantiationMechanicTests)),
        ["skill.learn-rate:"] = ("SkillPracticeSystem: o quanto a prática ensina", typeof(SkillMechanicTests)),
        ["soul.depart-after"] = ("Haunting: o fantasma parte sozinho no prazo", typeof(Afterlife217Tests)),
        ["soul.haunt"] = ("Haunting: o fantasma aparece onde morava", typeof(Afterlife217Tests)),
        ["soul.keep-bonds"] = ("PastLives: a quem a criança se afeiçoa sem saber por quê", typeof(Afterlife217Tests)),
        ["soul.keep-memories"] = ("PastLives: o que a criança lembra da outra vida", typeof(Afterlife217Tests)),
        ["soul.persist-as-ghost"] = ("NpcDeath: o morto fica como fantasma", typeof(SoulMechanicTests)),
        ["soul.see-spirits"] = ("Haunting: quem o porta percebe todo fantasma", typeof(Afterlife217Tests)),
    };

    /// <summary>A vila sem a configuração do extraordinário: o que sobra é só o que as pessoas viveram.</summary>
    private static string Life(WorldState world)
    {
        var root = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        foreach (string key in root.Select(p => p.Key).Where(k => k.Contains("Extraordinary")).ToList()) root.Remove(key);
        return root.ToJsonString();
    }

    [Fact]
    public void Every_primitive_of_the_catalog_can_be_used_in_a_living_village_and_touches_only_whom_it_declares()
    {
        var (world, clock, _) = Load(1, true);
        var wrong = new List<string>();
        world.AddFact(new Fact(new FactId(5), 0, WorldEventKind.Birth, [world.Npcs[0].Id], null, 0.9, "1"));

        for (int i = 0; i < Tokens.Count; i++)
        {
            clock.Run(world, 1);
            foreach (var asked in world.Multiverse!.Requests.ToArray()) world.TouchMultiverse().Answered(asked); // o que a vila pediu sozinha: o hospedeiro atende a cada rodada, e aqui não há um
            var (id, token, cost) = Tokens[i];
            long tick = world.CurrentDate.TotalHours;
            var alive = world.Npcs.Where(n => n.IsAlive && n.Household is not null).ToList();
            var (carrier, target) = (alive[i % alive.Count], alive[(i + alive.Count / 2) % alive.Count]);
            if (Catalog[i].Prefix == "soul.hold-age") target = alive.First(n => n.Id != carrier.Id && n.AgeYears(world.CurrentDate) is > 26 and < 60); // só segura quem passou da idade
            // quem sorteou o sentido de perigo se esquiva sozinho: o golpe que aqui tem de ferir vai em quem não o tem
            for (int next = 1; token.StartsWith("combat.", StringComparison.Ordinal) && Dodges(world, target); next++) target = alive[(i + alive.Count / 2 + next) % alive.Count];
            // o que a primitiva pede do mundo: necessidade para pagar, habilidade para copiar, fantasma para comungar, chão livre
            foreach (var stat in NpcStatAccessors.All)
            {
                stat.AddClamped(carrier, 50, tick);
                stat.Write(target, 80, tick); // quem recebe já no teto não mostra que subiu
            }
            world.FindHousehold(carrier.Household!.Value)!.Deposit(new ResourceType(9), 5);
            if (Catalog[i].Prefix == "skill.copy:") target.GainSkill(new SkillType(1), 100, 100); // só agora: quem copia já foi alvo antes
            target.SetCurrentAction(ActionType.Idle, tick - 1); // a ação forçada começa agora, não no mesmo tick da que já fazia
            target.SetHealth(80); // nem no teto nem perto da morte: ferir e curar aparecem
            target.SetHunger(80, tick); // quem já está no teto da fome não mostra que ela subiu
            foreach (var stat in NpcStatAccessors.All) if (stat.Read(target, tick) > 90) stat.Write(target, 90, tick); // nem o da sede, do sono ou da companhia
            if (token is "mind.commune" or "soul.release") target.BecomeGhost();
            var ctx = new TickContext(world, world.Rng, world.Scheduler);
            var field = OpenField(world, wall: Catalog[i].Prefix == ClimbMechanic.Key); // escalar pede uma parede ao lado
            carrier.ExitBuilding();
            TeleportMechanic.Move(world, ctx, carrier, field);
            TeleportMechanic.Move(world, ctx, target, new CellCoord(field.X + 1, field.Y));
            if (token.StartsWith("bond.oath:", StringComparison.Ordinal)) carrier.SetCurrentAction(ActionType.Idle, tick); // a condição dele é lida quando o poder chega, a qualquer hora do dia
            if (Catalog[i].Prefix is "spell.open" or "spell.mend") AtABrokenHome(world, ctx, carrier, target); // #1371: abrir pede porta fechada, e consertar pede obra machucada
            Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, carrier.Id, id).IsSuccess, token);
            if (token.StartsWith("bond.", StringComparison.Ordinal)) // o vínculo pede um par: quem usa cumpre o juramento, o outro o quebra
            {
                world.UpsertExtraordinaryCarrier(world.CarrierOf(carrier.Id)! with { BondPartnerId = target.Id });
                carrier.SetCurrentAction(ActionType.Idle, tick);
                target.SetCurrentAction(ActionType.Sleep, tick);
                foreach (var stat in NpcStatAccessors.All)
                {
                    stat.AddClamped(target, 100, tick); // quem está melhor cede: aqui, o par
                    stat.AddClamped(carrier, -40, tick);
                }
            }
            if (Catalog[i].Prefix is "soul.restore" or "soul.restore-within") // só quem morreu volta; sem herança, ninguém tem o que devolver
            {
                carrier.CreditWallet(target.Wallet);
                Assert.True(target.TryDebitWallet(target.Wallet).IsSuccess);
                foreach (var stat in NpcStatAccessors.All) stat.AddClamped(target, 10 - (int)stat.Read(target, tick), tick); // o corpo refeito não traz o que o matou
                NpcDeath.Apply(world, ctx, target, WorldEventKind.Accident);
            }
            var rift = Rift(world);
            if (token.StartsWith(MultiverseMechanic.MendPrefix, StringComparison.Ordinal)) world.TouchMultiverse().Reflect(rift); // fechar a fenda pede uma fenda aberta
            int deeds = Deeds(world).Count;
            var (people, money, stock) = (People(world, tick), Money(world), Stock(world));

            string? error = null;
            bool used = false;
            var (carrierBefore, targetBefore) = (Traits(carrier), Traits(target));
            bool scared = PsycheMechanic.AffectOf(world, target, tick) is { Fear: > 0 };
            string worldBefore = Rest(world);
            long energyBefore = Energy(world);
            var told = new Heard();
            ctx = new TickContext(world, world.Rng, world.Scheduler, told);
            ExtraordinaryInvocationResult? done = null;
            foreach (var cell in CellsAround(target.CurrentLocation))
            {
                var result = ExtraordinaryInvocationEngine.Invoke(world, ctx, new ExtraordinaryInvocation(1000 + i, carrier.Id, id, target.Id, TargetCell: cell));
                (used, error, done) = (result.IsSuccess, result.Error, result.Value);
                if (used) break;
            }
            if (Catalog[i].Prefix == "illness.ease:") // #305: a doença vive no corpo do sandbox (o bloco Needs) e nesta vila ninguém adoece: o dom recusa e diz por quê; o alívio de fato é de Faith305Tests
            {
                if (used || error?.Contains("não tem doença", StringComparison.Ordinal) != true) wrong.Add($"{token} em quem está são: {(used ? "foi usado" : error)}");
                continue;
            }

            if (Catalog[i].Prefix == "spell.disarm") // #1371: nesta vila ninguém lança com uma peça na mão; o desarme de fato é de PowerStudyTests
            {
                if (used || error?.Contains("não tem na mão", StringComparison.Ordinal) != true) wrong.Add($"{token} em quem está de mãos vazias: {(used ? "foi usado" : error)}");
                continue;
            }
            if (Catalog[i].Prefix == SpellEchoMechanic.Key) // #1371: só responde quem a pessoa perdeu, e quem usa não perdeu ninguém; o alívio de fato é de PowerLegendsTests
            {
                if (used || error?.Contains("não perdeu ninguém", StringComparison.Ordinal) != true) wrong.Add($"{token} em quem não perdeu ninguém: {(used ? "foi usado" : error)}");
                continue;
            }
            // #1504: planar pede altura e sumir pede sombra, e aqui se usa no chão, a qualquer hora; o uso de fato é de PowerStealth1504Tests
            if (!used && (Catalog[i].Prefix, error) is (GlideMechanic.Key, { } low) && low.Contains("pede altura", StringComparison.Ordinal)) continue;
            if (!used && Catalog[i].Prefix.StartsWith("stealth.shadow", StringComparison.Ordinal) && error!.Contains("luz demais", StringComparison.Ordinal)) continue;
            if (!used) { wrong.Add($"{token}: {error}"); continue; }

            if (done!.CostsPaid != 1) wrong.Add($"{token}: {done.CostsPaid} custos cobrados, era 1");
            bool passive = Passive.ContainsKey(Catalog[i].Prefix);
            if (passive != (done.EffectsApplied == 0)) wrong.Add($"{token}: {done.EffectsApplied} efeitos aplicados, e a lista das passivas diz {(passive ? "nenhum" : "algum")}");
            // quem não muda o corpo de ninguém muda o mundo ou o portador, ou responde (ler a mente, prever): o registro leva a resposta
            if (!passive && !cost && !Declared.ContainsKey(Catalog[i].Prefix) && worldBefore == Rest(world) && told.Events.Count(e => e.Kind == WorldEventKind.ExtraordinaryEffectApplied) < 2)
                wrong.Add($"{token} disse que funcionou e não mudou nada");
            if (Catalog[i].Prefix.StartsWith("multiverse.", StringComparison.Ordinal)) wrong.AddRange(AskedWrong(world, token, id, carrier.Id, rift, Deeds(world).Skip(deeds).ToList()));
            if (IncursionActs.Ongoing(world) is not null) world.TouchMultiverse().Reflect(rift with { EndMs = world.CurrentDate.TotalMilliseconds }); // as primitivas seguintes vivem sem ela
            // a energia acerta a hora dela em todo uso, então o que vale é a quantidade (as duas tiram 5: 5000 milésimos)
            if (token.StartsWith("energy.", StringComparison.Ordinal) && energyBefore - Energy(world) != 5000) wrong.Add($"{token} mudou a energia em {Energy(world) - energyBefore}");
            // só o que a primitiva declara muda em quem usa e em quem recebe, e muda de fato
            var (onCarrier, onTarget) = Declared.GetValueOrDefault(Catalog[i].Prefix, ("", ""));
            if (cost) onTarget = "SocialNeed"; // o poder que testa um custo tem npc.social:1 de efeito
            else onCarrier = string.Join(",", onCarrier.Split(',', StringSplitOptions.RemoveEmptyEntries).Append("SleepNeed").Distinct().Order(StringComparer.Ordinal)); // e o que testa um efeito custa sono
            var (carrierNow, targetNow) = (Changed(carrierBefore, Traits(carrier)), Changed(targetBefore, Traits(target)));
            // quem apanha pode fugir ou recuar: só então o lugar muda, e por vontade dele
            if (token.StartsWith("combat.", StringComparison.Ordinal) && target.Combat?.Reaction is CombatReaction.Flee or CombatReaction.CallHelp or CombatReaction.Recoil)
                targetNow = string.Join(",", targetNow.Split(',').Where(f => f != "CurrentLocation"));
            // quem volta da morte já não tem o emprego que tinha, e sente a perda: só então mudam
            if (targetBefore["DeathDate"] != "" && targetBefore["Employer"] != "" && target is { IsAlive: true, Employer: null })
                targetNow = string.Join(",", targetNow.Split(',').Where(f => f is not ("Employer" or "Psyche")));
            // quem traz de volta alguém que conhecia vê o morto de pé e reage (alegria ou medo): então a psique tem de mudar, e por isso; a de quem traz um desconhecido, não
            if (Catalog[i].Prefix is "soul.restore" or "soul.restore-within" && Knew(world, target, carrier))
            {
                onCarrier = string.Join(",", onCarrier.Split(',').Concat(carrier.InnerNeeds is null ? ["Psyche"] : ["InnerNeeds", "Psyche"]).Order(StringComparer.Ordinal)); // #147: quem sente relê as necessidades
                if (!Startled(carrier, target)) wrong.Add($"{token}: quem usou conhecia o morto e não guardou a volta dele");
            }
            // #147, #1370: e quem volta, ou sofre, sem nunca ter tido necessidades de dentro não tem o que reler (o par depende da ordem do catálogo)
            if ((Catalog[i].Prefix is "soul.restore" or "soul.restore-within" || token.StartsWith("spell.torment", StringComparison.Ordinal)) && target.InnerNeeds is null)
                onTarget = string.Join(",", onTarget.Split(',').Where(f => f != "InnerNeeds"));
            // #1371: a vontade dobrada pode resistir: não perde nada, e se sente traída; a luz guardiã tira o medo de quem o tem
            if (Catalog[i].Prefix == SpellCompelMechanic.Key && !PowerCombat.IsHeld(world, target)) (onCarrier, onTarget) = ("SleepNeed", target.InnerNeeds is null ? "Combat,Personality,Psyche,TraitDrift" : "Combat,InnerNeeds,Personality,Psyche,TraitDrift");
            if (Catalog[i].Prefix == SpellGuardMechanic.Key && scared) onTarget = "Psyche";
            if ((carrierNow, targetNow) != (onCarrier, onTarget)) wrong.Add($"{token} mudou em quem usa [{carrierNow}] e em quem recebe [{targetNow}]; o declarado é [{onCarrier}] e [{onTarget}]");
            if (money != Money(world)) wrong.Add($"{token} mudou o dinheiro da vila");
            if (Catalog[i].Target != "household" && stock != Stock(world)) wrong.Add($"{token} mudou o estoque da vila");
            if (Catalog[i].Target is not ("area" or "world"))
                wrong.AddRange(People(world, tick).Where(p => people.TryGetValue(p.Key, out var was) && was != p.Value && p.Key != carrier.Id && p.Key != target.Id).Select(p => $"{token} mudou {p.Key}"));
            Assert.NotEmpty(WorldSnapshot.CanonicalHash(world));
        }
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    /// <summary>Os dois à porta trancada de uma casa machucada.</summary>
    private static void AtABrokenHome(WorldState world, TickContext ctx, Npc carrier, Npc target)
    {
        var home = world.Buildings.First(b => LivingWorld.Simulation.Objects.Doors.FrontOf(b) is not null && b.UnderWork is null);
        var front = LivingWorld.Simulation.Objects.Doors.FrontOf(home)!.Value;
        home.TakeDamage(300);
        world.SetDoor(new LivingWorld.Simulation.Objects.DoorMark { Building = home.Id.Value, Ax = front.A.X, Ay = front.A.Y, Bx = front.B.X, By = front.B.Y, State = LivingWorld.Simulation.Objects.Doors.Locked, Who = -1, Why = LivingWorld.Simulation.Objects.Doors.WhyNight }, LivingWorld.Simulation.Objects.Doors.Open);
        var step = LivingWorld.Simulation.Players.PlayerGround.DoorOf(home)!.Value.Doorstep;
        TeleportMechanic.Move(world, ctx, carrier, step);
        TeleportMechanic.Move(world, ctx, target, step);
    }

    /// <summary>A quem a volta de <paramref name="dead"/> diz respeito: a família, a casa, quem lhe queria bem e quem ele conhecia (os que <c>ReturnNews</c> avisa).</summary>
    private static bool Knew(WorldState world, Npc dead, Npc other) =>
        world.RelationshipTargetsOf(dead.Id).Contains(other.Id) || LivingWorld.Simulation.Players.Disappearance.CloseBonds(world, dead, world.Players).Any(b => b.Id == other.Id);

    private static bool Startled(Npc npc, Npc dead) => npc.Psyche?.Memories.Any(m => m.Kind == LivingWorld.Domain.Cognition.LifeEventKind.DeadReturned && m.Other == dead.Id.Value) == true;

    /// <summary>A reação de quem devolve a alma é de quem conhecia o morto, não do poder: o mesmo par, o mesmo uso, e só o laço muda. No teste do catálogo o par sai da
    /// vila, e se os dois se conhecem depende de como ela viveu; aqui os dois casos sempre acontecem.</summary>
    [Theory]
    [InlineData("soul.restore", true)]
    [InlineData("soul.restore", false)]
    [InlineData("soul.restore-within", true)]
    [InlineData("soul.restore-within", false)]
    public void Who_brings_back_the_dead_is_moved_only_by_someone_known(string prefix, bool known)
    {
        var (world, _, _) = Load(1, true, only: t => t.StartsWith("soul.restore", StringComparison.Ordinal));
        long tick = world.CurrentDate.TotalHours;
        string id = Tokens[Catalog.ToList().FindIndex(p => p.Prefix == prefix)].Id;
        var alive = world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 18).ToList();
        var (user, dead) = (from a in alive from b in alive where a.Id != b.Id && !Knew(world, a, b) && !Knew(world, b, a) select (a, b)).First();
        if (known) world.GetOrCreateRelationship(new LivingWorld.Domain.Population.Family.RelationshipKey(dead.Id, user.Id), tick);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, user.Id, id).IsSuccess);
        NpcDeath.Apply(world, ctx, dead, WorldEventKind.Accident);
        TeleportMechanic.Move(world, ctx, dead, user.CurrentLocation);
        var before = Traits(user);

        var result = ExtraordinaryInvocationEngine.Invoke(world, ctx, new ExtraordinaryInvocation(1, user.Id, id, dead.Id));

        Assert.True(result.IsSuccess, result.Error);
        Assert.True(dead.IsAlive);
        Assert.Equal(known, Knew(world, dead, user));
        Assert.Equal(known, Changed(before, Traits(user)).Split(',').Contains("Psyche"));
        Assert.Equal(known, Startled(user, dead));
    }

    private static bool Dodges(WorldState world, Npc npc) =>
        world.CarrierOf(npc.Id) is { } power && Tokens.Any(t => power.PowerIds.Contains(t.Id) && t.Token.StartsWith("combat.danger-sense", StringComparison.Ordinal));

    private static IReadOnlyList<IncursionDeed> Deeds(WorldState world) => [.. world.Multiverse!.Deeds ?? []];

    /// <summary>A incursão que o hospedeiro mostra a este mundo, na primeira etapa.</summary>
    private static WorldIncursion Rift(WorldState world)
    {
        var rules = IncursionActs.RulesOf(world)!;
        var order = rules.Causes.First(c => c.Kind == IncursionCauseKind.Order);
        return new WorldIncursion("incursion-1", order.Id, order.Name, 4242, "O outro mundo", world.CurrentDate.TotalMilliseconds, IncursionReaction.SpotFor(world, "incursion-1"), rules.Stages);
    }

    /// <summary>O pedido é um só, de quem usou, e do tipo que a primitiva declara: atravessar (por este poder; só o salto diz a que instante volta), juntar dois
    /// universos (com a causa e a força) ou tirar força da fenda aberta.</summary>
    private static IEnumerable<string> AskedWrong(WorldState world, string token, string power, NpcId carrier, WorldIncursion rift, List<IncursionDeed> deeds)
    {
        var crossings = world.Multiverse!.Requests;
        long now = world.CurrentDate.TotalMilliseconds;
        IncursionDeed? asked = MultiverseMechanic.Tear.TryParse(token, out int force)
            ? new IncursionDeed(IncursionDeedKind.Tear, force / 100.0, now, IncursionActs.RulesOf(world)!.Causes.First(c => c.Kind == IncursionCauseKind.Being).Id, null, carrier, null)
            : MultiverseMechanic.Mend.TryParse(token, out int relief) ? new IncursionDeed(IncursionDeedKind.Mend, relief / 100.0, now, null, rift.Id, carrier, null) : null;
        if (asked is not null)
        {
            if (!deeds.Select(d => d with { Number = 0 }).SequenceEqual([asked])) yield return $"{token} deixou [{string.Join("; ", deeds)}]; o declarado é {asked}";
            if (crossings.Count != 0) yield return $"{token} pediu uma travessia";
            yield break;
        }
        if (!(crossings is [var crossing] && (crossing.Npc, crossing.Source, crossing.ToMs is null) == (carrier, power, token == MultiverseMechanic.CrossToken)))
            yield return $"{token} não deixou um pedido de travessia de quem o usou";
        if (deeds.Count != 0) yield return $"{token} mexeu na fronteira entre os universos";
    }

    /// <summary>O chão livre mais longe de todo mundo: quem não é da dupla não está perto por acaso.</summary>
    /// <remarks>E com a linha livre: o raio atinge todos nela até uma parede.</remarks>
    private static CellCoord OpenField(WorldState world, bool wall = false) =>
        (from x in Enumerable.Range(1, world.Map.Width - 3) from y in Enumerable.Range(1, world.Map.Height - 2) select new CellCoord(x, y))
        .OrderByDescending(c => world.Npcs.Min(n => Math.Max(Math.Abs(n.CurrentLocation.X - c.X), Math.Abs(n.CurrentLocation.Y - c.Y))))
        .First(c => world.Npcs.All(n => Math.Abs(n.CurrentLocation.Y - c.Y) > 1) && Enumerable.Range(0, 2).All(d => TeleportMechanic.DestinationError(world, new CellCoord(c.X + d, c.Y), world.Npcs[0]) is null)
            && (!wall || CellsAround(c).Skip(1).Take(8).Any(n => (n.X == c.X || n.Y == c.Y) && LivingWorld.Simulation.Players.PlayerGround.BuildingIdAt(world, n) is not null)));

    private static IEnumerable<CellCoord> CellsAround(CellCoord at) =>
        from r in Enumerable.Range(0, 5)
        from dx in Enumerable.Range(-r, 2 * r + 1)
        from dy in Enumerable.Range(-r, 2 * r + 1)
        where Math.Max(Math.Abs(dx), Math.Abs(dy)) == r
        select new CellCoord(at.X + dx, at.Y + dy);

    [Fact]
    public void Turned_off_the_village_lives_exactly_as_if_the_powers_were_never_written_and_turned_on_it_does_not()
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var (off, offClock, offHeard) = Load(seed, false);
            var (none, noneClock, _) = Load(seed, null);
            var (on, onClock, onHeard) = Load(seed, true);

            offClock.Run(off, 20 * 24);
            noneClock.Run(none, 20 * 24);
            onClock.Run(on, 20 * 24);

            Assert.Empty(off.ExtraordinaryCarriers);
            Assert.Empty(offHeard.Events);
            Assert.True(Life(none) == Life(off), $"seed {seed}: o bloco desligado mexeu na vila");
            Assert.NotEmpty(on.ExtraordinaryCarriers);
            Assert.NotEmpty(onHeard.Events);
            Assert.Contains(onHeard.Events, e => e.Kind == WorldEventKind.ExtraordinaryEffectApplied);
            long now = on.CurrentDate.TotalHours;
            var (lived, would) = (People(on, now), People(none, now)); // as pessoas, não o contador de eventos, que muda sozinho
            Assert.True(would.Any(p => !lived.TryGetValue(p.Key, out var other) || other != p.Value), $"seed {seed}: os poderes ligados não mudaram a vida de ninguém");
        }
    }

    /// <summary>Só os sistemas do extraordinário no relógio, com poderes que agem sozinhos: sem lavoura nem mesa, o estoque de cada casa e oficina tem de ficar parado.</summary>
    [Fact]
    public void Powers_alone_neither_create_nor_consume_stock_or_money()
    {
        foreach (string mode in new[] { "Active", "Passive" })
        {
            var (world, whole, _) = Load(1, true, mode);
            whole.Run(world, 24); // a vila acorda e quem tem poder o recebe
            var systems = whole.Systems.Where(s => s.GetType().Namespace!.Contains(".Extraordinary")).ToList();
            Assert.Contains(systems, s => s is ExtraordinaryPassiveTickSystem);
            Assert.NotEmpty(world.ExtraordinaryCarriers);
            var (stock, money) = (Stock(world), Money(world));

            var alone = new WorldClock(systems);
            for (int hour = 1; hour <= 90 * 24; hour++)
            {
                alone.Run(world, 1);
                Assert.True((stock, money) == (Stock(world), Money(world)), $"{mode}, hora {hour}: estoque {stock} → {Stock(world)}, dinheiro {money} → {Money(world)}");
            }
        }
    }

    /// <summary>Confere o estoque em volta de cada uso de poder, no meio da vida da vila: do pedido ao último efeito, sem nada no meio.</summary>
    private sealed class StockAroundEachUse(WorldState world) : IWorldEventSink
    {
        private long _before;
        private string _use = "";
        public Dictionary<string, int> Applied { get; } = [];
        public Dictionary<WorldEventKind, int> Seen { get; } = [];
        public List<string> Wrong { get; } = [];

        public void Record(WorldEvent evt)
        {
            Seen[evt.Kind] = Seen.GetValueOrDefault(evt.Kind) + 1;
            if (evt.Kind == WorldEventKind.ExtraordinaryUseAttempted) (_before, _use) = (Stock(world), evt.Payload);
            if (evt.Kind != WorldEventKind.ExtraordinaryEffectApplied) return;
            string token = evt.Payload[(evt.Payload.LastIndexOf('|') + 1)..];
            Applied[token] = Applied.GetValueOrDefault(token) + 1;
            bool mayMove = Catalog.Any(p => p.Target == "household" && _use.Contains($"|{Tokens[Catalog.ToList().IndexOf(p)].Id}|", StringComparison.Ordinal));
            if (!mayMove && _before != Stock(world)) Wrong.Add($"tick {evt.Tick}: {evt.Payload} levou o estoque de {_before} a {Stock(world)}");
        }
    }

    /// <summary>A vila inteira, com todos os sistemas e gente de poder que o usa, por 10 anos, com a conta a cada tick: nenhuma moeda aparece nem some fora da cunhagem
    /// e da destruição registradas, e nenhum uso mexe no estoque sem declarar.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [Trait("Category", "Scenario")]
    public void Ten_years_of_a_village_with_powers_create_and_lose_no_money_and_no_use_moves_stock(ulong seed)
    {
        var (world, loaded, _) = Load(seed, true);
        var watch = new StockAroundEachUse(world);
        var clock = new WorldClock(loaded.Systems, sink: watch);
        long money = Money(world), ticks = 10L * world.Calendar.HoursPerYear;
        for (long tick = 1; tick <= ticks; tick++)
        {
            clock.Run(world, 1);
            if (money != Money(world)) Assert.Fail($"tick {tick}: {Money(world) - money} a mais");
        }
        Assert.Empty(watch.Wrong);
        Assert.True(watch.Applied.Values.Sum() > 0, "ninguém usou poder nenhum em 10 anos");
        output.WriteLine($"{watch.Applied.Values.Sum()} efeitos aplicados: {string.Join(", ", watch.Applied.OrderByDescending(a => a.Value).Select(a => $"{a.Key} {a.Value}"))}");
    }

    /// <summary>#217: com um poder para cada primitiva, dez anos podem passar sem que ninguém use um de alma. Aqui só existem os que alcançam a morte, com a
    /// mesma conta a cada tick: quem volta, a herança que volta com ele, o fantasma e quem renasce não criam nem somem com nada.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [Trait("Category", "Scenario")]
    public void Ten_years_of_a_village_whose_powers_reach_death_create_and_lose_no_money(ulong seed)
    {
        var (world, loaded, _) = Load(seed, true, only: t => t.StartsWith("soul.", StringComparison.Ordinal));
        var watch = new StockAroundEachUse(world);
        var clock = new WorldClock(loaded.Systems, sink: watch);
        long money = Money(world), ticks = 10L * world.Calendar.HoursPerYear;
        // quem segura o poder de trazer de volta depende de alguém morrer perto dele: a semente em que a década passou sem isso segue, com a mesma conta a cada tick, até acontecer
        for (long tick = 1; tick <= ticks || tick <= 2 * ticks && !watch.Seen.ContainsKey(WorldEventKind.DeadReturned); tick++)
        {
            clock.Run(world, 1);
            if (money != Money(world)) Assert.Fail($"tick {tick}: {Money(world) - money} a mais");
        }
        output.WriteLine($"{string.Join(", ", watch.Applied.Select(a => $"{a.Key} {a.Value}"))} | {string.Join(", ", new[] { WorldEventKind.DeadReturned, WorldEventKind.EstateReclaimed, WorldEventKind.GhostNoticed, WorldEventKind.GhostDeparted, WorldEventKind.HouseAbandoned, WorldEventKind.PastLifeRecalled }.Select(k => $"{k} {watch.Seen.GetValueOrDefault(k)}"))} | vivos {world.Npcs.Count(n => n.IsAlive)} de {world.Npcs.Count}");
        Assert.Empty(watch.Wrong);
        Assert.True(watch.Seen.GetValueOrDefault(WorldEventKind.DeadReturned) > 0, "ninguém voltou em 20 anos");
    }
}
