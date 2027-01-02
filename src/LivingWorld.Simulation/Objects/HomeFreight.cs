using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#265: o móvel pago não aparece em casa: fica reservado no estoque da loja em nome da casa e vem de verdade (<see cref="Parcel"/>). Três jeitos, todos em dado (<c>Home.haul</c>):
/// <b>nas mãos</b> (<c>fetch</c>: o corpo anda da loja até a casa com a carga, mais devagar; só o que cabe nas mãos, ou nas de duas pessoas, <c>fetchhelp</c>), <b>de carro</b> (<c>load</c> no
/// porta-malas, <c>drive:shop|home</c> pelo corpo que dirige (<c>drive:repair</c> manda consertar o batido), <c>unload</c> em casa) ou <b>entrega</b> (<c>deliver</c>: um empregado da loja leva até a porta num trajeto real, a partir do
/// próximo horário de entrega). Em casa o móvel vai para o depósito (<c>drop</c>, <c>unload</c> ou a chegada do entregador) e de lá o jogador o põe no lugar (<c>place</c>) ou guarda de volta
/// (<c>stash</c>). Moeda só muda de mão; nada nasce nem se teletransporta.</summary>
public static class HomeFreight
{
    /// <summary>O <c>Action</c> do <see cref="BodyTask"/> de quem dirige o carro da casa.</summary>
    public const string DriveAction = "haul-drive";

    private const long MinuteMs = 60_000;
    private const long GiveUpMs = 90_000;

    public static HomeHaul? HaulOf(WorldState world) => world.ObjectCatalog?.Home?.Haul;

    // ---------------- o que é pago e onde está ----------------

    public static Parcel? Find(Building building, int seq) => building.Edit?.Parcels.FirstOrDefault(p => p.Seq == seq);

    public static string Name(ObjectCatalog catalog, string id) => catalog.Find(id)?.Name ?? id;

    internal static void Update(WorldState world, Building building, Parcel old, Parcel updated)
    {
        var list = building.Edit!.Parcels;
        list[list.IndexOf(old)] = updated;
        Touched(world, building);
    }

    internal static void Touched(WorldState world, Building building)
    {
        building.Edit!.Touch();
        world.TouchBuildings();
    }

    /// <summary>Compra: o móvel pago entra reservado na loja (ou direto no depósito num cenário sem <c>haul</c>).</summary>
    internal static void Reserve(WorldState world, Building building, string objectId, int variation, long paid, long readyAtMs)
    {
        var edit = building.Edit!;
        edit.Parcels.Add(new Parcel(edit.NextParcel++, objectId, variation, paid, HaulOf(world) is null ? "depot" : "shop", readyAtMs));
    }

    // ---------------- lugares ----------------

    private static int Cheb(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    public static int ReachCells(WorldState world, HomeHaul haul) => Math.Max(1, (int)Math.Ceiling(haul.ReachM / Math.Max(0.1, world.Players.CellM)));

    internal static bool Free(WorldState world, CellCoord cell) => world.Map.TryGetCell(cell, out _) && !BuildingGroundIndex.Covered(world, cell);

    /// <summary>A soleira do prédio (fora, à frente da porta) e o ponto de parada do carro: o mais perto da frente onde a pegada do carro cabe na rua (<see cref="ParkFor"/>).</summary>
    public static (CellCoord Front, CellCoord Park)? FrontOf(WorldState world, Building building)
    {
        if (PlayerGround.DoorOf(building) is not { } door) return null;
        return (door.Doorstep, CarBays.For(world, building)?.At ?? FrontParkFor(world, door.Doorstep, (door.Doorstep.X - door.Door.X, door.Doorstep.Y - door.Door.Y), building)); // #1418: no meio-fio
    }

    /// <summary>O ponto de parada em frente à porta, para onde não há rua por perto (<see cref="CarBays"/>).</summary>
    internal static CellCoord FrontParkFor(WorldState world, CellCoord step, (int X, int Y) outward, Building? home = null) => ParkFor(world, step, outward, new CellCoord(step.X + outward.X, step.Y + outward.Y), home);

    /// <summary>#279 (P2.7): onde o carro para. A rua tem células de <c>CellM</c> metros e o carro tem <c>sizeM</c> (comprimento × largura): ele fica paralelo à calçada (o comprimento perpendicular à saída da porta) e cobre
    /// as células que ao menos <c>ParkMinOverlap</c> dele toca. O motor procura, da célula em frente à porta para fora (em ordem estável, até <c>ParkSearchCells</c>), a primeira em que toda a pegada é chão livre (nunca a soleira);
    /// o cliente só desenha o carro ali. Sem carro no dado ou sem vaga que caiba, vale a regra de antes (uma célula adiante, se livre).</summary>
    private static CellCoord ParkFor(WorldState world, CellCoord front, (int X, int Y) outward, CellCoord first, Building? home)
    {
        if (HaulOf(world) is not { } haul || Vehicles.Of(haul, home) is not { SizeM: { Count: >= 2 } size } || haul.ParkSearchCells <= 0) return Free(world, first) ? first : front;
        double cell = Math.Max(0.1, world.Players.CellM);
        int along = Spill(size[0] / cell, haul.ParkMinOverlap), across = Spill(size[1] / cell, haul.ParkMinOverlap);
        var axis = FacadeAxis(outward); // paralelo à fachada
        for (int d = 0; d <= 2 * haul.ParkSearchCells; d++)
            for (int ox = -d; ox <= d; ox++)
            {
                int rest = d - Math.Abs(ox);
                for (int k = 0; k < (rest == 0 ? 1 : 2); k++) // sem alocar a lista de deslocamentos a cada chamada (FrontOf roda também na view)
                {
                    var c = new CellCoord(first.X + ox, first.Y + (k == 0 ? -rest : rest));
                    if (c != front && Cheb(c, first) <= haul.ParkSearchCells && Fits(world, c, front, axis, outward, along, across)) return c;
                }
            }

        return Free(world, first) ? first : front;
    }

    /// <summary>#279: as células que o carro estacionado na frente de <paramref name="building"/> cobre (a pegada de <see cref="ParkFor"/>), ou nulo sem porta ou sem carro com tamanho no dado.</summary>
    internal static IReadOnlyList<CellCoord>? ParkCells(WorldState world, Building building) =>
        FrontOf(world, building) is { } front ? ParkCells(world, building, front) : null;

    /// <summary>A mesma pegada, com a frente do prédio já calculada (a view a calcula uma vez só).</summary>
    internal static IReadOnlyList<CellCoord>? ParkCells(WorldState world, Building building, (CellCoord Front, CellCoord Park) front)
    {
        if (PlayerGround.DoorOf(building) is not { } door || HaulOf(world) is not { } haul || VehicleOf(haul) is not { SizeM: { Count: >= 2 } }) return null;
        if (CarBays.For(world, building) is { } bay) return Covered(world, bay.At, bay.Axis, (bay.Axis.Y, bay.Axis.X), building);
        (int X, int Y) outward = (door.Doorstep.X - door.Door.X, door.Doorstep.Y - door.Door.Y);
        return Covered(world, front.Park, FacadeAxis(outward), outward, building);
    }

    /// <summary>#1361: as células que o carro parado em <paramref name="at"/> cobre, com o comprimento em <paramref name="axis"/> e a largura em <paramref name="side"/>, no tamanho do veículo de <paramref name="home"/> (#1426); vazio sem carro com tamanho no dado.</summary>
    internal static IReadOnlyList<CellCoord> Covered(WorldState world, CellCoord at, (int X, int Y) axis, (int X, int Y) side, Building? home = null)
    {
        if (HaulOf(world) is not { } haul || Vehicles.Of(haul, home) is not { SizeM: { Count: >= 2 } size }) return [];
        double cell = Math.Max(0.1, world.Players.CellM);
        int along = Spill(size[0] / cell, haul.ParkMinOverlap), across = Spill(size[1] / cell, haul.ParkMinOverlap);
        var cells = new List<CellCoord>();
        for (int i = -along; i <= along; i++)
            for (int j = -across; j <= across; j++)
                cells.Add(new CellCoord(at.X + axis.X * i + side.X * j, at.Y + axis.Y * i + side.Y * j));
        return cells;
    }

    /// <summary>#279: o prédio (a casa ou a loja) cuja vaga é a mais perto do carro parado em <paramref name="spot"/> (a mesma regra de <see cref="ParkFor"/>); nulo sem porta.</summary>
    internal static (Building Building, (CellCoord Front, CellCoord Park) Front)? ParkedAt(CellCoord spot, Building home, (CellCoord Front, CellCoord Park)? homeFront, Building? shop, (CellCoord Front, CellCoord Park)? shopFront)
    {
        (Building, (CellCoord, CellCoord))? best = null;
        int bestD = int.MaxValue;
        for (int i = 0; i < 2; i++)
        {
            var (b, front) = i == 0 ? (home, homeFront) : (shop, shopFront);
            if (b is null || front is not { } f) continue;
            int d = Cheb(spot, f.Park);
            if (d < bestD) (best, bestD) = ((b, f), d);
        }

        return best;
    }

    /// <summary>#1418: o eixo do comprimento do carro na vaga de <paramref name="building"/>: o da rua (<see cref="CarBays"/>), ou paralelo à fachada. O cliente só o desenha.</summary>
    internal static (int X, int Y) HeadingAt(WorldState world, Building building) => CarBays.For(world, building)?.Axis ?? HeadingAt(building);

    /// <summary>#279: o do carro que alguém deixou fora da vaga: o que ficou guardado com ele; sem isso, paralelo à fachada da casa.</summary>
    internal static (int X, int Y) HeadingAt(Building building) =>
        building.Edit?.Car is { AcrossY: { } across } ? across ? (0, 1) : (1, 0) :
        PlayerGround.DoorOf(building) is { } door ? FacadeAxis((door.Doorstep.X - door.Door.X, door.Doorstep.Y - door.Door.Y)) : (1, 0);

    /// <summary>#279 (15c): o eixo paralelo à fachada, dado o rumo de saída da porta: a única regra de onde o carro fica (<see cref="ParkFor"/>, <see cref="ParkCells"/>) e para onde aponta (<see cref="HeadingAt"/>).</summary>
    internal static (int X, int Y) FacadeAxis((int X, int Y) outward) => outward.X != 0 ? (0, 1) : (1, 0);

    /// <summary>Quantas células, além da central, o carro cobre de cada lado: a parte inteira do que sobra do meio da célula e mais uma se o resto passa da fração mínima.</summary>
    private static int Spill(double sizeCells, double minOverlap)
    {
        double spill = Math.Max(0, sizeCells / 2 - 0.5);
        return (int)Math.Floor(spill) + (spill - Math.Floor(spill) >= minOverlap ? 1 : 0);
    }

    private static bool Fits(WorldState world, CellCoord center, CellCoord front, (int X, int Y) axis, (int X, int Y) outward, int along, int across)
    {
        for (int i = -along; i <= along; i++)
            for (int j = -across; j <= across; j++)
            {
                var c = new CellCoord(center.X + axis.X * i + outward.X * j, center.Y + axis.Y * i + outward.Y * j);
                if (c == front || !Free(world, c)) return false;
            }

        return true;
    }

    internal static Building? ShopBuilding(WorldState world, Workplace shop) => shop.Building is { } id ? world.FindBuilding(id) : null;

    public static (CellCoord Front, CellCoord Park) ShopFront(WorldState world, Workplace shop) =>
        ShopBuilding(world, shop) is { } b && FrontOf(world, b) is { } front ? front : (shop.Location, shop.Location);

    /// <summary>Onde o carro da casa está: parado onde alguém o deixou, ou no lugar de partida, em frente à porta.</summary>
    public static CellCoord CarCell(WorldState world, Building building) =>
        building.Edit?.Trip is { } trip ? DailyCar.Spot(trip, world.CurrentDate.TotalMilliseconds) ?? trip.Route[^1] // #296: na rua, no destino ou onde deixou o mapa
        : building.Edit?.Car is { } car ? CarLift.CellOf(world, car) : FrontOf(world, building)?.Park ?? building.Position ?? default;

    public static HomeVehicle? VehicleOf(HomeHaul haul) => haul.Fleet.Count > 0 ? haul.Vehicle(haul.Fleet[0]) : null;

    private static bool BodyNear(WorldState world, Npc npc, CellCoord front, long? building, int reach) =>
        Cheb(PlayerGround.PoseOf(world, npc), front) <= reach || (building is { } b && PlayerGround.InsideBuilding(world, npc) == b);

    private static bool AtHome(WorldState world, Npc npc, Building home, HomeHaul haul) => FrontOf(world, home) is { } f && (BodyNear(world, npc, f.Front, home.Id.Value, ReachCells(world, haul)) || Cheb(PlayerGround.PoseOf(world, npc), f.Park) <= ReachCells(world, haul)); // #1418: ou ao lado da vaga dela, na rua

    private static bool AtShop(WorldState world, Npc npc, Workplace shop, HomeHaul haul) => ShopFront(world, shop) is var f && (BodyNear(world, npc, f.Front, shop.Building?.Value, ReachCells(world, haul)) || Cheb(PlayerGround.PoseOf(world, npc), f.Park) <= ReachCells(world, haul));

    private static (double Kg, double Liters) Heft(HomeHaul haul, Parcel p) => haul.HeftOf(p.Id) is { } h ? (h.Kg, h.Liters) : (0, 0);

    // ---------------- verbos ----------------

    /// <summary>Os verbos de logística do <c>interact {kind:"home"}</c>; nulo se o verbo não é daqui.</summary>
    internal static Result<HomeOutcome>? Run(WorldState world, TickContext? ctx, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, string[] parts, bool commit)
    {
        int Int(int i) => int.Parse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture);
        var haul = home.Haul;
        switch (parts[0])
        {
            case "place" when parts.Length == 6: return Place(world, building, catalog, home, Int(1), Int(2), Int(3), Int(4), Int(5), commit);
            case "fit" or "autoplace" when parts.Length is 2 or 3 or 6: return AutoPlace(world, building, catalog, home, parts, commit);
            case "stash" when parts.Length == 2: return Stash(world, building, catalog, home, Int(1), commit);
            case "sellp" or "cancel" when parts.Length == 2: return Return(world, npc, building, catalog, home, Int(1), parts[0] == "sellp", commit);
        }

        if (haul is null) return parts[0] is "fetch" or "fetchhelp" or "load" or "loadhelp" or "unload" or "unloadhelp" or "drop" or "deliver" or "drive" ? HomeCommands.Refuse("este mundo não tem transporte de móveis") : null;
        return parts[0] switch
        {
            "fetch" when parts.Length == 2 => Fetch(world, npc, building, catalog, home, haul, Int(1), helped: false, commit),
            "fetchhelp" when parts.Length == 2 => Fetch(world, npc, building, catalog, home, haul, Int(1), helped: true, commit),
            "drop" when parts.Length == 2 => Drop(world, npc, building, catalog, haul, Int(1), commit),
            "load" when parts.Length == 2 => Load(world, npc, building, catalog, home, haul, Int(1), helped: false, commit),
            "loadhelp" when parts.Length == 2 => Load(world, npc, building, catalog, home, haul, Int(1), helped: true, commit),
            "unload" when parts.Length == 2 => Unload(world, npc, building, catalog, haul, Int(1), helped: false, commit),
            "unloadhelp" when parts.Length == 2 => Unload(world, npc, building, catalog, haul, Int(1), helped: true, commit),
            "deliver" when parts.Length == 2 => Deliver(world, ctx, npc, building, catalog, home, haul, Int(1), commit),
            "drive" when parts.Length == 2 => Drive(world, ctx, npc, building, home, haul, parts[1], commit),
            _ => null,
        };
    }

    private static Result<HomeOutcome> WithParcel(Building building, int seq, Func<Parcel, Result<HomeOutcome>> then) =>
        Find(building, seq) is { } p ? then(p) : HomeCommands.Refuse("esse móvel não está mais à espera");

    private static Result<HomeOutcome> Fetch(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, HomeHaul haul, int seq, bool helped, bool commit) =>
        WithParcel(building, seq, p =>
        {
            if (p.Where != "shop" || p.ReadyAtMs > world.CurrentDate.TotalMilliseconds) return HomeCommands.Refuse(p.Where == "shop" ? "a loja ainda está fazendo esse móvel" : "esse móvel não está na loja");
            if (HomeCommands.Shop(world, home) is not { } shop || !AtShop(world, npc, shop, haul)) return HomeCommands.Refuse("chegue até a loja para levar o móvel");
            var name = Name(catalog, p.Id);
            var hands = building.Edit!.Parcels.Any(o => o.CarriedBy(npc.Id.Value));
            if (hands) return HomeCommands.Refuse("as mãos já estão ocupadas com outro móvel");
            var (kg, liters) = Heft(haul, p);
            Npc? helper = null;
            if (helped)
            {
                helper = world.AliveNpcIndex.Alive.Where(o => o.Id != npc.Id && o.Household == npc.Household && o.AgeYears(world.CurrentDate) >= HelperMinAge && AtShop(world, o, shop, haul)
                    && !building.Edit.Parcels.Any(x => x.CarriedBy(o.Id.Value))).OrderBy(o => o.Id.Value).FirstOrDefault();
                if (helper is null) return HomeCommands.Refuse("ninguém da casa está na loja para ajudar a carregar");
            }

            double factor = helped ? haul.Hands.HelperFactor : 1;
            if (kg > haul.Hands.MaxKg * factor || liters > haul.Hands.MaxLiters * factor)
                return HomeCommands.Refuse(string.Create(CultureInfo.InvariantCulture, $"{name} pesa {kg:0.#} kg e ocupa {liters:0} L: nas mãos só vão {haul.Hands.MaxKg * factor:0.#} kg e {haul.Hands.MaxLiters * factor:0} L; leve de carro{(helped ? "" : ", com ajuda")} ou peça a entrega"));
            if (!commit) return HomeCommands.Ok(0, 0, helped ? $"Levar {name} com {helper!.Name}" : $"Levar {name} nas mãos");
            Update(world, building, p, p with { Where = "hands", Carrier = npc.Id.Value, Helper = helper?.Id.Value ?? 0, HelperZero = helper is { Id.Value: 0 } ? true : null });
            return HomeCommands.Ok(0, 0, helped ? $"{name} nas mãos de vocês dois: levem até em casa" : $"{name} nas mãos: leve até em casa");
        });

    private static Result<HomeOutcome> Drop(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeHaul haul, int seq, bool commit) =>
        WithParcel(building, seq, p =>
        {
            if (!p.CarriedBy(npc.Id.Value)) return HomeCommands.Refuse("você não está levando esse móvel");
            if (!AtHome(world, npc, building, haul)) return HomeCommands.Refuse("deixe o móvel em casa: ainda não chegou");
            if (p.HelperId is { } helper && world.FindNpc(new NpcId(helper == npc.Id.Value ? p.Carrier : helper)) is { } other && !AtHome(world, other, building, haul)) return HomeCommands.Refuse($"{other.Name} ainda não chegou em casa com o móvel");
            if (!commit) return HomeCommands.Ok(0, 0, $"Deixar {Name(catalog, p.Id)} no depósito");
            Update(world, building, p, p with { Where = "depot", Carrier = 0, Helper = 0, HelperZero = null });
            return HomeCommands.Ok(0, 0, $"{Name(catalog, p.Id)} no depósito da casa");
        });

    private static (double Kg, double Liters) CarLoad(HomeHaul haul, Building building)
    {
        double kg = 0, liters = 0;
        foreach (var o in building.Edit?.Parcels ?? [])
            if (o.Where == "car") { var h = Heft(haul, o); kg += h.Kg; liters += h.Liters; }
        return (kg, liters);
    }

    public static (double Kg, double Liters) CarLoadOf(HomeHaul haul, Building building) => CarLoad(haul, building);

    /// <summary>#503: a idade de quem ajuda a erguer (a mesma de quem ajuda a levar nas mãos, <c>fetchhelp</c>).</summary>
    internal const int HelperMinAge = 16;

    /// <summary>#503 (AD-362): erguer a peça para o porta-malas ou tirá-la dele (<c>Home.haul.hands.liftKg</c>). Sozinho, até <c>LiftKg</c>; com ajudante, <c>HelperFactor</c> vezes. Nulo se pode; senão, o motivo.</summary>
    private static string? LiftRefusal(HomeHaul haul, string name, double kg, bool helped, bool loading)
    {
        double lift = haul.Hands.LiftKg;
        if (lift <= 0) return null;
        if (helped && kg > lift * haul.Hands.HelperFactor)
            return string.Create(CultureInfo.InvariantCulture, $"{name} pesa {kg:0.#} kg: nem duas pessoas erguem mais de {lift * haul.Hands.HelperFactor:0.#} kg; {(loading ? "peça a entrega" : "só a loja traz")}");
        if (!helped && kg > lift)
            return string.Create(CultureInfo.InvariantCulture, $"{name} pesa {kg:0.#} kg: sem ajuda, uma pessoa ergue até {lift:0.#} kg; {(loading ? "carregue com ajuda (alguém da casa ou o vendedor) ou peça a entrega" : "descarregue com ajuda de alguém da casa")}");
        return null;
    }

    /// <summary>#503: quem pode ajudar a erguer agora: vivo, com idade, acordado, sem outro dono no corpo, de mãos livres e sem tarefa que não seja por vontade (ou a carona da mesma ida desta casa).</summary>
    private static bool CanLift(WorldState world, Npc o, Npc npc, Building building) =>
        o.Id != npc.Id && o.IsAlive && o.ControllerId is null && o.AgeYears(world.CurrentDate) >= HelperMinAge && o.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep && !Fainting.Holds(o)
        && (o.BodyTask is null or { Auto: true } || o.BodyTask is { Action: HomeHaulTrip.RideAction } ride && ride.Building == building.Id.Value)
        && !building.Edit!.Parcels.Any(x => x.CarriedBy(o.Id.Value));

    /// <summary>#503: o ajudante de quem carrega o carro na loja: alguém da casa ali (primeiro a carona desta ida), senão um empregado da loja ali (o vendedor). Em casa (<paramref name="shop"/> nulo), só alguém da casa:
    /// o vendedor não sai da loja para descarregar na casa do freguês.</summary>
    private static Npc? LiftHelper(WorldState world, Npc npc, Building building, HomeHaul haul, Workplace? shop)
    {
        Npc? best = null;
        foreach (var o in world.AliveNpcIndex.Alive)
        {
            if (o.Household != npc.Household || npc.Household is null || !CanLift(world, o, npc, building)) continue;
            bool there = shop is not null ? AtShop(world, o, shop, haul) : AtHome(world, o, building, haul);
            if (!there) continue;
            bool riding = o.BodyTask is { Action: HomeHaulTrip.RideAction };
            if (best is null || riding && best.BodyTask is not { Action: HomeHaulTrip.RideAction } || riding == best.BodyTask is { Action: HomeHaulTrip.RideAction } && o.Id.Value < best.Id.Value) best = o;
        }

        if (best is not null || shop is null) return best;
        foreach (var id in shop.Employees.OrderBy(e => e.Value))
            if (world.FindNpc(id) is { } seller && CanLift(world, seller, npc, building) && AtShop(world, seller, shop, haul)) return seller;
        return null;
    }

    private static Result<HomeOutcome> Load(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, HomeHaul haul, int seq, bool helped, bool commit) =>
        WithParcel(building, seq, p =>
        {
            if (p.Where != "shop" || p.ReadyAtMs > world.CurrentDate.TotalMilliseconds) return HomeCommands.Refuse(p.Where == "shop" ? "a loja ainda está fazendo esse móvel" : "esse móvel não está na loja");
            if (Vehicles.Of(haul, building) is not { } car) return HomeCommands.Refuse("a casa não tem carro");
            if (DailyCar.Out(world, building) is { } gone) return HomeCommands.Refuse(gone);
            if (HomeCommands.Shop(world, home) is not { } shop || !AtShop(world, npc, shop, haul)) return HomeCommands.Refuse("chegue até a loja com o carro para carregar");
            var carCell = CarCell(world, building);
            int reach = ReachCells(world, haul);
            var shopSpot = ShopFront(world, shop);
            if (carCell != shopSpot.Park && Cheb(carCell, shopSpot.Front) > reach) return HomeCommands.Refuse("o carro não está na loja: dirija até lá"); // #503: na vaga da loja conta, mesmo longe da porta
            if (carCell != shopSpot.Park && Cheb(PlayerGround.PoseOf(world, npc), carCell) > reach) return HomeCommands.Refuse("o carro está longe de você");
            var (kg, liters) = Heft(haul, p);
            var (usedKg, usedL) = CarLoad(haul, building);
            if (usedKg + kg > car.TrunkKg || usedL + liters > car.TrunkLiters)
                return HomeCommands.Refuse(string.Create(CultureInfo.InvariantCulture, $"não cabe no porta-malas: {usedKg + kg:0.#} de {car.TrunkKg:0.#} kg e {usedL + liters:0} de {car.TrunkLiters:0} L"));
            var name = Name(catalog, p.Id);
            if (LiftRefusal(haul, name, kg, helped, loading: true) is { } heavy) return HomeCommands.Refuse(heavy);
            Npc? helper = null;
            if (helped && (helper = LiftHelper(world, npc, building, haul, shop)) is null) return HomeCommands.Refuse("ninguém da casa nem da loja está aqui para ajudar a carregar");
            if (!commit) return HomeCommands.Ok(0, 0, helper is null ? $"Carregar {name}: {car.Name.ToLowerInvariant()}" : $"Carregar {name} com {helper.Name}");
            Update(world, building, p, p with { Where = "car" });
            return HomeCommands.Ok(0, 0, helper is null ? $"{name} no porta-malas" : $"{name} no porta-malas, com a ajuda de {helper.Name}");
        });

    private static Result<HomeOutcome> Unload(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeHaul haul, int seq, bool helped, bool commit) =>
        WithParcel(building, seq, p =>
        {
            if (p.Where != "car") return HomeCommands.Refuse("esse móvel não está no carro");
            if (PlayerTasks.Of(world, npc) is not null) return HomeCommands.Refuse("o corpo está ocupado");
            if (FrontOf(world, building) is not { } front || CarCell(world, building) != front.Park && Cheb(CarCell(world, building), front.Front) > ReachCells(world, haul))
                return HomeCommands.Refuse("o carro não está em casa: dirija até aqui"); // #503: na vaga de casa conta, mesmo longe da porta (a casa de Helena: o pedido ficava no porta-malas)
            if (Cheb(PlayerGround.PoseOf(world, npc), CarCell(world, building)) > ReachCells(world, haul) && !AtHome(world, npc, building, haul)) return HomeCommands.Refuse("o carro está longe de você");
            var name = Name(catalog, p.Id);
            if (LiftRefusal(haul, name, Heft(haul, p).Kg, helped, loading: false) is { } heavy) return HomeCommands.Refuse(heavy);
            Npc? helper = null;
            if (helped && (helper = LiftHelper(world, npc, building, haul, shop: null)) is null) return HomeCommands.Refuse("ninguém da casa está aqui para ajudar a descarregar");
            if (!commit) return HomeCommands.Ok(0, 0, helper is null ? $"Descarregar {name} no depósito" : $"Descarregar {name} com {helper.Name}");
            Update(world, building, p, p with { Where = "depot" });
            return HomeCommands.Ok(0, 0, helper is null ? $"{name} no depósito da casa" : $"{name} no depósito da casa, com a ajuda de {helper.Name}");
        });

    // ---------------- carro ----------------

    private static Result<HomeOutcome> Drive(WorldState world, TickContext? ctx, Npc npc, Building building, HomeCatalog home, HomeHaul haul, string to, bool commit)
    {
        if (Vehicles.Of(haul, building) is not { } car) return HomeCommands.Refuse("a casa não tem carro");
        if (to == "repair") // #1433
        {
            if (building.Vehicle?.DamagePm is not > 0) return HomeCommands.Refuse("o veículo está inteiro");
            var price = CarCrash.Price(world, haul, building);
            if (CarCrash.Order(world, haul, building, npc, commit) is { } no) return HomeCommands.Refuse(no);
            return HomeCommands.Ok(price ?? 0, 0, price is null ? commit ? "Remendando o veículo em casa" : "Remendar o veículo em casa, sem gastar" : commit ? "Veículo no conserto" : $"Consertar o veículo: {price}");
        }

        if (DailyCar.Out(world, building) is { } gone) return HomeCommands.Refuse(gone);
        if (PlayerTasks.Of(world, npc) is not null || npc.BodyTask is { Action: DriveAction }) return HomeCommands.Refuse("o corpo está ocupado");
        if (HomeCommands.Shop(world, home) is not { } shop) return HomeCommands.Refuse("não há loja de móveis no bairro");
        var carCell = CarCell(world, building);
        if (Cheb(PlayerGround.PoseOf(world, npc), carCell) > ReachCells(world, haul)) return HomeCommands.Refuse("o carro está longe de você");
        if (building.Edit?.Parcels.Any(o => o.CarriedBy(npc.Id.Value)) == true) return HomeCommands.Refuse("guarde o móvel no porta-malas antes de dirigir");
        if (npc.Household is { } payer && Vehicles.Dry(world, building, payer.Value) is { } dry) return HomeCommands.Refuse(dry);
        CellCoord target;
        if (to == "shop") target = DailyCar.BayAt(world, building, shop) is { } bay && Cheb(ShopFront(world, shop).Front, bay) <= ReachCells(world, haul) ? bay : ShopFront(world, shop).Park; // #1418: a vaga da loja ou, com outro carro nela, a do lado
        else if (to == "home" && FrontOf(world, building) is { } front) target = front.Park;
        else return HomeCommands.Refuse("dirija para a loja (shop) ou para casa (home)");
        if (target == carCell) return HomeCommands.Refuse(to == "shop" ? "o carro já está na loja" : "o carro já está em casa");
        if (!commit) return HomeCommands.Ok(0, 0, to == "shop" ? $"Dirigir até a loja: {car.Name.ToLowerInvariant()}" : $"Dirigir para casa: {car.Name.ToLowerInvariant()}");

        long now = world.CurrentDate.TotalMilliseconds;
        DailyCar.TakeOver(world, building); // #296: o que ficou na rua sem ninguém
        PlayerCommands.TakeTheWheel(world, npc);
        npc.SetFine(new FinePose(carCell.X * FinePose.PerCell + 500, carCell.Y * FinePose.PerCell + 500, 0, 0, now)); // entra no carro: o corpo vai para onde ele está
        if (PlayerGround.PoseOf(world, npc) != carCell) npc.MoveTo(carCell, world.CurrentDate.TotalHours);
        double pace = car.Mps * CarCrash.Pace(world, building);
        long estimate = (long)(Cheb(carCell, target) * 1.6 * world.Players.CellM / pace * 1000) + 8000;
        if (npc.Household is { } burns) Vehicles.Burn(world, building, burns.Value, Cheb(carCell, target) * 1.6 * world.Players.CellM);
        npc.SetBodyTask(new BodyTask(DriveAction, now, now + estimate) { Building = building.Id.Value, CellX = target.X, CellY = target.Y, LastMs = now });
        ctx?.ScheduleEventAtMs(now + 1, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{now}|f");
        if (ctx is not null) CarCrash.Plan(world, ctx, building, npc, now, 0, estimate - 8000);
        if (ctx is not null) Noise.Outside(world, ctx, building, carCell, npc.Id.Value, Noise.EventCar, now); // #283: o motor do carro na frente da casa
        return HomeCommands.Ok(0, 0, to == "shop" ? "A caminho da loja" : "A caminho de casa");
    }

    /// <summary>O evento da direção (<see cref="BodyTaskSystem"/>): o corpo, com o carro, anda pela rota do chão até o ponto de parada à velocidade do veículo.</summary>
    public static void DriveStep(WorldState world, TickContext ctx, Npc npc, long startedAtMs)
    {
        if (npc.BodyTask is not { Action: DriveAction } task || task.StartedAtMs != startedAtMs || world.FindBuilding(new BuildingId(task.Building)) is not { } building) return;
        long now = world.CurrentDate.TotalMilliseconds;
        var target = new CellCoord(task.CellX, task.CellY);
        var fineTarget = (X: target.X * FinePose.PerCell + 500L, Y: target.Y * FinePose.PerCell + 500L);
        if (!world.FineTime)
        {
            npc.SetFine(new FinePose(fineTarget.X, fineTarget.Y, 0, 0, now));
            npc.MoveTo(target, world.CurrentDate.TotalHours);
            Park(world, ctx, npc, building, target);
            return;
        }

        var cell = PlayerGround.PoseOf(world, npc);
        var pose = npc.Fine is { } f && f.CellX == cell.X && f.CellY == cell.Y ? f : new FinePose(cell.X * FinePose.PerCell + 500, cell.Y * FinePose.PerCell + 500, 0, 0, now);
        long elapsed = Math.Clamp(now - Math.Max(task.LastMs, pose.AtMs), 0, 4L * Math.Max(1, world.TickDeltaMs));
        var moved = PlayerWalk.Approach(world, ctx, npc, pose, fineTarget.X, fineTarget.Y, elapsed);
        if (moved.Arrived)
        {
            npc.SetFine(moved.Pose with { HeadingX = 0, HeadingY = 0, AtMs = now });
            Park(world, ctx, npc, building, PlayerGround.PoseOf(world, npc)); // no ponto ou, com outro carro nele, ao lado
            return;
        }

        npc.SetFine(moved.Pose with { AtMs = now });
        if (moved.Blocked && now - task.StartedAtMs > GiveUpMs)
        {
            npc.SetFine(moved.Pose with { HeadingX = 0, HeadingY = 0, AtMs = now });
            Park(world, ctx, npc, building, PlayerGround.PoseOf(world, npc));
            return;
        }

        npc.SetBodyTask(task with { LastMs = now, UntilMs = Math.Max(task.UntilMs, now + 4000) });
        ctx.ScheduleEventAtMs(now + Math.Max(1, world.TickDeltaMs), BodyTaskSystem.SystemName, $"{npc.Id.Value}|{task.StartedAtMs}|f");
    }

    /// <summary>#1433: o jogador bateu e o carro não anda mais: fica ali.</summary>
    internal static void StopAt(WorldState world, TickContext ctx, Npc npc, Building building, CellCoord at)
    {
        if (npc.Fine is { } pose) npc.SetFine(pose with { HeadingX = 0, HeadingY = 0, AtMs = world.CurrentDate.TotalMilliseconds });
        Park(world, ctx, npc, building, at);
    }

    private static void Park(WorldState world, TickContext ctx, Npc npc, Building building, CellCoord at)
    {
        npc.SetBodyTask(null);
        Noise.Outside(world, ctx, building, at, npc.Id.Value, Noise.EventCar, world.CurrentDate.TotalMilliseconds); // #283: o carro que estaciona (longe de casa, a distância apaga)
        var edit = building.Edit ??= new HomeEdit();
        edit.Car = FrontOf(world, building)?.Park == at ? null : CarBays.SpotAt(world, building, at);
        world.CarsStray = null;
        Touched(world, building);
    }

    /// <summary>Quem dirige agora (o corpo com o <see cref="BodyTask"/> de direção) para esta casa, ou nulo.</summary>
    public static Npc? DriverOf(WorldState world, Building building)
    {
        foreach (var n in world.AliveNpcIndex.Alive)
            if (n.BodyTask is { Action: DriveAction } t && t.Building == building.Id.Value) return n;
        return null;
    }

    /// <summary>A velocidade do corpo que dirige (m/s do veículo, em dado); nula se não dirige.</summary>
    public static double? DrivingMps(WorldState world, Npc npc) =>
        npc.BodyTask is { Action: DriveAction } task && HaulOf(world) is { } haul && world.FindBuilding(new BuildingId(task.Building)) is var home && Vehicles.Of(haul, home) is { } car ? car.Mps * CarCrash.Pace(world, home) : null;

    /// <summary>Quanto a carga nas mãos alonga o passo (1 = sem carga): proporcional ao peso, dividido entre os dois que levam.</summary>
    public static double LoadFactor(WorldState world, Npc npc)
    {
        if (world.ObjectCatalog?.Home?.Haul is not { } haul || npc.Household is not { } h || world.FindHousehold(h)?.Dwelling is not { } dwelling
            || world.FindBuilding(dwelling)?.Edit is not { Parcels.Count: > 0 } edit) return 1.0;
        foreach (var p in edit.Parcels)
            if (p.CarriedBy(npc.Id.Value))
            {
                double share = Heft(haul, p).Kg / (p.HelperId is null ? 1 : 2);
                return 1.0 + haul.Hands.SlowPercent / 100.0 * Math.Min(1.0, share / haul.Hands.MaxKg);
            }

        return 1.0;
    }

    // ---------------- entrega ----------------

    private static Result<HomeOutcome> Deliver(WorldState world, TickContext? ctx, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, HomeHaul haul, int seq, bool commit) =>
        WithParcel(building, seq, p =>
        {
            long now = world.CurrentDate.TotalMilliseconds;
            if (p.Where != "shop") return HomeCommands.Refuse("só se entrega o que está na loja");
            if (HomeCommands.Shop(world, home) is not { } shop) return HomeCommands.Refuse("não há loja de móveis no bairro");
            if (Courier(world, shop) is not { } courier) return HomeCommands.Refuse("a loja não tem quem entregue");
            if (FrontOf(world, building) is not { } here || Path(world, courier, ShopFront(world, shop).Front, here.Front) is not { } path) return HomeCommands.Refuse("não há caminho da loja até a sua porta");
            var d = haul.Delivery;
            long fee = d.Fee + d.PerKg * (long)Math.Ceiling(Heft(haul, p).Kg);
            if (npc.Wallet.Amount < fee) return HomeCommands.Refuse($"falta dinheiro: a entrega custa {fee}, você tem {npc.Wallet.Amount}");
            long travel = TravelMs(world, haul, path.Count);
            long depart = NextDeparture(world, shop, Math.Max(Math.Max(now + d.PrepMin * MinuteMs, p.ReadyAtMs), CourierFree(world, courier)));
            long due = depart + travel;
            string when = $"{courier.Name} entrega {Name(catalog, p.Id)} por {fee}: chega {LivingWorld.Simulation.Careers.CareerWork.When(world, due)}";
            if (!commit) return HomeCommands.Ok(fee, 0, when);
            npc.TryDebitWallet(new Money(fee));
            shop.CreditTreasury(new Money(fee));
            Update(world, building, p, p with { Where = "courier", Courier = courier.Id.Value, DepartMs = depart, DueMs = due, Fee = fee });
            ctx?.ScheduleEventAtMs(due, BodyTaskSystem.SystemName, $"{building.Id.Value}|{p.Seq}|d");
            return HomeCommands.Ok(fee, 0, when);
        });

    /// <summary>O evento de chegada do entregador (<see cref="BodyTaskSystem"/>): o móvel vai para o depósito da casa. O aviso é o próprio móvel entregue (<see cref="Parcel.Courier"/> segue gravado).</summary>
    public static void Arrive(WorldState world, long buildingId, int seq)
    {
        if (world.FindBuilding(new BuildingId(buildingId)) is not { } building || Find(building, seq) is not { Where: "courier" } p) return;
        Update(world, building, p, p with { Where = "depot" });
    }

    /// <summary>Quem entrega: o primeiro empregado vivo da loja que ninguém conduz (id menor).</summary>
    public static Npc? Courier(WorldState world, Workplace shop)
    {
        foreach (var id in shop.Employees.OrderBy(e => e.Value))
            if (world.FindNpc(id) is { IsAlive: true, ControllerId: null } n) return n;
        return null;
    }

    private static long CourierFree(WorldState world, Npc courier)
    {
        long free = 0;
        foreach (var b in world.Buildings)
            foreach (var o in b.Edit?.Parcels ?? [])
                if (o.Where == "courier" && o.Courier == courier.Id.Value) free = Math.Max(free, o.DueMs + (o.DueMs - o.DepartMs)); // volta andando
        return free;
    }

    public static long TravelMs(WorldState world, HomeHaul haul, int cells) => Math.Max(1000, (long)(cells * world.Players.CellM / haul.Delivery.Mps * 1000));

    /// <summary>A rota do entregador de uma soleira a outra pela regra do chão do passo do jogador (a mesma busca do <c>Approach</c>); nula sem caminho.</summary>
    public static List<CellCoord>? Path(WorldState world, Npc walker, CellCoord from, CellCoord to, IReadOnlySet<CellCoord>? blocked = null, int maxSteps = int.MaxValue, bool cars = true)
    {
        if (from == to) return [];
        // #1369: de uma cidade à outra a busca célula a célula para no teto dela sem achar nada e se refaz a cada hora: ali vai a rota pelas ruas, guardada
        if (blocked is null && maxSteps == int.MaxValue && world.StreetsOn && Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)) > BetweenCities)
            return LivingWorld.Simulation.Cities.Streets.StreetRoutes.GroundPathOf(world, from, to) is { Count: > 1 } far ? [.. far.Skip(1)] : null;
        var cache = _spots ?? []; // a tabela é a da busca anterior, vazia
        _spots = null;
        cache.Clear();
        PlayerGround.Spot? At(CellCoord c)
        {
            if (!cache.TryGetValue(c, out var spot)) cache[c] = spot = PlayerGround.At(world, c, 0);
            return spot;
        }

        var path = cars && blocked is null && maxSteps == int.MaxValue ? PlayerWalk.Route(world, walker, 0, from, to, At) : PlayerWalk.Route(world, walker, 0, from, to, At, blocked, maxSteps);
        cache.Clear(); // não segura os prédios do mundo que acabou
        _spots = cache;
        return path;
    }

    /// <summary>Em células: mais que o lado de qualquer mapa de uma cidade só (180), onde a rota é a do passo do jogador.</summary>
    private const int BetweenCities = 300;

    [ThreadStatic] private static Dictionary<CellCoord, PlayerGround.Spot?>? _spots;

    /// <summary>O primeiro instante a partir de <paramref name="at"/> em que a loja <paramref name="shop"/> despacha (#281: o horário e os dias do tipo de lugar dela, em <c>Careers.places</c>; sem horário no dado, a qualquer hora).</summary>
    public static long NextDeparture(WorldState world, Workplace shop, long at) =>
        LivingWorld.Simulation.Careers.CareerWork.CatalogOf(world) is { } catalog ? LivingWorld.Simulation.Careers.CareerWork.NextOpenMs(world, catalog, shop.LocationType.Id, at) : at;

    // ---------------- depósito ----------------

    private static Result<HomeOutcome> Place(WorldState world, Building building, ObjectCatalog catalog, HomeCatalog home, int seq, int floor, int x, int y, int facing, bool commit) =>
        WithParcel(building, seq, p =>
        {
            if (p.Where != "depot") return HomeCommands.Refuse("esse móvel ainda não está no depósito da casa");
            var item = home.Item(p.Id) ?? new HomeItem(p.Id, "", 0, 0, -1);
            if (HomeCommands.Placement(building, catalog, home, HomeFurniture.Of(building, catalog), -1, item, floor, new CellCoord(x, y), facing) is { } why) return HomeCommands.Refuse(why);
            if (!commit) return HomeCommands.Ok(0, 0, $"Pôr {Name(catalog, p.Id)} aqui");
            var edit = building.Edit!;
            edit.Parcels.Remove(p);
            edit.Added.Add(new EditedPiece(p.Id, p.Variation, floor, x, y, facing, p.Paid));
            edit.Restore(p.Id);
            Touched(world, building);
            return HomeCommands.Ok(0, 0, $"{Name(catalog, p.Id)} posicionado");
        });

    /// <summary>#269: <c>fit:seq[:cômodo | :andar:x:y:giro]</c> diz onde o móvel do depósito cabe (só leitura) e <c>autoplace:seq[...]</c> o põe ali: o lugar válido mais perto da âncora (a célula pedida,
    /// o cômodo pedido ou o centro do térreo). Sem lugar, recusa dizendo o que fazer.</summary>
    private static Result<HomeOutcome> AutoPlace(WorldState world, Building building, ObjectCatalog catalog, HomeCatalog home, string[] parts, bool commit)
    {
        int seq = int.Parse(parts[1], CultureInfo.InvariantCulture);
        return WithParcel(building, seq, p =>
        {
            if (p.Where != "depot") return HomeCommands.Refuse("esse móvel ainda não está no depósito da casa");
            int floor = 0, facing = 0;
            CellCoord? anchor = null;
            string? room = null;
            if (parts.Length == 3) room = parts[2];
            else if (parts.Length == 6)
            {
                floor = int.Parse(parts[2], CultureInfo.InvariantCulture);
                anchor = new CellCoord(int.Parse(parts[3], CultureInfo.InvariantCulture), int.Parse(parts[4], CultureInfo.InvariantCulture));
                facing = int.Parse(parts[5], CultureInfo.InvariantCulture);
            }

            if (HomeFit.Nearest(building, catalog, home, p.Id, floor, anchor, facing, room) is not { } spot) return HomeCommands.Refuse(HomeFit.WhyNot(building, catalog, home, p.Id, room));
            if (!commit || parts[0] == "fit") return HomeCommands.Ok(0, 0, $"Pôr {Name(catalog, p.Id)} onde cabe", spot);
            var edit = building.Edit!;
            edit.Parcels.Remove(p);
            edit.Added.Add(new EditedPiece(p.Id, p.Variation, spot.Floor, spot.X, spot.Y, spot.Facing, p.Paid));
            edit.Restore(p.Id);
            Touched(world, building);
            return HomeCommands.Ok(0, 0, $"{Name(catalog, p.Id)} posicionado", spot);
        });
    }

    private static Result<HomeOutcome> Stash(WorldState world, Building building, ObjectCatalog catalog, HomeCatalog home, int piece, bool commit)
    {
        var pieces = HomeFurniture.Of(building, catalog);
        if (piece < 0 || piece >= pieces.Count || pieces[piece].Spot is null) return HomeCommands.Refuse("essa peça não existe mais");
        if (HomeCommands.Busy(world, building, piece)) return HomeCommands.Refuse("alguém está usando essa peça");
        if (home.Item(pieces[piece].Id) is null) return HomeCommands.Refuse("essa peça não vai para o depósito");
        if (!commit) return HomeCommands.Ok(0, 0, $"Guardar {Name(catalog, pieces[piece].Id)} no depósito");
        var edit = building.Edit ??= new HomeEdit();
        int baseCount = HomeFurniture.BaseCount(building, catalog);
        if (piece >= baseCount) edit.Added[piece - baseCount] = edit.Added[piece - baseCount] with { Gone = true };
        else if (!edit.Removed.Contains(piece)) edit.Removed.Add(piece);
        world.SetLight(building.Id.Value, piece, false);
        edit.Parcels.Add(new Parcel(edit.NextParcel++, pieces[piece].Id, pieces[piece].Variation, 0, "depot"));
        Touched(world, building);
        return HomeCommands.Ok(0, 0, $"{Name(catalog, pieces[piece].Id)} guardado no depósito");
    }

    /// <summary><c>cancel</c>: desfaz a compra do que ainda está pronto na loja (devolve tudo e o móvel volta ao estoque); <c>sellp</c>: a loja recompra do depósito pelo preço de revenda.</summary>
    private static Result<HomeOutcome> Return(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, int seq, bool resale, bool commit) =>
        WithParcel(building, seq, p =>
        {
            if (HomeCommands.Shop(world, home) is not { } shop) return HomeCommands.Refuse("não há loja de móveis no bairro");
            if (home.Item(p.Id) is not { } item) return HomeCommands.Refuse("a loja não recompra essa peça");
            if (resale ? p.Where != "depot" : p.Where != "shop" || p.ReadyAtMs > world.CurrentDate.TotalMilliseconds) return HomeCommands.Refuse(resale ? "só se vende do depósito da casa" : "só se cancela o que está pronto na loja");
            long refund = resale ? item.Price * home.Rules.ResalePercent / 100 : p.Paid;
            if (shop.Treasury.Amount < refund) return HomeCommands.Refuse("a loja não tem caixa para devolver agora");
            if (!commit) return HomeCommands.Ok(0, refund, resale ? $"Vender {Name(catalog, p.Id)} do depósito" : $"Cancelar a compra de {Name(catalog, p.Id)}");
            shop.TryDebitTreasury(new Money(refund));
            npc.CreditWallet(new Money(refund));
            shop.Deposit(new ResourceType(item.Resource), 1, world.EconomyRules);
            world.RecordTrade(shop.Id, new ResourceType(item.Resource), world.CurrentDate.TotalHours / world.CurrentDate.Calendar.HoursPerDay, 1, refund);
            building.Edit!.Parcels.Remove(p);
            Touched(world, building);
            return HomeCommands.Ok(0, refund, resale ? $"Vendeu {Name(catalog, p.Id)} por {refund}" : $"Compra de {Name(catalog, p.Id)} cancelada");
        });
}
