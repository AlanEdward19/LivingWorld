using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Labor.Daily;

/// <summary>Trabalho por dia e volta ao trabalho (#172), <c>Daily</c>, depois da contratação fixa. Quem ficou sem emprego e fora de obra é
/// chamado por dia: pela fazenda com o grão em pé e pouco braço, e pela casa com folga que tem doente de cama ou ninguém livre para ir à
/// fonte. Quem chama prefere quem conhece e quem tem bom nome. Parado há <see cref="DayLabourRules.SearchAfterDays"/> dias, procura vaga nas
/// outras cidades e leva a casa junto se compensa; o tempo parado pesa no ânimo. Índice por cidade uma vez por dia, só dos sem emprego.</summary>
[LivingCapability("DAY_LABOUR", Events = [WorldEventKind.DayJobTaken, WorldEventKind.DayJobEnded, WorldEventKind.MovedForWork],
    Consumers = ["economy.wallet", "behavior.work-destination", "crops.harvest", "population.water", "population.psyche"])]
[RunsAfter(typeof(EmploymentSystem))]
public sealed class DayLabourSystem(LivingWorld.Domain.Population.Skills.SkillsRules skillsRules) : ISimulationSystem
{
    public string Name => DayWork.SourceSystem;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.DayLabourOn || Careers.CareerWork.CatalogOf(world) is not null) return; // #285: com o catálogo de carreiras o emprego é o da carreira
        var rules = world.EconomyRules.DayLabour!;
        EndTheDone(world, ctx);

        long now = ctx.CurrentTick;
        List<Npc>? idle = null;
        SortedDictionary<Guid, List<Npc>>? seekers = null;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Employer is not null || npc.ControllerId is not null || !DayWork.IsAdult(world, npc)) continue;
            if (SiteWork.WorkOf(world, npc) is not null || DayWork.JobOf(world, npc) is not null || DayWork.KeptFromIt(world, npc, now) is not null) continue;
            if (!TradeWork.Sustains(world, npc)) (idle ??= []).Add(npc); // #96: quem vive da pesca ou da obra não está parado, mas ainda aceita um trato
            if (SickBehavior.IsBedridden(world, npc.Id) || Players.PossessionTreatment.Busy(npc)) continue; // #208: no meio de um ritual ninguém o chama
            seekers ??= [];
            if (!seekers.TryGetValue(npc.City.Value, out var list)) seekers[npc.City.Value] = list = [];
            list.Add(npc);
        }

        if (seekers is not null)
        {
            CallReapers(world, ctx, rules, seekers);
            CallServants(world, ctx, rules, seekers);
        }
        AskDriven(world, rules);
        Spells(world, ctx, rules, idle);
    }

    /// <summary>#955: o dia de trabalho que sobrou depois de os moradores aceitarem é oferecido a quem um jogador conduz e está sem emprego.</summary>
    private static void AskDriven(WorldState world, DayLabourRules rules)
    {
        foreach (var npc in LivingWorld.Simulation.Players.LifeOfferActs.DrivenOf(world))
        {
            if (!MayTake(world, npc)) continue;
            foreach (var farm in world.Workplaces.OrderBy(w => w.Id.Value))
                if (farm.City == npc.City && Shortage(world, rules, farm) > 0)
                {
                    LivingWorld.Simulation.Players.LifeOfferActs.AskDayJob(world, npc, DayJobKind.Harvest, farm.Id.Value, rules.ContractDays);
                    break;
                }
        }
    }

    private static bool MayTake(WorldState world, Npc npc) => npc.Employer is null && DayWork.IsAdult(world, npc) && SiteWork.WorkOf(world, npc) is null
        && DayWork.JobOf(world, npc) is null && DayWork.KeptFromIt(world, npc, world.CurrentDate.TotalHours) is null && !SickBehavior.IsBedridden(world, npc.Id);

    /// <summary>#955: quem um jogador conduz aceitou o trabalho por dia; o motivo, se já não há.</summary>
    internal static string? TakeAsked(WorldState world, TickContext ctx, Npc npc, long farmId)
    {
        if (!world.DayLabourOn || !MayTake(world, npc)) return "agora você não pode trabalhar por dia";
        var rules = world.EconomyRules.DayLabour!;
        if (world.FindWorkplace(new WorkplaceId(farmId)) is not { } farm || Shortage(world, rules, farm) <= 0) return "a fazenda já não precisa de mais gente";
        Take(world, ctx, rules, npc, DayJobKind.Harvest, farmId, []);
        return null;
    }

    /// <summary>Quantos braços por dia a fazenda madura ainda quer e o caixa paga; 0 se nenhum.</summary>
    private static int Shortage(WorldState world, DayLabourRules rules, Workplace farm)
    {
        var ag = world.AgricultureRules;
        if (!ag.Enabled || farm.Closed || farm.LocationType.Id != CropSystem.DefaultFarmLocationTypeId) return 0;
        if (world.FindCropAt(farm.Location) is not { Status: CropStatus.Mature, Standing: > 0 } field) return 0;
        int wanted = (int)Math.Min(int.MaxValue, field.Standing / Math.Max(1.0, (double)ag.ReapPerWorkerDay * rules.ReapWithinDays) + 1);
        int hands = ToolMechanic.WorkingHands(world, farm) + (world.DayLabour?.Jobs.Count(j => j.Kind == DayJobKind.Harvest && j.Payer == farm.Id.Value) ?? 0);
        long cost = DayWork.DayPay(world) * rules.ContractDays;
        long payroll = Payroll.Total(world, farm);
        int affordable = (int)Math.Clamp((farm.Treasury.Amount - payroll) / Math.Max(1, cost), 0, int.MaxValue);
        return Math.Max(0, Math.Min(wanted - hands, affordable));
    }

    /// <summary>Acabam o trato vencido e o de quem morreu, arrumou emprego ou obra, foi preso, largou o trabalho pesado ou ficou para cuidar, mudou, ou cujo pagador sumiu ou já não tem o serviço.</summary>
    private static void EndTheDone(WorldState world, TickContext ctx)
    {
        if (world.DayLabour is not { Jobs.Count: > 0 } book) return;
        foreach (var job in book.Jobs.ToList())
        {
            var npc = world.FindNpc(new NpcId(job.Npc));
            string? why = npc is not { IsAlive: true } ? "morto"
                : npc.Employer is not null ? "emprego"
                : SiteWork.WorkOf(world, npc) is not null ? "obra"
                : DayWork.KeptFromIt(world, npc, ctx.CurrentTick) is { } kept ? kept
                : DayWork.PlaceOf(world, job) is not { } place ? "sem-lugar"
                : job.Kind == DayJobKind.Harvest && world.FindCropAt(place) is not { Status: CropStatus.Mature } ? "fim-da-ceifa"
                : CityOf(world, job) != npc.City ? "mudou"
                : job.Kind == DayJobKind.Service && world.FindHousehold(new HouseholdId(job.Payer)) is { } payer && DayWork.Conducted(world, payer) ? "casa-conduzida"
                : ctx.CurrentTick >= job.UntilTick ? "fim" : null;
            // quem vem da fonte com a água da casa entrega antes de o trato acabar
            if (why is "emprego" or "obra" or "fim" or "casa-conduzida" or "servico" && WaterFetch.CarryingTo(world, npc!, job.Payer)) continue;
            if (why is not null) DayWork.End(world, ctx, job, why);
        }
    }

    private static CityId? CityOf(WorldState world, DayJob job) => job.Kind == DayJobKind.Harvest
        ? world.FindWorkplace(new WorkplaceId(job.Payer))?.City : world.FindHousehold(new HouseholdId(job.Payer))?.City;

    /// <summary>A fazenda madura com menos braço do que ceifa o grão no prazo toma por dia o que falta e o caixa paga.</summary>
    private static void CallReapers(WorldState world, TickContext ctx, DayLabourRules rules, SortedDictionary<Guid, List<Npc>> seekers)
    {
        if (!world.AgricultureRules.Enabled) return;
        foreach (var farm in world.Workplaces.OrderBy(w => w.Id.Value))
        {
            if (farm.Closed || farm.LocationType.Id != CropSystem.DefaultFarmLocationTypeId || !seekers.TryGetValue(farm.City.Value, out var free) || free.Count == 0) continue;
            int missing = Shortage(world, rules, farm);
            if (missing <= 0) continue;
            foreach (var npc in Ranked(world, rules, free, farm.Location, n => Acquaintance.OfShop(world, farm, n)).Take(missing).ToList())
                Take(world, ctx, rules, npc, DayJobKind.Harvest, farm.Id.Value, free);
        }
    }

    /// <summary>Uma vez por semana, cada casa com serviço por fazer e folga para pagar chama uma pessoa.</summary>
    private static void CallServants(WorldState world, TickContext ctx, DayLabourRules rules, SortedDictionary<Guid, List<Npc>> seekers)
    {
        long day = ctx.CurrentTick / world.Calendar.HoursPerDay;
        long dayWage = PavingDecision.DayWage(world), cost = DayWork.DayPay(world) * rules.ContractDays;
        HashSet<long>? served = null;
        foreach (var house in world.Households)
        {
            if (house.IsEmpty || house.IsHomeless || world.Calendar.WeekdayOf(house.Id.Value + day) != 0) continue;
            if (!seekers.TryGetValue(house.City.Value, out var free) || free.Count == 0) continue;
            long spare = PavingDecision.MeansOf(world, house.Id.Value) - cost;
            double reserve = (double)dayWage * world.StreetRules.SiteReserveDays * house.Members.Count * rules.HouseComfort;
            if (spare < reserve * (1 - rules.AcquaintedEase)) continue; // nem para um amigo
            served ??= world.DayLabour?.Jobs.Where(j => j.Kind == DayJobKind.Service).Select(j => j.Payer).ToHashSet() ?? [];
            if (served.Contains(house.Id.Value) || DayWork.Conducted(world, house) || !NeedsHelp(world, house)) continue;
            foreach (var npc in Ranked(world, rules, free, house.Location, n => n.Household == house.Id ? -1 : Acquaintance.OfHouse(world, house, n)))
            {
                if (npc.Household == house.Id) continue;
                if (spare < reserve * (1 - rules.AcquaintedEase * Acquaintance.OfHouse(world, house, npc))) continue;
                Take(world, ctx, rules, npc, DayJobKind.Service, house.Id.Value, free);
                break;
            }
        }
    }

    /// <summary>A casa tem o que dar a fazer: um doente de cama, ou o pote baixo e nenhum crescido livre para ir à fonte.</summary>
    internal static bool NeedsHelp(WorldState world, Household house)
    {
        bool free = false;
        for (int i = 0; i < house.Members.Count; i++)
        {
            if (world.FindNpc(house.Members[i]) is not { IsAlive: true } member) continue;
            if (SickBehavior.IsBedridden(world, member.Id)) return true;
            free |= member.Employer is null && DayWork.IsAdult(world, member);
        }
        return !free && WaterFetch.PotToFill(world, house);
    }

    /// <summary>Quem aceita ir, na ordem de quem chama: a indicação e o nome primeiro, depois quem mais quer, depois o id. O estranho de má
    /// fama não é chamado.</summary>
    private static IEnumerable<Npc> Ranked(WorldState world, DayLabourRules rules, List<Npc> free, CellCoord place, Func<Npc, double> tieOf)
    {
        long now = world.CurrentDate.TotalHours;
        var list = new List<(double Rank, double Value, Npc Npc)>();
        foreach (var npc in free)
        {
            double tie = tieOf(npc), regard = Honor.RegardOf(world, npc, now);
            if (tie < 0 || (regard < rules.WorstRegard && tie < 0.5)) continue;
            double value = DayWork.OfferValue(world, npc, place);
            if (value >= world.StreetRules.SiteJoinMin) list.Add((rules.ReferralWeight * tie + regard, value, npc));
        }
        return list.OrderByDescending(x => x.Rank).ThenByDescending(x => x.Value).ThenBy(x => x.Npc.Id.Value).Select(x => x.Npc);
    }

    private static void Take(WorldState world, TickContext ctx, DayLabourRules rules, Npc npc, DayJobKind kind, long payer, List<Npc> free)
    {
        world.DayLabourBook.Add(new DayJob { Npc = npc.Id.Value, Kind = kind, Payer = payer, UntilTick = ctx.CurrentTick + (long)rules.ContractDays * world.Calendar.HoursPerDay });
        free.Remove(npc);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.DayLabour));
        ctx.LogEvent(WorldEventKind.DayJobTaken, $"{npc.Id.Value}|{DayWork.KindTag(kind)}|{payer}|{DayWork.DayPay(world)}", sourceSystem: DayWork.SourceSystem);
    }

    /// <summary>O tempo parado: começa a contar, pesa no ânimo de tempo em tempo e, passado o prazo, manda procurar em outra cidade.</summary>
    private void Spells(WorldState world, TickContext ctx, DayLabourRules rules, List<Npc>? idle)
    {
        if (idle is null && world.DayLabour is not { Idle.Count: > 0 }) return;
        var book = world.DayLabourBook;
        long now = ctx.CurrentTick, day = world.Calendar.HoursPerDay;
        var still = new HashSet<long>();
        if (idle is not null) foreach (var npc in idle) still.Add(npc.Id.Value);
        bool changed = book.Idle.RemoveAll(s => !still.Contains(s.Npc)) > 0;
        var known = new Dictionary<long, IdleSpell>();
        foreach (var spell in book.Idle) known[spell.Npc] = spell;
        VacancyScan? scan = null;
        if (idle is not null)
            foreach (var npc in idle)
            {
                if (!known.TryGetValue(npc.Id.Value, out var spell))
                {
                    book.Idle.Add(new IdleSpell { Npc = npc.Id.Value, Since = now, LastFelt = now });
                    changed = true;
                    continue;
                }
                if (now - spell.LastFelt >= rules.IdleShameDays * day)
                {
                    spell.LastFelt = now;
                    changed = true;
                    if (rules.IdleShame > 0 && world.NeedsRules.Psyche.Enabled) PsycheMechanic.Experience(world, npc, LifeEventKind.Fired, 0, now, rules.IdleShame);
                }
                // uma vez por mês de parado, a busca fora
                if (now - spell.Since >= rules.SearchAfterDays * day && (now - spell.Since) / day % world.Calendar.DaysPerMonth == 0)
                    SearchElsewhere(world, ctx, rules, npc, scan ??= new VacancyScan(world));
            }
        if (changed) world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.DayLabour));
    }

    /// <summary>As vagas de verdade das outras cidades, lidas uma vez no dia em que alguém procura: a oficina que paga e precisa da mão.</summary>
    private sealed class VacancyScan(WorldState world)
    {
        public readonly List<(Workplace Shop, ProfessionType Trade, long Wage)> Open = Read(world);

        private static List<(Workplace, ProfessionType, long)> Read(WorldState world)
        {
            var open = new List<(Workplace, ProfessionType, long)>();
            if (!world.CityRules.Enabled || world.ActiveCities().Count() < 2) return open;
            foreach (var shop in world.Workplaces.OrderBy(w => w.Id.Value))
            {
                if (shop.Closed || shop.Employees.Count >= shop.MaxVacancies || world.FindActiveCity(shop.City) is null) continue;
                foreach (var (profession, type) in world.EconomyCatalog.LocationTypeByProfession.OrderBy(p => p.Key))
                {
                    var trade = new ProfessionType(profession);
                    if (type != shop.LocationType.Id || !world.EconomyRules.WageByProfession.TryGetValue(profession, out long wage) || !Payroll.CanPay(world, shop, trade)) continue;
                    if (ToolMechanic.NeedsHands(world, shop) && CropSystem.LandNeedsHands(world, shop)) open.Add((shop, trade, (long)Math.Round(wage * (WageMarket.PmOf(world, shop) / 1000.0)))); // #170: o que ela paga hoje
                    break;
                }
            }
            return open;
        }
    }

    /// <summary>Vai com a casa para a vaga que mais vale fora: o salário pela habilidade, pela idade que ainda aprende e por quem conhece lá,
    /// contra a viagem de todos em dias de jornal. A casa em que outro adulto trabalha, com alguém
    /// conduzido por um jogador, com obra ou de mudança não vai.</summary>
    private void SearchElsewhere(WorldState world, TickContext ctx, DayLabourRules rules, Npc npc, VacancyScan scan)
    {
        if (scan.Open.Count == 0 || npc.PregnantUntil is not null || npc.Household is not { } id || world.FindHousehold(id) is not { PendingRelocationCity: null } home) return;
        var members = new List<Npc>();
        foreach (var memberId in home.Members.OrderBy(m => m.Value))
            if (world.FindNpc(memberId) is { IsAlive: true } member)
            {
                if (member.Id != npc.Id && member.Service is null && member.Employer is not null || member.ControllerId is not null || SickBehavior.IsBedridden(world, member.Id) || world.IsHeld(member.Id)) return; // #165: não se muda sem o preso
                if (member.Service is null) members.Add(member); // #192: o criado não vai com a casa
            }
        double dayWage = PavingDecision.DayWage(world), hours = Math.Max(1, world.StreetRules.CrewHoursPerDay);
        (Workplace Shop, ProfessionType Trade)? best = null;
        double bestGain = 0;
        var own = TradeWork.PlacedTradeOf(world, npc);
        var skills = world.SkillsFor(skillsRules);
        foreach (var (shop, asked, offered) in scan.Open)
        {
            if (shop.City == npc.City) continue;
            var (trade, wage) = TradeWork.PaidHere(world, own, shop) is { } paid ? (own, paid) : (asked, offered);
            if (!Payroll.CanTakeOn(world, shop, trade, npc)) continue; // #903: a que não tem caixa para mais um não o tomaria
            double skill = skills.SkillByProfession.TryGetValue(trade.Id, out var type) ? npc.Skills.Get(type) / skills.Cap : 0;
            double fit = trade == own ? 1 : (1 + skill) / 2; // ofício novo rende menos até aprender
            double trip = StreetRoutes.CostOf(world, home.Location, shop.Location).Cost / hours * dayWage * members.Count;
            double gain = wage * fit * (1 + rules.ReferralWeight * Acquaintance.InCity(world, shop.City, npc)) * rules.MovePaybackMonths - trip;
            if (gain > bestGain) { bestGain = gain; best = (shop, trade); }
        }
        if (best is not { } to) return;
        if (to.Trade != npc.Profession) npc.ChangeTrade(to.Trade, ctx.CurrentTick);
        LivingWorld.Simulation.Population.Family.ServiceSystem.Dismiss(world, ctx, home, "mudanca"); // #192
        home.BeginRelocation(to.Shop.City);
        foreach (var member in members)
            if (member.City == npc.City) member.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Travel, ctx.CurrentTick);
        LivingWorld.Simulation.Population.Family.ChildCare.HouseLeaves(world, home, ctx.CurrentTick); // #201
        ctx.LogEvent(WorldEventKind.MovedForWork, $"{npc.Id.Value}|{to.Shop.City.Value}|{to.Shop.Id.Value}|{members.Count}", sourceSystem: DayWork.SourceSystem);
    }
}
