using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#297 (AD-326): a saída de casa por passatempo (<c>DayPlan.pastimes</c>, <c>kind: outing</c>), no mesmo ranking da TV e do sofá. Os lugares, do dado:
/// <list type="bullet">
/// <item><c>walk</c>: a caminhada pelo bairro, fora do mapa (o caminho da ida às lojas: a porta, os dois eventos, a volta para dentro de casa);</item>
/// <item><c>shop</c>: ir olhar a loja (a de móveis), fora do mapa pelo mesmo caminho, só se ela abre na chegada; volta com o momento do humor que pode virar desejo (a meta <c>moment</c>);</item>
/// <item><c>square</c>: o largo da cidade, NO mapa: a pessoa anda até lá pela viagem da folga (#242) e fica o que sorteou; lá vale o que já existe (a conversa com quem está ao alcance, a desistência
/// de quem não vê ninguém, #378); o peso do largo é o do costume que ela lembra (<see cref="SocialOuting.Belief"/>), não a verdade;</item>
/// <item><c>fair</c> (#1027): passear na feira de rua, numa barraca com quem venda: a pessoa come alguma coisa da banca e vê gente (<see cref="FairSellers"/>);</item>
/// <item><c>venue</c> (#1371): um lugar do tipo <c>store</c> (a taverna), NO mapa como o largo: só quem o conhece vai; lá pede o que lhe faz falta e cabe no bolso (<see cref="PlacePantry.Order"/>);</item>
/// <item><c>trip</c> (#296): o passeio longe, fora do bairro, só com o carro da casa (<see cref="DailyCar"/>).</item>
/// <item><c>town</c> (#1367): o passeio fora do mapa de ônibus (<see cref="Transit.TransitRides"/>), de quem não tem carro livre.</item>
/// </list>
/// A luz do dia e a chuva são o que ela vê da janela. Na volta, os efeitos do dado por hora fora (a diversão, o cansaço, a fome), a prática da habilidade e o momento do humor cujo gatilho é o uso com o id do passatempo.
/// Só quem o motor decide (como a visita e o mercado): o corpo do jogador anda aonde ele mandar.</summary>
public static class PastimeOuting
{
    public const string Walk = "walk", Shop = "shop", Square = "square", Fair = "fair", Trip = "trip", Venue = "venue", Town = "town";
    internal const string Away = "away";
    private const string Go = "go", There = "there";
    private const long MinuteMs = 60_000L;

    /// <summary>A ida ao largo que não sai de casa nesse prazo (a refeição, a cama, o banheiro vieram antes) se desfaz: a vontade passou.</summary>
    private const int LeaveWithinMin = 30;

    /// <summary>A saída da pessoa em curso, ou nula.</summary>
    public static OutingState? Of(WorldState world, Npc npc)
    {
        if (world.Careers?.Outings is not { Count: > 0 } list) return null;
        foreach (var o in list)
            if (o.Npc == npc.Id.Value) return o;
        return null;
    }

    /// <summary>Fora do mapa numa caminhada ou olhando a loja (a rotina e o cuidado da casa esperam a volta, como no turno).</summary>
    public static bool IsAway(WorldState world, Npc npc) => Of(world, npc) is { Stage: Away };

    /// <summary>O passatempo de saída cabe agora? (as guardas além das do ranking: ninguém já fora, a luz do dia e a chuva que ela vê, o lugar existe e a volta cabe antes do próximo compromisso).</summary>
    public static bool Can(WorldState world, Npc npc, PlanPastime item, int slackMin, long nowMs)
    {
        if (item.Outing is not { } o || npc.ControllerId is not null || Of(world, npc) is not null || CareerWork.IsAway(world, npc) || Visits.Holds(world, npc) || Visits.Receives(world, npc)) return false;
        if (!Sky(world, npc, o, nowMs) || npc.AgeYears(world.CurrentDate) < o.MinAge) return false;
        if (o.Place != Venue && MateOut(world, npc) && LeavesSmall(world, npc, nowMs, nowMs)) return false; // #1371: o outro saiu contando com ela em casa
        return o.Place switch
        {
            Square => SquareOf(world, npc) is not null && Fits(world, npc, (o.StayMaxMin + 2L * o.WalkMin + slackMin) * MinuteMs, nowMs),
            Venue => VenueOf(world, npc, o) is { } venue && !StudySecrets.Hidden(world, npc, venue.Location) && !BodySymptoms.WantsRest(world, npc, nowMs)
                && (o.StayMaxMin + slackMin) * MinuteMs + 2 * ShopTrip.WalkToMs(world, npc, venue, o.WalkMin) is var takes && Fits(world, npc, takes, nowMs) && !Expected(world, npc, nowMs, nowMs + takes) && !LeavesSmall(world, npc, nowMs, nowMs + takes) && PlacePantry.Affords(world, npc, venue, nowMs)
                && ShopTrip.WalkToMs(world, npc, venue, o.WalkMin) is var walk && PlacePantry.OpenAt(world, venue, nowMs + walk) && PlacePantry.OpenAt(world, venue, nowMs + walk + o.StayMinMin * MinuteMs), // #1281: a porta ainda aberta quando ela chegar e pelo menos o tempo de um copo
            Fair => FairSellers.Stroll(world, npc, o, slackMin, o.StayMinMin, nowMs) is not null,
            Shop => StoreOf(world, o) is { } store && ShopTrip.Plan(world, npc, store, o.WalkMin, o.StayMinMin, slackMin, nowMs, onFoot: true) is not null,
            Trip => TripPlan(world, npc, o, o.StayMinMin, slackMin, nowMs) is not null,
            Town => BusPlan(world, npc, o.StayMinMin, slackMin, nowMs) is not null,
            _ => ShopTrip.Plan(world, npc, o.WalkMin * MinuteMs, o.StayMinMin, slackMin, nowMs, 0) is not null,
        };
    }

    /// <summary>O peso do lugar pelo que a pessoa sabe: o largo que ela lembra vazio a essa hora pesa menos (o costume de #378); os outros lugares, 1.</summary>
    public static double Belief(WorldState world, Npc npc, PlanPastime item, long nowMs) =>
        item.Outing is { Place: Square } && SquareOf(world, npc) is { } cell ? SocialOuting.Belief(world, npc, cell, nowMs)
        : item.Outing is { Place: Venue } o && VenueOf(world, npc, o) is { } venue ? SocialOuting.Belief(world, npc, venue.Location, nowMs) * KnowledgeMechanic.PlaceAppeal(world, npc, venue.Location, world.CurrentDate.TotalHours) * Near(world, npc, venue, o) : 1;

    /// <summary>Quanto da saída é estar lá, e não andar até lá: o lugar longe puxa menos.</summary>
    private static double Near(WorldState world, Npc npc, Workplace venue, PlanOuting o)
    {
        double stay = (o.StayMinMin + o.StayMaxMin) / 2.0 * MinuteMs;
        return stay / (stay + 2 * ShopTrip.WalkToMs(world, npc, venue, o.WalkMin));
    }

    /// <summary>Sai. Verdadeiro se saiu (fora do mapa) ou decidiu ir ao largo (a viagem sai neste despertar, pela folga).</summary>
    public static bool Start(WorldState world, TickContext ctx, Npc npc, PlanPastime item, int slackMin, WorldRng rng, long nowMs)
    {
        if (item.Outing is not { } o) return false;
        int stay = o.StayMinMin + (int)(rng.NextDouble() * (o.StayMaxMin - o.StayMinMin + 1));
        var ledger = world.CareersLedger();
        if (o.Place is Square or Venue)
        {
            var venue = o.Place == Venue ? VenueOf(world, npc, o) : null;
            if ((o.Place == Venue ? venue?.Location : SquareOf(world, npc)) is not { } cell) return false;
            Add(ledger, new OutingState { Npc = npc.Id.Value, Item = item.Id, Place = o.Place, Stage = Go, LeftMs = nowMs, BackMs = nowMs + LeaveWithinMin * MinuteMs, StayMs = stay * MinuteMs, X = cell.X, Y = cell.Y, Store = venue?.Id.Value ?? 0 });
            world.CareersChanged();
            return true;
        }

        if (o.Place == Fair) return FairSellers.StartStroll(world, ctx, npc, item.Id, o, slackMin, stay, nowMs);

        Workplace? store = null;
        var bus = o.Place == Town ? BusPlan(world, npc, stay, slackMin, nowMs) : null;
        (long AtMs, long BackMs)? plan = o.Place == Town ? bus is null ? null : (bus.InTownMs, bus.HomeMs) : o.Place == Shop
            ? (store = StoreOf(world, o)) is { } s ? ShopTrip.Plan(world, npc, s, o.WalkMin, stay, slackMin, nowMs, onFoot: true) : null
            : o.Place == Trip ? TripPlan(world, npc, o, stay, slackMin, nowMs)
            : ShopTrip.Plan(world, npc, o.WalkMin * MinuteMs, stay, slackMin, nowMs, 0);
        if (plan is not { } p) return false;
        ShopTrip.Leave(world, ctx, npc, p, "oa", "ob", nowMs, place: store, walkMs: store is { } at ? ShopTrip.WalkMs(world, npc, at, o.WalkMin, strolls: true) : o.Place == Trip ? o.WalkMin * MinuteMs : 0); // a porta veste a roupa de sair antes de a saída entrar no livro (fora dele a pessoa não está "no turno")
        Add(ledger, new OutingState { Npc = npc.Id.Value, Item = item.Id, Place = o.Place, Stage = Away, LeftMs = nowMs, BackMs = p.BackMs, Store = store?.Id.Value ?? 0 });
        if (bus is not null) Transit.TransitRides.SetOut(world, ctx, npc, bus, nowMs);
        world.CareersChanged();
        return true;
    }

    /// <summary>#1367: o ônibus de ida e o de volta cabem antes do próximo compromisso.</summary>
    private static Transit.TransitPlan? BusPlan(WorldState world, Npc npc, int stay, int slackMin, long nowMs) =>
        world.TransitRules is not null && Transit.TransitRides.ForOuting(world, npc, stay, nowMs) is { } bus && ShopTrip.Plan(world, npc, Math.Max(0, bus.HomeMs - nowMs - stay * MinuteMs) / 2, stay, slackMin, nowMs, 0) is not null ? bus : null;

    /// <summary>Os eventos da saída fora do mapa: na chegada à loja (<c>oa</c>) nada muda (ela só olha); na volta (<c>ob</c>) entra em casa e sente o que a saída deu. Evento que já não é o da saída dela sai sem efeito.</summary>
    public static void Event(WorldState world, TickContext ctx, Npc npc, long atMs, string stage)
    {
        if (Of(world, npc) is not { Stage: Away } trip) return;
        if (stage != "ob") { FairSellers.Event(world, npc, trip, atMs, stage); return; }
        if (trip.BackMs != atMs || npc.IsAlive && Transit.TransitRides.Missed(world, ctx, npc, atMs)) return; // #1541: o ônibus da volta não veio
        Remove(world, trip);
        if (!npc.IsAlive) return;
        ShopTrip.Return(world, ctx, npc);
        if (trip.Place == FairSellers.Selling) { FairSellers.Settle(world, ctx, npc, trip, atMs); return; }
        Settle(world, npc, trip.Item, trip.BackMs - trip.LeftMs, atMs);
    }

    /// <summary>#1264: pega no meio da saída: conta o tempo que ficou fora. Quem vendia na feira larga a banca (o que vendeu já é dela).</summary>
    internal static void Cut(WorldState world, TickContext ctx, Npc npc)
    {
        if (Of(world, npc) is not { } trip) return;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        Remove(world, trip);
        if (trip.Stage != Go && trip.Place != FairSellers.Selling) Settle(world, npc, trip.Item, Math.Min(nowMs, trip.BackMs) - trip.LeftMs, nowMs);
    }

    /// <summary>A ida ao largo começou e a pessoa ainda está em casa: este despertar é a saída (o decisor troca o cuidado pela viagem da folga).</summary>
    public static bool HeadsOut(WorldState world, Npc npc) => npc.ControllerId is null && Of(world, npc) is { Stage: Go } && CriticalNeeds.AtHomeNow(world, npc);

    /// <summary>Aonde a folga leva quem está numa saída ao largo: na ida e na estada, o largo; passada a estada, a casa. Nulo sem saída no mapa. Só lê.</summary>
    public static CellCoord? Destination(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world, npc) is not { Place: Square or Venue } o || o.Stage is not (Go or There)) return null;
        if (o.Stage == There && nowMs >= o.BackMs) return npc.Household is { } hh && world.FindHousehold(hh) is { IsHomeless: false } home ? home.Location : null;
        return new CellCoord(o.X, o.Y);
    }

    /// <summary>O fim da estada no largo, para o despertar (sem ele a pessoa só voltava na hora cheia seguinte). Nulo fora da estada. Só lê.</summary>
    internal static long? DueMs(WorldState world, Npc npc) => Of(world, npc) is { Stage: There } o ? o.BackMs : null;

    /// <summary>O olhar de quem está numa saída ao largo, a cada despertar (escreve): chegou ao largo, a estada começa; saiu dele (voltou, desistiu, foi a outro lugar), a saída acaba e conta o tempo
    /// que ficou; a ida que não saiu de casa em meia hora (a fome, a cama vieram antes) se desfaz.</summary>
    internal static void Look(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world, npc) is not { Place: Square or Venue } o) return;
        var cell = new CellCoord(o.X, o.Y);
        bool atPlace = npc.CurrentLocation == cell && npc.CurrentAction is not (ActionType.Travel or ActionType.Work); // quem começou o turno ali já não está a passeio
        if (o.Stage == Go)
        {
            if (atPlace && o.Place == Venue && world.FindWorkplace(new WorkplaceId(o.Store)) is { } shut && !(PlacePantry.OpenAt(world, shut, nowMs) && PlacePantry.Attended(world, shut))) Remove(world, o); // #1281: deu com a porta fechada
            else if (atPlace)
            {
                o.Stage = There;
                o.LeftMs = nowMs;
                o.BackMs = ClosesBy(world, o, nowMs, nowMs + o.StayMs);
                world.CareersChanged();
            }
            else if (npc.CurrentAction != ActionType.Travel && (CriticalNeeds.AtHomeNow(world, npc) ? nowMs >= o.BackMs : true)) Remove(world, o);
            // a ida que virou outra (a cama, a comida: chegou ao largo e voltou para deitar) também se desfaz. Antes ela seguia "a caminho" e cada volta para casa era de novo a saída
            // (HeadsOut troca o cuidado pela ida): o Seu Tomás, doente, ia e voltava entre a casa e o largo a cada 10 min por horas
            else if (npc.CurrentAction == ActionType.Travel && npc.TravelPurpose is not (null or ActionType.Idle or ActionType.Socialize)) Remove(world, o);
            return;
        }

        if (atPlace) return;
        Remove(world, o);
        Settle(world, npc, o.Item, Math.Min(nowMs, o.BackMs) - o.LeftMs, nowMs);
    }

    /// <summary>#1281: o fim da estada, no máximo a hora cheia em que o lugar fecha.</summary>
    private static long ClosesBy(WorldState world, OutingState o, long fromMs, long untilMs)
    {
        if (o.Place != Venue || world.FindWorkplace(new WorkplaceId(o.Store)) is not { } venue) return untilMs;
        for (long at = (fromMs / WorldMillis.PerHour + 1) * WorldMillis.PerHour; at < untilMs; at += WorldMillis.PerHour)
            if (!PlacePantry.OpenAt(world, venue, at)) return at;
        return untilMs;
    }

    /// <summary>#1371: no lugar que escolheu, e de mãos livres, ela pede alguma coisa, se quer. Verdadeiro se pediu.</summary>
    internal static bool Enjoy(WorldState world, TickContext ctx, Npc npc) =>
        npc.ControllerId is null && npc.BodyTask is null && Of(world, npc) is { Place: Venue, Stage: There } o && world.CurrentDate.TotalMilliseconds < o.BackMs && !SocialOuting.GaveUpHere(world, npc)
        && world.FindWorkplace(new WorkplaceId(o.Store)) is { } venue && Stands(world, venue) && PlacePantry.Order(world, ctx, npc, venue);

    /// <summary>De pé, aberto, sem fogo e sem virar ruína.</summary>
    private static bool Stands(WorldState world, Workplace venue) =>
        !venue.Closed && venue.Building is { } id && StudyFoundations.HurtPm(world, venue) < 1000 && !LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, id.Value);

    /// <summary>Alguém da casa dela está num lugar desses agora.</summary>
    private static bool MateOut(WorldState world, Npc npc)
    {
        if (npc.Household is not { } h || world.Careers?.Outings is not { } list) return false;
        foreach (var o in list)
            if (o.Place == Venue && o.Npc != npc.Id.Value && world.FindNpc(new NpcId(o.Npc))?.Household == h) return true;
        return false;
    }

    /// <summary>O lugar do tipo do dado, de pé, na cidade dela: o mais perto dela (empate, o de menor id).</summary>
    private static Workplace? VenueOf(WorldState world, Npc npc, PlanOuting o)
    {
        Workplace? best = null;
        long near = long.MaxValue;
        foreach (var w in world.Workplaces)
        {
            if (w.LocationType.Id != o.Store || w.City != npc.City || !Stands(world, w)) continue;
            long dx = w.Location.X - npc.CurrentLocation.X, dy = w.Location.Y - npc.CurrentLocation.Y, far = dx * dx + dy * dy;
            if (best is null || far < near || far == near && w.Id.Value < best.Id.Value) (best, near) = (w, far);
        }

        return best;
    }

    /// <summary>A aula, o jogo ou a festa a que foi chamada começa (ou ainda corre) enquanto ela estaria fora: quem ensina não deixa a turma esperando.</summary>
    internal static bool Expected(WorldState world, Npc npc, long fromMs, long toMs)
    {
        for (var at = npc.Invitation; at is not null; at = at.Next)
            if (at.FromTick * WorldMillis.PerHour < toMs && at.ToTick * WorldMillis.PerHour > fromMs) return true;
        return false;
    }

    /// <summary>Há em casa quem é novo demais para ficar só, e ninguém de idade fica com ele: nem quem está fora ou de saída, nem quem tem turno ou chamado antes de <paramref name="untilMs"/>.</summary>
    internal static bool LeavesSmall(WorldState world, Npc npc, long nowMs, long untilMs)
    {
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return false;
        int minds = (world.FamilyRules.SmallChild ?? SmallChildRules.Default).MinderFromAgeYears;
        bool small = false;
        foreach (var id in home.Members)
        {
            if (id == npc.Id || world.FindNpc(id) is not { IsAlive: true, IsAway: false } other) continue;
            if (other.AgeYears(world.CurrentDate) < minds) small = true;
            else if (!world.IsHeld(id) && !HouseholdCare.IsDependent(world, id) && Of(world, other) is null && !CareerWork.IsAway(world, other) && CriticalNeeds.AtHomeNow(world, other)
                && !(HomePlan.NextCommitment(world, other, nowMs) is { } next && next.Leave < untilMs) && !Expected(world, other, nowMs, untilMs)) return false;
        }

        return small;
    }

    /// <summary>O que a saída deu, pelo tempo fora (os efeitos e a prática por hora do dado) e o momento do humor do passatempo.</summary>
    private static void Settle(WorldState world, Npc npc, string itemId, long spentMs, long nowMs)
    {
        if (spentMs <= 0 || HomePlan.Of(world)?.Pastimes?.Items.FirstOrDefault(i => i.Id == itemId) is not { Outing: { } o }) return;
        double hours = spentMs / (double)WorldMillis.PerHour;
        foreach (var e in o.Effects) HomeLife.Add(world, npc, e.Need, e.PerHour * hours, nowMs);
        if (o.Practice is { } practice)
            foreach (var p in practice) npc.GainSkill(new SkillType(p.Skill), p.PerHour * hours, 100);
        MoodMechanic.OnUse(world, npc, itemId, nowMs);
        FaithMechanic.Practiced(world, npc, itemId, nowMs, spentMs / (double)Math.Max(MinuteMs, o.StayMinMin * MinuteMs)); // #305: a roda de oração
    }

    private static bool Fits(WorldState world, Npc npc, long needMs, long nowMs) =>
        !HomePlan.MealAtHand(world, npc, nowMs) && (HomePlan.NextCommitment(world, npc, nowMs) is not { } next || next.Leave - nowMs >= needMs);

    /// <summary>Luz do dia e tempo seco, se o dado pede: o que ela vê da janela.</summary>
    private static bool Sky(WorldState world, Npc npc, PlanOuting o, long nowMs) =>
        !(o.Daylight && HomeTending.IsDarkAt(world, nowMs)) && !(o.Dry && WeatherNow.RowAt(world, npc.CurrentLocation) is { Kind: Precipitation.Rain });

    /// <summary>#296: o passeio longe só sai de carro (a pé ninguém vai): com o carro da casa livre e a volta antes do próximo compromisso e da próxima refeição da casa (o casal segue comendo junto).</summary>
    private static (long AtMs, long BackMs)? TripPlan(WorldState world, Npc npc, PlanOuting o, int stay, int slackMin, long nowMs) =>
        DailyCar.GoMs(world, npc, o.WalkMin * MinuteMs, 0, stay, nowMs) is { } go && ShopTrip.Plan(world, npc, go, stay, slackMin, nowMs, 0) is { } plan
            && !HomePlan.MealAtHand(world, npc, plan.BackMs) && !MateJustUp(world, npc) ? plan : null;

    /// <summary>O cônjuge se levantou agora e o dia dele ainda não entrou no livro (o ritmo o dá por dormindo): a refeição dele, a do acordar, ainda não aparece nas janelas, e ninguém sai de carro nessa hora.</summary>
    private static bool MateJustUp(WorldState world, Npc npc) =>
        npc.Spouse is { } sp && world.Careers?.RhythmOf(sp.Value) is { Asleep: true } && world.FindNpc(sp) is { IsAlive: true } mate && mate.Household == npc.Household && mate.CurrentAction != ActionType.Sleep;

    /// <summary>O largo da cidade da pessoa.</summary>
    private static CellCoord? SquareOf(WorldState world, Npc npc) => world.FindCity(npc.City) is { } city ? city.Location : null;

    /// <summary>A loja do tipo de lugar do dado (a de menor id, aberta ou não: a hora é conferida na chegada).</summary>
    private static Workplace? StoreOf(WorldState world, PlanOuting o)
    {
        Workplace? best = null;
        foreach (var w in world.Workplaces)
            if (!w.Closed && w.LocationType.Id == o.Store && w.Building is not null && (best is null || w.Id.Value < best.Id.Value)) best = w;
        return best;
    }

    internal static void Add(CareerLedger ledger, OutingState state)
    {
        var list = ledger.Outings ??= [];
        int at = 0;
        while (at < list.Count && list[at].Npc < state.Npc) at++;
        list.Insert(at, state);
    }

    private static void Remove(WorldState world, OutingState state)
    {
        if (world.Careers?.Outings is not { } list) return;
        list.Remove(state);
        if (list.Count == 0) world.Careers.Outings = null;
        world.CareersChanged();
    }
}
