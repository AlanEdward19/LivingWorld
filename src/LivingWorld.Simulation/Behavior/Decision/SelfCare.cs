using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Invention;

namespace LivingWorld.Simulation.Behavior.Decision;

/// <summary>O cuidado de si e de quem depende da pessoa (<see cref="SelfCareRules"/>). Só lê o mundo e responde à decisão; sem o bloco, nada muda.</summary>
public static class SelfCare
{
    private const long MinuteMs = WorldMillis.PerHour / 60;

    // ---------------------------------------------------------------- a refeição (#1390, #1392)

    /// <summary>Quanto dura a refeição desta pessoa (ms), sem o móvel que a encurta; nulo sem a regra.</summary>
    internal static long? MealMs(WorldState world, Npc npc) =>
        world.NeedsRules.SelfCare is not { } rules ? null
        : rules.DrinkMinutes > 0 && WithoutAppetite(world, npc) ? rules.DrinkMinutes * MinuteMs
        : rules.MealMinutes > 0 ? rules.MealMinutes * MinuteMs : null;

    /// <summary>A pessoa está na ação de comer, mas se sentou sem apetite: só bebe.</summary>
    public static bool OnlyDrinks(WorldState world, Npc npc) =>
        npc.CurrentAction == ActionType.Eat && world.NeedsRules.SelfCare is not null && WithoutAppetite(world, npc);

    /// <summary>A conta do apetite de quem come da despensa (<see cref="PersonalCarry.AppetiteDeficit"/>), no instante em que se sentou.</summary>
    private static bool WithoutAppetite(WorldState world, Npc npc)
    {
        if (!world.InventionOn || !world.InventionRules!.PantryNeedsPresence) return false;
        long at = npc.CurrentAction == ActionType.Eat ? npc.ActionStartedAtMs : world.CurrentDate.TotalMilliseconds;
        return 100 - npc.HungerNeed.ValueAtMs(at) < PersonalCarry.AppetiteDeficit;
    }

    // ---------------------------------------------------------------- o sono e a companhia do pequeno (#978)

    /// <summary>Quem ainda não tem o marco de conversar: não sai atrás de companhia, e a solidão dele não é urgência.</summary>
    internal static bool TooYoungToSeekCompany(WorldState world, Npc npc) =>
        npc.Development is not null && world.NeedsRules.SelfCare is { TooYoungToSeekCompany: true } && !world.OntogenyRules.IsEligible(npc.Development, ActionType.Socialize);

    /// <summary>Só a companhia aperta, e a pessoa é pequena demais para ir atrás dela: antes isso valia por urgência, e o bebê passava a noite à toa, acordado.</summary>
    internal static bool OnlyLonelyTooYoung(WorldState world, Npc npc, NeedsRules rules, long now) =>
        TooYoungToSeekCompany(world, npc) && 100 - npc.HungerAt(now) <= rules.UrgencyThreshold && 100 - npc.ThirstAt(now) <= rules.UrgencyThreshold
        && 100 - npc.SleepAt(now) <= rules.UrgencyThreshold;

    /// <summary>A faixa de sono da criança desta idade; nula fora da infância, sem a regra ou sem a faixa.</summary>
    internal static SleepBand? SleepOf(WorldState world, Npc npc, LifeStage stage) =>
        stage == LifeStage.Child && world.NeedsRules.SelfCare is { } rules ? rules.SleepAt(npc.AgeYears(world.CurrentDate)) : null;

    // ---------------------------------------------------------------- a ceia antes da cama (#999)

    /// <summary>À toa em casa, a poucas horas da cama, quem deitaria com fome ou sede come agora: a ceia não tira horas da noite.</summary>
    internal static bool SupperBeforeBed(WorldState world, Npc npc, ActionType candidate, ActionCatalog catalog, LifeStage stage, long now)
    {
        if (candidate is not (ActionType.Idle or ActionType.Socialize) || world.NeedsRules.SelfCare is not { SupperLeadHours: > 0 and var lead }
            || catalog.Rhythm is not { } rhythm || npc.ExtraNeeds is not null || npc.ControlledAction is not null
            || !BehaviorDecisionSystem.SupperBeforeSleep(world, npc, catalog, now, ahead: lead)) return false;
        long toBed = PersonalRhythm.HoursToBed(world, npc, rhythm, stage, now);
        return toBed >= 1 && toBed <= lead;
    }

    // ---------------------------------------------------------------- quem dorme e acorda por alguém da casa (#1292)

    /// <summary>A criança ou o doente de cama à beira da morte, sem nada na despensa e sem ninguém acordado em casa: acorda um só, o que vai buscar.</summary>
    internal static void WakesSomeone(WorldState world, Npc npc, long now)
    {
        if (world.NeedsRules.SelfCare is not { WakesForDependentDeficit: > 0 and var line } || !Lacks(npc, line, now) || !NeedsCare(world, npc)
            || CalledFor(world, npc, line, now) is not { } called) return;
        if (world.FineTime) world.ReplaceNpcWakeAtMs(called.Id.Value, world.CurrentDate.TotalMilliseconds + MinuteMs);
        else world.ReplaceNpcWake(called.Id.Value, now + 1);
    }

    /// <summary>O que faz quem foi acordado: a ida à água ou a compra. Nulo: segue dormindo.</summary>
    internal static ActionType? AnswersCall(WorldState world, Npc npc, long now)
    {
        if (world.NeedsRules.SelfCare is not { WakesForDependentDeficit: > 0 and var line } || npc.Household is not { } h || world.FindHousehold(h) is not { } home
            || home.Members.Count < 2 || !(FoodGone(world, home) || WaterGone(world, home))) return null;
        for (int i = 0; i < home.Members.Count; i++)
        {
            if (home.Members[i] == npc.Id || world.FindNpc(home.Members[i]) is not { IsAlive: true } waits || !Lacks(waits, line, now) || !NeedsCare(world, waits)
                || CalledFor(world, waits, line, now) != npc) continue;
            if (Thirsty(waits, line, now) && WaterGone(world, home) && WaterFetch.WantsToFetch(world, npc, now)) return ActionType.Travel;
            if (!FoodGone(world, home) && !WaterGone(world, home)) return null; // a fonte é do quintal: já encheu
            return ActionType.Buy;
        }
        return null;
    }

    /// <summary>O adulto que dorme em casa e pode trazer o que falta a <paramref name="waits"/> (o de menor id); nulo se há comida e água, se alguém já cuida ou foi, ou se ninguém pode.</summary>
    private static Npc? CalledFor(WorldState world, Npc waits, int line, long now)
    {
        if (waits.ExtraNeeds is not null || waits.Household is not { } h || world.FindHousehold(h) is not { IsHomeless: false } home || home.Members.Count < 2
            || waits.CurrentLocation != home.Location) return null;
        bool thirsty = Thirsty(waits, line, now) && WaterGone(world, home), hungry = Hungry(waits, line, now) && FoodGone(world, home);
        if (!thirsty && !hungry || BehaviorDecisionSystem.HouseholdShopperOut(world, waits, home) || world.InventionOn && WaterFetch.FetcherOut(world, h.Value, waits.Id.Value)) return null;
        Npc? called = null;
        for (int i = 0; i < home.Members.Count; i++)
        {
            if (world.FindNpc(home.Members[i]) is not { IsAlive: true, IsAway: false } m || m.CurrentLocation != home.Location || NeedsCare(world, m) || world.IsHeld(m.Id)) continue;
            bool asleep = m.CurrentAction == ActionType.Sleep;
            if (m.ControllerId is not null || m.ControlledAction is not null || asleep && called is not null && m.Id.Value > called.Id.Value
                || !(thirsty && WaterFetch.On(world) && WaterFetch.CanFetch(world, m) || Theft.CanBuy(world, m, thirsty ? world.EconomyRules.WaterResourceId : world.EconomyRules.FoodResourceId))) continue;
            if (!asleep) return null; // há quem busque, acordado; quem está acordado e não pode não impede
            called = m;
        }
        return called;
    }

    private static bool Hungry(Npc npc, int line, long now) => 100 - npc.HungerAt(now) >= line;
    private static bool Thirsty(Npc npc, int line, long now) => 100 - npc.ThirstAt(now) >= line;
    private static bool Lacks(Npc npc, int line, long now) => Hungry(npc, line, now) || Thirsty(npc, line, now);
    private static bool FoodGone(WorldState world, Household home) => world.EconomyRules.FoodIn(home.Stock) < 1;
    private static bool WaterGone(WorldState world, Household home) => home.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.WaterResourceId)) < 1;

    private static bool NeedsCare(WorldState world, Npc npc) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child || SickBehavior.IsBedridden(world, npc.Id);

    // ---------------------------------------------------------------- a comida pouca fica para a criança (#1358)

    /// <summary>A despensa não dá para todos e há criança pequena com fome: quem gosta dela e é responsável não come a porção dela. Quem já passou do
    /// próprio limite de barriga vazia come; e quem não se importa também.</summary>
    internal static bool LeavesForChild(WorldState world, Household? home, Npc eater, long now) =>
        home is not null && !FoodGone(world, home) && Yields(world, home, eater, home.Location, now);

    /// <param name="at">Onde está a comida: só se guarda para a criança que está ali e pode comê-la.</param>
    private static bool Yields(WorldState world, Household home, Npc eater, CellCoord at, long now)
    {
        if (world.NeedsRules.SelfCare is not { LeavesFoodForChildFrom: <= 100 } rules || home.Members.Count < 2 || eater.ControllerId is not null
            || world.EconomyRules.FoodIn(home.Stock) is var stock && stock >= home.Members.Count) return false;
        int until = (world.FamilyRules.SmallChild ?? SmallChildRules.Default).UntilAgeYears, waiting = 0;
        if (eater.AgeYears(world.CurrentDate) < until) return false;
        if (eater.HungerNeed.TicksAtZero(now) > rules.OwnHungerFirstHours) return false; // o limite é dele: comparado ao da criança, os dois andavam juntos e ele nunca chegava
        bool leaves = false;
        for (int i = 0; i < home.Members.Count; i++)
        {
            if (home.Members[i] == eater.Id || world.FindNpc(home.Members[i]) is not { IsAlive: true } child || child.AgeYears(world.CurrentDate) >= until
                || child.CurrentLocation != at || world.IsHeld(child.Id) || !Hungry(child, world.NeedsRules.UrgencyThreshold, now)) continue;
            waiting++;
            double affection = world.Relationships.TryGetValue(new RelationshipKey(eater.Id, child.Id), out var bond) ? Math.Clamp(bond.Affection, 0, 100) : 0;
            leaves |= (affection + eater.Personality.Conscientiousness) / 2 >= rules.LeavesFoodForChildFrom;
        }
        return leaves && stock <= waiting;
    }

    /// <summary>A ração do trabalho, com a criança faminta ali ao lado e nada em casa: quem deixaria a porção da despensa dá esta também. Nulo: quem trabalha come.</summary>
    internal static Npc? ChildToFeedHere(WorldState world, Household? home, Npc eater, long now)
    {
        if (home is null || !Yields(world, home, eater, eater.CurrentLocation, now)) return null;
        int until = (world.FamilyRules.SmallChild ?? SmallChildRules.Default).UntilAgeYears;
        Npc? hungriest = null;
        for (int i = 0; i < home.Members.Count; i++)
            if (home.Members[i] != eater.Id && world.FindNpc(home.Members[i]) is { IsAlive: true } child && child.CurrentLocation == eater.CurrentLocation
                && child.AgeYears(world.CurrentDate) < until && Hungry(child, world.NeedsRules.UrgencyThreshold, now) && (hungriest is null || child.HungerAt(now) < hungriest.HungerAt(now)))
                hungriest = child;
        return hungriest;
    }

    // ---------------------------------------------------------------- quem mora só e compra para si (#1229)

    /// <summary>O jovem que ainda não teria o marco da compra, mas mora sem ninguém que saiba comprar: a precisão ensina.</summary>
    internal static bool BuysForSelf(WorldState world, Npc npc)
    {
        if (world.NeedsRules.SelfCare is not { BuysAloneFromAgeYears: > 0 and var from } || npc.AgeYears(world.CurrentDate) < from) return false;
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return true;
        for (int i = 0; i < home.Members.Count; i++)
            if (home.Members[i] != npc.Id && world.FindNpc(home.Members[i]) is { IsAlive: true } other && !world.IsHeld(other.Id)
                && world.OntogenyRules.IsEligible(other.Development, ActionType.Buy) && !SickBehavior.IsBedridden(world, other.Id)) return false;
        return true;
    }

    // ---------------------------------------------------------------- o corpo conduzido à toa (#1010)

    /// <summary>A ordem "à toa" do jogador não acaba: passadas as horas dela, o fim da ação não é um instante a esperar, só o olhar de hora em hora.</summary>
    internal static long IdleOrderEndMs(WorldState world, Npc npc, ActionType action, long endMs, long nowMs) =>
        world.NeedsRules.SelfCare is not null && endMs <= nowMs && npc.ControllerId is not null && action == ActionType.Idle && npc.ControlledAction == ActionType.Idle ? nowMs + WorldMillis.PerHour : endMs;
}
