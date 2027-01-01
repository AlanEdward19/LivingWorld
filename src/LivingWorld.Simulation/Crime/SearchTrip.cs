using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#164: a busca a pé por quem foi levado. Cada parente capaz sai de manhã, algumas horas por dia, de casa em casa: primeiro a de quem a
/// família desconfia, depois a mais perto. As casas já vistas ficam anotadas no cativeiro; vistas todas, a volta recomeça.</summary>
internal static class SearchTrip
{
    /// <summary>Prefixo do evento em que o parente sai: <c>B|parenteId|vitimaId|adiamentos</c>.</summary>
    public const string Prefix = "B";

    public static void Plan(WorldState world, TickContext ctx, JourneyRules rules, Npc victim, Npc offender, WorldRng rng)
    {
        int hpd = world.Calendar.HoursPerDay;
        foreach (var kin in Violence.KinOf(world, victim))
            if (kin.Id != offender.Id && kin.City == victim.City && kin.Household != offender.Household && kin.AgeYears(world.CurrentDate) >= rules.SearcherMinAgeYears)
                ctx.ScheduleEvent(ctx.CurrentTick + hpd * 8 / 24 + (long)(rng.NextDouble() * (hpd * 6 / 24)), CrimeSystem.SystemName,
                    $"{Prefix}|{kin.Id.Value}|{victim.Id.Value}|0");
    }

    /// <summary>A hora de sair: dormindo, ocupado ou no limite do corpo, adia uma hora (poucas vezes no dia).</summary>
    public static void Leave(WorldState world, TickContext ctx, Npc kin, Npc victim, int delays, WorldRng rng)
    {
        if (world.CrimeRules?.JourneyOn is not { } rules || world.Crime?.CaptivityOf(victim.Id.Value) is null || !kin.IsAlive || kin.City != victim.City) return;
        long now = ctx.CurrentTick;
        int urgent = 100 - world.NeedsRules.UrgencyThreshold;
        bool spent = kin.HungerAt(now) <= urgent || kin.ThirstAt(now) <= urgent || kin.SleepAt(now) <= urgent;
        if (spent || kin.CurrentAction == ActionType.Sleep || !Errands.Free(world, kin))
        {
            if (delays < Errands.MaxDelays) ctx.ScheduleEvent(now + 1, CrimeSystem.SystemName, $"{Prefix}|{kin.Id.Value}|{victim.Id.Value}|{delays + 1}");
            return;
        }
        var errand = new Errand
        {
            Npc = kin.Id.Value,
            Kind = ErrandKind.Search,
            Captive = victim.Id.Value,
            BudgetEndMs = ctx.CurrentMs + (long)(rules.SearchHoursPerDay * WorldMillis.PerHour),
        };
        Next(world, ctx, kin, errand);
    }

    public static void Step(WorldState world, TickContext ctx, Npc kin, Errand errand, WorldRng rng)
    {
        var rules = world.CrimeRules!.JourneyOn;
        var held = world.Crime!.CaptivityOf(errand.Captive);
        if (rules is null || held is null) { Errands.Finish(world, ctx, kin, errand); return; } // já apareceu
        if (!errand.There)
        {
            Errands.Stay(world, ctx, kin, errand, ActionType.Idle, ctx.CurrentMs + (long)(rules.SearchMinutesPerHouse * WorldMillis.PerHour / 60));
            return;
        }
        if (world.FindHousehold(new HouseholdId(errand.TargetId)) is { } house && CaptiveRoom.IsIn(world, held, house) && world.FindNpc(new NpcId(held.Offender)) is { } offender)
        {
            double spot = rules.SpotChance * (Suspects(world, kin, offender.Id.Value, ctx.CurrentTick) ? world.CrimeRules.Kidnapping!.SuspectSearchFactor : 1.0);
            if (rng.NextDouble() < spot)
            {
                Errands.Finish(world, ctx, kin, errand);
                Kidnapping.Found(world, ctx, held, kin, rng);
                return;
            }
        }
        Next(world, ctx, kin, errand);
    }

    private static void Next(WorldState world, TickContext ctx, Npc kin, Errand errand)
    {
        var ledger = world.Crime!;
        if (ctx.CurrentMs >= errand.BudgetEndMs || ledger.CaptivityOf(errand.Captive) is not { } held || Pick(world, kin, held, ctx.CurrentTick) is not { } house)
        {
            if (ledger.CaptivityOf(errand.Captive) is { } still && ctx.CurrentMs < errand.BudgetEndMs) still.Searched = null; // viu todas: recomeça amanhã
            Errands.Finish(world, ctx, kin, errand);
            return;
        }
        (held.Searched ??= []).Add(house.Id.Value);
        errand.TargetId = house.Id.Value;
        if (house.Location == kin.CurrentLocation)
        {
            (errand.ToX, errand.ToY) = (house.Location.X, house.Location.Y);
            ledger.PutErrand(errand);
            Errands.Stay(world, ctx, kin, errand, ActionType.Idle,
                ctx.CurrentMs + (long)(world.CrimeRules!.Journey!.SearchMinutesPerHouse * WorldMillis.PerHour / 60));
        }
        else Errands.Walk(world, ctx, kin, errand, house.Location);
    }

    /// <summary>A próxima casa: a de quem ele desconfia, depois a mais perto de onde ele está; empate pelo menor id.</summary>
    private static Household? Pick(WorldState world, Npc kin, Captivity held, long now)
    {
        var victimHome = world.FindNpc(new NpcId(held.Victim))?.Household;
        Household? best = null;
        (bool Suspect, int Distance) bestKey = (false, int.MaxValue);
        foreach (var house in world.Households)
        {
            if (house.IsEmpty || house.City != kin.City || house.Id == kin.Household || house.Id == victimHome) continue;
            if (held.Searched?.Contains(house.Id.Value) == true) continue;
            bool suspect = false;
            foreach (var m in house.Members)
                if (Suspects(world, kin, m.Value, now)) { suspect = true; break; }
            int d = Math.Abs(house.Location.X - kin.CurrentLocation.X) + Math.Abs(house.Location.Y - kin.CurrentLocation.Y);
            bool better = best is null || (suspect != bestKey.Suspect ? suspect : d < bestKey.Distance || (d == bestKey.Distance && house.Id.Value < best.Id.Value));
            if (better) (best, bestKey) = (house, (suspect, d));
        }
        return best;
    }

    /// <summary>Desconfia: apontaram essa pessoa pelo sequestro, há mágoa entre os dois ou ela tem má fama.</summary>
    internal static bool Suspects(WorldState world, Npc kin, long who, long now)
    {
        var ledger = world.Crime!;
        if (ledger.GrudgeOf(who, kin.Id.Value) is not null || ledger.GrudgeOf(kin.Id.Value, who) is not null) return true;
        return ledger.RecordOf(who) is not null && Justice.InfamyOf(world, who, now).All >= 30;
    }
}
