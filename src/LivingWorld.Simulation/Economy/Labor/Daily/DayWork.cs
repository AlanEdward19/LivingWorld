using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Labor.Daily;

/// <summary>O dia de quem trabalha por dia (#172), pelas mesmas portas do diarista de obra (<see cref="SiteWork"/>): para onde vai, quanto a
/// oferta pesa na decisão e o pagamento das horas em que esteve lá, na hora, com a moeda de quem o chamou.</summary>
internal static class DayWork
{
    public const string SourceSystem = "economy-day-labour";

    internal static DayJob? JobOf(WorldState world, Npc npc) =>
        npc.Employer is null && world.DayLabourOn && world.DayLabour is { } book ? book.JobOf(npc.Id.Value) : null;

    /// <summary>Tem serviço certo: emprego, obra ou trato por dia. A casa só o tira de lá (lenha, caça) no aperto.</summary>
    internal static bool HasWork(WorldState world, Npc npc) =>
        npc.Employer is not null || SiteWork.WorkOf(world, npc) is not null || JobOf(world, npc) is not null;

    /// <summary>O lugar do trato: a fazenda ou a casa; nulo se quem paga já não existe.</summary>
    internal static CellCoord? PlaceOf(WorldState world, DayJob job) => job.Kind == DayJobKind.Harvest
        ? world.FindWorkplace(new WorkplaceId(job.Payer)) is { Closed: false } farm ? farm.Location : null
        : world.FindHousehold(new HouseholdId(job.Payer)) is { IsEmpty: false, IsHomeless: false } home ? home.Location : null;

    internal static CellCoord? DestinationOf(WorldState world, Npc npc)
    {
        if (JobOf(world, npc) is not { } job || PlaceOf(world, job) is not { } place) return null;
        return job.Kind == DayJobKind.Service || Climate.WeatherNow.OutdoorWorkable(world, place) ? place : null;
    }

    internal static long DayPay(WorldState world) =>
        Math.Max(1, (long)Math.Round(PavingDecision.DayWage(world) * world.EconomyRules.DayLabour!.PayShare, MidpointRounding.AwayFromZero));

    /// <summary>Quanto o trabalho por dia pesa para quem está sem emprego: a mesma conta da obra (a necessidade da casa ou o atrativo do
    /// jornal, menos quanto mais guardado).</summary>
    internal static double OfferValue(WorldState world, Npc npc, CellCoord place)
    {
        var rules = world.StreetRules;
        long dayWage = PavingDecision.DayWage(world);
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        double commute = StreetRoutes.CostOf(world, home?.Location ?? npc.CurrentLocation, place).Cost;
        double share = (rules.CrewHoursPerDay - 2 * commute) / rules.CrewHoursPerDay;
        if (!(share > 0)) return 0;
        long reserve = Math.Max(1, dayWage * rules.SiteReserveDays);
        long means = home is null ? npc.Wallet.Amount : PavingDecision.MeansOf(world, home.Id.Value);
        double need = Math.Clamp(1.0 - (double)means / reserve, 0, 1);
        double comfort = Math.Clamp((double)means / (reserve * Math.Max(1, rules.SiteComfortReserves)), 0, 1);
        if (comfort > 0 && world.EconomyRules.Circulation?.CityPurse is not null) comfort *= 1 - IdleShare(world, npc); // #168
        double pull = 0.5 * Math.Min(2.0, DayPay(world) / (double)dayWage) * (1 - comfort);
        return rules.SiteOfferMax * Math.Max(need, pull) * share;
    }

    /// <summary>#168: a repartição do cofre enche as carteiras, e quem tem folga recusaria o dia para sempre. O tempo parado gasta essa
    /// recusa: 0 no primeiro dia, 1 no prazo em que a pessoa já procuraria vaga em outra cidade.</summary>
    private static double IdleShare(WorldState world, Npc npc)
    {
        if (world.DayLabour is not { } book) return 0;
        for (int i = 0; i < book.Idle.Count; i++)
            if (book.Idle[i].Npc == npc.Id.Value)
                return Math.Clamp((world.CurrentDate.TotalHours - book.Idle[i].Since) / ((double)world.EconomyRules.DayLabour!.SearchAfterDays * world.Calendar.HoursPerDay), 0, 1);
        return 0;
    }

    /// <summary>A jornada acabou ou foi interrompida: paga as horas de quem estava no lugar. Falso se a pessoa não tem trato por dia.</summary>
    internal static bool Clock(WorldState world, TickContext ctx, Npc npc, long startedAt, long now)
    {
        if (JobOf(world, npc) is not { } job) return false;
        if (PlaceOf(world, job) is not { } place || npc.CurrentLocation != place) return true; // a ida não é jornada
        if (job.Kind == DayJobKind.Harvest && !Climate.WeatherNow.OutdoorWorkable(world, place)) return true; // AD-180: dia perdido
        PayHours(world, ctx, npc, job, Math.Min(now - startedAt, world.StreetRules.CrewHoursPerDay));
        return true;
    }

    internal static void PayHours(WorldState world, TickContext ctx, Npc npc, DayJob job, long hours)
    {
        if (hours <= 0) return;
        long due = Math.Max(1, (long)Math.Round(hours * (double)DayPay(world) / Math.Max(1, world.StreetRules.CrewHoursPerDay), MidpointRounding.AwayFromZero));
        if (!Pay(world, ctx, npc, job, due)) { End(world, ctx, job, "sem-pagamento"); return; }
        npc.CreditWallet(new Money(due));
        job.Hours += hours;
        job.Paid += due;
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.DayLabour));
    }

    private static bool Pay(WorldState world, TickContext ctx, Npc npc, DayJob job, long due)
    {
        if (job.Kind == DayJobKind.Harvest)
            return world.FindWorkplace(new WorkplaceId(job.Payer)) is { } farm && farm.TryDebitTreasury(new Money(due)).IsSuccess;
        return world.FindActiveCity(npc.City) is { } city && PavingDecision.PayFrom(world, ctx, city, [job.Payer], due, PavingDecision.NobodyOrdered);
    }

    internal static void End(WorldState world, TickContext ctx, DayJob job, string why)
    {
        world.DayLabourBook.Remove(job);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.DayLabour));
        ctx.LogEvent(WorldEventKind.DayJobEnded, $"{job.Npc}|{KindTag(job.Kind)}|{job.Payer}|{why}|{job.Hours}|{job.Paid}", sourceSystem: SourceSystem);
    }

    internal static string KindTag(DayJobKind kind) => kind == DayJobKind.Harvest ? "ceifa" : "casa";

    /// <summary>Quem ceifa por dia e está no campo com a foice agora (soma-se aos empregados da fazenda).</summary>
    internal static IReadOnlyList<Npc> WithReapers(WorldState world, Workplace farm, IReadOnlyList<Npc> workers)
    {
        if (world.DayLabour is not { Jobs.Count: > 0 } book) return workers;
        List<Npc>? all = null;
        foreach (var job in book.Jobs)
            if (job.Kind == DayJobKind.Harvest && job.Payer == farm.Id.Value && world.FindNpc(new NpcId(job.Npc)) is { IsAlive: true, Employer: null } npc
                && npc.CurrentLocation == farm.Location && npc.CurrentAction == Domain.Behavior.ActionType.Work)
                (all ??= [.. workers]).Add(npc);
        return all ?? workers;
    }

    /// <summary>A casa tem hoje alguém pago por dia: quem cuidava do doente pode ir trabalhar.</summary>
    internal static bool HelpAtHome(WorldState world, Npc npc)
    {
        if (npc.Household is not { } home || world.DayLabour is not { Jobs.Count: > 0 } book) return false;
        foreach (var job in book.Jobs) if (job.Kind == DayJobKind.Service && job.Payer == home.Value) return true;
        return false;
    }

    /// <summary>A casa a quem a pessoa serve por dia; nulo sem trato de casa.</summary>
    internal static Household? ServedHouse(WorldState world, Npc npc) =>
        JobOf(world, npc) is { Kind: DayJobKind.Service } job ? world.FindHousehold(new HouseholdId(job.Payer)) : null;

    /// <summary>Leva água para a casa <paramref name="household"/> porque serve nela. Vale até a entrega, mesmo se nesse meio tempo arrumou
    /// emprego ou venceu o trato.</summary>
    internal static bool CarriesFor(WorldState world, Npc npc, long household) =>
        world.DayLabour?.JobOf(npc.Id.Value) is { Kind: DayJobKind.Service } job && job.Payer == household;

    /// <summary>Um jogador conduz alguém da casa: ela não chama, não paga nem se muda sem ordem dele.</summary>
    internal static bool Conducted(WorldState world, Household house)
    {
        for (int i = 0; i < house.Members.Count; i++)
            if (world.FindNpc(house.Members[i]) is { IsAlive: true, ControllerId: not null }) return true;
        return false;
    }

    /// <summary>No turno, na casa a que serve, com o pote dela abaixo da meta: vai à fonte e volta com a água, a pé como todos (AD-185).</summary>
    internal static bool FetchesNow(WorldState world, Npc npc, long now, bool ask = false) =>
        ServedHouse(world, npc) is { IsHomeless: false, IsEmpty: false } house && npc.CurrentLocation == house.Location
        && WaterFetch.StartFor(world, npc, house, now, ask);

    /// <summary>Chegou com a água da casa a que serve: as horas da viagem também são jornada.</summary>
    internal static void Delivered(WorldState world, TickContext ctx, Npc npc, long returnLegStart)
    {
        if (world.DayLabour?.JobOf(npc.Id.Value) is { } job)
            PayHours(world, ctx, npc, job, Math.Min(world.StreetRules.CrewHoursPerDay, Math.Max(1, 2 * (ctx.CurrentTick - returnLegStart))));
    }

    /// <summary>O que tira a pessoa do trabalho por dia, ou nulo: a cadeia, o asilo ou o cativeiro (#165), o corpo que não dá mais para o
    /// trabalho pesado, o resguardo e o cuidado de um velho ou de uma parida da casa (#151), o peito dado ao bebê de quem foi levada (#1258) e o serviço em casa alheia (#192).
    /// Também não conta como parado à procura.</summary>
    internal static string? KeptFromIt(WorldState world, Npc npc, long now)
    {
        if (world.IsHeld(npc.Id)) return "preso";
        if (npc.Service is not null) return "servico"; // #192: já trabalha na casa em que mora, por contrato
        if (NursesForTheTaken(world, npc, now)) return "cuidado";
        if (HouseholdCare.Rules(world) is not { } rules) return null;
        if (HouseholdCare.IsRetired(world, npc.Id)) return "corpo";
        return world.HouseholdCare is { } book && (book.IsCaregiver(npc.Id.Value) || book.IsHelper(npc.Id.Value))
            || HouseholdCare.MotherRestShare(world, rules, npc, now) > 0 ? "cuidado" : null;
    }

    /// <summary>#1258: a mãe foi levada (presa, sequestrada), o bebê ficou em casa e é esta mulher que lhe dá o peito agora.</summary>
    private static bool NursesForTheTaken(WorldState world, Npc npc, long now)
    {
        if (world.Crime is not { AnyHeld: true } || !Lactation.Enabled(world) || npc.Household is not { } home || !Lactation.CanNurse(world, npc, now)) return false;
        if (world.FindHousehold(home) is not { } house) return false;
        foreach (var id in house.Members)
            if (world.FindNpc(id) is { MotherId: { } mother } baby && mother != npc.Id && Lactation.IsNursling(world, baby, now)
                && world.IsTakenAway(mother) && Lactation.FindCaregiver(world, baby, now)?.Id == npc.Id) return true;
        return false;
    }

    internal static bool IsAdult(WorldState world, Npc npc)
    {
        int age = npc.AgeYears(world.CurrentDate);
        return world.LifeStageRules.LifeStageOf(age) == LifeStage.Adult && world.PopulationRules.IsTradeAge(age);
    }
}
