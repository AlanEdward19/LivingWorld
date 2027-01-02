using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Phones;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Careers;

/// <summary>#263: a carreira de quem vive na casa, só pelo dado do catálogo <c>Careers</c>. O turno tem cinco passos: o aviso (quem o jogador conduz), a saída (o corpo sai da casa:
/// fora do mapa, como no Sims, e some das telas), o trabalho (o motor simula o turno: o desempenho sai de necessidades e habilidade, as horas dão o que o nível diz ao corpo), a volta
/// (o corpo reaparece na soleira) e o pagamento (o empregador, um <c>Workplace</c> com caixa, paga; a cidade retém a mesma alíquota da folha; a moeda só muda de mão). Faltar,
/// promover e rebaixar também são do dado. A economia de sempre (<c>WagePaymentSystem</c>, ofícios) não é tocada: este caminho é só de quem tem carreira no livro.</summary>
public static class CareerWork
{
    public const string SourceSystem = "CareerSystem";

    public static CareerCatalog? CatalogOf(WorldState world) => world.ObjectCatalog?.Careers;

    public static bool IsAway(WorldState world, Npc npc) =>
        world.Careers is { } ledger && (ledger.JobOf(npc.Id.Value) is { ReturnMs: > 0 } or { CallBackMs: > 0 } || ledger.Searches.Count > 0 && ledger.SearchOf(npc.Id.Value) is { Out: true }) // no turno ou na viagem da candidatura
        || world.Illness is { Errands.Count: > 0 } illness && illness.ErrandOf(npc.Id.Value) is not null // #321: na loja ou no médico
        || npc.Wardrobe is { Trip.Out: true } // #316: na loja de roupa
        || LivingWorld.Simulation.Objects.Groceries.IsAway(world, npc) // #298: no mercado
        || LivingWorld.Simulation.Objects.HomeRepair.IsAway(world, npc) // #430: na loja buscando a peça do conserto
        || world.Careers is { Outings.Count: > 0 } && LivingWorld.Simulation.Objects.PastimeOuting.IsAway(world, npc); // #297: caminhando pelo bairro ou olhando a loja

    /// <summary>#298 (cliente): a ida fora do mapa que não é o turno, para o HUD do corpo ausente: o tipo (<c>market</c>, <c>doctor</c>, <c>remedy</c>, <c>clothes</c>), a volta e o lugar
    /// (o nome do posto). Nula fora de casa por outra razão (o turno, a candidatura) ou em casa. Só lê o mundo.</summary>
    public static (string Kind, long BackMs, string? Place)? ErrandOf(WorldState world, Npc npc)
    {
        if (npc.Household is { } h && world.Food is { Out: > 0 } food && food.TripOf(h.Value, npc.Id.Value) is { } trip)
        {
            var at = world.FindWorkplace(new WorkplaceId(trip.Store));
            bool market = trip.Meal is null && (at is null || at.LocationType.Id == LivingWorld.Simulation.Objects.Groceries.RulesOf(world)?.Groceries?.LocationType);
            return (trip.Meal is not null ? "meal" : trip.Fair ? "fair" : market ? "market" : "store", trip.BackMs, market || at is null ? null : CatalogOf(world)?.PlaceOf(at.LocationType.Id)?.Name); // #349: a feira, a outra loja, a refeição de fora
        }

        if (world.Careers?.JobOf(npc.Id.Value) is { CallBackMs: > 0 } call) return ("call", call.CallBackMs, null); // #491: num chamado fora do bairro
        if (world.Illness is { Errands.Count: > 0 } illness && illness.ErrandOf(npc.Id.Value) is { } errand)
            return (errand.Kind, errand.BackMs, errand.Kind == LivingWorld.Simulation.Objects.Illness.ErrandDoctor ? LivingWorld.Simulation.Objects.Illness.DoctorOf(world)?.Name : null);
        if (npc.Wardrobe is { Trip: { Out: true } clothes }) return ("clothes", clothes.BackMs, null);
        if (LivingWorld.Simulation.Objects.HomeRepair.TripOf(world, npc) is { } part) // #430: buscando a peça do conserto (o nome do lugar da loja)
            return ("parts", part.BackMs, world.FindWorkplace(new WorkplaceId(part.Store)) is { } store ? CatalogOf(world)?.PlaceOf(store.LocationType.Id)?.Name : null);
        if (world.Careers is { Outings.Count: > 0 } && LivingWorld.Simulation.Objects.PastimeOuting.Of(world, npc) is { Stage: "away" } outing) // #297: a caminhada (walk) ou a loja olhada (shop)
            return (outing.Place, outing.BackMs, outing.Store > 0 && world.FindWorkplace(new WorkplaceId(outing.Store)) is { } shop ? CatalogOf(world)?.PlaceOf(shop.LocationType.Id)?.Name : null);
        return null;
    }

    private static long DayMs(WorldState world) => (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;

    internal static long DayOf(WorldState world, long ms) => Math.DivRem(ms, DayMs(world), out _);

    private static int HourOfDay(WorldState world, long ms) => (int)(ms % DayMs(world) / WorldMillis.PerHour);

    /// <summary>#269: a ida de casa ao empregador, do CAMINHO REAL (a rota do chão da soleira de casa à soleira do empregador, no passo do corpo): o jornal dizia "Ida 40 min" (o número do cargo, do
    /// dado) para uma caminhada de uns 5 min. O <c>CommuteMin</c> do cargo só vale quando não há rota (sem casa, sem porta ou sem caminho). #278: o valor do emprego fica no <see cref="CareerJob"/> (canônico, salvo e no hash;
    /// renovado por <see cref="RefreshCommute"/> uma vez por dia e na contratação) e a leitura só o confere pela casa e pelo empregador: gerar a planta e a rota a cada leitura era o custo do plano do dia. Quem não tem o valor
    /// guardado para esta casa e este empregador (a lista de vagas de outro empregador, a hora antes da renovação) recebe a conta pura, sem guardar nada.</summary>
    public static long CommuteMsOf(WorldState world, Npc npc, CareerDef def, long employerId)
    {
        if (npc.Household is not { } h || world.FindHousehold(h)?.Dwelling is not { } dwelling) return def.CommuteMin * 60_000L;
        if (world.Careers?.JobOf(npc.Id.Value) is { CommuteDay: > 0 } job && job.CommuteHome == dwelling.Value && job.CommuteEmployer == employerId) return job.CommuteMs;
        return ComputeCommuteMs(world, npc, def, employerId, dwelling);
    }

    /// <summary>A conta pura do tempo de ida (a planta e a rota): só do mundo de agora.</summary>
    private static long ComputeCommuteMs(WorldState world, Npc npc, CareerDef def, long employerId, BuildingId dwelling)
    {
        long fallback = def.CommuteMin * 60_000L;
        if (world.FindBuilding(dwelling) is not { } home || world.FindWorkplace(new WorkplaceId(employerId)) is not { Building: { } workBuilding } || world.FindBuilding(workBuilding) is not { } work
            || PlayerGround.DoorOf(home) is not { } from || PlayerGround.DoorOf(work) is not { } to) return fallback;
        if (StepsBetween(world, npc, from.Doorstep, to.Doorstep) is not (>= 0 and var steps)) return fallback;
        return StepsMs(world, steps);
    }

    private static long StepsMs(WorldState world, int steps)
    {
        double seconds = Math.Max(1, steps) * world.Players.CellM / Math.Max(0.3, world.Players.WalkMps);
        return Math.Max(60_000L, (long)Math.Ceiling(seconds / 60.0) * 60_000L);
    }

    /// <summary>#468 (custo): os passos da rota de uma soleira a outra (<see cref="HomeFreight.Path"/>), ou -1 sem caminho. A busca varre o bairro inteiro, e cada empregado a refazia todo dia: com os
    /// mesmos prédios de pé (a foto <see cref="WorldState.GroundCover"/>) a resposta é a mesma, seja quem for que anda. Com mina no mundo o poço e o monte crescem fora da foto: ali a busca é refeita.</summary>
    internal static int StepsBetween(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        LivingWorld.Simulation.Cities.BuildingGroundIndex.Covered(world, from); // a foto dos prédios de agora
        var known = world.Mines is null ? world.GroundCover?.Steps : null;
        if (known is not null && known.TryGetValue((from, to), out int steps)) return steps;
        steps = HomeFreight.Path(world, npc, from, to, cars: false)?.Count ?? -1; // #1361: o carro parado vai e volta sem a foto mudar: a conta guardada não o lê
        known?.TryAdd((from, to), steps);
        return steps;
    }

    /// <summary>#278: guarda no emprego o tempo de ida de hoje se a casa, o empregador ou o dia mudaram desde a última conta. Verdadeiro se renovou (o livro mudou).</summary>
    public static bool RefreshCommute(WorldState world, Npc npc, CareerJob job, CareerDef def)
    {
        if (npc.Household is not { } h || world.FindHousehold(h)?.Dwelling is not { } dwelling) return false;
        long stamp = world.CurrentDate.TotalHours / Math.Max(1, world.Calendar.HoursPerDay) + 1;
        if (job.CommuteDay == stamp && job.CommuteHome == dwelling.Value && job.CommuteEmployer == job.Employer) return false;
        job.CommuteMs = ComputeCommuteMs(world, npc, def, job.Employer, dwelling);
        job.CommuteHome = dwelling.Value;
        job.CommuteEmployer = job.Employer;
        job.CommuteDay = stamp;
        world.CareersChanged();
        return true;
    }

    /// <summary>Os minutos da ida (<see cref="CommuteMsOf"/>), para o jornal e a roda.</summary>
    public static int CommuteMinOf(WorldState world, Npc npc, CareerDef def, long employerId) => (int)Math.Max(1, Math.Ceiling(CommuteMsOf(world, npc, def, employerId) / 60_000.0));

    /// <summary>Hora (inteira) em que a janela de sair abre: a hora cheia de <see cref="LeaveOffsetMs"/> (o começo menos a ida e a folga), arredondada para baixo; o despertador e o aviso contam dela.</summary>
    public static int LeaveHour(WorldState world, Npc npc, CareerDef def, CareerLevel level, long employerId) =>
        (int)Math.Max(0, Math.Floor(LeaveOffsetMs(world, npc, def, level, employerId) / (double)WorldMillis.PerHour));

    /// <summary>#263: quanto depois da meia-noite a pessoa sai de casa para o turno: o começo menos a caminhada real (<see cref="CommuteMsOf"/>; #296: longe e com o carro da casa livre, a ida de carro) menos a folga do dado
    /// (<see cref="CareerRules.CommuteMarginMin"/>). No mundo de minuto a saída é neste minuto (evento agendado); no de hora em hora, na hora cheia de antes (como sempre foi).</summary>
    public static long LeaveOffsetMs(WorldState world, Npc npc, CareerDef def, CareerLevel level, long employerId) =>
        Math.Max(0, level.StartHour * (long)WorldMillis.PerHour - LeadMs(world, npc, level, employerId, HighSpeed.OnFootMs(world, npc, CommuteMsOf(world, npc, def, employerId))) - (CatalogOf(world)?.Rules.CommuteMarginMin ?? 0) * 60_000L);

    /// <summary>Quanto a ida leva: de carro, de ônibus (#1541: o que chega a tempo, com a espera na parada) ou a pé.</summary>
    private static long LeadMs(WorldState world, Npc npc, CareerLevel level, long employerId, long walk) =>
        DailyCar.CommuteMs(world, npc, walk) is var drive && drive < walk && !Transit.TransitRides.Rather(world, npc, employerId) ? drive
            : Transit.TransitRides.LeadMs(world, npc, employerId, level.StartHour * (long)WorldMillis.PerHour, walk) ?? drive;

    /// <summary>#263: o instante de sair para o turno do dia <paramref name="day"/>: no minuto (<see cref="LeaveOffsetMs"/>) quando o mundo anda de minuto; senão na hora cheia da janela.</summary>
    public static long LeaveMs(WorldState world, Npc npc, CareerDef def, CareerLevel level, long employerId, long day) =>
        day * DayMs(world) + (world.FineTime ? LeaveOffsetMs(world, npc, def, level, employerId) : LeaveHour(world, npc, def, level, employerId) * (long)WorldMillis.PerHour);

    /// <summary>O turno do dia <paramref name="day"/> do nível: começo e fim do trabalho em ms.</summary>
    public static (long Start, long End) Shift(WorldState world, CareerLevel level, long day)
    {
        long start = day * DayMs(world) + level.StartHour * (long)WorldMillis.PerHour;
        return (start, start + level.Hours * (long)WorldMillis.PerHour);
    }

    /// <summary>#359: a pessoa estará no turno do cargo em <paramref name="ms"/> (o horário do nível num dia de trabalho, hoje ou o turno da noite de ontem)? Só lê; sem cargo, nunca.</summary>
    internal static bool OnShiftAt(WorldState world, Npc npc, long ms)
    {
        if (world.Careers?.JobOf(npc.Id.Value) is not { } job || CatalogOf(world) is not { } catalog || Resolve(catalog, job) is not { } r) return false;
        long day = DayOf(world, ms);
        for (long d = day - 1; d <= day; d++)
            if (IsWorkday(world, catalog, r.Level, d) && Shift(world, r.Level, d) is var (start, end) && ms >= start && ms < end) return true;
        return false;
    }

    public static bool IsWorkday(WorldState world, CareerCatalog catalog, CareerLevel level, long day) => level.Days.Contains(world.Calendar.WeekdayOf(day)); // AD-293: o dia da semana é do calendário

    /// <summary>#416: quando a pessoa volta para casa do turno: a volta marcada, o fim do turno no posto, ou (a caminho do posto, ou ainda em casa) o fim do turno de hoje ou do próximo pelo cargo; 0 sem turno.</summary>
    internal static long BackHomeMs(WorldState world, CareerJob job, long nowMs)
    {
        if (job.ReturnMs > 0) return job.ReturnMs;
        if (job.WorkEndMs > 0) return job.WorkEndMs;
        if (CatalogOf(world) is not { } catalog || Resolve(catalog, job) is not { } r) return 0;
        long from = job.DepartMs > 0 ? job.DepartMs : NextShift(world, catalog, job, nowMs) is { } next ? next.Start : 0; // ainda em casa: o turno que vem
        if (from <= 0) return 0;
        var (_, end) = Shift(world, r.Level, DayOf(world, from));
        return end > nowMs ? end : 0;
    }

    /// <summary>#422: o salário da hora do cargo de <paramref name="npc"/>, ou nulo sem emprego (o quanto vale uma hora do tempo dela, na escolha de buscar o móvel ou pedir a entrega).</summary>
    internal static long? WagePerHourOf(WorldState world, Npc npc) =>
        CatalogOf(world) is { } catalog && world.Careers?.JobOf(npc.Id.Value) is { } job && Resolve(catalog, job) is { } r ? r.Level.WagePerHour : null;

    /// <summary>#1541: o ônibus atrasou, ou não veio: quem já saiu para o turno chega em <paramref name="arriveMs"/>, e o desempenho e a paga do dia contam o que faltou.</summary>
    internal static void ArriveLate(WorldState world, CareerJob job, long arriveMs)
    {
        if (CatalogOf(world) is not { } catalog || Resolve(catalog, job) is not { } r || job.WorkEndMs <= 0) return;
        long start = Shift(world, r.Level, job.ShiftDay).Start, arrive = Math.Clamp(arriveMs, start, job.WorkEndMs);
        double was = Math.Max(1, job.WorkEndMs - job.ArriveMs), will = job.WorkEndMs - arrive;
        job.PendingScore = (int)Math.Round(job.PendingScore * Math.Min(1, will / was));
        job.ArriveMs = arrive;
        world.CareersChanged();
    }

    /// <summary>#1367: o turno desta vaga no dia <paramref name="day"/>, ou nulo num dia de folga.</summary>
    internal static (long Start, long End)? ShiftOn(WorldState world, CareerJob job, long day) =>
        CatalogOf(world) is { } catalog && Resolve(catalog, job) is { } r && IsWorkday(world, catalog, r.Level, day) ? Shift(world, r.Level, day) : null;

    internal static (CareerDef Def, CareerLevel Level)? Resolve(CareerCatalog catalog, CareerJob job) =>
        catalog.Find(job.Career) is { } def ? (def, def.Levels[Math.Clamp(job.Level, 0, def.Levels.Count - 1)]) : null;

    /// <summary>#285: o cargo no local (<c>OnSite</c>) da pessoa, ou nulo (sem livro, sem emprego ou cargo fora do mapa). Sem ninguém no livro, nem procura.</summary>
    public static (CareerCatalog Catalog, CareerDef Def, CareerLevel Level, CareerJob Job)? OnSiteOf(WorldState world, Npc npc)
    {
        if (world.Careers is not { Jobs.Count: > 0 } ledger || CatalogOf(world) is not { } catalog || ledger.JobOf(npc.Id.Value) is not { } job || Resolve(catalog, job) is not { Def.OnSite: true } r) return null;
        return (catalog, r.Def, r.Level, job);
    }

    /// <summary>#361: quem tem o cargo no local e sai para o turno de hoje (de até 3 h antes do começo até o fim): quando o turno acaba; nulo sem o cargo ou fora dessa janela. Só lê.</summary>
    internal static long? OnSiteShiftEndMs(WorldState world, Npc npc, long nowMs) => OnSiteShiftMs(world, npc, nowMs)?.End;

    /// <summary>#376: o turno de hoje no posto do bairro (o começo e o fim), na mesma janela de <see cref="OnSiteShiftEndMs"/>; nulo fora dela. Só lê.</summary>
    internal static (long Start, long End)? OnSiteShiftMs(WorldState world, Npc npc, long nowMs)
    {
        if (OnSiteOf(world, npc) is not { } site) return null;
        long day = DayOf(world, nowMs);
        if (!IsWorkday(world, site.Catalog, site.Level, day)) return null;
        var (start, end) = Shift(world, site.Level, day);
        return nowMs >= start - 3 * (long)WorldMillis.PerHour && nowMs < end ? (start, end) : null;
    }

    /// <summary>#285: a hora absoluta <paramref name="absHour"/> cai no horário do nível (num dia de trabalho, ou no turno de ontem que passa da meia-noite).</summary>
    public static bool InOnSiteShift(WorldState world, CareerCatalog catalog, CareerLevel level, long absHour)
    {
        int hpd = world.Calendar.HoursPerDay;
        long day = absHour / hpd;
        int hod = (int)(absHour % hpd);
        if (IsWorkday(world, catalog, level, day) && hod >= level.StartHour && hod < level.StartHour + level.Hours) return true;
        return day > 0 && IsWorkday(world, catalog, level, day - 1) && hod + hpd < level.StartHour + level.Hours;
    }

    /// <summary>O próximo turno da pessoa a partir de agora (ainda não cumprido): começo e a hora cheia da janela de sair. Nulo sem dia de trabalho nos próximos 14 dias.</summary>
    public static (long Start, long Leave)? NextShift(WorldState world, CareerCatalog catalog, CareerJob job, long nowMs)
    {
        if (Resolve(catalog, job) is not { } r) return null;
        long today = DayOf(world, nowMs);
        for (long day = today; day < today + 15; day++)
        {
            if (!IsWorkday(world, catalog, r.Level, day) || day == job.ShiftDay && job.ReturnMs == 0) continue;
            var (start, end) = Shift(world, r.Level, day);
            if (end <= nowMs || !r.Def.OnSite && nowMs >= start + catalog.Rules.GraceHours * (long)WorldMillis.PerHour) continue; // o turno que passou da tolerância é falta, não "próximo"; #285: o posto no bairro segue sendo o compromisso até o fim do horário (chegar tarde ainda é ir)
            return (start, day * DayMs(world) + (world.FindNpc(new NpcId(job.Npc)) is { } who ? LeaveHour(world, who, r.Def, r.Level, job.Employer) : Math.Max(0, r.Level.StartHour - (int)Math.Ceiling(r.Def.CommuteMin / 60.0))) * (long)WorldMillis.PerHour); // #263: a hora cheia da janela de sair (estável entre o passo fino e o acelerado); o corpo sai no minuto (LeaveMs), depois dela
        }

        return null;
    }

    // ---- emprego ----------------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Emprega <paramref name="npc"/> na carreira (nível <paramref name="level"/>) no empregador. Abre as contas da casa dele, se ainda não tem.</summary>
    public static Result<CareerJob> Hire(WorldState world, Npc npc, string careerId, int level, Workplace employer, long nowMs, bool announce = false)
    {
        if (CatalogOf(world) is not { } catalog || catalog.Find(careerId) is not { } def) return Result<CareerJob>.Fail($"carreira '{careerId}' não existe");
        if (level < 0 || level >= def.Levels.Count) return Result<CareerJob>.Fail($"carreira '{careerId}': nível {level} não existe");
        var ledger = world.CareersLedger();
        if (ledger.JobOf(npc.Id.Value) is not null) return Result<CareerJob>.Fail("já tem emprego");
        if (def.OnSite && npc.Employer != employer.Id) // #285: o cargo no local é um posto do prédio: a pessoa entra na equipe dele (a produção e a vaga contam com ela)
        {
            if (!employer.Hire(npc.Id).IsSuccess) return Result<CareerJob>.Fail("sem vaga no local");
            if (npc.Employer is { } previous) world.FindWorkplace(previous)?.Fire(npc.Id);
            npc.Hire(employer.Id);
        }

        var job = new CareerJob { Npc = npc.Id.Value, Career = careerId, Level = level, Employer = employer.Id.Value, HiredMs = catalog.Rules.CashReserveDays > 0 ? world.CurrentDate.TotalMilliseconds : null };
        ledger.AddJob(job);
        RefreshCommute(world, npc, job, def);
        OpenAccounts(world, ledger, catalog, npc, nowMs);
        // playtest 15: quem é contratado depois da hora de sair do turno de hoje começa no próximo; o turno que já corria sem ele não é falta (a Marina contratada às 09:25 "perdia" o das 09:00)
        if (announce && IsWorkday(world, catalog, def.Levels[level], DayOf(world, nowMs)) && nowMs > DayOf(world, nowMs) * DayMs(world) + LeaveHour(world, npc, def, def.Levels[level], employer.Id.Value) * (long)WorldMillis.PerHour) job.ShiftDay = DayOf(world, nowMs);
        if (announce) Notify(world, ledger, catalog, nowMs, npc, "hired", $"{Agreed(npc, "Contratado", "Contratada")}: {def.Levels[level].TitleFor(npc.Sex)} ({def.Name}), {def.Levels[level].WagePerHour} por hora.", 0, null);
        world.CareersChanged();
        return Result<CareerJob>.Ok(job);
    }

    private static void OpenAccounts(WorldState world, CareerLedger ledger, CareerCatalog catalog, Npc npc, long nowMs)
    {
        if (npc.Household is not { } household || world.FindHousehold(household) is { LostHome: true }) return; // #355: a casa despejada, sem teto, não tem conta de imóvel
        long day = DayOf(world, nowMs);
        bool tenant = ledger.TenancyOf(household.Value) is not null;
        foreach (var bill in catalog.Bills)
            if ((!bill.TenantsOnly || tenant) && ledger.BillOf(household.Value, bill.Id) is null && !BilledToHousemates(world, ledger, household.Value, bill.Id)) // #298: a casa que já tinha a conta de toda casa (a luz) ganha só as que faltam; #263: o aluguel só para inquilino
                ledger.AddBill(new BillState { Household = household.Value, Bill = bill.Id, NextIssueDay = day + bill.FirstIssueDay });
    }

    /// <summary>#263: a casa <paramref name="household"/> passa a morar de aluguel no imóvel de <paramref name="landlord"/>: entra no livro de inquilinos e ganha as contas de inquilino do dado (o aluguel), que vencem como as outras.</summary>
    public static Result<Unit> Rent(WorldState world, long household, Npc landlord, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog) return Result<Unit>.Fail("aluguel: o cenário não tem catálogo de carreiras (CatalogExtends: careers)"); // sem conta tenantsOnly no catálogo, a casa mora de aluguel e nada cobra
        if (world.FindHousehold(new HouseholdId(household)) is not { Dwelling: not null } home) return Result<Unit>.Fail("aluguel: a casa não tem moradia");
        if (home.Members.Contains(landlord.Id)) return Result<Unit>.Fail("aluguel: o locador mora na própria casa");
        var ledger = world.CareersLedger();
        bool open = ledger.HasAccount(household); // sem contas ainda, a contratação as abre já com o aluguel (OpenAccounts lê o livro de inquilinos)
        ledger.SetTenancy(household, landlord.Id.Value);
        long day = DayOf(world, nowMs);
        if (open)
            foreach (var bill in catalog.Bills)
                if (bill.TenantsOnly && ledger.BillOf(household, bill.Id) is null) ledger.AddBill(new BillState { Household = household, Bill = bill.Id, NextIssueDay = day + bill.FirstIssueDay });
        world.CareersChanged();
        return Result<Unit>.Ok(Unit.Value);
    }

    internal static void Notify(WorldState world, CareerLedger ledger, CareerCatalog catalog, long ms, Npc npc, string kind, string text, long amount, string? verb) =>
        ledger.Notify(ms, npc.Id.Value, npc.Household?.Value ?? 0, kind, text, amount, verb, catalog.Rules.NoticeKeep);

    // ---- o turno ----------------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Por que o corpo não pode sair agora para o turno de hoje (nulo = pode): sem turno hoje, já foi, longe da hora, tarde demais.</summary>
    /// <summary>#321: a hora de sair para o turno de hoje (que ainda não foi resolvido) cai antes de <paramref name="untilMs"/>: quem vai à loja ou ao médico agora não volta a tempo.</summary>
    public static bool ShiftLeavesBefore(WorldState world, Npc npc, long nowMs, long untilMs)
    {
        if (CatalogOf(world) is not { } catalog || world.Careers?.JobOf(npc.Id.Value) is not { ReturnMs: 0 } job || Resolve(catalog, job) is not { } r || r.Def.OnSite) return false;
        long day = DayOf(world, nowMs);
        if (!IsWorkday(world, catalog, r.Level, day) || job.ShiftDay == day) return false;
        long leaveMs = LeaveMs(world, npc, r.Def, r.Level, job.Employer, day);
        return untilMs >= leaveMs && nowMs < Shift(world, r.Level, day).End;
    }

    public static string? CannotGo(WorldState world, Npc npc, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog || world.Careers?.JobOf(npc.Id.Value) is not { } job || Resolve(catalog, job) is not { } r) return "sem emprego";
        if (job.ReturnMs > 0) return "já está no trabalho";
        if (Fainting.Down(npc)) return "sem sentidos"; // #320; #593: sem gênero
        if (Crime.Seizure.Holds(world, npc)) return Held(npc); // #1264
        if (PossessionTreatment.Busy(npc)) return "está num ritual"; // #208
        if (world.Illness is { Errands.Count: > 0 } illness && illness.ErrandOf(npc.Id.Value) is not null) return "foi à loja ou ao médico"; // #321
        long day = DayOf(world, nowMs);
        if (!IsWorkday(world, catalog, r.Level, day)) return "hoje não é dia de trabalho";
        if (job.ShiftDay == day) return "o turno de hoje já passou";
        var (start, end) = Shift(world, r.Level, day);
        if (nowMs < day * DayMs(world) + LeaveHour(world, npc, r.Def, r.Level, job.Employer) * (long)WorldMillis.PerHour - catalog.Rules.NoticeLeadHours * (long)WorldMillis.PerHour) return "ainda não é hora de ir";
        if (nowMs + CommuteMsOf(world, npc, r.Def, job.Employer) >= end) return "já passou do horário";
        return null;
    }

    /// <summary>#271: o despertador (<c>Careers.rules.alarmLeadHours</c>, dado): quem tem turno hoje e ainda dorme (ação de Sono, cama ou ordem) acorda agora, <c>AlarmLeadHours</c> antes da hora de sair (que já conta a
    /// ida real), para comer, lavar-se e sair a tempo em vez de sair da cama direto para a porta. Quem acorda recebe o aviso <c>alarm</c>. Não acorda quem já está fora, de folga ou sem sono de ação.</summary>
    public static void Alarm(WorldState world, TickContext ctx, Npc npc, CareerLevel level, long nowMs)
    {
        if (npc.CurrentAction != ActionType.Sleep && npc.ControlledAction != ActionType.Sleep || IsAway(world, npc)) return;
        if (ObjectUsage.Active(npc)) ObjectUsage.Stop(world, ctx, npc);
        npc.SetBodyTask(null);
        npc.SetUseQueue(null);
        npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
        if (npc.ControlledAction == ActionType.Sleep) npc.SetControlledAction(ActionType.Idle);
        PlayerCommands.WakeNow(world, npc);
        Noise.FromBody(world, ctx, npc, Noise.EventAlarm, nowMs); // #283: o despertador toca para a casa: pode acordar quem dorme ao lado
        if (npc.ControllerId is not null && CatalogOf(world) is { } catalog)
        {
            var ledger = world.CareersLedger();
            Notify(world, ledger, catalog, nowMs, npc, "alarm", $"O despertador tocou: {level.TitleFor(npc.Sex)}, às {level.StartHour:00}:00.", 0, null);
        }

        world.CareersChanged();
    }

    /// <summary>O corpo sai para o turno: para o que fazia, deixa a casa e some do mapa (fora do mapa, ida e volta pelo tempo da carreira). O motor simula o turno e o
    /// agenda a volta; o desempenho já sai medido (necessidades e habilidade de agora, menos o atraso).</summary>
    public static Result<Unit> Depart(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (CannotGo(world, npc, nowMs) is { } why) return Result<Unit>.Fail($"{PlayerCommands.Conflict} trabalho: {why}");
        LivingWorld.Simulation.Objects.Wardrobe.Hurry(world, npc, nowMs); // #316: quem não se trocou a tempo se troca às pressas antes de sair
        var catalog = CatalogOf(world)!;
        var ledger = world.Careers!;
        var job = ledger.JobOf(npc.Id.Value)!;
        var (def, level) = Resolve(catalog, job)!.Value;
        if (def.OnSite) return GoOnSite(world, npc); // #285: o posto é no bairro: o corpo vai a pé, não some
        long day = DayOf(world, nowMs);
        var (start, end) = Shift(world, level, day);
        long foot = CommuteMsOf(world, npc, def, job.Employer), walk = HighSpeed.OnFootMs(world, npc, foot), commute = DailyCar.CommuteMs(world, npc, walk); // #1397: quem corre por poder corre ao turno
        bool drives = commute < walk; // #296: longe, com o carro da casa
        var bus = drives && !Transit.TransitRides.Rather(world, npc, job.Employer) ? null : Transit.TransitRides.ForShift(world, npc, job.Employer, start, end, nowMs, walk); // #1541: sem o carro, ou se ele sai caro, de ônibus
        if (bus is not null) drives = false;
        if (bus is not null) commute = bus.InTownMs - nowMs;
        else if (!drives) commute = LivingWorld.Simulation.Objects.Making.Commute(world, npc, walk, end, nowMs); // #304: sem o carro, no veículo que a casa tem, ou a pé
        long arrive = Math.Max(start, nowMs + commute);
        long late = arrive - start;
        double lateFraction = Math.Clamp(late / (double)(end - start), 0, 1);
        job.PendingScore = (int)Math.Round(Performance(world, npc, def, nowMs) * (1 - lateFraction));
        job.DepartMs = nowMs;
        job.ArriveMs = arrive;
        job.WorkEndMs = end;
        job.ReturnMs = bus?.HomeMs ?? end + commute;
        job.ShiftDay = day;
        job.AwayAppliedMs = 0;
        LivingWorld.Simulation.Objects.MealsOut.Pack(world, ctx, npc, job, level.Breaks, nowMs); // #349: a marmita
        LivingWorld.Simulation.Objects.Wardrobe.Door(world, npc, nowMs, job.ReturnMs, offMap: true); // #361: no frio (agora ou na volta), o agasalho por cima da roupa do turno

        if (npc.BodyTask is not null || npc.UseQueue is { Count: > 0 })
        {
            if (npc.BodyTask is { Action: SocialInteractions.Action }) SocialInteractions.Stop(world, ctx, npc); // #275: a conversa em curso não deixa o parceiro pendurado
            if (npc.BodyTask is { Action: PlayerGo.Action }) PlayerGo.Stop(world, npc);
            if (ObjectUsage.Active(npc)) ObjectUsage.Stop(world, ctx, npc);
            npc.SetBodyTask(null);
            npc.SetUseQueue(null);
        }

        if (npc.ControllerId is not null) PlayerCommands.StopOnPossession(world, npc); // #269: quem ninguém conduz não ganha "ordem do jogador" (ficava à toa para sempre, sem dormir nem comer)
        var door = npc.Household is { } h && world.FindHousehold(h)?.Dwelling is { } dwelling && world.FindBuilding(dwelling) is { } building ? PlayerGround.DoorOf(building) : null;
        npc.ExitBuilding();
        npc.SetFine(null);
        if (door is { } spot) npc.MoveTo(spot.Doorstep, ctx.CurrentTick);
        if (npc.Household is { } hh && world.FindHousehold(hh)?.Dwelling is { } dw && world.FindBuilding(dw) is { } house) Noise.AtDoor(world, ctx, house, npc.Id.Value, Noise.EventDoor, nowMs); // #283: a porta da frente
        if (npc.IntentStatus == IntentStatus.Active && npc.CurrentIntent == ActionType.Socialize) { npc.InvalidateIntent(); world.InventionTally.IntentsDropped++; } // #288 (P1-d da #279): quem sai para o turno largou a ida atrás de companhia (o turno não passa pela decisão que a larga)
        npc.SetCurrentActionAtMs(ActionType.Work, nowMs);
        if (drives)
        {
            Transit.TransitRides.Park(world, npc, job.Employer); // #1541: a vaga no centro se paga
            DailyCar.Depart(world, ctx, npc, world.FindWorkplace(new WorkplaceId(job.Employer)), commute, job.ReturnMs, nowMs);
        }
        else if (bus is not null) Transit.TransitRides.SetOut(world, ctx, npc, bus, nowMs);
        else if (commute == walk) HighSpeed.PayOnFoot(world, ctx, npc, foot, walk);
        ctx.ScheduleEventAtMs(job.ReturnMs, CareerSystem.SystemName, $"r|{npc.Id.Value}|{job.ReturnMs}");
        Notify(world, ledger, catalog, nowMs, npc, "departed", $"{npc.GivenName} saiu para o trabalho ({level.TitleFor(npc.Sex)}). Volta {Clock(world, job.ReturnMs)}.", 0, null);
        world.CareersChanged();
        return Result<Unit>.Ok(Unit.Value);
    }

    // ---- #285: o turno no local -----------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>#285: o corpo conduzido que vai ao turno no local recebe a ordem de trabalhar (o motor o leva a pé ao posto, como a qualquer um); quem ninguém conduz vai pela rotina.</summary>
    private static Result<Unit> GoOnSite(WorldState world, Npc npc)
    {
        if (npc.ControllerId is null) return Result<Unit>.Ok(Unit.Value);
        if (npc.BodyTask is { Action: PlayerGo.Action }) PlayerGo.Stop(world, npc);
        npc.SetControlledAction(ActionType.Work);
        PlayerCommands.WakeNow(world, npc);
        world.CareersChanged();
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>#285: na janela de sair (a hora de sair, que já conta a ida, até o fim do horário) quem ninguém conduz e não está no posto nem a caminho vai a ele, como o turno fora do mapa sai na hora
    /// (a rotina de trabalho em casa é só o pano de fundo, #277: a pessoa se cuida antes de sair e esperava o café da janela do hábito, chegando 2 a 4 h atrasada). Antes do começo do turno o afazer
    /// em curso (o café, o banho) termina; do começo em diante o afazer é largado. Quem dorme é do despertador; a necessidade crítica (a bexiga) vem antes.</summary>
    private static void LeaveForPost(WorldState world, TickContext ctx, Npc npc, CareerLevel level, int hod, long nowMs)
    {
        if (Fainting.Holds(npc) || PossessionTreatment.Busy(npc) || LivingWorld.Simulation.Fire.Fires.Holds(npc)) return; // #748: quem está no fogo não o larga; #320: caído, ou acudindo quem caiu; #208: num ritual
        if (npc.CurrentAction is ActionType.Sleep or ActionType.Work || npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == ActionType.Work) return;
        if (npc.ExtraNeeds is not null && (ObjectUsage.HasCriticalNeed(world, npc, nowMs) || CriticalNeeds.InCare(world, npc, nowMs))) return; // #368: nem desmancha o cuidado já começado
        bool busy = npc.BodyTask is not null || npc.UseQueue is { Count: > 0 };
        if (busy && hod < level.StartHour) return;
        if (npc.BodyTask is { Action: SocialInteractions.Action }) SocialInteractions.Stop(world, ctx, npc);
        if (ObjectUsage.Active(npc)) ObjectUsage.Stop(world, ctx, npc);
        npc.SetBodyTask(null);
        npc.SetUseQueue(null);
        Wardrobe.Door(world, npc, nowMs, Shift(world, level, DayOf(world, nowMs)).End, to: world.Careers?.JobOf(npc.Id.Value) is { } post && world.FindWorkplace(new WorkplaceId(post.Employer)) is { } stand ? stand.Location : null); // #361: o posto é na rua: no frio do caminho ou do turno, o agasalho por cima; #388: o frio do posto também conta
        Behavior.Decision.BehaviorDecisionSystem.GoToWorkNow(world, ctx, npc);
        world.CareersChanged();
    }

    /// <summary>#285: o corpo está no posto agora: no local do empregador trabalhando (a mesma conta da produção), ou, conduzido, ao alcance da porta do empregador.</summary>
    private static bool OnPostNow(WorldState world, CareerCatalog catalog, Npc npc, CareerJob job) =>
        world.FindWorkplace(new WorkplaceId(job.Employer)) is { } employer
        && ((npc.CurrentAction == ActionType.Work && npc.CurrentLocation == employer.Location || npc.ControllerId is not null && IsAtEmployer(world, catalog, npc, employer))
                && !(employer.Building is { } place && LivingWorld.Simulation.Cities.Works.UnsafeBuildings.Closed(world, place.Value)) // #754: no prédio interditado ninguém trabalha
            || LivingWorld.Simulation.Fire.FireStation.OnCall(world, npc) // #748: o bombeiro no foco está de serviço, também quando o turno dele começa lá
            || job.ArriveMs > 0 && LivingWorld.Simulation.Press.PressTrips.OnCall(npc) // #1566: o repórter na rua está trabalhando
            || job.ArriveMs > 0 && HomeRepair.OnCall(world, npc)); // #427: o ofício no chamado (a caminho, na casa, consertando) está trabalhando

    /// <summary>#285: a passada horária do cargo no local. O corpo nunca sai do mapa: a rotina (<see cref="CareerRoutine"/>) o leva a pé ao posto no horário do cargo. O turno começa quando o corpo é
    /// visto no posto dentro do horário (a chegada é a do começo da ação, nunca antes do horário; o atraso tira do desempenho); cada hora que começa no posto conta, dá os efeitos e as pausas do
    /// nível (os mesmos do turno fora do mapa) e, no fim do horário, paga as horas contadas, treina a habilidade e avalia, como a volta. Quem não aparece até a tolerância falta. O despertador e
    /// o aviso são os de sempre; o corpo conduzido com livre-arbítrio recebe a ordem de trabalhar na janela de sair.</summary>
    public static void TickOnSite(WorldState world, TickContext ctx, Npc npc, CareerJob job, CareerDef def, CareerLevel level, CareerCatalog catalog, long nowMs)
    {
        if (job.ArriveMs > 0)
        {
            AccrueOnSite(world, ctx, catalog, npc, job, def, level, Math.Min(nowMs, job.WorkEndMs), nowMs);
            if (nowMs >= job.WorkEndMs) SettleOnSite(world, ctx, npc, job, def, level, catalog, nowMs);
            else OutsideCall.Hourly(world, ctx, npc, job, def, level, catalog, nowMs); // #491: no posto e sem chamado do bairro, o chamado de fora pode vir
            return;
        }

        if (LivingWorld.Simulation.Cities.Works.UnsafeBuildings.ShutOut(world, npc)) return; // #754: fechado, não há turno nem falta
        long day = DayOf(world, nowMs);
        int hod = HourOfDay(world, nowMs);
        bool due = IsWorkday(world, catalog, level, day) && job.ShiftDay != day;
        var (start, end) = Shift(world, level, day);
        long leaveMs = LeaveMs(world, npc, def, level, job.Employer, day);
        if (due && world.FineTime && nowMs < leaveMs && leaveMs - nowMs < WorldMillis.PerHour) ctx.ScheduleEventAtMs(leaveMs, CareerSystem.SystemName, $"w|{npc.Id.Value}|{leaveMs}"); // #263: sai no minuto da caminhada, não na hora cheia
        int leave = LeaveHour(world, npc, def, level, job.Employer);

        // o posto fecha no fim do horário: quem ninguém conduz e ainda trabalha nele (a ação de trabalho dura o máximo do cenário) larga e volta à vida dele; a hora fora do horário não conta nem paga.
        // #302: quem chegou antes do turno de hoje (saiu cedo, a ida conta em horas inteiras) espera nele: não é o posto fechando
        if (npc.ControllerId is null && npc.CurrentAction == ActionType.Work && !InOnSiteShift(world, catalog, level, nowMs / WorldMillis.PerHour) && !(due && nowMs < start))
        {
            npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
            PlayerCommands.WakeNow(world, npc);
        }

        if (!due) return;
        if (nowMs >= leaveMs && nowMs < end && (npc.ControllerId is null || CriticalNeeds.FreeWill(world, npc)) && !OnPostNow(world, catalog, npc, job) && CallInSick(world, npc, nowMs, ctx)) return; // #320: doente, avisa e não vai
        if (catalog.Rules.AlarmLeadHours > 0 && hod == leave - catalog.Rules.AlarmLeadHours) Alarm(world, ctx, npc, level, nowMs);
        if (npc.ControllerId is not null)
        {
            var ledger = world.CareersLedger();
            if (hod == leave - catalog.Rules.NoticeLeadHours && catalog.Rules.NoticeLeadHours > 0)
            {
                Notify(world, ledger, catalog, nowMs, npc, "shift-soon", $"Hora do trabalho em {catalog.Rules.NoticeLeadHours} h: {level.TitleFor(npc.Sex)}, às {level.StartHour:00}:00.", 0, "go");
                world.CareersChanged();
            }

            if (catalog.Rules.FreeWillGoes && nowMs >= leaveMs && hod <= level.StartHour && CriticalNeeds.FreeWill(world, npc) && !CriticalNeeds.InCare(world, npc, nowMs) // #368: a mesma regra do NPC
                && npc.ControlledAction is null or ActionType.Idle or ActionType.Sleep && (hod >= level.StartHour || PlayerTasks.Of(world, npc) is null))
                GoOnSite(world, npc);
        }
        else if (nowMs >= leaveMs && nowMs < end && !OnPostNow(world, catalog, npc, job)) LeaveForPost(world, ctx, npc, level, hod, nowMs);

        if (nowMs >= start && nowMs < end && OnPostNow(world, catalog, npc, job))
        {
            long arrive = Math.Clamp(npc.ActionStartedAtMs, start, nowMs);
            if (npc.ControllerId is null && npc.CurrentAction == ActionType.Work && npc.ActionStartedAtMs < start) npc.SetCurrentActionAtMs(ActionType.Work, start); // #263: quem chegou antes (a ida no minuto) começa o turno na hora dele: a ação de trabalho não acaba antes do fim do horário
            double lateFraction = Math.Clamp((arrive - start) / (double)(end - start), 0, 1);
            job.PendingScore = (int)Math.Round(Performance(world, npc, def, nowMs) * (1 - lateFraction));
            job.ArriveMs = arrive;
            job.WorkEndMs = end;
            job.ShiftDay = day;
            job.AwayAppliedMs = 0;
            job.WorkedMs = 0;
            job.OnPost = true;
            MealsOut.Pack(world, ctx, npc, job, level.Breaks, nowMs); // #349: a marmita que trouxe de casa
            AccrueOnSite(world, ctx, catalog, npc, job, def, level, nowMs, nowMs);
            world.CareersChanged();
            return;
        }

        if (nowMs >= Math.Max(start + catalog.Rules.GraceHours * (long)WorldMillis.PerHour, end - WorldMillis.PerHour) && nowMs < end) Absent(world, ctx, npc, nowMs); // o posto é a duas quadras: chegar tarde é atraso (tira do desempenho); falta é não aparecer no turno
    }

    /// <summary>#285: conta o trecho desde a última passada até <paramref name="upToMs"/> se o corpo estava no posto no começo dele (os efeitos e as pausas do nível vêm junto); fora do posto o trecho não conta.</summary>
    private static void AccrueOnSite(WorldState world, TickContext ctx, CareerCatalog catalog, Npc npc, CareerJob job, CareerDef def, CareerLevel level, long upToMs, long nowMs)
    {
        long from = Math.Max(job.AwayAppliedMs, job.ArriveMs);
        if (upToMs > from)
        {
            if (job.OnPost)
            {
                job.WorkedMs += upToMs - from;
                ApplyAway(world, npc, job, level, upToMs, nowMs);
                if (def.Workshop is { } workshop) Workshop.Work(world, ctx, job, workshop, upToMs - from, nowMs); // #498: a hora no posto faz a peça da bancada
            }
            else job.AwayAppliedMs = upToMs;
        }

        job.OnPost = OnPostNow(world, catalog, npc, job);
        world.CareersChanged();
    }

    /// <summary>#285: o fim do horário do cargo no local: paga as horas contadas no posto, treina a habilidade por elas e avalia (o desempenho da chegada, na fração do turno cumprida).</summary>
    private static void SettleOnSite(WorldState world, TickContext ctx, Npc npc, CareerJob job, CareerDef def, CareerLevel level, CareerCatalog catalog, long nowMs)
    {
        var ledger = world.CareersLedger();
        double hours = job.WorkedMs / (double)WorldMillis.PerHour;
        double span = Math.Max(1, job.WorkEndMs - job.ArriveMs) / (double)WorldMillis.PerHour;
        int score = (int)Math.Round(job.PendingScore * Math.Clamp(hours / span, 0, 1));
        long gross = (long)Math.Floor(level.WagePerHour * hours);
        if (def.SkillId is { } skill && def.Performance.Practice > 0 && hours > 0) npc.GainSkill(new SkillType(skill), def.Performance.Practice * hours, 100);
        MealsOut.Unpack(world, npc, job, level.Breaks, nowMs); // #349
        job.ArriveMs = job.WorkEndMs = job.AwayAppliedMs = job.WorkedMs = 0;
        job.OnPost = false;
        job.PendingScore = 0;
        job.Score = score;
        job.Shifts++;
        job.Absences = 0;
        if (npc.ControlledAction == ActionType.Work) npc.SetControlledAction(ActionType.Idle);
        long employer = job.Employer;
        Pay(world, ctx, npc, job, gross, nowMs);
        Notify(world, ledger, catalog, nowMs, npc, "returned", $"Fim do turno ({level.TitleFor(npc.Sex)}): {hours:0.#} h no posto. Desempenho do dia: {score}%.", 0, null);
        Evaluate(world, ctx, ledger, catalog, npc, job, def, level, score, nowMs);
        LayOffIfUnpaid(world, ctx, ledger, catalog, npc, job, nowMs);
        LayOffTheNewest(world, ctx, ledger, catalog, job, nowMs);
        HomeHaulTrip.AfterShift(world, ctx, npc, employer, nowMs); // #422: quem trabalha na loja de móveis leva a peça pequena da casa na volta
        world.CareersChanged();
    }

    /// <summary>#278: a nota do humor para o turno, lida no instante (sem memória escondida: o que alimenta decisão ou é estado do mundo ou conta do momento).</summary>
    private static double MoodScoreOf(WorldState world, Npc npc, long nowMs) =>
        SocialInteractions.CatalogOf(world) is { } social ? SocialInteractions.Mood(world, social, npc, nowMs).Score : 50;

    /// <summary>#270: o turno tem vida enquanto dura: os <c>AwayEffects</c> do cargo correm hora a hora e as pausas do dado (almoço, banheiro) caem na hora delas, de <c>AwayAppliedMs</c> até
    /// <paramref name="upToMs"/> (nunca além do fim do trabalho). Sem isso, fome e bexiga afundavam oito horas e só subiam de uma vez na volta.</summary>
    public static void ApplyAway(WorldState world, Npc npc, CareerJob job, CareerLevel level, long upToMs, long nowMs)
    {
        if (job.ArriveMs <= 0) return;
        long from = Math.Max(job.AwayAppliedMs, job.ArriveMs), to = Math.Min(upToMs, job.WorkEndMs);
        if (to <= from) return;
        double hours = (to - from) / (double)WorldMillis.PerHour;
        var catalog = CatalogOf(world);
        var moodWeights = catalog?.Find(job.Career)?.AwayMood is { Count: > 0 } careerMood ? careerMood : catalog?.Rules.AwayMood; // #277: o humor muda o que o turno dá (a carreira vence a regra geral)
        double moodScore = moodWeights is { Count: > 0 } ? MoodScoreOf(world, npc, nowMs) : 50;
        foreach (var effect in level.AwayEffects)
        {
            double factor = moodWeights is not null && moodWeights.TryGetValue(effect.Need, out var weight) ? Math.Clamp(1 + weight * (moodScore - 50) / 50.0, catalog!.Rules.AwayMoodMin, catalog.Rules.AwayMoodMax) : 1;
            HomeLife.Add(world, npc, effect.Need, effect.PerHour * hours * factor, nowMs);
        }

        if (level.Breaks is { } breaks)
            foreach (var pause in breaks)
            {
                long at = job.ArriveMs + (long)(pause.AfterHours * WorldMillis.PerHour);
                if (at <= from && job.AwayAppliedMs > 0 || at > to) continue;
                WorkTalk.AtBreak(world, npc, job, at, nowMs); // #357: na pausa, o colega do mesmo posto
                foreach (var gain in pause.Gains)
                {
                    double points = gain.Need == "hunger" && gain.Amount > 0 ? MealsOut.LunchGain(world, npc, job, gain.Amount, at, nowMs) : gain.Amount; // #349: a marmita, o almoço comprado ou nada
                    if (points == 0) continue;
                    HomeLife.Add(world, npc, gain.Need, points, nowMs);
                    if (gain.Amount > 0 && npc.ExtraNeeds is not null) HomePlan.NoteServed(world, npc, gain.Need, Math.Min(at, nowMs)); // #278: a pausa do turno (o almoço do cargo) também serve a necessidade: "já almocei hoje" vale no instante da pausa
                }
            }

        job.AwayAppliedMs = to;
    }

    /// <summary>#320: desde quando a pessoa trabalha sem pausa: a última pausa do turno (as do nível do cargo, ou as do <c>plainShift</c>) que já passou, ou o começo da ação. O esforço conta daí.</summary>
    internal static long RestedAtMs(WorldState world, Npc npc, long nowMs)
    {
        long since = npc.ActionStartedAtMs;
        if (CatalogOf(world) is not { } catalog) return since;
        if (world.Careers?.JobOf(npc.Id.Value) is { } job)
        {
            if (job.ArriveMs <= 0 || Resolve(catalog, job) is not { Level.Breaks: { } breaks }) return since;
            foreach (var pause in breaks)
                if (job.ArriveMs + (long)(pause.AfterHours * WorldMillis.PerHour) is var at && at <= nowMs && at > since) since = at;
            return since;
        }

        if (catalog.Plain is { } plain)
            foreach (var pause in plain.Breaks)
                if (npc.ActionStartedAtMs + (long)(pause.AfterHours * WorldMillis.PerHour) is var at && at <= nowMs && at > since) since = at;
        return since;
    }

    /// <summary>#279: o turno comum que acaba (ou recomeça) fora da hora cheia paga o pedaço que a hora cheia não viu: quem sai do <c>Work</c> às 17:30 recebe a última meia hora e as pausas que caíram nela (a hora cheia só paga quem ainda trabalha).</summary>
    public static void ClosePlain(WorldState world, Npc npc, long nowMs)
    {
        if (CatalogOf(world)?.Plain is { } plain && world.ObjectCatalog?.Needs is not null) ApplyPlain(world, npc, plain, nowMs);
    }

    /// <summary>#279: o turno de quem trabalha sem carreira (o <c>Work</c> da rotina do motor, com empregador mas sem <see cref="CareerJob"/>) tem a vida do dado <c>Careers.plainShift</c>: hora a hora (o sistema roda na hora cheia) os
    /// <c>AwayEffects</c> da última hora de trabalho e as pausas cujo instante (a chegada ao posto + <c>AfterHours</c>) caiu nela. O turno é a ação <c>Work</c> em curso (<see cref="Npc.ActionStartedAtMs"/>); quem não a fez
    /// uma hora inteira recebe só o que fez. Só quem tem catálogo de necessidades (o sandbox) paga.</summary>
    public static void ApplyPlain(WorldState world, Npc npc, PlainShift plain, long nowMs)
    {
        if (npc.CurrentAction != ActionType.Work || npc.Employer is null || npc.ExtraNeeds is null || world.Careers?.JobOf(npc.Id.Value) is not null) return;
        long start = npc.ActionStartedAtMs, boundary = Math.Max(Math.Max(nowMs - 1, 0) / WorldMillis.PerHour * WorldMillis.PerHour, world.Careers?.PlainPaidUntil(npc.Id.Value) ?? 0), from = Math.Max(boundary, start); // a última hora cheia já paga: no instante da hora cheia, a hora inteira que acaba; fora dele, o pedaço desde a hora cheia; o que já foi pago (o fim do turno e a hora cheia no mesmo instante) não se paga de novo
        if (nowMs <= from) return;
        world.CareersLedger().SetPlainPaid(npc.Id.Value, nowMs); // só quando há o que pagar (a linha acima já saiu se o pedaço é vazio)
        world.CareersChanged();
        double hours = (nowMs - from) / (double)WorldMillis.PerHour;
        foreach (var effect in plain.AwayEffects) HomeLife.Add(world, npc, effect.Need, effect.PerHour * hours, nowMs);
        foreach (var pause in plain.Breaks)
        {
            long at = start + (long)(pause.AfterHours * WorldMillis.PerHour);
            if (at <= boundary || at > nowMs) continue;
            foreach (var gain in pause.Gains)
            {
                double points = gain.Need == "hunger" && gain.Amount > 0 ? MealsOut.LunchGain(world, npc, null, gain.Amount, at, nowMs) : gain.Amount; // #349
                if (points == 0) continue;
                HomeLife.Add(world, npc, gain.Need, points, nowMs);
                if (gain.Amount > 0) HomePlan.NoteServed(world, npc, gain.Need, Math.Min(at, nowMs)); // o almoço do turno também vale como "já almocei hoje"
            }
        }
    }

    /// <summary>#279: o próximo turno de quem trabalha sem carreira, a partir de agora, em casa: o começo do próximo trecho de <c>Work</c> da rotina (profissão e fase da vida) e a hora de sair (o começo menos a ida, a mesma do motor: horas de hora em hora, o caminho em ms no passo fino).
    /// Nulo sem <c>plainShift</c> no dado, sem emprego, com carreira, fora de casa ou já no turno. Conta pura do momento, sem memória.</summary>
    internal static (long Start, long Leave)? NextPlainShift(WorldState world, Npc npc, long nowMs)
    {
        if (CatalogOf(world)?.Plain is null || npc.Employer is null || npc.ExtraNeeds is null || world.Careers?.JobOf(npc.Id.Value) is not null) return null;
        if (npc.CurrentAction == ActionType.Work || npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == ActionType.Work || !CriticalNeeds.AtHomeNow(world, npc)) return null;
        var catalog = world.ActionCatalog;
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        var stage = world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));
        int perDay = world.Calendar.HoursPerDay;
        long hour = nowMs / WorldMillis.PerHour;
        bool post = Extraordinary.Study.StudyShift.Applies(world, npc);
        for (int k = 0; k <= perDay; k++)
        {
            long t = hour + k;
            if (t * WorldMillis.PerHour < nowMs) continue;
            if (!Works(t) || Works(t - 1)) continue;
            long startMs = t * WorldMillis.PerHour;
            return (startMs, world.FineTime ? startMs - Behavior.Decision.BehaviorDecisionSystem.CommuteLeadMs(world, npc, ActionType.Work) // #409: no passo fino a ida é o caminho real
                : startMs - Behavior.Decision.BehaviorDecisionSystem.CommuteLeadHours(world, npc, ActionType.Work) * WorldMillis.PerHour);
        }

        return null;

        bool Works(long t) => post ? Extraordinary.Study.StudyShift.Works(world, npc, t) // #1371: o posto num lugar do povo mágico
            : Behavior.Needs.RoutineBoundaries.RoutineAt(catalog, profession, stage, (int)((t + perDay) % perDay), perDay) == ActionType.Work;
    }

    /// <summary>#279: quantas horas dura o turno comum que começa em <paramref name="startMs"/> (o trecho da rotina, limitado pela duração máxima de <c>Work</c> do cenário).</summary>
    internal static double PlainShiftHours(WorldState world, Npc npc, long startMs)
    {
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        var stage = world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));
        int perDay = world.Calendar.HoursPerDay;
        int span = Behavior.Needs.RoutineBoundaries.HoursUntilChange(world.ActionCatalog, profession, stage, (int)(startMs / WorldMillis.PerHour % perDay), perDay);
        span = Extraordinary.Study.StudyShift.Until(world, npc, startMs / WorldMillis.PerHour, span);
        return Math.Min(span, ObjectUse.DurationHours(world, npc, ActionType.Work, world.ActionCatalog));
    }

    /// <summary>O fim do turno: o corpo volta à soleira de casa, o turno dá o que o nível diz (refeição, café), o desempenho conta (promoção, rebaixamento, demissão),
    /// a habilidade pratica e o empregador paga as horas trabalhadas.</summary>
    public static void Return(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog || world.Careers is not { } ledger || ledger.JobOf(npc.Id.Value) is not { ReturnMs: > 0 } job || Resolve(catalog, job) is not { } r) return;
        var (def, level) = r;
        Illness.OnShift(world, ctx, npc, job.Employer, job.ArriveMs, job.WorkEndMs, nowMs); // #321: o turno junto no mesmo empregador é contato
        double hours = Math.Max(0, job.WorkEndMs - job.ArriveMs) / (double)WorldMillis.PerHour;
        long gross = (long)Math.Floor(level.WagePerHour * hours);
        int score = job.PendingScore;
        ApplyAway(world, npc, job, level, job.WorkEndMs, nowMs); // #270: o que faltou do turno (os efeitos já vieram hora a hora)
        MealsOut.Unpack(world, npc, job, level.Breaks, nowMs); // #349
        if (def.SkillId is { } skill && def.Performance.Practice > 0) npc.GainSkill(new SkillType(skill), def.Performance.Practice * hours, 100);
        job.DepartMs = job.ArriveMs = job.WorkEndMs = job.ReturnMs = job.AwayAppliedMs = 0;
        job.PendingScore = 0;
        job.Score = score;
        job.Shifts++;
        job.Absences = 0;
        npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
        PlayerCommands.WakeNow(world, npc);
        EnterHome(world, ctx, npc);

        long net = Pay(world, ctx, npc, job, gross, nowMs);
        Notify(world, ledger, catalog, nowMs, npc, "returned", $"{(world.IsHeld(npc.Id) ? "O turno acabou no meio" : "Voltou do trabalho")}. Desempenho do dia: {score}%.", 0, null);
        Evaluate(world, ctx, ledger, catalog, npc, job, def, level, score, nowMs);
        LayOffIfUnpaid(world, ctx, ledger, catalog, npc, job, nowMs);
        LayOffTheNewest(world, ctx, ledger, catalog, job, nowMs);
        world.CareersChanged();
    }

    private static string Held(Npc npc) => Agreed(npc, "preso", "presa");

    /// <summary>#1264: a pessoa foi pega no meio do turno, do chamado ou da candidatura: acabam ali. O empregador paga as horas feitas, e o desempenho do dia é a parte do turno que ela fez; o chamado
    /// que não terminou ninguém paga. O turno no bairro (<see cref="TickOnSite"/>) já só conta a hora com o corpo no posto.</summary>
    internal static void CutAway(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.Careers is not { } ledger) return;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (ledger.SearchOf(npc.Id.Value) is { Out: true } search) CancelTrip(world, search);
        if (ledger.JobOf(npc.Id.Value) is not { } job) return;
        if (job.CallBackMs > 0)
        {
            job.CallBackMs = job.CallLabor = 0;
            world.CareersChanged();
        }

        if (job.ReturnMs <= 0) return;
        if (nowMs < job.WorkEndMs)
        {
            double span = Math.Max(1, job.WorkEndMs - job.ArriveMs);
            job.ArriveMs = Math.Min(job.ArriveMs, nowMs);
            job.WorkEndMs = nowMs;
            job.PendingScore = (int)Math.Round(job.PendingScore * Math.Clamp((nowMs - job.ArriveMs) / span, 0, 1));
        }

        job.ReturnMs = nowMs;
        Return(world, ctx, npc, nowMs);
    }

    /// <summary>#322: passou mal no turno fora do mapa (vomitou): larga o trabalho agora e volta para casa. O empregador paga só as horas feitas (a volta usa o fim do trabalho de agora); quem ainda
    /// ia a caminho dá meia-volta. Falso se a pessoa não está num turno fora do mapa que ainda corre.</summary>
    public static bool LeaveSick(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog || world.Careers?.JobOf(npc.Id.Value) is not { ReturnMs: > 0 } job || nowMs >= job.WorkEndMs || Resolve(catalog, job) is not { Def.OnSite: false }) return false;
        long commute = job.ReturnMs - job.WorkEndMs;
        if (nowMs < job.ArriveMs) { commute = nowMs - job.DepartMs; job.ArriveMs = nowMs; } // ainda a caminho: volta o que andou
        ApplyAway(world, npc, job, Resolve(catalog, job)!.Value.Level, nowMs, nowMs);
        job.WorkEndMs = nowMs;
        job.ReturnMs = nowMs + Math.Max(60_000L, commute);
        ctx.ScheduleEventAtMs(job.ReturnMs, CareerSystem.SystemName, $"r|{npc.Id.Value}|{job.ReturnMs}"); // o evento da volta antiga não bate mais com o livro e sai sem efeito
        DailyCar.Reschedule(world, ctx, npc, job.ReturnMs);
        world.CareersChanged();
        return true;
    }

    /// <summary>#316: o corpo sai de casa para uma ida fora do mapa (a loja de roupa): larga o que fazia (a conversa, o uso, a fila), sai pela porta da frente (a porta faz barulho) e fica à toa até a volta.</summary>
    internal static void LeaveHome(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (npc.BodyTask is not null || npc.UseQueue is { Count: > 0 })
        {
            if (npc.BodyTask is { Action: SocialInteractions.Action }) SocialInteractions.Stop(world, ctx, npc);
            if (ObjectUsage.Active(npc)) ObjectUsage.Stop(world, ctx, npc);
            npc.SetBodyTask(null);
            npc.SetUseQueue(null);
        }

        var home = HomeLife.HomeOf(world, npc);
        npc.ExitBuilding();
        npc.SetFine(null);
        if (home is not null && PlayerGround.DoorOf(home) is { } door)
        {
            npc.MoveTo(door.Doorstep, ctx.CurrentTick);
            Noise.AtDoor(world, ctx, home, npc.Id.Value, Noise.EventDoor, nowMs);
        }

        if (npc.IntentStatus == IntentStatus.Active) npc.InvalidateIntent();
        npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
    }

    /// <summary>#267: a volta do turno é para dentro de casa, pela porta (como o Sims: quem chega do trabalho entra sozinho), não na soleira olhando a fachada: o corpo conduzido fica
    /// na célula logo depois da porta; quem ninguém conduz entra no prédio. Casa sem posição ou sem planta deixa o corpo onde estava.</summary>
    internal static void EnterHome(WorldState world, TickContext ctx, Npc npc)
    {
        if (Crime.Seizure.Holds(world, npc)) return; // #1264: preso ou sequestrado, ninguém o põe em casa
        if (DailyCar.LeftElsewhere(world, ctx, npc)) return; // #296: veio com o carro da casa que deixou
        if (npc.Household is not { } h || world.FindHousehold(h)?.Dwelling is not { } dwelling || world.FindBuilding(dwelling) is not { Position: { } origin } home
            || PlayerGround.DoorOf(home) is not { } door) return;
        var inner = new CellCoord(door.Door.X + (door.Door.X - door.Doorstep.X), door.Door.Y + (door.Door.Y - door.Doorstep.Y));
        var cell = PlayerGround.At(world, inner) is { } spot && spot.Building.Id == home.Id ? inner : door.Door;
        npc.SetFine(null);
        npc.MoveTo(cell, ctx.CurrentTick); // também quem ninguém conduz: entrar no prédio sem sair da soleira do empregador deixava o corpo "em casa" na célula do emprego, e a próxima passada o punha na rua (playtest 14)
        if (npc.ControllerId is null) Cities.InteriorEntry.TryEnter(world, npc, home.Id, new FloorLevel(0), new CellCoord(cell.X - origin.X, cell.Y - origin.Y));
        Noise.AtDoor(world, ctx, home, npc.Id.Value, Noise.EventDoor, world.CurrentDate.TotalMilliseconds); // #283: quem chega do turno (o vigia às seis da manhã) abre a porta da casa onde alguém dorme
        Wardrobe.CameHome(world, npc); // #316: chegou na chuva: a roupa molhada pede troca (#296: de carro, não)
        DailyCar.End(world, ctx, npc);
    }

    /// <summary>#267: quem assume o corpo depois da hora do aviso também o recebe: com a janela do turno aberta e sem o aviso desta janela no livro, avisa agora.</summary>
    public static void NoticeOnTakeover(WorldState world, Npc npc, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog || world.Careers is not { } ledger || ledger.JobOf(npc.Id.Value) is not { ReturnMs: 0 } job || Resolve(catalog, job) is not { } r) return;
        if (CannotGo(world, npc, nowMs) is not null) return;
        long windowStart = DayOf(world, nowMs) * DayMs(world) + (LeaveHour(world, npc, r.Def, r.Level, job.Employer) - catalog.Rules.NoticeLeadHours) * (long)WorldMillis.PerHour;
        foreach (var n in ledger.Notices)
            if (n.Npc == npc.Id.Value && n.Kind == "shift-soon" && n.Ms >= windowStart) return;
        Notify(world, ledger, catalog, nowMs, npc, "shift-soon", $"Hora do trabalho: {r.Level.TitleFor(npc.Sex)}, às {r.Level.StartHour:00}:00.", 0, "go");
        world.CareersChanged();
    }

    /// <summary>#267: quando volta quem da casa de <paramref name="npc"/> (ele mesmo ou os outros) está no trabalho (#298: ou numa ida fora do mapa): o primeiro retorno, ou nulo se ninguém está fora.</summary>
    public static long? NextReturnMs(WorldState world, Npc npc)
    {
        if (world.Careers is not { } ledger) return null;
        long? best = null;
        foreach (var job in ledger.Jobs)
        {
            if (job.ReturnMs <= 0 || world.FindNpc(new NpcId(job.Npc)) is not { } who) continue;
            if (who.Id != npc.Id && (npc.Household is null || who.Household != npc.Household)) continue;
            if (best is null || job.ReturnMs < best) best = job.ReturnMs;
        }

        foreach (var who in HouseOf(world, npc)) // #298: a volta do mercado, do posto e da loja também (o "Pular para a volta" do corpo que saiu)
            if (ErrandOf(world, who) is { } errand && errand.BackMs > world.CurrentDate.TotalMilliseconds && (best is null || errand.BackMs < best)) best = errand.BackMs;
        return best;
    }

    /// <summary>#298: a pessoa e quem vive com ela (vivos), pela ordem da casa.</summary>
    private static IEnumerable<Npc> HouseOf(WorldState world, Npc npc)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household)
        {
            yield return npc;
            yield break;
        }

        foreach (var id in household.Members)
            if (world.FindNpc(id) is { IsAlive: true } who) yield return who;
    }

    /// <summary>Paga do caixa do empregador para a carteira; devolve o líquido. Caixa curto paga o que há e deixa o atraso nos avisos.</summary>
    private static long Pay(WorldState world, TickContext ctx, Npc npc, CareerJob job, long gross, long nowMs)
    {
        var ledger = world.Careers!;
        var catalog = CatalogOf(world)!;
        if (gross <= 0 || world.FindWorkplace(new WorkplaceId(job.Employer)) is not { } employer) return 0;
        ServiceIncome.Bill(world, ctx, catalog, job, employer, gross); // #694: a hora cumprida vira nota para o freguês de fora
        long pay = Math.Min(gross, employer.Treasury.Amount);
        if (pay < gross)
        {
            job.Unpaid++; // #423: a sequência de turnos pagos a menos (o turno pago inteiro zera)
            int left = catalog.Rules.UnpaidShiftsToLeave - job.Unpaid;
            ctx.LogEvent(WorldEventKind.WageUnpaid, $"{npc.Id.Value}|{employer.Id.Value}|{gross - pay}", sourceSystem: SourceSystem);
            Notify(world, ledger, catalog, nowMs, npc, "wage-short", $"O empregador pagou só {pay} de {gross}: caixa curto." + (left > 0 ? $" Sem caixa por mais {left} {(left == 1 ? "turno" : "turnos")}, ele dispensa." : ""), pay, null);
        }
        else job.Unpaid = 0;

        if (pay <= 0 || !employer.TryDebitTreasury(new Money(pay)).IsSuccess) return 0;
        long tax = world.EconomyRules.WageTaxRate > 0 && world.FindCity(employer.City) is { } city ? (long)Math.Floor(pay * world.EconomyRules.WageTaxRate) : 0;
        if (tax > 0)
        {
            world.FindCity(employer.City)!.CreditTreasury(new Money(tax));
            world.RecordTreasury(employer.City, ctx.CurrentTick, revenue: tax, spending: 0);
        }

        npc.CreditWallet(new Money(pay - tax));
        job.Earned += pay - tax;
        Notify(world, ledger, catalog, nowMs, npc, "paid", $"+{pay - tax} salário", pay - tax, null);
        LivingWorld.Simulation.Objects.Shortfall.OnIncome(world, npc, nowMs); // #360: o salário paga o fiado e o que pediu emprestado no aperto
        return pay - tax;
    }

    /// <summary>Promoção, rebaixamento e demissão pelo desempenho do turno (e pela falta), como o nível diz.</summary>
    private static void Evaluate(WorldState world, TickContext ctx, CareerLedger ledger, CareerCatalog catalog, Npc npc, CareerJob job, CareerDef def, CareerLevel level, int score, long nowMs)
    {
        if (score >= level.PromoteAt) { job.Good++; job.Bad = 0; }
        else if (score < level.DemoteBelow) { job.Bad++; job.Good = 0; }
        else { job.Good = 0; job.Bad = 0; }

        double skill = def.SkillId is { } sid ? npc.Skills.Get(new SkillType(sid)) : 0;
        if (job.Good >= level.PromoteAfter && job.Level + 1 < def.Levels.Count && skill >= def.Levels[job.Level + 1].MinSkill)
        {
            job.Level++;
            job.Good = job.Bad = 0;
            var next = def.Levels[job.Level];
            Notify(world, ledger, catalog, nowMs, npc, "promoted", $"Promoção! Agora: {next.TitleFor(npc.Sex)}, {next.WagePerHour} por hora.", next.WagePerHour, null);
        }
        else if (job.Bad >= level.DemoteAfter)
        {
            job.Good = job.Bad = 0;
            if (job.Level > 0)
            {
                job.Level--;
                var prev = def.Levels[job.Level];
                Notify(world, ledger, catalog, nowMs, npc, "demoted", $"{Agreed(npc, "Rebaixado", "Rebaixada")} a {prev.TitleFor(npc.Sex)} pelo desempenho.", prev.WagePerHour, null);
            }
            else Fire(world, ctx, ledger, catalog, npc, job, $"{Agreed(npc, "Demitido", "Demitida")} pelo desempenho.", nowMs);
        }
    }

    /// <summary>#423: o empregador sem caixa que já pagou a menos <c>unpaidShiftsToLeave</c> turnos seguidos dispensa quem trabalha (o caixa curto não vira trabalho sem salário por semanas); a pessoa
    /// fica sem emprego e procura outro pelo caminho de sempre (o jornal, a procura ociosa). A vaga só volta a abrir com o caixa que paga três turnos (<see cref="Vacancies"/>).</summary>
    private static void LayOffIfUnpaid(WorldState world, TickContext ctx, CareerLedger ledger, CareerCatalog catalog, Npc npc, CareerJob job, long nowMs)
    {
        int limit = catalog.Rules.UnpaidShiftsToLeave;
        if (limit <= 0 || job.Unpaid < limit || ledger.JobOf(npc.Id.Value) != job) return;
        Fire(world, ctx, ledger, catalog, npc, job, $"{Agreed(npc, "Dispensado", "Dispensada")}: o empregador não tem caixa para o salário ({job.Unpaid} turnos pagos a menos).", nowMs, "laid-off");
    }

    /// <summary>#694: a folha de uma semana do empregador, pelo salário, as horas e os dias do nível de cada um.</summary>
    internal static long WeeklyWages(CareerLedger ledger, CareerCatalog catalog, long employer)
    {
        long sum = 0;
        foreach (var job in ledger.Jobs)
            if (job.Employer == employer && Resolve(catalog, job) is { } r) sum += WeeklyWage(r.Level);
        return sum;
    }

    /// <summary>#1426: a folha de um dia deste lugar, pelos cargos do livro; zero sem cargos.</summary>
    internal static double DayPayOf(WorldState world, Workplace shop) =>
        world.Careers is { } ledger && CatalogOf(world) is { } catalog ? WeeklyWages(ledger, catalog, shop.Id.Value) / (double)Math.Max(1, catalog.Rules.WeekDays) : 0;

    /// <summary>#1426: o que esta pessoa ganha por dia nos cargos dela; zero sem cargo.</summary>
    internal static double OwnDayPay(WorldState world, Npc npc)
    {
        if (world.Careers is not { } ledger || CatalogOf(world) is not { } catalog) return 0;
        double week = 0;
        foreach (var job in ledger.Jobs)
            if (job.Npc == npc.Id.Value && Resolve(catalog, job) is { } r) week += WeeklyWage(r.Level);
        return week / Math.Max(1, catalog.Rules.WeekDays);
    }

    /// <summary>#1426: o que um emprego comum paga por dia nesta cidade, na média dos cargos do livro; zero sem cargos.</summary>
    internal static double CommonDayPay(WorldState world, CityId? city)
    {
        if (world.Careers is not { } ledger || CatalogOf(world) is not { } catalog) return 0;
        double sum = 0;
        int jobs = 0;
        foreach (var job in ledger.Jobs)
            if (world.FindWorkplace(new WorkplaceId(job.Employer))?.City == city && Resolve(catalog, job) is { } r) (sum, jobs) = (sum + WeeklyWage(r.Level), jobs + 1);
        return jobs == 0 ? 0 : sum / jobs / Math.Max(1, catalog.Rules.WeekDays);
    }

    /// <summary>#694: o posto com encomenda de fora traz a moeda do próprio salário (o preço da peça cobre as horas): abre com o caixa de duas semanas dele, não com a folga da folha inteira, e só sai quando o caixa não paga a semana seguinte. Sem isto a loja sem caixa não chamava
    /// de volta quem a tiraria do buraco.</summary>
    private static bool EarnsItsWage(CareerDef def) => def.Workshop?.Orders is not null;

    private static long WeeklyWage(CareerLevel level) => (long)level.WagePerHour * level.Hours * level.Days.Count;

    /// <summary>#694: o caixa que o empregador guarda para uma folha semanal de <paramref name="weekly"/> (<c>cashReserveDays</c>).</summary>
    private static long CashReserve(CareerCatalog catalog, long weekly) => weekly * catalog.Rules.CashReserveDays / Math.Max(1, catalog.Rules.WeekDays);

    /// <summary>#1504: quatro semanas dos turnos de quem tem cargo aqui: a parte do caixa que já tem dono.</summary>
    internal static long MonthOfWages(WorldState world, Workplace shop) =>
        world.Careers is { } ledger && CatalogOf(world) is { } catalog ? 4 * WeeklyWages(ledger, catalog, shop.Id.Value) : 0;

    /// <summary>#694: o que a loja não gasta com o fornecedor: o salário de duas semanas do posto que paga o próprio salário, o mesmo caixa que a deixa contratá-lo. Sem isto a loja punha a última moeda em
    /// estoque, ficava sem quem fizesse as encomendas e não saía do zero.</summary>
    internal static long WorkingCash(WorldState world, Workplace shop)
    {
        if (CatalogOf(world) is not { Rules.CashReserveDays: > 0 } catalog) return 0;
        long keep = 0;
        foreach (var def in catalog.Careers)
            if (def.EmployerType == shop.LocationType.Id && EarnsItsWage(def)) keep += 2 * WeeklyWage(def.Levels[0]);
        return keep;
    }

    /// <summary>#694: com o caixa abaixo da metade da folga da folha (<c>cashReserveDays</c>), no fim de um turno o empregador dispensa quem entrou por último, um por vez e nunca no meio do turno dele: a folha
    /// cai antes de a reposição do estoque ficar sem moeda. O último assalariado, e o posto que paga o próprio salário, só saem quando o caixa não paga a semana seguinte; quem não custa salário não conta.</summary>
    private static void LayOffTheNewest(WorldState world, TickContext ctx, CareerLedger ledger, CareerCatalog catalog, CareerJob job, long nowMs)
    {
        if (catalog.Rules.CashReserveDays <= 0 || world.FindWorkplace(new WorkplaceId(job.Employer)) is not { } shop
            || shop.Treasury.Amount >= CashReserve(catalog, WeeklyWages(ledger, catalog, job.Employer)) / 2) return;
        CareerJob? last = null;
        bool pays = false;
        long wage = 0;
        int waged = 0; // os assalariados que não trazem o próprio salário: saem antes
        foreach (var other in ledger.Jobs)
        {
            if (other.Employer != job.Employer || Resolve(catalog, other) is not { } r || WeeklyWage(r.Level) is not (> 0 and var weekly)) continue;
            bool own = EarnsItsWage(r.Def);
            if (!own) waged++;
            if (last is not null && (own != pays ? own : (other.HiredMs ?? 0, other.Npc).CompareTo((last.HiredMs ?? 0, last.Npc)) < 0)) continue;
            (last, pays, wage) = (other, own, weekly);
        }

        if (last is null || waged <= 1 && shop.Treasury.Amount >= wage || last.OnPost || last.ArriveMs > 0 || last.ReturnMs > 0 || world.FindNpc(new NpcId(last.Npc)) is not { } npc) return;
        Fire(world, ctx, ledger, catalog, npc, last, $"{Agreed(npc, "Dispensado", "Dispensada")}: o caixa do empregador não segura a folha{(waged > 1 ? ", e saiu quem entrou por último" : "")}.", nowMs, "laid-off");
    }

    private static void Fire(WorldState world, TickContext ctx, CareerLedger ledger, CareerCatalog catalog, Npc npc, CareerJob job, string text, long nowMs, string kind = "fired")
    {
        ledger.RemoveJob(npc.Id.Value);
        if (catalog.Find(job.Career) is { OnSite: true } && npc.Employer is { } employer && employer.Value == job.Employer) // #285: demitido do posto no local, sai da equipe do prédio
        {
            world.FindWorkplace(employer)?.Fire(npc.Id);
            npc.Fire();
            if (npc.ControlledAction == ActionType.Work) npc.SetControlledAction(ActionType.Idle);
        }

        Notify(world, ledger, catalog, nowMs, npc, kind, text, 0, null);
        ctx.LogEvent(WorldEventKind.Fired, $"{npc.Id.Value}|{job.Employer}", sourceSystem: SourceSystem);
    }

    /// <summary>#148: quem parte da cidade larga o cargo: o turno em curso acaba ali, pago pelas horas feitas, e a vaga abre.</summary>
    internal static void Quit(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.Careers is not { } ledger || ledger.JobOf(npc.Id.Value) is null) return;
        CutAway(world, ctx, npc);
        ledger.RemoveJob(npc.Id.Value);
        world.CareersChanged();
    }

    /// <summary>#694: a pena de prisão tira o cargo no dia, como tira o emprego comum. Sem isto quem foi preso seguia empregado até a terceira falta, e a casa contava com o salário.</summary>
    internal static void Jailed(WorldState world, TickContext ctx, Npc npc)
    {
        if (CatalogOf(world) is not { } catalog || world.Careers is not { } ledger || ledger.JobOf(npc.Id.Value) is not { } job) return;
        Fire(world, ctx, ledger, catalog, npc, job, $"{Agreed(npc, "Demitido", "Demitida")}: {Agreed(npc, "condenado", "condenada")} à prisão.", world.CurrentDate.TotalMilliseconds);
        world.CareersChanged();
    }

    /// <summary>#694: o salário de um mês do cargo de carreira; 0 sem cargo.</summary>
    internal static long MonthlyOf(WorldState world, Npc npc) =>
        CatalogOf(world) is { } catalog && world.Careers?.JobOf(npc.Id.Value) is { } job && Resolve(catalog, job) is { } r
            ? (long)Math.Round(WeeklyWage(r.Level) * world.Calendar.DaysPerMonth / (double)Math.Max(1, catalog.Rules.WeekDays)) : 0;

    /// <summary>A falta do dia: o corpo não saiu a tempo. Desempenho zero conta como turno ruim; faltas seguidas demitem.</summary>
    public static void Absent(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog || world.Careers is not { } ledger || ledger.JobOf(npc.Id.Value) is not { ReturnMs: 0 } job || Resolve(catalog, job) is not { } r) return;
        job.ShiftDay = DayOf(world, nowMs);
        job.Absences++;
        job.Score = 0;
        if (job.Absences >= catalog.Rules.AbsencesToFire)
        {
            Fire(world, ctx, ledger, catalog, npc, job, $"{Agreed(npc, "Demitido", "Demitida")}: {job.Absences} faltas seguidas.", nowMs);
        }
        else
        {
            Notify(world, ledger, catalog, nowMs, npc, "absent", $"Faltou ao trabalho: {npc.GivenName} perdeu o turno de hoje{(world.IsHeld(npc.Id) ? $", {Held(npc)}" : "")} ({job.Absences} de {catalog.Rules.AbsencesToFire}). Sem pagamento; com {catalog.Rules.AbsencesToFire} faltas seguidas, a demissão.", 0, null);
            Evaluate(world, ctx, ledger, catalog, npc, job, r.Def, r.Level, 0, nowMs);
        }

        world.CareersChanged();
    }

    /// <summary>Desempenho (0–100) como a pessoa está: a média ponderada do nível das necessidades que a carreira cita e da habilidade (pesos do dado).</summary>
    public static double Performance(WorldState world, Npc npc, CareerDef def, long nowMs)
    {
        double sum = 0, weights = 0;
        foreach (var (need, weight) in def.Performance.Needs.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (weight <= 0) continue;
            sum += weight * (HomeLife.Value(world, npc, need, nowMs) ?? 50);
            weights += weight;
        }

        if (def.SkillId is { } skill && def.Performance.Skill > 0)
        {
            sum += def.Performance.Skill * Math.Clamp(npc.Skills.Get(new SkillType(skill)), 0, 100);
            weights += def.Performance.Skill;
        }

        if (def.Performance.Mood > 0) // #263: o humor pesa no turno (dado): quem sai de casa triste ou brigado rende menos; a promoção e a demissão leem esta nota
        {
            sum += def.Performance.Mood * Math.Clamp(MoodScoreOf(world, npc, nowMs), 0, 100);
            weights += def.Performance.Mood;
        }

        return (weights > 0 ? Math.Clamp(sum / weights, 0, 100) : 50) * BodySymptoms.WorkFactor(world, npc, nowMs); // #320: a fraqueza e a dor rendem menos
    }

    /// <summary>#320: o sintoma que faz faltar (<c>skipShiftAbove</c>, dado): a pessoa liga avisando e não vai hoje. O turno de hoje fica dado como resolvido (nem a saída nem a falta correm), sem pagamento e sem contar
    /// como falta sem aviso (as faltas seguidas que demitem). Verdadeiro se avisou agora.</summary>
    public static bool CallInSick(WorldState world, Npc npc, long nowMs, TickContext? ctx = null)
    {
        if (CatalogOf(world) is not { } catalog || world.Careers is not { } ledger || ledger.JobOf(npc.Id.Value) is not { ReturnMs: 0, ArriveMs: 0 } job) return false;
        if (PregnancyBody.OnLeave(world, npc, nowMs, out double leavePay, out bool firstDay)) // #323: a licença perto do parto (dado): não vai mais, avisa no primeiro dia e o dia é pago pela fração do dado
        {
            job.ShiftDay = DayOf(world, nowMs);
            if (firstDay && PregnancyBody.LeaveText(world, npc) is { } leaveText) Notify(world, ledger, catalog, nowMs, npc, "leave", leaveText, 0, null);
            if (leavePay > 0 && ctx is not null && Resolve(catalog, job) is { } paid) Pay(world, ctx, npc, job, (long)Math.Floor(paid.Level.WagePerHour * paid.Level.Hours * leavePay), nowMs);
            world.CareersChanged();
            return true;
        }

        if (world.IsHeld(npc.Id) || !BodySymptoms.SkipsShift(world, npc, nowMs)) return false; // #1264: da cela ninguém avisa que está doente: é falta
        job.ShiftDay = DayOf(world, nowMs);
        double share = Illness.SickPay(world, npc, nowMs, out bool note); // #321: o dia de quem avisou é pago pela fração do dado (com atestado do médico, sem atestado)
        string text = (note ? Illness.SickNoteText(world) : null) ?? BodySymptoms.RulesOf(world)?.Texts?.GetValueOrDefault("sickCall") ?? "{who} avisou o trabalho: está doente e não vai hoje.";
        Notify(world, ledger, catalog, nowMs, npc, "sick-call", text.Replace("{who}", npc.GivenName), 0, null);
        if (share > 0 && ctx is not null && Resolve(catalog, job) is { } r) Pay(world, ctx, npc, job, (long)Math.Floor(r.Level.WagePerHour * r.Level.Hours * share), nowMs);
        world.CareersChanged();
        return true;
    }

    // ---- procurar emprego ---------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>A pessoa está na idade de trabalhar (<c>Careers.rules.minWorkAgeYears</c>..<c>maxWorkAgeYears</c>)? Uma regra só: a procura ociosa, o passatempo do jornal, as vagas e a candidatura leem a mesma.</summary>
    public static bool WorkingAge(WorldState world, CareerCatalog catalog, Npc npc)
    {
        int age = npc.AgeYears(world.CurrentDate);
        return age >= catalog.Rules.MinWorkAgeYears && age <= catalog.Rules.MaxWorkAgeYears;
    }

    public static bool WorkingAge(WorldState world, Npc npc) => CatalogOf(world) is { } catalog && WorkingAge(world, catalog, npc);

    /// <param name="Short">#1426: a parte do quadro que falta (0 a 1) na carreira que abre com mais de uma pessoa no local.</param>
    public sealed record Vacancy(CareerDef Career, Workplace Employer, int Free, CareerLevel Entry, double Chance, double Short = 0);

    /// <summary>As vagas reais do mundo para a pessoa: empregadores vivos (com caixa para pagar o turno) do tipo que a carreira pede e com lugar livre no livro.</summary>
    public static IReadOnlyList<Vacancy> Vacancies(WorldState world, Npc npc)
    {
        var list = new List<Vacancy>();
        if (CatalogOf(world) is not { } catalog || npc.Household is null || !WorkingAge(world, catalog, npc)) return list; // quem não está na idade de trabalhar (dado) não tem vaga: nem procura, nem se candidata, nem é chamado
        var ledger = world.Careers;
        foreach (var def in catalog.Careers)
        {
            var entry = def.Levels[0];
            foreach (var workplace in world.Workplaces.OrderBy(w => w.Id.Value))
            {
                if (workplace.Closed || workplace.LocationType.Id != def.EmployerType) continue;
                int used = ledger is null ? 0 : ledger.Jobs.Count(j => j.Employer == workplace.Id.Value);
                if (used >= workplace.MaxVacancies || workplace.Treasury.Amount < entry.WagePerHour * entry.Hours * 3) continue;
                if (catalog.Rules.CashReserveDays > 0 && workplace.Treasury.Amount < (EarnsItsWage(def) ? 2 * WeeklyWage(entry) : CashReserve(catalog, WeeklyWage(entry) + (ledger is null ? 0 : WeeklyWages(ledger, catalog, workplace.Id.Value))))) continue; // #694: o caixa segura a folha com mais um
                int posts = def.OnSite ? ledger?.PostsAt(workplace.Id.Value, def.Id) ?? 1 : int.MaxValue; // #285: o posto no local é de uma pessoa (o comerciante do mercado); #1426: ou da equipe com que ele abriu
                int taken = def.OnSite && ledger is not null ? ledger.Jobs.Count(j => j.Employer == workplace.Id.Value && j.Career == def.Id) : 0;
                bool roster = def.OnSite && ledger?.Posts is not null;
                if (taken >= posts) continue; // ocupado, não é vaga
                if (def.Posts > 0 && ledger is not null && ledger.Jobs.Count(j => j.Employer == workplace.Id.Value && j.Career == def.Id) >= def.Posts) continue; // #1367
                double skill = def.SkillId is { } sid ? npc.Skills.Get(new SkillType(sid)) : 0;
                if (skill < entry.MinSkill) continue;
                list.Add(new Vacancy(def, workplace, roster ? Math.Min(workplace.MaxVacancies - used, posts - taken) : workplace.MaxVacancies - used, entry, Math.Clamp(def.Search.BaseChance + def.Search.PerSkill * skill, 0, 1), roster ? 1 - taken / (double)posts : 0));
            }
        }

        return list;
    }

    /// <summary>O fim do uso de procurar emprego (jornal, computador): lista as vagas do mundo e vale por <c>searchValidHours</c>.</summary>
    public static void Search(WorldState world, Npc npc, long nowMs, bool notify = true)
    {
        if (CatalogOf(world) is not { } catalog) return;
        var ledger = world.CareersLedger();
        var before = ledger.SearchOf(npc.Id.Value); // #279: reler o jornal não apaga a candidatura que já está a caminho
        ledger.Searches.RemoveAll(s => s.Npc == npc.Id.Value);
        ledger.AddSearch(new JobSearched { Npc = npc.Id.Value, AtMs = nowMs, PendingCareer = before?.PendingCareer, PendingEmployer = before?.PendingEmployer ?? 0, InterviewAtMs = before?.InterviewAtMs ?? 0, LeaveMs = before?.LeaveMs ?? 0, BackMs = before?.BackMs ?? 0, Out = before?.Out ?? false }); // reler o jornal no meio da viagem não a apaga
        var found = Vacancies(world, npc);
        string text = ledger.JobOf(npc.Id.Value) is not null ? "Você já tem emprego; as vagas ficam para consulta."
            : found.Count == 0 ? "Nenhuma vaga aberta agora."
            : $"{found.Count} {(found.Count == 1 ? "vaga" : "vagas")}: {string.Join("; ", found.Select(v => $"{v.Entry.TitleFor(npc.Sex)} ({v.Career.Name}, {v.Entry.WagePerHour}/h)"))}. Candidate-se pela roda do E: o corpo vai até o empregador.";
        if (notify) Notify(world, ledger, catalog, nowMs, npc, "search", text, found.Count, null); // #455: quem soube da vaga numa conversa não recebe o aviso do jornal
        world.CareersChanged();
    }

    public static bool SearchIsValid(WorldState world, CareerCatalog catalog, Npc npc, long nowMs) =>
        world.Careers?.SearchOf(npc.Id.Value) is { } s && nowMs - s.AtMs <= catalog.Rules.SearchValidHours * (long)WorldMillis.PerHour;

    /// <summary>#279 (P1-a): a vaga que a pessoa escolhe entre as abertas, pelo que importa a ela: o ganho esperado por dia (salário × horas do turno × a chance que a habilidade dá) dividido por 1 + <c>pickCommuteWeight</c> × horas de ida
    /// (a distância até o empregador). Empate: a turma a que falta mais gente do quadro (#1426: a noite dos bombeiros paga o mesmo que o dia); depois, o empregador de menor id. Nulo sem vaga.</summary>
    public static Vacancy? BestVacancy(WorldState world, Npc npc, IReadOnlyList<Vacancy> list)
    {
        if (CatalogOf(world) is not { } catalog) return null;
        // #1367 (custo): a ida em linha reta dá o melhor que a vaga pode valer. Começa pela mais promissora e para quando nenhuma das que faltam ganha: o caminho até a cidade vizinha quase nunca se traça
        var door = npc.Household is { } h && world.FindHousehold(h)?.Dwelling is { } dwelling && world.FindBuilding(dwelling) is { } home ? PlayerGround.DoorOf(home)?.Doorstep : null;
        Span<double> most = list.Count <= 128 ? stackalloc double[list.Count] : new double[list.Count];
        for (int i = 0; i < most.Length; i++) most[i] = Worth(list[i], CommuteFloorMs(world, list[i], door));

        int best = -1;
        double bestScore = double.MinValue;
        while (true)
        {
            int next = -1;
            for (int i = 0; i < most.Length; i++) if (!double.IsNaN(most[i]) && (next < 0 || most[i] > most[next])) next = i;
            if (next < 0 || most[next] < bestScore) break;
            most[next] = double.NaN;
            double score = Worth(list[next], CommuteMsOf(world, npc, list[next].Career, list[next].Employer.Id.Value));
            if (score > bestScore || score == bestScore && (list[next].Short, -next).CompareTo((list[best].Short, -best)) > 0) (best, bestScore) = (next, score); // no empate, a casa mais desfalcada (#1426) e, depois, a primeira da lista
        }

        return best < 0 ? null : list[best];

        double Worth(Vacancy v, long commuteMs) => v.Entry.WagePerHour * v.Entry.Hours * v.Chance / (1 + catalog.Rules.PickCommuteWeight * (commuteMs / (double)WorldMillis.PerHour));
    }

    /// <summary>O menos que <see cref="CommuteMsOf"/> pode dar: a linha reta entre as soleiras ou, se menor, o tempo do cargo, que vale quando não há rota.</summary>
    private static long CommuteFloorMs(WorldState world, Vacancy v, CellCoord? from)
    {
        if (from is not { } at || v.Employer.Building is not { } id || world.FindBuilding(id) is not { } work || PlayerGround.DoorOf(work) is not { } door) return 0;
        int cells = Math.Max(Math.Abs(door.Doorstep.X - at.X), Math.Abs(door.Doorstep.Y - at.Y));
        return Math.Min(v.Career.CommuteMin * 60_000L, (long)(Math.Max(0, cells - 1) * world.Players.CellM / Math.Max(0.3, world.Players.WalkMps) * 1000));
    }

    /// <summary>#281: o lugar do tipo <paramref name="locationType"/> atende em <paramref name="atMs"/>? Cada tipo tem o seu horário e os seus dias (<c>Careers.places</c>); sem horário no dado, está sempre aberto. O horário que atravessa a meia-noite
    /// (fecha antes de abrir) pertence ao dia em que abriu.</summary>
    public static bool PlaceIsOpen(WorldState world, CareerCatalog catalog, int locationType, long atMs)
    {
        if (catalog.PlaceOf(locationType) is not { } place) return true;
        int hour = HourOfDay(world, atMs);
        bool wraps = place.CloseHour < place.OpenHour;
        bool inside = wraps ? hour >= place.OpenHour || hour < place.CloseHour : hour >= place.OpenHour && hour < place.CloseHour;
        if (!inside) return false;
        long day = DayOf(world, atMs) - (wraps && hour < place.CloseHour ? 1 : 0);
        return place.Days is null || place.Days.Contains(world.Calendar.WeekdayOf(day));
    }

    /// <summary>#281: o primeiro instante a partir de <paramref name="atMs"/> em que o lugar do tipo atende (o próprio, se já atende). Procura até duas semanas de dias; sem dias que sirvam, devolve o instante dado.</summary>
    public static long NextOpenMs(WorldState world, CareerCatalog catalog, int locationType, long atMs)
    {
        if (PlaceIsOpen(world, catalog, locationType, atMs) || catalog.PlaceOf(locationType) is not { } place) return atMs;
        long first = DayOf(world, atMs);
        for (long d = first; d <= first + 2L * world.Calendar.DaysPerWeek; d++)
        {
            long opens = d * DayMs(world) + place.OpenHour * (long)WorldMillis.PerHour;
            if (opens >= atMs && PlaceIsOpen(world, catalog, locationType, opens)) return opens;
        }

        return atMs;
    }

    /// <summary>#279 (P1-a): quem decide sozinho (passatempo, procura ociosa) se candidata pelo MESMO caminho do jogador. Se o cenário pede estar no empregador (<c>applyAtEmployer</c>) o corpo conduzido anda até lá
    /// (<see cref="BeginApply"/>) e o que ninguém conduz leva o mesmo tempo de ida (<see cref="CommuteMsOf"/>) e só é atendido no horário do empregador: a entrevista fica marcada para o primeiro instante depois da ida em que ele atende
    /// (<see cref="RunInterview"/>). Sem a regra, a candidatura corre na hora.</summary>
    public static void Pursue(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog || world.Careers?.JobOf(npc.Id.Value) is not null || BestVacancy(world, npc, Vacancies(world, npc)) is not { } vacancy) return;
        var rules = catalog.Rules;
        if (!rules.ApplyAtEmployer) { Apply(world, npc, vacancy.Career.Id, vacancy.Employer.Id.Value, nowMs); return; }
        if (npc.ControllerId is not null) { BeginApply(world, ctx, npc, vacancy.Career.Id, vacancy.Employer.Id.Value, nowMs); return; }
        if (world.Careers?.SearchOf(npc.Id.Value) is not { } search || search.InterviewAtMs > 0 || npc.CurrentAction == ActionType.Sleep) return;
        long commute = CommuteMsOf(world, npc, vacancy.Career, vacancy.Employer.Id.Value);
        long at = nowMs + commute;
        at = NextOpenMs(world, catalog, vacancy.Career.EmployerType, at); // #281: o horário é do lugar (o empregador desta vaga), não um só para todos

        search.PendingCareer = vacancy.Career.Id;
        search.PendingEmployer = vacancy.Employer.Id.Value;
        search.InterviewAtMs = at;
        search.LeaveMs = Math.Max(nowMs, at - commute); // o corpo sai a tempo de chegar na hora (a mesma ida do turno) e volta pelo mesmo caminho
        search.BackMs = at + commute;
        ctx.ScheduleEventAtMs(search.LeaveMs, CareerSystem.SystemName, $"a|{npc.Id.Value}|{search.LeaveMs}");
        ctx.ScheduleEventAtMs(at, CareerSystem.SystemName, $"i|{npc.Id.Value}|{at}");
        ctx.ScheduleEventAtMs(search.BackMs, CareerSystem.SystemName, $"b|{npc.Id.Value}|{search.BackMs}");
        world.CareersChanged();
    }

    /// <summary>#279 (15c): chegou a hora de ir à candidatura: o corpo que ninguém conduz para o que fazia, sai de casa e fica no empregador (fora do mapa) até a volta. Quem dorme, foi para o turno ou já tem emprego perde a vez.</summary>
    internal static void LeaveToApply(WorldState world, TickContext ctx, Npc npc, long leaveMs)
    {
        if (world.Careers?.SearchOf(npc.Id.Value) is not { PendingCareer: not null } search || search.LeaveMs != leaveMs || search.Out) return;
        if (npc.ControllerId is not null || npc.CurrentAction == ActionType.Sleep || Crime.Seizure.Holds(world, npc) || PossessionTreatment.Busy(npc) || IsAway(world, npc) || world.Careers.JobOf(npc.Id.Value) is not null || world.FindWorkplace(new WorkplaceId(search.PendingEmployer)) is not { } employer)
        {
            CancelTrip(world, search);
            return;
        }

        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (npc.BodyTask is not null || npc.UseQueue is { Count: > 0 })
        {
            if (npc.BodyTask is { Action: SocialInteractions.Action }) SocialInteractions.Stop(world, ctx, npc);
            if (ObjectUsage.Active(npc)) ObjectUsage.Stop(world, ctx, npc);
            npc.SetBodyTask(null);
            npc.SetUseQueue(null);
        }

        Wardrobe.Door(world, npc, nowMs, offMap: true); // #361: no frio, o agasalho por cima (na entrevista fica no cabide)
        npc.ExitBuilding();
        npc.SetFine(null);
        npc.MoveTo(ApplyCell(world, employer), ctx.CurrentTick);
        npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
        search.Out = true;
        world.CareersChanged();
    }

    /// <summary>A hora marcada: com o corpo no empregador a entrevista corre (<see cref="RunInterview"/>); a volta marcada traz o corpo para casa.</summary>
    internal static void TripEvent(WorldState world, TickContext ctx, Npc npc, string kind, long atMs)
    {
        if (world.Careers?.SearchOf(npc.Id.Value) is not { } search) return;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (kind == "i" && search.InterviewAtMs == atMs)
        {
            RunInterview(world, search, nowMs); // a viagem sobrevive à candidatura (RunInterview a guarda)
        }
        else if (kind == "b" && search.BackMs == atMs)
        {
            bool wasOut = search.Out;
            search.LeaveMs = search.BackMs = 0;
            search.Out = false;
            if (search.PendingCareer is null && search.InterviewAtMs == 0 && search.AtMs == 0) world.Careers.Searches.Remove(search); // o resto da viagem (sem busca nem candidatura) não fica no livro
            world.CareersChanged();
            if (!wasOut || world.Careers.JobOf(npc.Id.Value) is { ReturnMs: > 0 }) return; // contratado, o turno já o levou: a volta não o põe em casa no meio dele
            npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
            PlayerCommands.WakeNow(world, npc);
            EnterHome(world, ctx, npc);
        }
    }

    private static void CancelTrip(WorldState world, JobSearched search)
    {
        search.PendingCareer = null;
        search.PendingEmployer = 0;
        search.InterviewAtMs = 0;
        search.LeaveMs = search.BackMs = 0;
        search.Out = false;
        world.CareersChanged();
    }

    /// <summary>Candidata-se à vaga: a chance (base + habilidade) é sorteada pelo RNG semeado do mundo; contratado entra no nível de entrada. Devolve se foi contratado e o texto (o motivo, se não).</summary>
    public static Result<(bool Hired, string Note)> Apply(WorldState world, Npc npc, string careerId, long workplaceId, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog) return Result<(bool, string)>.Fail($"{PlayerCommands.Conflict} sem carreiras neste mundo");
        if (world.Careers?.JobOf(npc.Id.Value) is not null) return Result<(bool, string)>.Fail($"{PlayerCommands.Conflict} candidatura: você já tem emprego");
        if (!SearchIsValid(world, catalog, npc, nowMs)) return Result<(bool, string)>.Fail($"{PlayerCommands.Conflict} candidatura: procure as vagas antes (jornal ou computador)");
        var vacancy = Vacancies(world, npc).FirstOrDefault(v => v.Career.Id == careerId && v.Employer.Id.Value == workplaceId);
        if (vacancy is null) return Result<(bool, string)>.Fail($"{PlayerCommands.Conflict} candidatura: a vaga não existe mais");
        var ledger = world.CareersLedger();
        ledger.Searches.RemoveAll(s => s.Npc == npc.Id.Value);
        double chance = vacancy.Chance * LivingWorld.Simulation.Objects.Wardrobe.InterviewFactor(world, npc, nowMs); // #316: a roupa suja ou surrada pesa na entrevista
        bool lucky = world.Rng.OneShot($"job-{npc.Id.Value}-{careerId}-{nowMs}").NextDouble() < chance;
        if (!lucky)
        {
            string no = $"Não foi dessa vez: {vacancy.Entry.TitleFor(npc.Sex)} escolheu outra pessoa (sua chance era de {(int)Math.Round(chance * 100)}%).";
            Notify(world, ledger, catalog, nowMs, npc, "rejected", no, 0, null);
            world.CareersChanged();
            return Result<(bool, string)>.Ok((false, no));
        }

        var hired = Hire(world, npc, careerId, 0, vacancy.Employer, nowMs, announce: true);
        return hired.IsSuccess ? Result<(bool, string)>.Ok((true, $"{Agreed(npc, "Contratado", "Contratada")}: {vacancy.Entry.TitleFor(npc.Sex)}.")) : Result<(bool, string)>.Fail($"{PlayerCommands.Conflict} candidatura: {hired.Error}");
    }

    // ---- candidatura guiada (#268) -----------------------------------------------------------------------------------------------------------------------------------

    /// <summary>A célula onde se candidata: a soleira do prédio do empregador (ou o ponto do local, sem prédio).</summary>
    private static CellCoord ApplyCell(WorldState world, Workplace employer) =>
        employer.Building is { } id && world.FindBuilding(id) is { } place && PlayerGround.DoorOf(place) is { } door ? door.Doorstep : employer.Location;

    /// <summary>#268: o jogador pede a candidatura. O motor valida (busca válida, vaga viva) e, se o cenário pede estar no empregador e o corpo está longe, põe o corpo a caminho
    /// (o mesmo "ir até" do jogo) com a candidatura guardada: ao chegar, ela corre (<see cref="OnArrived"/>). Já lá, a candidatura corre agora: contratado, recusado com o motivo ou, fora do
    /// atendimento, entrevista marcada para a próxima abertura. Devolve o desfecho (<c>done</c>, <c>refused</c>, <c>going</c>, <c>later</c>) e o texto.</summary>
    public static Result<(string Outcome, string Note)> BeginApply(WorldState world, TickContext ctx, Npc npc, string careerId, long workplaceId, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog) return Result<(string, string)>.Fail($"{PlayerCommands.Conflict} sem carreiras neste mundo");
        if (world.Careers?.JobOf(npc.Id.Value) is not null) return Result<(string, string)>.Fail($"{PlayerCommands.Conflict} candidatura: você já tem emprego");
        if (!SearchIsValid(world, catalog, npc, nowMs)) return Result<(string, string)>.Fail($"{PlayerCommands.Conflict} candidatura: procure as vagas antes (jornal ou computador)");
        var vacancy = Vacancies(world, npc).FirstOrDefault(v => v.Career.Id == careerId && v.Employer.Id.Value == workplaceId);
        if (vacancy is null) return Result<(string, string)>.Fail($"{PlayerCommands.Conflict} candidatura: a vaga não existe mais");
        var ledger = world.CareersLedger();
        if (catalog.Rules.ApplyAtEmployer && world.FineTime)
        {
            var cell = ApplyCell(world, vacancy.Employer);
            if (!IsAtEmployer(world, catalog, npc, vacancy.Employer))
            {
                var begun = PlayerGo.Begin(world, ctx, npc, new PlayerGo.Target(cell, null), $"Candidatar-se: {vacancy.Career.Name}");
                if (!begun.IsSuccess) return Result<(string, string)>.Fail(begun.Error!);
                if (ledger.SearchOf(npc.Id.Value) is { } search) { search.PendingCareer = careerId; search.PendingEmployer = workplaceId; }
                world.CareersChanged();
                return Result<(string, string)>.Ok(("going", $"Indo ao {vacancy.Career.Name} para se candidatar a {vacancy.Entry.TitleFor(npc.Sex)}."));
            }
        }

        return Decide(world, npc, catalog, vacancy, careerId, workplaceId, nowMs);
    }

    /// <summary>A candidatura já no empregador: fora do horário de atendimento vira entrevista (a busca segue valendo); dentro, o sorteio decide.</summary>
    private static Result<(string Outcome, string Note)> Decide(WorldState world, Npc npc, CareerCatalog catalog, Vacancy vacancy, string careerId, long workplaceId, long nowMs)
    {
        var rules = catalog.Rules;
        if (rules.ApplyAtEmployer && !PlaceIsOpen(world, catalog, vacancy.Career.EmployerType, nowMs))
        {
            long opens = NextOpenMs(world, catalog, vacancy.Career.EmployerType, nowMs);
            string text = $"{vacancy.Career.Name} está fechado: entrevista marcada {When(world, opens)} para {vacancy.Entry.TitleFor(npc.Sex)}.";
            var ledger = world.CareersLedger();
            if (ledger.SearchOf(npc.Id.Value) is { } search) { search.PendingCareer = careerId; search.PendingEmployer = workplaceId; search.InterviewAtMs = opens; } // #246: a entrevista acontece na abertura (RunInterview)
            Notify(world, ledger, catalog, nowMs, npc, "interview", text, opens, null);
            world.CareersChanged();
            return Result<(string, string)>.Ok(("later", text));
        }

        var applied = Apply(world, npc, careerId, workplaceId, nowMs);
        return applied.IsSuccess ? Result<(string, string)>.Ok((applied.Value.Hired ? "done" : "refused", applied.Value.Note)) : Result<(string, string)>.Fail(applied.Error!);
    }

    /// <summary>#246 (5º teste, AD-237): chegou a hora da entrevista marcada. Quem está no empregador faz a candidatura agora (contratado ou recusado com a chance); quem não está perde a vez e o aviso diz.</summary>
    public static void RunInterview(WorldState world, JobSearched search, long nowMs)
    {
        long leave = search.LeaveMs, back = search.BackMs;
        bool wasOut = search.Out;
        long npcId = search.Npc;
        RunInterviewCore(world, search, nowMs);
        if (back > 0 && world.Careers?.SearchOf(npcId) is null) // a candidatura apagou a busca (contratado ou recusado): a viagem segue até a volta marcada, venha a entrevista antes ou na hora cheia
            world.CareersLedger().AddSearch(new JobSearched { Npc = npcId, LeaveMs = leave, BackMs = back, Out = wasOut });
    }

    private static void RunInterviewCore(WorldState world, JobSearched search, long nowMs)
    {
        string? careerId = search.PendingCareer;
        long workplaceId = search.PendingEmployer;
        search.InterviewAtMs = 0;
        search.PendingCareer = null;
        search.PendingEmployer = 0;
        world.CareersChanged();
        if (careerId is null || CatalogOf(world) is not { } catalog || world.FindNpc(new NpcId(search.Npc)) is not { IsAlive: true } npc || world.Careers?.JobOf(npc.Id.Value) is not null) return;
        var ledger = world.CareersLedger();
        var vacancy = Vacancies(world, npc).FirstOrDefault(v => v.Career.Id == careerId && v.Employer.Id.Value == workplaceId);
        if (vacancy is null) { Notify(world, ledger, catalog, nowMs, npc, "rejected", "A vaga da entrevista não existe mais.", 0, null); return; }
        if (catalog.Rules.ApplyAtEmployer && world.FineTime && !IsAtEmployer(world, catalog, npc, vacancy.Employer)) // a mesma regra para o jogador e para quem o motor conduz: só a entrevista com o corpo no empregador
        {
            Notify(world, ledger, catalog, nowMs, npc, "rejected", $"Você não estava no {vacancy.Career.Name} na hora da entrevista. Procure as vagas e candidate-se de novo.", 0, null);
            return;
        }

        Decide(world, npc, catalog, vacancy, careerId, workplaceId, nowMs);
    }

    private static bool IsAtEmployer(WorldState world, CareerCatalog catalog, Npc npc, Workplace employer)
    {
        var cell = ApplyCell(world, employer);
        var here = PlayerGround.PoseOf(world, npc);
        int reachCells = Math.Max(1, (int)Math.Ceiling(catalog.Rules.ApplyReachM / Math.Max(0.1, world.Players.CellM)));
        return Math.Max(Math.Abs(here.X - cell.X), Math.Abs(here.Y - cell.Y)) <= reachCells;
    }

    /// <summary>#268: o "ir até" terminou na célula <paramref name="cell"/>: se era a candidatura guardada (o corpo chegou ao empregador), ela corre agora e o resultado vai aos avisos.</summary>
    public static void OnArrived(WorldState world, TickContext ctx, Npc npc, CellCoord cell)
    {
        if (CatalogOf(world) is not { } catalog || world.Careers?.SearchOf(npc.Id.Value) is not { PendingCareer: { } careerId } search) return;
        long workplaceId = search.PendingEmployer;
        search.PendingCareer = null;
        search.PendingEmployer = 0;
        world.CareersChanged();
        if (world.FindWorkplace(new WorkplaceId(workplaceId)) is not { } employer || ApplyCell(world, employer) != cell) return;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        var vacancy = Vacancies(world, npc).FirstOrDefault(v => v.Career.Id == careerId && v.Employer.Id.Value == workplaceId);
        if (vacancy is null) { Notify(world, world.CareersLedger(), catalog, nowMs, npc, "rejected", "A vaga não existe mais.", 0, null); world.CareersChanged(); return; }
        Decide(world, npc, catalog, vacancy, careerId, workplaceId, nowMs);
    }

    // ---- contas da casa ---------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>O uso mede a conta: soma as horas de uso do objeto às contas da casa que o citam (água do chuveiro, da pia, do vaso).</summary>
    public static void Meter(WorldState world, Npc npc, ObjectUseDef use, double hours)
    {
        if (world.Careers is not { Bills.Count: > 0 } ledger || CatalogOf(world) is not { } catalog || npc.Household is not { } household) return;
        foreach (var bill in catalog.Bills)
            if (bill.PerHour > 0 && (bill.MeterUses.Contains(use.Id) || use.Toggle is { } t && bill.MeterUses.Contains(t)) && ledger.BillOf(household.Value, bill.Id) is { } state)
                state.Usage += hours;
        world.CareersChanged();
    }

    /// <summary>O uso está cortado por conta atrasada? Devolve o motivo (a conta e o que falta) ou nulo.</summary>
    public static string? BlockedUse(WorldState world, Npc npc, ObjectUseDef use) => npc.Household is { } household ? BlockedUse(world, household.Value, use) : null;

    /// <summary>#274: o mesmo para a casa (a conta é da casa, não de quem usa): a luz automática do cômodo de um visitante depende da conta do dono.</summary>
    public static string? BlockedUse(WorldState world, long household, ObjectUseDef use)
    {
        if (world.GridDown(use.Id) || use.Toggle is { } wired && world.GridDown(wired)) return "sem luz: a tempestade solar derrubou a rede"; // #688
        if (world.Careers is not { Bills.Count: > 0 } ledger || CatalogOf(world) is not { } catalog) return null;
        foreach (var state in ledger.Bills)
        {
            if (state.Household != household || !state.Cut || catalog.FindBill(state.Bill) is not { } bill) continue;
            if (bill.Blocks.Contains(use.Id) || use.Toggle is { } t && bill.Blocks.Contains(t)) return $"{bill.Name} cortada: conta em atraso (pague nas Contas)";
        }

        return null;
    }

    /// <summary>#322: o serviço <paramref name="useOrToggle"/> (o <c>light:on</c> da geladeira) está cortado na casa por conta atrasada?</summary>
    public static bool ServiceCut(WorldState world, long household, string useOrToggle)
    {
        if (world.GridDown(useOrToggle)) return true; // #688
        if (world.Careers is not { Bills.Count: > 0 } ledger || CatalogOf(world) is not { } catalog) return false;
        foreach (var state in ledger.Bills)
            if (state.Household == household && state.Cut && catalog.FindBill(state.Bill) is { } bill && bill.Blocks.Contains(useOrToggle)) return true;
        return false;
    }

    /// <summary>Paga a conta aberta (com a multa): a carteira de quem paga primeiro, depois a dos outros moradores em ordem de id; o valor vai ao tesouro da cidade. Paga, o serviço volta.</summary>
    public static Result<string> PayBill(WorldState world, TickContext ctx, Npc payer, string billId, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog || world.Careers is not { } ledger || payer.Household is not { } hid || world.FindHousehold(hid) is not { } household
            || catalog.FindBill(billId) is not { } bill || ledger.BillOf(hid.Value, billId) is not { Open: > 0 } state)
            return Result<string>.Fail($"{PlayerCommands.Conflict} contas: não há essa conta em aberto");
        long total = state.Open + state.Fee;
        var payers = new List<Npc> { payer };
        payers.AddRange(household.Members.OrderBy(m => m.Value).Where(m => m != payer.Id).Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive));
        if (payers.Sum(n => n.Wallet.Amount) < total) return Result<string>.Fail($"{PlayerCommands.Conflict} contas: faltam {total - payers.Sum(n => n.Wallet.Amount)} para pagar {bill.Name} ({total})");
        long left = total;
        foreach (var n in payers)
        {
            long take = Math.Min(left, n.Wallet.Amount);
            if (take > 0 && n.TryDebitWallet(new Money(take)).IsSuccess) left -= take;
            if (left == 0) break;
        }

        if (bill.TenantsOnly && ledger.TenancyOf(hid.Value) is { } tenancy && world.FindNpc(new NpcId(tenancy.Landlord)) is { IsAlive: true } landlord)
        {
            landlord.CreditWallet(new Money(total)); // #263: o aluguel é do dono do imóvel, não da cidade
            household.PayRent();
        }
        else if (world.FindCity(household.City) is { } city)
        {
            long forCity = total - SpareMoney.PayOut(world, bill, household, total, nowMs); // #1426
            city.CreditTreasury(new Money(forCity));
            world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: forCity, spending: 0);
        }

        state.EvictWarned = false;
        state.Paid += total;
        state.Open = state.Fee = state.SavingsTax = 0;
        state.Warned = false;
        bool restored = state.Cut;
        state.Cut = false;
        Notify(world, ledger, catalog, nowMs, payer, "bill-paid", $"{bill.Name} paga: {total} saíram da carteira.", total, null);
        if (restored) Notify(world, ledger, catalog, nowMs, payer, "bill-restored", $"{bill.Name}: serviço religado.", 0, null);
        if (restored) LivingWorld.Simulation.Objects.FoodSpoilage.Restorage(world, hid.Value, nowMs); // #322: a geladeira volta a gelar na hora em que a luz volta
        world.CareersChanged();
        return Result<string>.Ok($"{bill.Name} paga: {total}");
    }

    /// <summary>A rotina diária das contas (na hora do dia que o dado diz): emite a conta do período (fixo + uso medido), avisa um dia antes do vencimento, cobra multa uma vez e
    /// corta o serviço depois dos dias de atraso. Casa em que ninguém é conduzido por jogador paga sozinha ao vencer, se tem com que pagar; a do jogador espera o pagamento dele.</summary>
    public static void TickBills(WorldState world, TickContext ctx, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog) return;
        long day = DayOf(world, nowMs);
        OpenHouseAccounts(world, catalog, day);
        PayPensions(world, ctx, catalog, day, nowMs);
        ServiceIncome.PayPublicServices(world, ctx, catalog, day); // #694
        CityBudget.Tick(world, ctx, catalog, day); // #1426
        if (world.Careers is not { Bills.Count: > 0 } ledger) return;
        HashSet<long>? evicted = null;
        foreach (var state in ledger.Bills.ToList())
        {
            if (evicted?.Contains(state.Household) == true) continue; // #355: as contas da casa retomada saíram do livro com ela
            if (catalog.FindBill(state.Bill) is not { } bill || world.FindHousehold(new HouseholdId(state.Household)) is not { } household) continue;
            if (bill.TenantsOnly && ledger.TenancyOf(state.Household) is null) continue; // #263: o aluguel é só de quem mora no imóvel de outro
            var members = household.Members.Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive).ToList();
            if (members.Count == 0) continue;
            var voice = members.FirstOrDefault(n => n.ControllerId is not null) ?? members[0];
            bool human = members.Any(n => n.ControllerId is not null);
            if (state.Open == 0 && day >= state.NextIssueDay)
            {
                long savings = CityBudget.HouseTax(world, catalog, bill, household, members); // #1426
                long amount = Phones.RentalWork.FixedOf(ledger, state.Household, bill) + (long)Math.Round(state.Usage * bill.PerHour, MidpointRounding.AwayFromZero)
                    + savings + (human ? 0 : SpareMoney.Due(world, bill, household, members)); // #1426: quem é jogado gasta a própria folga
                state.Usage = 0;
                state.NextIssueDay += bill.EveryDays;
                if (amount > 0)
                {
                    state.Open = amount;
                    state.SavingsTax = savings;
                    state.Fee = 0;
                    state.Warned = false;
                    state.DueMs = (day + bill.DueDays) * DayMs(world) + catalog.Rules.BillHour * (long)WorldMillis.PerHour;
                    Notify(world, ledger, catalog, nowMs, voice, "bill-issued", $"Conta de {bill.Name}: {amount}, vence {Clock(world, state.DueMs)}." + (savings > 0 ? $" {savings} são imposto sobre a poupança da casa." : ""), amount, "pay");
                }
            }

            if (bill.Surplus is not null && state.Open > 0 && (human || !SpareMoney.AnyOpen(world, bill, household))) state.Open = 0; // #1426: fechou tudo antes do passeio, ou um jogador entrou na casa: ela fica com o dinheiro
            if (state.Open == 0) continue;
            if (!human && nowMs >= state.DueMs - DayMs(world) && !LivingWorld.Simulation.Objects.Groceries.FoodBeforeBill(world, voice, state, nowMs) && PayBill(world, ctx, voice, bill.Id, nowMs).IsSuccess) continue; // quem ninguém conduz paga a conta antes do vencimento, se pode
            if (!state.Warned && nowMs >= state.DueMs - DayMs(world) && nowMs < state.DueMs)
            {
                state.Warned = true;
                Notify(world, ledger, catalog, nowMs, voice, "bill-due", $"A conta de {bill.Name} vence amanhã: {state.Open}.", state.Open, "pay");
            }

            if (nowMs < state.DueMs) continue;
            if (bill.Surplus is not null) { state.Open = 0; continue; } // #1426: o passeio que não coube no mês não vira dívida
            if (state.Fee == 0 && bill.LateFeeRate > 0)
            {
                state.Fee = (long)Math.Ceiling(state.Open * bill.LateFeeRate);
                Notify(world, ledger, catalog, nowMs, voice, "bill-late", $"Conta de {bill.Name} atrasada: multa de {state.Fee}.", state.Fee, "pay");
            }

            if (bill.EvictWarnDays > 0 && !state.EvictWarned && (nowMs - state.DueMs) / DayMs(world) >= bill.EvictWarnDays)
            {
                state.EvictWarned = true; // #263: o aluguel em atraso: o locador avisa do despejo, e a casa fica com o aluguel atrasado (a meta do jogador lê isto)
                household.RecordUnpaidRent();
                string owner = ledger.TenancyOf(state.Household) is { } t && world.FindNpc(new NpcId(t.Landlord)) is { } who ? who.Name : "O locador";
                Notify(world, ledger, catalog, nowMs, voice, "evict-warning", $"Aviso de despejo: {owner} cobra {bill.Name} atrasado ({state.Open + state.Fee}). Pague ou a casa será retomada.", state.Open + state.Fee, "pay");
            }

            if (bill.EvictAfterDays > 0 && (nowMs - state.DueMs) / DayMs(world) >= bill.EvictAfterDays && Evict(world, ctx, ledger, catalog, bill, household, voice, nowMs))
            {
                (evicted ??= []).Add(state.Household);
                continue;
            }

            if (!state.Cut && (nowMs - state.DueMs) / DayMs(world) >= bill.CutAfterDays && bill.Blocks.Count > 0)
            {
                state.Cut = true;
                int dark = bill.Blocks.Contains(ObjectToggles.LightOn) ? CutLights(world, state.Household) : 0; // #271: a luz cortada apaga a casa (visível no interior), não só recusa ligar de novo
                LivingWorld.Simulation.Objects.FoodSpoilage.Restorage(world, state.Household, nowMs); // #322: a geladeira para de gelar na hora do corte
                Notify(world, ledger, catalog, nowMs, voice, "bill-cut", $"{bill.Name} cortada por falta de pagamento." + (dark > 0 ? $" {dark} luz(es) se apagaram." : ""), state.Open + state.Fee, "pay");
            }
        }

        world.CareersChanged();
    }

    /// <summary>#355: o aluguel ficou <c>EvictAfterDays</c> dias atrasado depois do aviso: o locador retoma a casa. A casa sai do livro de inquilinos e as contas do imóvel saem com ela (a dívida fica
    /// com o locador, a moeda não se cria nem some), o despejo vira fato do mundo (<see cref="WorldEventKind.Evicted"/>: a psique e o humor de cada morador o vivem) e a família vai para onde o dado diz
    /// (<c>EvictTo</c>): a casa de um parente vivo que tem moradia, ou a rua (sem teto, como no despejo da hospedagem). Devolve falso se a casa já não tinha moradia.</summary>
    private static bool Evict(WorldState world, TickContext ctx, CareerLedger ledger, CareerCatalog catalog, BillDef bill, Household household, Npc voice, long nowMs)
    {
        if (household.Dwelling is not { } house) return false;
        long hid = household.Id.Value;
        var landlord = ledger.TenancyOf(hid) is { } t ? world.FindNpc(new NpcId(t.Landlord)) : null;
        string owner = landlord?.Name ?? "O locador";
        long debt = ledger.BillOf(hid, bill.Id) is { } rent ? rent.Open + rent.Fee : 0;
        household.Evict(ctx.CurrentTick, onItsOwn: bill.EvictTo == "street");
        ledger.Tenancies?.RemoveAll(x => x.Household == hid);
        if (ledger.Tenancies is { Count: 0 }) ledger.Tenancies = null;
        ledger.Bills.RemoveAll(b => b.Household == hid);
        ctx.LogEvent(WorldEventKind.Evicted, $"{hid}|{house.Value}", sourceSystem: CareerSystem.SystemName);
        var host = bill.EvictTo == "kin" ? KinHome(world, household, house) : null;
        if (host is not null) world.MoveHousehold(household, host.Dwelling!.Value, host.Location);
        string where = host is null ? "A família ficou sem teto." : $"A família foi morar com {KinIn(world, household, host)?.Name ?? "parentes"}.";
        Notify(world, ledger, catalog, nowMs, voice, "evicted", $"Despejo: {owner} retomou a casa ({bill.Name} atrasado, {debt}). {where}", debt, null);
        if (landlord is { IsAlive: true }) Notify(world, ledger, catalog, nowMs, landlord, "house-retaken", $"{landlord.GivenName} retomou a casa que alugava: {bill.Name} atrasado ({debt}).", debt, null);
        world.CareersChanged();
        return true;
    }

    /// <summary>#1426: a família mudou de cidade e deixou a moradia: o aluguel em aberto se paga ao locador com o que ela tem na carteira, e o que faltar ele perde, sabendo (aviso <c>rent-lost</c>).
    /// Depois a casa sai do livro de inquilinos e as contas do imóvel saem com ela, como no despejo.</summary>
    internal static void CloseHouse(WorldState world, Household household, CityId? town)
    {
        long hid = household.Id.Value;
        if (world.Careers is not { } ledger || !ledger.HasAccount(hid) && ledger.TenancyOf(hid) is null) return;
        if (CatalogOf(world) is { } catalog && catalog.Bills.FirstOrDefault(b => b.TenantsOnly) is { } rent && ledger.TenancyOf(hid) is { } tenancy && ledger.BillOf(hid, rent.Id) is { Open: > 0 } open)
        {
            long total = open.Open + open.Fee, left = total;
            var landlord = world.FindNpc(new NpcId(tenancy.Landlord)) is { IsAlive: true } owner ? owner : null;
            var heir = landlord is null && town is { } id ? world.FindCity(id) : null; // sem locador vivo, a cidade da casa recebe, como no pagamento de sempre; sem ninguém, nada se cobra
            foreach (var payer in household.Members.OrderBy(m => m != household.Head).ThenBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive && (landlord is not null || heir is not null)))
            {
                long take = Math.Min(left, payer.Wallet.Amount);
                if (take > 0 && payer.TryDebitWallet(new Money(take)).IsSuccess) left -= take;
                if (left == 0) break;
            }

            long paid = total - left, nowMs = world.CurrentDate.TotalMilliseconds;
            if (landlord is not null) landlord.CreditWallet(new Money(paid));
            else if (paid > 0 && heir is { } city)
            {
                city.CreditTreasury(new Money(paid));
                world.RecordTreasury(city.Id, world.CurrentDate.TotalHours, revenue: paid, spending: 0);
            }

            var head = world.FindNpc(household.Head);
            if (paid > 0 && head is not null) Notify(world, ledger, catalog, nowMs, head, "bill-paid", $"{rent.Name} acertado na mudança: {paid} saíram da carteira.", paid, null);
            if (landlord is not null)
                Notify(world, ledger, catalog, nowMs, landlord, left > 0 ? "rent-lost" : "rent-settled", left > 0
                    ? $"{head?.Name ?? "A família"} mudou de cidade: pagou {paid} de {rent.Name.ToLowerInvariant()} e ficou devendo {left}. A casa está vazia."
                    : $"{head?.Name ?? "A família"} mudou de cidade e acertou {paid} de {rent.Name.ToLowerInvariant()}. A casa está vazia.", left > 0 ? left : paid, null);
        }

        ledger.Tenancies?.RemoveAll(t => t.Household == hid);
        if (ledger.Tenancies is { Count: 0 }) ledger.Tenancies = null;
        ledger.Bills.RemoveAll(b => b.Household == hid);
        world.CareersChanged();
    }

    /// <summary>#355: outra casa que mora na mesma moradia (a família despejada que foi para a casa do parente) já paga esta conta do imóvel: a luz e a água são uma só.</summary>
    private static bool BilledToHousemates(WorldState world, CareerLedger? ledger, long household, string bill)
    {
        if (ledger is null || world.FindHousehold(new HouseholdId(household)) is not { Dwelling: { } dwelling }) return false;
        foreach (var other in world.Households)
            if (other.Id.Value != household && other.Dwelling == dwelling && ledger.BillOf(other.Id.Value, bill) is not null && !SharedMeters.Apart(ledger, household, other.Id.Value)) return true;
        return false;
    }

    /// <summary>#355: a casa de um parente vivo (cônjuge, pais, filhos, irmãos) de algum morador despejado que mora em outra casa com moradia (não a retomada), em ordem de id do parente.</summary>
    private static Household? KinHome(WorldState world, Household evicted, BuildingId retaken) =>
        KinIn(world, evicted, null) is { Household: { } h } kin && world.FindHousehold(h) is { Dwelling: { } d } home && d != retaken ? home : null;

    /// <summary>O primeiro parente (em ordem de id) de um morador de <paramref name="evicted"/> que mora noutra casa com moradia (ou, com <paramref name="host"/>, nesta).</summary>
    private static Npc? KinIn(WorldState world, Household evicted, Household? host)
    {
        Npc? best = null;
        foreach (var member in evicted.Members.OrderBy(m => m.Value))
        {
            if (world.FindNpc(member) is not { IsAlive: true } npc) continue;
            foreach (var kin in LivingWorld.Simulation.Crime.Violence.KinOf(world, npc))
            {
                if (kin.Household is not { } kh || kh == evicted.Id || world.FindHousehold(kh) is not { Dwelling: not null } other) continue;
                if (host is not null && other.Id != host.Id) continue;
                if (best is null || kin.Id.Value < best.Id.Value) best = kin;
            }
        }

        return best;
    }

    /// <summary>#298 (#328): toda casa habitada (com moradia) tem as contas de toda casa (<c>allHouses</c>: a luz), com ou sem emprego; a primeira vem <c>FirstIssueDay</c> depois.</summary>
    private static void OpenHouseAccounts(WorldState world, CareerCatalog catalog, long day)
    {
        if (!catalog.Bills.Any(b => b.AllHouses)) return;
        foreach (var household in world.Households.OrderBy(h => h.Id.Value))
        {
            if (household.Dwelling is null || !household.Members.Any(m => world.FindNpc(m) is { IsAlive: true })) continue;
            foreach (var bill in catalog.Bills)
                if (bill.AllHouses && world.Careers?.BillOf(household.Id.Value, bill.Id) is null && !BilledToHousemates(world, world.Careers, household.Id.Value, bill.Id))
                {
                    world.CareersLedger().AddBill(new BillState { Household = household.Id.Value, Bill = bill.Id, NextIssueDay = day + bill.FirstIssueDay });
                    world.CareersChanged();
                }
        }
    }

    /// <summary>#298 (#328): a aposentadoria cai no dia dela para quem tem a idade, do tesouro da cidade da casa (a moeda só muda de mão; sem tesouro, o que houver). Aviso <c>pension</c>.</summary>
    /// <summary>#498/#491: o que a economia de fora (o tesouro da cidade) pode pagar à freguesia de fora do mapa: o caixa menos a próxima aposentadoria de quem tem a idade na cidade (a moeda
    /// dos aposentados não vira encomenda de móvel nem chamado de fora). Sem aposentadoria no dado, o caixa inteiro.</summary>
    internal static long OutsideFunds(WorldState world, LivingWorld.Domain.Cities.City city)
    {
        long treasury = city.Treasury.Amount;
        if (treasury <= 0 || CatalogOf(world) is not { } catalog) return Math.Max(0, treasury);
        return Math.Max(0, treasury - PensionReserve(world, catalog, city) - ServiceIncome.Reserve(world, catalog, city)); // #694: nem a folha do serviço público
    }

    /// <summary>A próxima aposentadoria de quem tem a idade na cidade.</summary>
    internal static long PensionReserve(WorldState world, CareerCatalog catalog, LivingWorld.Domain.Cities.City city)
    {
        if (catalog.Pension is not { } p) return 0;
        long reserve = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.AgeYears(world.CurrentDate) >= p.MinAgeYears && npc.Household is { } hid && world.FindHousehold(hid) is { } household && household.City == city.Id) reserve += p.Amount;
        return reserve;
    }

    internal static void PayPensions(WorldState world, TickContext ctx, CareerCatalog catalog, long day, long nowMs)
    {
        if (catalog.Pension is not { } p || day < p.FirstDay || (day - p.FirstDay) % p.EveryDays != 0) return;
        foreach (var npc in world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value))
        {
            if (npc.AgeYears(world.CurrentDate) < p.MinAgeYears || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || world.FindCity(household.City) is not { } city) continue;
            long pay = Math.Min(p.Amount, city.Treasury.Amount);
            if (pay <= 0 || !city.TryDebitTreasury(new Money(pay)).IsSuccess) pay = 0;
            else world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: pay);
            // #1426: onde a prefeitura se ajusta, o que o povoado sem bolsa não paga vem da cidade vizinha que pode, até um milésimo da bolsa dela por pessoa
            long missing = p.Amount - pay;
            if (missing > 0 && catalog.CityBudget is not null
                && LivingWorld.Simulation.Population.Family.MutualAidSystem.NeighbourGiver(world, household, missing, c => c.Treasury.Amount / 1000) is { } giver
                && Math.Min(missing, giver.Treasury.Amount / 1000) is > 0 and var help && giver.TryDebitTreasury(new Money(help)).IsSuccess)
            {
                world.RecordTreasury(giver.Id, ctx.CurrentTick, revenue: 0, spending: help);
                pay += help;
            }

            if (pay <= 0) continue;
            npc.CreditWallet(new Money(pay));
            Notify(world, world.CareersLedger(), catalog, nowMs, npc, "pension", $"{p.Name}: {pay} entraram na carteira.", pay, null);
            LivingWorld.Simulation.Objects.Shortfall.OnIncome(world, npc, nowMs); // #360: a aposentadoria paga o fiado e o que pediu emprestado no aperto
            world.CareersChanged();
        }
    }

    /// <summary>#271: o corte da luz (conta com <c>light:on</c> em <c>blocks</c>) apaga as lâmpadas ligadas da casa; devolve quantas apagou.</summary>
    internal static int CutLights(WorldState world, long household)
    {
        if (world.Lights is not { On.Count: > 0 } lights || world.FindHousehold(new HouseholdId(household)) is not { Dwelling: { } dwelling } || SharedMeters.HasNeighbour(world, household)) return 0;
        int dark = 0;
        foreach (var light in lights.On.Where(l => l.Building == dwelling.Value).ToList())
            if (world.SetLight(light.Building, light.Piece, false)) dark++;
        return dark;
    }

    /// <summary>#1426: <paramref name="amount"/> do serviço <paramref name="use"/> (os litros que o veículo gastou) entra no medidor da conta da casa que o cita.</summary>
    internal static void Meter(WorldState world, long household, string use, double amount)
    {
        if (amount <= 0 || world.Careers is not { Bills.Count: > 0 } ledger || CatalogOf(world) is not { } catalog) return;
        foreach (var state in ledger.Bills)
        {
            if (state.Household != household || catalog.FindBill(state.Bill) is not { PerHour: > 0 } bill || !bill.MeterUses.Contains(use)) continue;
            state.Usage += amount;
            world.CareersChanged();
        }
    }

    /// <summary>A luz acesa na casa mede as contas que citam <c>light:on</c>: uma hora de cada lâmpada ligada (amostra horária).</summary>
    public static void MeterLights(WorldState world)
    {
        if (world.Lights is not { On.Count: > 0 } lights || world.Careers is not { Bills.Count: > 0 } ledger || CatalogOf(world) is not { } catalog) return;
        foreach (var bill in catalog.Bills)
        {
            if (bill.PerHour <= 0 || !bill.MeterUses.Contains(ObjectToggles.LightOn)) continue;
            foreach (var state in ledger.Bills)
                if (state.Bill == bill.Id && world.FindHousehold(new HouseholdId(state.Household)) is { Dwelling: { } dwelling } home)
                    state.Usage += SharedMeters.ShareOfLights(world, ledger, home, lights.On.Count(l => l.Building == dwelling.Value));
        }
    }

    /// <summary>#534: o aviso fala da pessoa no gênero dela ("Contratada: Professora"); as duas formas estão escritas, nenhuma regra de terminação.</summary>
    private static string Agreed(Npc npc, string male, string female) => npc.Sex == Sex.Female ? female : male;

    public static string Clock(WorldState world, long ms)
    {
        int minutes = (int)(ms % DayMs(world) / 60_000);
        long today = DayOf(world, world.CurrentDate.TotalMilliseconds), day = DayOf(world, ms);
        string when = day == today ? "" : day == today + 1 ? "amanhã " : $"dia {day} ";
        return $"{when}{minutes / 60:00}:{minutes % 60:00}";
    }

    /// <summary>#268: a hora do jogo por extenso: "hoje às 14:30", "amanhã às 08:12", "dia 5 às 09:00" (a hora é a do relógio do mundo, calculada pelo motor).</summary>
    public static string When(WorldState world, long ms)
    {
        int minutes = (int)(ms % DayMs(world) / 60_000);
        long today = DayOf(world, world.CurrentDate.TotalMilliseconds), day = DayOf(world, ms);
        string when = day == today ? "hoje" : day == today + 1 ? "amanhã" : $"dia {day}";
        return $"{when} às {minutes / 60:00}:{minutes % 60:00}";
    }
}
