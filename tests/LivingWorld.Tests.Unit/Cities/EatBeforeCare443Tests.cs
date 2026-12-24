using System.Text;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#443: a pessoa com fome e comida em casa via TV, tomava banho e se vestia antes de comer (seed 263, Seu Joaquim: TV com fome 27, banho com 20,8, a roupa com 14,3, só então a refeição).
/// Duas causas: o cuidado do catálogo (<see cref="ObjectUsage.TryCare"/>) não via a fome e a sede, e a roupa que o banho põe na frente da fila começava mesmo com a fome crítica. Com <c>NeedCritical.vitalFirst</c>
/// (o dado: fome e sede) quem tem a fome ou a sede abaixo da procura e o que comer ou beber em casa come ou bebe antes do cuidado que pode esperar, e abaixo da crítica passa na frente do uso não vital da
/// fila. A mesma regra para o parceiro e para o corpo do jogador livre.</summary>
public class EatBeforeCare443Tests
{
    private static readonly HashSet<string> FoodUses = ["meal", "meal-together", "snack", "drink", "cook", "bake"];

    /// <summary>O controle: o mesmo dado sem <c>vitalFirst</c>.</summary>
    internal static void NoVitalFirst(JsonObject root)
    {
        var critical = (root["NeedCritical"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["NeedCritical"])!.DeepClone().AsObject();
        Assert.True(critical.Remove("vitalFirst"));
        root["NeedCritical"] = critical;
    }

    /// <summary>#475: o mundo de antes da #443 e da #475 (o de `main`): sem <c>vitalFirst</c> e sem a compra devida antes do cuidado (<c>groceries.firstBelowDays</c>).</summary>
    internal static void Pre443(JsonObject root)
    {
        NoVitalFirst(root);
        NoFirstShop(root);
    }

    /// <summary>#475: o mesmo dado sem <c>groceries.firstBelowDays</c> (a compra só no despertar sem nada a fazer, ou com a casa sem comida e nenhum crítico).</summary>
    internal static void NoFirstShop(JsonObject root)
    {
        var shopping = (root["Shopping"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"])!.DeepClone().AsObject();
        Assert.True(shopping["groceries"]!.AsObject().Remove("firstBelowDays"));
        root["Shopping"] = shopping;
    }

    private static TickContext Ctx(Run run) => new(run.World, run.World.Rng, run.World.Scheduler, new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents());

    private static void Set(WorldState world, Npc npc, string id, double value)
    {
        long ms = world.CurrentDate.TotalMilliseconds;
        HomeLife.Add(world, npc, id, value - (HomeLife.Value(world, npc, id, ms) ?? 0), ms);
    }

    /// <summary>O casal às 14 h (fora da hora de refeição; o livro da comida aberto), Marina à toa em casa, sem uso nem fila, a despensa cheia e as necessidades postas: só a fome (e a higiene e a diversão) pedem.</summary>
    private static Run AtHome(bool body, bool data, double hunger, double hygiene = 25, double fun = 40)
    {
        var run = Couple(body, 14, 275, data ? null : NoVitalFirst);
        while (run.World.Food is null) run.Host.Cycle(run.Service); // a primeira hora cheia abre o livro da comida
        var (world, marina) = (run.World, run.Marina);
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var npc in new[] { run.Marina, run.Rafael })
        {
            ObjectUsage.Stop(world, Ctx(run), npc);
            npc.SetUseQueue(null);
            npc.SetCurrentActionAtMs(ActionType.Idle, now);
        }

        Assert.True(CriticalNeeds.AtHomeNow(world, marina));
        var household = world.FindHousehold(marina.Household!.Value)!;
        household.Deposit(new ResourceType(1), 20); // a comida crua
        household.Deposit(new ResourceType(2), 20); // a água
        household.Deposit(new ResourceType(3), 2);  // a refeição pronta
        world.FoodChanged();
        Set(world, marina, "hunger", hunger);
        Set(world, marina, "thirst", 100);
        Set(world, marina, "bladder", 95);
        Set(world, marina, "hygiene", hygiene);
        Set(world, marina, "fun", fun);
        Set(world, marina, "sleep", 90);
        return run;
    }

    /// <summary>Fome 32 (abaixo da procura, 45), higiene 25 e diversão 40 (abaixo das delas, e mais longe da linha): o parceiro (pelo cuidado do catálogo) e o corpo do jogador livre (pelo despertar) comem
    /// primeiro; sem o dado, o banho ou a TV vêm antes, como no caso da seed 263.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void Hungry_with_food_at_home_eats_before_the_care_that_can_wait(bool body, bool data)
    {
        var run = AtHome(body, data, hunger: 32);
        var (world, marina) = (run.World, run.Marina);
        long now = world.CurrentDate.TotalMilliseconds;
        bool started = body ? CriticalNeeds.OnWake(world, Ctx(run), marina, now) : ObjectUsage.TryCare(world, Ctx(run), marina);
        Assert.True(started);
        string use = marina.BodyTask!.Use!;
        if (data) Assert.Contains(use, FoodUses);
        else Assert.DoesNotContain(use, FoodUses); // o controle: o defeito (o cuidado que pode esperar vem antes da comida)
    }

    /// <summary>Sem fome (70), o cuidado segue como antes: o dado não troca nada.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_hunger_the_care_goes_on(bool body)
    {
        var run = AtHome(body, data: true, hunger: 70);
        var (world, marina) = (run.World, run.Marina);
        bool started = body ? CriticalNeeds.OnWake(world, Ctx(run), marina, world.CurrentDate.TotalMilliseconds) : ObjectUsage.TryCare(world, Ctx(run), marina);
        Assert.True(started);
        Assert.DoesNotContain(marina.BodyTask!.Use!, FoodUses);
    }

    private static int PieceWith(WorldState world, Npc npc, string useId)
    {
        var home = HomeLife.HomeOf(world, npc)!;
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!).ToList();
        int at = pieces.FindIndex(p => p.Spot is not null && world.ObjectCatalog!.Find(p.Id)?.Uses?.Any(u => u.Id == useId) == true);
        Assert.True(at >= 0, useId);
        return at;
    }

    /// <summary>A roupa que o banho põe na frente da fila (Wardrobe.OnUseDone) com a fome crítica (12, abaixo de 18): com o dado, a pessoa come antes e a roupa espera na fila; sem o dado, veste-se com fome.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void Critical_hunger_jumps_ahead_of_the_queued_dressing(bool body, bool data)
    {
        var run = AtHome(body, data, hunger: 12, hygiene: 90, fun: 90);
        var (world, marina) = (run.World, run.Marina);
        var home = HomeLife.HomeOf(world, marina)!;
        var dress = new QueuedUse(home.Id.Value, PieceWith(world, marina, "dress"), "dress");
        marina.SetUseQueue([dress]);
        Assert.True(ObjectUsage.DrainQueue(world, Ctx(run), marina));
        if (data)
        {
            Assert.Contains(marina.BodyTask!.Use!, FoodUses);
            Assert.Equal([dress], marina.UseQueue!); // a roupa segue depois da refeição
        }
        else Assert.Equal("dress", marina.BodyTask!.Use);
    }

    /// <summary>A refeição que já estava na fila depois da roupa vem para a frente (sem uma segunda refeição).</summary>
    [Fact]
    public void A_queued_meal_moves_ahead_instead_of_a_second_one()
    {
        var run = AtHome(body: false, data: true, hunger: 12, hygiene: 90, fun: 90);
        var (world, marina) = (run.World, run.Marina);
        var home = HomeLife.HomeOf(world, marina)!;
        var dress = new QueuedUse(home.Id.Value, PieceWith(world, marina, "dress"), "dress");
        var meal = new QueuedUse(home.Id.Value, PieceWith(world, marina, "meal"), "meal");
        marina.SetUseQueue([dress, meal]);
        Assert.True(ObjectUsage.DrainQueue(world, Ctx(run), marina));
        Assert.Equal("meal", marina.BodyTask!.Use);
        Assert.Equal([dress], marina.UseQueue!);
    }

    /// <summary>O dado é validado: só necessidades com linha de procura.</summary>
    [Fact]
    public void Vital_first_only_lists_needs_with_a_seek_line()
    {
        var root = SandboxFixtures.Parse();
        var critical = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["NeedCritical"]!.DeepClone().AsObject();
        critical["vitalFirst"] = new JsonArray("hunger", "fun");
        root["NeedCritical"] = critical;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("vitalFirst", loaded.Error);
    }

    internal sealed record Week(int WaitingCareHungry, int DressedCritical, int HungerCritical);

    /// <summary>Seis dias de hora em hora na seed 263, o Seu Joaquim com comida em casa: as horas na TV ou no banho com a fome abaixo da procura (45), as horas se vestindo ou lavando roupa com a fome
    /// abaixo da crítica (18) e as horas de fome crítica.</summary>
    internal static Week Joaquim(Action<JsonObject>? edit, ulong seed = 263)
    {
        var root = SandboxFixtures.WithoutTradesman(SandboxFixtures.Parse()); // #431: o comerciante que mora só (o caso da issue; o mundo de antes do filho Paulo)
        root["Seed"] = seed;
        edit?.Invoke(root);
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var joaquim = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        var household = world.FindHousehold(joaquim.Household!.Value)!;
        int waiting = 0, dressed = 0, critical = 0;
        for (int h = 0; h < 24 * 6; h++)
        {
            clock.Tick(world);
            double hunger = HomeLife.Value(world, joaquim, "hunger", world.CurrentDate.TotalMilliseconds) ?? 100;
            bool food = household.Stock.GetValueOrDefault(new ResourceType(1)) + household.Stock.GetValueOrDefault(new ResourceType(3)) > 0;
            string? use = joaquim.BodyTask?.Use;
            if (food && hunger < 45 && use is "watch" or "shower") waiting++;
            if (food && hunger < 18 && use is "dress" or "laundry") dressed++;
            if (hunger < 18) critical++;
        }

        return new Week(waiting, dressed, critical);
    }

    /// <summary>O caso da issue, causal: sem o dado, o Seu Joaquim vê TV (fome 27) e toma banho (20,8) com comida em casa e se veste com a fome a 14 (a roupa da fila); com o dado, nenhuma dessas horas.
    /// Desde a #495 (AD-355) a semana da seed não chega mais ao caso sem o dado: o controle causal é o pareado por construção (a medida de 200 seeds, AD-347, é a do agregado).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Seed_263_Seu_Joaquim_eats_before_tv_shower_and_dressing()
    {
        // #296: a semana da 263 é a de antes do carro no dia a dia; em 150 sementes a espera com fome fica igual (49 horas com o carro, 44 sem) e a fome crítica também (20 e 20)
        // #305: a semana da 263 é a de antes da fé; no agregado de 150 sementes, a espera com fome é a mesma (47 horas com ela, 44 sem) e a fome crítica também (20 e 20)
        var now = Joaquim(r => SandboxFixtures.WithoutFaith(SandboxFixtures.WithoutDailyCar(r)));
        var before = Joaquim(r => { SandboxFixtures.WithoutFaith(SandboxFixtures.WithoutDailyCar(r)); NoVitalFirst(r); });
        string table = $"com vitalFirst {now}; sem {before}";
        // #495 (AD-355): com o mercado na escolha do tempo livre também de casa vazia, o Seu Joaquim passa a hora depois do turno do 1º dia no mercado e a semana da 263 não chega mais à TV e ao
        // banho com fome nem sem o dado (o controle de antes: o defeito sem o dado). O efeito causal do dado segue pareado, com e sem ele, por construção (Hungry_with_food_at_home_eats_before_the_care_that_can_wait
        // e Critical_hunger_jumps_ahead_of_the_queued_dressing); aqui fica a semana da seed com o dado, agora também sem nenhuma hora de fome crítica (antes 2)
        Assert.True(now.WaitingCareHungry == 0 && now.DressedCritical == 0 && now.HungerCritical == 0, table);
    }

    internal sealed record Tally(int People, int HungerCritical, int ThirstCritical, int HungerZero, int CareWhileHungry, int Sleep, int Faints, int Meals, int EmptyHours, int Trips, int NoFoodHours);

    /// <summary>A medida da vila do sandbox (as 7 pessoas do casal e dos vizinhos) de hora em hora: horas de fome e sede críticas, de fome a 0, de cuidado com fome, de sono, desmaios, refeições, horas de casa sem
    /// comida fresca nem pronta (<c>EmptyHours</c>: pode haver o arroz e feijão do aperto, #360), idas ao mercado e horas de casa sem comida nenhuma (<c>NoFoodHours</c>, #475: nem o básico).</summary>
    internal static Tally Measure(ulong seed, Action<JsonObject>? edit, int days)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        edit?.Invoke(root);
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var people = world.Npcs.Where(n => n.ExtraNeeds is not null).ToList();
        int hc = 0, tc = 0, hz = 0, care = 0, sleep = 0, meals = 0, empty = 0, trips = 0, noFood = 0;
        var lastUse = new Dictionary<long, string?>();
        var homes = people.Select(p => p.Household!.Value).Distinct().ToList();
        var onTrip = new HashSet<long>();
        for (int h = 0; h < 24 * days; h++)
        {
            clock.Tick(world);
            long ms = world.CurrentDate.TotalMilliseconds;
            foreach (var hid in homes)
            {
                if (world.FindHousehold(hid) is not { } hh) continue; // a casa que se desfez (a morte de quem morava só)
                long fresh = hh.Stock.GetValueOrDefault(new ResourceType(1)) + hh.Stock.GetValueOrDefault(new ResourceType(3));
                if (fresh == 0) empty++;
                if (fresh + hh.Stock.GetValueOrDefault(new ResourceType(4)) == 0) noFood++;
                bool t = world.Food?.Of(hid.Value)?.Trip is not null;
                if (t && onTrip.Add(hid.Value)) trips++;
                if (!t) onTrip.Remove(hid.Value);
            }

            foreach (var p in people.Where(p => p.IsAlive))
            {
                double hunger = HomeLife.Value(world, p, "hunger", ms) ?? 100, thirst = HomeLife.Value(world, p, "thirst", ms) ?? 100;
                if (hunger < 18) hc++;
                if (thirst < 18) tc++;
                if (hunger <= 0.5) hz++;
                if (hunger < 45 && p.BodyTask is { Use: { } use } && !FoodUses.Contains(use)) care++;
                if (p.CurrentAction == ActionType.Sleep) sleep++;
                string? u = p.BodyTask?.Use;
                if (u is "meal" or "snack" or "meal-together" && lastUse.GetValueOrDefault(p.Id.Value) != u) meals++;
                lastUse[p.Id.Value] = u;
            }
        }

        var ids = people.Select(p => p.Id.Value).ToHashSet();
        return new Tally(people.Count, hc, tc, hz, care, sleep, world.Careers!.Notices.Count(n => ids.Contains(n.Npc) && n.Kind.Contains("faint")), meals, empty, trips, noFood);
    }

    /// <summary>A medida do PR (AD-347): <c>LW443_SEEDS</c> sementes a partir de 263, <c>LW443_DAYS</c> dias, o mundo de hoje contra o de antes da #443 e da #475 (<see cref="Pre443"/>), uma linha por
    /// semente em <c>LW_TRACE_OUT</c>. Manual: tire o Skip e rode
    /// <c>bash scripts/test.sh --filter Vital_first_village_measure</c>.</summary>
    [Fact(Skip = "medida manual (AD-347): tire o Skip, rode e reverta")]
    public void Vital_first_village_measure()
    {
        int days = int.Parse(Environment.GetEnvironmentVariable("LW443_DAYS") ?? "12");
        ulong seeds = ulong.Parse(Environment.GetEnvironmentVariable("LW443_SEEDS") ?? "200");
        var sb = new StringBuilder();
        for (ulong seed = 263; seed < 263 + seeds; seed++)
            sb.AppendLine($"{seed} on {Measure(seed, null, days)} off {Measure(seed, Pre443, days)}");
        File.WriteAllText(Environment.GetEnvironmentVariable("LW_TRACE_OUT") ?? Path.Combine(Path.GetTempPath(), "vital-first-443.txt"), sb.ToString());
    }
}
