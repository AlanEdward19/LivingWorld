using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: a economia de dentro. Quem trabalha num lugar do povo recebe do caixa dele pelo dia em que esteve lá; o conselho sustenta os lugares de todos com a parte que as lojas deixam;
/// e a vaga aberta é de quem quiser, pelo jeito de cada um. Dinheiro nenhum nasce aqui: todo ele sai de um bolso e entra noutro.</summary>
internal static class StudyTradesLife
{
    private const int OpenHour = 8, CloseHour = 19, FullShift = 6, MostUnpaid = 14, KeepDays = 30;
    private const int WishBase = 15, WishTrait = 2, WarePm = 12;

    internal static StudyTrades? Rules(WorldState world) => StudySocietyLife.Rules(world)?.Trades;

    /// <summary>Tem posto num lugar do povo: não procura emprego na cidade.</summary>
    internal static bool Holds(WorldState world, Npc npc) =>
        world.PowerStudy is not null && npc.Employer is { } id && Rules(world) is { } trades && world.FindWorkplace(id) is { } place && trades.Post(place.LocationType.Id) is not null;

    private static bool Here(WorldState world, Npc npc, Workplace place) => !world.IsHeld(npc.Id) && StudyLessons.There(world, npc, place.Location);

    /// <summary>A hora que passou conta para quem estava no posto.</summary>
    internal static void Hourly(WorldState world, StudyTrades trades, long hour)
    {
        if (hour is < OpenHour or >= CloseHour) return;
        long tick = world.CurrentDate.TotalHours;
        foreach (var place in world.Workplaces)
            if (!place.Closed && trades.Post(place.LocationType.Id) is not null)
                foreach (var id in place.Employees)
                    if (world.FindNpc(id) is { IsAlive: true } npc && Here(world, npc, place))
                    {
                        StudyPeople.Edit(world, id).Shift++;
                        if (trades.CompanyPerHour > 0 && npc.ExtraNeeds is not null && npc.CurrentAction == Domain.Behavior.ActionType.Work)
                            npc.SetSocial(Math.Min(100, npc.SocialAt(tick) + trades.CompanyPerHour), tick);
                    }
    }

    /// <summary>Uma vez por dia: recolhe, sustenta, fabrica, paga, e quem quer ocupa as vagas.</summary>
    internal static void Daily(WorldState world, TickContext ctx, PowerStudyRules rules, StudyTrades trades, List<Npc> folk)
    {
        var places = world.Workplaces.Where(w => !w.Closed && trades.Post(w.LocationType.Id) is not null).OrderBy(w => w.Id.Value).ToList();
        Levy(world, trades, places);
        StudyCrafts.Daily(world, ctx, rules.Society!, places);
        foreach (var place in places) Pay(world, ctx, trades, place);
        Seek(world, ctx, trades, places, folk);
        Spend(world, ctx, trades, places, folk);
    }

    /// <summary>O que o caixa pode gastar: no lugar que troca o dinheiro, o que lastreia o que está na rua não é dele.</summary>
    internal static long Free(WorldState world, Workplace place)
    {
        long till = place.Treasury.Amount;
        if (StudySocietyLife.Rules(world)?.Coin is not { } coin || place.LocationType.Id != coin.Place) return till;
        long owed = 0;
        foreach (var page in world.PowerStudy!.People.Values) owed += page.Purse;
        return Math.Max(0, till - (owed + coin.PerCoin - 1) / coin.PerCoin);
    }

    private static long Reserve(StudyTrades trades, Workplace place) => trades.Wage * KeepDays * Math.Max(1, place.MaxVacancies);

    private static void Levy(WorldState world, StudyTrades trades, List<Workplace> places)
    {
        if (places.Find(p => p.LocationType.Id == trades.Council) is not { } council) return;
        foreach (var place in places)
        {
            bool common = trades.Post(place.LocationType.Id)!.Public;
            long spare = Free(world, place) - Reserve(trades, place);
            if (!common && spare > 0) Move(place, council, spare * trades.LevyPm / 1000);
            else if (place != council && spare < 0) Move(council, place, Math.Min(-spare, council.Treasury.Amount / 20));
        }
    }

    private static void Move(Workplace from, Workplace to, long amount)
    {
        if (amount > 0 && from.TryDebitTreasury(new Money(amount)).IsSuccess) to.CreditTreasury(new Money(amount));
    }

    private static void Pay(WorldState world, TickContext ctx, StudyTrades trades, Workplace place)
    {
        foreach (var id in place.Employees.OrderBy(e => e.Value).ToList())
        {
            if (world.FindNpc(id) is not { IsAlive: true } npc || StudyPeople.Of(world, id) is not { Shift: > 0 }) continue;
            var page = StudyPeople.Edit(world, id);
            int hours = Math.Min(page.Shift, FullShift);
            page.Shift = 0;
            if (world.EconomyRules.WageByProfession.ContainsKey(npc.Profession.Id) || world.Careers?.JobOf(id.Value) is not null) continue; // este o mundo já paga
            long wage = Math.Min(trades.Wage * hours / FullShift, Free(world, place) * trades.SharePm / 1000);
            if (wage > 0 && place.TryDebitTreasury(new Money(wage)).IsSuccess) { npc.CreditWallet(new Money(wage)); page.Unpaid = 0; }
            else if (trades.Wage > 0 && ++page.Unpaid >= MostUnpaid && npc.ControllerId is null) Leave(world, ctx, npc, place);
        }
    }

    internal static void Leave(WorldState world, TickContext ctx, Npc npc, Workplace place)
    {
        place.Fire(npc.Id);
        npc.Fire();
        StudyPeople.Edit(world, npc.Id).Unpaid = 0;
        ctx.LogEvent(WorldEventKind.Fired, $"{npc.Id.Value}|{place.Id.Value}", StudySystem.SystemName);
    }

    // --- as vagas ---

    internal static bool CanTake(WorldState world, StudyTrades trades, Npc npc, Workplace place) =>
        npc is { Employer: null, IsAway: false } && place.Employees.Count < place.MaxVacancies && !place.Closed && npc.City == place.City && npc.AgeYears(world.CurrentDate) >= trades.FromAgeYears
        && world.Careers?.JobOf(npc.Id.Value) is null && !world.IsHeld(npc.Id);

    internal static void Take(TickContext ctx, Npc npc, Workplace place)
    {
        if (!place.Hire(npc.Id).IsSuccess) return;
        npc.Hire(place.Id);
        ctx.LogEvent(WorldEventKind.Hired, $"{npc.Id.Value}|{place.Id.Value}", StudySystem.SystemName);
    }

    /// <summary>Quem está sem emprego olha as vagas quando lhe dá na telha (mais, se o bolso aperta ou se é caprichoso) e fica com a que mais se parece com ele; nenhuma lhe agrada, nenhuma serve.</summary>
    private static void Seek(WorldState world, TickContext ctx, StudyTrades trades, List<Workplace> places, List<Npc> folk)
    {
        if (!places.Exists(p => p.Employees.Count < p.MaxVacancies)) return;
        foreach (var npc in folk)
        {
            if (npc.ControllerId is not null || npc.Employer is not null) continue;
            var open = places.Where(p => CanTake(world, trades, npc, p)).ToList();
            if (open.Count == 0) continue;
            bool pressed = npc.Wallet.Amount < trades.Wage * 5;
            var draw = ctx.OneShot($"study-post-{npc.Id.Value}-{ctx.CurrentTick}");
            if (draw.NextDouble() * 1000 >= (WishBase + npc.Personality.Conscientiousness) * (pressed ? 3 : 1)) continue;
            int Fit(Workplace p) => StudySocietyLife.Trait(npc, trades.Post(p.LocationType.Id)!.Trait);
            var best = open.OrderByDescending(Fit).ThenBy(p => p.Id.Value).First();
            if (Fit(best) >= (pressed ? 20 : 40)) Take(ctx, npc, best);
        }
    }

    // --- o que se compra por gosto ---

    private static void Spend(WorldState world, TickContext ctx, StudyTrades trades, List<Workplace> places, List<Npc> folk)
    {
        if (trades.Wares.Count == 0) return;
        var coin = StudySocietyLife.Rules(world)?.Coin;
        long day = StudySocietyLife.Day(world, ctx), now = world.CurrentDate.TotalMilliseconds;
        foreach (var npc in folk)
        {
            if (npc.ControllerId is not null || npc.AgeYears(world.CurrentDate) < 12 || world.IsHeld(npc.Id)) continue;
            var draw = ctx.OneShot($"study-ware-{npc.Id.Value}-{day}");
            var ware = trades.Wares[(int)(draw.NextDouble() * trades.Wares.Count)];
            if (draw.NextDouble() * 1000 >= WarePm + WishTrait * StudySocietyLife.Trait(npc, ware.Trait)) continue;
            if (places.Find(p => p.LocationType.Id == ware.Place && p.Employees.Count > 0) is not { } shop || Objects.PlacePantry.Purse(world, npc, now) < ware.Price * 10) continue;
            Buy(world, ctx, npc, ware, shop, coin);
        }
    }

    /// <summary>Paga e leva. O motivo, se não dá.</summary>
    internal static string? Buy(WorldState world, TickContext ctx, Npc npc, StudyWare ware, Workplace shop, StudyCoin? coin)
    {
        if (shop.Employees.Count == 0) return "não há ninguém para atender";
        if (coin is not null ? !StudyMoney.Pay(world, coin, npc, ware.Price * coin.PerCoin, shop) : !npc.TryDebitWallet(new Money(ware.Price)).IsSuccess)
            return $"custa {StudyMoney.Price(world, ware.Price)}, e falta dinheiro{(npc.ControllerId is null || coin is null ? "" : " do povo: troque o seu antes")}";
        if (coin is null) shop.CreditTreasury(new Money(ware.Price));
        PsycheMechanic.Feel(world, npc, ctx.CurrentTick, new LifeEventImpact(8, Joy: 0.12));
        return null;
    }

    /// <summary>A aula dada: o lugar da turma paga a quem ensinou.</summary>
    internal static void Lesson(WorldState world, Npc teacher, StudyClass lesson)
    {
        if (Rules(world) is not { LessonPay: > 0 } trades || StudyLessons.Building(world, lesson.Place, teacher) is not { } hall) return;
        long pay = Math.Min(trades.LessonPay * lesson.Hours, hall.Treasury.Amount * Math.Max(trades.SharePm, 1) / 1000);
        if (pay > 0 && hall.TryDebitTreasury(new Money(pay)).IsSuccess) teacher.CreditWallet(new Money(pay));
    }
}
