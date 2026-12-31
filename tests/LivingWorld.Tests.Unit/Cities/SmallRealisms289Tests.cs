using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#289 (AD-320, AD-321): os pequenos realismos do 15º teste de jogo, medidos no sandbox inteiro (os sete moradores, livres) por <see cref="Days"/> dias em três sementes. O controle é o mesmo mundo
/// sem as regras novas do dado (<c>visits.custom.awakeMin</c>, <c>goals.wishGapDays</c>, <c>bedtime.topUp</c>, <c>pastimes[dishes].afterMeal</c> e as frases <c>texts.idle*</c>): cada medida é zero com elas
/// e aparece sem elas. Uma corrida por semente e regra, compartilhada (só valores observados saem dela).</summary>
public class SmallRealisms289Tests
{
    private const int Days = 10;
    private static readonly ulong[] Seeds = [275, 11, 5];
    private static readonly long DayMs = 24 * WorldMillis.PerHour;

    internal sealed record Seen(int EarlyVisits, int Visits, int QuickWishes, int Purchases, int SecondSuppers, int DishesBeforeMeal, int IdleWithoutWhy, int IdleSamples);

    private static string Catalog(string name) => File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", $"{name}.json"));

    /// <summary>O costume de visita de antes de #289 (o escuro a 5%, sem <c>awakeMin</c>) num <c>Social</c> já posto ou no do arquivo: para quem mede outra coisa a partir de uma visita das 07:00 ou do mundo
    /// em que o vizinho ainda tocava de madrugada.</summary>
    internal static JsonObject OldVisits(JsonObject root)
    {
        var social = (root["Social"] ?? JsonNode.Parse(Catalog("social"))!["Social"])!.DeepClone();
        social["rules"]!["visits"]!["custom"] = new JsonObject { ["darkFactor"] = 0.05 };
        root["Social"] = social;
        return root;
    }

    /// <summary>Só o ritmo de compras de antes (sem <c>goals.wishGapDays</c>): para quem mede o uso do que a casa compra e precisa da compra cedo.</summary>
    internal static void NoWishGap(JsonObject root)
    {
        var plan = (root["DayPlan"] ?? JsonNode.Parse(Catalog("home-life"))!["DayPlan"])!.DeepClone();
        plan["goals"]!.AsObject().Remove("wishGapDays");
        root["DayPlan"] = plan;
    }

    /// <summary>O controle: o dado de antes de #289 (sobre o <c>DayPlan</c>, o <c>NeedCritical</c> e o <c>Social</c> já postos, ou os do arquivo).</summary>
    internal static void Before(JsonObject root)
    {
        OldVisits(root);
        var life = JsonNode.Parse(Catalog("home-life"))!;
        var plan = (root["DayPlan"] ?? life["DayPlan"])!.DeepClone();
        plan["goals"]!.AsObject().Remove("wishGapDays");
        foreach (var item in plan["pastimes"]!["items"]!.AsArray()) { item!.AsObject().Remove("afterMeal"); item.AsObject().Remove("readyWithinMin"); } // #397: a comida pronta que segura a louça vive dentro do afterMeal
        foreach (var key in new[] { "idleLeave", "idleShift", "idleMeal", "idleRest", "idleOut" }) plan["texts"]!.AsObject().Remove(key);
        root["DayPlan"] = plan;
        var critical = (root["NeedCritical"] ?? life["NeedCritical"])!.DeepClone();
        critical["bedtime"]!.AsObject().Remove("topUp");
        root["NeedCritical"] = critical;
    }

    private static readonly Dictionary<(ulong, bool), Lazy<Seen>> Runs =
        Seeds.SelectMany(s => new[] { (s, true), (s, false) }).ToDictionary(k => k, k => new Lazy<Seen>(() => Live(k.Item1, k.Item2)));

    private static Seen Of(ulong seed, bool rules) => Runs[(seed, rules)].Value;

    private static Seen Live(ulong seed, bool rules)
    {
        var run = rules ? Couple(body: false, 7, seed) : Couple(body: false, 7, seed, Before);
        var world = run.World;
        var visits = new HashSet<(long, long)>();
        var lastTask = new Dictionary<long, long>();
        var lastMeal = new Dictionary<long, long>();
        var cooks = new Dictionary<long, long>(); // prédio -> último cozinhar
        var pendingDishes = new List<(long Building, long At)>();
        var parcels = new HashSet<(long, int)>();
        var lastBuy = new Dictionary<long, long>();
        int early = 0, quick = 0, purchases = 0, second = 0, dishesBefore = 0, idleNoWhy = 0, idle = 0;
        long stop = world.CurrentDate.TotalMilliseconds + Days * DayMs, nextSample = 0;
        var wishes = WishObjects(world);
        var saved = new Dictionary<long, string>();
        var nightShift = new Dictionary<long, bool>();
        var eating = new HashSet<long>();
        var fedFull = new Dictionary<long, bool>();
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var n in world.Npcs) // #498: o quanto a refeição de antes encheu (a janta que deixou a fome em 80, a porção do bolo assado às 18:45, não é a janta cheia de que a regra fala)
            {
                bool eatingNow = n.IsAlive && n.BodyTask is { Use: "meal" };
                if (eating.Remove(n.Id.Value) && !eatingNow) fedFull[n.Id.Value] = (HomeLife.Value(world, n, "hunger", now) ?? 100) >= 90;
                if (eatingNow) eating.Add(n.Id.Value);
            }

            foreach (var n in world.Npcs)
            {
                if (!n.IsAlive || n.BodyTask is not { } t || lastTask.TryGetValue(n.Id.Value, out var s) && s == t.StartedAtMs) continue;
                lastTask[n.Id.Value] = t.StartedAtMs;
                if (t.Use == "cook") cooks[t.Building] = now;
                if (t.Use == "dishes" && cooks.TryGetValue(t.Building, out var cooked) && now - cooked <= WorldMillis.PerHour) pendingDishes.Add((t.Building, now));
                if (t.Use != "meal") continue;
                dishesBefore += pendingDishes.Count(d => d.Building == t.Building && now - d.At <= 30 * 60_000L); // a louça lavada entre o fogão e a mesa, com a mesa a meia hora
                pendingDishes.RemoveAll(d => d.Building == t.Building);
                if (LateInOwnDay(world, n, now, nightShift) && lastMeal.TryGetValue(n.Id.Value, out var prev) && now - prev < 4 * WorldMillis.PerHour && fedFull.GetValueOrDefault(n.Id.Value, true)) second++; // a segunda janta (depois de uma janta que encheu)
                lastMeal[n.Id.Value] = now;
            }

            foreach (var v in world.Careers?.Visits ?? [])
            {
                if (!visits.Add((v.Visitor, v.StartedMs))) continue;
                var host = world.FindNpc(new NpcId(v.Host))!;
                var visitor = world.FindNpc(new NpcId(v.Visitor))!;
                if (now - Rhythm.AnchorMs(world, host, now) < 120 * 60_000L || now - Rhythm.AnchorMs(world, visitor, now) < 120 * 60_000L) early++;
            }

            foreach (var home in world.Households)
            {
                if (world.Careers?.SavingOf(home.Id.Value)?.Goal is { } goal) saved[home.Id.Value] = HomePlan.Of(world)!.Goals!.Items.Single(g => g.Id == goal).Buy; // #304: lido agora, a peça inventada entra nas metas com o mundo andando; a meta guardada é decisão de antes (a compra dela vem quando o dinheiro chega)
                if (home.Dwelling is not { } d || world.FindBuilding(d)?.Edit?.Parcels is not { } list) continue;
                foreach (var p in list)
                {
                    if (p.Buyer is null || !parcels.Add((d.Value, p.Seq))) continue;
                    purchases++;
                    if (wishes.Contains(p.Id) && saved.GetValueOrDefault(home.Id.Value) != p.Id && lastBuy.TryGetValue(home.Id.Value, out var last) && now / DayMs - last < 6) quick++; // o desejo sem falta logo depois de outra compra
                    lastBuy[home.Id.Value] = now / DayMs;
                    if (saved.GetValueOrDefault(home.Id.Value) == p.Id) saved.Remove(home.Id.Value);
                }
            }

            if (now < nextSample) continue;
            nextSample = now + 10 * 60_000L;
            foreach (var n in world.Npcs)
            {
                if (!n.IsAlive || n.ExtraNeeds is null || n.CurrentAction != ActionType.Idle || n.BodyTask is not null) continue;
                idle++;
                if (PlayerTasks.ThoughtOf(world, n) is null) idleNoWhy++;
            }
        }

        return new Seen(early, visits.Count, quick, purchases, second, dishesBefore, idleNoWhy, idle);
    }

    /// <summary>A janta é a refeição do fim do dia da própria pessoa. Quem trabalha de dia (ou não trabalha): depois das 20:00 do relógio, como sempre. Quem tem
    /// o turno começando de noite (17:00 às 04:00): 13 h depois de acordar (as 20:00 de quem levanta às 07:00). Sem isso o café e o almoço de quem trabalha à
    /// noite (16:45 e 20:40, a 4 h um do outro) contavam como "segunda janta". O turno é o primeiro visto da pessoa na corrida.</summary>
    private static bool LateInOwnDay(WorldState world, LivingWorld.Domain.Population.Npc n, long now, Dictionary<long, bool> nightShift)
    {
        if (!nightShift.TryGetValue(n.Id.Value, out bool night))
            nightShift[n.Id.Value] = night = HomePlan.NextCommitment(world, n, now) is { } shift && shift.Start % DayMs is var at
                && (at >= 17 * WorldMillis.PerHour || at < 4 * WorldMillis.PerHour);
        return night ? now - Rhythm.AnchorMs(world, n, now) >= 13 * WorldMillis.PerHour : now % DayMs >= 20 * WorldMillis.PerHour;
    }

    /// <summary>Os objetos que o plano só compra por desejo sem falta sentida (nenhuma meta que os compra tem necessidade, humor ou momento no <c>when</c>).</summary>
    private static HashSet<string> WishObjects(WorldState world)
    {
        var goals = HomePlan.Of(world)!.Goals!.Items;
        return goals.Select(g => g.Buy).Where(buy => goals.Where(g => g.Buy == buy).All(g => g.When.All(c => c.Kind is not ("need" or "mood" or "moment")))).ToHashSet();
    }

    private static int Sum(bool rules, Func<Seen, int> f) => Seeds.Sum(s => f(Of(s, rules)));

    [Fact]
    [Trait("Speed", "Slow")]
    public void Nobody_rings_the_door_of_someone_who_just_woke_nor_leaves_to_visit_right_after_waking()
    {
        Assert.True(Sum(true, s => s.Visits) >= 15, "as visitas seguem acontecendo");
        Assert.Equal(0, Sum(true, s => s.EarlyVisits));
        Assert.True(Sum(false, s => s.EarlyVisits) >= 1, "controle: sem awakeMin o vizinho toca às 05:40 em quem levantou há 10 min");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_wish_without_a_felt_lack_does_not_become_a_purchase_every_day()
    {
        Assert.True(Sum(true, s => s.Purchases) >= 3, "as casas ainda compram");
        Assert.Equal(0, Sum(true, s => s.QuickWishes));
        Assert.True(Sum(false, s => s.QuickWishes) >= 1, "controle: sem wishGapDays o casal compra algo todo dia na volta do turno");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Before_bed_a_person_who_had_dinner_tops_up_with_a_snack_not_a_second_dinner()
    {
        Assert.Equal(0, Sum(true, s => s.SecondSuppers));
        Assert.True(Sum(false, s => s.SecondSuppers) >= 1, "controle: sem topUp a ceia é uma refeição inteira 3 h depois do jantar");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_dishes_wait_for_the_meal_that_is_about_to_start()
    {
        Assert.Equal(0, Sum(true, s => s.DishesBeforeMeal));
        Assert.True(Sum(false, s => s.DishesBeforeMeal) >= 1, "controle: sem afterMeal lava-se a louça entre o fogão e a mesa (e de novo depois)");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_idle_person_has_a_why_from_the_engine()
    {
        Assert.True(Sum(true, s => s.IdleSamples) > 100);
        Assert.Equal(0, Sum(true, s => s.IdleWithoutWhy));
        Assert.True(Sum(false, s => s.IdleWithoutWhy) >= 1, "controle: sem as frases idle* o parado não tem pensamento");
    }
}
