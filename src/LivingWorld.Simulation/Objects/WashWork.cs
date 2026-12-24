using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1223: quem não tem teto nem moeda ajuda na banca em troca da água do banho (<see cref="WashWorkRule"/>, dado). O preço é o tempo: o corpo fica ocupado, e só no fim a água sai do estoque da
/// banca e a pessoa se lava ali mesmo. Nenhuma moeda anda. Quem larga no meio (a ordem do jogador, a sede que aperta) fica sem o banho.</summary>
public static class WashWork
{
    public const string Action = "washwork";
    internal const string EndKind = "ww";

    public static WashWorkRule? RuleOf(WorldState world) => CriticalNeeds.RulesOf(world)?.WashWork;

    /// <summary>A banca aceita o serviço: o dado permite, a pessoa tem idade para ajudar e há a água de um banho.</summary>
    internal static bool Open(WorldState world, Npc npc, Workplace market) =>
        RuleOf(world) is { } rule && npc.AgeYears(world.CurrentDate) >= rule.MinAgeYears && WashOf(world, market) is not null;

    /// <summary>O banho do catálogo que a água da banca paga (o que menos gasta) e a necessidade que ele enche.</summary>
    private static (string Need, long Water)? WashOf(WorldState world, Workplace market)
    {
        if (HomeLife.Catalog(world) is not { } needs || world.ObjectCatalog is not { } catalog) return null;
        int water = world.EconomyRules.WaterResourceId;
        (string Need, long Water)? best = null;
        foreach (var piece in catalog.Objects)
            foreach (var use in piece.Uses ?? [])
            {
                if (use.Hidden || use.UntilFull is not { } need || use.Consumes is not [var spent] || spent.Resource != water) continue;
                if (needs.Find(need)?.Effects?.Any(e => e.Target == NeedEffectTargets.Health && e.PerHour < 0) != true) continue;
                if (best is null || spent.Quantity < best.Value.Water) best = (need, spent.Quantity);
            }
        return best is { } wash && market.Stock.GetValueOrDefault(new ResourceType(water)) >= wash.Water ? best : null;
    }

    /// <summary>Já na banca, sem moeda para a água do banho: começa o serviço.</summary>
    internal static bool Begin(WorldState world, TickContext ctx, Npc npc, Workplace market)
    {
        if (npc.Wallet.Amount >= market.Prices.GetValueOrDefault(new ResourceType(world.EconomyRules.WaterResourceId))) return false; // tem com que pagar
        if (npc.ControlledAction is not (null or ActionType.Idle)) return false; // o jogador mandou outra coisa: ninguém põe o corpo dele a serviço
        if (npc.BodyTask is not null || market.Location != npc.CurrentLocation || !Open(world, npc, market) || !HomeLife.LacksWashWater(world, npc)) return false;
        long now = world.CurrentDate.TotalMilliseconds, until = now + RuleOf(world)!.Minutes * 60_000L;
        npc.SetBodyTask(new BodyTask(Action, now, until) { Units = market.Id.Value });
        ctx.ScheduleEventAtMs(until, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{now}|{EndKind}");
        return true;
    }

    /// <summary>O fim do serviço: a água de um banho sai da banca, a pessoa se lava e decide de novo.</summary>
    internal static void End(WorldState world, Npc npc, long started)
    {
        if (npc.BodyTask is not { Action: Action } task || task.StartedAtMs != started) return;
        long now = world.CurrentDate.TotalMilliseconds;
        npc.SetBodyTask(null);
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        if (world.FindWorkplace(new WorkplaceId(task.Units)) is { Closed: false } market && market.Location == npc.CurrentLocation
            && WashOf(world, market) is { } wash && market.Withdraw(water, wash.Water).IsSuccess)
        {
            HomeLife.Add(world, npc, wash.Need, 100, now);
            Wardrobe.RinseWorn(world, npc, wash.Need, now);
            world.RecordTrade(market.Id, water, world.CurrentDate.TotalHours / world.CurrentDate.Calendar.HoursPerDay, wash.Water, 0);
        }

        PlayerCommands.WakeNow(world, npc);
    }

    /// <summary>O que o cliente mostra enquanto a pessoa ajuda na banca.</summary>
    internal static BodyView? ViewOf(WorldState world, BodyTask task) =>
        task.Action == Action && RuleOf(world) is { } rule ? new BodyView("working", rule.Label, "work", null) : null;
}
