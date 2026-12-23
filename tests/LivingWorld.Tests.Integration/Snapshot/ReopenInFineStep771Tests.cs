using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Trade;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Snapshot;

/// <summary>#771, o aceite: um mundo salvo em qualquer instante do passo fino e reaberto segue igual ao que continuou rodando, por mais de uma hora de mundo. Cada mundo tem o próprio relógio, como no jogo.
/// Antes, "já estar no passo fino" era memória do relógio: o mundo reaberto entrava de novo, refazia os despertares (#594) e divergia no primeiro tick.</summary>
[Trait("Category", "Scenario")]
public class ReopenInFineStep771Tests
{
    private const int StepMs = 2000, HourSteps = 1800;

    [Theory]
    [InlineData("cidade-media", 7UL, 24, 0)] // a hora cheia, ainda de hora em hora: a entrada é dos dois
    [InlineData("cidade-media", 7UL, 24, 1)]
    [InlineData("cidade-media", 7UL, 24, 7)]
    [InlineData("cidade-media", 7UL, 24, 1800)] // hora cheia já dentro do passo fino
    [InlineData("cidade-media", 7UL, 24, 4000)]
    [InlineData("cidade-media", 2UL, 24 * 5, 431)]
    [InlineData("cidade-media", 4242UL, 24 * 12, 2777)]
    [InlineData("vila-pequena", 11UL, 24 * 3, 999)]
    [InlineData("grande-metropole", 7UL, 24, 613)]
    // o sandbox: tarefas do corpo, objetos e visitas; e outras sementes, dias e instantes
    [InlineData("sandbox-casal", 7UL, 0, 300)]
    [InlineData("sandbox-casal", 7UL, 24, 2500)]
    [InlineData("sandbox-casal", 3UL, 48, 5000)]
    [InlineData("sandbox-casal", 11UL, 24, 8000)]
    [InlineData("cidade-media", 11UL, 240, 3333)]
    [InlineData("cidade-media", 5UL, 72, 6001)]
    [InlineData("vila-pequena", 2UL, 24, 7201)]
    [InlineData("vila-pequena", 4242UL, 480, 1234)]
    [InlineData("grande-metropole", 2UL, 72, 2222)]
    [InlineData("grande-metropole", 4242UL, 24, 12000)]
    public void A_world_reopened_in_the_middle_of_the_fine_step_goes_on_as_if_it_never_closed(string period, ulong seed, int hoursBefore, int stepsBefore)
    {
        var (world, clock) = Load(period, seed);
        clock.Run(world, hoursBefore);
        while (world.CurrentDate.Hour != 9) clock.Run(world, 1);
        clock.Run(world, stepsBefore, StepMs);

        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        var reopenedClock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick);
        AssertSame(world, reopened, 0);
        for (int step = 1; step <= HourSteps + 60; step++)
        {
            clock.Run(world, 1, StepMs);
            reopenedClock.Run(reopened, 1, StepMs);
            if (step <= 3 || step % 300 == 0 || step == HourSteps + 60) AssertSame(world, reopened, step);
        }
    }

    /// <summary>"Qualquer instante": o mundo é salvo e reaberto dezenas a centenas de vezes ao longo do dia, e cada reaberto anda alguns minutos ao lado do
    /// original. Foi assim que apareceram as memórias "deste tick" com a hora como chave e a fila de primeiras compras, que os casos de
    /// cima não pegam.</summary>
    [Theory]
    [InlineData("sandbox-casal", 3UL, 220)]
    [InlineData("cidade-media", 7UL, 70)]
    public void A_world_saved_at_any_instant_of_the_day_reopens_the_same(string period, ulong seed, int points)
    {
        var (world, clock) = Load(period, seed);
        clock.Run(world, 24);
        for (int point = 0; point < points; point++)
        {
            clock.Run(world, 100 + point % 5, StepMs);
            var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
            var reopenedClock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick);
            clock.Run(world, 160, StepMs);
            reopenedClock.Run(reopened, 160, StepMs);
            AssertSame(world, reopened, 160);
        }
    }

    /// <summary>#889: em passos de 5 minutos, com uma primeira compra no começo da hora, o mundo salvo em cada passo dela e reaberto grava o mesmo `Trade` na hora
    /// cheia (o evento só nasce ali) e chega com o mesmo hash.</summary>
    [Theory]
    [InlineData("cidade-media", 7UL)]
    [InlineData("vila-pequena", 7UL)]
    public void A_first_purchase_of_the_hour_survives_the_reopening_at_any_step(string period, ulong seed)
    {
        const int fiveMinutes = 300_000;
        var (world, clock) = Load(period, seed);
        clock.Run(world, 24 + 10);
        clock.Run(world, 1, fiveMinutes);
        var shop = world.Workplaces.First(w => w.Prices.Count > 0 && TradeLedgerSystem.AttendantAt(world, w) is not null);
        var seller = TradeLedgerSystem.AttendantAt(world, shop)!;
        var buyer = world.Npcs.First(n => n.IsAlive && n.Id != seller.Id && !world.Relationships.ContainsKey(new(n.Id, seller.Id)));
        BehaviorDecisionSystem.NoteTrade(world, buyer, shop, shop.Prices.Keys.OrderBy(r => r.Id).First(), quantity: 1, value: 1);
        Assert.Single(world.PendingTradeContacts);

        var reopened = new List<(WorldState World, WorldClock Clock)>();
        while (world.PendingTradeContacts.Count > 0)
        {
            reopened.Add((WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)), new WorldClock(clock.Systems, clock.MaxIterationsPerTick)));
            clock.Run(world, 1, fiveMinutes);
            foreach (var other in reopened) other.Clock.Run(other.World, 1, fiveMinutes);
        }

        Assert.Equal(11, reopened.Count); // dos 5 aos 55 minutos
        foreach (var other in reopened)
        {
            Assert.Equal(world.NextHistoryEventId, other.World.NextHistoryEventId);
            AssertSame(world, other.World, reopened.Count);
        }
    }

    /// <summary>De hora em hora também: o mundo que nunca entrou no passo fino, salvo em cada hora de um dia, segue igual até meio-dia depois. Ao
    /// reabrir e no fim a comparação é do save inteiro, com o que fica fora do hash (o valor do trabalho de hoje, que a cidade tem em algumas dessas horas).</summary>
    [Theory]
    [InlineData("cidade-media", 7UL)]
    [InlineData("sandbox-casal", 3UL)]
    public void A_world_saved_at_any_hour_goes_on_the_same_hour_by_hour(string period, ulong seed)
    {
        var (world, clock) = Load(period, seed);
        clock.Run(world, 66); // o dia seguinte tem, na cidade, as horas com o valor do trabalho
        var reopened = new List<(WorldState World, WorldClock Clock)>();
        bool laborOfDay = false;
        for (int hour = 0; hour < 36; hour++)
        {
            if (hour < 24)
            {
                laborOfDay |= world.LaborOfDay is not null;
                string saved = WorldSnapshot.Serialize(world);
                reopened.Add((WorldSnapshot.Deserialize(saved), new WorldClock(clock.Systems, clock.MaxIterationsPerTick)));
                Assert.Equal(saved, WorldSnapshot.Serialize(reopened[^1].World));
            }

            clock.Run(world, 1);
            foreach (var other in reopened)
            {
                other.Clock.Run(other.World, 1);
                AssertSame(world, other.World, hour);
            }
        }

        string last = WorldSnapshot.Serialize(world);
        Assert.All(reopened, other => Assert.Equal(last, WorldSnapshot.Serialize(other.World)));
        Assert.Null(world.InFineStep);
        Assert.Equal(period == "cidade-media", laborOfDay);
    }

    /// <summary>O valor do trabalho vale o dia inteiro: o mundo reaberto à tarde segue com o da manhã, não com os preços da tarde.</summary>
    [Fact]
    public void The_labor_value_of_the_day_survives_the_reopening()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        while (world.LaborOfDay is null) clock.Run(world, 1);
        var shop = world.Workplaces.First(w => w.Prices.Count > 0);
        double morning = LaborValueIndex.BuildForTick(world).ValueOf(shop);
        foreach (var resource in shop.Prices.Keys.ToList()) shop.SetPrice(resource, shop.Prices[resource] * 50); // a tarde

        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.Equal(morning, LaborValueIndex.BuildForTick(reopened).ValueOf(reopened.FindWorkplace(shop.Id)!));
        Assert.Equal(
            LaborValueIndex.BuildForTick(world).In(shop.City).Select(w => w.Id),
            LaborValueIndex.BuildForTick(reopened).In(shop.City).Select(w => w.Id));
    }

    /// <summary>Entre escolher o poder e usá-lo, e na hora em que a precognição vale: quem reabre sabe qual poder era e o que foi visto. Nada
    /// disso entra no hash, como antes.</summary>
    [Fact]
    public void A_chosen_power_and_a_vision_of_the_hour_survive_the_reopening()
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 7);
        clock.Run(world, 9);
        clock.Run(world, 3, StepMs);
        string hash = WorldSnapshot.CanonicalHash(world);
        var npc = world.AliveNpcIndex.Alive[0];
        var chosen = new PendingPowerInvocation("previsao", "foresight.preview:Work", world.AliveNpcIndex.Alive[1].Id);
        npc.PendingPowerInvocation = chosen;
        ForesightMechanic.Restore(world, [new(world.CurrentDate.TotalHours, npc.Id, ActionType.Work, ResolutionResult.Success)]);

        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(reopened));
        Assert.Equal(chosen, reopened.FindNpc(npc.Id)!.PendingPowerInvocation);
        Assert.Equal(ForesightMechanic.PreviewsFor(world, npc.Id, world.CurrentDate.TotalHours),
            ForesightMechanic.PreviewsFor(reopened, npc.Id, reopened.CurrentDate.TotalHours));
        Assert.Equal(ResolutionResult.Success, ForesightMechanic.PreviewsFor(reopened, npc.Id, reopened.CurrentDate.TotalHours)[ActionType.Work]);

        npc.PendingPowerInvocation = null; // usado
        clock.Run(world, 1); // e a hora virou: a visão não vale mais, o mundo salvo não a leva
        Assert.Null(world.ForesightOfHour);
        Assert.Null(world.ChosenPowers);
    }

    /// <summary>Um poder de cada jeito: a precognição que vale a hora; energia, forma e golpe com recarga; e uma pedra que dá poder a quem fica perto.</summary>
    private const string Powers = """
        { "Enabled": true,
          "Descriptors": [
            { "Id": "previsao", "Source": "dom", "Mode": "Active", "Reliability": "Guaranteed", "Effects": ["foresight.preview:Work"], "Costs": [] },
            { "Id": "chama", "Source": "dom", "Mode": "Active", "Reliability": "Guaranteed", "Effects": ["attribute.strength:2", "npc.thirst:-1"], "Costs": [],
              "Energy": { "Max": 100, "Start": 0.5, "Regen": ["rest:5", "sun:3"], "ChargePerSecond": 1, "MasteryPerUse": 0.1 },
              "Forms": [{ "Id": "alta", "Effects": ["attribute.strength:3"], "Scale": 1.5, "DrainPerSecond": 0.01, "Loss": ["asleep", "weakness"], "Learn": ["training:5"] }],
              "Cast": { "DurationMs": 500, "CooldownMs": 2000 } }],
          "Origins": { "Emitters": [{ "Id": "pedra", "Type": "brasa", "Source": "place:5:5", "RadiusM": 3000, "DosePerHour": 1 }],
            "Exposures": [{ "Type": "brasa", "Threshold": 1000, "Powers": ["chama"], "DecayPerDay": 10 }] } }
        """;

    /// <summary>Com poderes em jogo: um em cada três pode tudo isso, o mundo é salvo com poder escolhido, em uso, em recarga e com a visão da hora valendo, e cada
    /// reaberto anda ao lado do original.</summary>
    [Theory]
    [InlineData("sandbox-casal", 3UL, false)] // ninguém manda: usa quem precisa, e ali a necessidade aperta mais cedo
    [InlineData("cidade-media", 7UL, true)] // quatro usam por comando, como o jogador
    public void A_world_with_powers_reopens_and_goes_on_the_same(string period, ulong seed, bool commanded)
    {
        var (world, clock) = Load(period, seed, Powers, urgency: commanded ? null : 30);
        clock.Run(world, 24);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        foreach (var npc in world.Npcs.Where((n, i) => n.IsAlive && i % 3 == 0).ToList())
            foreach (string power in new[] { "previsao", "chama" })
                Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, npc.Id, power).IsSuccess);

        foreach (var (npc, i) in world.Npcs.Where(n => n.IsAlive && world.CarrierOf(n.Id) is not null && n.AgeYears(world.CurrentDate) >= 18)
                     .Take(commanded ? 4 : 0).Select((n, i) => (n, i)).ToList())
        {
            Assert.True(npc.Incarnate($"quem manda {i}").IsSuccess);
            npc.SetControlledAction(ActionType.UsePower, i % 2 == 0 ? "previsao" : "chama");
        }

        int chosen = 0, foreseen = 0;
        for (int point = 0; point < 40; point++)
        {
            clock.Run(world, 700 + point % 5, StepMs);
            if (world.ChosenPowers is not null) chosen++;
            if (world.ForesightOfHour is not null) foreseen++;
            string saved = WorldSnapshot.Serialize(world);
            var reopened = WorldSnapshot.Deserialize(saved);
            Assert.Equal(saved, WorldSnapshot.Serialize(reopened)); // também o que fica fora do hash: o poder escolhido e a visão
            var reopenedClock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick);
            clock.Run(world, 300, StepMs);
            reopenedClock.Run(reopened, 300, StepMs);
            AssertSame(world, reopened, 300);
        }

        int uses = world.Npcs.Sum(n => world.CarrierOf(n.Id)?.UseCount ?? 0);
        Assert.True(chosen > 0 && foreseen > 0 && uses > 0, $"poder escolhido em {chosen} pontos, visão em {foreseen}, {uses} usos: o teste não mediu o que diz");
    }

    private static (WorldState World, WorldClock Clock) Load(string period, ulong seed, string? powers = null, int? urgency = null)
    {
        if (period != "sandbox-casal" && powers is null) return MenuWorlds.Load(period, seed);
        var root = JsonNode.Parse(period != "sandbox-casal" ? DefaultPeriodSeeder.PayloadFor(period)
            : File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "periods", "sandbox-casal.json")))!;
        root["Seed"] = seed;
        if (powers is not null) root["Extraordinary"] = JsonNode.Parse(powers);
        if (urgency is not null) root["UrgencyThreshold"] = urgency; // quanto falta para a pessoa decidir pela necessidade, e não pela rotina
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        return loaded.IsSuccess ? loaded.Value : throw new InvalidOperationException(loaded.Error);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }

    private static void AssertSame(WorldState world, WorldState reopened, int step)
    {
        if (WorldSnapshot.CanonicalHash(world) == WorldSnapshot.CanonicalHash(reopened)
            && world.ResourceProduced.OrderBy(p => p.Key.Id).SequenceEqual(reopened.ResourceProduced.OrderBy(p => p.Key.Id))
            && world.ResourceConsumed.OrderBy(p => p.Key.Id).SequenceEqual(reopened.ResourceConsumed.OrderBy(p => p.Key.Id))) return;
        var (a, b) = (JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject(), JsonNode.Parse(WorldSnapshot.Serialize(reopened))!.AsObject());
        var different = a.Select(p => p.Key).Union(b.Select(p => p.Key)).Where(k => !JsonNode.DeepEquals(a[k], b[k]));
        Assert.Fail($"{step} passos depois de reabrir, difere em: {string.Join(", ", different.SelectMany(k => Diff(k, a[k], b[k])).Take(6))}");
    }

    /// <summary>O caminho de cada valor diferente: a falha diz o campo, não só a lista onde ele está.</summary>
    private static IEnumerable<string> Diff(string at, JsonNode? a, JsonNode? b)
    {
        if (JsonNode.DeepEquals(a, b)) return [];
        if (a is JsonObject x && b is JsonObject y)
            return x.Select(p => p.Key).Union(y.Select(p => p.Key)).SelectMany(k => Diff($"{at}.{k}", x[k], y[k]));
        if (a is JsonArray m && b is JsonArray n && m.Count == n.Count)
            return Enumerable.Range(0, m.Count).SelectMany(i => Diff($"{at}[{i}]", m[i], n[i]));
        return [$"{at}: {a?.ToJsonString() ?? "nulo"} x {b?.ToJsonString() ?? "nulo"}"];
    }

    /// <summary>O bloco que a versão de antes gravava: a mesma árvore no codec posicional, atrás do cabeçalho de bloco completo sem compressão.</summary>
    private static byte[] PositionalBlockOf(JsonObject tree) => [.. "LWSNAP2\0"u8, 0, .. PositionalTreeCodec.Encode(tree)];

    /// <summary>Mundo gravado antes deste campo: abre com o mesmo hash gravado, e o de hora em hora nem tem o campo.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // o formato dos saves de hoje
    public void A_world_saved_before_the_field_opens_with_the_hash_it_was_saved_with(bool positional)
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 7);
        clock.Run(world, 9);
        Assert.False(JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject().ContainsKey("InFineStep"));
        clock.Run(world, 7, StepMs);
        var saved = (positional ? PositionalTreeCodec.Decode(PositionalSnapshot.Body(PositionalSnapshot.EncodeFull(world, out _)))
            : JsonNode.Parse(WorldSnapshot.Serialize(world)))!.AsObject();
        Assert.True(saved.Remove("InFineStep"));
        saved.Remove("OpenTradeContacts");
        saved.Remove("LaborOfDay");
        saved.Remove("PotsOfDay");
        saved.Remove("ChosenPowers");
        saved.Remove("ForesightOfHour");

        var opened = positional ? PositionalSnapshot.DecodeFull(PositionalBlockOf(saved)) : WorldSnapshot.Deserialize(saved.ToJsonString());
        if (positional) Assert.Equal(PositionalTreeCodec.Encode(saved), PositionalSnapshot.Body(PositionalSnapshot.EncodeFull(opened, out _))); // gravado de novo, byte a byte
        else Assert.True(JsonNode.DeepEquals(saved, JsonNode.Parse(WorldSnapshot.Serialize(opened))));
        world.NoteStep(false); // o mundo de antes, que não guardava o campo
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(opened));

        clock.Run(world, 1); // e volta a nulo quando o mundo volta a andar de hora em hora
        Assert.Null(world.InFineStep);
    }
}
