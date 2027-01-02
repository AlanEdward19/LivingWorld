using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — destino da viagem por motivo (trabalho, sono, compra, mudança).
public sealed partial class BehaviorDecisionSystem
{
    /// <summary>Onde o NPC trabalha: a oficina do emprego; sem emprego, a obra em que é diarista (AD-179) ou ajuda; com emprego, a
    /// obra da casa ou do parente nas horas livres de dia (AD-184).</summary>
    private static CellCoord? WorkDestinationOf(WorldState world, Npc npc) =>
        LivingWorld.Simulation.Objects.HomeRepair.CallDestinationOf(world, npc) ?? LivingWorld.Simulation.Invention.FishingOuting.ShoreNow(world, npc)
        ?? LivingWorld.Simulation.Economy.Supply.Freight.TargetOf(world, npc) ?? (npc.Employer is { } workplaceId
            ? LivingWorld.Simulation.Cities.Streets.SiteWork.HelpingNow(world, npc)
                ? LivingWorld.Simulation.Cities.Streets.SiteWork.DestinationOf(world, npc)
                : world.FindWorkplace(workplaceId)?.Location
            : LivingWorld.Simulation.Cities.Streets.SiteWork.DestinationOf(world, npc)); // #427: o ofício com um chamado vai à casa do chamado

    /// <summary>O corpo já está onde dorme: na célula do lugar de descanso ou (#284) noutra célula do prédio em que a família mora — quem anda pela
    /// casa e quem trabalha na oficina que fica dentro dela (#186). Ir e descansar usam a mesma conta: antes quem deitava ali não saía e não descansava.</summary>
    private static bool AtRestPlace(WorldState world, Npc npc, RestPlaceRef rest) =>
        rest.Location == npc.CurrentLocation
        || (npc.Interior is not null && npc.Household is { } h && world.FindHousehold(h) is { Dwelling: { } dwelling } household && rest.Location == household.Location
            && LivingWorld.Simulation.Cities.BuildingOccupancySystem.InOwnHome(world, npc, household, dwelling));

    private static CellCoord? SleepDestinationOf(WorldState world, Npc npc)
    {
        var rest = RestPlaceResolver.Resolve(world, npc);
        if (AtRestPlace(world, npc, rest)) return null;
        return RestPlaceResolver.IsReachable(world, npc.CurrentLocation, rest.Location) ? rest.Location : null;
    }

    /// <summary>#258: fora de casa, com uma necessidade do catálogo (bexiga, higiene) abaixo do limite e a casa por perto (a cama dela é o destino de sempre): a
    /// pessoa volta para casa, onde os objetos estão; lá o cuidado é o de sempre (<see cref="LivingWorld.Simulation.Objects.ObjectUsage.TryCare"/>). #495: só a necessidade que a casa atende agora
    /// chama (<see cref="LivingWorld.Simulation.Objects.HomeLife.HomeCannotServe"/>): com a água cortada, a higiene no zero não leva ninguém do largo para casa a cada despertar.</summary>
    internal static bool CareCallsHome(WorldState world, Npc npc, long nowMs)
    {
        if (npc.Household is not { } h || world.FindHousehold(h) is not { IsHomeless: false } home || npc.CurrentLocation == home.Location) return false;
        return (LivingWorld.Simulation.Objects.HomeLife.UrgentHomeServes(world, npc, nowMs) || LivingWorld.Simulation.Objects.HomePlan.CallsHome(world, npc, nowMs) && (world.FineTime || !LivingWorld.Simulation.Careers.CareerWork.OnShiftAt(world, npc, nowMs)) // #277: a hora do hábito e a de antes do turno também chamam para casa; #1534: de hora em hora, não no meio do turno (o bombeiro da noite ia e voltava do jantar na mesma hora e não trabalhava)
                || npc.Wardrobe is not null && LivingWorld.Simulation.Objects.Wardrobe.ColdCallsHome(world, npc, nowMs)) // #388: na rua sem agasalho, esfriando: volta para casa
            && SleepDestinationOf(world, npc) is { } bed && bed == home.Location;
    }

    private static CellCoord? BuyDestinationOf(WorldState world, Npc npc, MarketIndex marketIndex) =>
        NearestEssentialsMarket(world, npc, marketIndex)?.Location;

    /// <summary>Mercado mais próximo com comida ou água em estoque — quem vai comprar não vai à
    /// ferraria só porque ela fica mais perto.</summary>
    private static Workplace? NearestEssentialsMarket(WorldState world, Npc npc, MarketIndex marketIndex) =>
        KnownMarket(world, npc, npc.Household is { } h ? world.FindHousehold(h) : null, npc.CurrentLocation, marketIndex);

    /// <summary>#163: a banca de sempre (a mais perto), ou a que a pessoa acredita render mais.</summary>
    private static Workplace? KnownMarket(WorldState world, Npc npc, LivingWorld.Domain.Population.Family.Household? household, CellCoord from, MarketIndex marketIndex) =>
        BiasMechanic.MarketOf(world, npc, household, from, EssentialsMarket(world, household, from, marketIndex), marketIndex);

    /// <summary>A banca de comida e água mais perto de <paramref name="from"/>; AD-191: com a comida da casa abaixo da meta, a mais perto
    /// que tem comida (<see cref="LivingWorld.Domain.Behavior.ProvisioningRules.FoodFromAnyStall"/>), se alguma tem.</summary>
    internal static Workplace? EssentialsMarket(WorldState world, LivingWorld.Domain.Population.Family.Household? household, CellCoord from,
        MarketIndex marketIndex)
    {
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        var nearest = marketIndex.NearestSelling(from, food, water);
        if (!world.NeedsRules.Provisioning.FoodFromAnyStall || household is null || nearest is null
            || nearest.Stock.GetValueOrDefault(food) > 0
            || household.Stock.GetValueOrDefault(food) >= (long)Math.Max(1, household.Members.Count) * ProvisionTargetDays)
            return nearest;
        var withFood = marketIndex.NearestSelling(from, food);
        return withFood is not null && withFood.Stock.GetValueOrDefault(food) > 0 ? withFood : nearest;
    }

    /// <summary>AD-176: para onde a viagem em curso vai (a projeção desenha a rota até lá).</summary>
    internal static CellCoord? TravelDestinationFor(WorldState world, Npc npc, MarketIndex marketIndex) => TravelDestinationOf(world, npc, marketIndex);

    internal static CellCoord? TravelDestinationOf(WorldState world, Npc npc, MarketIndex marketIndex) =>
        AnyDestinationOf(world, npc, marketIndex) is { } to && !LivingWorld.Simulation.Extraordinary.Study.StudySecrets.Hidden(world, npc, to) ? to : null; // #1371: o bairro que quem é de fora não acha

    private static CellCoord? AnyDestinationOf(WorldState world, Npc npc, MarketIndex marketIndex) =>
        // #317: no vendaval, o abrigo vem antes de tudo
        LivingWorld.Simulation.Climate.Gales.RefugeFor(world, npc) is { } refuge ? refuge
        // AD-185: a ida à fonte (e a volta com a água) vem antes de tudo, até da mudança de cidade: quem tem sede bebe primeiro
        : LivingWorld.Simulation.Economy.Supply.WaterFetch.ErrandDestination(world, npc) is { } water && water != npc.CurrentLocation
            ? water
        : LivingWorld.Simulation.Invention.FishingOuting.HomewardOf(world, npc) is { } withFish
            ? withFish // #176: com o peixe na mão, para casa
        : LivingWorld.Simulation.Cities.Visits.CityVisits.Any(world) && LivingWorld.Simulation.Cities.Visits.CityVisits.Destination(world, npc) is { } visited
            ? visited // #204: a visita a outra cidade: ida, lugares de lá e volta
        : LivingWorld.Simulation.Population.Presence.Encounters.ErrandDestination(world, npc) is { } meeting && meeting != npc.CurrentLocation
            ? meeting // #68: a ida ao encontro
        : LivingWorld.Simulation.Crime.CivicDuty.Destination(world, npc) is { } duty && duty != npc.CurrentLocation
            ? duty // #1020: a ronda da guarda e a hora da corte
        : RelocationDestinationOf(world, npc) is { } relocationDest
            ? relocationDest
            // AD-186: quem saiu atrás de companhia e a achou no caminho (ou perdeu o rumo) fica onde está, não segue à cama nem à banca
            : npc.CurrentAction == ActionType.Travel && IsOutingPurpose(world, npc.TravelPurpose) && !OffShiftFarFromPantry(world, npc)
                ? OutingDestinationOf(world, npc, ActionType.Socialize, marketIndex) ?? npc.CurrentLocation
            : PurposeDestinationOf(world, npc, marketIndex) is { } purposeDest
                ? purposeDest
                : LivingWorld.Simulation.Invention.Leavings.ErrandDestination(world, npc) is { } errand && errand != npc.CurrentLocation
                    ? errand // AD-168: a ida para buscar o espólio de alguém da casa
                : SleepDestinationOf(world, npc) is { } sleepDest && sleepDest != npc.CurrentLocation
                    ? sleepDest
                    : WorkDestinationOf(world, npc) is { } workDest && workDest != npc.CurrentLocation
                        ? workDest
                        : BuyDestinationOf(world, npc, marketIndex);

    /// <summary>AD-189: o alvo da viagem em curso, "tipo:id", pela mesma ordem de <see cref="TravelDestinationOf"/> (espelho; o teste
    /// confere que a célula do alvo é o destino da rota): a fonte (<c>water:x,y</c>) ou a casa na volta, a cidade da mudança
    /// (<c>city:guid</c>), a casa do conhecido que vai visitar ou o largo (<c>household:id</c>, <c>city:guid</c>), o mercado e a oficina
    /// (<c>workplace:id</c>), a obra (<c>site:x,y</c>), a cama (<c>household:id</c> ou o quarto da estalagem, <c>building:id</c>), o espólio
    /// (<c>leaving:id</c>). Nulo fora de viagem ou sem destino. Só lê; a projeção chama para quem está no escopo, quando a rota é refeita.</summary>
    internal static string? TravelIntentTargetFor(WorldState world, Npc npc, MarketIndex marketIndex)
    {
        if (npc.CurrentAction != ActionType.Travel) return null;
        var here = npc.CurrentLocation;
        if (LivingWorld.Simulation.Climate.Gales.RefugeFor(world, npc) is { } refuge) // #317
            return HomeOf(world, npc) is { } own && own.Location == refuge ? Key("household", own.Id.Value)
                : world.Workplaces.FirstOrDefault(w => w.Location == refuge) is { } roof ? Key("workplace", roof.Id.Value) : CellKey("site", refuge);
        if (LivingWorld.Simulation.Economy.Supply.WaterFetch.ErrandDestination(world, npc) is { } water && water != here)
            return HomeOf(world, npc) is { } home && home.Location == water ? Key("household", home.Id.Value) : CellKey("water", water);
        if (LivingWorld.Simulation.Invention.FishingOuting.HomewardOf(world, npc) is not null) return Key("household", npc.Household!.Value.Value); // #176
        if (LivingWorld.Simulation.Cities.Visits.CityVisits.Destination(world, npc) is { } visited)
            return HomeOf(world, npc) is { } returning && returning.Location == visited ? Key("household", returning.Id.Value) : CellKey("site", visited); // #204
        if (LivingWorld.Simulation.Population.Presence.Encounters.ErrandDestination(world, npc) is { } meeting && meeting != here)
            return LivingWorld.Simulation.Cosmos.Landings.Target(world, npc) is { } fallen ? fallen : LivingWorld.Simulation.Population.Presence.Encounters.Bound(world, npc) is { } bound
                ? bound.Person >= 0 ? Key("npc", bound.Person) : Key("household", bound.House) : CellKey("water", meeting);
        if (LivingWorld.Simulation.Crime.CivicDuty.Destination(world, npc) is { } duty && duty != here) return CellKey("site", duty); // #1020
        if (RelocationDestinationOf(world, npc) is { } moving)
            return HomeOf(world, npc) is { } old && old.Location == moving ? Key("household", old.Id.Value) // #201: passa em casa para buscar a pequena
                : world.FindHousehold(npc.Household!.Value)?.PendingRelocationCity is { } city ? "city:" + city.Value.ToString() : null;
        if (IsOutingPurpose(world, npc.TravelPurpose) && !OffShiftFarFromPantry(world, npc))
            return OutingDestinationOf(world, npc, ActionType.Socialize, marketIndex) is { } visit && visit != here ? CompanyKey(world, npc, visit) : null;
        string? purpose = npc.TravelPurpose switch
        {
            ActionType.Buy => BuyKey(world, npc, marketIndex),
            ActionType.Work => WorkKey(world, npc),
            ActionType.Sleep => SleepKey(world, npc),
            ActionType.Eat => EatKey(world, npc),
            _ => null,
        };
        if (purpose is not null) return purpose;
        if (LivingWorld.Simulation.Invention.Leavings.ErrandDestination(world, npc) is { } errand && errand != here)
            return LivingWorld.Simulation.Invention.Leavings.ErrandLeavingId(world, npc) is { } leaving ? Key("leaving", leaving) : null;
        return SleepKey(world, npc) ?? WorkKey(world, npc) ?? BuyKey(world, npc, marketIndex);
    }

    private static LivingWorld.Domain.Population.Family.Household? HomeOf(WorldState world, Npc npc) =>
        npc.Household is { } h ? world.FindHousehold(h) : null;

    private static string Key(string kind, long id) => kind + ":" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string CellKey(string kind, CellCoord cell) =>
        kind + ":" + cell.X.ToString(System.Globalization.CultureInfo.InvariantCulture) + "," + cell.Y.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string? BuyKey(WorldState world, Npc npc, MarketIndex marketIndex) =>
        NearestEssentialsMarket(world, npc, marketIndex) is { } market && market.Location != npc.CurrentLocation ? Key("workplace", market.Id.Value) : null;

    /// <summary>A casa onde vai comer ou, na carestia, o celeiro com a cozinha (#191).</summary>
    private static string? EatKey(WorldState world, Npc npc)
    {
        if (EatDestinationOf(world, npc) is not { } eat || eat == npc.CurrentLocation) return null;
        if (world.Dearth is not null && LivingWorld.Simulation.Economy.Relief.DearthKitchen.Calls(world, npc, world.CurrentDate.TotalHours) is { Workplace: { } kitchen })
            return Key("workplace", kitchen);
        return HomeOf(world, npc) is { } home ? Key("household", home.Id.Value) : null;
    }

    private static string? WorkKey(WorldState world, Npc npc)
    {
        if (LivingWorld.Simulation.Invention.FishingOuting.ShoreNow(world, npc) is { } shore) return shore == npc.CurrentLocation ? null : HomeOf(world, npc)?.Location == shore ? Key("household", npc.Household!.Value.Value) : CellKey("water", shore); // #176
        if (LivingWorld.Simulation.Economy.Supply.Freight.OrderOf(world, npc.Id.Value) is { } order // #179: a banca de quem vende ou quem comprou
            && LivingWorld.Simulation.Economy.Supply.Freight.TargetOf(world, npc) is { } stop)
            return stop == npc.CurrentLocation ? null : !order.Loaded ? Key("workplace", order.From) : order.To != LivingWorld.Simulation.Economy.Supply.Freight.City ? Key("workplace", order.To) : "city:" + order.City.Value;
        if (npc.Employer is { } employer)
            return world.FindWorkplace(employer) is { } work && work.Location != npc.CurrentLocation ? Key("workplace", employer.Value) : null;
        return LivingWorld.Simulation.Cities.Streets.SiteWork.DestinationOf(world, npc) is { } site && site != npc.CurrentLocation ? CellKey("site", site) : null;
    }

    private static string? SleepKey(WorldState world, Npc npc)
    {
        if (SleepDestinationOf(world, npc) is not { } bed || bed == npc.CurrentLocation) return null;
        var rest = RestPlaceResolver.Resolve(world, npc);
        return rest.Kind == RestPlaceKind.Lodging ? Key("building", rest.TargetId)
            : npc.Household is { } h ? Key("household", h.Value) : null;
    }

    /// <summary>A visita: a casa do conhecido que está lá (o de mais afeto, como na escolha), ou o largo da cidade.</summary>
    private static string? CompanyKey(WorldState world, Npc npc, CellCoord visit)
    {
        var targets = world.RelationshipTargetsOf(npc.Id);
        var owned = world.RelationshipsFrom(npc.Id);
        long? best = null;
        double bestAffection = 0;
        for (int i = 0; i < targets.Count; i++)
            if (owned![i].Affection > bestAffection && world.OtherOf(owned[i]) is { IsAlive: true, Household: { } fh }
                && world.FindHousehold(fh) is { IsHomeless: false } friendHome && friendHome.Location == visit)
                (best, bestAffection) = (fh.Value, owned[i].Affection);
        if (best is { } household) return Key("household", household);
        return world.FindCity(npc.City) is { } city && city.Location == visit ? "city:" + city.Id.Value.ToString() : CellKey("site", visit);
    }

    /// <summary>Destino do motivo da viagem (ir comprar, trabalhar ou dormir); nulo se o motivo é outro ou o
    /// NPC já está lá — e então vale a ordem de antes.</summary>
    private static CellCoord? PurposeDestinationOf(WorldState world, Npc npc, MarketIndex marketIndex)
    {
        var destination = npc.TravelPurpose switch
        {
            ActionType.Buy => BuyDestinationOf(world, npc, marketIndex),
            ActionType.Work => WorkDestinationOf(world, npc),
            ActionType.Sleep => SleepDestinationOf(world, npc),
            ActionType.Eat => EatDestinationOf(world, npc),
            _ => null,
        };
        return destination is { } cell && cell != npc.CurrentLocation ? cell : null;
    }

    /// <summary>AD-186: para onde vai quem quer conversar e não tem ninguém perto (<see cref="PsycheRules.SeekCompany"/>): a casa do
    /// conhecido vivo da mesma cidade de quem mais gosta (afeto acima de zero; empate pelo menor id), se lá fica a até
    /// <c>SeekCompanyMaxCells</c> células da casa; sem ninguém, o largo da cidade (o centro). #398 (AD-319): com a saída para ver gente
    /// (<see cref="LivingWorld.Simulation.Objects.SocialOuting.RulesOf"/>) vai pelo que sabe: não vai à casa nem ao largo que lembra vazios a essa hora, e "alguém por perto" é o
    /// alcance da conversa; sem a regra, pela verdade (o conhecido em casa agora, gente no largo agora). Nulo: há alguém por perto, a regra está
    /// desligada, ou não há aonde ir. Só lê.</summary>
    internal static CellCoord? CompanyDestinationOf(WorldState world, Npc npc)
    {
        var psyche = world.NeedsRules.Psyche;
        if (!psyche.Enabled || !psyche.SocializeNeedsCompany || !psyche.SeekCompany || world.FamilyRules.Bonds is not { } bonds) return null;
        // a ida em curso vai ao destino escolhido na saída, guardado no intento (o motivo da viagem fica no NPC depois de chegar:
        // só vale enquanto ainda viaja); não se escolhe de novo a cada despertar
        if (npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == ActionType.Socialize) return CompanyTargetOf(npc);
        long now = world.CurrentDate.TotalHours;
        // quem nem guarda solidão não procura ninguém: o teste mais barato vem antes de achar a casa
        if ((npc.Psyche is not { } stored || now >= stored.CalmFromTick || stored.Loneliness < psyche.SeekCompanyLoneliness * 1000) && !LacksCompany(world, npc, now)) return null;
        if (npc.Household is not { } hh || world.FindHousehold(hh) is not { } home) return null;
        // só quem está em casa e sente falta de gente (convívio abaixo da linha de urgência) sai à procura; o resto conversa onde está
        if (WhyNotSeeking(world, npc, home, now) != SeekGate.Open) return null;
        // a mesma pergunta volta no refino, na saída, na chegada agendada e na conclusão do mesmo tick: só memória do tick
        var last = _company;
        if (ReferenceEquals(last.WorldKey, world.CacheKey) && last.Npc == npc.Id.Value && last.AtMs == world.CurrentDate.TotalMilliseconds && last.From == npc.CurrentLocation)
            return last.Result;
        var result = ComputeCompanyDestination(world, npc, home, bonds);
        _company = (world.CacheKey, npc.Id.Value, world.CurrentDate.TotalMilliseconds, npc.CurrentLocation, result);
        return result;
    }

    [ThreadStatic] private static (object? WorldKey, long Npc, long AtMs, CellCoord From, CellCoord? Result) _company; // #771: a chave é o instante, não a hora

    /// <summary>Por que quem conversa sozinho não sai atrás de alguém (AD-186; só a medida conta): fora de casa, sem falta de gente,
    /// ainda sem solidão, ou passa nas três (e então faltou aonde ir).</summary>
    internal enum SeekGate : byte { Open, Away, Content, NotLonely }

    /// <summary>#426: (mundo, NPC, instante em ms) de quem a decisão em curso achou fora de casa, de folga, querendo conversar. Só vale para essa pessoa nesse instante (#771).</summary>
    [ThreadStatic] private static (object? WorldKey, long Npc, long AtMs) _offDutyAway;

    internal static SeekGate WhyNotSeeking(WorldState world, Npc npc, LivingWorld.Domain.Population.Family.Household home, long now)
    {
        // o mais barato primeiro (custo, AD-186): a solidão guardada, sem decaimento, já é o teto da solidão de agora
        double threshold = world.NeedsRules.Psyche.SeekCompanyLoneliness;
        bool lacks = LacksCompany(world, npc, now); // #1428: a falta de gente já é motivo, sem esperar as noites sozinho
        if (!lacks && (npc.Psyche is not { } stored || now >= stored.CalmFromTick || stored.Loneliness < threshold * 1000)) return SeekGate.NotLonely;
        if (!lacks && 100 - npc.SocialAt(now) <= world.NeedsRules.UrgencyThreshold) return SeekGate.Content;
        // #426: longe de casa só procura quem a decisão deste tick achou de folga (no turno, a pessoa fica no posto)
        if (npc.CurrentLocation != home.Location && !(ReferenceEquals(_offDutyAway.WorldKey, world.CacheKey) && _offDutyAway.Npc == npc.Id.Value && _offDutyAway.AtMs == world.CurrentDate.TotalMilliseconds)) return SeekGate.Away;
        // e só quem já se sente só (a solidão das conversas sem ninguém): uma noite sozinho em casa não tira ninguém de casa
        if (!lacks && LivingWorld.Simulation.Cognition.PsycheMechanic.AffectOf(world, npc, now).Loneliness < threshold) return SeekGate.NotLonely;
        return SeekGate.Open;
    }

    /// <summary>O destino da ida atrás de companhia, escolhido na saída e guardado no intento <c>Socialize</c> ("x,y").</summary>
    internal static CellCoord? CompanyTargetOf(Npc npc)
    {
        if (npc.CurrentIntent != ActionType.Socialize || npc.IntentStatus != IntentStatus.Active || npc.IntentTarget is not { } t) return null;
        int comma = t.IndexOf(',');
        return comma > 0 && int.TryParse(t.AsSpan(0, comma), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int x)
            && int.TryParse(t.AsSpan(comma + 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int y)
            ? new CellCoord(x, y) : null;
    }

    /// <summary>Na saída atrás de companhia (AD-186): guarda no intento o destino que a escolha deste tick deu, para a viagem inteira.
    /// Não apaga um plano de comida em curso (aí a ida não tem destino e se desfaz).</summary>
    internal static void PinCompanyTarget(WorldState world, Npc npc, long now)
    {
        var last = _company;
        CellCoord? chosen = !ReferenceEquals(last.WorldKey, world.CacheKey) || last.Npc != npc.Id.Value || last.AtMs != world.CurrentDate.TotalMilliseconds ? null : last.Result;
        if (chosen is null)
        {
            // #242: sem ida atrás de companhia, o destino do tempo livre (casa, largo, mercado, conhecido, passeio) que a escolha deste tick deu
            var leisure = _leisure;
            if (ReferenceEquals(leisure.WorldKey, world.CacheKey) && leisure.Npc == npc.Id.Value && leisure.AtMs == world.CurrentDate.TotalMilliseconds) chosen = leisure.Result;
        }
        if (chosen is not { } cell) return;
        if (npc.IntentStatus == IntentStatus.Active && npc.CurrentIntent is ActionType.Buy or ActionType.Eat) return;
        npc.SetIntent(ActionType.Socialize, now, CellText(cell));
    }

    [ThreadStatic] private static Dictionary<CellCoord, string>? _cellTexts;

    /// <summary>#153: o texto "x,y" da célula, um por célula: as saídas vão quase sempre aos mesmos lugares (o largo, o mercado, a casa de um conhecido).</summary>
    private static string CellText(CellCoord cell)
    {
        var texts = _cellTexts ??= [];
        if (texts.TryGetValue(cell, out var known)) return known;
        if (texts.Count >= 4096) texts.Clear();
        return texts[cell] = cell.X.ToString(System.Globalization.CultureInfo.InvariantCulture) + "," + cell.Y.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static CellCoord? ComputeCompanyDestination(WorldState world, Npc npc, LivingWorld.Domain.Population.Family.Household home,
        LivingWorld.Domain.Population.Family.SocialBondRules bonds)
    {
        var here = npc.CurrentLocation;
        var psyche = world.NeedsRules.Psyche;
        bool byBelief = LivingWorld.Simulation.Objects.SocialOuting.RulesOf(world) is not null; // #398: o que a pessoa sabe e vê, não a verdade
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (byBelief ? LivingWorld.Simulation.Objects.SocialInteractions.AnyoneInReach(world, npc) : SomeoneWithin(world, npc, here, bonds.SocializeRadius)) return null;

        CellCoord? best = null;
        double bestAffection = 0;
        long bestId = long.MaxValue;
        var targets = world.RelationshipTargetsOf(npc.Id);
        var owned = world.RelationshipsFrom(npc.Id);
        // #286: no mundo com visitas de verdade (Social.rules.visits) a casa do outro é pela campainha (Visits.TryDecide), nunca entrando: a ida atrás de companhia vai ao largo
        int friends = DoorbellVisits(world) ? 0 : targets.Count;
        for (int i = 0; i < friends; i++)
        {
            double affection = owned![i].Affection;
            if (affection <= 0 || affection < bestAffection || (affection == bestAffection && targets[i].Value > bestId)) continue;
            if (world.OtherOf(owned[i]) is not { IsAlive: true } friend || friend.City != npc.City) continue;
            // a visita é na casa do conhecido: o destino não foge durante a ida. #398: de casa ela não vê se ele está lá; não vai se lembra a casa vazia a essa hora
            // (sem a regra, pela verdade: só quando ele está lá agora)
            if (friend.Household is not { } fh || world.FindHousehold(fh) is not { IsHomeless: false } friendHome
                || (byBelief ? LivingWorld.Simulation.Objects.SocialOuting.Belief(world, npc, friendHome.Location, nowMs) < 1 : friend.CurrentLocation != friendHome.Location)) continue;
            var cell = friendHome.Location;
            // perto de casa pela medida barata (células, sem rota): a rota de cada amigo enchia a memória do alcance da despensa
            if (cell == here || Math.Max(Math.Abs(cell.X - home.Location.X), Math.Abs(cell.Y - home.Location.Y)) > psyche.SeekCompanyMaxCells) continue;
            if (KnowledgeMechanic.Shuns(world, npc, cell, world.CurrentDate.TotalHours)) continue; // #145: não vai onde lembra de perigo
            (best, bestAffection, bestId) = (cell, affection, friend.Id.Value);
        }
        if (best is not null) return best;
        // #426: longe de casa, sem conhecido nem largo com gente, volta para casa se mora com alguém (a família está lá): antes conversava sozinho no posto
        // #186: sem conhecido em casa, a mesa aberta de alguém (há gente lá, é para isso que ela existe)
        if (LivingWorld.Simulation.Cities.Houses.OpenHouses.TableNear(world, npc, home.Location) is { } table && table != here
            && (!byBelief || LivingWorld.Simulation.Objects.SocialOuting.Belief(world, npc, table, nowMs) >= 1)) return table;
        CellCoord? homeward = here != home.Location && home.Members.Count > 1 && !home.IsHomeless ? home.Location : null;
        if (world.FindCity(npc.City) is not { } city || city.Location == here || KnowledgeMechanic.Shuns(world, npc, city.Location, world.CurrentDate.TotalHours) // #145
            || Math.Max(Math.Abs(city.Location.X - home.Location.X), Math.Abs(city.Location.Y - home.Location.Y)) > psyche.SeekCompanyMaxCells
            || (!byBelief
                ? !SomeoneWithin(world, npc, city.Location, bonds.SocializeRadius) // ao largo só se há gente lá: ninguém sai para a praça vazia
                : LivingWorld.Simulation.Objects.SocialOuting.Belief(world, npc, city.Location, nowMs) < 1)) // #378: de casa ela não vê o largo; não vai se lembra dele vazio a essa hora
            return homeward;
        return city.Location;
    }

    /// <summary>AD-186: quem quer conversar e está sozinho, para a leitura do cérebro: o conhecido que iria procurar (−1 = o largo), ou
    /// nulo se tem alguém perto ou não vai a lugar nenhum. Só lê.</summary>
    public static long? CompanySought(WorldState world, Npc npc)
    {
        if (CompanyDestinationOf(world, npc) is not { } cell) return null;
        var targets = world.RelationshipTargetsOf(npc.Id);
        long best = -1;
        double bestAffection = 0;
        var owned = world.RelationshipsFrom(npc.Id);
        bool byBelief = LivingWorld.Simulation.Objects.SocialOuting.RulesOf(world) is not null; // #398: vai à casa dele, não aonde ele está
        for (int i = 0; i < targets.Count; i++)
            if (owned![i].Affection > bestAffection && world.OtherOf(owned[i]) is { IsAlive: true } friend
                && (byBelief ? friend.Household is { } fh && world.FindHousehold(fh) is { IsHomeless: false } fhome && fhome.Location == cell : friend.CurrentLocation == cell))
                (best, bestAffection) = (friend.Id.Value, owned[i].Affection);
        return best;
    }

    private static bool SomeoneWithin(WorldState world, Npc npc, CellCoord here, int radius)
    {
        var everyone = world.AliveNpcIndex.Alive;
        int side = 2 * radius + 1;
        if (everyone.Count <= 2 * side * side)
        {
            for (int i = 0; i < everyone.Count; i++)
            {
                var other = everyone[i];
                if (other.Id != npc.Id && other.City == npc.City
                    && Math.Abs(other.CurrentLocation.X - here.X) <= radius && Math.Abs(other.CurrentLocation.Y - here.Y) <= radius)
                    return true;
            }
            return false;
        }
        for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                var bucket = world.AliveNpcIndex.At(new CellCoord(here.X + dx, here.Y + dy));
                for (int i = 0; i < bucket.Count; i++)
                    if (bucket[i].Id != npc.Id && bucket[i].City == npc.City) return true;
            }
        return false;
    }

    /// <summary>#151: já está na cidade para onde a casa se muda. #1428: também quem espera ali que outro traga a pequena da casa (aí <see cref="RelocationDestinationOf"/> é nulo).</summary>
    private static bool AwaitsTheMove(WorldState world, Npc npc) =>
        npc.Household is { } h && world.FindHousehold(h)?.PendingRelocationCity is { } moving && world.FindCity(moving)?.Location == npc.CurrentLocation;

    private static CellCoord? RelocationDestinationOf(WorldState world, Npc npc) =>
        npc.Household is { } householdId
        && world.FindHousehold(householdId) is { PendingRelocationCity: { } cityId } home
        && world.FindCity(cityId) is { } city
            ? LivingWorld.Simulation.Population.Family.ChildCare.MovingTo(world, npc, home, city.Location) // #201: com criança pequena, alguém a leva
            : null;
}
