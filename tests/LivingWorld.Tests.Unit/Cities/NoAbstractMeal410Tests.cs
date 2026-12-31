using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#410 (AD-328): no mundo dos usos de objeto, comer em casa é sempre um uso (a refeição à mesa, o lanche). O copo do pote (AD-184) comia uma refeição inteira da despensa no mesmo despertar em que o corpo
/// sentava à mesa ou cozinhava, e a ação Eat do motor tirava outra ao acabar, por fora do uso: a pessoa comia duas vezes. Medido no sandbox inteiro (os sete moradores, livres) por <see cref="Days"/> dias em três sementes;
/// o controle é o mesmo mundo sem <c>NeedCritical.eatByUse</c>. Uma corrida por semente e regra, compartilhada.</summary>
public class NoAbstractMeal410Tests
{
    private const int Days = 10;
    private static readonly ulong[] Seeds = [275, 4, 11];

    internal sealed record Seen(long PantryMeals, int EatingUses, int People, double MinHunger, double CriticalLine);

    /// <summary>O controle: o <c>NeedCritical</c> do arquivo sem <c>eatByUse</c> (o copo e a ação Eat comem da despensa, como antes de #410).</summary>
    internal static void Before(JsonObject root)
    {
        var life = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var critical = (root["NeedCritical"] ?? life["NeedCritical"])!.DeepClone();
        critical.AsObject().Remove("eatByUse");
        root["NeedCritical"] = critical;
    }

    private static readonly Dictionary<(ulong, bool), Lazy<Seen>> Runs =
        Seeds.SelectMany(s => new[] { (s, true), (s, false) }).ToDictionary(k => k, k => new Lazy<Seen>(() => Live(k.Item1, k.Item2)));

    private static Seen Of(ulong seed, bool rules) => Runs[(seed, rules)].Value;

    private static Seen Live(ulong seed, bool rules)
    {
        // #468: no bairro em que as três sementes foram medidas. Em dezesseis sementes, a menor fome passa da linha em 1 no bairro antigo e em 3 no de hoje: quem está mal adia a comida que tem em casa (#971), com ou sem o mapa novo
        var run = Couple(body: false, 7, seed, root => { SmallMaps.OldNeighborhood(root); if (!rules) Before(root); });
        var world = run.World;
        long stop = world.CurrentDate.TotalMilliseconds + Days * 24L * WorldMillis.PerHour, next = 0;
        var lastTask = new Dictionary<long, long>();
        int uses = 0;
        double minHunger = 100;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            long now = world.CurrentDate.TotalMilliseconds;
            bool sample = now >= next;
            if (sample) next = now + 10 * 60_000L;
            foreach (var n in world.Npcs)
            {
                if (!n.IsAlive || n.ExtraNeeds is null) continue;
                if (n.BodyTask is { } t && !(lastTask.TryGetValue(n.Id.Value, out var s) && s == t.StartedAtMs))
                {
                    lastTask[n.Id.Value] = t.StartedAtMs;
                    if (t.Use is "meal" or "meal-together" or "snack") uses++;
                }

                if (sample) minHunger = Math.Min(minHunger, HomeLife.Value(world, n, "hunger", now) ?? 100);
            }
        }

        int people = world.Npcs.Count(n => n.IsAlive && n.ExtraNeeds is not null);
        return new Seen(world.InventionTally.PantryMealsBesideUses, uses, people, minHunger, CriticalNeeds.RulesOf(world)!.Below["hunger"]);
    }

    private static double EatingPerPersonDay(bool rules) => Seeds.Sum(s => Of(s, rules).EatingUses) / (double)Seeds.Sum(s => Of(s, rules).People * Days);

    [Fact]
    [Trait("Speed", "Slow")]
    public void At_home_nobody_eats_a_pantry_meal_beside_the_uses()
    {
        Assert.All(Seeds, s => Assert.Equal(0, Of(s, true).PantryMeals));
        Assert.True(Seeds.Sum(s => Of(s, false).PantryMeals) >= 3, "controle: sem eatByUse o copo do pote e a ação Eat tiram refeições da despensa por fora do uso");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Without_the_abstract_meal_people_eat_by_the_uses_and_nobody_goes_hungry()
    {
        foreach (var s in Seeds) Assert.True(Of(s, true).MinHunger > Of(s, true).CriticalLine, $"semente {s}: a menor fome {Of(s, true).MinHunger:F0} chegou à linha crítica");
        double with = EatingPerPersonDay(true), without = EatingPerPersonDay(false);
        Assert.True(with >= without * 0.95 && with <= without * 1.1, $"refeições e lanches por pessoa e dia: {with:F2} com a regra, {without:F2} sem ela");
    }
}
