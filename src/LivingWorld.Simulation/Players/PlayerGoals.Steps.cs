using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>O próximo passo de cada meta: a oferta que já está ao alcance (interagir), senão o lugar real mais perto onde ela estará
/// (andar até lá), senão a ação que o corpo pede (<c>act</c>). Tudo vem do estado do mundo; nada é escolhido ao acaso.</summary>
public static partial class PlayerGoals
{
    /// <summary>O corpo e o que o cerca, calculado uma vez por consulta (as ofertas só quando um passo as pede).</summary>
    private sealed class Scene
    {
        public Scene(WorldState world, Npc npc)
        {
            World = world;
            Npc = npc;
            Pose = PlayerGround.PoseOf(world, npc);
            Household = npc.Household is { } h ? world.FindHousehold(h) : null;
            Workplace = npc.Employer is { } e ? world.FindWorkplace(e) : null;
        }

        public WorldState World { get; }
        public Npc Npc { get; }
        public CellCoord Pose { get; }
        public Household? Household { get; }

        /// <summary>A casa para onde mandar o jogador ir: nula enquanto quem possui não sabe onde o corpo mora (#209).</summary>
        public Household? KnownHome => PossessorLore.HomeUnknown(World, Npc) ? null : Household;
        public Workplace? Workplace { get; }
        private IReadOnlyList<InteractionOffer>? _offers;
        public IReadOnlyList<InteractionOffer> Offers => _offers ??= PlayerInteractions.Offers(World, Npc);
    }

    private static int Distance(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private static GoalStep Go(Scene c, string label, CellCoord to) =>
        new("go", "", 0, "", label, to.X, to.Y, Distance(c.Pose, to), Here: false);

    private static GoalStep Act(Scene c, ActionType action, string label) =>
        new("act", "", 0, action.ToString(), label, c.Pose.X, c.Pose.Y, 0, Here: true);

    private static GoalStep Use(Scene c, InteractionOffer offer, string verb, string label, int? resourceId = null) =>
        new("interact", offer.Kind, offer.Id, verb, label, offer.X, offer.Y, Distance(c.Pose, new CellCoord(offer.X, offer.Y)), Here: true, resourceId);

    private static InteractionOffer? Offered(Scene c, string kind, string verb, Func<InteractionOffer, bool>? where = null) =>
        c.Offers.FirstOrDefault(o => o.Kind == kind && o.Verbs.Contains(verb) && (where?.Invoke(o) ?? true));

    /// <summary>#1065: sem teto: quem está na rua com ele, que a decisão é dele, e o que dá para fazer agora (a casa vazia, a encomenda ou o dinheiro que falta).</summary>
    private static PlayerGoal Homeless(Scene c)
    {
        var (world, npc) = (c.World, c.Npc);
        var others = c.Household?.Members.Where(m => m != npc.Id).OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive)
            .Select(n => PossessorLore.NameFor(world, npc, n)).ToList() ?? [];
        string who = others.Count == 0 ? "Você está sem teto" : $"Você está sem teto com {(others.Count == 1 ? others[0] : $"{string.Join(", ", others.Take(others.Count - 1))} e {others[^1]}")}. A família espera a sua decisão";
        var life = LifeRequests.ForSelf(world, npc);
        var vacant = life.Where(u => u.Id.StartsWith("occupy:", StringComparison.Ordinal)).ToList();
        if (vacant.Count > 0)
            return new PlayerGoal("home.homeless", $"{who}: há {(vacant.Count == 1 ? "uma casa vazia" : $"{vacant.Count} casas vazias")} para ocupar", 70, new GoalStep("interact", LifeRequests.Kind, LifeRequests.Self, vacant[0].Id, vacant[0].Name, c.Pose.X, c.Pose.Y, 0, Here: true));
        if (life.Find(u => u.Id.StartsWith(LodgingRequests.RoomVerb + ":", StringComparison.Ordinal)) is { } room)
            return new PlayerGoal("home.homeless", $"{who}: esta pensão tem vaga", 70, new GoalStep("interact", LifeRequests.Kind, LifeRequests.Self, room.Id, room.Name, c.Pose.X, c.Pose.Y, 0, Here: true));
        if (LodgingRequests.Nearest(world, npc) is { } inn) // #941
            return new PlayerGoal("home.homeless", $"{who}: há pensão com vaga por {inn.Rent} moedas por mês", 70, Go(c, "Pensão com vaga", inn.Door));
        if (life.Find(u => u.Id == "house-price") is { } price)
            return new PlayerGoal("home.homeless", $"{who}: não há casa vazia, mas dá para encomendar uma", 70, new GoalStep("interact", LifeRequests.Kind, LifeRequests.Self, price.Id, price.Name, c.Pose.X, c.Pose.Y, 0, Here: true));
        return new PlayerGoal("home.homeless", who, 70, WorkStep(c));
    }

    private static GoalStep? FoodStep(Scene c)
    {
        var (world, npc) = (c.World, c.Npc);
        int food = world.EconomyRules.FoodResourceId;
        if (LivingWorld.Simulation.Invention.Hands.Of(world, npc) is { Quantity: > 0 } hands && hands.ResourceId == food) return Act(c, ActionType.Eat, "Comer o que você carrega");
        if (Offered(c, "stock", "take", o => o.Resources.Any(r => r.ResourceId == food && r.Quantity > 0)) is { } pantry)
            return Use(c, pantry, "take", "Pegar comida na despensa", food);
        if (Offered(c, PlayerInteractions.EateryKind, "eat") is { } counter) return Use(c, counter, "eat", counter.Uses![0].Name);
        long wallet = npc.Wallet.Amount, now = world.CurrentDate.TotalMilliseconds;
        bool CanBuy(InteractionOffer o) => o.Resources.Any(r => r.ResourceId == food && r.Quantity > 0 && r.Price <= wallet);
        if (Offered(c, "stall", "buy", CanBuy) is { } stall) return Use(c, stall, "buy", "Comprar comida na banca", food);

        // #1505: come-se no lugar mais perto que serve agora. A despensa, que é de graça, compensa quando fica a até o dobro do caminho ou quando a refeição leva mais de um quarto da carteira
        var pantryAt = c.KnownHome is { } home && home.Stock.GetValueOrDefault(new ResourceType(food)) > 0
            ? LivingWorld.Simulation.Objects.HomeStorage.Of(world, home)?.Cell ?? home.Location : (CellCoord?)null;
        var near = world.Workplaces.Select(p => (Shop: p, Serves: LivingWorld.Simulation.Objects.MealsOut.ServesNow(world, npc, p))).Where(p => p.Serves is not null && (p.Shop.City == npc.City || Distance(c.Pose, p.Shop.Location) <= AwayCells))
            .OrderBy(p => Distance(c.Pose, p.Shop.Location)).ThenBy(p => p.Shop.Id.Value).FirstOrDefault();
        if (near.Serves is var (_, price) && (pantryAt is not { } at || Distance(c.Pose, at) > 2 * Math.Max(NearCells, Distance(c.Pose, near.Shop.Location)) && price * 4 <= wallet)
            && (pantryAt is not null || Stall() is not { } market || Distance(c.Pose, market.Location) > Distance(c.Pose, near.Shop.Location)))
            return Go(c, LivingWorld.Simulation.Objects.Groceries.PlaceName(world, near.Shop), near.Shop.Location);
        if (pantryAt is { } shelf) return Go(c, "Despensa de casa", shelf);
        if (Stall() is { } seller) return Go(c, "Banca com comida", seller.Location);
        return c.KnownHome is { } h ? Go(c, "Casa", h.Location) : Act(c, ActionType.Eat, "Comer");

        Workplace? Stall() => world.Workplaces.Where(p => p.City == npc.City && !p.Closed && p.Prices.GetValueOrDefault(new ResourceType(food)) is > 0 and var unit
                && unit <= wallet && p.Stock.GetValueOrDefault(new ResourceType(food)) > 0 && LivingWorld.Simulation.Objects.Groceries.HasStallNow(world, p) // #349: a feira fechada e o supermercado fora do mapa não têm banca
                && (LivingWorld.Simulation.Careers.CareerWork.CatalogOf(world) is not { } careers || LivingWorld.Simulation.Careers.CareerWork.PlaceIsOpen(world, careers, p.LocationType.Id, now)))
            .OrderBy(p => Distance(c.Pose, p.Location)).ThenBy(p => p.Id.Value).FirstOrDefault();
    }

    /// <summary>Até o dobro disto, em células, a despensa de casa está sempre perto.</summary>
    private const int NearCells = 20;

    /// <summary>De outra cidade, só o lugar de comer a que se vai andando: a seta não manda ninguém viajar por um almoço.</summary>
    private const int AwayCells = 120;

    /// <summary>Radius (células) em que a consulta procura água ao redor do corpo.</summary>
    private const int WaterRadius = 20;

    private static GoalStep? WaterStep(Scene c)
    {
        if (Offered(c, "water", "drink") is { } spring) return Use(c, spring, "drink", "Beber na fonte");
        CellCoord? best = null;
        int bestDistance = int.MaxValue;
        for (int dy = -WaterRadius; dy <= WaterRadius; dy++)
            for (int dx = -WaterRadius; dx <= WaterRadius; dx++)
            {
                var cell = new CellCoord(c.Pose.X + dx, c.Pose.Y + dy);
                int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                if (d >= bestDistance || !c.World.Map.TryGetCell(cell, out var water) || !c.World.Map.IsFresh(water)) continue;
                (best, bestDistance) = (cell, d);
            }
        if (best is { } found) return Go(c, "Fonte de água", found);
        return c.KnownHome is { } home ? Go(c, "Casa", home.Location) : Act(c, ActionType.Eat, "Beber e comer");
    }

    private static GoalStep? SleepStep(Scene c)
    {
        if (Offered(c, "bed", "sleep") is { } bed) return Use(c, bed, "sleep", "Dormir na sua cama");
        if (c.KnownHome is { IsHomeless: false } home)
            return Go(c, home.LostHome ? "Seu abrigo" : "Sua cama", c.World.BedOf(home.Id)?.Location ?? home.Location);
        return Act(c, ActionType.Sleep, "Dormir onde der");
    }

    /// <summary>Falar com <paramref name="who"/> (ou, sem alvo, com quem estiver mais perto, a casa primeiro): a conversa se pede a quem
    /// está ao alcance; fora dele, o passo é chegar perto.</summary>
    private static GoalStep? TalkStep(Scene c, Npc? who)
    {
        var (world, npc) = (c.World, c.Npc);
        if (Offered(c, "person", "talk", o => who is null || o.Id == who.Id.Value) is { } near)
            return Use(c, near, "talk", who is null ? $"Conversar com {near.Label}" : $"Ficar com {near.Label}");
        var target = who ?? FamilyOf(c).Concat(world.AliveNpcIndex.Alive.Where(o => o.City == npc.City && o.Id != npc.Id))
            .OrderBy(o => Distance(c.Pose, PlayerGround.PoseOf(world, o))).ThenBy(o => o.Id.Value).FirstOrDefault();
        return target is null ? null : Go(c, PossessorLore.NameFor(world, npc, target), PlayerGround.PoseOf(world, target));
    }

    /// <summary>#1444: cada promessa de pé, com o passo até a pessoa: à vista, ela; mais longe, a casa dela, que é o que se sabe.</summary>
    private static void FavorGoals(List<PlayerGoal> goals, Scene c)
    {
        var (world, npc) = (c.World, c.Npc);
        foreach (var (favor, rule, from, partner) in Favors.FavorsView.Promised(world, npc))
        {
            string name = PossessorLore.NameFor(world, npc, partner), verb = $"{Favors.FavorBook.Kind}:{favor.Id}";
            var at = PlayerGround.PoseOf(world, partner);
            GoalStep? step = Offered(c, LifeRequests.Kind, verb, o => o.Id == partner.Id.Value) is { } here ? Use(c, here, verb, rule.Act)
                : Distance(c.Pose, at) <= Favors.FavorBook.Rules.SightCells ? Go(c, name, at)
                : partner.Household is { } h && world.FindHousehold(h) is { } home ? Go(c, $"Casa de {name}", home.Location) : null;
            goals.Add(new PlayerGoal(Favors.FavorsView.GoalOf(favor), $"{PossessorLore.NameFor(world, npc, from)} espera a sua ajuda: {rule.Name.ToLowerInvariant()}", 60, step));
        }
    }

    private static GoalStep? WorkStep(Scene c)
    {
        var (world, npc) = (c.World, c.Npc);
        if (c.Workplace is not { } w)
        {
            var open = world.Workplaces.Where(p => p.City == npc.City && !p.Closed && p.Employees.Count < p.MaxVacancies)
                .OrderBy(p => Distance(c.Pose, p.Location)).ThenBy(p => p.Id.Value).FirstOrDefault();
            return open is null ? null : Go(c, "Vaga de trabalho", open.Location);
        }
        var work = c.Offers.FirstOrDefault(o => o.Id == w.Id.Value && o.Kind is "workshop" or "field" && o.Verbs.Contains("work"));
        if (work is not null) return Use(c, work, "work", "Trabalhar");
        if (npc.CurrentLocation == w.Location) return Act(c, ActionType.Work, "Trabalhar");
        return Go(c, "Seu posto de trabalho", w.Location);
    }
}
