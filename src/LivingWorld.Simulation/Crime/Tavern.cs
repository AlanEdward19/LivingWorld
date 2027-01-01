using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#164: a bebida como bem do mundo. À noite, quem tem folga e moeda anda até o local que a serve, paga (a moeda vai para o caixa do local),
/// bebe (a unidade sai do estoque que a economia produziu), convive e sai embriagado; dali pode sair briga com quem está à mesa. Sem o bloco no
/// cenário, sem estoque ou sem local, nada acontece.</summary>
internal static class Tavern
{
    /// <summary>Prefixo do evento em que se sai para beber: <c>E|npcId|localId</c>.</summary>
    public const string Prefix = "E";

    public static void Plan(WorldState world, TickContext ctx, DrinkRules rules, long day)
    {
        var drink = new ResourceType(rules.ResourceId);
        List<Workplace>? venues = null;
        foreach (var shop in world.Workplaces)
            if (rules.VenueLocationTypeIds.Contains(shop.LocationType.Id) && shop.Stock.GetValueOrDefault(drink) >= rules.UnitsPerOuting) (venues ??= []).Add(shop);
        if (venues is null) return;
        var rng = ctx.OneShot($"tavern-day-{day}");
        int hpd = world.Calendar.HoursPerDay;
        double perDay = rules.OutingsPerWeek / 7.0;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.AgeYears(world.CurrentDate) < rules.MinAgeYears || npc.PregnantUntil is not null) continue;
            var p = npc.Personality;
            // o sociável e o de pouca disciplina saem mais (pessoa comum = 1)
            if (rng.NextDouble() >= perDay * (0.5 + p.Extroversion / 100.0) * (1.5 - p.Conscientiousness / 100.0)) continue;
            if (Nearest(npc, venues) is not { } venue || !CanPay(rules, npc, venue)) continue;
            ctx.ScheduleEvent(ctx.CurrentTick + hpd * 18 / 24 + (long)(rng.NextDouble() * (hpd * 3 / 24)), CrimeSystem.SystemName, $"{Prefix}|{npc.Id.Value}|{venue.Id.Value}");
        }
    }

    private static Workplace? Nearest(Npc npc, List<Workplace> venues)
    {
        Workplace? best = null;
        int nearest = int.MaxValue;
        foreach (var v in venues)
        {
            if (v.City != npc.City) continue;
            int d = Math.Abs(v.Location.X - npc.CurrentLocation.X) + Math.Abs(v.Location.Y - npc.CurrentLocation.Y);
            if (d < nearest || (d == nearest && v.Id.Value < best!.Id.Value)) (best, nearest) = (v, d);
        }
        return best;
    }

    private static long Cost(DrinkRules rules, Workplace venue) => rules.UnitsPerOuting * Math.Max(1, venue.Prices.GetValueOrDefault(new ResourceType(rules.ResourceId)));

    private static bool CanPay(DrinkRules rules, Npc npc, Workplace venue) => npc.Wallet.Amount >= rules.KeepCoin + Cost(rules, venue);

    /// <summary>A hora de sair: só quem está livre, de pé e sem fome, sede ou sono no limite.</summary>
    public static void Leave(WorldState world, TickContext ctx, Npc npc, long venueId)
    {
        if (world.CrimeRules?.DrinkOn is not { } rules || world.FindWorkplace(new WorkplaceId(venueId)) is not { } venue) return;
        long now = ctx.CurrentTick;
        int urgent = 100 - world.NeedsRules.UrgencyThreshold;
        if (!Errands.Free(world, npc) || npc.CurrentAction == ActionType.Sleep || venue.City != npc.City || !CanPay(rules, npc, venue)) return;
        if (npc.HungerAt(now) <= urgent || npc.ThirstAt(now) <= urgent || npc.SleepAt(now) <= urgent) return;
        if (LivingWorld.Simulation.Population.Family.ChildCare.WouldBeAlone(world, npc)) return; // #201: a pequena da casa ficaria só, e a taverna não é lugar dela
        Errands.Walk(world, ctx, npc, new Errand { Npc = npc.Id.Value, Kind = ErrandKind.Drink, TargetId = venueId }, venue.Location);
    }

    public static void Step(WorldState world, TickContext ctx, Npc npc, Errand errand, WorldRng rng)
    {
        if (world.CrimeRules?.DrinkOn is not { } rules || world.FindWorkplace(new WorkplaceId(errand.TargetId)) is not { } venue)
        {
            Errands.Finish(world, ctx, npc, errand);
            return;
        }
        if (!errand.There)
        {
            if (!Serve(world, rules, npc, venue)) { Errands.Finish(world, ctx, npc, errand); return; }
            world.Crime!.Drunk = CrimeLedger.Until(world.Crime.Drunk, npc.Id.Value, ctx.CurrentTick + rules.StayHours + rules.DrunkHours);
            Errands.Stay(world, ctx, npc, errand, ActionType.Socialize, ctx.CurrentMs + rules.StayHours * WorldMillis.PerHour);
            return;
        }
        npc.SetSocial(100, ctx.CurrentTick); // a noite entre gente
        Errands.Finish(world, ctx, npc, errand);
        if (rng.NextDouble() >= rules.BrawlPerOuting * Violence.Propensity(world, world.CrimeRules.Violence, npc, ctx.CurrentTick)) return;
        Npc? other = null; // quem está à mesa e de quem ele menos gosta
        double least = double.MaxValue;
        foreach (var e in world.Crime!.Errands ?? [])
        {
            if (e.Kind != ErrandKind.Drink || !e.There || e.TargetId != errand.TargetId || world.FindNpc(new NpcId(e.Npc)) is not { IsAlive: true } mate) continue;
            if (mate.Id == npc.Id || Violence.Domestic(npc, mate)) continue;
            double affection = world.Relationships.TryGetValue(new LivingWorld.Domain.Population.Family.RelationshipKey(npc.Id, mate.Id), out var tie) ? tie.Affection : 50;
            if (affection < least) (other, least) = (mate, affection);
        }
        if (other is not null) Violence.Fight(world, ctx, npc, other, "bebida", rng, CityWatch.OnRound(world, npc.City, npc.CurrentLocation, npc, other, rng) is null ? 1.0 : 0.5);
    }

    /// <summary>Paga e bebe: a moeda vai ao caixa do local, a bebida sai do estoque e conta como consumida.</summary>
    private static bool Serve(WorldState world, DrinkRules rules, Npc npc, Workplace venue)
    {
        var drink = new ResourceType(rules.ResourceId);
        var price = new Money(Cost(rules, venue));
        if (!CanPay(rules, npc, venue) || venue.Stock.GetValueOrDefault(drink) < rules.UnitsPerOuting) return false;
        if (!npc.TryDebitWallet(price).IsSuccess) return false;
        venue.CreditTreasury(price);
        venue.Withdraw(drink, rules.UnitsPerOuting);
        world.RecordResourceConsumed(drink, rules.UnitsPerOuting);
        return true;
    }
}
