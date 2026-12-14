using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#404: no mundo de passo de uma hora (o do CareerGaps263: os vizinhos, seed 263) o Seu Joaquim, que mora só, ficava com a despensa vazia por dois dias (a compra no fim da fila de cuidados, a
/// ida presa pela cama), a fome a 0 e desmaiava; e dormia em pedaços, um cuidado de uma hora a cada despertar. Com <c>groceries.hungryBelow</c> a compra vem antes do que pode esperar, e quem dorme sem ter
/// descansado segue dormindo (só o vital da lista <c>sleepFirst</c> o levanta).</summary>
public class HungryEmptyPantry404Tests
{
    internal sealed record Week(int SleepHours, int LongestSleep, int HungerZeroHours, int Faints, int HungerCriticalHours);

    internal static void NoHungryBelow(JsonObject root)
    {
        var shopping = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"]!.DeepClone().AsObject();
        Assert.True(shopping["groceries"]!.AsObject().Remove("hungryBelow"));
        root["Shopping"] = shopping;
    }

    /// <summary>Seis dias de hora em hora: as horas dormidas do Seu Joaquim, o maior sono seguido, as horas com a fome a 0, os desmaios dele no livro e as horas com a fome abaixo do crítico (18).</summary>
    internal static Week Measure(Action<JsonObject>? edit, ulong seed = 263)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        edit?.Invoke(root);
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var joaquim = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        int slept = 0, run = 0, longest = 0, hungerZero = 0, critical = 0;
        for (int h = 0; h < 24 * 6; h++)
        {
            clock.Tick(world);
            long ms = world.CurrentDate.TotalMilliseconds;
            if (joaquim.CurrentAction == ActionType.Sleep) { slept++; longest = Math.Max(longest, ++run); } else run = 0;
            double hunger = HomeLife.Value(world, joaquim, "hunger", ms) ?? 100;
            if (hunger <= 0.5) hungerZero++;
            if (hunger < 18) critical++; // NeedCritical.below.hunger
        }

        return new Week(slept, longest, hungerZero, world.Careers!.Notices.Count(n => n.Npc == joaquim.Id.Value && n.Kind.Contains("faint")), critical);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void With_the_pantry_empty_the_lone_merchant_buys_food_before_what_can_wait_and_does_not_starve_nor_faint()
    {
        // #443 (AD-347): com vitalFirst a fome com comida em casa vem antes do cuidado e a semana da 263 muda nos dois braços (com o dado, 0 h a zero e 3 abaixo do crítico; sem ele, 0 e 2): o efeito
        // do hungryBelow se mede no mundo de antes da #443, com os mesmos limites; no de hoje, ninguém chega a zero nem desmaia
        var today = Measure(null);
        Assert.True(today.HungerZeroHours == 0 && today.Faints == 0, $"hoje: {today}");
        var now = Measure(EatBeforeCare443Tests.NoVitalFirst);
        // #380 (soma de sementes, como Layers361 e #297; #416 também mudou a agenda): com a ida custando o caminho real (#353) e a refeição pelo uso (#410), o dado só muda a semana da semente 263
        // (264 a 266: os dois braços iguais). Nela, sem o dado: 3 h com a fome a 0 e 6 h abaixo do crítico; com ele, nenhuma a 0 e 2 abaixo do crítico (o banho e a troca antes da refeição da 1 h)
        var before = new[] { 263UL, 264UL, 265UL, 266UL }.Select(seed => Measure(root => { NoHungryBelow(root); EatBeforeCare443Tests.NoVitalFirst(root); }, seed)).ToList();
        string table = $"com hungryBelow {now}; sem {string.Join(" / ", before)}";
        Assert.True(now.HungerZeroHours == 0 && now.Faints == 0 && now.HungerCriticalHours < before[0].HungerCriticalHours, table); // quem levanta descansado com o mercado aberto vai (antes perdia a última hora dele, 21 h, para a conversa)
        Assert.True(before[0].HungerZeroHours > 0 && before.Sum(w => w.HungerCriticalHours) >= 6, table); // controle: sem o dado a despensa fica vazia e a fome chega a 0 (e fica horas abaixo do crítico)
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Whoever_lies_down_exhausted_sleeps_a_whole_block_instead_of_pieces()
    {
        var now = Measure(null);
        var before = Measure(SleepFirst396Tests.NoSleepFirst);
        string table = $"com sleepFirst {now}; sem {before}";
        Assert.True(now.LongestSleep >= 7 && now.SleepHours >= 36, table); // 38 h em 6 dias e 7 h seguidas (sem sleepFirst: 16 h, 4 seguidas)
        Assert.True(now.SleepHours > before.SleepHours && now.LongestSleep > before.LongestSleep, table);
    }
}
