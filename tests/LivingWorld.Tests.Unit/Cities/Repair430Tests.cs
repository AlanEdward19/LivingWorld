using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Cities.Repair427Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#430 (AD-351): o morador que sabe consertar não compra a peça de casa: vai a pé à loja que tem a peça de reposição (<c>Repair.shop</c>, o caminho das compras), compra no balcão (a peça sai do
/// estoque, as moedas vão ao caixa) e só de volta em casa conserta. A loja fechada na chegada ou sem a peça: o conserto espera (não vira o prazo do dado). A mesma regra para o corpo livre do jogador e,
/// pela ordem, para o jogador.</summary>
public class Repair430Tests
{
    private const long Hour = WorldMillis.PerHour;
    private static readonly SkillType Repairs = new(7);
    private static readonly ResourceType Part = new(61);

    private static Workplace Store(WorldState world) => world.Workplaces.Single(w => w.Stock.ContainsKey(Part));

    private sealed record Trip(long LeftMs, long BoughtMs, long BackMs, long RepairMs, bool RepairedAway);

    /// <summary>Anda o relógio de minuto em minuto até a peça sair da lista (ou o limite) e marca quando quem conserta saiu para a loja, quando a peça foi comprada, quando voltou e quando começou o
    /// conserto dentro da casa; e se alguma vez consertou estando fora.</summary>
    private static Trip Follow(Run run, BrokenStorage b, long limitMs)
    {
        var world = run.World;
        var marina = run.Marina;
        var home = HomeOf(world, marina);
        long left = -1, bought = -1, back = -1, repair = -1, end = world.CurrentDate.TotalMilliseconds + limitMs;
        bool away = false;
        while (world.CurrentDate.TotalMilliseconds < end && HouseOf(world, marina).Broken?.Contains(b) == true)
        {
            long now = world.CurrentDate.TotalMilliseconds;
            bool out_ = HomeRepair.IsAway(world, marina);
            if (out_ && left < 0) left = now;
            if (!out_ && left >= 0 && back < 0) back = now;
            if (b.PartCoins > 0 && bought < 0) bought = now;
            if (marina.BodyTask is { Use: "repair", Doing: true })
            {
                if (out_ || PlayerGround.InsideBuilding(world, marina) != home.Id.Value) away = true;
                else if (repair < 0) repair = now;
            }

            run.Clock.Tick(world, 60_000);
        }

        return new Trip(left, bought, back, repair, away);
    }

    [Fact]
    public void The_resident_walks_to_the_shop_that_has_the_part_buys_it_at_the_counter_and_repairs_only_back_home()
    {
        var run = Home(fail: 0);
        Fed(run);
        var world = run.World;
        var marina = run.Marina;
        marina.GainSkill(Repairs, 90, 100);
        var b = Break(world, marina, "shower");
        var store = Store(world);
        long stock = store.Stock[Part], till = store.Treasury.Amount, wallets = Wallets(run), part = HomeRepair.RulesOf(world)!.Item("shower")!.Part;
        HomeRepair.Hourly(world, Ctx(world), world.CurrentDate.TotalMilliseconds);
        Assert.True(HomeRepair.IsAway(world, marina), "saiu para a loja da peça"); // antes: comprava de casa e já se ajoelhava diante do chuveiro
        Assert.Equal("parts", CareerWork.ErrandOf(world, marina)!.Value.Kind);
        Assert.NotEqual(HomeOf(world, marina).Id.Value, PlayerGround.InsideBuilding(world, marina));
        Assert.Equal(0, b.PartCoins);
        Assert.Equal(wallets, Wallets(run)); // nada pago de casa
        var trip = Follow(run, b, 6 * Hour);
        Assert.DoesNotContain(b, HouseOf(world, marina).Broken ?? []);
        Assert.False(trip.RepairedAway);
        Assert.True(trip.LeftMs >= 0 && trip.LeftMs < trip.BoughtMs && trip.BoughtMs < trip.BackMs && trip.BackMs <= trip.RepairMs, $"saiu {trip.LeftMs}, comprou {trip.BoughtMs}, voltou {trip.BackMs}, consertou {trip.RepairMs}");
        Assert.Equal(stock - 1, store.Stock[Part]); // a peça saiu do estoque da loja
        Assert.Equal(till + part, store.Treasury.Amount); // e as moedas foram ao caixa dela
        Assert.Equal(wallets - part, Wallets(run));
    }

    [Fact]
    public void A_shop_closed_on_arrival_makes_the_repair_wait_until_it_opens_for_the_resident_and_the_player()
    {
        var run = Home(fail: 0, startHour: 8); // a loja de móveis abre às 9h; o conserto do dado começa às 8h
        Fed(run);
        var world = run.World;
        run.Marina.GainSkill(Repairs, 90, 100);
        var b = Break(world, run.Marina, "shower");
        long wallets = Wallets(run);
        HomeRepair.Hourly(world, Ctx(world), world.CurrentDate.TotalMilliseconds);
        Assert.Equal(run.Marina.Id.Value, b.By); // ela pega o conserto...
        Assert.False(HomeRepair.IsAway(world, run.Marina)); // ... mas não sai para uma loja que estará fechada na chegada
        Assert.Null(run.Marina.BodyTask is { Use: "repair" } ? run.Marina.BodyTask : null); // nem conserta sem a peça
        Assert.Equal(0, b.PartCoins);
        Assert.Equal(wallets, Wallets(run));
        long opens = world.CurrentDate.TotalMilliseconds - world.CurrentDate.TotalMilliseconds % (24 * Hour) + 9 * Hour;
        var trip = Follow(run, b, 6 * Hour);
        Assert.DoesNotContain(b, HouseOf(world, run.Marina).Broken ?? []);
        Assert.True(trip.BoughtMs >= opens && trip.BackMs <= trip.RepairMs, $"comprou {trip.BoughtMs} (abre {opens}), voltou {trip.BackMs}, consertou {trip.RepairMs}"); // foi quando a loja abriu

        var player = Home(fail: 0, body: true, startHour: 8);
        CriticalNeeds.SetFreeWill(player.World, player.Marina, false);
        player.Marina.GainSkill(Repairs, 60, 100);
        Break(player.World, player.Marina, "sink");
        var offer = PlayerInteractions.Offers(player.World, player.Marina).Single(o => o.Kind == PlayerInteractions.RepairKind);
        var refused = PlayerInteractions.Interact(player.World, Ctx(player.World), player.Marina, PlayerInteractions.RepairKind, offer.Id, offer.Verbs[0], null, 6);
        Assert.False(refused.IsSuccess);
        Assert.Contains("fechada na chegada", refused.Error);
        Assert.False(HomeRepair.IsAway(player.World, player.Marina));
    }

    [Fact]
    public void Without_the_part_in_stock_the_repair_waits_with_the_resident_and_goes_when_the_supplier_restocks()
    {
        var run = Home(fail: 0, edit: Carpentry498Tests.CareerEdit("reparos", c => c.Remove("outsideCalls"))); // #491: sem o chamado de fora, que levaria a única peça reposta antes dela
        Fed(run);
        var world = run.World;
        run.Marina.GainSkill(Repairs, 90, 100);
        var b = Break(world, run.Marina, "shower");
        var store = Store(world);
        Assert.True(store.Withdraw(Part, store.Stock[Part]).IsSuccess); // a loja vendeu a última peça
        long wallets = Wallets(run);
        for (int i = 0; i < 3 * 60; i++) run.Clock.Tick(world, 60_000); // três horas cheias: o conserto de hora em hora confere de novo
        Assert.Contains(b, HouseOf(world, run.Marina).Broken ?? []);
        Assert.Equal(run.Marina.Id.Value, b.By); // continua com ela: não vira o prazo do dado nem o ofício
        Assert.False(HomeRepair.IsAway(world, run.Marina));
        Assert.Equal(0, b.PartCoins);
        Assert.Equal(wallets, Wallets(run));
        store.Deposit(Part, 1, world.EconomyRules); // o fornecedor repôs
        Fed(run);
        var trip = Follow(run, b, 6 * Hour);
        Assert.DoesNotContain(b, HouseOf(world, run.Marina).Broken ?? []);
        Assert.True(trip.LeftMs >= 0 && trip.BoughtMs < trip.BackMs && trip.BackMs <= trip.RepairMs);
        Assert.Equal(0, store.Stock[Part]);
    }

    [Fact]
    public void The_free_player_body_fetches_the_part_by_the_same_path_and_the_ordered_body_too()
    {
        var run = Home(fail: 0, body: true);
        Fed(run);
        var world = run.World;
        CriticalNeeds.SetFreeWill(world, run.Marina, true);
        Assert.True(CriticalNeeds.FreeBody(world, run.Marina));
        run.Marina.GainSkill(Repairs, 90, 100);
        var b = Break(world, run.Marina, "shower");
        HomeRepair.Hourly(world, Ctx(world), world.CurrentDate.TotalMilliseconds);
        Assert.True(HomeRepair.IsAway(world, run.Marina), "o corpo livre sai para a loja como o NPC");
        var trip = Follow(run, b, 6 * Hour);
        Assert.DoesNotContain(b, HouseOf(world, run.Marina).Broken ?? []);
        Assert.False(trip.RepairedAway);
        Assert.True(trip.BoughtMs < trip.BackMs && trip.BackMs <= trip.RepairMs, $"comprou {trip.BoughtMs}, voltou {trip.BackMs}, consertou {trip.RepairMs}");

        var ordered = Home(fail: 0, body: true);
        CriticalNeeds.SetFreeWill(ordered.World, ordered.Marina, false);
        ordered.Marina.GainSkill(Repairs, 60, 100);
        var sink = Break(ordered.World, ordered.Marina, "sink");
        var offer = PlayerInteractions.Offers(ordered.World, ordered.Marina).Single(o => o.Kind == PlayerInteractions.RepairKind);
        Assert.Contains("Buscar a peça", offer.Uses![0].Name);
        var went = PlayerInteractions.Interact(ordered.World, Ctx(ordered.World), ordered.Marina, PlayerInteractions.RepairKind, offer.Id, offer.Verbs[0], null, 6);
        Assert.True(went.IsSuccess, went.Error);
        Assert.True(HomeRepair.IsAway(ordered.World, ordered.Marina)); // a ordem leva à loja, não à peça
        var done = Follow(ordered, sink, 6 * Hour);
        Assert.DoesNotContain(sink, HouseOf(ordered.World, ordered.Marina).Broken ?? []);
        Assert.True(done.BoughtMs < done.BackMs && done.BackMs <= done.RepairMs);
    }

    [Fact]
    public void Without_any_shop_that_carries_the_part_the_resident_cannot_fix_and_the_old_path_does()
    {
        var run = Home(fail: 0, edit: root =>
        {
            SandboxFixtures.WithoutTradesman(root); // #431: sem o ofício (que traz a peça dele), o caminho de antes
            foreach (var w in root["Workplaces"]!.AsArray()) w!["Stock"]!.AsObject().Remove("61");
        });
        var world = run.World;
        run.Marina.GainSkill(Repairs, 90, 100);
        var b = Break(world, run.Marina, "shower");
        HomeRepair.Hourly(world, Ctx(world), world.CurrentDate.TotalMilliseconds);
        Assert.Null(b.By); // ninguém pega um conserto sem onde comprar a peça (a peça não fica presa a quem sabe)
        Until(run, b, HomeOf(world, run.Marina), 2 * 24 * Hour);
        Assert.DoesNotContain(b, HouseOf(world, run.Marina).Broken ?? []); // o caminho de antes (o prazo do dado, pago à loja)
    }

    [Fact]
    public void The_loader_refuses_a_wrong_shop_block()
    {
        foreach (var bad in new JsonNode[] { new JsonObject { ["resource"] = 0, ["walkMin"] = 10, ["stayMin"] = 15 }, new JsonObject { ["resource"] = 61, ["walkMin"] = 0, ["stayMin"] = 15 }, JsonValue.Create(61)! })
        {
            var root = SandboxFixtures.Parse();
            Repair(root)["shop"] = bad;
            var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());
            Assert.False(loaded.IsSuccess);
            Assert.Contains("Repair.shop", loaded.Error);
        }
    }
}
