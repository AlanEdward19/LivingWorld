using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#246 (playtest 9, rodada 11 do sandbox): o que o jogo ao vivo da rodada 10 mostrou e o motor passou a dizer.</summary>
public class Round11Tests
{
    private const long Hour = 3_600_000;

    [Fact]
    public void Skill_names_come_from_the_period_not_from_the_profession()
    {
        var validation = PeriodDefinitionValidator.Validate(SandboxFixtures.Parse().ToJsonString());
        Assert.True(validation.IsSuccess, validation.Error);
        var names = PresentationNames.From(PeriodCatalog.From(validation.Value!));
        Assert.Equal("Vida em casa", names.Skill(0)); // era "Morador": o nome do ofício 1 (a lista do cartão lia o ofício, não a habilidade)
        Assert.Equal("Didática", names.Skill(2));
        Assert.Null(names.Skill(99));
        Assert.Null(PresentationNames.None.Skill(0));
    }

    /// <summary>As visitas que começaram (visitante, anfitrião, instante) nos primeiros dias, o jogador conduzindo a Marina e sem atender a campainha, como no jogo ao vivo.</summary>
    private static List<(long Visitor, long Host, long AtMs)> VisitsIn(ulong seed, int days, Action<System.Text.Json.Nodes.JsonObject>? edit = null)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        edit?.Invoke(root);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", 1000).IsSuccess);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
        var seen = new HashSet<(long, long)>();
        var list = new List<(long, long, long)>();
        long until = days * 24 * Hour;
        while (world.CurrentDate.TotalMilliseconds < until)
        {
            clock.Tick(world, 1000);
            foreach (var npc in world.Npcs)
                if (Visits.Of(world, npc.Id.Value) is { } v && seen.Add((npc.Id.Value, v.StartedMs)))
                    list.Add((npc.Id.Value, v.Host, v.StartedMs));
        }

        return list;
    }

    [Fact]
    public void Visits_start_on_the_first_day_and_an_unanswered_ring_still_counts_as_the_last_contact()
    {
        double cooldown = 20 * Hour; // Social.rules.visits.cooldownHours do dado
        foreach (ulong seed in new ulong[] { 2711, 2712, 2713 })
        {
            var visits = VisitsIn(seed, 3);
            foreach (var pair in visits.GroupBy(v => (v.Visitor, v.Host)))
            {
                var at = pair.Select(v => v.AtMs).Order().ToList();
                for (int i = 1; i < at.Count; i++)
                    // #277: sem resposta o vizinho tenta de novo depois de `retry.afterMin` (90 min), no máximo `maxTries` (3) vezes seguidas; fora disso vale o cooldown de sempre
                    Assert.True(at[i] - at[i - 1] >= cooldown || at[i] - at[i - 1] >= 80 * 60_000L, $"seed {seed}: o vizinho {pair.Key.Visitor} tocou em {pair.Key.Host} de novo {(at[i] - at[i - 1]) / (double)Hour:0.0} h depois"); // antes: sem resposta não valia como contato e ele voltava a cada hora
                Assert.True(at.Count(t => t < at[0] + cooldown) <= 4, $"seed {seed}: o vizinho {pair.Key.Visitor} tentou {pair.Key.Host} mais que as tentativas do dado");
            }
        }
    }

    /// <summary>As sementes fixas do primeiro dia: 2701 em diante (#297: 36, eram 12).</summary>
    private const int FirstDaySeeds = 36;

    /// <summary>As visitas que começaram no primeiro dia (1 dia de simulação) nas <see cref="FirstDaySeeds"/> sementes fixas a partir de 2701, com o ajuste <paramref name="edit"/> no cenário.</summary>
    private static int FirstDayVisits(Action<System.Text.Json.Nodes.JsonObject>? edit)
    {
        int count = 0;
        for (ulong seed = 2701; seed < 2701 + FirstDaySeeds; seed++) count += VisitsIn(seed, 1, edit).Count;
        return count;
    }

    /// <summary>O controle: a linha de antes da vontade de visitar (`visits.needBelow` 80 em vez de 90).</summary>
    private static void OldNeedLine(System.Text.Json.Nodes.JsonObject root)
    {
        var social = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.AsObject();
        social["rules"]!["visits"]!["needBelow"] = 80;
        root["Social"] = social.DeepClone();
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Visits_start_on_the_first_day_and_the_old_need_line_kept_the_village_apart()
    {
        // #301: a contagem do primeiro dia saiu do laço das 3 sementes (2711–2713): elas davam exatamente 3, todas da semente 2713 e de uma única rolagem de ~15% (a primeira campainha sem
        // resposta e as novas tentativas dela); qualquer mudança no horário da vila virava a moeda. Aqui são 12 sementes e 1 dia: medido 22 na base (feat/gameplay-aaa, e7e92fd9) e 24 com a
        // bexiga que enche com a água (#301); com a linha de antes (needBelow 80) 1 e 0. O limiar fica no meio, com folga dos dois lados.
        // #297: 12 sementes viraram 36 com o MESMO limiar por semente (uma visita por semente, de cada lado). Com os passatempos as 12 deram 10: a visita de uma semente cai no sorteio de outro
        // passatempo e a cadeia de novas tentativas (até 3 por campainha sem resposta) multiplica a moeda. Medido depois
        // do merge de #299/#323/#424: 43 com a regra e 5 no controle nas 36 (2701–2736); nas 72 (2701–2772) 97 e 12. Por janela de 36 sementes: 43, 52, 53, 54.
        int visits = FirstDayVisits(null), control = FirstDayVisits(OldNeedLine);
        Assert.True(visits >= FirstDaySeeds, $"{visits} visitas no primeiro dia nas {FirstDaySeeds} sementes");
        Assert.True(control < FirstDaySeeds, $"o controle (needBelow 80) deveria passar o primeiro dia quase sem visitas: {control}"); // antes: o casal passava o primeiro dia sem ver ninguém
    }

    [Fact]
    public void Buying_a_piece_the_house_cannot_hold_says_so_at_the_purchase_not_only_when_placing()
    {
        var (world, _, service, marina, _) = Round9Tests.Playing();
        marina.CreditWallet(new LivingWorld.Domain.Shared.Money(500));
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var tub = service.Interact(world, "alan", "home", house.Id.Value, "buy:bathtub");
        Assert.True(tub.IsSuccess, tub.Error); // continua valendo a compra (a casa pode crescer depois)
        Assert.Contains("amplie a casa", tub.Value!.Note); // antes: calava, o dinheiro ia e o jogador só descobria ao pôr, sem sobra para ampliar
        var lamp = service.Interact(world, "alan", "home", house.Id.Value, "buy:lamp");
        Assert.True(lamp.IsSuccess, lamp.Error);
        Assert.DoesNotContain("amplie a casa", lamp.Value!.Note);
    }
}
