using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#1247: o preso e o acusado que saem dali. Quem tem um poder que o tira da cela pensa nisso uma vez por dia (coragem, a pena que espera, quem deixa em casa, a guarda e o
/// preço no corpo); quem saiu do jogo tem a cela, o caso e a pena à espera; e quem partiu para outro mundo solto sob fiança perde a fiança e vira fora da lei.</summary>
internal static class JailBreak
{
    /// <summary>O dia de um preso que ninguém conduz: verdadeiro se ele fugiu. Quem não tem poder que o tire dali não custa nem sorteia nada.</summary>
    internal static bool Tried(WorldState world, TickContext ctx, CourtLedger court, Custody held, Npc npc)
    {
        if (held.Kind is not (CustodyKind.Awaiting or CustodyKind.Sentence) || npc.ControllerId is not null || !world.Extraordinary.Enabled || Objects.Fainting.Down(npc) || Impacts.Down(world, npc)
            || WayOut(world, npc) is not { } way) return false;
        var rules = world.CrimeRules!.CourtOn!.Breakout ?? JailBreakRules.Default;
        var rng = ctx.OneShot($"jailbreak-{npc.Id.Value}-{ctx.CurrentTick}");
        if (rng.NextDouble() >= Temptation(world, rules, held, npc, way)) return false;
        // o poder cobra o que sempre cobra, dê certo ou não; o voo e a escalada, o que gastam por segundo até sumir de vista
        double flight = FlightEnergy(way);
        if (flight > 0 && PowerEnergy.NowMilli(world, world.CarrierOf(npc.Id)!) < flight * 1000) return false;
        if (ExtraordinaryInvocationEngine.CostRefusal(world, ctx, npc, way.Id, way.Costs) is not null || !ExtraordinaryInvocationEngine.PayCosts(world, ctx, npc, way.Id, way.Costs).IsSuccess) return false;
        if (!npc.IsAlive) return true;
        if (flight > 0) PowerEnergy.Add(world, ctx, npc, -flight);
        double guard = CityWatch.Density(world, npc.City);
        if (rng.NextDouble() < Math.Min(rules.GuardCeiling, rules.CaughtPerGuard * guard))
        {
            ctx.LogEvent(WorldEventKind.ExtraordinaryEffectApplied, $"{npc.Id.Value}|custody.breakout|{way.Id}|apanhado", Theft.SourceName);
            if (held.UntilTick is { } until) held.UntilTick = until + (long)rules.CaughtDays * world.Calendar.HoursPerDay;
            else held.Attempts++; // a corte cobra no julgamento
            return false;
        }
        ctx.LogEvent(WorldEventKind.ExtraordinaryEffectApplied, $"{npc.Id.Value}|custody.breakout|{way.Id}|fugiu", Theft.SourceName);
        CourtCustody.Release(world, ctx, held, "fuga");
        var crime = world.Crime!.Cases.Find(c => c.Id == held.CaseId);
        if (crime is not null) crime.Closed = true;
        CourtCustody.SettleBond(world, npc.Id.Value, held.CaseId, forfeited: true);
        Justice.Banish(world, ctx, npc, crime ?? new CrimeCase { Id = held.CaseId, Kind = CrimeKind.Escape, Accused = npc.Id.Value, City = held.City, Victim = held.Victim ?? -1, ReportedBy = held.Accuser ?? -1 }, "fuga");
        return true;
    }

    /// <summary>Condenado depois de tentar fugir antes do julgamento: os dias a mais, na pena que recebeu ou, se ela não era de cadeia, nela só por isso.</summary>
    internal static void Owed(WorldState world, TickContext ctx, Npc npc, CrimeCase crime, Custody? before)
    {
        if (before is not { Attempts: > 0 and var times } || world.FindActiveCity(npc.City) is not { } city) return;
        long more = (long)times * (world.CrimeRules!.CourtOn!.Breakout ?? JailBreakRules.Default).CaughtDays * world.Calendar.HoursPerDay;
        if (world.Crime!.Court!.CustodyOf(npc.Id.Value) is { UntilTick: { } until } held) held.UntilTick = until + more;
        else if (world.CrimeRules!.CourtOn!.Penalties?.Has((int)SentenceDegree.Jail) != false) // #1023: a época sem cadeia não prende por isso
        {
            CourtCustody.Put(world, npc, CustodyKind.Sentence, crime.Id, city.Location, ctx.CurrentTick + more, ctx.CurrentTick, before);
            ctx.LogEvent(WorldEventKind.ExtraordinaryEffectApplied, $"{npc.Id.Value}|custody.breakout||preso", Theft.SourceName);
            CourtSession.LeavesBehind(world, ctx, npc);
        }
    }

    /// <summary>A vontade de tentar hoje (0 a 1): cresce com o quadrado da coragem e com o que ainda tem de pena, cai com quem deixa em casa e com o risco do poder para o corpo.</summary>
    internal static double Temptation(WorldState world, JailBreakRules rules, Custody held, Npc npc, PowerDescriptor way)
    {
        var (pays, danger, _) = PowerToll.Gauge(world, npc, way);
        if (!pays) return 0;
        double nerve = (100 - npc.Personality.RiskAversion) / 100.0;
        double days = held.UntilTick is { } until ? (until - world.CurrentDate.TotalHours) / (double)world.Calendar.HoursPerDay
            : world.Crime!.Cases.Find(c => c.Id == held.CaseId)?.Kind is CrimeKind.Homicide or CrimeKind.Kidnapping or CrimeKind.SexualAssault or CrimeKind.Infanticide ? rules.LongDays
            : world.CrimeRules!.CourtOn!.Penalties?.DaysFor(world.CrimeRules.CourtOn.JailFrom) ?? world.CrimeRules.CourtOn.JailDaysMin; // #1023: a cadeia mais leve da época
        double stake = Math.Clamp(days / Math.Max(1, rules.LongDays), 0, 1);
        bool leaves = npc.Household is { } id && world.FindHousehold(id) is { } home && home.Members.Any(m => m != npc.Id && world.FindNpc(m) is { IsAlive: true });
        return rules.ChancePerDay * nerve * nerve * stake * (leaves ? 1 - rules.FamilyHolds * npc.Personality.Loyalty / 100.0 : 1) * (1 - Math.Clamp(danger, 0, 1));
    }

    /// <summary>O primeiro poder dele, ativo e não calado, que atravessa a parede, voa ou salta por cima dela.</summary>
    private static PowerDescriptor? WayOut(WorldState world, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return null;
        foreach (var power in PowerEffects.Powers(world, carrier))
        {
            if (PowerWeakness.Silences(world, carrier, power.Id)) continue;
            foreach (string effect in power.Effects)
                if (PowerMobility.LeavesWalls(effect)) return power;
        }
        return null;
    }

    private const double FlightSeconds = 10; // escolhido: o voo ou a escalada que o tira dali e da vista da guarda

    private static double FlightEnergy(PowerDescriptor way)
    {
        double spends = 0;
        foreach (string effect in way.Effects)
        {
            if (AscendMechanic.Ascend.TryParse(effect, out var ascend)) spends = Math.Max(spends, ascend.EnergyPerSecond * FlightSeconds);
            if (ClimbMechanic.Climb.TryParse(effect, out var climb)) spends = Math.Max(spends, climb.EnergyPerSecond * FlightSeconds);
        }
        return spends;
    }

    // --- quem não está aqui ---

    /// <summary>Saiu do jogo (e não para outro mundo) e ninguém o deu por morto: a corte espera por ele.</summary>
    internal static bool Waits(WorldState world, Npc? npc) => npc is { IsAway: true, DeathDate: null } && world.Multiverse?.IsAbsent(npc.Id) != true
        && (npc.PresumedDeadAtTick is not { } declared || declared < npc.DisappearedAtTick);

    /// <summary>De volta ao jogo: o tempo de cela que faltava é o que ainda falta.</summary>
    internal static void Resumed(WorldState world, Npc npc, long awayMs)
    {
        if (world.Crime?.Court?.CustodyOf(npc.Id.Value) is not { } held) return;
        long hours = WorldMillis.ToHourFloor(world.CurrentDate.TotalMilliseconds) - WorldMillis.ToHourFloor(world.CurrentDate.TotalMilliseconds - awayMs);
        held.StartTick += hours;
        if (held.UntilTick is { } until) held.UntilTick = until + hours;
        if (held.LastVisitTick is { } seen) held.LastVisitTick = seen + hours; // #1022: o tempo fora não conta como tempo sem visita
        if (npc.CurrentLocation != new CellCoord(held.X, held.Y)) CourtCustody.StayPut(world, npc, new CellCoord(held.X, held.Y), world.CurrentDate.TotalHours);
    }

    /// <summary>No dia da corte o acusado, solto sob fiança, está noutro tempo ou noutro mundo: a fiança se perde e, se voltar, volta fora da lei.</summary>
    internal static bool Skipped(WorldState world, CrimeCase crime, long now)
    {
        if (world.Crime!.Court is not { } court || world.FindNpc(new NpcId(crime.Accused)) is not { IsAway: true, DeathDate: null } npc || world.Multiverse?.IsAbsent(npc.Id) != true
            || !court.Bonds.Exists(b => b.Npc == crime.Accused && b.CaseId == crime.Id)) return false;
        crime.Closed = true;
        CourtCustody.SettleBond(world, crime.Accused, crime.Id, forfeited: true);
        if (court.OutlawOf(crime.Accused) is { } again) again.SinceTick = now;
        else court.Outlaws.Add(new Outlaw { Npc = crime.Accused, CaseId = crime.Id, Kind = crime.Kind, City = crime.City, SinceTick = now }.Against(crime, null, PrisonVisits.Rules(world) is not null));
        return true;
    }
}
