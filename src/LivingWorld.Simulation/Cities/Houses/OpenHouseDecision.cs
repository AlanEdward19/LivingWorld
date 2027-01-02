using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Houses;

/// <summary>#186: a conta de quem pensa em abrir a casa. A falta é lida das pessoas de agora (quem vive sozinho com moeda no bolso, quem
/// dorme apertado em casa cheia, quem não tem teto), só até onde se vê da casa; o que ela pode preparar sai do piso que sobra dos
/// moradores; o ganho é o que essa gente pagaria menos a comida; a vontade é o caráter de quem atenderia. Decidida, abre uma obra
/// dentro da casa, paga e feita por gente.</summary>
internal static class OpenHouseDecision
{
    /// <summary>A gente de uma cidade com falta: só, com moeda para a mesa; e atrás de cama.</summary>
    internal sealed record Want(List<Seeker> Company, List<Seeker> Bed);

    /// <summary>Uma pessoa com falta, onde ela mora e, atrás de cama, por quê.</summary>
    internal readonly record struct Seeker(Npc Npc, CellCoord Home, string Why);

    internal static Want Read(WorldState world, OpenHouseRules rules, City city, long mealPrice, long bedRent)
    {
        var want = new Want([], []);
        long now = world.CurrentDate.TotalHours;
        double lonelyAt = world.NeedsRules.Psyche.SeekCompanyLoneliness;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.City != city.Id || npc.Household is not { } id || world.FindHousehold(id) is not { } home || home.PendingRelocationCity is not null) continue;
            if (!BuildWorks.IsAdult(world, npc) || world.IsHeld(npc.Id) || HouseholdCare.IsDependent(world, npc.Id)) continue; // #165, #151: o preso e o idoso que depende de outro não procuram mesa nem cama
            bool lonely = 100 - npc.SocialAt(now) > world.NeedsRules.UrgencyThreshold
                || LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.LacksCompany(world, npc, now) // #1428: quem já sai atrás de gente é freguês, sem esperar a solidão
                || (npc.Psyche is { } p && now < p.CalmFromTick && LivingWorld.Simulation.Cognition.PsycheMechanic.AffectOf(world, npc, now).Loneliness >= lonelyAt);
            if (lonely && npc.Wallet.Amount >= mealPrice * rules.VisitsPerMonth) want.Company.Add(new(npc, home.Location, ""));
            if (BedNeed(world, rules, npc, home) is { } why && npc.Wallet.Amount >= bedRent * 2) want.Bed.Add(new(npc, home.Location, why));
        }
        return want;
    }

    /// <summary>Por que alguém procuraria uma cama: sem teto, sozinho de favor na casa de outros, ou adulto solteiro sem filho em casa numa casa cheia. Nulo: não procura.</summary>
    internal static string? BedNeed(WorldState world, OpenHouseRules rules, Npc npc, Household home)
    {
        if (home.LostHome) return home.Head == npc.Id && home.Members.Count == 1 ? "sem-teto" : null;
        if (home.Members.Count == 1 && world.Ground!.Lodgers.Contains(home.Id.Value)) return OpenHouses.GuestOf(world, home) is null ? "favor" : null;
        if (npc.Spouse is not null || npc.CourtingWith is not null || npc.PregnantUntil is not null || npc.Service is not null /* #192: dorme na casa em que serve */ || !world.HasWork(npc)) return null;
        if (home.Dwelling is not { } dwelling || world.FindBuilding(dwelling) is not { } house) return null;
        if (home.Members.Count <= 1 || home.Members.Count / (double)Math.Max(1, DwellingCapacity.FloorsOf(house)) <= rules.CrowdPerFloor) return null;
        foreach (var member in home.Members)
            if (world.FindNpc(member) is { IsAlive: true } m && (m.MotherId == npc.Id || m.FatherId == npc.Id)) return null;
        return npc.ControllerId is not null || LeavesThem(world, rules, npc, home) ? "aperto" : null; // quem um jogador conduz responde ele mesmo
    }

    /// <summary>Se ele sair, sobram crianças sem adulto? Então pesa: quem tem cuidado, generosidade ou afeto por elas fica; quem sai as deixa sós de verdade, e no dia
    /// seguinte elas são de quem as acolher (<see cref="OrphanCareSystem"/>). Com outro adulto livre em casa, ou sem crianças, nada o prende.</summary>
    private static bool LeavesThem(WorldState world, OpenHouseRules rules, Npc npc, Household home)
    {
        if (!LeavesChildrenAlone(world, npc, home)) return true;
        double bond = 0;
        foreach (var id in home.Members)
            if (world.Relationships.TryGetValue(new RelationshipKey(npc.Id, id), out var tie)) bond = Math.Max(bond, tie.Affection / 100.0);
        double care = (npc.Personality.Conscientiousness + npc.Personality.Altruism) / 200.0;
        long month = world.CurrentDate.TotalHours / world.Calendar.HoursPerMonth;
        return world.Rng.DrawFor("leave-children", unchecked(npc.Id.Value * 1_000_003L + month)) < rules.LeaveChildrenChance * (1 - care) * (1 - Math.Min(1, bond));
    }

    /// <summary>É o único adulto livre e capaz da casa, e há crianças nela.</summary>
    internal static bool LeavesChildrenAlone(WorldState world, Npc npc, Household home)
    {
        bool children = false;
        foreach (var id in home.Members)
        {
            if (id == npc.Id || world.FindNpc(id) is not { IsAlive: true } other) continue;
            if (world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Child) children = true;
            else if (!world.IsHeld(id) && !HouseholdCare.IsDependent(world, id)) return false;
        }
        return children;
    }

    /// <summary>Uma casa da cidade decide abrir neste mês, no máximo: a de maior ganho entre as que quiseram.</summary>
    internal static void Consider(WorldState world, TickContext ctx, OpenHouseRules rules, City city)
    {
        long food = FoodPrice(world, city);
        long meal = MealPrice(rules, food), wage = PavingDecision.DayWage(world), rent = Math.Max(1, wage * rules.BedRentDays);
        var want = Read(world, rules, city, meal, rent);
        if (want.Company.Count < rules.MinPeople && want.Bed.Count == 0) return;

        long month = ctx.CurrentTick / world.Calendar.HoursPerMonth;
        (double Gain, Household Home, Building Building, Npc Keeper, int Seats, int Beds, int People, int Sleepers, long First)? best = null;
        foreach (var home in world.Households.OrderBy(h => h.Id.Value))
        {
            if (home.IsEmpty || home.City != city.Id || home.PendingRelocationCity is not null || home.Dwelling is not { } dwelling
                || world.FindBuilding(dwelling) is not { UnderWork: null, Open: null } building || !CityOccupancy.IsDwelling(world, building.BuildingTypeId)
                || HasWork(world, home) || !IsHost(world, home, dwelling) || !HouseConsent.May(world, home, building)) continue;
            int spare = FloorCells(building) - home.Members.Count * rules.CellsPerMember;
            if (spare < rules.CellsPerSeat * 2 || KeeperOf(world, home) is not { } keeper) continue;

            var (people, first) = Near(want.Company, home, rules.ReachCells);
            var (sleepers, sleeper) = Near(want.Bed, home, rules.ReachCells * 2);
            foreach (var other in OpenHouses.Of(world))
                if (other.City == city.Id && world.FindHousehold(new HouseholdId(other.Open!.Household)) is { } theirs
                    && OpenHouses.Cells(theirs.Location, home.Location) <= rules.ReachCells)
                {
                    people -= other.Open.Seats * 2; // a mesa que já existe atende os dela (dois por lugar, em horas diferentes)
                    sleepers -= other.Open.Beds - other.Open.Guests.Count;
                }
            int beds = Math.Clamp(sleepers, 0, Math.Min(rules.MaxBeds, spare / rules.CellsPerBed));
            spare -= beds * rules.CellsPerBed;
            int seats = people < rules.MinPeople ? 0 : Math.Min(Math.Min(rules.MaxSeats, spare / rules.CellsPerSeat), Math.Max(2, people));
            if (seats < 2) seats = 0;
            if (seats + beds == 0) continue;

            long gain = Math.Min(people, seats * 2) * (long)rules.VisitsPerMonth * (meal - food) * (seats > 0 ? 1 : 0) + beds * rent;
            double chance = Will(rules, world, keeper, gain, wage);
            if (chance <= 0 || ctx.DrawFor("open-house", unchecked(home.Id.Value * 1_000_003L + month)) >= chance) continue;
            if (best is { } b && b.Gain >= gain) continue;
            best = (gain, home, building, keeper, seats, beds, Math.Max(0, people), Math.Max(0, sleepers), seats > 0 ? first : sleeper);
        }
        if (best is not { } pick) return;

        string why = pick.Seats > 0 ? $"companhia:{pick.People}" : "";
        if (pick.Beds > 0) why += (why.Length > 0 ? "," : "") + $"cama:{pick.Sleepers}";
        OpenHouseWorks.Start(world, ctx, city, pick.Building, pick.Home, pick.Keeper, new HouseFit
        {
            Seats = pick.Seats,
            Beds = pick.Beds,
            Why = why,
            SeenIn = pick.First,
            MealPrice = meal,
            BedRent = rent,
        });
    }

    /// <summary>Vontade no mês: o ganho contra um mês de jornal, a ambição e o convívio de quem atenderia, menos o medo do risco; quem não
    /// tem emprego sente o ganho em dobro.</summary>
    private static double Will(OpenHouseRules rules, WorldState world, Npc keeper, long gain, long wage)
    {
        double opportunity = Math.Min(1, gain / (double)Math.Max(1, wage * world.Calendar.DaysPerMonth) * (world.HasWork(keeper) ? 1 : 2));
        var p = keeper.Personality;
        return rules.MonthlyChance * opportunity * ((p.Ambition + p.Extroversion) / 200.0) * (1 - p.RiskAversion / 200.0);
    }

    /// <summary>Pode receber quem chega: adulto que não está preso (#165), de cama nem depende de outro (#151). Quem largou o trabalho pesado
    /// pode: servir a mesa de casa é leve.</summary>
    internal static bool CanHost(WorldState world, Npc npc) =>
        BuildWorks.IsAdult(world, npc) && !world.IsHeld(npc.Id) && !HouseholdCare.IsDependent(world, npc.Id) && !SickBehavior.IsBedridden(world, npc.Id);

    /// <summary>Quem atenderia: o adulto da casa sem emprego, e entre iguais o de mais convívio; o aposentado só se não há outro.</summary>
    internal static Npc? KeeperOf(WorldState world, Household home)
    {
        Npc? best = null;
        int bestScore = int.MinValue;
        foreach (var id in home.Members)
        {
            if (world.FindNpc(id) is not { IsAlive: true } npc || !CanHost(world, npc)) continue;
            int score = npc.Personality.Extroversion + (world.HasWork(npc) ? 0 : 100) - (HouseholdCare.IsRetired(world, id) ? 1000 : 0);
            if (score > bestScore || (score == bestScore && npc.Id.Value < best!.Id.Value)) (best, bestScore) = (npc, score);
        }
        return best;
    }

    private static (int Count, long First) Near(List<Seeker> people, Household home, int reach)
    {
        int count = 0;
        long first = -1;
        foreach (var (npc, cell, _) in people)
        {
            if (npc.Household == home.Id || OpenHouses.Cells(cell, home.Location) > reach) continue;
            count++;
            if (first < 0 || npc.Id.Value < first) first = npc.Id.Value;
        }
        return (count, first);
    }

    /// <summary>A família da casa (a mais antiga nela), não quem está de favor ou de aluguel.</summary>
    internal static bool IsHost(WorldState world, Household home, BuildingId dwelling)
    {
        foreach (var other in world.Households)
            if (other.Dwelling == dwelling && !other.IsEmpty && other.Id.Value < home.Id.Value) return false;
        return true;
    }

    private static bool HasWork(WorldState world, Household home)
    {
        foreach (var work in world.Ground!.Builds)
            if (work.Household == home.Id.Value) return true;
        return false;
    }

    internal static int FloorCells(Building building)
    {
        int cells = 0;
        foreach (var floor in BuildingLayoutCache.Of(building).WalkableByFloor) cells += floor.Length;
        return cells;
    }

    /// <summary>A comida mais barata à venda na cidade; sem quem venda, o piso do cenário.</summary>
    internal static long FoodPrice(WorldState world, City city)
    {
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long best = long.MaxValue;
        foreach (var w in world.Workplaces)
            if (w.City == city.Id && !w.Closed && w.Prices.TryGetValue(food, out long p) && p > 0) best = Math.Min(best, p);
        return best == long.MaxValue ? Math.Max(1, world.EconomyRules.PriceFloor.GetValueOrDefault(food.Id, 1)) : best;
    }

    internal static long MealPrice(OpenHouseRules rules, long food) => Math.Max(food + 1, (food * rules.MealPricePm + 999) / 1000);
}
