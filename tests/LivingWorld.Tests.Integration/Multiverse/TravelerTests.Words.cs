using System.Text.Json.Nodes;
using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Integration.Multiverse;

// #756: ofício, habilidade e carga de quem chega de um universo de outro período, pela correspondência que os dois declaram.
public partial class TravelerTests
{
    private const int Forge = 3, Farm = 1; // habilidades e ofícios do cenário de teste
    private static readonly CatalogWords Village = new()
    {
        Professions = [new(1, "lavoura"), new(2, "forja", "Ferreiro")],
        Skills = [new(Farm, "lavoura"), new(Forge, "forja", "Forja")],
        Resources = [new(1, "comida"), new(3, "ferro", "Ferro")],
    };

    /// <summary>Lá os números são outros; não há forja, e o mais parecido com ela é a solda.</summary>
    private static readonly CatalogWords Station = new()
    {
        Professions = [new(2, "lavoura")],
        Skills = [new(7, "lavoura"), new(8, "solda", null, ["forja"])],
        Resources = [new(2, "comida")],
    };

    private static MultiverseHost World(string period, CatalogWords? words, ulong seed)
    {
        var host = new MultiverseHost(rules: Easy with { Words = words }, seed: seed);
        host.World.AssignPeriod(period);
        host.Live(2);
        return host;
    }

    private static Npc Smith(MultiverseHost host, int resource, long quantity)
    {
        var npc = Adult(host.World);
        npc.TakeCarried();
        npc.SwitchProfession(new ProfessionType(1));
        npc.GainSkills([.. npc.Skills.Values.Select(s => (new SkillType(s.Key), -1000.0))], 100); // só o que o teste mede
        npc.GainSkills([(new SkillType(Farm), 20), (new SkillType(Forge), 50)], 100);
        Assert.True(npc.PickUp(new ResourceType(resource), quantity).IsSuccess);
        host.World.RecordResourceProduced(new ResourceType(resource), quantity);
        return npc;
    }

    private static (Npc Body, List<LeftBehind> Lost, string Told) Cross(MultiverseHost from, Npc npc, MultiverseHost to)
    {
        var capsule = Crossing.Leave(from.World, Context(from.World), npc, to.World.Seed);
        Crossing.Settle(from.World, capsule.CrossingId);
        var lost = new List<LeftBehind>();
        var sink = new BufferingWorldEventSink();
        var body = Crossing.Arrive(to.World, new TickContext(to.World, to.World.Rng, to.World.Scheduler, sink), capsule, lost);
        return (body, lost, sink.EventsAt(to.World.CurrentDate.TotalHours).Single(e => e.Kind == WorldEventKind.TravelerArrived).Payload);
    }

    [Fact]
    public void Traveler_between_periods_with_declared_pairs_keeps_trade_skill_and_cargo()
    {
        using var home = World("vila", Village, 690);
        using var station = World("estacao", Station, 77);
        var npc = Smith(home, resource: 1, quantity: 4);
        long there = Made(station, 2);
        var (body, lost, _) = Cross(home, npc, station);
        Assert.Equal((2, 2, 4L), (body.Profession.Id, body.CarriedResourceId, body.CarriedQuantity));
        Assert.Equal((20.0, 50.0), (body.Skills.Get(new SkillType(7)), body.Skills.Get(new SkillType(8)))); // a forja virou o mais parecido
        Assert.Equal(there + 4, Made(station, 2));
        Assert.Equal(0, npc.CarriedQuantity);
        Assert.Empty(lost);
        station.Live(3);
        Assert.Equal(WorldSnapshot.CanonicalHash(station.World), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(station.World))));
    }

    /// <summary>Com <c>Invention.Cargo</c>, o que vai nas mãos é uma linha do inventário, e não o campo do corpo (#176).</summary>
    [Theory]
    [InlineData(true, true, Hands.Own)]
    [InlineData(true, false, Hands.Own)]
    [InlineData(false, true, Hands.Own)]
    [InlineData(true, true, Hands.Work)] // o material de obra já saiu da conta ao ser pego
    public void Cargo_kept_in_the_one_inventory_crosses_like_any_other(bool homeCargo, bool stationCargo, byte owner)
    {
        using var home = World("vila", Village, 690);
        using var station = World("estacao", Station, 77);
        if (homeCargo) OneInventory(home.World);
        if (stationCargo) OneInventory(station.World);
        var npc = Smith(home, resource: 1, quantity: 4);
        if (homeCargo)
        {
            npc.TakeCarried();
            Assert.True(Hands.PickUp(home.World, npc, new ResourceType(1), 4, 10, owner).IsSuccess);
        }
        long there = Made(station, 2), spent = Spent(home, 1);
        var (body, lost, _) = Cross(home, npc, station);
        Assert.Equal((0, 0L), Hands.Of(home.World, npc)); // não fica uma cópia em casa
        Assert.Equal(spent + (owner == Hands.Work ? 0 : 4), Spent(home, 1));
        Assert.Equal((2, 4L), Hands.Of(station.World, body));
        Assert.Equal(!stationCargo, body.IsCarrying); // chega no inventário que vale lá
        Assert.Equal(there + 4, Made(station, 2));
        Assert.Empty(lost);

        var back = Cross(station, body, home).Body; // e de volta ao próprio corpo
        Assert.Equal((npc.Id, (1, 4L)), (back.Id, Hands.Of(home.World, back)));
        Assert.Equal((0, 0L), Hands.Of(station.World, body));
    }

    /// <summary>#1031: o lanche e a água vão com a pessoa, na ida, na volta e quando a travessia se desfaz, e a conta fecha dos dois lados. O que ela deixou pousado em casa fica.</summary>
    [Fact]
    public void Snack_goes_along_and_is_counted_once_on_each_side()
    {
        using var home = World("vila", Village, 690);
        using var station = World("estacao", Station, 77);
        foreach (var world in new[] { home.World, station.World }) OneInventory(world);
        var npc = Smith(home, resource: 1, quantity: 4);
        npc.TakeCarried();
        long id = npc.Id.Value;
        while (home.World.Invention!.Carried.FirstOrDefault(c => c.NpcId == id) is { Quantity: > 0 } old) home.World.Invention.Carry(id, old.ResourceId, -old.Quantity, old.Owner);
        home.World.Invention.Carry(id, 1, 2);
        home.World.Invention.Carry(id, 3, 1);
        home.World.Invention.Carry(id, 1, 5, (byte)(Hands.Work | Hands.Laid));
        long spent = Spent(home, 1), made = Made(station, 2);
        var (body, lost, _) = Cross(home, npc, station);
        Assert.Equal([(1, 5)], home.World.Invention.Carried.Where(c => c.NpcId == id).Select(c => (c.ResourceId, c.Quantity)));
        Assert.Equal([(2, 2)], station.World.Invention!.Carried.Where(c => c.NpcId == body.Id.Value).Select(c => (c.ResourceId, c.Quantity)));
        Assert.Equal((spent + 2, made + 2), (Spent(home, 1), Made(station, 2)));
        Assert.Equal((LeftBehind.Resource, 3, 1L), Assert.Single(lost) is var left ? (left.Kind, left.Id, left.Quantity) : default); // lá não há ferro

        long back = Made(home, 1);
        npc = Cross(station, body, home).Body;
        Assert.Equal(back + 2, Made(home, 1));
        Assert.Contains(home.World.Invention.Carried, c => (c.NpcId, c.ResourceId, c.Quantity, c.Owner) == (id, 1, 2, Hands.Pack));

        Crossing.Leave(home.World, Context(home.World), npc, station.World.Seed);
        Crossing.Undo(home.World, Context(home.World), home.World.Multiverse!.Absent.Single(a => a.Home == npc.Id));
        Assert.Contains(home.World.Invention.Carried, c => (c.NpcId, c.ResourceId, c.Quantity, c.Owner) == (id, 1, 2, Hands.Pack));
        Assert.Equal((back + 4, spent + 4), (Made(home, 1), Spent(home, 1)));
        Assert.Equal(WorldSnapshot.CanonicalHash(home.World), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(home.World))));
    }

    [Fact]
    public void Key_kept_in_the_one_inventory_opens_the_way_and_is_spent()
    {
        using var host = new MultiverseHost(rules: Easy with { Artifacts = [new TravelArtifact(Relic, Consumed: true)] });
        host.Live(2);
        OneInventory(host.World);
        var npc = Adult(host.World);
        Hands.Take(host.World, npc);
        Assert.Null(CrossingMeans.Of(host.World, npc, jump: true));
        Assert.True(Hands.PickUp(host.World, npc, new ResourceType(Relic), 2, 10).IsSuccess);
        var means = CrossingMeans.Of(host.World, npc, jump: true);
        Assert.Equal(Relic, means!.Artifact!.ResourceId);

        var paid = new CrossingPrice([], CrossingMeans.Spend(host.World, npc, means.Artifact, ResolutionResult.Success));
        Assert.Equal((Relic, 1L), Hands.Of(host.World, npc));
        CrossingRoll.CallOff(host.World, Context(host.World), npc, paid); // a passagem recusada devolve o que custou
        Assert.Equal((Relic, 2L), Hands.Of(host.World, npc));
        Assert.False(npc.IsCarrying);
    }

    private static void OneInventory(WorldState world) => world.UseInvention(new CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules));

    [Fact]
    public void What_has_no_pair_stays_behind_and_the_result_says_so()
    {
        using var home = World("vila", Village, 690);
        using var station = World("estacao", Station with { Professions = [], Skills = [new(7, "lavoura")] }, 77);
        var npc = Smith(home, resource: 3, quantity: 4);
        long made = Made(station, 3);
        var (body, lost, told) = Cross(home, npc, station);
        Assert.Equal((ProfessionType.None, 0L, 0.0), (body.Profession, body.CarriedQuantity, body.Skills.Get(new SkillType(Forge))));
        Assert.Equal([new("profession", 1, "lavoura"), new("skill", Forge, "Forja"), new("resource", 3, "Ferro", 4)], lost);
        Assert.Equal("Não existe aqui e ficou para trás: o ofício (lavoura); uma habilidade (Forja); 4 de Ferro.", LeftBehind.Tell(lost));
        Assert.Equal(made, Made(station, 3));
        Assert.EndsWith("|profession:1:0,skill:3:0,resource:3:4", told);
    }

    /// <summary>O que lá não se usa a pessoa não desaprende, e o que ela pratica do parecido é o que ela traz: ir e voltar não ensina sozinho.</summary>
    [Fact]
    public void Knowledge_without_a_pair_waits_and_comes_home_whole()
    {
        using var home = World("vila", Village with { Skills = [.. Village.Skills, new(9, "solda")] }, 690);
        using var station = World("estacao", Station, 77);
        var npc = Smith(home, 1, 1);
        var (body, _, _) = Cross(home, npc, station);
        Assert.Equal(new KeptSkill("forja", 50), Assert.Single(station.World.Multiverse!.WaitingOf(body.Id)!.Kept));
        body.GainSkill(new SkillType(8), 6, 100);
        var (back, lost, _) = Cross(station, body, home);
        Assert.Equal(npc.Id, back.Id);
        Assert.Equal((20.0, 50.0, 6.0), (back.Skills.Get(new SkillType(Farm)), back.Skills.Get(new SkillType(Forge)), back.Skills.Get(new SkillType(9))));
        Assert.Empty(lost);
    }

    /// <summary>Um terceiro mundo que conhece a forja a recebe de quem passou por um que não a tinha.</summary>
    [Fact]
    public void Knowledge_that_waited_wakes_where_it_exists()
    {
        using var home = World("vila", Village, 690);
        using var station = World("estacao", Station with { Skills = [new(7, "lavoura")] }, 77);
        using var third = World("outra", new CatalogWords { Skills = [new(5, "forja")] }, 78);
        var (body, _, _) = Cross(home, Smith(home, 1, 1), station);
        var (there, _, _) = Cross(station, body, third);
        Assert.Equal(50.0, there.Skills.Get(new SkillType(5)));
        Assert.Equal([new KeptSkill("lavoura", 20)], third.World.Multiverse!.WaitingOf(there.Id)!.Kept);
    }

    /// <summary>Quem volta ao próprio corpo continua sabendo o que a vila não usa, e o que lá era emprestado continua emprestado.</summary>
    [Fact]
    public void Knowledge_learned_abroad_waits_at_home_too_and_reaches_a_third_world()
    {
        using var home = World("vila", Village with { Skills = [new(Farm, "lavoura"), new(Forge, "forja", "Forja", ["solda"])] }, 690);
        using var station = World("estacao", new CatalogWords { Skills = [new(8, "solda")] }, 77);
        using var third = World("outra", new CatalogWords { Skills = [new(5, "forja"), new(6, "solda")] }, 78);
        var (abroad, _, _) = Cross(home, Smith(home, 1, 1), station);
        abroad.GainSkill(new SkillType(8), 80, 100);
        var (back, _, _) = Cross(station, abroad, home);
        Assert.Null(home.World.Multiverse!.LinkOf(back.Id)); // é daqui: não há vínculo que guarde
        Assert.Equal(80.0, back.Skills.Get(new SkillType(Forge))); // a solda empresta à forja
        Assert.Equal([new KeptSkill("solda", 80)], home.World.Multiverse!.WaitingOf(back.Id)!.Kept);
        home.Live(1);
        var saved = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(home.World));
        Assert.Equal([new KeptSkill("solda", 80)], saved.Multiverse!.WaitingOf(back.Id)!.Kept);

        home.Service.Jump(home.World.CurrentDate.TotalMilliseconds, true, null, "admin");
        Assert.Equal([new KeptSkill("solda", 80)], home.World.Multiverse!.WaitingOf(back.Id)!.Kept); // a linha que nasce daqui sabe o mesmo

        var copy = home.World.FindNpc(back.Id)!;
        double practiced = copy.Skills.Get(new SkillType(Forge)) - 80;
        var (there, _, _) = Cross(home, copy, third);

        Assert.Equal(80.0, there.Skills.Get(new SkillType(6)));
        Assert.Equal(50.0 + Math.Max(0, practiced), there.Skills.Get(new SkillType(5)), 6);
    }

    /// <summary>Sem a correspondência nos dois lados, tudo é como antes: nem o fato da chegada muda. Mas quem viajou fica sabendo.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_the_pairs_on_both_sides_nothing_translates(bool homeHasThem)
    {
        using var home = World("vila", homeHasThem ? Village : null, 690);
        using var station = World("estacao", homeHasThem ? null : Station, 77);
        var (body, lost, told) = Cross(home, Smith(home, 1, 4), station);
        Assert.Equal((ProfessionType.None, 0L, true), (body.Profession, body.CarriedQuantity, body.Skills.Values.Count == 0));
        Assert.Null(station.World.Multiverse!.WaitingOf(body.Id));
        Assert.Equal(4, told.Split('|').Length);
        Assert.Equal("Não existe aqui e ficou para trás: o ofício; 2 habilidades; a carga (4).", LeftBehind.Tell(lost));
    }

    /// <summary>O que ela guardava fora do mundo entra nas contas de lá, ou fica dito que se perdeu.</summary>
    [Fact]
    public void Pocketed_things_are_translated_too()
    {
        using var home = new MultiverseHost(rules: Easy with { Words = Village }, powers: Powers("multiverse.cross"));
        using var station = new MultiverseHost(rules: Easy with { Words = Station }, seed: 77, powers: Powers("multiverse.cross"));
        home.World.AssignPeriod("vila");
        station.World.AssignPeriod("estacao");
        var npc = Adult(home.World);
        npc.TakeCarried();
        Give(home.World, npc);
        home.World.UpsertExtraordinaryCarrier(home.World.CarrierOf(npc.Id)! with { DimensionalPocket = [new(1, 5), new(3, 2)] });
        var (body, lost, _) = Cross(home, npc, station);
        Assert.Equal([new DimensionalPocketEntry(2, 5)], station.World.CarrierOf(body.Id)!.DimensionalPocket);
        Assert.Contains(new LeftBehind("resource", 3, "Ferro", 2), lost);
    }

    /// <summary>Do pedido à resposta: quem vai a um universo de outro período lê o que ficou para trás. O universo que não disse o que os números
    /// dele são não herda as palavras de quem o criou.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Answer_of_the_crossing_tells_what_was_lost(bool declared)
    {
        using var host = new MultiverseHost(rules: Easy with { Words = Village });
        host.World.AssignPeriod("vila");
        host.Live(1);
        var scenario = JsonNode.Parse(File.ReadAllText(Path.Combine(MultiverseServiceTests.RepoRoot(), "scenarios", "default.json")))!;
        scenario["Seed"] = 756;
        if (declared) scenario["Multiverse"] = JsonNode.Parse("""{"Words":{"Professions":[{"Id":1,"Key":"lavoura"}],"Skills":[{"Id":7,"Key":"lavoura"},{"Id":8,"Key":"forja"}]}}""");
        var made = host.Service.CreateForeign(new(scenario.ToJsonString(), "Longe", "estacao"));
        Assert.True(made.Ok, made.Error);
        var npc = Smith(host, 3, 4);
        var sent = host.Service.Enter(made.Value!.Id, new Voyager(npc.Id, ByOrder: true));
        Assert.True(sent.Ok, sent.Error);
        host.Wait();
        var job = host.Service.Job(sent.Value!.JobId)!;
        Assert.True(job.Entered, job.Error);
        Assert.Equal(declared ? "Não existe aqui e ficou para trás: 4 de Ferro." : "Não existe aqui e ficou para trás: o ofício; 2 habilidades; a carga (4).", job.Detail);
        Assert.Equal(declared ? 50.0 : 0.0, host.World.FindNpc(new NpcId(job.NpcId!.Value))!.Skills.Get(new SkillType(8)));

        scenario["Seed"] = 757;
        scenario["Multiverse"] = JsonNode.Parse("""{"Words":{"Professions":[{"Id":1,"Key":"lavoura"},{"Id":999,"Key":"forja"}]}}""");
        Assert.Contains("Multiverse.Words.Professions[1].Id: 999 não existe", host.Service.CreateForeign(new(scenario.ToJsonString(), "Errado")).Error);
    }

    private static long Spent(MultiverseHost host, int resource) => host.World.ResourceConsumed.GetValueOrDefault(new ResourceType(resource));
    private static long Made(MultiverseHost host, int resource) => host.World.ResourceProduced.GetValueOrDefault(new ResourceType(resource));
}
