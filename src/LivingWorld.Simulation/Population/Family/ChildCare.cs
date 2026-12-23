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
/// Tudo na saída, na chegada e no despertar dela: nenhuma varredura. Só no mundo em que a despensa fica em casa (a carga pessoal).</summary>
public static class ChildCare
{
    public static SmallChildRules? RulesOf(WorldState world) =>
        world.InventionOn && world.InventionRules!.PantryNeedsPresence && world.EconomyRules.Enabled ? world.FamilyRules.SmallChild : null;

    private static bool IsSmall(WorldState world, SmallChildRules rules, Npc npc) => npc.AgeYears(world.CurrentDate) < rules.UntilAgeYears;

    private static Household? HomeOf(WorldState world, Npc npc) => npc.Household is { } h ? world.FindHousehold(h) : null;

    /// <summary>Alguém da casa que fica: com idade, de pé, em casa e sem estar de saída.</summary>
    private static bool MinderStays(WorldState world, SmallChildRules rules, Household home, Npc leaving)
    {
        for (int i = 0; i < home.Members.Count; i++)
            if (home.Members[i] is var id && id != leaving.Id && world.FindNpc(id) is { IsAlive: true } m && m.CurrentLocation == home.Location && m.CurrentAction != ActionType.Travel
                && m.AgeYears(world.CurrentDate) >= rules.MinderFromAgeYears && !SickBehavior.IsBedridden(world, m.Id)) return true;
        return false;
    }

    private static bool StaysBehind(WorldState world, SmallChildRules rules, Household home, Npc leaving, NpcId id, out Npc child)
    {
        child = null!;
        if (id == leaving.Id || world.FindNpc(id) is not { IsAlive: true, CarriedBy: null, ControlledAction: null } found || !IsSmall(world, rules, found)
            || found.CurrentLocation != home.Location || found.CurrentAction == ActionType.Travel) return false;
        child = found;
        return true;
    }

    /// <summary>Há pequena em casa que ficaria sem ninguém se <paramref name="npc"/> saísse agora? Sem alocar: é a pergunta de toda saída.</summary>
    internal static bool WouldBeAlone(WorldState world, Npc npc)
    {
        if (RulesOf(world) is not { } rules || npc.ControlledAction is not null || npc.ExtraNeeds is not null || npc.CarriedBy is not null
            || HomeOf(world, npc) is not { IsHomeless: false } home || npc.CurrentLocation != home.Location || home.PendingRelocationCity is not null
            || home.Members.Count < 2 || npc.AgeYears(world.CurrentDate) < rules.MinderFromAgeYears) return false;
        for (int i = 0; i < home.Members.Count; i++)
            if (StaysBehind(world, rules, home, npc, home.Members[i], out _)) return !MinderStays(world, rules, home, npc);
        return false;
    }

    /// <summary>A saída de casa para <paramref name="destination"/>: cada pequena que ficaria sem ninguém é levada ou deixada.
    /// <paramref name="stayHours"/> é o que se vai fazer lá.</summary>
    internal static void OnDeparture(WorldState world, TickContext ctx, Npc npc, CellCoord destination, long stayHours, long now)
    {
        if (!WouldBeAlone(world, npc) || RulesOf(world) is not { } rules || HomeOf(world, npc) is not { } home) return;
        var small = new List<Npc>(home.Members.Count);
        for (int i = 0; i < home.Members.Count; i++)
            if (StaysBehind(world, rules, home, npc, home.Members[i], out var child)) small.Add(child);

        double walk = Mobility.TravelMs(world, npc, home.Location, destination, BodyMechanic.MovementCostMultiplier(world, npc)) / (double)WorldMillis.PerHour;
        double away = 2 * walk + stayHours;
        bool canCarry = npc.AgeYears(world.CurrentDate) >= rules.CarrierFromAgeYears;
        double care = 0.5 + (npc.Personality.Conscientiousness + npc.Personality.RiskAversion) / 200.0;
        int body = world.InventionRules!.FootCarryKg * 1000;
        List<long>? taken = null;
        int grams = 0;
        // a mais nova primeiro: é a que corre mais risco só
        if (small.Count > 1) small.Sort(static (a, b) => b.BirthDate.TotalHours != a.BirthDate.TotalHours ? b.BirthDate.TotalHours.CompareTo(a.BirthDate.TotalHours) : a.Id.Value.CompareTo(b.Id.Value));
        foreach (var child in small)
        {
            double risk = RiskAlone(world, rules, npc, child, away, now);
            int weight = GramsOf(world, rules, child);
            bool takes = canCarry && (taken?.Count ?? 0) < rules.MaxPerCarrier && grams + weight <= body && !SickBehavior.IsBedridden(world, child.Id)
                && risk * care > rules.BurdenWeight * weight / body;
            if (!takes) { LeftAlone(world, ctx, rules, child, away, now); continue; }
            (taken ??= []).Add(child.Id.Value);
            grams += weight;
            child.SetCarriedBy(npc.Id.Value);
        }
        if (taken is null) return;
        taken.Sort();
        npc.SetArms(new ArmsLoad(taken, grams));
        world.InventionTally.ChildrenTaken += taken.Count;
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
            && carrier.Household == child.Household && carrier.CurrentLocation == child.CurrentLocation
            && !(HomeOf(world, child) is { IsHomeless: false } home && home.Location == child.CurrentLocation && carrier.CurrentAction != ActionType.Travel)) return carrier;
        child.SetCarriedBy(null);
        return null;
    }

    /// <summary>Quem leva andou até <paramref name="cell"/>: as pequenas foram junto; em casa, descem do colo.</summary>
    internal static void OnMoved(WorldState world, Npc npc, CellCoord cell, long tick, HashSet<CellCoord>? occupancy)
    {
        if (npc.Arms is not { } arms) return;
        bool home = HomeOf(world, npc) is { } h && h.Location == cell;
        foreach (long id in arms.Children)
        {
            if (world.FindNpc(new NpcId(id)) is not { IsAlive: true } child || child.CarriedBy != npc.Id.Value) continue;
            if (child.Household == npc.Household)
            {
                LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.StepOutFor(world, child, cell);
                child.MoveTo(cell, tick);
                occupancy?.Add(cell);
            }
            if (!home && child.Household == npc.Household) continue;
            child.SetCarriedBy(null);
            if (home && child.CurrentAction == ActionType.Sleep) PutToBed(world, child, tick);
        }
        if (home) npc.SetArms(null);
    }

    /// <summary>Chegou dormindo: o sono do colo conta. Se já passou do que a cama de casa pede, acaba aqui; senão segue nela até lá.</summary>
    private static void PutToBed(WorldState world, Npc child, long tick)
    {
        long rested = child.ActionStartedAtTick + ObjectUse.DurationHours(world, child, ActionType.Sleep, world.ActionCatalog);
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
        Feed(world, child, carrier, now);
        bool tired = 100 - child.SleepAt(now) > world.NeedsRules.MealTimeDeficit;
        return tired || (child.CurrentAction == ActionType.Sleep && child.SleepAt(now) < 90) ? ActionType.Sleep : ActionType.Idle;
    }

    /// <summary>Na hora da refeição e do copo: o peito, a água da célula, a carga de quem leva, a ração do trabalho dele.</summary>
    private static void Feed(WorldState world, Npc child, Npc carrier, long now)
    {
        int line = 100 - world.NeedsRules.MealTimeDeficit;
        bool thirsty = child.ThirstAt(now) <= line, hungry = child.HungerAt(now) <= line;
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
            if (world.Map.TryGetCell(child.CurrentLocation, out var here) && here.HasWater) child.SetThirst(100, now);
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

    private static bool MinderHere(WorldState world, SmallChildRules rules, Household home, Npc child)
    {
        for (int i = 0; i < home.Members.Count; i++)
            if (home.Members[i] is var id && id != child.Id && world.FindNpc(id) is { IsAlive: true } m && m.CurrentLocation == child.CurrentLocation
                && m.AgeYears(world.CurrentDate) >= rules.MinderFromAgeYears) return true;
        return false;
    }

    /// <summary>Há quem dê à pequena da despensa de casa: alguém com idade ali (o choro acorda quem dorme) ou, no aperto, o vizinho que ouviu.
    /// Sem a regra, ou para quem já se serve sozinha, sempre.</summary>
    internal static bool SomeoneServes(WorldState world, Household home, Npc child, long now)
    {
        if (RulesOf(world) is not { } rules || child.AgeYears(world.CurrentDate) >= Math.Min(world.NaturalWaterRules.Fetch.SelfDrinkAgeYears, rules.UntilAgeYears)) return true;
        if (Math.Max(100 - child.ThirstAt(now), 100 - child.HungerAt(now)) >= rules.NeighbourHearsDeficit) return true;
        return MinderHere(world, rules, home, child);
    }
}
