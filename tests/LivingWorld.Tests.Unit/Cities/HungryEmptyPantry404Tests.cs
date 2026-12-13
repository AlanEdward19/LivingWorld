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
    internal sealed record Week(int SleepHours, int LongestSleep, int HungerZeroHours, int Faints);

    internal static void NoHungryBelow(JsonObject root)
    {
        var shopping = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"]!.DeepClone().AsObject();
        Assert.True(shopping["groceries"]!.AsObject().Remove("hungryBelow"));
        root["Shopping"] = shopping;
    }

    /// <summary>Seis dias de hora em hora: as horas dormidas do Seu Joaquim, o maior sono seguido, as horas com a fome a 0 e os desmaios dele no livro.</summary>
    internal static Week Measure(Action<JsonObject>? edit, ulong seed = 263)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        edit?.Invoke(root);
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var joaquim = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        int slept = 0, run = 0, longest = 0, hungerZero = 0;
        for (int h = 0; h < 24 * 6; h++)
        {
            clock.Tick(world);
            long ms = world.CurrentDate.TotalMilliseconds;
            if (joaquim.CurrentAction == ActionType.Sleep) { slept++; longest = Math.Max(longest, ++run); } else run = 0;
            if ((HomeLife.Value(world, joaquim, "hunger", ms) ?? 100) <= 0.5) hungerZero++;
        }

        return new Week(slept, longest, hungerZero, world.Careers!.Notices.Count(n => n.Npc == joaquim.Id.Value && n.Kind.Contains("faint")));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void With_the_pantry_empty_the_lone_merchant_buys_food_before_what_can_wait_and_does_not_starve_nor_faint()
    {
        var now = Measure(null);
        // #297 (#380: soma de sementes, como Layers361): depois da #416 a agenda da semente 263 mudou e, sem o dado, o comerciante já acha a hora da compra nela; o controle
        // se mede nas sementes 263 a 265 juntas, com o mesmo limite
        var before = new[] { 263UL, 264UL, 265UL }.Select(seed => Measure(NoHungryBelow, seed)).ToList();
        string table = $"com hungryBelow {now}; sem {string.Join(" / ", before)}";
        Assert.True(now.HungerZeroHours == 0 && now.Faints == 0, table);
        Assert.True(before.Sum(w => w.HungerZeroHours) >= 6, table); // controle: sem o dado a despensa fica vazia e a fome chega a 0 por horas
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
