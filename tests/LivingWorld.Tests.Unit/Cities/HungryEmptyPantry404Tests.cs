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
    internal static Week Measure(Action<JsonObject>? edit)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 263;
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
        var now = Measure(null);
        var before = Measure(NoHungryBelow);
        string table = $"com hungryBelow {now}; sem {before}";
        Assert.True(now.HungerCriticalHours == 0 && now.HungerZeroHours == 0 && now.Faints == 0, table); // quem levanta descansado com o mercado aberto vai (antes perdia a última hora dele, 21 h, para a conversa)
        // controle: sem o dado a despensa fica vazia e a fome passa horas no crítico e chega a 0. Antes de #353 eram 6 h ou mais a 0; com a ida custando o caminho real (sem a hora
        // fantasma) a semana dele muda e a fome fica 6 h no crítico, 3 delas a 0: a medida é o crítico, que segue separando a regra (0 h) do controle.
        Assert.True(before.HungerCriticalHours >= 6 && before.HungerZeroHours >= 1, table);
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
