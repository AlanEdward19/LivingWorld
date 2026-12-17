using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#427 (AD-332): quem conserta a peça quebrada é uma pessoa, em dado (<c>Repair</c>): o morador que sabe (a habilidade da peça) compra só a peça e conserta de joelhos diante dela, gastando
/// o tempo dele, com chance de errar pela habilidade; sem ele, a casa chama o ofício (a carreira com <c>calls</c>), que vai a pé até a casa no horário dele, conserta e leva a mão de obra. A mesma
/// regra para o jogador e o NPC; a geladeira e o freezer também. Sem ninguém que saiba, o caminho de antes (o prazo do dado, pago à loja).</summary>
public class Repair427Tests(ITestOutputHelper output)
{
    private const long Hour = WorldMillis.PerHour;
    private const long DayMs = 24L * Hour;
    private static readonly SkillType Repairs = new(7);

    internal static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    internal static Building HomeOf(WorldState world, Npc npc) => world.FindBuilding(world.FindHousehold(npc.Household!.Value)!.Dwelling!.Value)!;

    internal static int PieceOf(WorldState world, Building home, string id) => HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => p.Spot is not null && p.Id == id);

    internal static HouseFood HouseOf(WorldState world, Npc npc) => FoodSpoilage.Open(world, world.FindHousehold(npc.Household!.Value)!, world.CurrentDate.TotalMilliseconds)!;

    internal static long Wallets(Run run) => run.Marina.Wallet.Amount + run.Rafael.Wallet.Amount;

    internal static BrokenStorage Break(WorldState world, Npc npc, string id)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var wear = FurnitureWear.RulesOf(world)!.Item(id)!; // #428: a geladeira e o freezer também gastam (pelas horas ligada): o registro da quebra é o do desgaste
        var b = new BrokenStorage
        {
            Object = id,
            UntilMs = now + (long)(wear.RepairHours * Hour),
            Cost = wear.RepairCost,
            Piece = PieceOf(world, HomeOf(world, npc), id),
        };
        (HouseOf(world, npc).Broken ??= []).Add(b);
        return b;
    }

    internal static JsonObject Repair(JsonObject root)
    {
        var repair = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Repair"]!.DeepClone().AsObject();
        root["Repair"] = repair;
        return repair;
    }

    /// <summary>O sandbox às 10h (ou <paramref name="startHour"/>) com Marina livre em casa; <paramref name="fail"/> fixa a chance de errar (para o teste não depender do sorteio).</summary>
    internal static Run Home(double fail, bool body = false, Action<JsonObject>? edit = null, ulong seed = 427, int startHour = 10)
    {
        var run = Couple(body: body, startHour: startHour, seed: seed, root =>
        {
            Repair(root)["fail"] = new JsonObject { ["atMin"] = fail, ["atMax"] = fail };
            edit?.Invoke(root);
        });
        run.World.Careers!.RemoveJob(run.Marina.Id.Value);
        run.Marina.SetCurrentActionAtMs(ActionType.Idle, run.World.CurrentDate.TotalMilliseconds);
        return run;
    }

    /// <summary>#430: o casal já tomou o café e almoçou hoje (os hábitos de comer cumpridos): a ida à loja da peça não espera a refeição da casa (a regra comum das idas, <c>ShopTrip</c>), e o conserto
    /// começa na hora do teste por construção, não pelo acaso da agenda do almoço.</summary>
    internal static void Fed(Run run)
    {
        long now = run.World.CurrentDate.TotalMilliseconds, day = now / DayMs;
        foreach (var n in new[] { run.Marina, run.Rafael })
            foreach (var habit in new[] { "breakfast", "lunch" }) run.World.CareersLedger().MarkHabitDone(n.Id.Value, habit, day, now);
    }

    /// <summary>Anda o relógio até a peça sair da lista de quebradas (ou o limite); devolve quem foi visto consertando dentro da casa.</summary>
    internal static HashSet<string> Until(Run run, BrokenStorage b, Building home, long limitMs)
    {
        var world = run.World;
        var seen = new HashSet<string>();
        long end = world.CurrentDate.TotalMilliseconds + limitMs;
        while (world.CurrentDate.TotalMilliseconds < end && HouseOf(world, run.Marina).Broken?.Contains(b) == true)
        {
            foreach (var n in world.AliveNpcIndex.Alive)
                if (n.BodyTask is { Use: "repair", Doing: true } t && t.Building == home.Id.Value && PlayerGround.InsideBuilding(world, n) == home.Id.Value) seen.Add(n.Name);
            run.Clock.Tick(world, 60_000);
        }

        return seen;
    }

    [Fact]
    public void A_resident_who_knows_how_buys_only_the_part_and_fixes_the_shower_kneeling_at_it_in_the_house()
    {
        var run = Home(fail: 0);
        var world = run.World;
        run.Marina.GainSkill(Repairs, 90, 100);
        var home = HomeOf(world, run.Marina);
        var b = Break(world, run.Marina, "shower");
        long wallets = Wallets(run), part = HomeRepair.RulesOf(world)!.Item("shower")!.Part;
        HomeRepair.Hourly(world, Ctx(world), world.CurrentDate.TotalMilliseconds);
        Assert.Equal(run.Marina.Id.Value, b.By); // quem sabe em casa pega o conserto (não o prazo do dado)
        var seen = Until(run, b, home, 6 * Hour);
        Assert.DoesNotContain(b, HouseOf(world, run.Marina).Broken ?? []);
        Assert.Contains(run.Marina.Name, seen); // de joelhos diante da peça, dentro da casa
        Assert.Equal(wallets - part, Wallets(run)); // só a peça: a mão de obra é dela mesma
        Assert.Contains(world.Careers!.Notices, n => n.Kind == "wear-fixed" && n.Text.Contains("comprou só a peça"));
        Assert.True(run.Marina.Skills.Get(Repairs) > 90); // conserto é prática
    }

    [Fact]
    public void A_resident_who_fails_keeps_the_part_bought_and_the_old_repair_charges_only_the_rest()
    {
        var run = Home(fail: 1, edit: r => SandboxFixtures.WithoutTradesman(r)); // #431: sem o ofício na cidade, quem errou deixa a peça para o caminho de antes (com ele, o chamado: Repair431Tests)
        Fed(run); // #430: a ida à loja da peça sai já, sem esperar o almoço
        var world = run.World;
        run.Marina.GainSkill(Repairs, 30, 100);
        var home = HomeOf(world, run.Marina);
        var b = Break(world, run.Marina, "shower");
        long wallets = Wallets(run), cost = b.Cost, part = HomeRepair.RulesOf(world)!.Item("shower")!.Part;
        HomeRepair.Hourly(world, Ctx(world), world.CurrentDate.TotalMilliseconds);
        for (int i = 0; i < 240 && !b.SelfFailed; i++) run.Clock.Tick(world, 60_000);
        Assert.Equal(wallets - part, Wallets(run)); // comprou a peça
        Assert.True(b.SelfFailed); // tentou e errou: não tenta de novo
        Assert.Null(b.By);
        Assert.Equal(cost - part, b.Cost); // a peça comprada sai do que falta
        Assert.Contains(world.Careers!.Notices, n => n.Kind == "repair-failed");
        Until(run, b, home, 2 * DayMs);
        Assert.DoesNotContain(b, HouseOf(world, run.Marina).Broken ?? []); // o caminho de antes conserta (o prazo conta da tentativa)
        Assert.Contains(world.Careers!.Notices, n => n.Kind == "wear-fixed" && n.Amount == cost - part); // a loja cobra só o resto: a peça e o resto somam o mesmo custo
    }

    [Fact]
    public void A_broken_fridge_is_on_the_same_list_and_someone_who_knows_fixes_it()
    {
        var run = Home(fail: 0);
        Fed(run); // #430: a ida à loja da peça sai já, sem esperar o almoço
        var world = run.World;
        run.Marina.GainSkill(Repairs, 90, 100);
        var b = Break(world, run.Marina, "fridge");
        long wallets = Wallets(run);
        HomeRepair.Hourly(world, Ctx(world), world.CurrentDate.TotalMilliseconds);
        Assert.Equal(run.Marina.Id.Value, b.By);
        var seen = Until(run, b, HomeOf(world, run.Marina), 8 * Hour);
        Assert.DoesNotContain(b, HouseOf(world, run.Marina).Broken ?? []);
        Assert.Contains(run.Marina.Name, seen);
        Assert.Equal(wallets - HomeRepair.RulesOf(world)!.Item("fridge")!.Part, Wallets(run));
        Assert.Contains(world.Careers!.Notices, n => n.Text.Contains("a geladeira") && n.Text.Contains("consertou"));
    }

    [Fact]
    public void Without_anyone_who_knows_the_house_calls_the_trade_who_walks_there_in_his_shift_and_takes_the_labor()
    {
        var run = Home(fail: 0, edit: Tomas);
        var world = run.World;
        var tomas = world.AliveNpcIndex.Alive.Single(n => n.Name == "Seu Tomás");
        var home = HomeOf(world, run.Marina);
        var b = Break(world, run.Marina, "sink");
        long wallets = Wallets(run), pro = tomas.Wallet.Amount, part = HomeRepair.RulesOf(world)!.Item("sink")!.Part, cost = b.Cost;
        HomeRepair.Hourly(world, Ctx(world), world.CurrentDate.TotalMilliseconds);
        Assert.Equal(tomas.Id.Value, b.By);
        Assert.True(b.Pro);
        var seen = Until(run, b, home, 3 * DayMs); // o horário dele manda (não o prazo do dado)
        Assert.DoesNotContain(b, HouseOf(world, run.Marina).Broken ?? []);
        Assert.Contains(tomas.Name, seen); // foi até a casa e consertou lá dentro
        Assert.Equal(wallets - cost, Wallets(run));
        Assert.True(tomas.Wallet.Amount >= pro + cost - part, $"a mão de obra vai para quem consertou ({pro} -> {tomas.Wallet.Amount})");
    }

    [Fact]
    public void The_player_who_knows_how_gets_the_repair_offer_and_fixes_by_the_same_rule()
    {
        var run = Home(fail: 0, body: true);
        var world = run.World;
        var marina = run.Marina;
        Assert.DoesNotContain(PlayerInteractions.Offers(world, marina), o => o.Kind == PlayerInteractions.RepairKind); // nada quebrado: nada a consertar
        var b = Break(world, marina, "sink");
        Assert.DoesNotContain(PlayerInteractions.Offers(world, marina), o => o.Kind == PlayerInteractions.RepairKind); // sem a habilidade: não sabe
        marina.GainSkill(Repairs, 60, 100);
        var offer = PlayerInteractions.Offers(world, marina).Single(o => o.Kind == PlayerInteractions.RepairKind);
        string verb = Assert.Single(offer.Verbs);
        long wallets = Wallets(run);
        var started = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.RepairKind, offer.Id, verb, null, 6);
        Assert.True(started.IsSuccess, started.Error);
        Assert.Equal(marina.Id.Value, b.By);
        var seen = Until(run, b, HomeOf(world, marina), 4 * Hour);
        Assert.DoesNotContain(b, HouseOf(world, marina).Broken ?? []);
        Assert.Contains(marina.Name, seen);
        Assert.Equal(wallets - HomeRepair.RulesOf(world)!.Item("sink")!.Part, Wallets(run));
    }

    [Fact]
    public void The_loader_refuses_repair_without_the_house_ledger_or_with_a_wrong_field()
    {
        foreach (var (edit, hint) in new (Action<JsonObject>, string)[]
                 {
                     (r => Repair(r)["items"]![0]!["object"] = "nave-espacial", "Repair.items[0].object"),
                     (r => Repair(r)["fail"]!["atMin"] = 2, "Repair.fail"),
                     (r => Repair(r)["hours"] = new JsonArray(20, 8), "Repair.hours"),
                     (r => Repair(r)["use"]!["consumes"] = new JsonArray(), "Repair.use"),
                 })
        {
            var root = SandboxFixtures.Parse();
            edit(root);
            var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());
            Assert.False(loaded.IsSuccess);
            Assert.Contains(hint, loaded.Error);
        }
    }

    /// <summary>Seu Tomás vira o eletricista e encanador da vila (a carreira com <c>calls</c>), com a habilidade de reparos.</summary>
    internal static void Tomas(JsonObject root)
    {
        SandboxFixtures.WithoutTradesman(root); // #431: o braço do ofício de #427 é o Seu Tomás (o mundo de antes do Paulo)
        foreach (var start in root["CareerStart"]!.AsArray())
            if ((string)start!["Member"]! == "Seu Tomás") start["Career"] = "reparos";
        foreach (var h in root["AuthoredHouseholds"]!.AsArray())
            foreach (var m in h!["Members"]!.AsArray())
                if ((string)m!["Name"]! == "Seu Tomás") (m["Skills"] ??= new JsonObject())["7"] = 55;
    }

    /// <summary>Sem ninguém que saiba (o controle): tira a habilidade de reparos de todos e, #431, o ofício de reparos do sandbox.</summary>
    internal static void Nobody(JsonObject root)
    {
        SandboxFixtures.WithoutTradesman(root);
        foreach (var h in root["AuthoredHouseholds"]!.AsArray())
            foreach (var m in h!["Members"]!.AsArray())
                m!["Skills"]?.AsObject().Remove("7");
    }

    internal sealed record Long(int Broke, int ByResident, int ByPro, int Old, long ProEarned);

    /// <summary>60 dias do sandbox: as peças quebradas, as consertadas por um morador que estava na casa, pelo ofício que foi até ela (e o que ele ganhou), e pelo caminho de antes.</summary>
    internal static Long Measure(ulong seed, Action<JsonObject>? edit, int days = 60, Action<Run>? setup = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var world = run.World;
        setup?.Invoke(run);
        var tomas = world.AliveNpcIndex.Alive.Single(n => n.Name == "Seu Tomás");
        long prevWallet = tomas.Wallet.Amount, earned = 0, lastNotice = -1;
        var inside = new HashSet<(long Npc, long Building)>();
        var open = new Dictionary<BrokenStorage, (long Household, long? By, bool Pro)>();
        int broke = 0, byResident = 0, byPro = 0, old = 0;
        Live(run, days, w =>
        {
            foreach (var n in w.AliveNpcIndex.Alive)
                if (n.BodyTask is { Use: "repair", Doing: true } t && PlayerGround.InsideBuilding(w, n) == t.Building) inside.Add((n.Id.Value, t.Building));
            foreach (var house in w.Food?.Houses ?? [])
                foreach (var b in house.Broken ?? [])
                    if (b.Object is not ("lamp" or "bedside")) // #428: trocar a lâmpada não pede saber consertar (minSkill 0): fica fora desta medida de quem sabe
                        open[b] = (house.Household, b.By ?? (open.TryGetValue(b, out var was) ? was.By : null), b.Pro || open.TryGetValue(b, out var p) && p.Pro);
            foreach (var n in w.Careers!.Notices)
            {
                if (n.Id <= lastNotice) continue;
                lastNotice = n.Id;
                if (n.Kind is "wear-broke" or "food-broke" && !n.Text.Contains("lâmpada")) broke++;
            }

            foreach (var (b, info) in open.ToList())
            {
                if (w.Food!.Houses.Any(h => h.Household == info.Household && h.Broken?.Contains(b) == true)) continue;
                open.Remove(b);
                long building = w.FindHousehold(new HouseholdId(info.Household))?.Dwelling?.Value ?? -1;
                if (info.By is { } by && inside.Contains((by, building)) && !b.SelfFailed)
                {
                    if (!info.Pro) byResident++;
                    else
                    {
                        byPro++;
                        if (by == tomas.Id.Value) earned += tomas.Wallet.Amount - prevWallet; // a mão de obra cai na carteira de quem consertou, na hora
                    }
                }
                else old++;
            }

            prevWallet = tomas.Wallet.Amount;
        });
        return new Long(broke, byResident, byPro, old, earned);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_sixty_days_a_person_who_was_in_the_house_repairs_and_without_anyone_who_knows_the_old_path_repairs()
    {
        var seeds = new ulong[] { 275, 11, 280 };
        // por construção: Marina sabe consertar e está livre em casa quando o chuveiro quebra; em cada semente quem conserta dentro da casa é um morador (sem depender do sorteio de quebra nem, #430, do de
        // errar: a ida à loja da peça muda a hora do conserto e com ela o sorteio da chance de errar, que aqui é zero)
        var after = seeds.Select(s => Measure(s, root => Repair(root)["fail"] = new JsonObject { ["atMin"] = 0, ["atMax"] = 0 }, 3, run =>
        {
            run.World.Careers!.RemoveJob(run.Marina.Id.Value);
            run.Marina.GainSkill(Repairs, 90, 100);
            Break(run.World, run.Marina, "shower");
        })).ToArray();
        var pro = seeds.Select(s => Measure(s, root => { Nobody(root); Tomas(root); })).ToArray();
        // #420: o controle também quebra o chuveiro por construção (como o braço dos moradores): as quebras soltas de 60 dias são poucas (0–3 por mundo) e mudam de semente
        // pela trajetória (8 sementes: 7 com os tipos de comida, 11 sem, nos dois sentidos por semente); o que o controle mede é o caminho de antes sem quem saiba
        var control = seeds.Select(s => Measure(s, Nobody, setup: run => Break(run.World, run.Marina, "shower"))).ToArray();
        for (int i = 0; i < seeds.Length; i++) output.WriteLine($"seed {seeds[i]}: moradores {after[i]} | ofício {pro[i]} | controle {control[i]}");
        Assert.All(after, m => Assert.True(m.ByResident >= 1, "um morador que sabe consertou dentro de casa"));
        Assert.True(pro.Sum(m => m.ByPro) >= 1 && pro.Sum(m => m.ProEarned) > 0, "o ofício foi até a casa, consertou e levou a mão de obra");
        Assert.Equal(0, control.Sum(m => m.ByResident + m.ByPro)); // sem ninguém que saiba: o caminho de antes
        Assert.All(control, m => Assert.True(m.Old >= 1, "o chuveiro quebrado voltou pelo caminho de antes"));
    }
}
