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
    private static List<(long Visitor, long Host, long AtMs)> VisitsIn(ulong seed, int days)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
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
        int onDayOne = 0;
        foreach (ulong seed in new ulong[] { 2711, 2712, 2713 })
        {
            var visits = VisitsIn(seed, 3);
            onDayOne += visits.Count(v => v.AtMs < 24 * Hour);
            foreach (var pair in visits.GroupBy(v => (v.Visitor, v.Host)))
            {
                var at = pair.Select(v => v.AtMs).Order().ToList();
                for (int i = 1; i < at.Count; i++)
                    // #277: sem resposta o vizinho tenta de novo depois de `retry.afterMin` (90 min), no máximo `maxTries` (3) vezes seguidas; fora disso vale o cooldown de sempre
                    Assert.True(at[i] - at[i - 1] >= cooldown || at[i] - at[i - 1] >= 80 * 60_000L, $"seed {seed}: o vizinho {pair.Key.Visitor} tocou em {pair.Key.Host} de novo {(at[i] - at[i - 1]) / (double)Hour:0.0} h depois"); // antes: sem resposta não valia como contato e ele voltava a cada hora
                Assert.True(at.Count(t => t < at[0] + cooldown) <= 4, $"seed {seed}: o vizinho {pair.Key.Visitor} tentou {pair.Key.Host} mais que as tentativas do dado");
            }
        }

        Assert.True(onDayOne >= 3, $"{onDayOne} visitas no primeiro dia nas 3 sementes"); // antes (needBelow 80): nenhuma, o casal passava o primeiro dia sem ver ninguém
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
