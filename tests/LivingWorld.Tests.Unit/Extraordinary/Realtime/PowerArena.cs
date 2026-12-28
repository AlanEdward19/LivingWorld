using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;
using static LivingWorld.Tests.Unit.Players.PlayerWalkTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: vila com poderes descritos só pelo JSON do teste. Tudo o que o teste prova vem do dado passado aqui.</summary>
internal sealed class PowerArena
{
    public const int Fine = 50;

    public required WorldState World { get; init; }
    public required WorldClock Clock { get; init; }
    public required AllEvents Sink { get; init; }
    public required TickContext Ctx { get; init; }
    public required PlayerService Service { get; init; }
    public required Npc Hero { get; init; }
    public required Npc Other { get; init; }

    public ExtraordinaryCarrierState State => World.CarrierOf(Hero.Id)!;

    public double Energy => PowerEnergy.NowMilli(World, State) / 1000.0;

    public static ExtraordinaryScenarioData Load(string descriptors, string block = "")
    {
        var loaded = ExtraordinaryScenarioLoader.Load($$"""{ "Extraordinary": { "Enabled": true, "Descriptors": [{{descriptors}}]{{(block.Length > 0 ? ", " + block : "")}} } }""");
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value!;
    }

    public static string? LoadError(string descriptors, string block = "") =>
        ExtraordinaryScenarioLoader.Load($$"""{ "Extraordinary": { "Enabled": true, "Descriptors": [{{descriptors}}]{{(block.Length > 0 ? ", " + block : "")}} } }""").Error;

    /// <summary>Um descritor mínimo: <paramref name="extra"/> são os campos que o teste quer provar.</summary>
    public static string Power(string id, string effects = "\"attribute.strength:1\"", string mode = "Active", string costs = "", string extra = "") =>
        $$"""{ "Id": "{{id}}", "Source": "teste", "Mode": "{{mode}}", "Reliability": "Guaranteed", "Effects": [{{effects}}], "Costs": [{{costs}}]{{(extra.Length > 0 ? ", " + extra : "")}} }""";

    /// <summary>A vila depois de quatro dias, com duas pessoas de casas diferentes em chão aberto (a segunda <paramref name="apart"/> células a leste) e
    /// o poder <paramref name="power"/> na primeira.</summary>
    public static PowerArena Of(ulong seed, string descriptors, string power, int apart = 2, bool player = true, Func<PlayerRules, PlayerRules>? rules = null,
        LivingWorld.Domain.Cities.CityLayoutRules? layout = null, string block = "", LivingWorld.Domain.Objects.ObjectCatalog? objects = null, LivingWorld.Domain.History.HistoryRules? history = null,
        LivingWorld.Domain.Climate.ClimateRules? climate = null, LivingWorld.Domain.Cosmos.CosmosRules? cosmos = null)
    {
        var data = Load(descriptors, block);
        // #189: a arena supõe chão aberto em volta das seeds escolhidas; o pátio de lenha põe um prédio a mais ali
        var (world, _) = ScenarioRunner.Create(seed, 40, extraordinary: data, cityLayout: layout, objectCatalog: objects, historyRules: history, climateRules: climate, hearthRules: LivingWorld.Domain.Hearth.HearthRules.Disabled);
        if (cosmos is not null) world.UseCosmos(cosmos);
        world.UsePlayers((rules ?? (r => r))(NoPace));
        var sink = new AllEvents();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: data), sink: sink);
        clock.Run(world, 12);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        var hero = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18);
        var other = world.Npcs.First(n => n.IsAlive && n.Id != hero.Id && n.AgeYears(world.CurrentDate) >= 18 && n.Household != hero.Household
            && !world.Relationships.ContainsKey(new LivingWorld.Domain.Population.Family.RelationshipKey(hero.Id, n.Id)));
        var start = OpenRun(world, hero, Math.Max(4, apart + 2));
        Place(world, hero, start);
        Place(world, other, new CellCoord(start.X + apart, start.Y));
        hero.SetHealth(100);
        other.SetHealth(100);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, hero.Id, power).IsSuccess);
        var service = new PlayerService(sink);
        if (player) Assert.True(service.Incarnate(world, hero.Id, "alan", PossessionMode.Full).IsSuccess);
        sink.Events.Clear();
        return new PowerArena { World = world, Clock = clock, Sink = sink, Ctx = ctx, Service = service, Hero = hero, Other = other };
    }

    /// <summary>Avança <paramref name="ms"/> de mundo em passos finos de 50 ms.</summary>
    public void Fast(int ms)
    {
        if (World.TickDeltaMs != Fine) Assert.True(Service.SetTickDelta(World, "admin", Fine).IsSuccess);
        for (int i = 0; i < ms / Fine; i++) Clock.Tick(World, Fine);
    }

    /// <summary>Tira de perto de <paramref name="at"/> quem está ao ar livre e não é da cena: quem trabalha no campo tem o corpo no posto dele, e ali um
    /// estouro o pega (#722).</summary>
    public void ClearOutdoors(CellCoord at, double meters, params Npc[] keep)
    {
        foreach (var npc in World.Npcs.Where(n => n.IsAlive && n.Id != Hero.Id && n.Id != Other.Id && !keep.Contains(n) && PlayerGround.InsideBuilding(World, n) is null).ToList())
        {
            var pose = PlayerGround.PoseOf(World, npc);
            double dx = pose.X - at.X, dy = pose.Y - at.Y;
            if (Math.Sqrt(dx * dx + dy * dy) * World.Players.CellM <= meters) Place(World, npc, new CellCoord(1, 1));
        }
    }

    public string Hash() => WorldSnapshot.CanonicalHash(World);
}
