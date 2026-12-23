using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Economy.Relief;

/// <summary>A cozinha do celeiro na carestia (#191). A ajuda em grão guardada na despensa do pobre virava o alvo do primeiro ladrão, e a ração
/// única do dia não sustentava ninguém (AD-186). Aqui nada fica guardado: quem tem fome, casa vazia e nenhum jeito de comprar anda até o
/// celeiro e come ali, quantas vezes a fome chamar enquanto houver panela; para casa leva só a refeição de quem não pode ir. O grão sai da
/// ração do dia, nunca da semente.</summary>
internal static class DearthKitchen
{
    internal static bool On(WorldState world) => world.DearthRules?.Kitchen is not null && world.EconomyRules.Enabled;

    private static ResourceType Food(WorldState world) => new(world.EconomyRules.FoodResourceId);

    /// <summary>De manhã, com o racionamento do dia já calculado: quanto a cozinha deste celeiro pode servir. Pesa as bocas sem comida, a fatia
    /// da ração do dia e a semente que falta guardar. Devolve o que a venda do dia deixa para a panela.</summary>
    internal static long Open(WorldState world, Workplace farm, bool rationing, long cityBarn, long seedMissing, long days)
    {
        if (!On(world)) return 0;
        Forget(world);
        var rules = world.DearthRules!.Kitchen!;
        long budget = 0;
        if (rationing && cityBarn - seedMissing is > 0 and var spare)
        {
            long mouths = 0;
            foreach (var home in world.Households)
                if (home.City == farm.City && !home.IsEmpty && InNeed(world, home)) mouths += home.Members.Count;
            long share = (long)Math.Ceiling(spare / (double)Math.Max(1, days) * rules.ShareOfRation);
            budget = Math.Min(share, (long)Math.Ceiling(mouths * rules.MealsPerMouth));
        }
        if (budget > 0 || world.Dearth is not null) world.DearthBook.Set(farm.Id.Value, budget);
        return budget;
    }

    /// <summary>As casas socorridas há mais tempo que a memória da regra saem do livro.</summary>
    private static void Forget(WorldState world)
    {
        if (world.Dearth is not { Relieved.Count: > 0 } book) return;
        long window = (world.DearthRules?.Theft?.ReliefMemoryDays ?? 0) * (long)world.Calendar.HoursPerDay, now = world.CurrentDate.TotalHours;
        book.Relieved.RemoveAll(r => now - r.Tick > window);
    }

    /// <summary>A casa não tem o que comer nem como comprar: despensa vazia e nenhuma banca da cidade com comida que a carteira pague.</summary>
    internal static bool InNeed(WorldState world, Household home)
    {
        if (home.Stock.GetValueOrDefault(Food(world)) >= 1 || Shortfall.DryFood(world, home) > 0) return false;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } m && Crime.Theft.CanBuy(world, m, Food(world).Id)) return false;
        return true;
    }

    private static bool InNeed(WorldState world, Npc npc) =>
        (world.Invention is not { } carry || carry.CarriedQuantity(npc.Id.Value, Food(world).Id) < 1)
        && (npc.Household is { } h && world.FindHousehold(h) is { } home ? InNeed(world, home) : !Crime.Theft.CanBuy(world, npc, Food(world).Id));

    /// <summary>O celeiro com panela no fogo mais perto, dentro do alcance da regra.</summary>
    private static Workplace? Nearest(WorldState world, Npc npc)
    {
        Workplace? best = null;
        long bestHours = world.DearthRules!.Kitchen!.MaxWalkHours;
        foreach (var kitchen in world.Dearth!.Kitchens)
        {
            if (kitchen.Served >= kitchen.Budget || world.FindWorkplace(new WorkplaceId(kitchen.Workplace)) is not { Closed: false } farm
                || farm.City != npc.City) continue;
            long hours = farm.Location == npc.CurrentLocation ? 0
                : Cities.Streets.StreetRoutes.Ticks(world, npc.CurrentLocation, farm.Location);
            if (hours < bestHours || (best is null && hours == bestHours)) { best = farm; bestHours = hours; }
        }
        return best;
    }

    /// <summary>Para onde a fome manda esta pessoa: o celeiro que serve, ou a casa com a refeição de quem espera nela. Nulo = a cozinha não é
    /// para ela agora. O caso comum (nenhuma cozinha aberta) sai na primeira linha.</summary>
    internal static CellCoord? Calls(WorldState world, Npc npc, long now)
    {
        if (world.Dearth is not { Kitchens.Count: > 0 } || !On(world) || npc.ControlledAction is not null) return null;
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        if (home is { IsHomeless: false } && npc.CurrentLocation != home.Location
            && world.Invention is { } carry && carry.CarriedQuantity(npc.Id.Value, Food(world).Id) > 0 && Housebound(world, npc, home, now) > 0)
            return home.Location; // leva a refeição a quem não pôde vir
        bool hungry = 100 - npc.HungerAt(now) >= world.NeedsRules.MealTimeDeficit;
        if (!hungry && (home is null || Housebound(world, npc, home, now) == 0 || SomeoneWent(world, npc, home))) return null;
        return InNeed(world, npc) ? Nearest(world, npc)?.Location : null;
    }

    /// <summary>Quantos da casa estão nela com fome e não podem ir ao celeiro: a criança que não viaja só, quem está de cama.</summary>
    private static int Housebound(WorldState world, Npc npc, Household home, long now)
    {
        int count = 0;
        foreach (var id in home.Members)
            if (id != npc.Id && world.FindNpc(id) is { IsAlive: true } m && m.CurrentLocation == home.Location
                && 100 - m.HungerAt(now) >= world.NeedsRules.MealTimeDeficit / 2
                && (!world.OntogenyRules.IsEligible(m.Development, ActionType.Travel) || SickBehavior.IsBedridden(world, m.Id)))
                count++;
        return count;
    }

    private static bool SomeoneWent(WorldState world, Npc npc, Household home)
    {
        foreach (var id in home.Members)
            if (id != npc.Id && world.FindNpc(id) is { IsAlive: true, CurrentAction: ActionType.Travel, TravelPurpose: ActionType.Eat }) return true;
        return false;
    }

    /// <summary>Come da panela quem está no celeiro com a cozinha aberta: a de quem não pôde vir de casa vai nas mãos, e uma refeição
    /// para si. O grão sai do celeiro da cidade, a começar pelo daqui. Falso = não era para ele, ou a panela acabou.</summary>
    internal static bool TryServe(WorldState world, Npc npc, long now)
    {
        if (world.Dearth is not { Kitchens.Count: > 0 } book || !On(world)) return false;
        int at = -1;
        for (int i = 0; i < book.Kitchens.Count && at < 0; i++)
            if (book.Kitchens[i].Served < book.Kitchens[i].Budget
                && world.FindWorkplace(new WorkplaceId(book.Kitchens[i].Workplace)) is { Closed: false } farm
                && farm.Location == npc.CurrentLocation && farm.City == npc.City) at = i;
        if (at < 0 || !InNeed(world, npc)) return false;
        var kitchen = world.FindWorkplace(new WorkplaceId(book.Kitchens[at].Workplace))!;
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        bool ate = false;
        // primeiro a refeição de quem não pôde vir (a criança pequena é quem menos aguenta), depois a própria
        if (home is { IsHomeless: false } && world.InventionOn && Housebound(world, npc, home, now) is > 0 and var waiting)
        {
            long unit = Math.Max(1, world.InventionRules!.UnitGramsOf(Food(world).Id));
            long room = Math.Max(0, Invention.PersonalCarry.RoomOf(world, npc).WeightG - world.Invention!.CarriedGrams(npc.Id.Value, world.InventionRules)) / unit;
            for (long k = Math.Min(room, waiting * (long)world.DearthRules!.Kitchen!.MealsForHousebound); k > 0 && Dish(world, book, at, kitchen); k--)
            {
                world.Invention.Carry(npc.Id.Value, Food(world).Id, 1);
                world.DearthMealsTakenHome++;
                ate = true;
            }
        }
        if (100 - npc.HungerAt(now) >= Invention.PersonalCarry.AppetiteDeficit && Dish(world, book, at, kitchen))
        {
            npc.SetHunger(Math.Max(npc.HungerAt(now), ObjectUse.ConsumeLevel(world, Food(world), LivingWorld.Domain.Objects.ObjectEffectTargets.Hunger)), now);
            world.RecordResourceConsumed(Food(world), 1);
            world.DearthMealsServed++;
            ate = true;
        }
        if (ate && home is not null && world.DearthRules!.Theft is not null) book.Remember(home.Id.Value, now);
        return ate;
    }

    /// <summary>Tira uma refeição do celeiro (o da cozinha, senão o de outra fazenda da cidade) e a conta no dia.</summary>
    private static bool Dish(WorldState world, DearthLedger book, int at, Workplace kitchen)
    {
        if (book.Kitchens[at].Served >= book.Kitchens[at].Budget) return false;
        if (world.FindCropAt(kitchen.Location) is not { } field || field.TakeBarn(1) == 0)
        {
            bool found = false;
            foreach (var other in world.Workplaces)
                if (other.City == kitchen.City && other.Id != kitchen.Id && world.FindCropAt(other.Location) is { } far && far.TakeBarn(1) == 1) { found = true; break; }
            if (!found) return false;
        }
        book.Kitchens[at] = book.Kitchens[at] with { Served = book.Kitchens[at].Served + 1 };
        return true;
    }

    /// <summary>As fazendas da cidade com comida da cozinha ainda por servir hoje, em ordem de id.</summary>
    internal static IEnumerable<Workplace> WithFoodOut(WorldState world, CityId city)
    {
        if (world.Dearth is not { Kitchens.Count: > 0 } book || !On(world)) yield break;
        foreach (var kitchen in book.Kitchens)
            if (kitchen.Served < kitchen.Budget && world.FindWorkplace(new WorkplaceId(kitchen.Workplace)) is { Closed: false } farm && farm.City == city)
                yield return farm;
    }

    /// <summary>Quanto falta servir hoje aqui (e o grão da cidade ainda cobre).</summary>
    internal static long FoodOut(WorldState world, Workplace farm)
    {
        if (world.Dearth is not { } book || book.IndexOf(farm.Id.Value) is not (>= 0 and var at)) return 0;
        long grain = 0;
        foreach (var w in world.Workplaces) if (w.City == farm.City && world.FindCropAt(w.Location) is { } field) grain += field.Barn;
        return Math.Min(grain, book.Kitchens[at].Budget - book.Kitchens[at].Served);
    }

    /// <summary>O ladrão leva comida da cozinha: sai da conta do dia, nunca do que está guardado até a colheita.</summary>
    internal static long Rob(WorldState world, Workplace farm, long units)
    {
        if (world.Dearth is not { } book || book.IndexOf(farm.Id.Value) is not (>= 0 and var at)) return 0;
        long taken = 0;
        while (taken < units && Dish(world, book, at, farm)) taken++;
        return taken;
    }

    /// <summary>A casa comeu do socorro há pouco (o furto contra ela é mais grave).</summary>
    internal static bool RelievedLately(WorldState world, Household? home, long now) =>
        home is not null && world.DearthRules?.Theft is { } rules && world.Dearth?.LastRelief(home.Id.Value) is >= 0 and var tick
        && now - tick <= rules.ReliefMemoryDays * (long)world.Calendar.HoursPerDay;
}
