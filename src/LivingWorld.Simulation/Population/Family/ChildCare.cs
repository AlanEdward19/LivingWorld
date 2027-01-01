using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Quem cuida da criança pequena (#201): ao sair de casa decide levá-la ou deixá-la, e a leva de verdade — o peso dela entra na carga
/// e no passo (<see cref="Mobility.LoadFactor"/>, <c>PersonalCarry.RoomOf</c>), ela anda com quem a leva e bebe e come do que ele tem à mão.
/// Tudo na saída, na chegada e no despertar dela: nenhuma varredura. Só no mundo em que a despensa fica em casa (a carga pessoal) e fora do
/// sandbox (o corpo com o catálogo de necessidades tem os cuidados dele): lá nada desta regra vale, nem o leite com hora marcada.
/// Quem age sob ordem (de um jogador ou da posse) não pega, não busca nem é levado por esta regra; o personagem cujo jogador devolve a escolha
/// do dia ao motor vive como os outros, e isto é o dia (#923 guarda as decisões de vida).</summary>
public static class ChildCare
{
    public static SmallChildRules? RulesOf(WorldState world) =>
        world.InventionOn && world.InventionRules!.PantryNeedsPresence && world.EconomyRules.Enabled && world.ObjectCatalog?.Needs is null ? world.FamilyRules.SmallChild : null;

    private static bool IsSmall(WorldState world, SmallChildRules rules, Npc npc) => npc.AgeYears(world.CurrentDate) < rules.UntilAgeYears;

    private static Household? HomeOf(WorldState world, Npc npc) => npc.Household is { } h ? world.FindHousehold(h) : null;

    /// <summary>Está em casa: na célula da família ou noutra da planta (o corpo do jogador anda pelos cômodos).</summary>
    private static bool AtHome(WorldState world, Npc npc, Household home) =>
        npc.CurrentLocation == home.Location || (npc.Household == home.Id && LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.AtHomeIndoors(world, npc));

    /// <summary>Um ao alcance do outro: na mesma célula ou os dois dentro da mesma casa.</summary>
    internal static bool Together(WorldState world, Npc a, Npc b) =>
        a.CurrentLocation == b.CurrentLocation || (a.Household == b.Household && HomeOf(world, a) is { } home && AtHome(world, a, home) && AtHome(world, b, home));

    /// <summary>Alguém da casa que fica: com idade, de pé, em casa e sem estar de saída.</summary>
    private static bool MinderStays(WorldState world, SmallChildRules rules, Household home, Npc leaving)
    {
        for (int i = 0; i < home.Members.Count; i++)
            if (home.Members[i] is var id && id != leaving.Id && !world.IsTakenAway(id) && world.FindNpc(id) is { IsAlive: true } m && AtHome(world, m, home) && m.CurrentAction != ActionType.Travel
                && Minds(world, rules, m) && !SickBehavior.IsBedridden(world, m.Id)) return true;
        return false;
    }

    /// <summary>Tem idade para olhar uma pequena e não depende, ele mesmo, de quem o cuide (#151).</summary>
    private static bool Minds(WorldState world, SmallChildRules rules, Npc npc) =>
        npc.AgeYears(world.CurrentDate) >= rules.MinderFromAgeYears && !HouseholdCare.IsDependent(world, npc.Id);

    /// <summary>O lactente que está na cela com a mãe (#1258): é ela quem cuida dele, e ninguém o leva nem o espera em casa.</summary>
    internal static bool InCell(WorldState world, Npc child) =>
        LivingWorld.Simulation.Crime.CellNursling.CellOf(world, child, world.CurrentDate.TotalHours) is not null;

    private static bool StaysBehind(WorldState world, SmallChildRules rules, Household home, Npc leaving, NpcId id, out Npc child)
    {
        child = null!;
        if (id == leaving.Id || world.FindNpc(id) is not { IsAlive: true, CarriedBy: null, ControlledAction: null } found || !IsSmall(world, rules, found)
            || !AtHome(world, found, home) || found.CurrentAction == ActionType.Travel || InCell(world, found)) return false;
        child = found;
        return true;
    }

    /// <summary>Há pequena em casa que ficaria sem ninguém se <paramref name="npc"/> saísse agora? Sem alocar: é a pergunta de toda saída.</summary>
    internal static bool WouldBeAlone(WorldState world, Npc npc)
    {
        if (RulesOf(world) is not { } rules || npc.ControlledAction is not null || npc.ExtraNeeds is not null || npc.CarriedBy is not null
            || HomeOf(world, npc) is not { IsHomeless: false } home || !AtHome(world, npc, home)
            || home.Members.Count < 2 || npc.AgeYears(world.CurrentDate) < rules.MinderFromAgeYears) return false;
        for (int i = 0; i < home.Members.Count; i++)
            if (StaysBehind(world, rules, home, npc, home.Members[i], out _)) return !MinderStays(world, rules, home, npc);
        return false;
    }

    /// <summary>A saída de casa para <paramref name="destination"/>: cada pequena que ficaria sem ninguém é levada ou deixada.
    /// <paramref name="stayHours"/> é o que se vai fazer lá. <paramref name="byChoice"/>: a folga, a festa e a visita não pesam risco: quem pode levar leva
    /// (e quem não pode não sai, <see cref="KeepsHome"/>).</summary>
    internal static void OnDeparture(WorldState world, TickContext ctx, Npc npc, CellCoord destination, long stayHours, long now, bool byChoice = false)
    {
        if (!WouldBeAlone(world, npc) || RulesOf(world) is not { } rules || HomeOf(world, npc) is not { } home) return;
        var small = new List<Npc>(home.Members.Count);
        for (int i = 0; i < home.Members.Count; i++)
            if (StaysBehind(world, rules, home, npc, home.Members[i], out var child)) small.Add(child);

        double walk = Mobility.TravelMs(world, npc, home.Location, destination, BodyMechanic.MovementCostMultiplier(world, npc)) / (double)WorldMillis.PerHour;
        double away = 2 * walk + stayHours;
        bool canCarry = npc.AgeYears(world.CurrentDate) >= rules.CarrierFromAgeYears && !HouseholdCare.IsDependent(world, npc.Id);
        double care = 0.5 + (npc.Personality.Conscientiousness + npc.Personality.RiskAversion) / 200.0;
        int body = world.InventionRules!.FootCarryKg * 1000;
        var taken = Rescued(world, npc, out int grams); // a que ele achou na rua continua nos braços
        // a mais nova primeiro: é a que corre mais risco só
        if (small.Count > 1) small.Sort(static (a, b) => b.BirthDate.TotalHours != a.BirthDate.TotalHours ? b.BirthDate.TotalHours.CompareTo(a.BirthDate.TotalHours) : a.Id.Value.CompareTo(b.Id.Value));
        foreach (var child in small)
        {
            double risk = RiskAlone(world, rules, npc, child, away, now);
            int weight = GramsOf(world, rules, child);
            bool takes = canCarry && (taken?.Count ?? 0) < rules.MaxPerCarrier && grams + weight <= body && !SickBehavior.IsBedridden(world, child.Id)
                && (byChoice || risk * care > rules.BurdenWeight * weight / body);
            if (!takes) { LeftAlone(world, ctx, rules, child, away, now); continue; }
            (taken ??= []).Add(child.Id.Value);
            grams += weight;
        }
        if (taken is not null) PickUp(world, npc, taken, grams, now);
    }

    /// <summary>#149: sair por gosto (o largo, a festa, a visita, o costume) deixaria sozinha uma pequena que <paramref name="npc"/> não tem como levar: fica. O trabalho, a água
    /// e a comida não perguntam isto: ali quem sai pesa o risco (<see cref="OnDeparture"/>).</summary>
    internal static bool KeepsHome(WorldState world, Npc npc)
    {
        if (!WouldBeAlone(world, npc) || RulesOf(world) is not { } rules || HomeOf(world, npc) is not { } home) return false;
        if (npc.AgeYears(world.CurrentDate) < rules.CarrierFromAgeYears || HouseholdCare.IsDependent(world, npc.Id)) return true;
        int grams = npc.Arms?.Grams ?? 0, held = npc.Arms?.Children.Count ?? 0;
        for (int i = 0; i < home.Members.Count; i++)
        {
            if (!StaysBehind(world, rules, home, npc, home.Members[i], out var child)) continue;
            grams += GramsOf(world, rules, child);
            if (++held > rules.MaxPerCarrier || grams > world.InventionRules!.FootCarryKg * 1000 || SickBehavior.IsBedridden(world, child.Id)) return true;
        }
        return false;
    }

    /// <summary>#149: longe de casa, com uma pequena sozinha lá: o tempo livre dele começa por voltar para ela. Nulo: ninguém o espera.</summary>
    internal static CellCoord? CallsBack(WorldState world, Npc npc)
    {
        if (RulesOf(world) is not { } rules || npc.ControlledAction is not null || npc.ExtraNeeds is not null || npc.CarriedBy is not null
            || HomeOf(world, npc) is not { IsHomeless: false } home || home.Members.Count < 2 || AtHome(world, npc, home) || npc.AgeYears(world.CurrentDate) < rules.MinderFromAgeYears) return null;
        for (int i = 0; i < home.Members.Count; i++)
            if (StaysBehind(world, rules, home, npc, home.Members[i], out _)) return MinderStays(world, rules, home, npc) ? null : home.Location;
        return null;
    }

    /// <summary>As que <paramref name="npc"/> achou sós e ainda leva (<see cref="StrandedChildren"/>), e quanto pesam; nulo = nenhuma.</summary>
    private static List<long>? Rescued(WorldState world, Npc npc, out int grams)
    {
        grams = 0;
        if (world.Stranded is null || npc.Arms is not { } arms || world.FamilyRules.SmallChild is not { } rules) return null;
        List<long>? kept = null;
        foreach (long id in arms.Children)
            if (world.FindNpc(new NpcId(id)) is { IsAlive: true } child && StrandedChildren.RescuedBy(world, npc, child))
            {
                (kept ??= []).Add(id);
                grams += GramsOf(world, rules, child);
            }
        return kept;
    }

    /// <summary>Quem a achou só a toma nos braços, junto das que já leva.</summary>
    internal static void Lift(WorldState world, Npc finder, Npc child, long now)
    {
        if (RulesOf(world) is { } rules)
            PickUp(world, finder, [.. finder.Arms?.Children ?? [], child.Id.Value], (finder.Arms?.Grams ?? 0) + GramsOf(world, rules, child), now);
    }

    /// <summary>Uma família chega junta a um lugar que não é a casa dela (outro universo, #691): a que ainda não anda vai nos braços de quem pode levá-la. Sem
    /// ninguém que possa, fica só ali, até alguém achar.</summary>
    internal static void Regroup(WorldState world, IReadOnlyList<Npc> family, long now)
    {
        if (RulesOf(world) is not { } rules) return;
        foreach (var child in family)
        {
            if (!child.IsAlive || child.CarriedBy is not null || child.AgeYears(world.CurrentDate) >= rules.WalksFromAgeYears || HomeOf(world, child) is not { IsHomeless: false } || IsHome(world, child)) continue;
            Npc? best = null;
            foreach (var npc in family)
                if (npc.Id != child.Id && npc.IsAlive && npc.Household == child.Household && npc.AgeYears(world.CurrentDate) >= rules.CarrierFromAgeYears && npc.ControlledAction is null
                    && (npc.Arms?.Children.Count ?? 0) < rules.MaxPerCarrier && !HouseholdCare.IsDependent(world, npc.Id) && !SickBehavior.IsBedridden(world, npc.Id)
                    && (best is null || (npc.Arms?.Grams ?? 0) < (best.Arms?.Grams ?? 0))) best = npc;
            if (best is not null) Lift(world, best, child, now);
            else StrandedChildren.Open(world, child, (family.FirstOrDefault(n => n.Id != child.Id) ?? child).Id.Value, now);
        }
    }

    /// <summary>Põe no chão só esta: o peso dela sai dos braços.</summary>
    internal static void SetDown(WorldState world, Npc carrier, Npc child)
    {
        child.SetCarriedBy(null);
        Settle(world, carrier);
    }

    /// <summary>Está em casa.</summary>
    internal static bool IsHome(WorldState world, Npc npc) => HomeOf(world, npc) is { IsHomeless: false } home && AtHome(world, npc, home);

    /// <summary><paramref name="npc"/> está nessa casa: na célula dela ou noutra da planta.</summary>
    internal static bool IsAt(WorldState world, Npc npc, Household home) => AtHome(world, npc, home)
        || home.Dwelling is { } dwelling && LivingWorld.Simulation.Players.PlayerGround.BuildingIdAt(world, npc.CurrentLocation) == dwelling.Value;

    /// <summary>Quem da casa está ali e pode ficar com ela; nulo = ninguém.</summary>
    internal static Npc? MinderAt(WorldState world, Household home, Npc child)
    {
        if (RulesOf(world) is not { } rules) return null;
        foreach (var id in home.Members)
            if (id != child.Id && !world.IsTakenAway(id) && world.FindNpc(id) is { IsAlive: true } m && AtHome(world, m, home) && m.CurrentAction != ActionType.Travel && Minds(world, rules, m)) return m;
        return null;
    }

    private static void PickUp(WorldState world, Npc npc, List<long> taken, int grams, long now)
    {
        taken.Sort();
        foreach (long id in taken)
        {
            if (world.FindNpc(new NpcId(id)) is not { } child) continue;
            if (child.CurrentLocation != npc.CurrentLocation) child.MoveTo(npc.CurrentLocation, now); // do quarto para a porta
            if (child.CarriedBy != npc.Id.Value) world.InventionTally.ChildrenTaken++;
            child.SetCarriedBy(npc.Id.Value);
        }
        npc.SetArms(new ArmsLoad(taken, grams));
    }

    // ---------------------------------------------------------------- mudança de cidade

    /// <summary>Quem busca as pequenas para a mudança: com idade, de pé e dono de si; quem já está em casa antes, depois o de menor id.</summary>
    private static Npc? MoverOf(WorldState world, SmallChildRules rules, Household home)
    {
        Npc? best = null;
        bool bestHome = false;
        foreach (var id in home.Members)
        {
            if (world.FindNpc(id) is not { IsAlive: true, IsAway: false, ControlledAction: null, CarriedBy: null } m || m.AgeYears(world.CurrentDate) < rules.CarrierFromAgeYears
                || SickBehavior.IsBedridden(world, id) || world.IsHeld(id) || HouseholdCare.IsDependent(world, id)) continue; // #165: quem está preso não busca ninguém; #151: nem o velho que depende
            bool here = AtHome(world, m, home);
            if (best is null || (here && !bestHome) || (here == bestHome && m.Id.Value < best.Id.Value)) (best, bestHome) = (m, here);
        }
        return best;
    }

    private static bool Waits(WorldState world, SmallChildRules rules, Npc? child) =>
        child is { IsAlive: true, CarriedBy: null, ControlledAction: null } && IsSmall(world, rules, child) && !world.IsHeld(child.Id) && !InCell(world, child);

    /// <summary>Para onde <paramref name="npc"/> vai na mudança da casa para <paramref name="city"/>: a pequena espera que a busquem (nulo), quem a
    /// busca passa antes em casa, mesmo que já tenha chegado lá sem ela, e os outros seguem; quem já chegou vive ali o dia dele (nulo: come, bebe
    /// e dorme) até a pequena vir. Sem ninguém que a leve, ela vai como der.</summary>
    internal static CellCoord? MovingTo(WorldState world, Npc npc, Household home, CellCoord city)
    {
        if (RulesOf(world) is not { } rules || home.IsHomeless || npc.CarriedBy is not null) return city;
        if (IsSmall(world, rules, npc)) return npc.CurrentLocation == city || MoverOf(world, rules, home) is null ? city : null;
        if (AtHome(world, npc, home)) return city;
        bool waiting = false;
        foreach (var id in home.Members)
            if (id != npc.Id && world.FindNpc(id) is { } child && Waits(world, rules, child) && child.CurrentLocation != city)
            {
                waiting = true;
                if (AtHome(world, child, home) && MoverOf(world, rules, home)?.Id == npc.Id) return home.Location;
            }
        return waiting && npc.CurrentLocation == city && MoverOf(world, rules, home) is not null ? null : city;
    }

    /// <summary>A casa ainda tem pequena para trás e quem a busque? Então a mudança não se completa.</summary>
    internal static bool LeavesSmallBehind(WorldState world, Household home, CellCoord city)
    {
        if (RulesOf(world) is not { } rules || home.IsHomeless) return false;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { } child && Waits(world, rules, child) && child.CurrentLocation != city) return MoverOf(world, rules, home) is not null;
        return false;
    }

    /// <summary>A casa inteira parte por ordem de um sistema (a migração, a vaga em outra cidade #172): esta partida não passa pela decisão de
    /// sair, que é quem pega as pequenas, então quem está em casa já sai com elas.</summary>
    internal static void HouseLeaves(WorldState world, Household home, long now)
    {
        if (RulesOf(world) is null) return;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } mover) TakeAllOnMove(world, mover, now);
    }

    /// <summary>Saiu de casa para a cidade nova: leva todas as pequenas que ainda estão nela. Ninguém fica, então não há risco a pesar, e o peso
    /// de todas alonga o passo.</summary>
    internal static void TakeAllOnMove(WorldState world, Npc npc, long now)
    {
        if (RulesOf(world) is not { } rules || HomeOf(world, npc) is not { IsHomeless: false } home || !AtHome(world, npc, home) || npc.ControlledAction is not null
            || npc.CarriedBy is not null || SickBehavior.IsBedridden(world, npc.Id) || npc.AgeYears(world.CurrentDate) < rules.CarrierFromAgeYears
            || HouseholdCare.IsDependent(world, npc.Id)) return;
        var taken = Rescued(world, npc, out int grams);
        foreach (var id in home.Members)
            if (id != npc.Id && world.FindNpc(id) is { } child && Waits(world, rules, child) && AtHome(world, child, home))
            {
                (taken ??= []).Add(id.Value);
                grams += GramsOf(world, rules, child);
            }
        if (taken is not null) PickUp(world, npc, taken, grams, now);
    }

    /// <summary>O que pesa em deixá-la: as horas só pela idade, a sede e a fome que apertam antes da volta e o leite que sai junto.</summary>
    internal static double RiskAlone(WorldState world, SmallChildRules rules, Npc leaving, Npc child, double hoursAway, long now)
    {
        double age = Math.Max(0, now - child.BirthDate.TotalHours) / (double)world.Calendar.HoursPerYear;
        double risk = rules.RiskPerHourAlone * hoursAway * Math.Clamp(1 - age / rules.UntilAgeYears, 0, 1);
        int line = 100 - world.NeedsRules.UrgencyThreshold;
        if (child.ThirstAt(now) - world.NeedsRules.ThirstDecayPerHour * hoursAway < line) risk += rules.UnmetNeedRisk;
        if (child.HungerAt(now) - world.NeedsRules.HungerDecayPerHour * hoursAway < line) risk += rules.UnmetNeedRisk;
        if (Lactation.IsNursling(world, child, now) && Lactation.FindCaregiver(world, child, now)?.Id == leaving.Id && hoursAway >= 2) risk += rules.UnmetNeedRisk;
        return risk;
    }

    /// <summary>Quanto ela pesa para quem a leva: inteira no colo, em parte se já anda.</summary>
    internal static int GramsOf(WorldState world, SmallChildRules rules, Npc child) =>
        (int)Math.Round(child.Weight * 1000 * (child.AgeYears(world.CurrentDate) < rules.WalksFromAgeYears ? 1 : rules.WalkerLoadShare));

    /// <summary>Ficou só: o acidente que alguém por perto evitaria (a taxa da idade vezes o fator, nas horas sem ninguém).</summary>
    private static void LeftAlone(WorldState world, TickContext ctx, SmallChildRules rules, Npc child, double hours, long now)
    {
        world.InventionTally.ChildrenLeftAlone++;
        var causes = world.NeedsRules.Physiology.DeathCauses;
        double age = child.AgeYears(world.CurrentDate);
        double yearly = causes.AccidentAnnualRateByAge.At(age) * (child.Sex == Sex.Male ? causes.MaleAccidentFactor : causes.FemaleAccidentFactor);
        double risk = yearly * (rules.AloneAccidentFactor - 1) * hours / world.Calendar.HoursPerYear;
        if (risk <= 0 || ctx.DrawFor("child-alone", unchecked(child.Id.Value * 1_000_003L + now)) >= risk) return;
        NpcDeath.Apply(world, ctx, child, WorldEventKind.Accident);
    }

    /// <summary>Quem a leva, ou nulo se já não a leva (morreu, mudou de casa, separaram-se no caminho): aí o vínculo se desfaz.</summary>
    internal static Npc? CarrierOf(WorldState world, Npc child)
    {
        if (child.CarriedBy is not { } id) return null;
        if (world.FindNpc(new NpcId(id)) is { IsAlive: true, Arms: { } arms } carrier && arms.Children.Contains(child.Id.Value)
            && carrier.CurrentLocation == child.CurrentLocation && (arms.Lifted || StrandedChildren.RescuedBy(world, carrier, child) || carrier.Household == child.Household
            && !(HomeOf(world, child) is { IsHomeless: false } home && AtHome(world, child, home) && carrier.CurrentAction != ActionType.Travel))) return carrier;
        bool grown = world.FindNpc(new NpcId(id))?.Arms is { Lifted: true } last && last.Children.Contains(child.Id.Value);
        Release(world, child);
        if (grown) return null; // #1361
        StrandedChildren.Open(world, child, id, world.CurrentDate.TotalHours); // fora de casa e sem andar, fica onde está
        return null;
    }

    /// <summary>Quem está a caminho com ela no colo agora, ou nulo. Só lê: quem desfaz o vínculo é <see cref="CarrierOf"/>. O lugar guardado dela é o da
    /// saída até quem a leva chegar, como o dele; o corpo está com ele, no caminho.</summary>
    public static Npc? OnTheWayWith(WorldState world, Npc child) =>
        child.CarriedBy is { } id && world.FindNpc(new NpcId(id)) is { IsAlive: true, CurrentAction: ActionType.Travel, Arms: { } arms } carrier
            && arms.Children.Contains(child.Id.Value) && carrier.CurrentLocation == child.CurrentLocation ? carrier : null;

    /// <summary>Quem a tem consigo fora de casa, a caminho ou já lá, ou nulo. Só lê (#1191: o que o derruba leva os dois).</summary>
    public static Npc? BearerOf(WorldState world, Npc child) =>
        child.CarriedBy is { } id && world.FindNpc(new NpcId(id)) is { IsAlive: true, Arms: { } arms } carrier
            && arms.Children.Contains(child.Id.Value) && carrier.CurrentLocation == child.CurrentLocation ? carrier : null;

    /// <summary>#869: para o cliente, a caminho: quem leva a pequena nos braços e a pequena no colo (a segunda vai às costas). Nulo para os outros, e para a pessoa crescida (#1361: <see cref="LivingWorld.Simulation.Players.LiftedPeople.BearerOf"/>).</summary>
    public static BodyView? ViewOf(WorldState world, Npc npc)
    {
        if (npc.CarriedBy is null)
            return npc is { Arms: { Lifted: false, Children: [var first, ..] }, CurrentAction: ActionType.Travel } ? new BodyView("carrying", "Com criança no colo", "carry", first) : null;
        return OnTheWayWith(world, npc) is not { Arms.Lifted: false } carrier ? null
            : carrier.Arms!.Children[0] == npc.Id.Value ? new BodyView("carried", "No colo", "carried", carrier.Id.Value) : new BodyView("carried", "Às costas", "riding", carrier.Id.Value);
    }

    /// <summary>Desfaz o vínculo dos dois lados: quem a levava deixa de carregar o peso dela, e as que <paramref name="npc"/> levava ficam onde estão.</summary>
    internal static void Release(WorldState world, Npc npc)
    {
        if (npc.CarriedBy is { } id)
        {
            npc.SetCarriedBy(null);
            if (world.FindNpc(new NpcId(id)) is { Arms: not null } carrier) Settle(world, carrier);
        }
        if (npc.Arms is not { } arms) return;
        foreach (long child in arms.Children)
            if (world.FindNpc(new NpcId(child)) is { } held && held.CarriedBy == npc.Id.Value) held.SetCarriedBy(null);
        npc.SetArms(null);
    }

    /// <summary>Confere os braços contra quem está mesmo neles (morte, sequestro, separação): o peso é só o das que ficaram.</summary>
    private static void Settle(WorldState world, Npc carrier)
    {
        if (carrier.Arms is not { } arms) return;
        if (arms.Lifted)
        {
            if (LivingWorld.Simulation.Players.LiftedPeople.Held(world, carrier) is null) carrier.SetArms(null); // #1361
            return;
        }
        List<long>? kept = null;
        int grams = 0;
        foreach (long id in arms.Children)
            if (world.FindNpc(new NpcId(id)) is { IsAlive: true } child && child.CarriedBy == carrier.Id.Value)
            {
                (kept ??= []).Add(id);
                grams += world.FamilyRules.SmallChild is { } rules ? GramsOf(world, rules, child) : 0;
            }
        if (kept?.Count != arms.Children.Count) carrier.SetArms(kept is null ? null : new ArmsLoad(kept, grams));
    }

    /// <summary>Quem decidiu outra coisa com pequenas nos braços: em casa (a saída que não aconteceu, ou outra que começa) elas descem; fora, o
    /// peso é o das que ainda estão com ele.</summary>
    internal static void OnDecided(WorldState world, TickContext ctx, Npc carrier)
    {
        if (carrier.Arms is { Lifted: true })
        {
            if (carrier.CurrentAction is not (null or ActionType.Idle or ActionType.Travel or ActionType.Socialize)) LivingWorld.Simulation.Players.LiftedPeople.PutDown(world, carrier, ctx); // #1361
            return;
        }
        if (carrier.Arms is { } arms && HomeOf(world, carrier) is { IsHomeless: false } home && AtHome(world, carrier, home))
            foreach (long id in arms.Children)
                if (world.FindNpc(new NpcId(id)) is { } child && child.CarriedBy == carrier.Id.Value && !StrandedChildren.RescuedBy(world, carrier, child)) child.SetCarriedBy(null);
        Settle(world, carrier);
    }

    /// <summary><paramref name="npc"/> saiu de <paramref name="from"/> fora da viagem do motor (agarrado ou assustado no caminho, conduzido por
    /// jogador): a do colo está onde ele está.</summary>
    public static void Follow(WorldState world, Npc npc, CellCoord from, long tick)
    {
        if (npc.Arms is not null && npc.CurrentLocation != from) OnMoved(world, npc, from, npc.CurrentLocation, tick, null);
    }

    /// <summary>A mãe sai da cadeia e leva nos braços o filho que estava com ela lá dentro. Falso = não o leva (sem a regra, em casa, de cama ou
    /// sob ordem): quem chama o põe em casa.</summary>
    internal static bool CarriesOut(WorldState world, Npc mother, Npc child, long now)
    {
        if (RulesOf(world) is not { } rules || !mother.IsAlive || mother.ControlledAction is not null || mother.CurrentLocation != child.CurrentLocation
            || HomeOf(world, mother) is not { IsHomeless: false } home || AtHome(world, mother, home) || SickBehavior.IsBedridden(world, mother.Id)
            || (mother.Arms?.Children.Count ?? 0) >= rules.MaxPerCarrier) return false;
        PickUp(world, mother, [.. mother.Arms?.Children ?? [], child.Id.Value], (mother.Arms?.Grams ?? 0) + GramsOf(world, rules, child), now);
        return true;
    }

    /// <summary><paramref name="npc"/> vai para onde a pequena não vai (preso, sequestrado, banido, noutro mundo): ela fica com alguém da casa
    /// — em casa, se há quem a olhe ali; senão nos braços de quem é da casa e está fora — ou, sem ninguém, ela e os irmãos vão para quem os
    /// acolhe. Nunca só no lugar de onde ele saiu.</summary>
    internal static void HandOver(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.Arms is not { } arms) return;
        if (arms.Lifted)
        {
            LivingWorld.Simulation.Players.LiftedPeople.PutDown(world, npc, ctx); // #1361
            return;
        }
        var small = new List<Npc>(arms.Children.Count);
        foreach (long id in arms.Children)
            if (world.FindNpc(new NpcId(id)) is { IsAlive: true } child && child.CarriedBy == npc.Id.Value && child.Household == npc.Household) small.Add(child);
        Release(world, npc);
        if (small.Count == 0 || RulesOf(world) is not { } rules || HomeOf(world, npc) is not { } home) return;
        var keeper = KeeperOf(world, rules, home, npc);
        if (keeper is null) OrphanCareSystem.TakeInTogether(world, ctx, home, npc);
        else if (!AtHome(world, keeper, home))
        {
            foreach (var child in small) LivingWorld.Simulation.Crime.Kidnapping.Put(child, keeper.CurrentLocation, ctx.CurrentTick);
            var all = keeper.Arms is { } had ? had.Children.Concat(small.Select(c => c.Id.Value)).ToList() : small.Select(c => c.Id.Value).ToList();
            PickUp(world, keeper, all, (keeper.Arms?.Grams ?? 0) + small.Sum(c => GramsOf(world, rules, c)), ctx.CurrentTick);
            return;
        }
        foreach (var child in small)
            if (HomeOf(world, child) is { } to) LivingWorld.Simulation.Crime.Kidnapping.Put(child, to.Location, ctx.CurrentTick);
    }

    /// <summary>Quem da casa fica com as pequenas no lugar de <paramref name="gone"/>: quem já está em casa, depois o de menor id.</summary>
    private static Npc? KeeperOf(WorldState world, SmallChildRules rules, Household home, Npc gone)
    {
        Npc? best = null;
        bool bestHome = false;
        foreach (var id in home.Members)
        {
            if (id == gone.Id || world.FindNpc(id) is not { IsAlive: true, IsAway: false, CarriedBy: null } m || !Minds(world, rules, m)
                || SickBehavior.IsBedridden(world, id) || world.IsHeld(id)) continue;
            bool here = AtHome(world, m, home);
            if (!here && (m.ControlledAction is not null || m.AgeYears(world.CurrentDate) < rules.CarrierFromAgeYears)) continue; // quem age sob ordem não a recebe na rua
            if (best is null || (here && !bestHome) || (here == bestHome && m.Id.Value < best.Id.Value)) (best, bestHome) = (m, here);
        }
        return best;
    }

    /// <summary>Quem leva andou de <paramref name="from"/> até <paramref name="cell"/>: as pequenas que estavam com ele foram junto; em casa, descem
    /// do colo. A que já não estava ali (sequestrada, separada) fica onde está.</summary>
    internal static void OnMoved(WorldState world, Npc npc, CellCoord from, CellCoord cell, long tick, LivingWorld.Simulation.Core.GroundOccupancy? occupancy)
    {
        if (npc.Arms is not { } arms) return;
        if (arms.Lifted)
        {
            LivingWorld.Simulation.Players.LiftedPeople.Moved(world, npc, from, tick); // #1361
            return;
        }
        bool home = HomeOf(world, npc) is { } h && AtHome(world, npc, h), parted = false;
        foreach (long id in arms.Children)
        {
            if (world.FindNpc(new NpcId(id)) is not { IsAlive: true } child || child.CarriedBy != npc.Id.Value) continue;
            if (child.CurrentLocation != from)
            {
                child.SetCarriedBy(null);
                parted = true;
                StrandedChildren.Open(world, child, npc.Id.Value, tick);
                continue;
            }
            bool rescued = StrandedChildren.RescuedBy(world, npc, child); // a que ele achou só: a entrega é na casa para onde a leva
            if (rescued || child.Household == npc.Household)
            {
                LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.StepOutFor(world, child, cell);
                child.MoveTo(cell, tick);
                occupancy?.Add(cell);
            }
            if (rescued || (!home && child.Household == npc.Household)) continue;
            child.SetCarriedBy(null);
            parted = true; // já é de outra casa: o peso sai dos braços na hora
            StrandedChildren.Open(world, child, npc.Id.Value, tick);
            if (home && child.CurrentAction == ActionType.Sleep) PutToBed(world, child, npc, tick);
        }
        if (home || parted) Settle(world, npc);
    }

    /// <summary>Chegou dormindo: come e bebe antes da cama se o sono passaria da hora, e o sono do colo conta. Se já passou do que a cama de
    /// casa pede, acaba aqui; senão segue nela até lá.</summary>
    private static void PutToBed(WorldState world, Npc child, Npc carrier, long tick)
    {
        long rested = child.ActionStartedAtTick + ObjectUse.DurationHours(world, child, ActionType.Sleep, world.ActionCatalog);
        Feed(world, child, carrier, tick, Math.Max(0, rested - tick));
        if (tick < rested)
        {
            world.ReplaceNpcWake(child.Id.Value, rested); // o despertar marcado no caminho era o do sono fora da cama
            return;
        }
        LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.ApplySleep(world, child, tick);
        child.SetCurrentAction(ActionType.Idle, tick);
        world.ReplaceNpcWake(child.Id.Value, tick + 1);
    }

    /// <summary>O que as pequenas levadas vão beber e comer até a volta, para quem arruma a carga.</summary>
    internal static (int Water, int Food) UnitsForArms(WorldState world, Npc carrier, long waterHours, long foodHours, int line, int waterLevel, int foodLevel, long now)
    {
        int water = 0, food = 0;
        if (carrier.Arms is not { } arms) return (0, 0);
        foreach (long id in arms.Children)
        {
            if (world.FindNpc(new NpcId(id)) is not { IsAlive: true } child || (Lactation.IsNursling(world, child, now) && Lactation.CanNurse(world, carrier, now))) continue;
            water += LivingWorld.Simulation.Invention.PersonalCarry.UnitsFor(child.ThirstAt(now), world.NeedsRules.ThirstDecayPerHour, waterHours, line, waterLevel);
            food += LivingWorld.Simulation.Invention.PersonalCarry.UnitsFor(child.HungerAt(now), world.NeedsRules.HungerDecayPerHour, foodHours, line, foodLevel);
        }
        return (water, food);
    }

    /// <summary>O despertar da pequena no colo: bebe e come com quem a leva e volta a dormir ou fica quieta. Devolve a ação.</summary>
    internal static ActionType Held(WorldState world, Npc child, Npc carrier, long now)
    {
        if (carrier.Arms is { Lifted: true } && world.Invention is not null && !LivingWorld.Simulation.Players.LiftedPeople.Unconscious(world, child)) Feed(world, child, carrier, now, 0); // #1361: come e bebe do que ele tiver
        if (carrier.Arms is { Lifted: true }) return child.CurrentAction == ActionType.Sleep && child.SleepAt(now) < 90 ? ActionType.Sleep : ActionType.Idle; // #1361
        bool tired = 100 - child.SleepAt(now) > world.NeedsRules.MealTimeDeficit;
        var next = tired || (child.CurrentAction == ActionType.Sleep && child.SleepAt(now) < 90) ? ActionType.Sleep : ActionType.Idle;
        Feed(world, child, carrier, now, next == ActionType.Sleep ? ObjectUse.DurationHours(world, child, ActionType.Sleep, world.ActionCatalog) : 0);
        return next;
    }

    /// <summary>Na hora da refeição e do copo, ou antes de um sono de <paramref name="asleepHours"/> que passaria dela (com apetite): o peito,
    /// a água da célula, a carga de quem leva, a despensa ao alcance, a ração do trabalho dele.</summary>
    private static void Feed(WorldState world, Npc child, Npc carrier, long now, long asleepHours)
    {
        int line = 100 - world.NeedsRules.MealTimeDeficit, appetite = 100 - LivingWorld.Simulation.Invention.PersonalCarry.AppetiteDeficit;
        int thirst = child.ThirstAt(now), hunger = child.HungerAt(now);
        bool thirsty = thirst <= line || (thirst <= appetite && thirst - world.NeedsRules.ThirstDecayPerHour * asleepHours <= line);
        bool hungry = hunger <= line || (hunger <= appetite && hunger - world.NeedsRules.HungerDecayPerHour * asleepHours <= line);
        if (!thirsty && !hungry) return;
        if (Lactation.TryNurse(world, child, now))
        {
            child.SetHunger(100, now);
            child.SetThirst(100, now);
            return;
        }
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        if (thirsty)
        {
            if (world.Map.TryGetCell(child.CurrentLocation, out var here) && world.Map.IsFresh(here)) child.SetThirst(100, now);
            else if (FromCarrier(world, carrier, water)) child.SetThirst(Math.Max(child.ThirstAt(now), ObjectUse.ConsumeLevel(world, water, ObjectEffectTargets.Thirst)), now);
        }
        if (hungry && FromCarrier(world, carrier, food))
            child.SetHunger(Math.Max(child.HungerAt(now), ObjectUse.ConsumeLevel(world, food, ObjectEffectTargets.Hunger)), now);
    }

    /// <summary>O que quem leva tem à mão: a carga dele, a despensa se está ao alcance (a mesma conta do adulto), a ração do trabalho.</summary>
    private static bool FromCarrier(WorldState world, Npc carrier, ResourceType resource)
    {
        if (world.Invention!.CarriedQuantity(carrier.Id.Value, resource.Id) > 0) world.Invention.Carry(carrier.Id.Value, resource.Id, -1);
        else if (HomeOf(world, carrier) is { } home && !LivingWorld.Simulation.Invention.PersonalCarry.PantryOutOfReach(world, carrier, home)
                 && home.Withdraw(resource, 1).IsSuccess) { }
        else if (!LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.TryRation(world, carrier, resource)) return false;
        world.RecordResourceConsumed(resource, 1);
        return true;
    }

    /// <summary>O choro de sede acorda quem dorme na casa: alguém com idade ali, mesmo dormindo.</summary>
    internal static bool CryWakes(WorldState world, Household home, Npc child) =>
        RulesOf(world) is { } rules && MinderHere(world, rules, home, child);

    /// <summary>Alguém com idade ao lado dela. Quem está preso só olha o filho que está com ele na cela, nunca quem ficou, mesmo que a cadeia
    /// seja na célula da casa.</summary>
    internal static bool MinderHere(WorldState world, SmallChildRules rules, Household home, Npc child)
    {
        bool cell = InCell(world, child);
        for (int i = 0; i < home.Members.Count; i++)
            if (home.Members[i] is var id && id != child.Id && (cell ? id == child.MotherId : !world.IsTakenAway(id))
                && world.FindNpc(id) is { IsAlive: true } m && Together(world, m, child)
                && Minds(world, rules, m)) return true;
        return false;
    }

    /// <summary>#694: a pequena está no lote de casa, fora do prédio, e há em casa quem a traga? A idade de quem olha vale também sem a regra da criança pequena: outro bebê
    /// não a busca. Na rua ou no lote do vizinho, não.</summary>
    internal static bool MinderAtHome(WorldState world, Household home, Npc child)
    {
        if (child.CarriedBy is not null || InCell(world, child) || world.IsTakenAway(child.Id) || home.Dwelling is not { } id
            || !MinderStays(world, world.FamilyRules.SmallChild ?? SmallChildRules.Default, home, child)) return false;
        return world.FindBuilding(id) is { } house && world.FindCity(house.City) is { } city && LivingWorld.Simulation.Cities.CityStreets.InYard(world, city, house, child.CurrentLocation);
    }

    /// <summary>#694: o choro de fome em casa tem quem o atenda? A conta de <see cref="SomeoneServes"/> e, também sem a regra da criança pequena, alguém com idade ali: a que ficou só não se serve do arroz seco.</summary>
    internal static bool CryAnswered(WorldState world, Household home, Npc child, long now) =>
        SomeoneServes(world, home, child, now) && (RulesOf(world) is not null || (world.FamilyRules.SmallChild ?? SmallChildRules.Default) is var rules
            && (child.AgeYears(world.CurrentDate) >= Math.Min(world.NaturalWaterRules.Fetch.SelfDrinkAgeYears, rules.UntilAgeYears) || MinderHere(world, rules, home, child)));

    /// <summary>Há quem dê à pequena da despensa de casa: alguém com idade ali (o choro acorda quem dorme) ou, no aperto, o vizinho que ouviu.
    /// Sem a regra, ou para quem já se serve sozinha, sempre.</summary>
    internal static bool SomeoneServes(WorldState world, Household home, Npc child, long now)
    {
        if (RulesOf(world) is not { } rules || child.AgeYears(world.CurrentDate) >= Math.Min(world.NaturalWaterRules.Fetch.SelfDrinkAgeYears, rules.UntilAgeYears)) return true;
        if (Math.Max(100 - child.ThirstAt(now), 100 - child.HungerAt(now)) >= rules.NeighbourHearsDeficit) return true;
        return MinderHere(world, rules, home, child);
    }
}
