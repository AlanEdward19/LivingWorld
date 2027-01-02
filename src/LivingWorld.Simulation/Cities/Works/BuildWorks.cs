using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Works;

/// <summary>Obras encomendadas (AD-184), <c>Daily</c>: a casa de quem precisa de moradia e a oficina de quem empreende. Toda casa sem
/// moradia própria (sem casa, ou o casal morando de favor com outra família, ou casa cheia além da conta) abre uma obra num lote do
/// traçado; enquanto isso mora onde está. Se há na cidade uma casa vazia, muda para ela sem obra. A obra só anda pelas horas de
/// quem está nela (<see cref="SiteWork.Clock"/>): os da casa e os parentes nas horas livres, os vizinhos de afeto em mutirão e os
/// diaristas que a casa pode pagar. Sem hora por uma semana a obra para (evento); sem hora por meses, é abandonada e o lote volta a
/// ser livre.</summary>
[LivingCapability("BUILD_WORKS", Events = [WorldEventKind.BuildWorkStarted, WorldEventKind.BuildWorkDone, WorldEventKind.WorkStalled,
    WorldEventKind.WorkResumed, WorldEventKind.WorkAbandoned, WorldEventKind.WorkMaterialArrived, WorldEventKind.WorkWeatherLost,
    WorldEventKind.WorkMaterialShort, WorldEventKind.BuildingClosed], Consumers = ["population.dwelling", "economy.wallet", "economy.venture",
    "behavior.work-destination"])]
public sealed class BuildWorksSystem : ISimulationSystem
{
    public const string SystemName = "build-works";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.StreetsOn) return;
        BuildWorks.Tick(world, ctx);
        UnsafeBuildings.Daily(world); // #754
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload is { } payload) UnsafeBuildings.Handle(world, ctx, payload); // #754: a interdição ou o desabamento
    }
}

public static class BuildWorks
{
    public static void Tick(WorldState world, TickContext ctx)
    {
        var ground = world.Ground!;
        var rules = world.StreetRules;
        long now = ctx.CurrentTick;
        if (ground.Builds.Count > 0)
        {
            foreach (var work in ground.Builds.OrderBy(w => w.Id).ToList())
            {
                var city = world.FindActiveCity(new CityId(work.City));
                if (city is null) { Abandon(world, ctx, work, "cidade"); continue; }
                work.City = city.Id.Value;
                if (OwnerGone(world, work)) { Abandon(world, ctx, work, MovedAway(world, work) ? "mudou-se" : "sem-dono"); continue; }
                long idle = now - work.LastProgressTick;
                if (idle > rules.SiteStaleMonths * world.Calendar.HoursPerMonth) { Abandon(world, ctx, work, "sem-mao"); continue; }
                if (!work.Stalled && idle > rules.StallDays * (long)world.Calendar.HoursPerDay)
                {
                    work.Stalled = true;
                    WorkEvents.Log(ctx, WorldEventKind.WorkStalled, work.Id, work.City, TypeOf(work), work.X, work.Y,
                        (idle / world.Calendar.HoursPerDay).ToString(System.Globalization.CultureInfo.InvariantCulture), cause: work.StartEventId);
                }
                long today = now / world.Calendar.HoursPerDay;
                // quem ajuda se acerta por semana; #149: e no dia em que o calendário chama mais gente, só por ele
                if (rules.HelpersBuild && (world.Calendar.WeekdayOf(work.Id + today) == 0 || ExtraHands(world, work, today) != ExtraHands(world, work, today - 1))) RefreshHelpers(world, work);
                if (rules.WorkDayEvents) WeatherDay(world, ctx, work); // AD-194: uma vez por dia (o sistema é diário; AD-195: antes a hora
                // da condição nunca caía no passo diário e o evento não saía)
                SiteWork.Staff(world, ctx, new WorkSite(null, null, null, work));
            }
        }
        // quem saiu do favor (casa própria, mudou, se desfez) deixa a lista
        ground.Lodgers.RemoveAll(id => world.FindHousehold(new HouseholdId(id)) is not { IsEmpty: false } h
            || h.Dwelling is not { } d || !SharesDwelling(world, h, d));
        if (rules.HouseIsWork) StartHouses(world, ctx);
        if (world.Extraordinary.Enabled || LivingWorld.Simulation.Climate.WindDamage.RulesOf(world) is not null || ground.Closed is not null) RepairWorks.Start(world, ctx); // ADR-0073, #317: só poder e vento danificam prédio; #754: e o interditado por qualquer causa
        ReturnFromLeave(world, ctx);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    /// <summary>Quem largou o ofício pela obra e já saiu da turma (a obra acabou, foi desfeita, ele saiu) volta ao lugar de antes se a
    /// oficina ainda existe, está aberta e tem vaga; senão procura trabalho como qualquer um. Quem já arrumou emprego sai da lista.</summary>
    private static void ReturnFromLeave(WorldState world, TickContext ctx)
    {
        var leave = world.Ground!.OnLeave;
        for (int i = 0; i < leave.Count;)
        {
            var npc = world.FindNpc(new NpcId(leave[i][0]));
            if (npc is { IsAlive: true, Employer: null } && SiteWork.WorkOf(world, npc) is not null) { i++; continue; } // ainda na obra
            if (npc is { IsAlive: true, Employer: null } && world.IsHeld(npc.Id)) { i++; continue; } // preso ou levado: volta quando sair, se ainda houver vaga
            var shopId = new LivingWorld.Domain.Shared.WorkplaceId(leave[i][1]);
            leave.RemoveAt(i);
            if (npc is not { IsAlive: true, Employer: null } || LivingWorld.Simulation.Population.Family.HouseholdCare.IsRetired(world, npc.Id) || world.FindWorkplace(shopId) is not { Closed: false } shop
                || shop.Employees.Count >= shop.MaxVacancies
                || (world.EconomyRules.Credit is { HiringPayrollMonths: > 0 } && !LivingWorld.Simulation.Economy.Labor.Payroll.CanPay(world, shop, LivingWorld.Simulation.Population.Trades.TradeWork.PlacedTradeOf(world, npc)))) continue; // #903: não é mão nova, a folha já o contava; só a que falhou o manda procurar outra
            // #170: o salário que cede manda mais gente da fazenda à obra; a vaga já tomada não é dele se a terra não paga mais uma mão
            if (world.EconomyRules.Reactive?.Wage is not null && !LivingWorld.Simulation.Economy.Production.CropSystem.LandNeedsHands(world, shop)) continue;
            shop.Hire(npc.Id);
            npc.Hire(shop.Id);
            npc.ChangeTrade(LivingWorld.Simulation.Population.Trades.TradeWork.PlacedTradeOf(world, npc), ctx.CurrentTick); // #96: quem virou pedreiro na licença volta ao ofício do lugar
            ctx.LogEvent(WorldEventKind.Hired, $"{npc.Id.Value}|{shop.Id.Value}", sourceSystem: SiteWork.SourceSystem);
        }
    }

    /// <summary>AD-194: com gente na turma, o dia que o tempo não deixa trabalhar no lote (chuva forte, neve, chão congelado) é
    /// registrado uma vez por episódio, e a volta quando o tempo abre.</summary>
    private static void WeatherDay(WorldState world, TickContext ctx, BuildWork work)
    {
        if (work.Fit is not null) return; // #186: debaixo de telhado
        var site = new CellCoord(work.X, work.Y);
        bool workable = LivingWorld.Simulation.Climate.WeatherNow.OutdoorWorkable(world, site);
        if (!workable && !work.WeatherLost && (work.Crew.Count > 0 || work.Helpers.Count > 0))
        {
            work.WeatherLost = true;
            WorkEvents.Log(ctx, WorldEventKind.WorkWeatherLost, work.Id, work.City, TypeOf(work), work.X, work.Y,
                LivingWorld.Simulation.Climate.WeatherNow.LostDayReason(world, site), cause: work.StartEventId);
        }
        else if (workable && work.WeatherLost)
        {
            work.WeatherLost = false;
            WorkEvents.Log(ctx, WorldEventKind.WorkResumed, work.Id, work.City, TypeOf(work), work.X, work.Y, "0|tempo", cause: work.StartEventId);
        }
    }

    internal static string TypeOf(BuildWork work) => work.Kind switch
    {
        BuildKind.House => "casa",
        BuildKind.Repair => "reparo",
        BuildKind.Granary => "celeiro",
        BuildKind.Well => "poco",
        BuildKind.Fountain => "chafariz",
        BuildKind.Refit => "reforma",
        _ => "oficina",
    };

    /// <summary>Ninguém responde pela obra. O reparo o idoso também encomenda: ele mora ali e paga.</summary>
    internal static bool OwnerGone(WorldState world, BuildWork work)
    {
        if (work.Kind == BuildKind.Granary) return FarmOf(world, work) is null; // #168: a cidade paga; some só se a fazenda some
        if (work.Kind == BuildKind.Repair && (work.Household == BuildWork.CityPays || world.FindBuilding(new BuildingId(work.Building)) is null))
            return world.FindBuilding(new BuildingId(work.Building)) is null; // a cidade é dona; sem prédio não há o que reparar
        if (work.Kind == BuildKind.Workshop) return world.FindNpc(new NpcId(work.Owner)) is not { IsAlive: true };
        if (work.ByCity || work is { Kind: BuildKind.House, Household: BuildWork.CityPays }) return false; // #194: a cidade encomenda; #1338: a casa da comuna que o fogo levou
        if (MovedAway(world, work)) return true;
        return world.FindHousehold(new HouseholdId(work.Household)) is not { } home
            || !CanOrder(world, home, elders: work.Kind == BuildKind.Repair || world.FindNpc(new NpcId(work.Owner)) is { PlayerCharacterOf: not null } or { ControllerId: not null }); // #1065: o idoso que um jogador conduz também encomenda
    }

    /// <summary>#194, #186, #218: a família que abria o poço no quintal, ou reformava a casa, já não mora nela: a obra não é mais dela.</summary>
    private static bool MovedAway(WorldState world, BuildWork work) =>
        (work.Fit is not null || work is { IsWater: true, ByCity: false }) && world.FindHousehold(new HouseholdId(work.Household)) is { IsEmpty: false } home && home.Dwelling?.Value != work.Building;

    /// <summary>A casa tem um adulto vivo (ou, com <paramref name="elders"/>, um idoso) que encomende e responda pela obra.</summary>
    internal static bool CanOrder(WorldState world, Household home, bool elders = false)
    {
        for (int i = 0; i < home.Members.Count; i++) // por índice: o enumerador da lista aloca, e a pergunta é por casa
            if (world.FindNpc(home.Members[i]) is { IsAlive: true } npc && (IsAdult(world, npc)
                || (elders && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Elder))) return true;
        return false;
    }

    internal static bool IsAdult(WorldState world, Npc npc) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Adult;

    // ---------------------------------------------------------------- casa nova

    // #147 (custo): as duas tabelas do dia, por thread, esvaziadas a cada uso: nascer e crescer de novo todo dia era 5% dos bytes por tick
    [ThreadStatic] private static Dictionary<BuildingId, int>? _tenants;
    [ThreadStatic] private static Dictionary<BuildingId, long>? _hosts;

    /// <summary>Casas que precisam de moradia, em ordem de id, uma vez por semana cada (pelo id e pelo dia): muda para uma casa vazia
    /// da cidade se houver; senão abre a obra. #923: a casa onde mora um adulto conduzido por um jogador não troca de teto nem encomenda casa sozinha;
    /// a família que está sem teto, ou ele só, ocupa uma casa vazia como qualquer outra (#908), sem pagar nada. A obra só abre se outro adulto a encomenda e paga (<see cref="OrdererOf"/>).</summary>
    private static void StartHouses(WorldState world, TickContext ctx)
    {
        long day = ctx.CurrentTick / world.Calendar.HoursPerDay;
        Dictionary<BuildingId, int>? tenants = null;
        Dictionary<BuildingId, long>? host = null;
        HashSet<long>? building = null;
        var barren = new HashSet<(CityId City, ulong Plan)>(); // o que a cidade já não comporta, até o chão mudar
        foreach (var household in world.Households)
        {
            if (world.Calendar.WeekdayOf(household.Id.Value + day) != 0 || household.IsEmpty || household.PendingRelocationCity is not null) continue;
            if (tenants is null)
            {
                (tenants, host) = (_tenants ??= [], _hosts ??= []);
                tenants.Clear();
                host.Clear();
                DwellingCapacity.TenantsByBuilding(world, tenants);
                foreach (var h in world.Households)
                    if (h.Dwelling is { } d && h is { IsEmpty: false, HostedSinceTick: null } && Houses.OpenHouses.GuestOf(world, h) is null && (!host.TryGetValue(d, out long first) || h.Id.Value < first)) host[d] = h.Id.Value;
                building = [];
                foreach (var w in world.Ground!.Builds) if (w.Kind == BuildKind.House) building.Add(w.Household);
            }
            bool builds = building!.Contains(household.Id.Value);
            if (builds && household.Dwelling is not null || LivingWorld.Simulation.Fire.FireHomes.IsAwaiting(world, household.Id.Value) || !NeedsHouse(world, household, tenants, host!)) continue;
            if (world.FindActiveCity(household.City) is not { } city) continue;
            var members = new List<Npc>();
            bool adult = false;
            foreach (var id in household.Members.OrderBy(m => m.Value))
                if (world.FindNpc(id) is { IsAlive: true } npc)
                {
                    members.Add(npc);
                    adult |= IsAdult(world, npc);
                }
            var asked = LivingWorld.Simulation.Players.LifeOfferActs.DeciderOf(world, household); // #1065: quem um jogador conduz
            bool elder = !adult && world.NeedsRules.SelfCare is { EldersSeekHouse: true } && CanOrder(world, household, elders: true); // #1068: o idoso só procura teto; a obra não
            if (builds) // #1426: sem teto, com a obra a andar devagar (sozinho e sem dinheiro leva meses), entra na casa que vagar e larga o canteiro; quem um jogador conduz decide ele
            {
                if (asked is null && (adult || elder) && TakeVacant(world, ctx, city, household, tenants, members))
                {
                    LeaveSites(world, ctx, household);
                    barren.Clear();
                }
                continue;
            }
            if (!adult && !elder && asked is null || household.Dwelling is { } roof && world.FindBuilding(roof) is not null && asked is not null) continue;
            if (asked is not null && LivingWorld.Simulation.Players.LifeOfferActs.Waiting(world, household) && BestVacant(world, city, household, tenants, members, asked) is { } vacant) // o personagem próprio escolhe
            {
                LivingWorld.Simulation.Players.LifeOfferActs.AskHouse(world, asked, vacant.House, vacant.Deal);
                continue;
            }
            if (TakeVacant(world, ctx, city, household, tenants, members)) continue;
            // #171: ninguém assina aluguel nem compra pelo corpo possuído; a casa que custa vira proposta
            if (asked is not null && world.TenureOn && BestVacant(world, city, household, tenants, members, asked) is { } priced)
                LivingWorld.Simulation.Players.LifeOfferActs.AskHouse(world, asked, priced.House, priced.Deal);
            if (elder && asked is null)
            {
                TakingIn.TryHost(world, ctx, household, elder: true); // sem casa vazia, um parente ou amigo que o queira
                continue;
            }

            if (!StartHouse(world, ctx, city, household, members, barren: barren)) continue;
            building.Add(household.Id.Value);
            barren.Clear();
        }
    }

    /// <summary>#1426: a família larga as casas que construía: todas, porque já tem onde morar, ou só as que ficaram fora de <paramref name="outside"/>, a cidade para onde se mudou.
    /// A casa alugada que o fogo levou e que outra família espera de volta continua.</summary>
    internal static void LeaveSites(WorldState world, TickContext ctx, Household household, CityId? outside = null)
    {
        if (world.Ground is null || LivingWorld.Simulation.Cities.Migration.MigrationSystem.HasConductedAdult(world, household)) return; // a obra que um jogador encomendou é ele quem larga
        foreach (var work in world.Ground.Builds.Where(w => w.Kind == BuildKind.House && w.Household == household.Id.Value && w.City != outside?.Value
            && world.Fire?.Displaced.Exists(d => d.Building == w.Building && d.Household != household.Id.Value) != true).ToList())
            Abandon(world, ctx, work, "mudou-se");
    }

    /// <summary>Precisa de casa: não tem (mora na célula, ou foi despejada), mora numa casa cheia além do que ela abriga, ou é um casal
    /// morando de favor (com <see cref="StreetRules.NeolocalCouples"/>). A família mais antiga da casa é a dona: ela não sai.</summary>
    internal static bool NeedsHouse(WorldState world, Household household, Dictionary<BuildingId, int> tenants, Dictionary<BuildingId, long> host)
    {
        if (household.Dwelling is not { } dwelling || world.FindBuilding(dwelling) is not { } house) return true;
        if (!IsCouple(world, household) && Houses.OpenHouses.GuestOf(world, household) is not null) return false; // #186: tem a cama que alugou
        if (host.GetValueOrDefault(dwelling, household.Id.Value) == household.Id.Value) return false;
        if (LivingWorld.Simulation.Population.Family.MarriageMeans.OwnsItsHouse(world, household)) return false; // #171: a casa é deles, mesmo que os pais, mais antigos nela, fiquem
        if (household.HostedSinceTick is not null) return true; // #831: acolhida porque perdeu a casa: quer a dela de volta (e nunca é a dona de onde está)
        int count = tenants.GetValueOrDefault(dwelling);
        if (count > DwellingCapacity.Of(world, house)) return true;
        // o casal que foi morar de favor com a família de onde saiu (não quem já morava no seu andar de uma casa de vários)
        return world.StreetRules.NeolocalCouples && count > 1 && world.Ground!.Lodgers.Contains(household.Id.Value) && IsCouple(world, household);
    }

    private static bool SharesDwelling(WorldState world, Household household, BuildingId dwelling)
    {
        foreach (var other in world.Households)
            if (other != household && !other.IsEmpty && other.Dwelling == dwelling) return true;
        return false;
    }

    private static bool IsCouple(WorldState world, Household household) =>
        world.FindNpc(household.Head) is { IsAlive: true, Spouse: { } spouse } && household.Members.Contains(spouse);

    /// <summary>Uma casa pronta e vazia da cidade (a do falecido, a que alguém deixou): a família muda para ela sem obra.</summary>
    private static bool TakeVacant(WorldState world, TickContext ctx, City city, Household household, Dictionary<BuildingId, int> tenants, List<Npc> members)
    {
        if (BestVacant(world, city, household, tenants, members) is not var (best, deal)) return false;
        if (deal is { } agreed) LivingWorld.Simulation.Economy.Tenure.HouseMarket.Take(world, ctx, household, best, agreed);
        if (household.Dwelling is { } old) tenants[old] = Math.Max(0, tenants.GetValueOrDefault(old) - 1);
        MoveInto(world, household, best);
        tenants[best.Id] = 1;
        return true;
    }

    private static void MoveInto(WorldState world, Household household, Building house)
    {
        world.MoveHousehold(household, house.Id, DwellingCapacity.InteriorCellOf(house, house.Position!.Value));
        Founding.FounderHouse.MovedIn(world, household, house.Id); // #195
        if (world.Careers?.TenancyOf(household.Id.Value) is null) return;
        LivingWorld.Simulation.Phones.RentalWork.Drop(world, household.Id.Value); // #1366: o contrato da casa que ficou para trás acaba
        world.CareersChanged();
    }

    /// <summary>#1065: as casas prontas e vazias da cidade que a família pode ocupar, em ordem de id.</summary>
    internal static List<Building> VacantHouses(WorldState world, City city)
    {
        var tenants = DwellingCapacity.TenantsByBuilding(world);
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        return world.Buildings.Where(b => IsVacant(world, city, b, tenants, bounds)).OrderBy(b => b.Id.Value).ToList();
    }

    private static bool IsVacant(WorldState world, City city, Building b, Dictionary<BuildingId, int> tenants, LivingWorld.Domain.Cities.Spatial.CityBounds bounds) =>
        b.City == city.Id && b.UnderWork is null && world.Careers?.Lets(b.Id.Value) != true && b.Position is { } at && (!world.CityRules.Enabled || bounds.Contains(at)) && IsHouseType(world, b.BuildingTypeId)
        && tenants.GetValueOrDefault(b.Id) == 0 && !LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, b.Id.Value)
        && !LivingWorld.Simulation.Extraordinary.Afterlife.Haunting.Shunned(world, b.Id);

    /// <summary>#1065, #171: quem um jogador conduz leva a família para a casa vazia, no mesmo trato de qualquer morador (é da família, abrigo da
    /// comuna, compra ou aluguel). O motivo, se ela já não está livre, não cabe na bolsa ou custa mais que <paramref name="most"/>, o combinado.</summary>
    internal static string? Occupy(WorldState world, TickContext ctx, Npc orderer, Household household, long building, long? most = null)
    {
        if (world.FindActiveCity(household.City) is not { } city) return "a cidade já não existe";
        if (LivingWorld.Simulation.Phones.RentalWork.Owes(world, household.Id.Value) is { } owes) return owes; // #1366
        if (VacantHouses(world, city).Find(b => b.Id.Value == building) is not { } house) return "a casa já não está vazia";
        if (world.TenureOn)
        {
            if (DealFor(world, household, house, orderer) is not { } deal) return "o preço e o aluguel não cabem no que vocês têm";
            if (most is { } agreed && deal.Price + deal.Rent > agreed) return $"o trato mudou: agora são {deal.Price + deal.Rent} moedas";
            if (!LivingWorld.Simulation.Economy.Tenure.HouseMarket.Take(world, ctx, household, house, deal, orderer)) return "o preço não cabe no que vocês têm";
        }
        MoveInto(world, household, house);
        return null;
    }

    /// <summary>#171: o trato que o dono desta casa vazia faz com a família, por ordem de <paramref name="orderer"/>; nulo se não cabe.</summary>
    internal static LivingWorld.Simulation.Economy.Tenure.HomeOffer? DealFor(WorldState world, Household household, Building house, Npc orderer) =>
        LivingWorld.Simulation.Economy.Tenure.HouseMarket.OfferFor(world, household, house,
            LivingWorld.Simulation.Economy.Tenure.HousePricing.Demand(world, house.City, LivingWorld.Simulation.Economy.Tenure.HousePricing.Tenants(world)), orderer);

    /// <summary>A casa vazia mais conveniente para esta família e o trato dela; nula se não há, ou se não compensa mudar. <paramref name="orderer"/>:
    /// quem um jogador conduz e responderia pela compra ou pelo aluguel.</summary>
    private static (Building House, LivingWorld.Simulation.Economy.Tenure.HomeOffer? Deal)? BestVacant(WorldState world, City city, Household household, Dictionary<BuildingId, int> tenants, List<Npc> members, Npc? orderer = null)
    {
        // a mais conveniente das vazias para quem vai morar (água, mercado, trabalho de cada um), não a primeira
        Building? best = null;
        double bestCost = double.MaxValue;
        HomePlaces? places = null;
        double? quarter = null;
        LivingWorld.Simulation.Economy.Tenure.HomeOffer? deal = null; // #171: a casa vazia tem dono: comprar, alugar, ou é de parente
        double demand = 0;
        // só as de dentro da cidade de agora: morar na casa largada fora dela vira aglomerado e funda cidade-filha longe do trabalho
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        foreach (var b in world.Buildings.OrderBy(b => b.Id.Value))
        {
            if (!IsVacant(world, city, b, tenants, bounds)) continue;
            places ??= HomePlaces.Of(world, city.Id, members);
            quarter ??= QuarterYearly(world, city, bounds, members);
            LivingWorld.Simulation.Economy.Tenure.HomeOffer? offer = null;
            if (world.TenureOn)
            {
                if (demand == 0) demand = LivingWorld.Simulation.Economy.Tenure.HousePricing.Demand(world, city.Id, tenants);
                offer = LivingWorld.Simulation.Economy.Tenure.HouseMarket.OfferFor(world, household, b, demand, orderer);
                if (offer is null) continue;
            }
            double cost = (offer?.Yearly ?? 0) + places.YearlyCost(world, b.Position!.Value) + quarter.Value * Quarter.PlaceSqualor(world, b) + WorkPlaces.NuisanceYearly(world, b.Position.Value) // #195
                - Crafts.BuildingCraftWorks.Worth(world, b, members.Count); // #218: a casa bem feita vale a ida mais longa
            if (cost >= bestCost) continue;
            best = b;
            bestCost = cost;
            deal = offer;
        }
        return best is null || !WorthMoving(world, household, places!, bestCost, quarter ?? 0) ? null : (best, deal);
    }

    /// <summary>#1065: o que a casa encomendada custaria a esta família: o lote, o foro do quintal e o que ela tem.</summary>
    internal sealed class HouseQuote
    {
        public LivingWorld.Domain.Geography.CellCoord? At { get; set; }
        public long Fee { get; set; }
        public long Means { get; set; }
    }

    internal static bool IsHouseType(WorldState world, int typeId) =>
        typeId == LivingWorld.Simulation.Population.PopulationSeeder.InitialHouseBuildingTypeId
        || (world.CityCatalog.BuildingRecipes.TryGetValue(typeId, out var r) && r.HousingCapacityProvided > 0 && r.Workplace is null
            && r.Lodging is null);

    /// <summary>A casa que a família constrói: a que o cenário desenha em <c>Rooms.shapes</c> (#1367: com apartamentos no mundo, ela não
    /// encomenda um prédio inteiro), senão a primeira receita só de moradia, senão a casa comum.</summary>
    internal static int HouseTypeOf(WorldState world)
    {
        const int house = LivingWorld.Simulation.Population.PopulationSeeder.InitialHouseBuildingTypeId;
        if (world.ObjectCatalog?.Rooms?.ShapeFor(house) is not null) return house;
        foreach (var (id, recipe) in world.CityCatalog.BuildingRecipes.OrderBy(kv => kv.Key))
            if (recipe.HousingCapacityProvided > 0 && recipe.Workplace is null && recipe.Lodging is null) return id;
        return house;
    }

    /// <summary>A planta da casa nova: a que o cenário declara, como a das casas do começo; sem ela, no tamanho da família (#214).</summary>
    private static BuildingShape? HouseShapeOf(WorldState world, int typeId, LotProfile profile) =>
        world.ObjectCatalog?.Rooms?.ShapeFor(typeId) ?? BuildingSizes.For(world, new BuildingId(world.NextBuildingId), typeId, profile);

    /// <summary>Quem encomenda a casa: o chefe. #923: na família de um adulto conduzido por um jogador, um adulto que ninguém conduz (o chefe, ou o de menor id); nulo se não há, e a obra espera o jogador.</summary>
    private static long? OrdererOf(WorldState world, Household household, List<Npc> members)
    {
        if (!LivingWorld.Simulation.Cities.Migration.MigrationSystem.HasConductedAdult(world, household)) return household.Head.Value;
        return members.Where(n => n.ControllerId is null && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) is not LifeStage.Child)
            .OrderBy(n => n.Id != household.Head).ThenBy(n => n.Id.Value).FirstOrDefault()?.Id.Value;
    }

    /// <summary>#923: o preço de uma casa na cidade: as horas dela na diária de hoje e o material de quem vende mais barato (sem quem venda, busca-se na natureza).</summary>
    internal static long PriceOf(WorldState world, City city)
    {
        var resource = new ResourceType(world.StreetRules.HouseMaterialResourceId);
        long unit = !world.StreetRules.MaterialOnSite ? 0 : world.Workplaces.Where(w => w.City == city.Id && !w.Closed && w.Stock.GetValueOrDefault(resource) > 0)
            .Select(w => w.Prices.GetValueOrDefault(resource)).Where(p => p > 0).DefaultIfEmpty(0).Min();
        return RepairWorks.CostOf(world, 1000) + unit * world.StreetRules.HouseMaterialUnits;
    }

    /// <summary>Abre a obra da casa: o lote pelo perfil da família (ofício, tamanho, meios), o quintal só se ela pode pagar o foro da
    /// terra dele (senão o lote sem quintal), o material comprado se alguém vende e ela pode pagar (senão buscado na natureza) e as
    /// horas = casa + quintal + material. O canteiro ocupa o lote desde já.</summary>
    internal static bool StartHouse(WorldState world, TickContext ctx, City city, Household household, List<Npc> members, long? by = null, HouseQuote? quote = null,
        HashSet<(CityId City, ulong Plan)>? barren = null)
    {
        if ((by ?? OrdererOf(world, household, members)) is not { } orderer) return false;
        var rules = world.StreetRules;
        long now = ctx.CurrentTick;
        int typeId = HouseTypeOf(world);
        var profile = LotProfiles.ForHousehold(world, city.Id, members);
        var wanted = HouseShapeOf(world, typeId, profile);
        var shape = wanted;
        var candidate = new Building(new BuildingId(world.NextBuildingId), city.Id, typeId, now, shape: shape);
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        long dayWage = PavingDecision.DayWage(world);
        long means = PavingDecision.MeansOf(world, household.Id.Value, orderer);
        long budget = Math.Max(0, means - dayWage * rules.SiteReserveDays);
        if (by is null && LivingWorld.Simulation.Cities.Migration.MigrationSystem.HasConductedAdult(world, household))
        {
            // #923: sem o dinheiro de quem é conduzido, os outros precisam cobrir a casa inteira; o que sobra do preço é o que o quintal pode custar
            long left = means - PriceOf(world, city);
            if (left < 0) return false;
            budget = Math.Min(budget, left);
        }
        // a família escolhe o lote entre os possíveis pelo que ele custa a ela: as idas de cada dia (água, mercado, o trabalho de
        // cada um) pelo valor da hora nos anos da casa, mais o foro do quintal; o quintal que ela não pode pagar fica de fora
        var places = HomePlaces.Of(world, city.Id, members);
        double quarter = QuarterYearly(world, city, bounds, members); // AD-192: o que a sujeira do lugar pesa para esta família, por ano
        (CellCoord Position, int Orientation, int Croft)? chosen = null;
        int croftArea = 0;
        long fee = 0;
        double best = double.MaxValue;
        bool first = Founding.FounderHouse.Awaits(world, city, household); // #195: quem fundou escolhe primeiro: o lote mais perto do largo
        int depth = int.MaxValue;
        // #214: sem lote para a casa que quer, a família aceita a casa menor antes de seguir apertada
        foreach (var option in BuildingSizes.Choices(world, typeId, wanted))
        {
            if (chosen is not null) break;
            shape = option;
            candidate = new Building(candidate.Id, city.Id, typeId, now, shape: shape);
            for (int level = 0; level <= 1; level++)
                foreach (var lot in CityOccupancy.CandidateLots(world, city, bounds, candidate.Id, typeId, 0, profile, level, rules.LotChoices, places.Anchors(world), shape, barren))
                {
                    int area = CroftArea(candidate, lot.Orientation, lot.Croft);
                    long lotFee = rules.CroftFeeDaysPerCell * dayWage * area;
                    if (lotFee > budget) continue;
                    double cost = (places.YearlyCost(world, lot.Origin) + WorkPlaces.NuisanceYearly(world, lot.Origin)) * rules.PaybackYears + lotFee;
                    if (quarter > 0)
                        cost += quarter * rules.PaybackYears * Quarter.SiteSqualor(world, lot.Origin,
                            BuildingFootprintGenerator.Generate(candidate.Id, typeId, lot.Orientation, shape), lot.Croft);
                    int steps = first ? Founding.FounderHouse.StreetDepth(world, city, lot.Origin, BuildingFootprintGenerator.Generate(candidate.Id, typeId, lot.Orientation, shape)) : 0;
                    if (steps > depth || (steps == depth || !first) && cost >= best) continue;
                    depth = steps;
                    best = cost;
                    chosen = (lot.Origin, lot.Orientation, lot.Croft);
                    croftArea = area;
                    fee = lotFee;
                }
        }
        if (quote is not null) // #1065: só a conta, sem abrir nada
        {
            (quote.At, quote.Fee, quote.Means) = (chosen?.Position, fee, means);
            return chosen is not null;
        }
        if (chosen is null) return false; // sem lote de rua que a casa possa ter: segue apertada
        if (by is null && !WorthMoving(world, household, places, (best - fee) / Math.Max(1, rules.PaybackYears), quarter)) return false; // longe demais: vale mais seguir apertada onde está
        if (fee > 0 && PavingDecision.PayFrom(world, ctx, city, [household.Id.Value], fee, orderer))
        {
            city.CreditTreasury(new Money(fee));
            world.RecordTreasury(city.Id, now, revenue: fee, spending: 0);
        }
        else fee = 0;
        var site = chosen.Value;
        // AD-194: com o material no canteiro, ele chega carga por carga pelas horas da obra; sem a regra, vira horas na abertura
        var (materialHours, spent) = rules.MaterialOnSite ? (0L, 0L) : Material(world, ctx, city, household, site.Position, budget - fee, orderer);
        long hours = rules.HouseHours + (long)croftArea * rules.CroftHoursPerCell + materialHours;
        var craft = Crafts.BuildingCraftWorks.ForNewHouse(world, city, site.Position, members.Count, budget - fee - spent); // #218
        hours += craft.Hours;
        var work = Open(world, ctx, city, BuildKind.House, typeId, site.Position, site.Orientation, site.Croft, household.Id.Value,
            orderer, hours, spent + fee, $"{household.Id.Value}|{hours}|{croftArea}|{spent + fee}", shape);
        if (craft.Parts.Count > 0)
        {
            work.Fabric = craft.Parts;
            if (work.MaterialNeeded > 0) work.MaterialNeeded += craft.Units;
        }
        return true;
    }

    /// <summary>AD-194 (diagnóstico, só leitura): por que a casa não abre obra agora — <c>ok</c>, <c>nao-precisa</c>, <c>sem-adulto</c>,
    /// <c>sem-lote</c> (nenhum lote de rua cujo foro ela pague), <c>nao-compensa</c> (as idas do lote novo passam do que vale a casa
    /// própria) com os custos.</summary>
    internal static string WhyNoHouse(WorldState world, Household household)
    {
        var tenants = DwellingCapacity.TenantsByBuilding(world);
        var host = new Dictionary<BuildingId, long>();
        foreach (var h in world.Households)
            if (h.Dwelling is { } d && h is { IsEmpty: false, HostedSinceTick: null } && Houses.OpenHouses.GuestOf(world, h) is null && (!host.TryGetValue(d, out long first) || h.Id.Value < first)) host[d] = h.Id.Value;
        if (!NeedsHouse(world, household, tenants, host)) return "nao-precisa";
        if (world.FindActiveCity(household.City) is not { } city) return "sem-cidade";
        var members = household.Members.Select(world.FindNpc).Where(n => n is { IsAlive: true }).Cast<Npc>().ToList();
        if (!members.Any(n => IsAdult(world, n))) return "sem-adulto";
        var rules = world.StreetRules;
        int typeId = HouseTypeOf(world);
        var profile = LotProfiles.ForHousehold(world, city.Id, members);
        var shape = HouseShapeOf(world, typeId, profile);
        var candidate = new Building(new BuildingId(world.NextBuildingId), city.Id, typeId, world.CurrentDate.TotalHours, shape: shape);
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        long dayWage = PavingDecision.DayWage(world);
        long budget = Math.Max(0, PavingDecision.MeansOf(world, household.Id.Value) - dayWage * rules.SiteReserveDays);
        var places = HomePlaces.Of(world, city.Id, members);
        double best = double.MaxValue;
        long bestFee = 0;
        int lots = 0;
        foreach (var option in BuildingSizes.Choices(world, typeId, shape))
        {
            if (best != double.MaxValue) break; // #214: a mesma ordem de StartHouse (a casa que quer, depois a menor)
            shape = option;
            candidate = new Building(candidate.Id, city.Id, typeId, world.CurrentDate.TotalHours, shape: shape);
            for (int level = 0; level <= 1; level++)
                foreach (var lot in CityOccupancy.CandidateLots(world, city, bounds, candidate.Id, typeId, 0, profile, level, rules.LotChoices, places.Anchors(world), shape))
                {
                    lots++;
                    long lotFee = rules.CroftFeeDaysPerCell * dayWage * CroftArea(candidate, lot.Orientation, lot.Croft);
                    if (lotFee > budget) continue;
                    double cost = (places.YearlyCost(world, lot.Origin) + WorkPlaces.NuisanceYearly(world, lot.Origin)) * rules.PaybackYears + lotFee;
                    if (cost < best) { best = cost; bestFee = lotFee; }
                }
        }
        if (best == double.MaxValue)
        {
            var network = CityStreets.Of(world, city);
            int free = 0;
            foreach (var cell in network.Cells)
                if (bounds.Contains(cell)) free++;
            var whole = new LivingWorld.Domain.Cities.Spatial.CityBounds(new CellCoord(0, 0), world.Map.Width, world.Map.Height);
            int anywhere = CityOccupancy.CandidateLots(world, city, whole, candidate.Id, typeId, 0, profile, 0, rules.LotChoices, shape: shape).Count;
            return $"sem-lote lotes={lots} semLimite={anywhere} orcamento={budget} rede={network.Count} redeNosLimites={free} limites={bounds.Width}x{bounds.Height} predios={world.Buildings.Count(b => b.City == city.Id)}";
        }
        double newCost = (best - bestFee) / Math.Max(1, rules.PaybackYears);
        double own = rules.OwnHomeDaysPerYear * (double)dayWage * Math.Max(1, household.Members.Count);
        double now = household.Dwelling is null ? 0 : places.YearlyCost(world, household.Location);
        return WorthMoving(world, household, places, newCost, QuarterYearly(world, city, bounds, members))
            ? $"ok novo={newCost:F0} agora={now:F0} casaPropria={own:F0}"
            : $"nao-compensa novo={newCost:F0} agora={now:F0} casaPropria={own:F0}";
    }

    /// <summary>Mudar vale a pena? Quem não tem casa muda sempre. Quem mora (de favor, apertado) compara: as idas de cada dia do lugar
    /// novo contra as de onde está, mais o que vale ter a casa própria (<see cref="StreetRules.OwnHomeDaysPerYear"/> dias de jornal
    /// por ano por morador). Uma casa a horas do trabalho e da água não compensa: a família segue onde está.</summary>
    private static bool WorthMoving(WorldState world, Household household, HomePlaces places, double newCost, double quarter)
    {
        if (household.Dwelling is null) return true;
        double own = world.StreetRules.OwnHomeDaysPerYear * (double)PavingDecision.DayWage(world) * Math.Max(1, household.Members.Count);
        // AD-192: a sujeira de onde mora agora (apinhada de favor, colada, sem água boa) também pesa contra ficar
        double here = quarter > 0 ? quarter * Math.Min(1, Quarter.HomeSqualor(world, household)) : 0;
        return newCost <= places.YearlyCost(world, household.Location) + here + own;
    }

    /// <summary>AD-192: quanto a sujeira pesa, por ano e por ponto de sujeira, na escolha de onde morar desta família: dias de jornal por
    /// morador × a aversão média dos adultos ao bairro sujo (sem a curiosidade); 0 com a chave desligada.</summary>
    internal static double QuarterYearly(WorldState world, City city, LivingWorld.Domain.Cities.Spatial.CityBounds bounds, List<Npc> members)
    {
        var rules = world.StreetRules;
        if (!rules.QuarterInLotChoice) return 0;
        double aversion = Quarter.HouseholdAversion(world, members, city, bounds);
        return aversion * rules.QuarterDaysPerYear * PavingDecision.DayWage(world) * Math.Max(1, members.Count);
    }

    private static int CroftArea(Building candidate, int orientation, int croft)
    {
        if (croft <= 0) return 0;
        var shape = BuildingFootprintGenerator.Generate(candidate.Id, candidate.BuildingTypeId, orientation, candidate.Shape);
        int spanX = shape.Max(c => c.Cell.X) - shape.Min(c => c.Cell.X) + 1;
        int spanY = shape.Max(c => c.Cell.Y) - shape.Min(c => c.Cell.Y) + 1;
        return croft * (orientation % 2 == 0 ? spanX : spanY);
    }

    /// <summary>Material da casa: comprado de quem vende na cidade (o mais barato, desempate por id) se a casa pode pagar tudo, e então
    /// só as viagens de carregar até o lote; senão as horas de buscar na natureza.</summary>
    private static (long Hours, long Spent) Material(WorldState world, TickContext ctx, City city, Household household, CellCoord site, long budget, long orderer)
    {
        var rules = world.StreetRules;
        var resource = new ResourceType(rules.HouseMaterialResourceId);
        long units = rules.HouseMaterialUnits;
        LivingWorld.Domain.Economy.Workplace? seller = null;
        long price = 0;
        foreach (var w in world.Workplaces)
        {
            if (w.City != city.Id || w.Closed || w.Stock.GetValueOrDefault(resource) < units || !w.Prices.TryGetValue(resource, out long p) || p <= 0) continue;
            if (seller is null || p < price || (p == price && w.Id.Value < seller.Id.Value)) { seller = w; price = p; }
        }
        if (seller is null || units <= 0 || units * price > budget
            || !PavingDecision.PayFrom(world, ctx, city, [household.Id.Value], units * price, orderer)) return (rules.HouseGatherHours, 0);
        seller.Withdraw(resource, units);
        seller.CreditTreasury(new Money(units * price));
        world.RecordResourceConsumed(resource, units);
        long loads = (units + Math.Max(1, rules.BuildUnitsPerLoad) - 1) / Math.Max(1, rules.BuildUnitsPerLoad);
        double trip = StreetRoutes.CostOf(world, seller.Location, site).Cost
            * LivingWorld.Simulation.Emergence.Mobility.LoadFactorOfKg(rules, rules.SiteLoadKg)
            + StreetRoutes.CostOf(world, site, seller.Location).Cost;
        return ((long)Math.Ceiling(loads * trip), units * price);
    }

    /// <summary>Abre uma obra encomendada: o canteiro no lote (o prédio com <c>UnderWork</c>), a obra na lista e o evento.</summary>
    internal static BuildWork Open(WorldState world, TickContext ctx, City city, BuildKind kind, int typeId, CellCoord position, int orientation,
        int croft, long household, long owner, long hours, long spent, string payload, BuildingShape? shape = null)
    {
        long id = world.Ground!.NextWorkId++;
        var canteiro = new Building(world.NextBuildingIdAndAdvance(), city.Id, typeId, ctx.CurrentTick, position, orientation, croftCells: croft, shape: shape) { UnderWork = id };
        world.AddBuilding(canteiro);
        return OpenOn(world, ctx, city, kind, canteiro, position, croft, household, owner, hours, spent, payload);
    }

    /// <summary>#210: a casa que o fogo levou volta a ser canteiro no mesmo lote (a mesma planta e o mesmo dono): as horas são as da casa na
    /// parte que queimou mais o dano que ela já tinha (vento, golpe), e o material, o mutirão e o fim são os de toda obra.</summary>
    internal static BuildWork Rebuild(WorldState world, TickContext ctx, City city, Building ruin, (long Household, long Owner) payer, int burntPm, long cause, string why = "fogo")
    {
        foreach (var repair in world.Ground!.Builds.Where(w => w.Building == ruin.Id.Value).ToList()) Abandon(world, ctx, repair, why); // ADR-0073: o reparo aberto não vale mais: a casa inteira se refaz
        long lostPm = Math.Min(1000, burntPm + ruin.DamagePm);
        ruin.Mend(ruin.DamagePm);
        ruin.UnderWork = world.Ground!.NextWorkId++;
        Building.TouchLayoutVersion();
        // #218: refeita, a casa leva o que a cidade já sabe fazer e quem paga pode; a comuna ergue a casa de sempre
        var craft = world.FindHousehold(new HouseholdId(payer.Household)) is { } pays
            ? Crafts.BuildingCraftWorks.ForNewHouse(world, city, ruin.Position!.Value, pays.Members.Count, PavingDecision.MeansOf(world, payer.Household)) : ([], 0, 0);
        long hours = Math.Max(1, world.StreetRules.HouseHours * lostPm / 1000) + craft.Hours;
        var work = OpenOn(world, ctx, city, BuildKind.House, ruin, ruin.Position!.Value, ruin.CroftCells ?? 0, payer.Household, payer.Owner, hours, 0,
            $"{payer.Household}|{hours}|0|0", cause);
        if (craft.Parts.Count > 0) work.Fabric = craft.Parts;
        if (craft.Parts.Count > 0 && work.MaterialNeeded > 0) work.MaterialNeeded += craft.Units;
        return work;
    }

    private static BuildWork OpenOn(WorldState world, TickContext ctx, City city, BuildKind kind, Building canteiro, CellCoord position, int croft,
        long household, long owner, long hours, long spent, string payload, long? cause = null)
    {
        long now = ctx.CurrentTick;
        return Register(world, ctx, new BuildWork
        {
            Id = canteiro.UnderWork!.Value,
            City = city.Id.Value,
            Kind = kind,
            Building = canteiro.Id.Value,
            X = position.X,
            Y = position.Y,
            Croft = croft,
            Household = household,
            Owner = owner,
            HoursTotal = Math.Max(1, hours),
            HoursLeft = Math.Max(1, hours),
            Spent = spent,
            StartTick = now,
            LastProgressTick = now,
        }, payload, cause);
    }

    /// <summary>Põe a obra na lista com o material dela, o evento de início e quem ajuda.</summary>
    internal static BuildWork Register(WorldState world, TickContext ctx, BuildWork work, string payload, long? cause = null)
    {
        WorkMaterial.Plan(world, work); // AD-194
        Begin(world, ctx, work, payload, cause);
        return work;
    }

    /// <summary>#186: abre uma obra dentro de um prédio pronto: sem canteiro nem lote novo, e o prédio segue em uso.</summary>
    internal static BuildWork OpenInside(WorldState world, TickContext ctx, City city, Building building, CellCoord at, long household, long owner,
        long hours, long units, Houses.HouseFit fit, string payload, BuildKind kind = BuildKind.Refit)
    {
        long now = ctx.CurrentTick;
        var work = new BuildWork
        {
            Id = world.Ground!.NextWorkId++,
            City = city.Id.Value,
            Kind = kind,
            Building = building.Id.Value,
            X = at.X,
            Y = at.Y,
            Household = household,
            Owner = owner,
            HoursTotal = Math.Max(1, hours),
            HoursLeft = Math.Max(1, hours),
            StartTick = now,
            LastProgressTick = now,
            Fit = fit,
        };
        WorkMaterial.Plan(world, work);
        if (work.MaterialNeeded > 0) work.MaterialNeeded = units;
        Begin(world, ctx, work, payload);
        return work;
    }

    private static void Begin(WorldState world, TickContext ctx, BuildWork work, string payload, long? cause = null)
    {
        world.Ground!.Builds.Add(work);
        work.StartEventId = WorkEvents.Log(ctx, WorldEventKind.BuildWorkStarted, work.Id, work.City, TypeOf(work), work.X, work.Y, payload, cause: cause);
        if (world.StreetRules.HelpersBuild) RefreshHelpers(world, work);
        SiteWork.Touch(world);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    // ---------------------------------------------------------------- quem trabalha

    /// <summary>#149: os ajudantes a mais do dia no calendário social de quem encomenda (0 num dia comum).</summary>
    private static int ExtraHands(WorldState world, BuildWork work, long day)
    {
        if (world.ActionCatalog.Rhythm?.Calendar is null || world.FindHousehold(new HouseholdId(work.Household)) is not { Members: { Count: > 0 } members }) return 0;
        return world.FindNpc(members[0]) is { } npc ? LivingWorld.Simulation.Behavior.Needs.SocialDays.Builders(world, day, npc.Culture.Id) : 0;
    }

    /// <summary>Os ajudantes sem jornal da obra: os adultos da casa que encomenda (sempre), e até <see cref="StreetRules.HelpersMax"/>
    /// parentes (pais, filhos, irmãos) e vizinhos de afeto da cidade que querem: vontade = (1 o parente, afeto/100 o vizinho) ×
    /// (meio + metade da generosidade) × a parte das horas livres que a ida deixa − metade da necessidade da própria casa (quem
    /// precisa de jornal vai à obra paga), a partir de <see cref="StreetRules.HelpMin"/>. Quem já trabalha noutra obra, não. #194: na obra
    /// de água da cidade, no lugar da família e dos parentes, quem vai tirar água dela.</summary>
    internal static void RefreshHelpers(WorldState world, BuildWork work)
    {
        var rules = world.StreetRules;
        int most = rules.HelpersMax > 0 ? rules.HelpersMax + ExtraHands(world, work, world.CurrentDate.TotalHours / world.Calendar.HoursPerDay) : 0;
        var cityId = new CityId(work.City);
        var helpers = new List<long>();
        var adults = new List<Npc>();
        if (world.FindHousehold(new HouseholdId(work.Household)) is { } home)
            foreach (var id in home.Members.OrderBy(m => m.Value))
                if (world.FindNpc(id) is { IsAlive: true } npc && npc.City == cityId && IsAdult(world, npc))
                {
                    adults.Add(npc);
                    if (Free(world, npc, work) && !Nursing(world, npc)) helpers.Add(npc.Id.Value);
                }
        if ((adults.Count > 0 || work.ByCity) && most > 0)
        {
            var site = new CellCoord(work.X, work.Y);
            var willing = new List<(double Value, long Id)>();
            var seen = new HashSet<long>(adults.Select(a => a.Id.Value));
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.City != cityId || seen.Contains(npc.Id.Value) || !IsAdult(world, npc) || !Kin(adults, npc)) continue;
                seen.Add(npc.Id.Value);
                Consider(world, work, npc, 1.0, site, willing);
            }
            foreach (var member in adults)
            {
                var targets = world.RelationshipTargetsOf(member.Id);
                var relations = world.RelationshipsFrom(member.Id);
                if (relations is null) continue;
                for (int i = 0; i < targets.Count; i++)
                {
                    if (relations[i].Affection < rules.MutiraoAffection || !seen.Add(targets[i].Value)) continue;
                    if (world.FindNpc(targets[i]) is not { IsAlive: true } friend || friend.City != cityId || !IsAdult(world, friend)) continue;
                    Consider(world, work, friend, relations[i].Affection / 100.0, site, willing);
                }
            }
            foreach (long debtor in WorkFavors.Debtors(world, work.Household)) // #206: as casas que esta já ajudou
                if (world.FindHousehold(new HouseholdId(debtor)) is { } theirs)
                    foreach (var id in theirs.Members.OrderBy(m => m.Value))
                        if (seen.Add(id.Value) && world.FindNpc(id) is { IsAlive: true } owes && owes.City == cityId && IsAdult(world, owes))
                            Consider(world, work, owes, 0, site, willing);
            if (work.ByCity)
                foreach (var (neighbour, bond) in Wells.WellWorks.Users(world, work))
                    if (IsAdult(world, neighbour)) Consider(world, work, neighbour, bond, site, willing);
            willing.Sort((a, b) => a.Value != b.Value ? b.Value.CompareTo(a.Value) : a.Id.CompareTo(b.Id));
            for (int i = 0; i < willing.Count && i < most; i++) helpers.Add(willing[i].Id);
            // AD-195: dia de mutirão para a família da casa (a obra é dela) e para quem quer muito (vontade ≥ MutiraoDayMin)
            var strong = new List<long>();
            if (rules.MutiraoDays)
            {
                foreach (var a in adults) if (helpers.Contains(a.Id.Value)) strong.Add(a.Id.Value);
                for (int i = 0; i < willing.Count && i < most; i++)
                    if (willing[i].Value >= rules.MutiraoDayMin) strong.Add(willing[i].Id);
                strong.Sort();
            }
            if (!strong.SequenceEqual(work.Mutirao))
            {
                work.Mutirao = strong;
                SiteWork.Touch(world);
            }
        }
        if (!helpers.SequenceEqual(work.Helpers))
        {
            work.Helpers = helpers;
            SiteWork.Touch(world);
        }
    }

    /// <summary>Ninguém o prende, não está na turma paga de nenhuma obra nem ajudando outra (a primeira que o pegou fica com ele).</summary>
    private static bool Free(WorldState world, Npc npc, BuildWork work)
    {
        if (SiteWork.WorkOf(world, npc) is not null || world.IsHeld(npc.Id) // #165: nem o preso
            || LivingWorld.Simulation.Population.Family.HouseholdCare.IsRetired(world, npc.Id)) return false; // #151: obra é trabalho pesado
        var other = SiteWork.HelpOf(world, npc);
        return other is null || ReferenceEquals(other, work);
    }

    private static void Consider(WorldState world, BuildWork work, Npc npc, double bond, CellCoord site, List<(double, long)> willing)
    {
        if (!Free(world, npc, work) || Nursing(world, npc)) return;
        // quem levanta a própria casa (ou oficina) trabalha nela, não na dos outros
        foreach (var other in world.Ground!.Builds)
            if (!ReferenceEquals(other, work) && npc.Household is { } own && other.Household == own.Value) return;
        var rules = world.StreetRules;
        var from = npc.Household is { } h && world.FindHousehold(h) is { } home ? home.Location : npc.CurrentLocation;
        double free = Math.Max(1, rules.CrewHoursPerDay); // o dia de mutirão (domingo, dia santo, a entressafra)
        double share = (free - 2 * StreetRoutes.CostOf(world, from, site).Cost) / free;
        if (!(share > 0)) return;
        double need = NeedOf(world, npc);
        bond += WorkFavors.Pull(world, npc, work); // #206: quem deve favor a esta casa quer ajudar de volta
        double hunger = WorkFavors.CanFeed(world, work) ? 0.35 : 0.5; // a mesa de quem recebe pesa: com fome em casa, vai a quem dá de comer
        double value = bond * (0.5 + npc.Personality.Altruism / 200.0) * share - hunger * need;
        if (value >= rules.HelpMin) willing.Add((value, npc.Id.Value));
    }

    /// <summary>Mãe com filho de colo (menos de um ano) na casa: amamenta e cuida, não vai à obra nas horas livres.</summary>
    private static bool Nursing(WorldState world, Npc npc)
    {
        if (npc.Sex != Sex.Female || npc.Household is not { } h || world.FindHousehold(h) is not { } home) return false;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } kid && kid.MotherId == npc.Id && kid.AgeYears(world.CurrentDate) < 1) return true;
        return false;
    }

    /// <summary>Necessidade de moeda da casa do NPC (0–1): o que falta para a reserva de jornal.</summary>
    private static double NeedOf(WorldState world, Npc npc)
    {
        long reserve = PavingDecision.DayWage(world) * world.StreetRules.SiteReserveDays;
        if (reserve <= 0) return 0;
        long means = npc.Household is { } h ? PavingDecision.MeansOf(world, h.Value) : npc.Wallet.Amount;
        return Math.Clamp(1.0 - (double)means / reserve, 0, 1);
    }

    private static bool Kin(List<Npc> adults, Npc npc)
    {
        foreach (var a in adults)
        {
            if (a.Id == npc.Id) continue;
            if (a.MotherId == npc.Id || a.FatherId == npc.Id || npc.MotherId == a.Id || npc.FatherId == a.Id) return true;
            if ((a.MotherId is { } m && npc.MotherId == m) || (a.FatherId is { } f && npc.FatherId == f)) return true;
        }
        return false;
    }

    /// <summary>É parente (pai, mãe, filho, irmão) de algum adulto da casa que encomenda.</summary>
    internal static bool IsKin(WorldState world, Npc npc, BuildWork work)
    {
        if (world.FindHousehold(new HouseholdId(work.Household)) is not { } home) return false;
        var adults = new List<Npc>();
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } m && m.Id != npc.Id) adults.Add(m);
        return Kin(adults, npc);
    }

    // ---------------------------------------------------------------- andamento, fim e abandono

    /// <summary>Horas de alguém na obra: descontam o que falta (a força de quem tem rende mais), contam para a turma paga ou para a ajuda,
    /// retomam a obra parada e, no fim, a terminam.</summary>
    internal static void Progress(WorldState world, TickContext ctx, BuildWork work, Npc npc, long hours, long paid, long now, bool atSite = true)
    {
        if (hours <= 0 || !world.Ground!.Builds.Contains(work)) return;
        long done = (long)Math.Round(hours * LivingWorld.Simulation.Extraordinary.Mechanics.AttributeMechanic.StrengthMultiplier(world, npc)
            * SiteWork.CraftOf(world, npc), MidpointRounding.AwayFromZero);
        if (atSite) Felling.Practice(world, npc, hours); // #169: quem levanta parede aprende a levantar
        // AD-194: a parede só sobe com material no lote; AD-195: as horas de quem estava na fonte da viagem não sobem parede
        done = atSite ? WorkMaterial.Spend(world, ctx, work, npc, done) : 0;
        work.HoursLeft -= done;
        if (paid > 0) { work.HoursByCrew += hours; work.Paid += paid; }
        else work.HoursByHelpers += hours;
        if (work.Stalled)
        {
            work.Stalled = false;
            WorkEvents.Log(ctx, WorldEventKind.WorkResumed, work.Id, work.City, TypeOf(work), work.X, work.Y,
                ((now - work.LastProgressTick) / world.Calendar.HoursPerDay).ToString(System.Globalization.CultureInfo.InvariantCulture), cause: work.StartEventId);
        }
        work.LastProgressTick = now;
        if (work.HoursLeft <= 0) Finish(world, ctx, work);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    /// <summary>A obra acabou: o prédio passa a existir; a família muda para a casa nova, ou a oficina abre com o fundador nela.</summary>
    internal static void Finish(WorldState world, TickContext ctx, BuildWork work)
    {
        var ground = world.Ground!;
        long now = ctx.CurrentTick;
        ground.Builds.Remove(work);
        ground.BuildsDone++;
        WorkFavors.Remember(world, ctx, work); // #206
        WorkMaterial.ReturnLeftover(world, work); // AD-194
        WorkHaul.Release(world, work); // AD-195: quem estava com carga a leva para casa
        SiteWork.Touch(world);
        if (work.IsWater)
        {
            long ready = WorkEvents.Log(ctx, WorldEventKind.BuildWorkDone, work.Id, work.City, TypeOf(work), work.X, work.Y,
                $"{work.Building}|{work.HoursByCrew}|{work.HoursByHelpers}|{work.Paid}|{(now - work.StartTick) / world.Calendar.HoursPerDay}",
                cause: work.StartEventId);
            Wells.WellWorks.Finished(world, ctx, work, ready); // #194
            return;
        }
        if (world.FindBuilding(new BuildingId(work.Building)) is not { } building) return;
        if (work.Kind == BuildKind.Granary)
        {
            FarmOf(world, work)?.RenewGranary(now);
            world.PurchaseTally.GranariesRenewed++;
            if (work.Escrow > 0) Refund(world, ctx, work); // o jornal que sobrou volta ao cofre
            LogDone(world, ctx, work, building, now);
            return;
        }
        if (work.Kind == BuildKind.Repair) RepairWorks.Finish(world, ctx, building, work);
        else if (work.Fit is null)
        {
            building.Complete(now);
            if (building.DamagePm > 0) UnsafeBuildings.Struck(world, ctx, building, 0, work.StartEventId); // #754: o que a obra levou de dano conta quando fica pronta
        }
        if (work.Fit is null) Streets.StreetGroundSystem.Occupied(world, now); // AD-192 (08d 182)
        if (work.Kind == BuildKind.House)
        {
            bool returned = LivingWorld.Simulation.Fire.FireHomes.Rehouse(world, ctx, building); // #210: a casa que o fogo levou devolve quem morava nela
            if (!returned && world.FindHousehold(new HouseholdId(work.Household)) is { IsEmpty: false } home)
            {
                world.MoveHousehold(home, building.Id, DwellingCapacity.InteriorCellOf(building, building.Position!.Value));
                Founding.FounderHouse.MovedIn(world, home, building.Id); // #195
            }
        }
        else if (work.Kind == BuildKind.Workshop) LivingWorld.Simulation.Economy.Venture.VentureFounding.OpenBuilt(world, ctx, work, building);
        long done = LogDone(world, ctx, work, building, now);
        if (work.Fit?.Part is not null) Crafts.BuildingCraftWorks.Finished(world, ctx, work, building, done); // #218
        else if (work.Kind == BuildKind.Refit) Houses.OpenHouseWorks.Finished(world, ctx, work, building, done); // #186
        else Crafts.BuildingCraftWorks.Built(world, ctx, work, building, done);
    }

    private static long LogDone(WorldState world, TickContext ctx, BuildWork work, Building building, long now) =>
        WorkEvents.Log(ctx, WorldEventKind.BuildWorkDone, work.Id, work.City, TypeOf(work), work.X, work.Y,
            $"{building.Id.Value}|{work.HoursByCrew}|{work.HoursByHelpers}|{work.Paid}|{(now - work.StartTick) / world.Calendar.HoursPerDay}",
            cause: work.StartEventId);

    /// <summary>#168: a fazenda cujo celeiro a obra reforma.</summary>
    private static LivingWorld.Domain.Economy.Workplace? FarmOf(WorldState world, BuildWork work)
    {
        foreach (var w in world.Workplaces)
            if (w.Building is { } b && b.Value == work.Building) return w;
        return null;
    }

    /// <summary>#168: abre a reforma do celeiro, paga pela cidade (o dinheiro já saiu do cofre e fica guardado na obra para a turma). O prédio
    /// já existe e continua em uso; o material vai nas horas.</summary>
    internal static void OpenGranary(WorldState world, TickContext ctx, City city, LivingWorld.Domain.Economy.Workplace farm, BuildingId barn,
        long hours, long escrow, string payload)
    {
        var ground = world.Ground!;
        var work = new BuildWork
        {
            Id = ground.NextWorkId++,
            City = city.Id.Value,
            Kind = BuildKind.Granary,
            Building = barn.Value,
            X = farm.Location.X,
            Y = farm.Location.Y,
            Household = BuildWork.CityPays,
            Owner = BuildWork.CityPays,
            HoursTotal = Math.Max(1, hours),
            HoursLeft = Math.Max(1, hours),
            Escrow = escrow,
            StartTick = ctx.CurrentTick,
            LastProgressTick = ctx.CurrentTick,
        };
        ground.Builds.Add(work);
        work.StartEventId = WorkEvents.Log(ctx, WorldEventKind.BuildWorkStarted, work.Id, work.City, TypeOf(work), work.X, work.Y, payload);
        SiteWork.Touch(world);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    /// <summary>Obra abandonada (sem mão por meses, sem dono, cidade desfeita): o canteiro sai e o lote volta a ser livre; o que o
    /// fundador guardou volta a ele (ou à casa dele, ou ao tesouro); o material comprado fica gasto.</summary>
    internal static void Abandon(WorldState world, TickContext ctx, BuildWork work, string reason)
    {
        var ground = world.Ground!;
        ground.Builds.Remove(work);
        ground.BuildsAbandoned++;
        WorkMaterial.ReturnLeftover(world, work); // AD-194: o material no lote volta a quem pagou
        WorkHaul.Release(world, work);
        SiteWork.Touch(world);
        if (world.FindBuilding(new BuildingId(work.Building)) is { UnderWork: not null } canteiro) world.RemoveBuilding(canteiro);
        if (work.Kind == BuildKind.Refit && world.FindBuilding(new BuildingId(work.Building))?.Open is { } open)
        {
            open.Growing = false;
            world.TouchBuildings();
        }
        if (work.Escrow > 0) Refund(world, ctx, work);
        foreach (long id in work.Crew)
            ctx.LogEvent(WorldEventKind.SiteWorkLeft, $"{id}|{work.Id}|desfeita", sourceSystem: SiteWork.SourceSystem);
        string why = work.IsWater && reason != "cidade" && world.StreetRules.Wells is not null ? Wells.WellWorks.Abandoned(world, ctx, work, reason == "sem-mao") : "";
        long donePm = work.HoursTotal <= 0 ? 0 : (work.HoursTotal - Math.Max(0, work.HoursLeft)) * 1000 / work.HoursTotal;
        WorkEvents.Log(ctx, WorldEventKind.WorkAbandoned, work.Id, work.City, TypeOf(work), work.X, work.Y, why.Length > 0 ? $"{reason}|{donePm}|{why}" : $"{reason}|{donePm}",
            cause: work.StartEventId);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    private static void Refund(WorldState world, TickContext ctx, BuildWork work)
    {
        long amount = work.Escrow;
        work.Escrow = 0;
        if (world.FindNpc(new NpcId(work.Owner)) is { IsAlive: true } owner) { owner.CreditWallet(new Money(amount)); return; }
        if (world.FindHousehold(new HouseholdId(work.Household)) is { } home)
            foreach (var id in home.Members.OrderBy(m => m.Value))
                if (world.FindNpc(id) is { IsAlive: true } heir) { heir.CreditWallet(new Money(amount)); return; }
        if (world.FindActiveCity(new CityId(work.City)) is { } city)
        {
            city.CreditTreasury(new Money(amount));
            world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: amount, spending: 0);
        }
    }

    /// <summary>O fundador tem uma oficina em obra (não abre outra enquanto isso).</summary>
    internal static bool HasWorkshop(WorldState world, Npc npc)
    {
        if (world.Ground is not { } ground) return false;
        foreach (var w in ground.Builds)
            if (w.Kind == BuildKind.Workshop && w.Owner == npc.Id.Value) return true;
        return false;
    }
}

/// <summary>AD-184: os lugares de todo dia de uma casa — a água (natural ou à venda), o mercado de comida e o trabalho de cada um —
/// e quanto custa, por ano, morar numa célula: as idas de cada dia (`WaterTripsPerMemberDay`, `MarketTripsPerMemberDay` por
/// morador, ida e volta ao trabalho de cada empregado) pela rota, pelo valor da hora (o jornal ÷ a jornada). O peso sai da casa:
/// quantos são, quem trabalha e onde.</summary>
internal sealed class HomePlaces
{
    private readonly List<CellCoord> _water = [], _food = [], _work = [];
    private int _members;

    public static HomePlaces Of(WorldState world, CityId city, IReadOnlyList<Npc> members)
    {
        var places = new HomePlaces { _members = Math.Max(1, members.Count) };
        var economy = world.EconomyRules;
        var water = new ResourceType(economy.WaterResourceId);
        var food = new ResourceType(economy.FoodResourceId);
        foreach (var w in world.Workplaces) // em ordem de id: o livro das oficinas só cresce no fim
        {
            if (w.City != city || w.Closed || !world.EconomyCatalog.MarketLocationTypeIds.Contains(w.LocationType.Id)) continue;
            if (w.Prices.ContainsKey(water)) places._water.Add(w.Location);
            if (w.Prices.ContainsKey(food)) places._food.Add(w.Location);
        }
        foreach (var npc in members)
            if (npc.Employer is { } e && world.FindWorkplace(e) is { } job) places._work.Add(job.Location);
        return places;
    }

    /// <summary>Os lugares de onde a casa olha os lotes: o trabalho de cada um e a água (a fonte que vende ou a da natureza).</summary>
    public IReadOnlyList<CellCoord> Anchors(WorldState world)
    {
        var anchors = new List<CellCoord>(_work);
        if (_water.Count > 0 && !anchors.Contains(_water[0])) anchors.Add(_water[0]);
        if (_food.Count > 0 && !anchors.Contains(_food[0])) anchors.Add(_food[0]);
        return anchors;
    }

    public double YearlyCost(WorldState world, CellCoord cell)
    {
        var rules = world.StreetRules;
        double Nearest(List<CellCoord> targets)
        {
            double best = double.MaxValue;
            foreach (var t in targets) best = Math.Min(best, Streets.StreetRoutes.CostOf(world, cell, t).Cost);
            return best == double.MaxValue ? 0 : best;
        }
        // a água: a fonte de verdade da AD-185 (a ida a pé pela rota, como a casa vai buscar); sem ela, o poço que vende
        double water;
        if (LivingWorld.Simulation.Economy.Supply.WaterFetch.On(world))
            water = LivingWorld.Simulation.Economy.Supply.WaterFetch.SourceAt(world, cell) is { } source ? source.Ticks : Nearest(_water) is > 0 and var sold ? sold : 24;
        else
        {
            water = Nearest(_water);
            long natural = LivingWorld.Simulation.Economy.Supply.NaturalWaterSystem.WalkToWater(world, cell, 30);
            if (natural != long.MaxValue && (natural < water || _water.Count == 0)) water = natural;
        }
        double hours = 2 * (_members * rules.WaterTripsPerMemberDay * water + _members * rules.MarketTripsPerMemberDay * Nearest(_food));
        foreach (var job in _work) hours += 2 * Streets.StreetRoutes.CostOf(world, cell, job).Cost;
        double hourValue = PavingDecision.DayWage(world) / (double)Math.Max(1, rules.CrewHoursPerDay);
        return hours * hourValue * world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear;
    }
}
