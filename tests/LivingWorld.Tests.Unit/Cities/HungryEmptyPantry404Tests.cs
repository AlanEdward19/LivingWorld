using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#404: no mundo de passo de uma hora (o do CareerGaps263: os vizinhos, seed 263) o Seu Joaquim, que mora só, ficava com a despensa vazia por dois dias (a compra no fim da fila de cuidados, a
/// ida presa pela cama), a fome a 0 e desmaiava; e dormia em pedaços, um cuidado de uma hora a cada despertar. Com <c>groceries.hungryBelow</c> a compra vem antes do que pode esperar, e quem dorme sem ter
/// descansado segue dormindo (só o vital da lista <c>sleepFirst</c> o levanta).</summary>
public class HungryEmptyPantry404Tests
{
    internal sealed record Week(int SleepHours, int LongestSleep, int HungerZeroHours, int Faints, int HungerCriticalHours);

    internal static void NoHungryBelow(JsonObject root)
    {
        var shopping = (root["Shopping"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"])!.DeepClone().AsObject();
        Assert.True(shopping["groceries"]!.AsObject().Remove("hungryBelow"));
        root["Shopping"] = shopping;
    }

    /// <summary>Seis dias de hora em hora: as horas dormidas do Seu Joaquim, o maior sono seguido, as horas com a fome a 0, os desmaios dele no livro e as horas com a fome abaixo do crítico (18).</summary>
    internal static Week Measure(Action<JsonObject>? edit, ulong seed = 263)
    {
        var root = SandboxFixtures.WithoutTradesman(SandboxFixtures.Parse()); // #431: o comerciante que mora só (o mundo de antes do filho Paulo)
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

    /// <summary>#349: o mundo de antes da #443 também não tinha onde comer fora: com a lanchonete, quem não tem nada em casa come lá e o controle não passa fome (3 h abaixo do crítico, nenhuma a 0).</summary>
    private static void Then(JsonObject root) => EatBeforeCare443Tests.Pre443(SandboxFixtures.WithoutMealsOut349(SmallMaps.OldNeighborhood(root)));

    /// <summary>#468: no bairro em metros reais (ruas de 4,5 m, casas a até 40 m) o comerciante que mora só não passa mais fome do que no de antes. Medido em 48 sementes × 6 dias: 44 horas abaixo do
    /// crítico contra 38, a fome a 0 em 3 sementes contra 2, nenhum desmaio nos dois.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void In_the_real_scale_neighborhood_the_lone_merchant_neither_faints_nor_goes_hungrier()
    {
        const int Seeds = 24;
        Week[] now = new Week[Seeds], before = new Week[Seeds];
        Parallel.For(0, Seeds * 2, i => (i % 2 == 0 ? now : before)[i / 2] = Measure(i % 2 == 0 ? null : root => SmallMaps.OldNeighborhood(root), (ulong)(263 + i / 2)));
        string table = $"hoje {now.Sum(w => w.HungerCriticalHours)} h críticas, {now.Sum(w => w.HungerZeroHours)} a zero; antes {before.Sum(w => w.HungerCriticalHours)} e {before.Sum(w => w.HungerZeroHours)}";
        Assert.All(now, w => Assert.Equal(0, w.Faints));
        // uma hora crítica a mais por semana de semente é a folga (144 h por semente)
        Assert.True(now.Sum(w => w.HungerCriticalHours) <= before.Sum(w => w.HungerCriticalHours) + Seeds && now.Count(w => w.HungerZeroHours > 0) <= Seeds / 8, table);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void With_the_pantry_empty_the_lone_merchant_buys_food_before_what_can_wait_and_does_not_starve_nor_faint()
    {
        // #443/#475 (AD-347): no mundo de hoje a compra devida já vem antes do cuidado (firstBelowDays) e a semana da 263 não chega a zero nem desmaia, com ou sem hungryBelow (3 e 2 h abaixo do
        // crítico): o efeito do dado se mede por construção (o teste abaixo) e, como controle a mais, na semana do mundo de antes da #443, com os mesmos limites
        // #468: a semana da 263 e o controle dela são do bairro em que foram achados; no de hoje mede a soma de sementes, no teste seguinte
        var today = Measure(root => SmallMaps.OldNeighborhood(root));
        Assert.True(today.HungerZeroHours == 0 && today.Faints == 0, $"hoje: {today}");
        // #495 (AD-355): o mercado na escolha do tempo livre de casa vazia mudou a semana da 263 (o controle dela não chega mais a 0; a 265 chega: 7 h a 0, um desmaio, 9 abaixo do crítico); os dois
        // braços nas quatro sementes, o com o dado sem fome a 0 nem desmaio em nenhuma
        ulong[] seeds = [263UL, 264UL, 265UL, 266UL];
        // #412: os braços abaixo são do mundo de um cuidado por hora; o de hoje (a rotina emendada) tem o mesmo limite nas quatro sementes
        var todays = seeds.AsParallel().AsOrdered().Select(seed => Measure(null, seed)).ToList();
        Assert.True(todays.All(w => w.HungerZeroHours == 0 && w.Faints == 0), $"hoje: {string.Join(" / ", todays)}");
        var nows = seeds.Select(seed => Measure(root => { BedtimeChain412Tests.NoChain(root); Then(root); }, seed)).ToList(); // #412: e um cuidado por hora, como era: com a rotina da noite numa hora só, a fome já não chega ao crítico em nenhum dos braços
        var now = nows[0];
        // #380 (soma de sementes, como Layers361 e #297; #416 também mudou a agenda): com a ida custando o caminho real (#353) e a refeição pelo uso (#410), o dado só muda a semana da semente 263
        // (264 a 266: os dois braços iguais). Nela, sem o dado: 3 h com a fome a 0 e 6 h abaixo do crítico; com ele, nenhuma a 0 e 2 abaixo do crítico (o banho e a troca antes da refeição da 1 h)
        var before = seeds.Select(seed => Measure(root => { BedtimeChain412Tests.NoChain(root); NoHungryBelow(root); Then(root); }, seed)).ToList();
        string table = $"com hungryBelow {string.Join(" / ", nows)}; sem {string.Join(" / ", before)}";
        Assert.True(nows.All(w => w.HungerZeroHours == 0 && w.Faints == 0) && nows.Sum(w => w.HungerCriticalHours) < before.Sum(w => w.HungerCriticalHours), table); // quem levanta descansado com o mercado aberto vai
        Assert.True(before.Any(w => w.HungerZeroHours > 0) && before.Sum(w => w.HungerCriticalHours) >= 6, table); // controle: sem o dado a despensa fica vazia e a fome chega a 0 (e fica horas abaixo do crítico)
    }

    /// <summary>O achado por construção, no mundo de hoje: o Seu Joaquim às 19 h, em casa à toa, exausto (o sono a 15: a cama chama), com a fome a 30 e a casa sem nada (nem o arroz e feijão), o mercado
    /// aberto e dinheiro. Com <c>hungryBelow</c> a cama espera e ele sai para o mercado; sem o dado, a cama vence e ninguém vai (nem a entrega: quem quer a cama não "não teve como ir").</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Hungry_and_exhausted_with_nothing_to_eat_the_bed_waits_for_the_market(bool data, bool today)
    {
        // #349: no sandbox entregue (today) a mesma pessoa sai antes da cama do mesmo jeito, para a lanchonete, porque não há o que comer (`empty`). A dupla com e sem o dado mede a ida ao mercado, sem os lugares de comer: com
        // eles a fome a 30 leva à rua com ou sem hungryBelow
        var run = Couple(body: false, 19, 263, root => { if (!today) SandboxFixtures.WithoutMealsOut349(root); if (!data) NoHungryBelow(root); });
        while (run.World.Food is null) run.Host.Cycle(run.Service);
        var world = run.World;
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var joaquim = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        var household = world.FindHousehold(joaquim.Household!.Value)!;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var r in new[] { 1, 3, 4 }) household.Withdraw(new ResourceType(r), household.Stock.GetValueOrDefault(new ResourceType(r)));
        world.Food!.Of(household.Id.Value)!.Lots.Clear();
        world.FoodChanged();
        ObjectUsage.Stop(world, ctx, joaquim);
        joaquim.SetUseQueue(null);
        joaquim.SetCurrentActionAtMs(ActionType.Idle, now);
        joaquim.CreditWallet(new Money(200));
        foreach (var (id, v) in new[] { ("hunger", 30.0), ("sleep", 15.0), ("bladder", 95.0), ("thirst", 100.0) }) HomeLife.Add(world, joaquim, id, v - (HomeLife.Value(world, joaquim, id, now) ?? 0), now);
        Assert.True(CriticalNeeds.AtHomeNow(world, joaquim) && Rhythm.WantsBed(world, joaquim, now), "em casa, e a cama chama");
        Assert.True(CareerWork.PlaceIsOpen(world, CareerWork.CatalogOf(world)!, Groceries.RulesOf(world)!.Groceries!.LocationType, now + 3_600_000), "o mercado aberto na chegada");

        Assert.Equal(data, Groceries.ShopsFirst(world, ctx, joaquim, now));
        Assert.Equal(data, world.Food!.Of(household.Id.Value)!.Trip is { Delivery: false });
        Assert.Equal(today ? MealsOut.Empty : null, world.Food.Of(household.Id.Value)!.Trip?.Meal);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Whoever_lies_down_exhausted_sleeps_a_whole_block_instead_of_pieces()
    {
        // #468: uma semente só empata por sorte (a 263, no bairro em metros: 48 h nos dois braços). Na soma das 24: 1156 h contra 1100, e 224 contra 211 no maior sono seguido
        const int Seeds = 24;
        Week[] now = new Week[Seeds], before = new Week[Seeds];
        Parallel.For(0, Seeds * 2, i => (i % 2 == 0 ? now : before)[i / 2] = Measure(i % 2 == 0 ? null : root => SleepFirst396Tests.NoSleepFirst(SandboxFixtures.WithoutMealsOut349(root)), (ulong)(263 + i / 2))); // #349: o controle sem a comida de fora
        string table = $"com sleepFirst {string.Join(" / ", now.AsEnumerable())}; sem {string.Join(" / ", before.AsEnumerable())}";
        Assert.All(now, w => Assert.True(w.LongestSleep >= 7 && w.SleepHours >= 36, table));
        Assert.True(now.Sum(w => w.SleepHours) > before.Sum(w => w.SleepHours) && now.Sum(w => w.LongestSleep) > before.Sum(w => w.LongestSleep), table);
    }
}
