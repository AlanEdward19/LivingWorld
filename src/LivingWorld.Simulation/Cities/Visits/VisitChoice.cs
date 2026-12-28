using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Simulation.Cities.Visits;

/// <summary>#204: ir ou não ir, e por quê. <see cref="Reason"/>: vai, na-visita, sem-regra, conduzido, necessidades-da-casa, sem-outra-cidade, idade, casa, cuidado, dependente,
/// resguardo, ajuda-em-casa, cuida-de-idoso, crianca, compromisso,
/// mantimento, sem-mercado, dinheiro, medo, sem-curiosidade, sem-fama, longe, hora, vontade. Os termos são os que entraram na conta.</summary>
public readonly record struct VisitVerdict(bool Goes, string Reason, CityId City, double Curiosity = 0, double Fame = 0, double Fear = 0, double Boredom = 0,
    double Will = 0, long WalkHours = 0, long HoursThere = 0, long Purse = 0, CellCoord Sight = default);

/// <summary>#204: a vontade de visitar o bairro denso de outra cidade = curiosidade × fama × gosto por sair − caminho. A curiosidade é a aversão
/// negativa da AD-192 (o crime de que a pessoa sabe a corta); a fama é o que ela ouviu (quem mora lá ou já foi, o caso de lá que conhece) sobre a
/// parte densa que a cidade tem. Tudo função do estado, sem sorteio.</summary>
public static class VisitChoice
{
    private static readonly VisitVerdict None = new(false, "sem-regra", default);

    /// <summary>A decisão de agora, para quem está de folga. Só lê; a mesma conta explica a escolha a quem pergunta.</summary>
    public static VisitVerdict Decide(WorldState world, Npc npc, long now)
    {
        if (!CityVisits.On(world)) return None;
        if (CityVisits.Of(world, npc.Id.Value) is { } going) return new VisitVerdict(true, "na-visita", new CityId(going.To));
        // quem o jogador conduz e quem vive pelo catálogo de necessidades (o sandbox) não vai: o corpo dele tem outro dono ou outra rotina
        if (npc.ControllerId is not null) return None with { Reason = "conduzido" };
        if (npc.ExtraNeeds is not null) return None with { Reason = "necessidades-da-casa" };
        var rules = world.StreetRules.CityVisits!;
        if (npc.AgeYears(world.CurrentDate) < rules.MinAgeYears
            || !BehaviorDecisionSystem.EligibilityOf(world, npc).Allows(ActionType.Travel)) return None with { Reason = "idade" };
        if (npc.Household is not { } h || world.FindHousehold(h) is not { IsHomeless: false, PendingRelocationCity: null } home) return None with { Reason = "casa" };
        if (Cares(world, npc, now)) return None with { Reason = "cuidado" };
        if (Needed(world, npc, home, now) is { } duty) return None with { Reason = duty };
        if (LeavesChildAlone(world, npc, home)) return None with { Reason = "crianca" };
        if (LivingWorld.Simulation.Population.Presence.Encounters.Current(world, npc.Id.Value) is not null) return None with { Reason = "compromisso" }; // #68: alguém o espera

        VisitVerdict best = None with { Reason = "sem-outra-cidade" };
        var cities = world.Cities;
        if (cities.Count > 1)
        {
            // o que ela sabe de cada cidade, numa passada só pelos casos e pelos conhecidos: nenhuma alocação a cada pessoa que pensa nisso
            Span<bool> crimes = cities.Count <= 64 ? stackalloc bool[cities.Count] : new bool[cities.Count];
            Span<double> news = cities.Count <= 64 ? stackalloc double[cities.Count] : new double[cities.Count];
            bool any = CrimesKnown(world, npc, crimes);
            double stranger = Quarter.TraitRegard(world.StreetRules, npc) + world.StreetRules.RegardOutsider;
            if (stranger < 0 || any) News(world, npc, now, news);
            var banned = world.Crime?.Court?.OutlawOf(npc.Id.Value);
            for (int i = 0; i < cities.Count; i++)
            {
                var city = cities[i];
                if (city.Id == npc.City || city.MergedIntoCityId is not null || (banned is { } outlaw && outlaw.City == city.Id.Value)) continue; // #165: nem o banido à cidade que o expulsou
                var one = Weigh(world, npc, city, now, stranger, crimes[i], news[i]);
                if (best.City == default || one.Will > best.Will || (one.Will == best.Will && one.City.Value.CompareTo(best.City.Value) < 0)) best = one;
            }
        }
        if (!best.Goes) return best;

        long members = Math.Max(1, home.Members.Count);
        if (home.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)) < members || WaterFetch.HomeNeedsWater(world, npc))
            return best with { Goes = false, Reason = "mantimento" };
        if (VisitSpending.MealPrice(world, best.City) is not { } meal) return best with { Goes = false, Reason = "sem-mercado" };
        long purse = (long)((npc.Wallet.Amount - members * rules.SpareFoodDays * meal) * rules.PurseShare);
        if (purse < meal * (rules.NightMeals + 1)) return best with { Goes = false, Reason = "dinheiro" };
        long there = Math.Min(HoursUntilWork(world, npc, now, 2 * best.WalkHours + (rules.MaxNights + 1) * (long)world.Calendar.HoursPerDay) - 2 * best.WalkHours,
            rules.MaxNights * (long)world.Calendar.HoursPerDay + rules.MinHoursThere);
        return there < rules.MinHoursThere ? best with { Goes = false, Reason = "hora" } : best with { HoursThere = there, Purse = purse };
    }

    private static VisitVerdict Weigh(WorldState world, Npc npc, City city, long now, double stranger, bool crime, double news)
    {
        var rules = world.StreetRules.CityVisits!;
        // o mais barato primeiro: nem como forasteiro teria curiosidade; depois, se ouviu falar; só então o limite da cidade e as casas dela
        if (stranger >= 0 && !crime) return None with { City = city.Id, Reason = "sem-curiosidade", Will = -stranger };
        double heard = Math.Clamp((news + (crime ? 1 : 0)) / Math.Max(1, rules.KnownByContacts), 0, 1);
        if (heard <= 0) return None with { City = city.Id, Reason = "sem-fama", Will = -1 };
        double regard = Regard(world, npc, city);
        var seen = None with { City = city.Id, Curiosity = Math.Max(0, -regard), Fear = Math.Max(0, regard) };
        if (regard >= 0) return seen with { Reason = crime ? "medo" : "sem-curiosidade", Will = -regard };
        var (dense, sight) = CitySights.DensePart(world, city);
        double fame = Math.Min(1, dense / Math.Max(1, rules.FullFameHouses)) * heard;
        if (fame <= 0 || sight is not { } place) return seen with { Reason = "sem-fama", Will = -1 };
        long walk = Mobility.TravelTicks(world, npc, npc.CurrentLocation, place, 1.0);
        double boredom = 0.5 + 0.5 * (100 - npc.SocialAt(now)) / 100.0;
        double will = seen.Curiosity * fame * boredom * Novelty(world, npc, city, now) - walk * rules.WalkHourCost;
        seen = seen with { Fame = fame, Boredom = boredom, Will = will, WalkHours = Math.Max(1, walk), Sight = place };
        if (walk > rules.MaxWalkHours) return seen with { Reason = "longe" };
        return will < rules.GoAbove ? seen with { Reason = "vontade" } : seen with { Goes = true, Reason = "vai" };
    }

    /// <summary>O medo do bairro de <paramref name="city"/> (0–1): a aversão de quem conhece crime de lá.</summary>
    internal static double Fear(WorldState world, Npc npc, City city) => KnowsCrimeOf(world, npc, city) ? Math.Max(0, Regard(world, npc, city)) : 0;

    private static double Regard(WorldState world, Npc npc, City city) =>
        Quarter.Aversion(world, npc, city, CitySights.BoundsOf(world, city));

    private static bool KnowsCrimeOf(WorldState world, Npc npc, City city)
    {
        if (world.Crime is not { } ledger) return false;
        foreach (var c in ledger.Cases)
            if (c.City == city.Id.Value && Knows(c, npc.Id.Value)) return true;
        return false;
    }

    private static bool Knows(CrimeCase c, long person)
    {
        if (c.Victim == person) return true;
        foreach (var k in c.Knowers)
            if (k.Npc == person) return true;
        return false;
    }

    /// <summary>As notícias que a pessoa tem de cada cidade, na ordem de <see cref="WorldState.Cities"/>: conhecidos que moram lá, que foram e
    /// gostaram (quem não gostou desconta). O caso de lá que chegou pelo boato soma à parte.</summary>
    private static void News(WorldState world, Npc npc, long now, Span<double> news)
    {
        var past = world.Ground!.Visits?.Past;
        long keep = (long)world.StreetRules.CityVisits!.NoveltyDays * world.Calendar.HoursPerDay;
        var targets = world.RelationshipTargetsOf(npc.Id);
        for (int i = 0; i < targets.Count; i++)
        {
            if (world.FindNpc(targets[i]) is not { IsAlive: true } known) continue;
            if (known.City != npc.City && IndexOf(world, known.City) is >= 0 and var at) news[at]++;
            if (past is not { Count: > 0 }) continue;
            foreach (var p in past)
                if (p.Npc == known.Id.Value && p.City != known.City.Value && now - p.EndTick < keep && IndexOf(world, new CityId(p.City)) is >= 0 and var there)
                    news[there] += p.Good ? 1 : -1;
        }
    }

    /// <summary>As cidades de que a pessoa conhece crime (vítima ou pelo boato); verdadeiro se há alguma.</summary>
    private static bool CrimesKnown(WorldState world, Npc npc, Span<bool> crimes)
    {
        if (world.Crime is not { } ledger) return false;
        bool any = false;
        foreach (var c in ledger.Cases)
        {
            if (!Knows(c, npc.Id.Value) || IndexOf(world, new CityId(c.City)) is not (>= 0 and var at)) continue;
            crimes[at] = any = true;
        }
        return any;
    }

    private static int IndexOf(WorldState world, CityId city)
    {
        var cities = world.Cities;
        for (int i = 0; i < cities.Count; i++)
            if (cities[i].Id == city) return i;
        return -1;
    }

    /// <summary>A novidade (0–1): 0 na volta da última visita, inteira passados os dias da regra.</summary>
    private static double Novelty(WorldState world, Npc npc, City city, long now)
    {
        if (world.Ground!.Visits is not { } ledger) return 1;
        foreach (var p in ledger.Past)
            if (p.Npc == npc.Id.Value && p.City == city.Id.Value)
                return Math.Clamp((now - p.EndTick) / (double)Math.Max(1, (long)world.StreetRules.CityVisits!.NoveltyDays * world.Calendar.HoursPerDay), 0, 1);
        return 1;
    }

    private static bool Cares(WorldState world, Npc npc, long now) =>
        SickBehavior.IsBedridden(world, npc.Id) || npc.PregnantUntil is not null || world.IsCaregiver(npc.Id) && SickBehavior.IsCareDay(world, npc.Id, now);

    /// <summary>#151: por que a pessoa não pode ficar fora: o corpo dela depende de outro, ela está no resguardo, cobre a gestante ou a parida da
    /// casa, ou mora com um idoso dependente e não há outro adulto em casa que fique com ele. Nulo = pode. Olha a casa, e não só quem está
    /// marcado como cuidador: se ele já está fora, quem ficou é quem cuida.</summary>
    internal static string? Needed(WorldState world, Npc npc, LivingWorld.Domain.Population.Family.Household home, long now)
    {
        if (world.HouseholdCare is not { } book || HouseholdCare.Rules(world) is not { } rules) return null;
        if (HouseholdCare.IsDependent(world, npc.Id)) return "dependente";
        if (HouseholdCare.MotherRestShare(world, rules, npc, now) > 0) return "resguardo";
        if (book.IsHelper(npc.Id.Value)) return "ajuda-em-casa";
        if (book.Elders.Count == 0) return null;
        bool elder = false, cover = false;
        for (int i = 0; i < home.Members.Count; i++)
        {
            var id = home.Members[i];
            if (id == npc.Id || world.FindNpc(id) is not { IsAlive: true } member) continue;
            if (HouseholdCare.IsDependent(world, id)) elder |= !world.IsHeld(id);
            else cover |= world.LifeStageRules.LifeStageOf(member.AgeYears(world.CurrentDate)) != LifeStage.Child && HouseholdCare.CanCare(world, rules, member, now)
                && !SickBehavior.IsBedridden(world, id) && CityVisits.Of(world, id.Value) is null;
        }
        return elder && !cover ? "cuida-de-idoso" : null;
    }

    /// <summary>Há criança em casa e nenhum outro adulto que fique com ela (o que está de visita não conta).</summary>
    private static bool LeavesChildAlone(WorldState world, Npc npc, LivingWorld.Domain.Population.Family.Household home)
    {
        bool child = false, adult = false;
        for (int i = 0; i < home.Members.Count; i++) // por índice, como as cidades: sem enumerador a cada pessoa
        {
            var id = home.Members[i];
            if (id == npc.Id || world.FindNpc(id) is not { IsAlive: true } m) continue;
            if (world.LifeStageRules.LifeStageOf(m.AgeYears(world.CurrentDate)) == LifeStage.Child) child = true;
            else if (CityVisits.Of(world, id.Value) is null) adult = true;
        }
        return child && !adult;
    }

    /// <summary>Horas até a rotina da pessoa mandar trabalhar, até <paramref name="limit"/> (quem não tem ofício tem o limite inteiro).</summary>
    internal static long HoursUntilWork(WorldState world, Npc npc, long now, long limit)
    {
        if (!world.HasWork(npc)) return limit;
        long careerHours = limit;
        if (world.Careers?.JobOf(npc.Id.Value) is { } job && CareerWork.CatalogOf(world) is { } careers) // o cargo fora do bairro não está na rotina: vale o turno dele
        {
            long nowMs = now * WorldMillis.PerHour;
            if (CareerWork.OnShiftAt(world, npc, nowMs)) return 0;
            if (CareerWork.NextShift(world, careers, job, nowMs) is { } next) careerHours = Math.Clamp((next.Leave - nowMs) / WorldMillis.PerHour, 0, limit);
            if (npc.Employer is null) return careerHours;
        }
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        var stage = world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));
        for (long ahead = 0; ahead < careerHours; ahead++)
            if (CareerRoutine.At(world, npc, world.ActionCatalog, profession, stage, now + ahead) == ActionType.Work) return ahead;
        return careerHours;
    }
}
