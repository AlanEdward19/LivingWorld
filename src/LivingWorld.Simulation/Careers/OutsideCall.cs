using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Careers;

/// <summary>#491: o chamado de fora do mapa do ofício que atende chamados (<see cref="OutsideCalls"/>). Um eletricista de bairro atende uma área maior que as cinco casas do mapa: no turno, no posto
/// e sem chamado do bairro, a cada hora o sorteio semeado traz um chamado de outro bairro. O corpo sai do mapa (como no turno de fora) pelo tempo sorteado, que conta como posto; leva uma peça
/// do estoque do empregador, que a economia de fora (o tesouro da cidade) paga ao caixa, e na volta recebe a mão de obra. A moeda só muda de mão: em troca da peça que sai e das horas do serviço.</summary>
public static class OutsideCall
{
    public const string Event = "oc";

    /// <summary>A pessoa está fora do mapa num chamado de fora.</summary>
    public static bool Out(WorldState world, Npc npc) => world.Careers is { } ledger && ledger.JobOf(npc.Id.Value) is { CallBackMs: > 0 };

    /// <summary>A passada horária do turno no local (depois da conta da hora): com o corpo no posto, à toa no serviço (sem chamado do bairro nem conserto em curso), o chamado de fora pode vir.
    /// O jogador que conduz o corpo sem livre-arbítrio decide ele mesmo (não sai sozinho).</summary>
    public static void Hourly(WorldState world, TickContext ctx, Npc npc, CareerJob job, CareerDef def, CareerLevel level, CareerCatalog catalog, long nowMs)
    {
        if (def.OutsideCalls is not { } calls || calls.PerDay <= 0 || job.ArriveMs <= 0 || job.CallBackMs > 0 || !job.OnPost || nowMs >= job.WorkEndMs) return;
        if (npc.CurrentAction != ActionType.Work || npc.BodyTask is not null || npc.ControllerId is not null && !CriticalNeeds.FreeWill(world, npc)) return;
        if (world.FindWorkplace(new WorkplaceId(job.Employer)) is not { } shop || npc.CurrentLocation != shop.Location || HomeRepair.Pending(world, npc)) return; // o bairro primeiro (o chamado dele e a casa dele)
        var rng = world.Rng.OneShot($"outside-call-{npc.Id.Value}-{nowMs}");
        if (rng.NextDouble() >= calls.PerDay / Math.Max(1, level.Hours)) return;
        double hours = calls.MinHours + rng.NextDouble() * (calls.MaxHours - calls.MinHours);
        long back = nowMs + (long)(hours * WorldMillis.PerHour);
        long walk = (DailyCar.RulesOf(world)?.CallWalkMin ?? 0) * 60_000L; // #296: com o carro da casa a ida está nas horas do chamado; sem ele, vai a pé e demora o que andar a mais
        var foot = walk > 0 ? DailyCar.FootTo(world, npc, shop) : null; // o carro está na vaga de casa: vai a pé até ele e, na volta, dele até o posto
        long? drive = foot is { } f ? DailyCar.GoMs(world, npc, walk, 0, (int)Math.Ceiling(hours * 60 + 2.0 * f.Ms / 60_000), nowMs) : null;
        if (drive + foot?.Ms >= walk) drive = null; // tão longe do carro que a pé chega antes
        if (walk > 0) back += 2 * (drive is null ? walk : foot!.Value.Ms);
        if (back > job.WorkEndMs) return; // não volta antes do fim do turno: recusa
        var part = new ResourceType(calls.PartResource);
        long labor = (long)Math.Round(calls.LaborPerHour * hours, MidpointRounding.AwayFromZero);
        if (shop.Stock.GetValueOrDefault(part) < 1 || world.FindCity(shop.City) is not { } city || CareerWork.OutsideFunds(world, city) < labor + calls.PartCoins) return; // sem a peça, ou a economia de fora sem com que pagar
        shop.Withdraw(part, 1);
        if (calls.PartCoins > 0 && city.TryDebitTreasury(new Money(calls.PartCoins)).IsSuccess)
        {
            shop.CreditTreasury(new Money(calls.PartCoins));
            world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: calls.PartCoins);
        }

        world.RecordTrade(shop.Id, part, nowMs / ((long)world.Calendar.HoursPerDay * WorldMillis.PerHour), 1, calls.PartCoins);
        if (npc.UseQueue is { Count: > 0 }) npc.SetUseQueue(null);
        if (npc.IntentStatus == IntentStatus.Active) npc.InvalidateIntent();
        job.CallBackMs = back;
        job.CallLabor = labor;
        if (drive is { } go) DailyCar.Depart(world, ctx, npc, null, go, back, nowMs, foot!.Value.Cells);
        ctx.ScheduleEventAtMs(back, CareerSystem.SystemName, $"{Event}|{npc.Id.Value}|{back}");
        CareerWork.Notify(world, world.CareersLedger(), catalog, nowMs, npc, "call-out", $"{npc.GivenName} saiu para um chamado fora do bairro: volta {CareerWork.When(world, back)}.", 0, null);
        world.CareersChanged();
    }

    /// <summary>O evento da volta: a economia de fora paga a mão de obra (o que tiver) e o corpo volta ao posto (dentro do turno) ou à vida dele.</summary>
    public static void Return(WorldState world, TickContext ctx, Npc npc, long backMs)
    {
        if (world.Careers is not { } ledger || ledger.JobOf(npc.Id.Value) is not { } job || job.CallBackMs != backMs || CareerWork.CatalogOf(world) is not { } catalog) return;
        long nowMs = world.CurrentDate.TotalMilliseconds, paid = 0;
        if (job.CallLabor > 0 && world.FindWorkplace(new WorkplaceId(job.Employer)) is { } shop && world.FindCity(shop.City) is { } city
            && (paid = Math.Min(job.CallLabor, CareerWork.OutsideFunds(world, city))) > 0 && city.TryDebitTreasury(new Money(paid)).IsSuccess)
        {
            npc.CreditWallet(new Money(paid));
            world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: paid);
            job.Earned += paid;
            Shortfall.OnIncome(world, npc, nowMs); // a renda paga o fiado e o que pediu emprestado no aperto
        }
        else paid = 0;

        job.CallBackMs = 0;
        job.CallLabor = 0;
        DailyCar.End(world, ctx, npc); // #296: chegou com o carro da casa
        CareerWork.Notify(world, ledger, catalog, nowMs, npc, "call-back", $"Voltou do chamado fora do bairro: +{paid} de mão de obra.", paid, null);
        if (nowMs >= job.WorkEndMs || job.ArriveMs <= 0) // o turno acabou fora: volta à vida dele (no turno, segue no trabalho do posto, com a agenda do turno)
        {
            npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
            PlayerCommands.WakeNow(world, npc);
        }
        world.CareersChanged();
    }
}
