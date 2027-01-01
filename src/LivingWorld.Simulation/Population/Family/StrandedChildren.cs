using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>A pequena que ainda não anda e ficou só fora de casa (#201): quem a levava morreu, ou separaram-se no caminho. Ela fica onde caiu, com a
/// fome, a sede e o frio de qualquer um, até alguém que a veja, a ouça ou dê por falta dela decidir ir; ninguém sabe de longe o que não viu.
/// Quem a acha a leva nos braços (<see cref="ChildCare"/>) para a família ou, sem família, para quem a acolhe (<see cref="OrphanCareSystem"/>).
/// Tudo no despertar dela, de hora em hora; sem nenhuma (<c>WorldState.Stranded</c> nulo) nada roda.</summary>
public static class StrandedChildren
{
    private const string Source = OrphanCareSystem.SystemName;

    /// <summary>O que o jogador vê ao lado dela, para levá-la.</summary>
    public const string OfferKind = "lone-child";

    /// <summary>Quem saiu e em tantas horas não chegou desistiu: outro pode ir.</summary>
    private const int GiveUpHours = 12;

    /// <summary>Chegou e não havia ninguém em casa: volta a tentar depois disto, com ela nos braços.</summary>
    private const int RetryHours = 3;

    internal static StrandedChild? Of(WorldState world, NpcId child)
    {
        if (world.Stranded is not { } book) return null;
        foreach (var e in book.Children) if (e.Child == child.Value) return e;
        return null;
    }

    private static StrandedChild? SoughtBy(WorldState world, NpcId npc)
    {
        if (world.Stranded is not { } book) return null;
        foreach (var e in book.Children) if (e.Seeker == npc.Value) return e;
        return null;
    }

    /// <summary>Está só, ou nos braços de quem a achou, e ainda não chegou a uma casa: ninguém a muda de família à distância.</summary>
    internal static bool Holds(WorldState world, Npc npc) => Of(world, npc.Id) is not null;

    /// <summary>Vai buscar uma que ficou só, ou a leva para casa.</summary>
    internal static bool Fetches(WorldState world, NpcId npc) => SoughtBy(world, npc) is not null;

    /// <summary>Está no chão, só, na rua: a noite gelada a alcança, tenha a família casa ou não. A que ficou dentro de um prédio (a oficina) tem teto.</summary>
    internal static bool LiesOut(WorldState world, Npc npc) => Of(world, npc.Id) is { Carried: false } && Players.PlayerGround.InsideBuilding(world, npc) is null;

    /// <summary>Quem a leva é quem a achou, e não alguém da casa dela.</summary>
    internal static bool RescuedBy(WorldState world, Npc carrier, Npc child) => Of(world, child.Id) is { Carried: true } e && e.Seeker == carrier.Id.Value;

    // ---- fica só ----

    /// <summary><paramref name="dying"/> vai morrer, foi sequestrado ou some: as que levava ficam onde ele estava, que no meio de uma ida é o caminho
    /// e não a saída. Verdadeiro = ficou alguma que não anda, e isso é a causa (<see cref="CausedBy"/>).</summary>
    internal static bool Fall(WorldState world, TickContext ctx, Npc dying)
    {
        if (dying.Arms is not { } arms) return false;
        if (arms.Lifted)
        {
            LivingWorld.Simulation.Players.LiftedPeople.PutDown(world, dying, ctx, lost: true); // #1361
            return false;
        }
        var small = new List<Npc>(arms.Children.Count);
        foreach (long id in arms.Children)
            if (world.FindNpc(new NpcId(id)) is { IsAlive: true } child && child.CarriedBy == dying.Id.Value && child.CurrentLocation == dying.CurrentLocation) small.Add(child);
        if (dying.CurrentAction == ActionType.Travel && TravelPose.CellAt(world, dying, ctx.CurrentMs) is var here && here != dying.CurrentLocation)
        {
            foreach (var child in small) Put(world, child, here, ctx.CurrentTick);
            Put(world, dying, here, ctx.CurrentTick);
            dying.SetCurrentActionAtMs(ActionType.Idle, ctx.CurrentMs);
        }
        ChildCare.Release(world, dying);
        bool any = false;
        foreach (var child in small) any |= Open(world, child, dying.Id.Value, ctx.CurrentTick);
        return any;
    }

    private static void Put(WorldState world, Npc npc, CellCoord cell, long tick)
    {
        BehaviorDecisionSystem.StepOutFor(world, npc, cell);
        npc.MoveTo(cell, tick);
    }

    internal static void CausedBy(WorldState world, Npc gone, long evt)
    {
        foreach (var e in world.StrandedBook().Children) if (e.Carrier == gone.Id.Value && e.Cause is null) e.Cause = evt;
    }

    /// <summary><paramref name="npc"/> passa a ser conduzido por um jogador, ou some: se ia buscá-la, já não vai, e outro pode ir na mesma hora. A que
    /// ele já leva segue nos braços dele, e a hora de tentar de novo a porta passa a ser a que o jogador quiser.</summary>
    internal static void CallOff(WorldState world, Npc npc)
    {
        if (SoughtBy(world, npc.Id) is not { } e || e.Carried && !e.NobodyIn) return;
        world.StrandedBook();
        if (e.Carried)
        {
            (e.NobodyIn, e.NotBeforeTick) = (false, 0);
            return;
        }
        LetGo(e);
        world.ReplaceNpcWake(e.Child, world.CurrentDate.TotalHours + 1);
    }

    /// <summary>Já não está com quem a levava: se não anda e não está em casa, fica ali. A que já anda segue por conta própria.</summary>
    internal static bool Open(WorldState world, Npc child, long carrier, long now)
    {
        if (ChildCare.RulesOf(world) is not { } rules || Safe(world, rules, child)) return false;
        var book = world.StrandedBook();
        if (Of(world, child.Id) is { } known) LetGo(known);
        else book.Children.Add(new StrandedChild { Child = child.Id.Value, Carrier = carrier, SinceTick = now });
        world.ReplaceNpcWake(child.Id.Value, now + 1);
        return true;
    }

    /// <summary>Morta, em casa, em mãos de outro (presa com a mãe, sequestrada), conduzida por alguém, ou já anda: não é daqui.</summary>
    private static bool Safe(WorldState world, SmallChildRules rules, Npc child) =>
        !child.IsAlive || child.AgeYears(world.CurrentDate) >= rules.WalksFromAgeYears || child.ControlledAction is not null || child.ControllerId is not null
        || child.IsAway || child.DisappearedAtTick is not null || world.IsHeld(child.Id) || ChildCare.InCell(world, child) || ChildCare.IsHome(world, child);

    /// <summary>Ninguém vai mais, ou quem a levava a largou: neste caso, ainda que viesse da casa de quem a acolheu, agora está só de verdade.</summary>
    private static void LetGo(StrandedChild e) =>
        (e.Hosted, e.Seeker, e.Carried, e.House, e.Caregiver, e.Bond, e.NotBeforeTick, e.NobodyIn) = (e.Hosted && !e.Carried, null, false, null, null, null, 0, false);

    /// <summary>A pequena voltou a ser da casa de <paramref name="parent"/>, que saiu da cadeia ou do cativeiro, e ainda está na de quem a acolheu: não anda
    /// até lá sozinha. Ele vai buscá-la, se pode; senão, quem está perto dela a leva.</summary>
    internal static void AwaitFetching(WorldState world, Npc child, Npc parent)
    {
        long now = world.CurrentDate.TotalHours;
        if (!Open(world, child, parent.Id.Value, now) || Of(world, child.Id) is not { } e) return;
        e.Hosted = true;
        if (CanGo(world, ChildCare.RulesOf(world)!, parent, now, going: false, asleep: true)) Send(world, e, parent, now);
    }

    private static void Close(WorldState world, StrandedChild e)
    {
        world.StrandedBook().Children.Remove(e);
        world.TrimStranded();
    }

    /// <summary>Morreu, ou a sequestraram: a espera acaba, e quem ia ou a levava já não tem aonde ir.</summary>
    internal static void Forget(WorldState world, Npc npc)
    {
        if (Of(world, npc.Id) is { } e) Close(world, e);
    }

    // ---- a espera ----

    /// <summary>O despertar da que está só: dorme ou fica ali, e quem a vê, a ouve ou deu por falta dela decide se vai. Nulo = já não está só.</summary>
    internal static ActionType? Keep(WorldState world, TickContext ctx, Npc child, long now)
    {
        if (Of(world, child.Id) is not { } e) return null;
        if (ChildCare.RulesOf(world) is not { } rules || Safe(world, rules, child))
        {
            Close(world, e);
            return null;
        }
        world.StrandedBook();
        Note(world, ctx, e, child);
        if (e.Carried) LetGo(e); // quem a levava a largou (foi preso, morreu): espera outro
        else if (e.Seeker is { } id && (world.FindNpc(new NpcId(id)) is not { } seeker || !CanGo(world, rules, seeker, now, going: true) || now - e.SeekTick >= GiveUpHours)) LetGo(e);
        if (e.Seeker is null) Recruit(world, ctx, rules, e, child, now);
        return child.CurrentAction == ActionType.Sleep ? child.SleepAt(now) < 90 ? ActionType.Sleep : ActionType.Idle
            : 100 - child.SleepAt(now) > world.NeedsRules.MealTimeDeficit ? ActionType.Sleep : ActionType.Idle;
    }

    /// <summary>O registro de que ficou só, uma vez.</summary>
    private static void Note(WorldState world, TickContext ctx, StrandedChild e, Npc child)
    {
        if (e.Event is not null || e.Hosted) return;
        e.Event = ctx.LogEvent(WorldEventKind.ChildStranded, string.Create(CultureInfo.InvariantCulture,
            $"{child.Id.Value}|{e.Carrier}|{child.CurrentLocation.X}|{child.CurrentLocation.Y}"), Source, e.Cause);
        world.InventionTally.ChildrenStranded++;
    }

    /// <summary>De quanto em quanto tempo ela acorda para isto: no passo fino, a cada 5 min.</summary>
    internal static long StepMs(WorldState world) => world.FineTime ? WorldMillis.PerHour / 12 : WorldMillis.PerHour;

    /// <summary>Dos que a veem ou ouvem (o choro, se está acordada) e dos que sabem que ela ficou, vai o de mais vontade; quem não quer, não vai.</summary>
    private static void Recruit(WorldState world, TickContext ctx, SmallChildRules rules, StrandedChild e, Npc child, long now)
    {
        double range = (child.CurrentAction == ActionType.Sleep ? rules.SeenMeters : rules.CryHeardMeters) / WorldScale.CellMeters;
        Npc? best = null;
        CellCoord? stop = null;
        double most = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Id == child.Id || !CanGo(world, rules, npc, now, going: false)) continue;
            bool notices = Notices(world, npc, child.CurrentLocation, range, ctx.CurrentMs, out var passed, out double cells);
            if (!notices && !Knows(world, e, child, npc, now)) continue;
            double will = Will(world, rules, e, child, npc);
            if (will <= 0) continue;
            will *= notices ? 1 - cells / (2 * range + 1) : 0.5; // de quem quer, primeiro o mais perto
            if (will > most) (best, stop, most) = (npc, passed, will);
        }
        if (best is null) return;
        if (stop is { } cell) BehaviorDecisionSystem.StopOnTheWay(world, best, cell, now, ctx.CurrentMs);
        Send(world, e, best, now);
    }

    private static void Send(WorldState world, StrandedChild e, Npc npc, long now)
    {
        world.StrandedBook();
        (e.Seeker, e.SeekTick) = (npc.Id.Value, now);
        long at = world.FineTime ? world.CurrentDate.TotalMilliseconds + 1 : WorldMillis.FromHours(now + 1);
        if (npc.CurrentAction != ActionType.Travel && (world.PendingWakeMsOf(npc.Id.Value) is not { } pending || pending > at)) world.ReplaceNpcWakeAtMs(npc.Id.Value, at);
    }

    /// <summary>Está ao alcance, ou passou por perto na última hora de caminho (<paramref name="stop"/>: onde parou ao vê-la ou ouvi-la), ou passa na
    /// ida curta que acaba antes da próxima conferência.</summary>
    private static bool Notices(WorldState world, Npc npc, CellCoord place, double range, long nowMs, out CellCoord? stop, out double cells)
    {
        stop = null;
        cells = Cells(npc.CurrentLocation, place);
        if (npc.CurrentAction != ActionType.Travel || (npc.TravelLegTo ?? BehaviorDecisionSystem.TravelDestinationFor(world, npc, MarketIndex.BuildForTick(world))) is not { } to
            || to == npc.CurrentLocation) return cells <= range;
        var path = Objects.CarWalk.Round(world, TravelPose.PathOf(world, npc.TravelOrigin, to, TravelPose.HourlyLeg(npc))); // #1417: ninguém para em cima de um carro
        long step = StepMs(world), start = npc.ActionStartedAtMs, end = npc.TravelLegTo is null ? start + step : npc.TravelLegEndMs;
        cells = double.MaxValue;
        for (int i = 0; i < path.Count; i++)
        {
            double away = Cells(path[i], place);
            long at = path.Count < 2 ? start : start + (end - start) * i / (path.Count - 1);
            if (away > range || away >= cells || at < nowMs - step || (at > nowMs && end > nowMs + step)) continue;
            cells = away;
            stop = at <= nowMs ? path[i] : null;
        }
        return cells <= range;
    }

    private static double Cells(CellCoord a, CellCoord b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Sabe que ela ficou lá: quem se separou dela no caminho e o parente da casa. Este, se quem a levava morreu, quando a notícia lhe chega
    /// (#144); sem a regra da notícia, ou se quem a levava foi levado ou sumiu, só ao dar por falta deles, que não voltaram.</summary>
    private static bool Knows(WorldState world, StrandedChild e, Npc child, Npc npc, long now)
    {
        if (npc.Id.Value == e.Carrier) return true;
        if (npc.Household is null || npc.Household != child.Household) return false;
        var rules = world.NeedsRules.Psyche.GossipOrDefault;
        var carrier = world.FindNpc(new NpcId(e.Carrier));
        if (!rules.DeathNews || carrier is { IsAlive: true }) return now - e.SinceTick >= rules.SearchAfterHours;
        return RelationshipSystem.IsKin(npc, carrier) && world.DeathNews?.Of(e.Carrier)?.Waiting.Exists(w => w.Id == npc.Id.Value) != true;
    }

    /// <summary>#144: deram falta de quem não voltou e alguém da casa saiu a procurar: vai até o lugar, e a pequena que está lá também se acha.</summary>
    internal static void SearchFor(WorldState world, TickContext ctx, long missing, Npc seeker)
    {
        if (world.Stranded is not { } book || ChildCare.RulesOf(world) is not { } rules) return;
        foreach (var e in book.Children)
            if (e.Carrier == missing && e.Seeker is null && CanGo(world, rules, seeker, ctx.CurrentTick, going: false, asleep: true)) // saiu a procurar: não dorme
            {
                Send(world, e, seeker, ctx.CurrentTick);
                return;
            }
    }

    /// <summary>Quem pode ir: crescido o bastante para levá-la, dono do próprio corpo e do próprio tempo, com braços livres. Quem o jogador conduz só
    /// vai se ele for.</summary>
    private static bool CanGo(WorldState world, SmallChildRules rules, Npc npc, long now, bool going, bool asleep = false) =>
        npc.AgeYears(world.CurrentDate) >= rules.CarrierFromAgeYears && (going ? npc.IsAlive && !npc.IsAway && npc.DisappearedAtTick is null && !world.IsHeld(npc.Id)
                && !Health.SickBehavior.IsBedridden(world, npc.Id)
            : npc.CarriedBy is null && (npc.Arms?.Children.Count ?? 0) < rules.MaxPerCarrier && SoughtBy(world, npc.Id) is null
                && !HouseholdCare.IsDependent(world, npc.Id) && Cosmos.Landings.Free(world, npc, now, onTheWay: true, asleep));

    /// <summary>O choro que puxa, o laço (com ela, com os pais, com quem a levava) e a generosidade, contra a cautela, os nervos e o medo que a pessoa
    /// sente agora. Vai quem passa de zero; não há sorteio.</summary>
    private static double Will(WorldState world, SmallChildRules rules, StrandedChild e, Npc child, Npc npc)
    {
        var p = npc.Personality;
        double will = rules.CryPull + (p.Altruism + p.EmotionalStability - p.RiskAversion - 50) / 150.0 + Bond(world, e, child, npc);
        if (world.NeedsRules.Psyche.Enabled) will -= Cognition.PsycheMechanic.EmotionOf(world, npc, Emotion.Fear, world.CurrentDate.TotalHours);
        return will;
    }

    private static double Bond(WorldState world, StrandedChild e, Npc child, Npc npc)
    {
        if (npc.Household is not null && npc.Household == child.Household || RelationshipSystem.IsKin(npc, child)) return 1;
        double best = 0;
        void With(NpcId? id)
        {
            if (id is { } other && world.Relationships.TryGetValue(new RelationshipKey(npc.Id, other), out var tie)) best = Math.Max(best, tie.Affection / 100.0);
        }
        With(child.Id); With(child.MotherId); With(child.FatherId); With(new NpcId(e.Carrier));
        return best;
    }

    // ---- o achado e a volta ----

    /// <summary>Para onde esta pessoa vai por causa de uma pequena só: até ela, ou até a casa para onde a leva; nulo = nenhuma.</summary>
    internal static CellCoord? Heading(WorldState world, Npc npc)
    {
        if (SoughtBy(world, npc.Id) is not { } e) return null;
        if (!e.Carried) return world.FindNpc(new NpcId(e.Child)) is { IsAlive: true } child ? child.CurrentLocation : null;
        return e.House is { } house && world.CurrentDate.TotalHours >= e.NotBeforeTick ? world.FindHousehold(new HouseholdId(house))?.Location : null;
    }

    /// <summary>O alvo da ida, para a intenção que o cliente mostra: a pequena, ou a casa.</summary>
    internal static string? Target(WorldState world, Npc npc) => SoughtBy(world, npc.Id) is not { } e ? null
        : e.Carried ? string.Create(CultureInfo.InvariantCulture, $"household:{e.House}") : string.Create(CultureInfo.InvariantCulture, $"npc:{e.Child}");

    /// <summary>A cada chegada e a cada despertar de quem vai: está ao lado dela, pega-a; chegou à casa, entrega-a. Por quem o jogador conduz nada
    /// disso acontece sozinho: ele pega (<see cref="Within"/>) e entrega (<see cref="HandOverAt"/>) se quiser.</summary>
    internal static void Settle(WorldState world, TickContext ctx, Npc npc)
    {
        if (SoughtBy(world, npc.Id) is not { } e || world.FindNpc(new NpcId(e.Child)) is not { IsAlive: true } child) return;
        if (!e.Carried)
        {
            if (child.CurrentLocation == npc.CurrentLocation && npc.ControllerId is null) Take(world, ctx, e, npc);
        }
        else if (child.CarriedBy == npc.Id.Value && ctx.CurrentTick >= e.NotBeforeTick) Deliver(world, ctx, e, child, npc);
    }

    /// <summary>A que <paramref name="npc"/> tem nos braços e pode querer deixar aqui; nulo = nenhuma. É a casa para onde ela vai; enquanto ele não sabe
    /// qual é, qualquer casa alheia, com o motivo de não poder (<paramref name="why"/>): assim a oferta não conta de quem ela é.</summary>
    internal static StrandedChild? HandOverAt(WorldState world, Npc npc, out string? why)
    {
        why = null;
        if (SoughtBy(world, npc.Id) is not { Carried: true } e || world.FindNpc(new NpcId(e.Child)) is not { IsAlive: true } child || child.CarriedBy != npc.Id.Value) return null;
        long wait = e.NotBeforeTick - world.CurrentDate.TotalHours;
        if (wait <= 0) return HouseFor(world, e, child) is { } home && ChildCare.IsAt(world, npc, home) ? e : null;
        why = e.House is null ? "ninguém da cidade pode ficar com ela agora"
            : string.Create(CultureInfo.InvariantCulture, $"você ainda não sabe de quem ela é; perguntando por aí, descobre em {wait} h");
        foreach (var other in world.Households)
            if (!other.IsEmpty && other.Id != npc.Household && ChildCare.IsAt(world, npc, other)) return e;
        return null;
    }

    /// <summary>O jogador a entrega. Falso = não havia em casa quem a recebesse: ela segue nos braços.</summary>
    internal static bool GiveBack(WorldState world, TickContext ctx, StrandedChild e, Npc npc)
    {
        Deliver(world, ctx, e, world.FindNpc(new NpcId(e.Child))!, npc, ordered: true);
        return Of(world, new NpcId(e.Child)) is null;
    }

    /// <summary>A pequena só ao alcance da mão de <paramref name="npc"/>, se ele ainda pode levar alguém.</summary>
    internal static StrandedChild? Within(WorldState world, Npc npc, CellCoord at)
    {
        if (world.Stranded is not { } book || ChildCare.RulesOf(world) is not { } rules || npc.AgeYears(world.CurrentDate) < rules.CarrierFromAgeYears
            || (npc.Arms?.Children.Count ?? 0) >= rules.MaxPerCarrier || SoughtBy(world, npc.Id) is { Carried: true }) return null;
        long? inside = Players.PlayerGround.InsideBuilding(world, npc);
        foreach (var e in book.Children)
            if (!e.Carried && world.FindNpc(new NpcId(e.Child)) is { IsAlive: true, CurrentLocation: var cell } child && Math.Max(Math.Abs(cell.X - at.X), Math.Abs(cell.Y - at.Y)) <= 1
                && Players.PlayerGround.SameLevel(npc, child) && (inside is null || inside == Players.PlayerGround.InsideBuilding(world, child))) return e; // de dentro da oficina, a que está nela
        return null;
    }

    /// <summary>Toma-a nos braços e resolve para onde a leva.</summary>
    internal static void Take(WorldState world, TickContext ctx, StrandedChild e, Npc finder)
    {
        var child = world.FindNpc(new NpcId(e.Child))!;
        long now = ctx.CurrentTick;
        world.StrandedBook();
        Note(world, ctx, e, child);
        (e.Seeker, e.SeekTick, e.Carried) = (finder.Id.Value, now, true);
        ChildCare.Lift(world, finder, child, now);
        if (e.FoundEvent is null && !e.Hosted)
        {
            e.FoundEvent = ctx.LogEvent(WorldEventKind.ChildFound, string.Create(CultureInfo.InvariantCulture,
                $"{child.Id.Value}|{finder.Id.Value}|{child.CurrentLocation.X}|{child.CurrentLocation.Y}|{now - e.SinceTick}"), Source, e.Event);
            world.InventionTally.ChildrenFound++;
        }
        Destine(world, e, child, finder, now);
    }

    /// <summary>A família, se há quem a crie em casa: direto, se quem a achou sabe de quem ela é; senão pergunta antes (as horas da notícia, #144). Sem
    /// família: a casa de quem o jogador conduz, se foi ele; a que já acolheu os irmãos; quem a acolheria hoje; ou só o teto de quem a achou.</summary>
    private static void Destine(WorldState world, StrandedChild e, Npc child, Npc finder, long now)
    {
        (e.House, e.Caregiver, e.Bond, e.NobodyIn) = (null, null, null, false);
        if (FamilyOf(world, child) is { } family)
        {
            e.House = family.Id.Value;
            e.NotBeforeTick = now + (e.Hosted || KnowsFamily(world, e, child, finder) ? 0 : world.NeedsRules.Psyche.GossipOrDefault.StrangerHours);
            return;
        }
        var own = finder.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } roof ? roof : null;
        if ((finder.ControllerId is not null && own is not null ? (finder, "afeto") : WithSiblings(world, child) ?? OrphanCareSystem.CaregiverFor(world, child)) is var (caregiver, bond)
            && !world.IsTakenAway(caregiver.Id))
            (e.House, e.Caregiver, e.Bond) = (caregiver.Household!.Value.Value, caregiver.Id.Value, bond);
        else e.House = own?.Id.Value;
        e.NobodyIn = e.House is null;
        e.NotBeforeTick = now + (e.NobodyIn ? RetryHours : 0);
    }

    /// <summary>A casa dela, se há ali um adulto que a possa receber: quem está preso ou em cativeiro não está lá.</summary>
    private static Household? FamilyOf(WorldState world, Npc child)
    {
        if (child.Household is not { } h || world.FindHousehold(h) is not { } home) return null;
        foreach (var id in home.Members)
            if (id != child.Id && !world.IsTakenAway(id) && world.FindNpc(id) is { IsAlive: true } npc
                && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) is LifeStage.Adult or LifeStage.Elder) return home;
        return null;
    }

    /// <summary>A casa para onde ela vai, se ainda serve: a família, enquanto houver quem a receba lá; senão, a de quem a acolhe e pode ficar com ela.</summary>
    private static Household? HouseFor(WorldState world, StrandedChild e, Npc child)
    {
        if (e.House is not { } id || world.FindHousehold(new HouseholdId(id)) is not { IsEmpty: false } home) return null;
        if (FamilyOf(world, child) is { } family) return family.Id == home.Id ? home : null;
        if (e.Caregiver is not { } raises) return child.Household == home.Id ? null : home;
        return world.FindNpc(new NpcId(raises)) is { IsAlive: true } caregiver && caregiver.Household == home.Id && !world.IsTakenAway(caregiver.Id) ? home : null;
    }

    private static (Npc, string)? WithSiblings(WorldState world, Npc child)
    {
        if (child.MotherId is not { } mother) return null;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.IsAlive && npc.Id != child.Id && npc.MotherId == mother && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child
                && FamilyOf(world, npc) is { IsHomeless: false } home && world.FindNpc(home.Head) is { IsAlive: true, ControllerId: null } head && !world.IsTakenAway(head.Id)
                && world.LifeStageRules.LifeStageOf(head.AgeYears(world.CurrentDate)) != LifeStage.Child) return (head, "irmaos");
        return null;
    }

    private static bool KnowsFamily(WorldState world, StrandedChild e, Npc child, Npc finder)
    {
        if (Bond(world, e, child, finder) > 0) return true;
        foreach (var id in world.FindHousehold(child.Household!.Value)!.Members)
            if (world.Relationships.ContainsKey(new RelationshipKey(finder.Id, id))) return true;
        return false;
    }

    /// <summary>À porta: entrega a quem está em casa; sem ninguém, volta mais tarde com ela nos braços; se a casa já não serve, escolhe outra.</summary>
    private static void Deliver(WorldState world, TickContext ctx, StrandedChild e, Npc child, Npc finder, bool ordered = false)
    {
        if (HouseFor(world, e, child) is not { } home)
        {
            Destine(world, e, child, finder, ctx.CurrentTick);
            return;
        }
        if (finder.ControllerId is not null && !ordered || !ChildCare.IsAt(world, finder, home)) return;
        world.StrandedBook();
        if (e.Caregiver is { } raises)
        {
            var caregiver = world.FindNpc(new NpcId(raises))!;
            ChildCare.SetDown(world, finder, child);
            Close(world, e);
            OrphanCareSystem.Move(world, ctx, child, caregiver, e.Bond!, detach: true, cause: e.FoundEvent);
            return;
        }
        if (child.Household == home.Id && finder.Household != home.Id) // quem é da casa já está com ela em casa
        {
            if (ChildCare.MinderAt(world, home, child) is not { } family)
            {
                if (!ordered) (e.NobodyIn, e.NotBeforeTick) = (true, ctx.CurrentTick + RetryHours);
                return;
            }
            MutualAidSystem.Thank(world, ctx, family, finder);
        }
        ChildCare.SetDown(world, finder, child);
        Close(world, e);
    }
}
