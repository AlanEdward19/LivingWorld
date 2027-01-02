using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Works;

/// <summary>#205: de quem é a ferramenta que vai à mata (a despensa de uma casa ou o estoque de um local de trabalho) e onde se pega.</summary>
internal readonly record struct ToolPick(long Home, long Shop, CellCoord At, bool Detour, bool Buy);

/// <summary>#205: cortar na mata com ferramenta de verdade (<see cref="FellingRules"/>). Quem vai cortar leva uma: a da casa dele, a de quem
/// encomenda, a de um colega da obra, a do lugar onde trabalha, a de um amigo que a empreste, ou a comprada no ferreiro por quem encomenda;
/// passa para pegá-la antes de ir (não há duas mãos na mesma peça). Cada hora de corte a gasta; gasta de vez, sai do mundo, e quem encomenda a
/// repõe a quem emprestou. Sem nenhuma, corta <see cref="FellingRules.UntooledFactor"/> vezes mais devagar e o pedido entra no livro do ferreiro
/// (<c>ToolMechanic.OrderBook</c>). O tempo sai também da prática, do corpo, da espécie e do porte da árvore, e só há corte com luz.</summary>
internal static class Felling
{
    internal const long WornOut = 1_000_000;

    /// <summary>A ferramenta de corte do mundo: a da regra ou a da economia; nula sem a regra ou sem ferramenta na economia.</summary>
    public static int? ToolOf(WorldState world)
    {
        if (world.StreetRules.Felling is not { } rules) return null;
        if (rules.ToolResourceId is { } declared) return declared;
        int? best = null;
        foreach (var recipe in world.EconomyCatalog.Recipes.Values)
            if (recipe.Tool is { } tool && (best is null || tool.ResourceId < best)) best = tool.ResourceId;
        return best;
    }

    // ---------------------------------------------------------------- o tempo

    /// <summary>Quantas vezes o tempo de referência leva: ferramenta × prática ÷ corpo × madeira. 1 com a regra desligada ou num mundo sem ferramenta.</summary>
    public static double Factor(WorldState world, Npc npc, CellCoord tree, bool tooled)
    {
        if (world.StreetRules.Felling is not { } r || ToolOf(world) is null) return 1;
        return (tooled ? 1 : r.UntooledFactor) * SkillFactor(world, r, npc) * WoodFactor(world, r, tree) / Math.Max(0.25, BodyFactor(world, npc));
    }

    private static double SkillFactor(WorldState world, FellingRules r, Npc npc) =>
        world.StreetRules.WorkSkillId is { } skill ? 1 - r.SkillSpan * npc.Skills.Get(new SkillType(skill)) / 100.0 : 1;

    private static double BodyFactor(WorldState world, Npc npc) =>
        LivingWorld.Simulation.Behavior.Needs.BodyMechanic.WorkCapacityMultiplier(world, npc)
        * LivingWorld.Simulation.Extraordinary.Mechanics.AttributeMechanic.StrengthMultiplier(world, npc);

    /// <summary>A madeira da árvore: a dureza da espécie e, por unidade, menos derrubada quanto mais alta. Mata sem árvore do motor: a de referência.</summary>
    internal static double WoodFactor(WorldState world, FellingRules r, CellCoord cell)
    {
        if (PlayerNature.TreeAt(world, cell) is null) return 1;
        double hard = r.Hardness.TryGetValue(PlayerNature.SpeciesAt(cell).Id, out double h) ? h : r.ReferenceHardness;
        double hardness = 1 - r.HardnessShare + r.HardnessShare * hard / Math.Max(1, r.ReferenceHardness);
        double height = Math.Max(2, PlayerNature.HeightMeters(cell));
        return hardness * (1 - r.FellShare + r.FellShare * r.ReferenceHeightMeters / height);
    }

    /// <summary>As horas de uma carga desta árvore até a obra, para quem escolhe qual cortar: ir, cortar (com ferramenta e sem prática) e voltar.</summary>
    internal static double LoadHours(WorldState world, CellCoord site, CellCoord tree)
    {
        long units = Math.Max(1, Math.Min(world.StreetRules.BuildUnitsPerLoad, PlayerNature.Left(world, tree, world.CurrentDate.TotalMilliseconds)));
        double wood = world.StreetRules.Felling is { } r ? WoodFactor(world, r, tree) : 1;
        return (WorkHaul.CutHours(world, site, tree, units) * wood + StreetRoutes.CostOf(world, site, tree).Cost + StreetRoutes.CostOf(world, tree, site).Cost) / units;
    }

    /// <summary>Refaz as horas da viagem para a árvore, a pessoa e a ferramenta de agora.</summary>
    public static void Retime(WorldState world, BuildWork work, HaulTrip trip, Npc npc)
    {
        var tree = new CellCoord(trip.X, trip.Y);
        long hours = WorkHaul.CutHours(world, new CellCoord(work.X, work.Y), tree, trip.Units), begun = BegunPm(trip);
        trip.GatherHours = Math.Max(1, (long)Math.Ceiling(hours * Factor(world, npc, tree, HasTool(trip))));
        trip.GatherDone = HoursOf(trip, begun);
    }

    // O corte começado é uma parte do tronco, não um número de horas: quem o continua com outra ferramenta, prática ou corpo acha o mesmo tronco.

    private static long PerUnit(HaulTrip trip) => Math.Max(1, trip.GatherHours / Math.Max(1, trip.Units));

    private static long BegunPm(HaulTrip trip) => Math.Clamp(trip.GatherDone * 1000 / PerUnit(trip), 0, 999);

    /// <summary>As horas deste ritmo que já estão no tronco; sempre falta ao menos uma para a unidade sair.</summary>
    private static long HoursOf(HaulTrip trip, long pm) => Math.Min(PerUnit(trip) - 1, (pm * PerUnit(trip) + 999) / 1000);

    /// <summary>Quem larga a viagem deixa o tronco como está para quem vier depois.</summary>
    public static void LeaveCut(WorldState world, BuildWork work, HaulTrip trip)
    {
        if (trip.GatherDone <= 0 || trip.Stage != 0 || ToolOf(world) is null) return;
        work.CutBegun = Math.Max(work.CutBegun, BegunPm(trip));
        trip.GatherDone = 0;
    }

    /// <summary>Quem chega à mata continua o tronco começado, no ritmo dele.</summary>
    public static void TakeUpCut(BuildWork work, HaulTrip trip) => (trip.GatherDone, work.CutBegun) = (HoursOf(trip, work.CutBegun), 0);

    // ---------------------------------------------------------------- a luz

    /// <summary>Nascer e pôr do sol de hoje, em horas do dia do mundo.</summary>
    internal static (double Rise, double Set) Light(WorldState world)
    {
        double scale = world.Calendar.HoursPerDay / 24.0;
        if (world.Weather is { Day: >= 0 } w) return ((12 - w.DaylightMinutes / 120.0) * scale, (12 + w.DaylightMinutes / 120.0) * scale);
        return world.ActionCatalog.Rhythm is { } r ? (r.FallbackSunriseHour * scale, r.FallbackSunsetHour * scale) : (6 * scale, 18 * scale);
    }

    private static bool Daylight(WorldState world) => world.StreetRules.Felling is { Daylight: true } && ToolOf(world) is not null;

    /// <summary>Sair agora de <paramref name="from"/> para a mata ainda rende: chega com luz e corta ao menos uma hora antes de ter de voltar.</summary>
    public static bool WorthLeaving(WorldState world, CellCoord from, CellCoord wood, CellCoord site)
    {
        if (!Daylight(world)) return true;
        var (rise, set) = Light(world);
        double hour = world.CurrentDate.Hour;
        double there = StreetRoutes.CostOf(world, from, wood).Cost, back = StreetRoutes.CostOf(world, wood, site).Cost;
        return hour + there >= rise && hour + there + 1 + back <= set;
    }

    /// <summary>Na mata: ainda há luz para mais uma hora de corte e a volta.</summary>
    public static bool LightToCut(WorldState world, CellCoord wood, CellCoord site)
    {
        if (!Daylight(world)) return true;
        var (rise, set) = Light(world);
        double hour = world.CurrentDate.Hour;
        return hour >= Math.Floor(rise) && hour + StreetRoutes.CostOf(world, wood, site).Cost <= set;
    }

    /// <summary>Quanto mais cedo, em minutos, a jornada de quem vai à mata começa: a ida de casa até lá.</summary>
    public static int EarlyMinutes(WorldState world, Npc npc, CellCoord wood)
    {
        if (!Daylight(world)) return 0;
        var from = npc.Household is { } h && world.FindHousehold(h) is { } home ? home.Location : npc.CurrentLocation;
        return (int)Math.Ceiling(Math.Min(4, StreetRoutes.CostOf(world, from, wood).Cost) * 60);
    }

    // ---------------------------------------------------------------- a ferramenta

    public static bool HasTool(HaulTrip trip) => trip.ToolHome is not null || trip.ToolShop is not null;

    /// <summary>A ferramenta com que <paramref name="npc"/> pode ir: a dele, a de quem encomenda, a de um colega da obra, a do lugar onde
    /// trabalha, a de um amigo; por fim a que quem encomenda pode comprar. Nula sem nenhuma livre.</summary>
    public static ToolPick? Find(WorldState world, BuildWork work, Npc npc)
    {
        if (ToolOf(world) is not { } id) return null;
        var tool = new ResourceType(id);
        long orderer = WorkHaul.HomeOf(world, work);
        if (npc.Household is { } mine && HomeWithTool(world, mine.Value, tool) is { } own) return new(own.Id.Value, -1, own.Location, false, false);
        if (npc.ControllerId is not null) return null; // pedir emprestada ou comprar é escolha de quem conduz
        if (HomeWithTool(world, orderer, tool) is { } theirs) return new(orderer, -1, theirs.Location, true, false);
        foreach (var list in (ReadOnlySpan<List<long>>)[work.Crew, work.Helpers])
            foreach (long mate in list)
                if (world.FindNpc(new NpcId(mate)) is { IsAlive: true, Household: { } mh } && !Played(world, mh) && HomeWithTool(world, mh.Value, tool) is { } lent)
                    return new(lent.Id.Value, -1, lent.Location, true, false);
        if (npc.Employer is { } job && ShopWithTool(world, job.Value, tool) is { } place
            && !place.Prices.ContainsKey(tool)) // a do estoque de quem a vende compra-se
            return new(-1, job.Value, place.Location, true, false);
        if (FriendWithTool(world, npc, tool) is { } friend) return new(friend.Id.Value, -1, friend.Location, true, false);
        // a obra da cidade não tem despensa: a peça que o tesouro compra fica na casa de quem corta por ela
        long keeper = world.FindHousehold(new HouseholdId(orderer)) is { IsEmpty: false } ? orderer : npc.Household?.Value ?? -1;
        return keeper >= 0 && Shop(world, work, tool) is { } shop ? new(keeper, shop.Id.Value, shop.Location, true, true) : null;
    }

    /// <summary>A casa se tem uma peça livre (fora das que já estão na mão de alguém; a que já está com <paramref name="asks"/> serve a ele).</summary>
    internal static Household? HomeWithTool(WorldState world, long home, ResourceType tool, long asks = -1) =>
        world.FindHousehold(new HouseholdId(home)) is { IsEmpty: false } h && h.Stock.GetValueOrDefault(tool) > InUse(world, home, -1, asks) ? h : null;

    /// <summary>Mora ali alguém de um jogador: a ferramenta da casa não sai emprestada sem ele dizer. A família dele a usa, e a obra que a casa
    /// encomendou também.</summary>
    private static bool Played(WorldState world, HouseholdId id)
    {
        if (world.FindHousehold(id) is not { } home) return false;
        foreach (var member in home.Members)
            if (world.FindNpc(member) is { IsAlive: true } npc && (npc.ControllerId is not null || npc.PlayerCharacterOf is not null)) return true;
        return false;
    }

    /// <summary>A viagem está com a peça? A de um morador, desde que sai; a de um corpo conduzido, só enquanto ele está na árvore: pelo caminho ele pode
    /// ter ido fazer outra coisa.</summary>
    private static bool Holds(WorldState world, HaulTrip trip) =>
        world.FindNpc(new NpcId(trip.Npc)) is not { ControllerId: not null } led || led.CurrentLocation == new CellCoord(trip.X, trip.Y);

    /// <summary>O local aberto se tem uma peça livre (a que já está com <paramref name="asks"/> serve a ele).</summary>
    private static LivingWorld.Domain.Economy.Workplace? ShopWithTool(WorldState world, long shop, ResourceType tool, long asks = -1) =>
        world.FindWorkplace(new WorkplaceId(shop)) is { Closed: false } place && place.Stock.GetValueOrDefault(tool) > InUse(world, -1, shop, asks) ? place : null;

    /// <summary>A peça com que esta viagem conta já não é dela: foi levada, está toda com outros, ou a casa ou o local acabou.</summary>
    internal static bool Taken(WorldState world, HaulTrip trip)
    {
        if (trip.ToolBuy || ToolOf(world) is not { } id) return false;
        var tool = new ResourceType(id);
        return (trip.ToolHome is { } home && HomeWithTool(world, home, tool, trip.Npc) is null)
            || (trip.ToolShop is { } shop && ShopWithTool(world, shop, tool, trip.Npc) is null);
    }

    /// <summary>Quantas ferramentas da casa (ou do local) já estão com alguém na mata: quem corta para uma obra e o corpo conduzido que corta para si.</summary>
    private static int InUse(WorldState world, long home, long shop, long asks = -1)
    {
        int used = 0;
        foreach (var work in world.Ground!.Builds)
            foreach (var trip in work.Hauls)
                if (trip.Npc != asks && ((home >= 0 && trip.ToolHome == home) || (shop >= 0 && trip.ToolShop == shop)) && Holds(world, trip)) used++;
        if (home >= 0 && world.FindHousehold(new HouseholdId(home)) is { } house) // o jogador só leva a da própria casa
            foreach (var id in house.Members)
                if (world.FindNpc(id) is { IsAlive: true, BodyTask: { Action: PlayerTasks.Gather, ToolHome: { } held } } && held == home) used++;
        return used;
    }

    /// <summary>A casa de um amigo (afeto a partir do mutirão, na cidade) que tem uma livre: o de maior afeto, empate pelo id.</summary>
    private static Household? FriendWithTool(WorldState world, Npc npc, ResourceType tool)
    {
        var targets = world.RelationshipTargetsOf(npc.Id);
        if (world.RelationshipsFrom(npc.Id) is not { } relations) return null;
        Household? best = null;
        double most = world.StreetRules.MutiraoAffection;
        for (int i = 0; i < targets.Count; i++)
        {
            if (relations[i].Affection < most || (best is not null && relations[i].Affection <= most)) continue;
            if (world.FindNpc(targets[i]) is not { IsAlive: true, Household: { } h } friend || friend.City != npc.City) continue;
            if (!Played(world, h) && HomeWithTool(world, h.Value, tool) is { } home) (best, most) = (home, relations[i].Affection);
        }
        return best;
    }

    /// <summary>Quem vende a ferramenta na cidade, o mais barato que quem encomenda pode pagar.</summary>
    private static LivingWorld.Domain.Economy.Workplace? Shop(WorldState world, BuildWork work, ResourceType tool)
    {
        LivingWorld.Domain.Economy.Workplace? best = null;
        long price = 0;
        foreach (var w in world.Workplaces)
        {
            if (w.City.Value != work.City || w.Closed || w.Stock.GetValueOrDefault(tool) < 1 || !w.Prices.TryGetValue(tool, out long p) || p <= 0) continue;
            if (best is null || p < price || (p == price && w.Id.Value < best.Id.Value)) (best, price) = (w, p);
        }
        return best is not null && WorkMaterial.CanPay(world, work, price) ? best : null;
    }

    /// <summary>Dá a ferramenta à viagem que vai cortar: já na mão (a da casa dele), por pegar no caminho, ou nenhuma (o pedido fica). A que se
    /// compra passa sempre por <see cref="Collect"/>, que a paga, mesmo de quem já está na loja.</summary>
    public static void Equip(WorldState world, BuildWork work, HaulTrip trip, Npc npc)
    {
        trip.ToolHome = trip.ToolShop = null;
        trip.ToolX = trip.ToolY = null;
        trip.ToolBuy = false;
        if (ToolOf(world) is null) return;
        var pick = Find(world, work, npc);
        work.ToolShort = pick is null;
        if (pick is { } p)
        {
            if (p.Home >= 0) trip.ToolHome = p.Home;
            if (p.Shop >= 0) trip.ToolShop = p.Shop;
            trip.ToolBuy = p.Buy;
            if (p.Buy || (p.Detour && npc.CurrentLocation != p.At)) (trip.ToolX, trip.ToolY) = (p.At.X, p.At.Y);
        }
        Retime(world, work, trip, npc);
    }

    /// <summary>Indo pegar a ferramenta: chegou? A emprestada vai com ele; a comprada é paga por quem encomenda e passa a ser da casa. Falso
    /// enquanto não chega.</summary>
    public static bool Collect(WorldState world, TickContext ctx, LivingWorld.Domain.Cities.City city, BuildWork work, HaulTrip trip, Npc npc)
    {
        if (trip.ToolX is { } x && trip.ToolY is { } y && npc.CurrentLocation != new CellCoord(x, y)) return false;
        trip.ToolX = trip.ToolY = null;
        trip.Started = ctx.CurrentTick;
        if (!trip.ToolBuy) return true;
        trip.ToolBuy = false;
        var tool = new ResourceType(ToolOf(world)!.Value);
        long home = trip.ToolHome ?? -1;
        var shop = trip.ToolShop is { } s ? world.FindWorkplace(new WorkplaceId(s)) : null;
        trip.ToolShop = null;
        trip.ToolHome = null;
        if (shop is { Closed: false } && shop.Stock.GetValueOrDefault(tool) > 0 && shop.Prices.TryGetValue(tool, out long price) && price > 0
            && world.FindHousehold(new HouseholdId(home)) is { } house && WorkMaterial.Pay(world, ctx, city, work, price))
        {
            shop.Withdraw(tool, 1);
            shop.CreditTreasury(new Money(price));
            house.Deposit(tool, 1);
            work.Spent += price;
            trip.ToolHome = home;
        }
        else work.ToolShort = true; // outro a levou antes: corta sem ela e o pedido fica no livro
        Retime(world, work, trip, npc);
        return true;
    }

    /// <summary>Uma hora de corte: quem corta aprende e a ferramenta se gasta; a gasta de vez sai do mundo e a viagem procura outra.</summary>
    public static void Hour(WorldState world, TickContext ctx, LivingWorld.Domain.Cities.City city, BuildWork work, HaulTrip trip, Npc npc)
    {
        if (ToolOf(world) is null) return;
        Practice(world, npc, 1);
        if (Taken(world, trip)) Equip(world, work, trip, npc); // furtada, ou o local fechou: procura outra, ou segue sem
        if (trip.ToolX is not null || !HasTool(trip) || !Wear(world, trip.ToolHome ?? -1, trip.ToolShop ?? -1, 1)) return;
        if (trip.ToolHome is { } lender && lender != WorkHaul.HomeOf(world, work)) Replace(world, ctx, city, work, lender);
        Equip(world, work, trip, npc);
    }

    /// <summary>Gasta <paramref name="hours"/> horas de corte da ferramenta da casa (ou do local); verdadeiro quando uma acabou de vez.</summary>
    internal static bool Wear(WorldState world, long home, long shop, double hours)
    {
        if (world.StreetRules.Felling is not { } rules || ToolOf(world) is not { } id) return false;
        double yearly = 0;
        foreach (var recipe in world.EconomyCatalog.Recipes.Values)
            if (recipe.Tool is { } use && use.ResourceId == id) yearly = Math.Max(yearly, use.WearPerWorkerYear);
        double workHours = (double)world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear * Math.Max(1, world.StreetRules.CrewHoursPerDay);
        long wear = (long)Math.Round(WornOut * yearly / workHours * rules.WearScale * hours);
        if (wear <= 0) return false;
        long key = home >= 0 ? home : -shop - 1;
        var ledger = world.Ground!.ToolWear ??= [];
        int at = ledger.FindIndex(r => r[0] == key);
        long total = (at < 0 ? 0 : ledger[at][1]) + wear;
        bool worn = total >= WornOut;
        if (worn) total -= WornOut;
        if (at < 0) ledger.RemoveAll(r => r[0] >= 0 && world.FindHousehold(new HouseholdId(r[0])) is null or { IsEmpty: true }); // a casa que acabou não gasta mais nada
        if (at < 0) { ledger.Add([key, total]); ledger.Sort((a, b) => a[0].CompareTo(b[0])); }
        else ledger[at][1] = total;
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
        if (!worn) return false;
        var tool = new ResourceType(id);
        bool gone = home >= 0 ? world.FindHousehold(new HouseholdId(home))?.Withdraw(tool, 1).IsSuccess == true
            : world.FindWorkplace(new WorkplaceId(shop))?.Withdraw(tool, 1).IsSuccess == true;
        if (gone) world.RecordResourceConsumed(tool, 1);
        return gone;
    }

    /// <summary>A emprestada acabou na obra: quem encomenda paga outra a quem emprestou, pelo preço de quem vende na cidade (sem poder, fica devendo o favor).</summary>
    private static void Replace(WorldState world, TickContext ctx, LivingWorld.Domain.Cities.City city, BuildWork work, long lender)
    {
        var tool = new ResourceType(ToolOf(world)!.Value);
        long price = 0;
        foreach (var w in world.Workplaces)
            if (w.City == city.Id && !w.Closed && w.Prices.TryGetValue(tool, out long p) && p > 0 && (price == 0 || p < price)) price = p;
        if (price <= 0 || world.FindHousehold(new HouseholdId(lender)) is not { } home) return;
        foreach (var id in home.Members.OrderBy(m => m.Value))
            if (world.FindNpc(id) is { IsAlive: true } owner)
            {
                if (WorkMaterial.Pay(world, ctx, city, work, price)) { owner.CreditWallet(new Money(price)); work.Spent += price; }
                return;
            }
    }

    /// <summary>Encomendas de ferramenta de quem corta sem ela na cidade: uma por obra que a procurou e não achou.</summary>
    public static long Orders(WorldState world, CityId city, int resourceId)
    {
        if (world.Ground is not { Builds.Count: > 0 } ground || world.StreetRules.Felling is null || ToolOf(world) != resourceId) return 0;
        long orders = 0;
        foreach (var work in ground.Builds)
            if (work.ToolShort && work.City == city.Value) orders++;
        return orders;
    }

    // ---------------------------------------------------------------- a prática de obra

    /// <summary>#169: a prática de quem levanta parede: rende até <c>WorkSkillGain</c> a mais no mestre.</summary>
    public static double BuildFactor(WorldState world, Npc npc) =>
        world.StreetRules is { WorkSkillId: { } id, WorkSkillGain: { } gain } ? 1 + gain * npc.Skills.Get(new SkillType(id)) / 100.0 : 1;

    public static void Practice(WorldState world, Npc npc, double hours)
    {
        if (world.StreetRules is { WorkSkillId: { } id, WorkSkillPerHour: { } rate } && rate > 0 && hours > 0)
            npc.GainSkill(new SkillType(id), rate * hours, 100);
    }
}
