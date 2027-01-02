using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#1020: a hora da cidade no dia de alguém. O guarda, no turno dele, anda de lugar em lugar em vez de ir ao outro ofício; no dia da corte, quem
/// julga, o acusado solto e quem denunciou vão ao lugar dela. A fome, a sede e o sono urgentes vêm antes. Sem estado próprio: tudo sai da hora, do lugar em
/// que a pessoa está e do livro da corte, então o mundo salvo no meio do turno segue igual.</summary>
internal static class CivicDuty
{
    private const char CallGuards = 'G', CallCourt = 'J', HoldCourt = 'H', CallLater = 'L';

    internal static PatrolRules? Rules(WorldState world) => world.CrimeRules?.CourtOn?.Patrol;

    // --- o turno ---

    /// <summary>Pode cumprir o dever: vivo, solto, sem jogador, no mapa e sem outra estrada a acabar (a mudança da casa, a encomenda que leva).</summary>
    private static bool Free(WorldState world, Npc npc) =>
        npc is { IsAlive: true, ControllerId: null } && !world.IsHeld(npc.Id) && !LivingWorld.Simulation.Careers.CareerWork.IsAway(world, npc)
        && !(npc.Household is { } h && world.FindHousehold(h)?.PendingRelocationCity is not null) && !LivingWorld.Simulation.Economy.Supply.Freight.OnTheWay(world, npc);

    /// <summary>Está de guarda agora: serve à cidade, é a hora do turno dele e nada o prende nem o leva a outro lugar.</summary>
    internal static bool OnShift(WorldState world, PatrolRules rules, Npc npc, long now)
    {
        if (world.Crime?.Court?.CityOf(npc.City.Value) is not { Guards.Count: > 0 } court) return false;
        int place = court.Guards.IndexOf(npc.Id.Value);
        return place >= 0 && InShift(world, rules, place, now) && Free(world, npc) && !LivingWorld.Simulation.Players.Aftershock.KeepsFromWork(world, npc); // #1460: apanhou hoje e não volta ao posto
    }

    private static bool InShift(WorldState world, PatrolRules rules, int place, long now)
    {
        int hpd = world.Calendar.HoursPerDay;
        int since = (int)((now - StartOf(rules, place, hpd)) % hpd);
        return (since < 0 ? since + hpd : since) < rules.ShiftHours;
    }

    private static int StartOf(PatrolRules rules, int place, int hpd) =>
        (((rules.ShiftFrom - place % 2 * rules.ShiftHours) % hpd) + hpd) % hpd;

    /// <summary>A última conta de <see cref="NextStop"/>: a decisão, a partida e a chegada do mesmo guarda no mesmo instante perguntam a mesma coisa. Só custo.</summary>
    [ThreadStatic] private static (object? WorldKey, long Npc, long AtMs, CellCoord From, CellCoord? To) _asked;

    /// <summary>O próximo lugar da ronda: as casas e as bancas da cidade em faixas, como quem varre o mapa; a partir de onde está, um dos primeiros que ficam
    /// longe o bastante para valer a ida (qual deles muda com o dia, e a ronda com ele). O segundo guarda anda ao contrário do primeiro. Nulo = não há dois lugares.</summary>
    internal static CellCoord? NextStop(WorldState world, PatrolRules rules, Npc npc)
    {
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (ReferenceEquals(_asked.WorldKey, world.CacheKey) && _asked.Npc == npc.Id.Value && _asked.AtMs == nowMs && _asked.From == npc.CurrentLocation) return _asked.To;
        var to = Choose(world, rules, npc);
        _asked = (world.CacheKey, npc.Id.Value, nowMs, npc.CurrentLocation, to);
        return to;
    }

    private const int Routes = 3;

    private static CellCoord? Choose(WorldState world, PatrolRules rules, Npc npc) => world.WatchRoundOf(npc.City, rules.StrideCells).Next(npc.CurrentLocation,
        back: world.Crime!.Court!.CityOf(npc.City.Value)!.Guards.IndexOf(npc.Id.Value) % 2 == 1, skip: (int)(world.CurrentDate.TotalHours / world.Calendar.HoursPerDay % Routes), day: world.CurrentDate.TotalHours / world.Calendar.HoursPerDay);

    /// <summary>O guarda de turno à vista de <paramref name="where"/> (fora o autor e a vítima), o mais perto; empate, o primeiro do posto.</summary>
    internal static Npc? GuardInSight(WorldState world, PatrolRules rules, CityId city, CellCoord where, long offender, long victim)
    {
        if (world.Crime?.Court?.CityOf(city.Value) is not { Guards.Count: > 0 } court) return null;
        long now = world.CurrentDate.TotalHours;
        Npc? nearest = null;
        int best = int.MaxValue;
        foreach (long id in court.Guards)
        {
            if (id == offender || id == victim || world.FindNpc(new NpcId(id)) is not { IsAlive: true } guard || !OnShift(world, rules, guard, now)) continue;
            var at = PlayerGround.PoseOf(world, guard);
            int away = Math.Max(Math.Abs(at.X - where.X), Math.Abs(at.Y - where.Y));
            if (away <= rules.SightCells && away < best && guard.CurrentAction != ActionType.Sleep) (nearest, best) = (guard, away);
        }
        return nearest;
    }

    // --- a corte ---

    private static bool Triable(CrimeCase crime) => !crime.Closed && crime.ReportedBy >= 0;

    private static bool CourtDay(WorldState world, long now) => world.CrimeRules!.Justice is { Enabled: true } justice && justice.Authority != JusticeAuthority.None
        && now / world.Calendar.HoursPerDay % Math.Max(1, justice.CourtEveryDays) == 0;

    /// <summary>Chamado à corte agora: de duas horas antes dela até a hora em que ela julga.</summary>
    private static bool Called(WorldState world, PatrolRules rules, Npc npc, long now)
    {
        int hour = (int)(now % world.Calendar.HoursPerDay);
        if (hour < rules.CourtHour - 2 || hour > rules.CourtHour || !CourtDay(world, now) || world.Crime is not { Cases.Count: > 0 } ledger) return false;
        bool judge = ledger.Court?.CityOf(npc.City.Value)?.Judge == npc.Id.Value;
        foreach (var crime in ledger.Cases)
            if (Triable(crime) && crime.City == npc.City.Value && (judge || crime.Accused == npc.Id.Value || crime.ReportedBy == npc.Id.Value))
                return Free(world, npc);
        return false;
    }

    // --- o que a decisão pergunta ---

    /// <summary>O que o dever manda fazer agora, ou nulo (o dia é da pessoa). <paramref name="finished"/>: a ação de antes acabou neste despertar.</summary>
    internal static ActionType? Now(WorldState world, Npc npc, long now, bool finished)
    {
        if (Rules(world) is not { } rules || npc.ControlledAction is not null) return null;
        if (Called(world, rules, npc, now))
            return world.FindActiveCity(npc.City) is { } city ? npc.CurrentLocation == city.Location ? ActionType.Idle : ActionType.Travel : null;
        if (!OnShift(world, rules, npc, now)) return null;
        bool resting = npc.CurrentAction == ActionType.Idle && !finished, arrived = npc.CurrentAction == ActionType.Travel && finished;
        return world.FineTime && (resting || arrived) || NextStop(world, rules, npc) is null ? ActionType.Idle : ActionType.Travel;
    }

    /// <summary>#1534: está no largo à espera da corte que a chamou? O hábito da casa (o café da manhã) não a tira de lá: a corte a chamaria de volta assim que chegasse, e ela passava a manhã indo e vindo sem comer.</summary>
    internal static bool InCourt(WorldState world, Npc npc, long now) =>
        Rules(world) is { } rules && Called(world, rules, npc, now) && world.FindActiveCity(npc.City) is { } city && npc.CurrentLocation == city.Location;

    /// <summary>Para onde o dever o leva; nulo para quem viaja por outro motivo.</summary>
    internal static CellCoord? Destination(WorldState world, Npc npc)
    {
        if (Rules(world) is not { } rules || npc.TravelPurpose is not null || npc.ControlledAction is not null) return null;
        long now = world.CurrentDate.TotalHours;
        return Called(world, rules, npc, now) ? world.FindActiveCity(npc.City)?.Location : OnShift(world, rules, npc, now) ? NextStop(world, rules, npc) : null;
    }

    /// <summary>Quanto o guarda para em cada lugar da ronda, no passo fino; nulo para os outros.</summary>
    internal static long? PauseMs(WorldState world, Npc npc) =>
        Rules(world) is { } rules && OnShift(world, rules, npc, world.CurrentDate.TotalHours) ? rules.PauseMinutes * 60 * WorldMillis.PerSecond : null;

    // --- os chamados do dia ---

    /// <summary>Marca os chamados de hoje: o começo de cada turno e, no dia da corte, a convocação e a hora de julgar.</summary>
    internal static void Daily(WorldState world, TickContext ctx, bool courtDay)
    {
        if (Rules(world) is not { } rules) return;
        int hpd = world.Calendar.HoursPerDay;
        long midnight = ctx.CurrentTick - ctx.CurrentTick % hpd;
        void At(int hour, char what) { if (midnight + hour > ctx.CurrentTick) ctx.ScheduleEvent(midnight + hour, CrimeSystem.SystemName, $"{what}|-1|{hour}"); }
        if (world.Crime?.Court?.Cities.Exists(c => c.Guards.Count > 0) == true)
            foreach (int start in new SortedSet<int> { StartOf(rules, 0, hpd), StartOf(rules, 1, hpd) }) At((start + hpd - 1) % hpd, CallGuards);
        if (!courtDay || !world.Crime!.Cases.Exists(Triable)) return;
        At(rules.CourtHour - 3, CallCourt);
        At(rules.CourtHour, HoldCourt);
    }

    /// <summary>Um chamado venceu: acorda quem começa o turno ou quem vai à corte, ou a corte julga. Falso = o evento não é daqui.</summary>
    internal static bool Handle(WorldState world, TickContext ctx, string what, string id)
    {
        if (what.Length != 1 || what[0] is not (CallGuards or CallCourt or HoldCourt or CallLater)) return false;
        if (Rules(world) is not { } rules) return true;
        long next = ctx.CurrentTick + 1;
        // #1428: no passo fino, quem acorda antes disso (chega de uma ida em segundos) fica com o despertar dele e é chamado na hora: trocá-lo deixava a pessoa parada no fim do caminho por uma hora
        void Wake(long npc)
        {
            if (world.FindNpc(new NpcId(npc)) is not { IsAlive: true }) return;
            if (world.PendingWakeMsOf(npc) < WorldMillis.FromHours(next)) ctx.ScheduleEvent(next, CrimeSystem.SystemName, $"{CallLater}|{npc}|{next}");
            else LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ScheduleWake(world, ctx, npc, next);
        }
        switch (what[0])
        {
            case CallGuards:
                foreach (var court in world.Crime!.Court?.Cities ?? [])
                    for (int i = 0; i < court.Guards.Count; i++)
                        if (InShift(world, rules, i, next) && !InShift(world, rules, i, next - 1)) Wake(court.Guards[i]);
                return true;
            case CallCourt:
                foreach (var crime in world.Crime!.Cases.Where(Triable).ToList())
                {
                    CourtSession.JudgeOf(world, ctx, new CityId(crime.City));
                    foreach (long who in new[] { world.Crime.Court!.CityOf(crime.City)!.Judge, crime.Accused, crime.ReportedBy }) if (who >= 0) Wake(who);
                }
                return true;
            case CallLater:
                long soon = world.CurrentDate.TotalMilliseconds + 1, called = long.Parse(id, System.Globalization.CultureInfo.InvariantCulture);
                if (world.FindNpc(new NpcId(called)) is { IsAlive: true } && !(world.PendingWakeMsOf(called) <= soon)) world.ReplaceNpcWakeAtMs(called, soon);
                return true;
            default:
                Sit(world, ctx, rules);
                return true;
        }
    }

    /// <summary>A hora da corte: julga os casos denunciados de cada cidade. Quem julga não veio: os casos ficam para a corte seguinte, uma vez.</summary>
    private static void Sit(WorldState world, TickContext ctx, PatrolRules rules)
    {
        var rng = ctx.OneShot($"court-hour-{ctx.CurrentTick}");
        foreach (var crime in world.Crime!.Cases.Where(Triable).ToList())
        {
            if (crime.Closed) continue; // o julgamento de antes, neste mesmo dia, já o encerrou
            if (crime.Postponed != true && JudgeMissing(world, ctx, rules, crime)) crime.Postponed = true;
            else CourtSession.Try(world, ctx, crime, rng);
        }
    }

    private static bool JudgeMissing(WorldState world, TickContext ctx, PatrolRules rules, CrimeCase crime)
    {
        var city = new CityId(crime.City);
        if (world.FindActiveCity(city) is not { } place || CourtSession.JudgeOf(world, ctx, city) is not { ControllerId: null } judge) return false;
        var at = PlayerGround.PoseOf(world, judge);
        return Math.Max(Math.Abs(at.X - place.Location.X), Math.Abs(at.Y - place.Location.Y)) > rules.SightCells;
    }
}
