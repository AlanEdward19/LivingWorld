using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — quando o NPC acorda de novo: urgência, antecipação do trajeto, chegada.
public sealed partial class BehaviorDecisionSystem
{
    /// <summary>Tick em que a viagem em curso chega ao destino (mesma conta de <see cref="TryCompleteAction"/>);
    /// nulo se o NPC não está viajando ou se anda por poder extraordinário, que avança passo a passo.</summary>
    internal static long? TravelArrivalTick(WorldState world, Npc npc, MarketIndex marketIndex) => TravelArrival(world, npc, marketIndex)?.Tick;

    /// <summary>#353: destino e tick de chegada da viagem em curso (a conta de <see cref="TravelArrivalTick"/>).</summary>
    internal static (CellCoord To, long Tick)? TravelArrival(WorldState world, Npc npc, MarketIndex marketIndex)
    {
        if (npc.CurrentAction != ActionType.Travel) return null;
        long now = world.CurrentDate.TotalHours;
        var departed = _departure; // AD-157b: a saída acabou de calcular destino e ida (mesma pessoa, mesmo tick)
        bool known = ReferenceEquals(departed.WorldKey, world.CacheKey) && departed.Npc == npc.Id.Value && departed.AtMs == world.CurrentDate.TotalMilliseconds && departed.From == npc.TravelOrigin && departed.Purpose == npc.TravelPurpose;
        var destination = known ? departed.Destination : TravelDestinationOf(world, npc, marketIndex) ?? npc.CurrentLocation;
        if (destination == npc.CurrentLocation) return null;
        if (ExtraordinaryLocomotion.Resolve(world, npc).HasModifier) return null;

        long ticksNeeded = known ? departed.Leg : LegTicks(world, npc, npc.TravelOrigin, destination);
        return (destination, npc.ActionStartedAtTick + ticksNeeded);
    }

    /// <summary>#353: de hora em hora, a saída que ocupa mais de uma hora grava a perna (destino e a hora cheia da chegada): a pose das horas do
    /// meio sai dela (<see cref="TravelPose.Refresh"/>), no caminho e não na origem. A ida que chega no mesmo tick ou na hora seguinte não
    /// tem hora do meio: sem perna.</summary>
    internal static void SetHourlyLeg(WorldState world, Npc npc, (CellCoord To, long Tick)? arrival, long now)
    {
        if (arrival is not { } a || a.Tick - now < 2) return;
        npc.SetTravelLeg(a.To, LivingWorld.Domain.Shared.WorldMillis.FromHours(a.Tick));
        world.AliveNpcIndex.NoteHourlyLeg(npc);
    }

    /// <summary>#353: as horas que a ida ocupa no passo em curso: de hora em hora, as cheias mais perto do caminho real com a sobra das
    /// idas de antes (<see cref="Mobility.HourlyTicks(WorldState, Npc, CellCoord, CellCoord, double)"/>: a ida de segundos ocupa 0 h e
    /// chega no mesmo tick); no passo fino, a hora de cima (a viagem anda em ms; a antecipação da rotina também, #409: <see cref="CommuteLeadMs"/>).</summary>
    internal static long LegTicks(WorldState world, Npc npc, CellCoord from, CellCoord to) => world.FineTime
        ? Mobility.TravelTicks(world, npc, from, to, BodyMechanic.MovementCostMultiplier(world, npc))
        : Mobility.HourlyTicks(world, npc, from, to, BodyMechanic.MovementCostMultiplier(world, npc));

    /// <summary>AD-197h: instante (ms) em que a viagem em curso chega, no passo fino: a saída (com a fase) mais o caminho em ms
    /// (<see cref="Mobility.TravelMs"/>, a mesma conta de <see cref="TryCompleteAction"/>). Nulo como <see cref="TravelArrivalTick"/>.</summary>
    internal static long? TravelArrivalMs(WorldState world, Npc npc, MarketIndex marketIndex) => TravelLegNow(world, npc, marketIndex)?.EndMs;

    /// <summary>AD-197h: destino e chegada (ms) da viagem em curso, calculados agora. #772: a ida ao trabalho acaba no posto guardado;
    /// com <paramref name="reserve"/> (só a decisão do viajante) o posto é escolhido aqui.</summary>
    internal static (CellCoord To, long EndMs)? TravelLegNow(WorldState world, Npc npc, MarketIndex marketIndex, bool reserve = false)
    {
        if (npc.CurrentAction != ActionType.Travel) return null;
        long now = world.CurrentDate.TotalHours;
        var departed = _departure;
        bool known = ReferenceEquals(departed.WorldKey, world.CacheKey) && departed.Npc == npc.Id.Value && departed.AtMs == world.CurrentDate.TotalMilliseconds && departed.From == npc.TravelOrigin && departed.Purpose == npc.TravelPurpose;
        var destination = known ? departed.Destination : TravelDestinationOf(world, npc, marketIndex) ?? npc.CurrentLocation;
        if (destination != npc.CurrentLocation && OnHourlyLegTo(npc, destination)) return (destination, npc.TravelLegEndMs);
        if (reserve) LivingWorld.Simulation.Cities.StandReservation.Hold(world, npc, destination);
        if (destination == npc.CurrentLocation) return null;
        var end = LivingWorld.Simulation.Cities.StandReservation.EndOf(world, npc, destination);
        return (end, npc.ActionStartedAtMs
            + LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.TripMs(world, npc, npc.TravelOrigin, end)); // ADR-0073: a de quem voa ou corre por poder também é em ms
    }

    /// <summary>#660: quem saiu de hora em hora e segue para o mesmo lugar termina a ida que foi gravada (<see cref="TravelPose.HourlyLeg"/>),
    /// também depois de o mundo passar ao passo fino. Refazer a conta em ms quando a pessoa acorda no meio do caminho trocava a chegada e
    /// a forma da rota: ela saltava.</summary>
    private static bool OnHourlyLegTo(Npc npc, CellCoord destination) => npc.TravelLegTo == destination && TravelPose.HourlyLeg(npc);

    /// <summary>AD-197i: a perna calculada só do estado canônico (sem a memória da última saída do processo): para quem já viajava
    /// quando o mundo passou ao passo fino.</summary>
    internal static (CellCoord To, long EndMs)? TravelLegFresh(WorldState world, Npc npc, MarketIndex marketIndex)
    {
        if (npc.CurrentAction != ActionType.Travel) return null;
        if (TravelDestinationOf(world, npc, marketIndex) is not { } destination || destination == npc.CurrentLocation) return null;
        LivingWorld.Simulation.Cities.StandReservation.Hold(world, npc, destination); // #772
        var end = LivingWorld.Simulation.Cities.StandReservation.EndOf(world, npc, destination);
        return (end, npc.ActionStartedAtMs
            + LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.TripMs(world, npc, npc.TravelOrigin, end)); // ADR-0073: a de quem voa ou corre por poder também é em ms
    }

    /// <summary>Necessidade urgente que faz o NPC largar a rotina: fome, sede e sono sempre; solidão só
    /// quando crítica — quem se sente um pouco sozinho no meio do turno continua a rotina do dia
    /// (e socializa na janela dela), como qualquer pessoa.</summary>
    private static bool HasUrgentNeedForDecision(Npc npc, NeedsRules rules, long now)
    {
        if (!npc.HasUrgentNeed(rules, now)) return false;
        return IsUrgent(npc.HungerAt(now), rules) || IsUrgent(npc.ThirstAt(now), rules)
            || IsUrgent(npc.SleepAt(now), rules) || npc.SocialAt(now) <= SocialCriticalNeed;
    }

    /// <summary>Quem tem dinheiro (pelo menos o preço de uma unidade) e vê a despensa da casa abaixo de metade da meta de
    /// dias (que cresce com a distância até o mercado) vai repor já, sem esperar a sede apertar: com o mercado a dias de
    /// caminho, esperar a sede urgente para só então partir era morrer na estrada. Rejeita barato quando a despensa está
    /// cheia. Sem estado: só lê o mundo, então reabrir o mundo no meio do dia decide igual à execução contínua. Com <paramref name="ask"/> (#841)
    /// nem os contadores do diagnóstico mudam: a pergunta não é uma ida pulada.</summary>
    internal static bool NeedsRestocking(WorldState world, Npc npc, MarketIndex marketIndex, bool duringWork = false, bool ask = false)
    {
        var economy = world.EconomyRules;
        if (!duringWork && FetchesWashWater(world, npc, marketIndex)) return true;
        if (!economy.Enabled || npc.Wallet.Amount < 1 || npc.Service is not null /* #192: quem serve come da casa, não a abastece do bolso */ || LivingWorld.Simulation.Objects.Groceries.Handles(world, npc)) return false; // #298: a casa do sandbox vai ao mercado pela lista dela
        if (npc.Household is not { } householdId || world.FindHousehold(householdId) is not { } household) return false;
        var provisioning = world.NeedsRules.Provisioning;

        long foodStock = LivingWorld.Simulation.Objects.FoodSpoilage.UsableStock(world, household, economy.FoodResourceId, world.CurrentDate.TotalMilliseconds) + economy.FreshIn(household.Stock); // #322: a lista de compras sabe o que estragou
        long waterStock = household.Stock.GetValueOrDefault(new ResourceType(economy.WaterResourceId));
        // AD-148: com a banca de comida vazia há pouco, só a água pode levar ao mercado até a hora de voltar
        bool foodBlocked = FoodStallKnownEmpty(world, household, marketIndex);
        long scarcest = foodBlocked ? waterStock : Math.Min(foodStock, waterStock);
        int members = Math.Max(1, household.Members.Count);
        double hoard = -1;
        // AD-157b (backlog 08b item 77): a compra passada ficou pela metade na banca (a carga cortou): volta pelo resto
        bool owed = world.InventionOn && world.Invention!.IsLeftAtMarket(household.Id.Value);
        if (owed && WorthReturningFor(world, household, ask)) return ReturnForWhatWasLeft(world, npc, household, marketIndex, duringWork);
        if (scarcest >= (long)members * MaxProvisionDays) // despensa cheia mesmo para o mercado mais longe
        {
            if (npc.Psyche is null) return false;
            hoard = PsycheMechanic.HoardFactor(world, npc, world.CurrentDate.TotalHours);
            if (scarcest >= members * MaxProvisionDays * hoard) return false;
        }

        var market = NearestProvisionMarket(world, npc, household, marketIndex);
        if (market is null || npc.Wallet.Amount < CheapestEssentialPrice(economy, market)) return false;
        // AD-185: com a fonte a pé não mais longe que o mercado, a água vem de lá (de graça): o mercado é só pela comida
        bool waterFetched = WaterFromSource(world, household, market);
        if (waterFetched)
        {
            if (foodBlocked) return false;
            scarcest = foodStock;
        }

        // AD-138: quem passou fome quer a despensa mais cheia
        if (hoard < 0) hoard = PsycheMechanic.HoardFactor(world, npc, world.CurrentDate.TotalHours);
        double target = Math.Min(MaxProvisionDays, ProvisionTargetAt(world, household, market) * BiasMechanic.PatienceOf(world, npc)) * hoard; // #163: quem desconta o futuro guarda menos
        // AD-185: sem a água para puxar a ida, a comida sozinha esperava cair à metade da meta (fome crítica ×1,4): a casa que
        // busca a água na fonte repõe a comida abaixo da meta
        double shortfall = waterFetched ? 1.0 : RestockShortfall;
        if ((double)scarcest / members >= target * shortfall) return false;
        // AD-148: no turno a compra espera o fim dele, a menos que a despensa não dure até lá; e uma pessoa da casa vai por todos
        if (duringWork && provisioning.RestockDuringWorkBelowDays >= 0 && (double)scarcest / members >= provisioning.RestockDuringWorkBelowDays)
        {
            if (!ask) world.PurchaseTally.SkippedDuringWork++;
            return false;
        }
        // AD-180: com tempestade, nevasca ou chuva forte, a ida que pode esperar espera (a despensa dura mais um dia de viagem)
        if (world.WeatherOn && (double)scarcest / members >= OutingPostponeDays
            && LivingWorld.Simulation.Climate.WeatherNow.OutingDiscomfort(world, household.Location) >= 0.7)
        {
            if (!ask) world.PurchaseTally.SkippedWeather++;
            return false;
        }
        if (provisioning.OneShopperPerHousehold && HouseholdShopperOut(world, npc, household))
        {
            if (!ask) world.PurchaseTally.SkippedHouseholdCovered++;
            return false;
        }
        if (world.FamilyRules.Pressure?.TopUpPurchases != true && !provisioning.TopUp) return true;
        // AD-145: só vai se pode pagar o que está faltando. A compra completa a meta (não soma por cima), então com a água
        // cheia e a comida cara demais a ida não traz nada, e a pessoa ficava indo ao mercado sem parar em vez de viver.
        return (!foodBlocked && Affords(npc, market, economy.FoodResourceId, foodStock, members, target, shortfall))
            || (!waterFetched && Affords(npc, market, economy.WaterResourceId, waterStock, members, target, shortfall));
    }

    /// <summary>#908: quem não tem teto vai à banca pela água do banho (<see cref="LivingWorld.Simulation.Objects.HomeLife.LacksWashWater"/>); sem moeda, só se ela é também o poço
    /// (<see cref="DrawFromWell"/>) ou aceita ajuda em troca (#1223, <see cref="LivingWorld.Simulation.Objects.WashWork"/>). Quem dorme não levanta por isso.</summary>
    internal static bool FetchesWashWater(WorldState world, Npc npc, MarketIndex marketIndex)
    {
        if (npc.ExtraNeeds is null || !world.EconomyRules.Enabled || npc.CurrentAction == ActionType.Sleep || !LivingWorld.Simulation.Objects.HomeLife.LacksWashWater(world, npc)) return false;
        if (NearestProvisionMarket(world, npc, world.FindHousehold(npc.Household!.Value)!, marketIndex) is not { } market) return false;
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        return market.Stock.GetValueOrDefault(water) > 0 && market.Prices.TryGetValue(water, out var price) && price > 0
            && (npc.Wallet.Amount >= price || IsWell(world, market, water) || LivingWorld.Simulation.Objects.WashWork.Open(world, npc, market));
    }

    /// <summary>#1223: sem teto e precisando de banho, a água dele vem antes da conversa, do ócio, da saída de quem não tem emprego e do cochilo de quem não está cansado (<c>sleepAbove</c>); a ida
    /// começada vai até o fim. A fome, a sede e o sono críticos vêm sempre antes. Só com a regra no dado (<see cref="LivingWorld.Domain.Objects.WashWorkRule"/>).</summary>
    private static bool WashComesFirst(WorldState world, Npc npc, ActionType candidate, bool justCompleted, long tick)
    {
        if (npc.ExtraNeeds is null || LivingWorld.Simulation.Objects.WashWork.RuleOf(world) is not { } rule || candidate is ActionType.Buy or ActionType.Travel) return false;
        if (HasCriticalSurvivalNeed(npc, tick) || 100 - npc.SleepAt(tick) > CriticalDeficit) return false;
        return candidate is ActionType.Socialize or ActionType.Idle || (candidate == ActionType.Work && npc.Employer is null)
            || (candidate == ActionType.Sleep && npc.SleepAt(tick) >= rule.SleepAbove) || (npc.CurrentAction == ActionType.Buy && !justCompleted);
    }

    /// <summary>AD-182 (08c item 147): o resto deixado na banca vale a volta antecipada se soma ao menos
    /// <see cref="LivingWorld.Domain.Invention.MarketTripRules.ReturnMinDays"/> de consumo da casa num recurso; com menos, a casa
    /// espera a despensa pedir a compra de sempre (a marca sem unidades, do poço ou de snapshot antigo, também). Regra desligada: volta.</summary>
    private static bool WorthReturningFor(WorldState world, LivingWorld.Domain.Population.Family.Household household, bool ask)
    {
        var trip = world.InventionRules!.MarketTrip;
        if (!trip.ReturnByLeftUnits) return true;
        var ledger = world.Invention!;
        long food = ledger.LeftUnitsAtMarket(household.Id.Value, world.EconomyRules.FoodResourceId);
        long water = ledger.LeftUnitsAtMarket(household.Id.Value, world.EconomyRules.WaterResourceId);
        long day = (long)Math.Max(1, household.Members.Count) * Math.Max(1, trip.ReturnMinDays);
        bool worth = food >= day || water >= day;
        if (ask) return worth;
        if (worth) world.InventionTally.ReturnsForLeft++; else world.InventionTally.ReturnsForLeftSkipped++;
        return worth;
    }

    /// <summary>AD-180: dias de despensa por morador acima dos quais a ida ao mercado espera o mau tempo passar.</summary>
    private const double OutingPostponeDays = 2;

    /// <summary>AD-157b: a volta pelo que a carga deixou na banca. Vai quem pode pagar uma unidade, fora do turno (a menos que a
    /// despensa não dure até o fim dele) e se ninguém da casa já foi.</summary>
    private static bool ReturnForWhatWasLeft(WorldState world, Npc npc, LivingWorld.Domain.Population.Family.Household household,
        MarketIndex marketIndex, bool duringWork)
    {
        var economy = world.EconomyRules;
        var provisioning = world.NeedsRules.Provisioning;
        var market = NearestProvisionMarket(world, npc, household, marketIndex);
        if (market is null || npc.Wallet.Amount < CheapestEssentialPrice(economy, market)) return false;
        if (duringWork && provisioning.RestockDuringWorkBelowDays >= 0)
        {
            long food = economy.FoodIn(household.Stock);
            long water = household.Stock.GetValueOrDefault(new ResourceType(economy.WaterResourceId));
            if ((double)Math.Min(food, water) / Math.Max(1, household.Members.Count) >= provisioning.RestockDuringWorkBelowDays) return false;
        }
        return !(provisioning.OneShopperPerHousehold && HouseholdShopperOut(world, npc, household));
    }

    /// <summary>AD-185: com a fonte a pé não mais longe que o mercado, a casa traz a água de lá (de graça): o mercado é só pela comida.</summary>
    internal static bool WaterFromSource(WorldState world, LivingWorld.Domain.Population.Family.Household household, Workplace market) =>
        LivingWorld.Simulation.Economy.Supply.WaterFetch.On(world)
        && LivingWorld.Simulation.Economy.Supply.WaterFetch.SourceOf(world, household) is { } source
        && source.Ticks <= Mobility.HouseholdTicks(world, household, household.Location, market.Location);

    private static bool Affords(Npc npc, Workplace market, int resourceId, long stock, int members, double target,
        double shortfall = RestockShortfall) =>
        (double)stock / members < target * shortfall
        && market.Prices.TryGetValue(new ResourceType(resourceId), out var price) && price > 0 && npc.Wallet.Amount >= price;

    /// <summary>Ação de quem não tem necessidade urgente: a da rotina, ou comprar quando a despensa baixa para a distância do mercado
    /// (à noite dorme) ou quando o choro de uma criança da casa não pode esperar (aí levanta mesmo de madrugada). Escolher a ida já a começa; com <paramref name="ask"/> (#841) a resposta é a mesma e nada é escrito.</summary>
    internal static ActionType NonUrgentCandidate(
        WorldState world, Npc npc, ActionType routineAction, LifeStage stage, MarketIndex marketIndex, bool ask = false) =>
        // AD-185: quem encheu o cântaro na fonte volta para casa com a água antes de tudo que não é urgente
        LivingWorld.Simulation.Economy.Supply.WaterFetch.HeadingHome(world, npc) || LivingWorld.Simulation.Economy.Supply.WaterFetch.OnTheWay(world, npc)
            ? ActionType.Travel
        : LivingWorld.Simulation.Invention.FishingOuting.HomewardOf(world, npc) is not null // #176: o peixe não espera
            ? ActionType.Travel
        : LivingWorld.Simulation.Economy.Supply.Freight.OnTheWay(world, npc) // #179: o portador na estrada segue
            ? ActionType.Work
        // #68: o encontro marcado vai no tempo livre; o que não pode esperar (ou já começou) passa à frente do turno e do sono
        : GoesToEncounter(world, npc, routineAction is ActionType.Work or ActionType.Sleep, ask)
            ? ActionType.Travel
        : routineAction == ActionType.Sleep
            ? CaregiverHearsCry(world, npc, stage) // só aqui o choro muda algo: fora do sono a despensa vazia já manda comprar
                                                   // AD-185: sem água em casa e com a fonte ao alcance, levanta e vai buscá-la; senão, ao mercado
                ? FetchesWater(world, npc, ask) ? ActionType.Travel : ActionType.Buy
                : routineAction
            // AD-185: no tempo livre, com a água da casa baixa, alguém vai buscá-la a pé (antes da compra: a água da fonte é de graça)
            : routineAction != ActionType.Work && FetchesWater(world, npc, ask)
                ? ActionType.Travel
            // #172: quem serve numa casa por dia busca a água dela no turno
            : routineAction == ActionType.Work && LivingWorld.Simulation.Economy.Labor.Daily.DayWork.FetchesNow(world, npc, world.CurrentDate.TotalHours, ask)
                ? ActionType.Travel
            : NeedsRestocking(world, npc, marketIndex, duringWork: routineAction == ActionType.Work, ask) ? ActionType.Buy
            // AD-168: fora do turno, alguém da casa vai buscar o que um morto da casa deixou longe
            : routineAction != ActionType.Work && FetchesLeaving(world, npc, ask)
                ? ActionType.Travel
            // #204: de folga em casa, quem tem vontade de ver o bairro falado de outra cidade vai
            : routineAction is ActionType.Idle or ActionType.Socialize && LivingWorld.Simulation.Cities.Visits.CityVisits.WantsToGo(world, npc, world.CurrentDate.TotalHours)
                ? ActionType.Travel
            // AD-184: na hora livre de dia, quem ajuda na obra da casa (ou do parente, do vizinho) vai trabalhar nela
            : routineAction is ActionType.Idle or ActionType.Socialize && (npc.Invitation is null || LivingWorld.Simulation.Behavior.Needs.Customs.PlaceNow(world, npc) is null) // #149: o costume vem antes da obra
                && (LivingWorld.Simulation.Cities.Streets.SiteWork.HelpingNow(world, npc)
                || LivingWorld.Simulation.Invention.FishingOuting.GoingNow(world, npc)) // #176: ou pescar pela casa
                ? ActionType.Work
                : routineAction;

    private static bool FetchesWater(WorldState world, Npc npc, bool ask) => ask
        ? LivingWorld.Simulation.Economy.Supply.WaterFetch.WouldFetch(world, npc)
        : LivingWorld.Simulation.Economy.Supply.WaterFetch.WantsToFetch(world, npc, world.CurrentDate.TotalHours);

    private static bool GoesToEncounter(WorldState world, Npc npc, bool urgentOnly, bool ask) => ask
        ? LivingWorld.Simulation.Population.Presence.Encounters.WouldGo(world, npc, world.CurrentDate.TotalHours, urgentOnly)
        : LivingWorld.Simulation.Population.Presence.Encounters.WantsToGo(world, npc, world.CurrentDate.TotalHours, urgentOnly);

    private static bool FetchesLeaving(WorldState world, Npc npc, bool ask) => ask
        ? LivingWorld.Simulation.Invention.Leavings.WouldFetch(world, npc)
        : LivingWorld.Simulation.Invention.Leavings.WantsToFetch(world, npc, world.CurrentDate.TotalHours);

    /// <summary>AD-184: crescido que pode pagar uma unidade de comida, a casa sem comida e uma criança dela com fome urgente em casa (#1215: ou
    /// qualquer morador com fome urgente que não consegue comprar), sem ninguém já indo comprar: a compra passa à frente do trabalho, do ócio e da
    /// conversa. Só leitura.</summary>
    internal static bool HouseHungerSendsShopper(WorldState world, Npc npc, ActionType candidate, long now)
    {
        if (candidate is not (ActionType.Work or ActionType.Idle or ActionType.Socialize) || !world.EconomyRules.Enabled
            || world.NeedsRules.Provisioning is { ChildHungerSendsShopper: false, DependentHungerSendsShopper: false } || npc.Wallet.Amount < 1 || LivingWorld.Simulation.Objects.Groceries.Handles(world, npc)
            || npc.Household is not { } h || world.FindHousehold(h) is not { IsHomeless: false } home
            || world.EconomyRules.FoodIn(home.Stock) >= 1 || !KnowsHowToBuy(world, npc)) return false;
        var stages = world.LifeStageRules;
        if (stages.LifeStageOf(npc.AgeYears(world.CurrentDate)) is LivingWorld.Domain.Population.Body.LifeStage.Child) return false;
        var provisioning = world.NeedsRules.Provisioning;
        bool hungry = false;
        var members = home.Members;
        for (int i = 0; i < members.Count && !hungry; i++)
        {
            if (world.FindNpc(members[i]) is not { IsAlive: true } m || m.Id == npc.Id || 100 - m.HungerAt(now) <= world.NeedsRules.UrgencyThreshold) continue;
            hungry = provisioning.ChildHungerSendsShopper && m.CurrentLocation == home.Location
                    && stages.LifeStageOf(m.AgeYears(world.CurrentDate)) is LivingWorld.Domain.Population.Body.LifeStage.Child
                || provisioning.DependentHungerSendsShopper != false && (LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, m.Id) || world.Crime?.Court?.CustodyOf(m.Id.Value) is not null // #165: o preso come da despensa da casa e não vai à banca
                    || !KnowsHowToBuy(world, m) || !LivingWorld.Simulation.Crime.Theft.CanBuy(world, m, world.EconomyRules.FoodResourceId));
        }

        // só se há banca com comida que a carteira paga (sem ela, largar o trabalho não traz pão e a cidade parava de colher)
        return hungry && !HouseholdShopperOut(world, npc, home) && LivingWorld.Simulation.Crime.Theft.CanBuy(world, npc, world.EconomyRules.FoodResourceId);
    }

    /// <summary>#168: o desenvolvimento dela alcança a compra? Sem ele, a carteira cheia não traz pão: a pessoa depende da casa como quem não tem moeda.</summary>
    private static bool KnowsHowToBuy(WorldState world, Npc npc) => ConstrainByDevelopment(world, npc, ActionType.Buy) == ActionType.Buy;

    /// <summary>Alguém da casa (fora o próprio) está no mercado ou a caminho dele para comprar (AD-148). #1338: quem está na banca sem uma moeda não traz pão, e a casa não conta com ele.</summary>
    internal static bool HouseholdShopperOut(WorldState world, Npc npc, LivingWorld.Domain.Population.Family.Household household)
    {
        if (world.FineTime && npc.CurrentAction == ActionType.Buy) return false; // #263: no passo fino a decisão cai no meio da compra: quem já está na banca a termina; o outro da casa a caminho não a cobre (largava a compra pela metade e voltava do zero). No passo de hora a decisão já a acha feita (o hash não muda)
        var members = household.Members; // índice, não foreach: o enumerador pela interface alocava a cada decisão
        for (int i = 0; i < members.Count; i++)
            if (members[i] is var memberId && memberId != npc.Id && !world.IsHeld(memberId) && world.FindNpc(memberId) is { IsAlive: true } member
                && (member.Wallet.Amount > 0 || world.NeedsRules.Provisioning.DependentHungerSendsShopper == false) && (member.CurrentAction == ActionType.Buy || member.CurrentAction == ActionType.Travel && member.TravelPurpose == ActionType.Buy))
                return true;
        return false;
    }

    /// <summary>O que a decisão por urgência precisa saber da compra (AD-148): meta de dias da casa, preço de uma unidade de comida
    /// no mercado mais perto (0 com a regra desligada) e se alguém da casa já foi comprar.</summary>
    internal static (double TargetDays, long FoodPrice, bool ShopperOut, bool FoodStallEmpty, double Danger) ProvisionViewFor(WorldState world, Npc npc, MarketIndex marketIndex)
    {
        if (npc.Household is not { } householdId || world.FindHousehold(householdId) is not { } household)
            return (ProvisionTargetDays, 0, false, false, 0);
        var provisioning = world.NeedsRules.Provisioning;
        var market = NearestProvisionMarket(world, npc, household, marketIndex);
        long price = provisioning.OnlyIfCanPay && market is not null
            && market.Prices.TryGetValue(new ResourceType(world.EconomyRules.FoodResourceId), out var p) ? p : 0;
        bool shopperOut = provisioning.OneShopperPerHousehold && HouseholdShopperOut(world, npc, household);
        return (ProvisionTargetAt(world, household, market), price, shopperOut, FoodStallKnownEmpty(world, household, marketIndex),
            market is null ? 0 : KnowledgeMechanic.DangerAt(world, npc, market.Location, world.CurrentDate.TotalHours)); // #163: o perigo que ela atribui à banca
    }

    /// <summary>A casa achou a banca de comida vazia há pouco e ainda espera para voltar (AD-148).</summary>
    /// <summary>AD-191: com outra banca de comida abastecida (a que <see cref="EssentialsMarket"/> escolhe), a banca vazia não segura a
    /// casa: ela vai à outra.</summary>
    private static bool FoodStallKnownEmpty(WorldState world, LivingWorld.Domain.Population.Family.Household household, MarketIndex marketIndex) =>
        FoodStallKnownEmpty(world, household)
        && !(world.NeedsRules.Provisioning.FoodFromAnyStall
             && EssentialsMarket(world, household, household.Location, marketIndex) is { } m
             && m.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)) > 0);

    private static bool FoodStallKnownEmpty(WorldState world, LivingWorld.Domain.Population.Family.Household household) =>
        world.NeedsRules.Provisioning.FoodStallRetryHours > 0 && world.CurrentDate.TotalHours < household.FoodStallRetryTick;

    /// <summary>A rotina passa pelo humor (AD-138): no dia em que o luto ou a vergonha pesam, a pessoa não vai trabalhar ou não
    /// sai para conversar e fica onde está (em casa, quase sempre). Um sorteio por pessoa e por dia contra o recolhimento do
    /// momento, então o dia é inteiro (não foge do trabalho uma hora sim, outra não) e a falta cai com o luto. Calmo: nada.</summary>
    internal static ActionType MoodShapesRoutine(WorldState world, TickContext ctx, Npc npc, ActionType routine, long now) =>
        MoodShapesRoutine(world, ctx, npc, routine, now, out _);

    /// <param name="byBody">Quem trocou a rotina foi o corpo (cólica, adolescência), não o humor (#143).</param>
    internal static ActionType MoodShapesRoutine(WorldState world, TickContext ctx, Npc npc, ActionType routine, long now, out bool byBody)
    {
        byBody = false;
        if (routine is not (ActionType.Work or ActionType.Socialize)) return routine;
        long day = now / world.Calendar.HoursPerDay;
        if (routine == ActionType.Socialize && (LivingWorld.Simulation.Hearth.HearthNow.Afield(world, npc)
            || LivingWorld.Simulation.Hearth.HearthNow.TooColdToGoOut(world, npc))) return ActionType.Idle; // #149: o dia de festa de quem foi à mata começa quando volta
        if (routine == ActionType.Work)
        {
            if (LivingWorld.Simulation.Players.Aftershock.KeepsFromWork(world, npc)) return ActionType.Idle; // #1460: apanhou hoje e não volta ao posto
            if (LivingWorld.Simulation.Cities.Works.UnsafeBuildings.ShutOut(world, npc)) return ActionType.Idle; // #754: a oficina está interditada
            if (LivingWorld.Simulation.Hearth.HearthNow.KeptFromWork(world, npc, day)) return ActionType.Idle; // #189, #167: na mata, ou frio demais para a roupa
            routine = HormonesShapeWorkday(world, ctx, npc, now, day);
            byBody = routine != ActionType.Work;
            if (byBody) return routine;
        }
        if (npc.Psyche is not { } psyche || now >= psyche.CalmFromTick) return routine;
        double withdrawal = routine == ActionType.Work
            ? PsycheMechanic.WorkWithdrawal(world, npc, now)
            : PsycheMechanic.SocialWithdrawal(world, npc, now);
        if (withdrawal <= 0) return routine;
        string purpose = routine == ActionType.Work ? "mood-workday" : "mood-socialday";
        return ctx.DrawFor(purpose, unchecked(npc.Id.Value * 1_000_003L + day)) < withdrawal
            ? ActionType.Idle
            : routine;
    }

    /// <summary>O corpo na rotina (AD-139): no dia de cólica forte ela fica em casa (parte das mulheres, nos primeiros dias da
    /// menstruação) e o jovem no pico do impulso às vezes deixa o trabalho pelos pares. Um sorteio por pessoa e dia.</summary>
    private static ActionType HormonesShapeWorkday(WorldState world, TickContext ctx, Npc npc, long now, long day)
    {
        var rules = LivingWorld.Simulation.Population.Body.Endocrine.Rules(world);
        if (!rules.Enabled) return ActionType.Work;
        double age = (now - npc.BirthDate.TotalHours) / (double)world.Calendar.HoursPerYear;
        if (age < rules.PubertyMinYears) return ActionType.Work;
        double cramps = npc.Sex == Sex.Female && age < 55 ? LivingWorld.Simulation.Population.Body.Endocrine.CrampWithdrawal(world, npc, now) : 0;
        double truancy = age < rules.MaturityAgeYears
            ? rules.TruancyShare * LivingWorld.Simulation.Population.Body.Endocrine.AdolescentDrive(world, npc, now)
            : 0;
        if (cramps <= 0 && truancy <= 0) return ActionType.Work;
        double u = ctx.DrawFor("body-workday", unchecked(npc.Id.Value * 1_000_003L + day));
        if (u < cramps) return ActionType.Idle;
        return u < cramps + truancy ? ActionType.Socialize : ActionType.Work;
    }

    /// <summary>Choro atendido (dívida da Fase 21): um adulto que está na mesma célula de uma criança do domicílio que chora — porque a despensa
    /// não tem comida ou água para ela — levanta e vai comprar, mesmo na hora de dormir. Só vale com carteira para pagar.</summary>
    internal static bool CaregiverHearsCry(WorldState world, Npc npc, LifeStage stage)
    {
        var economy = world.EconomyRules;
        if (!economy.Enabled || !world.OntogenyRules.Enabled || stage == LifeStage.Child || npc.Wallet.Amount < 1) return false;
        if (npc.Household is not { } householdId || world.FindHousehold(householdId) is not { } household) return false;
        if (household.Members.Count < 2) return false;

        bool pantryEmpty = economy.FoodIn(household.Stock) < 1
            || household.Stock.GetValueOrDefault(new ResourceType(economy.WaterResourceId)) < 1;
        if (!pantryEmpty) return false;

        foreach (var memberId in household.Members)
            if (memberId != npc.Id && world.FindNpc(memberId) is { IsAlive: true, CurrentAction: ActionType.Cry } baby
                && baby.CurrentLocation == npc.CurrentLocation)
                return true;
        return false;
    }

    /// <summary>Meta de dias de despensa do domicílio do NPC (a padrão sem domicílio ou sem mercado).</summary>
    internal static double ProvisionTargetFor(WorldState world, Npc npc, MarketIndex marketIndex) =>
        npc.Household is { } householdId && world.FindHousehold(householdId) is { } household
            ? ProvisionTargetAt(world, household, NearestProvisionMarket(world, npc, household, marketIndex))
            : ProvisionTargetDays;

    private static Workplace? NearestProvisionMarket(
        WorldState world, Npc npc, LivingWorld.Domain.Population.Family.Household household, MarketIndex marketIndex) =>
        KnownMarket(world, npc, household, household.Location, marketIndex); // AD-191: com a comida curta, a banca que tem comida

    private static double ProvisionTargetAt(
        WorldState world, LivingWorld.Domain.Population.Family.Household household, Workplace? market)
    {
        if (market is null) return ProvisionTargetDays;

        long ticks = Mobility.HouseholdTicks(world, household, household.Location, market.Location);
        return Math.Min(MaxProvisionDays, ProvisionTargetDays + 2.0 * ticks / world.CurrentDate.Calendar.HoursPerDay);
    }

    /// <summary>Menor preço positivo entre comida e água no mercado: com menos que isso na carteira a ida não compra nada.</summary>
    private static long CheapestEssentialPrice(EconomyRules economy, Workplace market)
    {
        long cheapest = long.MaxValue;
        ConsiderPrice(market, economy.FoodResourceId, ref cheapest);
        ConsiderPrice(market, economy.WaterResourceId, ref cheapest);
        return cheapest == long.MaxValue ? 0 : cheapest;
    }

    private static void ConsiderPrice(Workplace market, int resourceId, ref long cheapest)
    {
        if (market.Prices.TryGetValue(new ResourceType(resourceId), out var price) && price > 0 && price < cheapest)
            cheapest = price;
    }

    private static bool IsUrgent(int need, NeedsRules rules) => need == 0 || 100 - need > rules.UrgencyThreshold;

    /// <summary>Necessidade social abaixo da qual a solidão deixa de ser preferência e força a decisão.</summary>
    internal const int SocialCriticalNeed = 20;

    /// <summary>Rotina do horário atual, mas saindo cedo: quem tem de estar no trabalho (ou em casa para
    /// dormir) às X horas parte já na hora X menos o tempo de deslocamento, e não só quando o turno
    /// começa — senão cada trajeto empurra o dia para a frente e o ciclo deixa de ser de 24 h.</summary>
    private static ActionType RoutineWithCommuteLead(WorldState world, Npc npc, ActionCatalog catalog, LifeStage stage)
    {
        if (world.FineTime) return RoutineWithCommuteLeadMs(world, npc, catalog, stage);
        var profession = NoneIfSentinel(npc.Profession);
        var date = world.CurrentDate;
        long hour = date.TotalHours;
        var rota = new LivingWorld.Simulation.Careers.CareerRoutine.Rota(world, npc, catalog, profession, stage, hour);
        var routine = rota.At(hour); // #285: o horário do cargo no local é a rotina

        if (routine != ActionType.Work && WorkDestinationOf(world, npc) is { } workplace)
        {
            if (LeadMayReach(world, npc, rota, hour, workplace, ActionType.Work)
                && LeadHoursTo(world, npc, workplace) is > 0 and var workLead
                && rota.At(hour + workLead) == ActionType.Work)
                return ActionType.Work;
        }

        if (routine != ActionType.Sleep && routine != ActionType.Work
            && SleepDestinationOf(world, npc) is { } bed
            && LeadMayReach(world, npc, rota, hour, bed, ActionType.Sleep)
            && LeadHoursTo(world, npc, bed) is > 0 and var bedLead
            && rota.At(hour + bedLead) == ActionType.Sleep)
            return ActionType.Sleep;

        return routine;
    }

    /// <summary>#594 (AD-403): <see cref="RoutineWithCommuteLead"/> no passo fino, em ms: quem tem de estar no posto às 7h23 sai de casa o
    /// tempo do caminho antes (o caminho real em ms, <see cref="Mobility.TravelMs"/>) e chega na hora, em vez de sair na hora cheia de
    /// antes (a ida contava em horas inteiras: saía uma hora antes e esperava no posto, ou saía na virada e chegava atrasado). O mesmo
    /// para a cama noutro lugar. #409: vale para toda rotina no passo fino, também a da tabela e a do cargo no local (o turno começa na hora
    /// cheia, a ida é a do caminho): no sandbox a ida de segundos saía uma hora antes e a pessoa esperava essa hora no posto.</summary>
    private static ActionType RoutineWithCommuteLeadMs(WorldState world, Npc npc, ActionCatalog catalog, LifeStage stage)
    {
        var profession = NoneIfSentinel(npc.Profession);
        long nowMs = world.CurrentDate.TotalMilliseconds;
        var routine = LivingWorld.Simulation.Careers.CareerRoutine.AtMs(world, npc, catalog, profession, stage, nowMs);
        if (routine != ActionType.Work && WorkDestinationOf(world, npc) is { } workplace)
        {
            if (StartsWithinLead(world, npc, catalog, profession, stage, nowMs, workplace, ActionType.Work)) return ActionType.Work;
            if (WaitsAtPostMs(world, npc, catalog, profession, stage, nowMs, workplace)) return ActionType.Work;
        }
        if (routine != ActionType.Sleep && routine != ActionType.Work && SleepDestinationOf(world, npc) is { } bed
            && StartsWithinLead(world, npc, catalog, profession, stage, nowMs, bed, ActionType.Sleep))
            return ActionType.Sleep;
        return routine;
    }

    /// <summary>#594: a rotina passa a <paramref name="target"/> antes de a ida até <paramref name="destination"/> acabar, saindo agora? O
    /// teto barato da ida (<see cref="Mobility.TravelTicksCeiling"/>, sem rota) corta quem nem chega perto; só então o caminho real.</summary>
    private static bool StartsWithinLead(WorldState world, Npc npc, ActionCatalog catalog, ProfessionType? profession, LifeStage stage, long nowMs,
        CellCoord destination, ActionType target)
    {
        if (destination == npc.CurrentLocation) return false;
        if (target == ActionType.Work) destination = LivingWorld.Simulation.Cities.StandReservation.FarthestOf(world, npc, destination); // #772: como CommuteLeadMs
        double body = BodyMechanic.MovementCostMultiplier(world, npc);
        long horizon = (Mobility.TravelTicksCeiling(world, npc, npc.CurrentLocation, destination, body, toWork: target == ActionType.Work) ?? world.Calendar.HoursPerDay)
            * LivingWorld.Domain.Shared.WorldMillis.PerHour;
        long startMs = NextStartMs(world, npc, catalog, profession, stage, nowMs, target, horizon);
        return startMs != long.MaxValue && startMs - nowMs <= Mobility.TravelMs(world, npc, npc.CurrentLocation, destination, body);
    }

    /// <summary>#594: o próximo instante em que a rotina passa a <paramref name="target"/>, até <paramref name="horizonMs"/> à frente
    /// (algumas trocas: o acordar antes do turno); <c>long.MaxValue</c> sem nenhum.</summary>
    internal static long NextStartMs(WorldState world, Npc npc, ActionCatalog catalog, ProfessionType? profession, LifeStage stage, long nowMs,
        ActionType target, long horizonMs)
    {
        long at = nowMs;
        for (int i = 0; i < 4; i++)
        {
            var (changeMs, next) = LivingWorld.Simulation.Careers.CareerRoutine.NextChangeMs(world, npc, catalog, profession, stage, at);
            if (changeMs == long.MaxValue || changeMs - nowMs > horizonMs) return long.MaxValue;
            if (next == target) return changeMs;
            at = changeMs;
        }
        return long.MaxValue;
    }

    /// <summary>#302, #594: no posto antes do turno (chegou adiantado, ou o turno dela é cortado por outra faixa), espera lá quando o turno começa
    /// dentro de uma hora ou antes do que a volta para casa e a nova ida custariam (as horas da ida de casa). Sem isto a rotina da hora (ócio,
    /// sono) a mandava de volta e a hora de sair a punha a caminho de novo. Só no passo fino: de hora em hora a viagem dura as horas da ida.</summary>
    private static bool WaitsAtPostMs(WorldState world, Npc npc, ActionCatalog catalog, ProfessionType? profession, LifeStage stage, long nowMs, CellCoord workplace)
    {
        if (workplace != npc.CurrentLocation || !(npc.CurrentAction == ActionType.Work || npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == ActionType.Work)) return false;
        const long H = LivingWorld.Domain.Shared.WorldMillis.PerHour;
        var (changeMs, next) = LivingWorld.Simulation.Careers.CareerRoutine.NextChangeMs(world, npc, catalog, profession, stage, nowMs);
        if (next != ActionType.Work || changeMs == long.MaxValue) return false;
        if (changeMs - nowMs <= H) return true;
        var home = RestPlaceResolver.Resolve(world, npc).Location;
        return home != workplace && changeMs - nowMs <= Mobility.TravelTicks(world, npc, home, workplace, BodyMechanic.MovementCostMultiplier(world, npc)) * H;
    }

    /// <summary>#594: o caminho (ms) até onde <paramref name="action"/> acontece (trabalho ou cama); 0 para as demais ou já lá. #772: no
    /// trabalho, até o posto mais longe da turma: quem tem o canteiro no fundo da roça sai a tempo de estar nele no começo do turno.</summary>
    internal static long CommuteLeadMs(WorldState world, Npc npc, ActionType action)
    {
        CellCoord? to = action switch
        {
            ActionType.Work => WorkDestinationOf(world, npc),
            ActionType.Sleep => SleepDestinationOf(world, npc),
            _ => null,
        };
        if (to is not { } cell || cell == npc.CurrentLocation) return 0;
        if (action == ActionType.Work) cell = LivingWorld.Simulation.Cities.StandReservation.FarthestOf(world, npc, cell);
        return Mobility.TravelMs(world, npc, npc.CurrentLocation, cell, BodyMechanic.MovementCostMultiplier(world, npc));
    }

    /// <summary>AD-287 (#245): a ida até <paramref name="destination"/> pode cair na hora em que a rotina é <paramref name="target"/>? Falso
    /// só quando nenhuma hora entre 1 e o teto da ida (<see cref="Mobility.TravelTicksCeiling"/>, sem buscar a rota) é <paramref name="target"/>:
    /// aí a ida real (de 1 até o teto) também não cai, e a rota de quem está de folga longe do posto nem é calculada. A resposta de
    /// <see cref="RoutineWithCommuteLead"/> é a mesma.</summary>
    private static bool LeadMayReach(WorldState world, Npc npc, in LivingWorld.Simulation.Careers.CareerRoutine.Rota rota, long hour,
        CellCoord destination, ActionType target)
    {
        if (destination == npc.CurrentLocation) return true;
        // a ida leva ao menos uma hora: com a hora que vem já no alvo, o teto não muda a resposta
        if (rota.At(hour + 1) == target) return true;
        if (Mobility.TravelTicksCeiling(world, npc, npc.CurrentLocation, destination, BodyMechanic.MovementCostMultiplier(world, npc), toWork: target == ActionType.Work) is not { } ceiling
            || ceiling > world.Calendar.HoursPerDay)
            return true;
        for (long ahead = 2; ahead <= ceiling; ahead++)
            if (rota.At(hour + ahead) == target) return true;
        return false;
    }

    /// <summary>Horas de deslocamento até onde <paramref name="action"/> acontece (trabalho ou cama);
    /// 0 para as demais ações ou quando o NPC já está lá.</summary>
    internal static long CommuteLeadHours(WorldState world, Npc npc, ActionType action) => action switch
    {
        ActionType.Work when WorkDestinationOf(world, npc) is { } workplace => LeadHoursTo(world, npc, workplace),
        ActionType.Sleep when SleepDestinationOf(world, npc) is { } bed => LeadHoursTo(world, npc, bed),
        _ => 0,
    };

    private static long LeadHoursTo(WorldState world, Npc npc, CellCoord destination) =>
        destination == npc.CurrentLocation ? 0 : LegTicks(world, npc, npc.CurrentLocation, destination); // #353: o que a ida ocupa no passo

    /// <summary>#285: o turno no local leva o corpo ao posto agora (a carreira fora do mapa o tira de casa na hora; a do bairro o põe a caminho): a mesma ida que a decisão daria ao trabalho
    /// (para o local do empregador, com a perna e o despertar da chegada), sem passar pela utilidade. Quem chama decide se é hora (a janela de sair do cargo).</summary>
    internal static void GoToWorkNow(WorldState world, TickContext ctx, Npc npc)
    {
        var date = world.CurrentDate;
        long now = date.TotalHours, nowMs = date.TotalMilliseconds;
        bool fine = world.FineTime;
        if (fine) StopOnTheWay(world, ctx, npc, nowMs); // #872: quem já ia a outro lugar segue ao posto de onde está
        var destination = WorkDestinationOf(world, npc);
        var chosen = destination is { } dest && dest != npc.CurrentLocation ? ActionType.Travel : ActionType.Work;
        var index = MarketIndex.BuildForTick(world);
        if (chosen == ActionType.Travel && LivingWorld.Simulation.Objects.SocialOuting.RulesOf(world) is not null)
            LivingWorld.Simulation.Objects.SocialOuting.Left(world, npc, destination, nowMs, index); // #488: a ida ao posto também deixa só quem esperava com ela
        StartAction(world, ctx, npc, chosen, now, nowMs, fine);
        npc.SetTravelPurpose(chosen == ActionType.Travel ? ActionType.Work : null);
        if (chosen == ActionType.Travel && fine) LeaveFromPose(world, npc, destination!.Value); // #614
        if (chosen == ActionType.Travel) StepOutFor(world, npc, destination!.Value); // #371: saiu de casa para o posto: não está mais dentro dela
        var stage = world.LifeStageRules.LifeStageOf(npc.AgeYears(date));
        if (fine)
        {
            var leg = TravelLegNow(world, npc, index, reserve: true);
            if (leg is { } planned) npc.SetTravelLeg(planned.To, planned.EndMs);
            if (leg is not null) LivingWorld.Simulation.Players.HighSpeed.Departed(world, ctx, npc); // #1361
            NpcWakeScheduler.RescheduleAtMs(world, npc, world.NeedsRules, world.ActionCatalog, leg?.EndMs, stage);
        }
        else
        {
            var arrival = TravelArrival(world, npc, index);
            SetHourlyLeg(world, npc, arrival, now); // #353: a ida de horas aparece no caminho
            NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, world.NeedsRules, world.ActionCatalog, now, arrival?.Tick, stage);
        }
    }

    /// <summary>#375: a viagem a <paramref name="to"/> sai da casa da pessoa? Fora da planta do prédio dela (sem destino conhecido, sem casa no mapa: sai). Ir à cama noutra célula da casa não é sair.</summary>
    internal static bool LeavesHome(WorldState world, Npc npc, CellCoord? to) =>
        to is not { } cell || LivingWorld.Simulation.Objects.HomeLife.HomeOf(world, npc) is not { Position: { } origin } home
        || !LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(home).CoversGround(new CellCoord(cell.X - origin.X, cell.Y - origin.Y));

    /// <summary>#371: quem parte a caminho de <paramref name="to"/> sai do prédio em que está na hora da saída, se o destino fica fora dele (ir à cama noutra célula da mesma casa não é sair).
    /// Antes só a passada horária da ocupação o tirava: quem saía no meio da hora andava pela rua com o interior da casa até a hora cheia. Mesma regra para jogador e NPC.</summary>
    internal static void StepOutFor(WorldState world, Npc npc, CellCoord to)
    {
        if (npc.Interior is not { } inside || to == npc.CurrentLocation) return;
        if (world.FindBuilding(inside.Building) is { Position: { } origin } building
            && LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(building).CoversGround(new CellCoord(to.X - origin.X, to.Y - origin.Y)))
            return;
        npc.ExitBuilding();
    }

    /// <summary>#614: no passo fino, quem sai do prédio parte de onde o corpo está (o canteiro da roça, a bancada, a cama, também a do andar de cima), não da célula do lugar: o tempo da ida, a pose do
    /// caminho e a rota projetada saem todos dali (<see cref="Npc.TravelOrigin"/>). O jogador já saía da pose (<see cref="LivingWorld.Simulation.Players.PlayerCommands.TakeTheWheel"/>).
    /// O posto no campo fica a até 44 células da porta: o motor chegava antes de a pessoa andar esse trecho. De hora em hora o trecho cabe na hora e nada muda.</summary>
    private static bool LeaveFromPose(WorldState world, Npc npc, CellCoord to)
    {
        if (npc.Interior is null) return false;
        var pose = LivingWorld.Simulation.Players.PlayerGround.PoseOf(world, npc);
        if (pose == npc.CurrentLocation || pose == to) return false;
        npc.SetTravelFrom(pose);
        return true;
    }

    /// <summary>#872: a pessoa está no meio de uma ida do passo fino (a perna gravada, ainda sem chegar).</summary>
    private static bool OnTheRoad(WorldState world, Npc npc) =>
        world.FineTime && npc.CurrentAction == ActionType.Travel && npc.Interior is null && npc.TravelLegTo is { } to && to != npc.CurrentLocation;

    /// <summary>#872: a célula do caminho em que está quem vai no meio de uma ida; nulo para os demais.</summary>
    internal static CellCoord? RoadPoseOf(WorldState world, Npc npc) =>
        OnTheRoad(world, npc) ? TravelPose.CellAt(world, npc, world.CurrentDate.TotalMilliseconds) : null;

    /// <summary>#872: o que a pessoa escolheu acaba com a ida: não pede viagem de onde ela saiu ou, para quem vai voando, leva a outro lugar (desce antes; a pé, <see cref="TurnOnTheWay"/> a vira no caminho).</summary>
    private static bool BreaksOff(WorldState world, Npc npc, ActionType candidate, MarketIndex marketIndex) =>
        RefineForLocation(world, npc, candidate, marketIndex) != ActionType.Travel
        || LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.FlightOf(world, npc) is not null
            && (candidate != ActionType.Travel && candidate != npc.TravelPurpose || (TravelDestinationOf(world, npc, marketIndex) is { } to ? LivingWorld.Simulation.Cities.StandReservation.EndOf(world, npc, to) : (CellCoord?)null) != npc.TravelLegTo);

    /// <summary>#872: quem larga a ida no meio passa a estar onde o corpo está, à toa, como o corpo que o jogador toma na rua (<see cref="LivingWorld.Simulation.Players.PlayerCommands.TakeTheWheel"/>);
    /// quem ia voando desce ali. Falso se não estava no caminho ou se ainda não saiu do lugar.</summary>
    internal static bool StopOnTheWay(WorldState world, TickContext ctx, Npc npc, long nowMs, GroundOccupancy? occupancy = null)
    {
        if (RoadOf(world, npc) is not { } road || road.Here == npc.CurrentLocation && road.From == road.Here) return false;
        if (!LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.StopFlight(world, ctx, npc))
        {
            npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
            long tick = nowMs / LivingWorld.Domain.Shared.WorldMillis.PerHour;
            var from = npc.CurrentLocation;
            if (occupancy is null) npc.MoveTo(road.Here, tick);
            else MoveTracked(npc, road.Here, tick, occupancy);
            if (npc.Arms is not null && road.Here != from) LivingWorld.Simulation.Population.Family.ChildCare.OnMoved(world, npc, from, road.Here, tick, occupancy); // #201: a do colo para com quem a leva
        }
        PayRoad(world, ctx, npc, road);
        return true;
    }

    /// <summary>#614: quem muda de destino no meio do caminho vira ali, de onde o corpo está: a ida nova começa neste instante e nesta célula. Antes ela recomeçava da origem com a
    /// saída antiga: a pessoa saltava para a rota nova (até 50 células) ou já "chegava". Falso se o destino é o mesmo, ou se ela já passa por ele (chega no próximo tick).
    /// #772: <paramref name="held"/> é o posto para onde ela ia: o corpo está no caminho dele, que contorna os prédios; o posto guardado agora vale para a ida nova.</summary>
    internal static bool TurnOnTheWay(WorldState world, TickContext ctx, Npc npc, CellCoord to, long nowMs, CellCoord? held = null)
    {
        if (npc.TravelLegTo is not { } heading || heading == to) return false;
        var stand = npc.TravelStand;
        npc.SetTravelStand(held);
        var here = TravelPose.CellAt(world, npc, nowMs);
        var road = RoadOf(world, npc);
        npc.SetTravelStand(stand);
        if (here == to) return false;
        var purpose = npc.TravelPurpose;
        npc.SetCurrentActionAtMs(ActionType.Travel, nowMs);
        npc.SetTravelPurpose(purpose);
        npc.SetTravelStand(stand);
        npc.SetTravelFrom(here);
        PayRoad(world, ctx, npc, road);
        return true;
    }
}
