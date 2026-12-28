using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Invention;

/// <summary>Reprodução de um design conhecido como produção (AD-143): a receita é gerada do próprio design
/// (<see cref="PhysicsEvaluator.Recipe"/> para o material, <see cref="Performance.BuildMinutes"/> para o trabalho). Abrir a encomenda
/// tira o material do estoque da casa e, se o material circula na economia, da despensa e do mercado (pagando o preço do dia) antes
/// de ir à natureza: o que já está guardado não precisa ser colhido. A <c>ProductionSystem</c> avança as encomendas uma vez por dia
/// com as horas livres de quem faz, escaladas pela força e pela capacidade de trabalho como a produção das oficinas; na conclusão, a
/// peça como saiu das mãos passa pelo avaliador real: vai para a casa ou para o mercado (com o preço da hora de quem fez), ou falha
/// e devolve parte do material ao estoque.</summary>
public static class DesignWorkshop
{
    /// <summary>Abre a encomenda: material do estoque (casa, despensa, mercado), o resto colhido; devolve os minutos de trabalho.</summary>
    internal static long Open(WorldState world, Npc npc, Design design, int fidelity, long? marketId, long now)
    {
        var rules = world.InventionRules!;
        var ledger = world.Invention!;
        var perf = PhysicsEvaluator.Evaluate(design.Parts, rules, rules.ReferenceRiderKg);
        if (ledger.IsAir(design.Id)) perf = perf with { BuildMinutes = ledger.FlightOf(design, rules).BuildMinutes }; // #178
        if (RawMaterials.On(world))
        {
            // #176: o trabalho de fazer, mais o de colher só o que se colheu; sem todo o material a encomenda espera
            long work = perf.BuildMinutes - PhysicsEvaluator.GatherMinutes(design.Parts, rules).Sum(g => g.Minutes);
            var got = RawMaterials.Collect(world, npc, design.Parts);
            if (!got.Complete) world.InventionTally.MaterialShort++;
            work = Math.Max(60, work) + got.Minutes;
            ledger.PutOrder(new DesignOrder(npc.Id.Value, design.Id, work, marketId, (short)Math.Clamp(fidelity, 0, 1000), now, got.Coins, !got.Complete));
            return work;
        }
        long minutes = Math.Max(60, perf.BuildMinutes - FromStock(world, npc, design));
        long coins = 0;
        if (world.EconomyRules.Enabled) coins = FromMarket(world, npc, design, ref minutes);
        ledger.PutOrder(new DesignOrder(npc.Id.Value, design.Id, minutes, marketId, (short)Math.Clamp(fidelity, 0, 1000), now, coins));
        return minutes;
    }

    /// <summary>Minutos de coleta poupados pelo material que a casa já guarda, retirado do estoque.</summary>
    private static long FromStock(WorldState world, Npc npc, Design design)
    {
        if (npc.Household is not { } h) return 0;
        var rules = world.InventionRules!;
        var ledger = world.Invention!;
        var gather = PhysicsEvaluator.GatherMinutes(design.Parts, rules);
        long saved = 0;
        foreach (var (material, grams) in PhysicsEvaluator.Recipe(design.Parts, rules))
        {
            long have = ledger.StoredGrams(h.Value, material);
            if (have <= 0 || grams <= 0) continue;
            long take = Math.Min(have, grams);
            ledger.Store(h.Value, material, -take);
            long gatherMinutes = gather.FirstOrDefault(g => g.MaterialId == material).Minutes;
            saved += gatherMinutes * take / grams;
            world.InventionTally.StockGramsUsed += take;
        }
        world.InventionTally.GatherMinutesSaved += saved;
        return saved;
    }

    /// <summary>Material que circula na economia (<see cref="MaterialSpec.ResourceId"/>): primeiro a despensa da casa, depois o
    /// mercado mais perto (pagando o preço do dia, se a carteira dá). Devolve as moedas gastas e desconta a coleta poupada.</summary>
    private static long FromMarket(WorldState world, Npc npc, Design design, ref long minutes)
    {
        var rules = world.InventionRules!;
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return 0;
        var gather = PhysicsEvaluator.GatherMinutes(design.Parts, rules);
        var market = InventionMarket.MarketFor(world, npc);
        long coins = 0;
        foreach (var (materialId, grams) in PhysicsEvaluator.Recipe(design.Parts, rules))
        {
            if (rules.Material(materialId) is not { ResourceId: > 0 } m || grams <= 0) continue;
            var resource = new ResourceType(m.ResourceId);
            int unit = rules.UnitGramsOf(m.ResourceId);
            long units = (grams + unit - 1) / unit;
            long fromHome = Math.Min(units, LivingWorld.Simulation.Economy.Circulation.HomeWaresSystem.SpareOf(world, home, resource));
            if (fromHome > 0) home.Withdraw(resource, fromHome);
            long bought = 0;
            if (units > fromHome && market is not null && market.Prices.TryGetValue(resource, out long price) && price > 0)
            {
                bought = Math.Min(Math.Min(units - fromHome, market.Stock.GetValueOrDefault(resource)), npc.Wallet.Amount / price);
                if (npc.ControllerId is not null && bought > 0) // #1088: gastar no material é de quem conduz; sem o sim, a pessoa busca na natureza
                {
                    LivingWorld.Simulation.Players.LifeOfferActs.AskMaterial(world, npc, resource.Id, bought * price, bought);
                    bought = 0;
                }
                if (bought > 0 && npc.TryDebitWallet(new Money(bought * price)).IsSuccess)
                {
                    market.Withdraw(resource, bought);
                    market.CreditTreasury(new Money(bought * price));
                    coins += bought * price;
                }
                else bought = 0;
            }
            long got = Math.Min(grams, (fromHome + bought) * unit);
            if (got <= 0) continue;
            long gatherMinutes = gather.FirstOrDefault(g => g.MaterialId == materialId).Minutes;
            long saved = gatherMinutes * got / grams;
            minutes = Math.Max(60, minutes - saved);
            world.InventionTally.MarketGramsBought += got;
            world.InventionTally.GatherMinutesSaved += saved;
        }
        return coins;
    }

    /// <summary>#1088: o material que o jogador aceitou comprar para a encomenda aberta: o que ela ainda buscaria na natureza já vem pronto. O motivo, se já não dá.</summary>
    internal static string? BuyAgreed(WorldState world, Npc npc, int resourceId, long units, long cost)
    {
        var ledger = world.Invention!;
        if (ledger.OrderIndex(npc.Id.Value) is var at && at < 0 || ledger.FindDesign(ledger.Orders[at].DesignId) is not { } design) return "a peça já não está em obra";
        var resource = new ResourceType(resourceId);
        var order = ledger.Orders[at];
        if (InventionMarket.MarketFor(world, npc) is not { } market || market.Stock.GetValueOrDefault(resource) < units) return "o mercado já não tem o material";
        if (market.Prices.GetValueOrDefault(resource) * units > cost) return "o preço subiu";
        cost = market.Prices.GetValueOrDefault(resource) * units;
        if (!npc.TryDebitWallet(new Money(cost)).IsSuccess) return $"faltam moedas: custa {cost}";
        market.Withdraw(resource, units);
        market.CreditTreasury(new Money(cost));
        var rules = world.InventionRules!;
        long minutes = order.MinutesLeft;
        foreach (var (materialId, grams) in PhysicsEvaluator.Recipe(design.Parts, rules))
        {
            if (rules.Material(materialId)?.ResourceId != resourceId || grams <= 0) continue;
            long got = Math.Min(grams, units * rules.UnitGramsOf(resourceId));
            minutes -= PhysicsEvaluator.GatherMinutes(design.Parts, rules).FirstOrDefault(g => g.MaterialId == materialId).Minutes * got / grams;
            world.InventionTally.MarketGramsBought += got;
        }
        ledger.PutOrder(order with { MinutesLeft = Math.Max(1, minutes), Coins = order.Coins + cost });
        return null;
    }

    /// <summary>Chamado pela <c>ProductionSystem</c> uma vez por dia: cada encomenda anda as horas livres de quem faz.</summary>
    public static void Advance(WorldState world, TickContext ctx)
    {
        if (!world.InventionOn || world.Invention!.Orders.Count == 0) return;
        var ledger = world.Invention!;
        var rules = world.InventionRules!;
        foreach (var order in ledger.Orders.ToList())
        {
            if (world.FindNpc(new NpcId(order.NpcId)) is not { IsAlive: true } npc)
            {
                ledger.Orders.RemoveAt(ledger.OrderIndex(order.NpcId));
                continue;
            }
            if (order.Waiting)
            {
                WaitMaterial(world, ctx, npc, order);
                continue;
            }
            int free = npc.Employer is null ? rules.FreeHoursIdle : rules.FreeHoursEmployed;
            double pace = AttributeMechanic.StrengthMultiplier(world, npc) * BodyMechanic.WorkCapacityMultiplier(world, npc);
            long done = Math.Max(1, (long)(free * 60 * pace));
            if (order.MinutesLeft > done) { ledger.PutOrder(order with { MinutesLeft = order.MinutesLeft - done }); continue; }
            ledger.Orders.RemoveAt(ledger.OrderIndex(order.NpcId));
            ledger.Touch();
            if (ledger.FindDesign(order.DesignId) is { } design) Complete(world, ctx, npc, design, order);
        }
    }

    /// <summary>#176: um dia de quem espera material: junta o que apareceu; completo, a encomenda anda a partir de amanhã; passado o
    /// prazo, larga (o que juntou fica em casa).</summary>
    private static void WaitMaterial(WorldState world, TickContext ctx, Npc npc, DesignOrder order)
    {
        var ledger = world.Invention!;
        var design = ledger.FindDesign(order.DesignId);
        var got = design is null ? default : RawMaterials.Collect(world, npc, design.Parts);
        var next = order with { MinutesLeft = order.MinutesLeft + got.Minutes, Coins = order.Coins + got.Coins, Waiting = !got.Complete };
        long limit = (long)world.InventionRules!.Cargo!.MaterialWaitDays * world.Calendar.HoursPerDay;
        if (got.Complete || ctx.CurrentTick - order.StartTick < limit)
        {
            if (next != order) ledger.PutOrder(next);
            return;
        }
        ledger.Orders.RemoveAt(ledger.OrderIndex(order.NpcId));
        ledger.Touch();
        world.InventionTally.OrdersDropped++;
        if (design is not null) InventionSystem.Dishearten(world, npc, ledger.FunctionOf(design.Id), ctx.CurrentTick);
    }

    private static void Complete(WorldState world, TickContext ctx, Npc npc, Design design, DesignOrder order)
    {
        var rules = world.InventionRules!;
        var ledger = world.Invention!;
        long now = ctx.CurrentTick;
        double skill = InventionSystem.Skill(npc, rules);
        var rng = ctx.OneShot($"build-{npc.Id.Value}-{now}");
        int noise = (int)(rules.ManufacturingNoisePm * (100 - skill) / 100 + (1000 - order.FidelityPm) / 4);
        var built = DesignSearch.AsBuilt(design.Parts, rules.AllMaterials, noise, rng);
        byte function = ledger.FunctionOf(design.Id);
        bool carry = CarryInvention.IsCarryFamily(function); // AD-147: recipiente passa pela sonda de conter; AD-153: veículo, pela de terra
        var perf = carry ? default : PhysicsEvaluator.Evaluate(built, rules, InventionSystem.RiderKg(npc, rules));
        var held = function == CarryInvention.Function ? PhysicsEvaluator.Contain(built, rules) : default;
        var hauled = function == HaulInvention.Function ? PhysicsEvaluator.Haul(built, rules) : default;
        var aloft = function == AirInvention.Function ? AirInvention.Check(world, npc, built) : FailureMode.None; // #178: a sonda de ar
        bool works = function == AirInvention.Function ? aloft == FailureMode.None : function == HaulInvention.Function ? hauled.Works : carry ? held.Works : perf.Works;
        if (carry && !works)
        {
            world.InventionTally.BuildFailures++;
            if (order.MarketId is not null) world.InventionTally.SaleBuildFailures++;
            Salvage(world, npc, design.Parts);
            CarryInvention.BuildFailed(world, ctx, npc, function == HaulInvention.Function ? hauled.Failure : held.Failure, now);
            return;
        }
        int index = carry ? ledger.CarryMindIndex(npc.Id.Value) : ledger.MindIndex(npc.Id.Value);
        var mind = index >= 0 ? (carry ? ledger.CarryMinds[index] : ledger.Minds[index])
            : new InventionMind(npc.Id.Value, 0, 0, 0, 0, FailureMode.None, null, 0);
        if (!works)
        {
            world.InventionTally.BuildFailures++;
            if (order.MarketId is not null) world.InventionTally.SaleBuildFailures++;
            Salvage(world, npc, design.Parts);
            InventionSystem.Fail(world, ctx, npc, mind, function == AirInvention.Function ? aloft : perf.Failure, null, now, build: true);
            int i = ledger.MindIndex(npc.Id.Value); // desanima: só volta a tentar daqui a uns meses
            ledger.PutMind(ledger.Minds[i] with { BusyUntilTick = now + rules.RetryAfterFailureMonths * world.Calendar.HoursPerMonth });
            return;
        }

        world.InventionTally.Built++;
        if (order.MarketId is { } marketId && world.FindWorkplace(new WorkplaceId(marketId)) is { } market && npc.Household is { } home)
        {
            var item = InventionSystem.NewItem(world, npc, design, skill, now);
            // preço pedido = as horas que a peça levou × o preço da hora de quem fez + o material pago (o mercado o move dali)
            long hours = Math.Max(1, PhysicsEvaluator.Evaluate(design.Parts, rules, rules.ReferenceRiderKg).BuildMinutes / 60);
            long ask = Math.Max(1, (long)Math.Ceiling(hours * InventionMarket.HourlyWage(world, npc)) + order.Coins);
            ledger.Items.Add(item with { HouseholdId = home.Value, SellerId = npc.Id.Value, MarketId = market.Id.Value, Price = ask });
            ledger.Touch();
            world.InventionTally.Listed++;
            if (carry) ledger.PutCarryMind(mind with { BusyUntilTick = now });
            else ledger.PutMind(mind with { BusyUntilTick = now });
            return;
        }
        InventionSystem.AddItem(world, npc, design, skill, now);
        if (carry) ledger.PutCarryMind(mind with
        {
            FrustrationMinutes = 0,
            BusyUntilTick = now,
            NeedsClosed = mind.NeedsClosed && ledger.ContainmentOf(design, rules).ClosedMl == 0
        });
        else ledger.PutMind(mind with { FrustrationMinutes = 0, BusyUntilTick = now });
    }

    /// <summary>Construção que falhou: parte do material volta ao estoque da casa (o resto foi cavaco e quebra).</summary>
    internal static void Salvage(WorldState world, Npc npc, IReadOnlyList<DesignPart> parts)
    {
        if (npc.Household is not { } h) return;
        var rules = world.InventionRules!;
        foreach (var (material, grams) in PhysicsEvaluator.Recipe(parts, rules))
        {
            long back = grams * rules.SalvagePm / 1000;
            if (back <= 0) continue;
            world.Invention!.Store(h.Value, material, back);
            world.InventionTally.SalvagedGrams += back;
        }
    }
}
