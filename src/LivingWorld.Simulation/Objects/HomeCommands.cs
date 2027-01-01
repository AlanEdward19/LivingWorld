using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>O que um comando de casa custa ou devolve, e uma frase para o aviso.</summary>
public sealed record HomeOutcome(long Price, long Refund, string Note, HomeFitSpot? Fit = null);

/// <summary>#264: modo comprar e construir. O motor valida e aplica; o cliente só pede (<c>interact {kind:"home", id: prédio, verb}</c>) e pergunta antes (<see cref="Check"/>) para o
/// fantasma verde ou vermelho. Verbos: <c>buy:objeto</c> (#265: paga e reserva na loja; trazer e posicionar são de <see cref="HomeFreight"/>: <c>fetch|fetchhelp|load|unload|drop|deliver|drive|place|stash|cancel|sellp</c>), <c>move:peça:andar:x:y:giro</c>, <c>sell:peça</c>, <c>discard:peça</c>, <c>wall|open|door|shut:andar:ax:ay:bx:by</c>
/// (levantar, derrubar, abrir porta, fechar porta), <c>extend:x:y</c> e <c>paint:floor|wall:andar:x:y:tinta</c> (o cômodo inteiro). A moeda só muda de mão (carteira → caixa da loja de móveis,
/// que também recebe a obra; a revenda sai do caixa dela) e o móvel sai do estoque da loja ou é feito por encomenda com material do estoque dela e prazo; nada nasce por regra e nada aparece em casa sem ser trazido.
/// A obra nunca prende ninguém: depois de cada mudança toda célula livre segue ligada à porta.</summary>
public static class HomeCommands
{
    private const long HourMs = 3_600_000;

    /// <summary>Executa o comando de casa: 409 com o motivo se não vale (o mundo não muda), senão aplica e devolve o que custou.</summary>
    public static Result<InteractionResult> Apply(WorldState world, TickContext ctx, Npc npc, long buildingId, string verb)
    {
        var before = HomeUndo.Before(world, npc, buildingId, verb); // #1365: quem joga pode desfazer
        var done = Run(world, ctx, npc, buildingId, verb, commit: true);
        if (!done.IsSuccess) return Result<InteractionResult>.Fail(done.Error!);
        if (before is not null) HomeUndo.Note(world, npc, before, done.Value!);
        SleepPlace.AfterFurnitureChange(world, npc); // #314: a cama trocada, movida ou vendida sob quem dorme: ele vai para a peça de dormir que ficou
        var o = done.Value!;
        return Result<InteractionResult>.Ok(new InteractionResult("home", buildingId, verb, 1, o.Price > 0 ? o.Price : o.Refund, "done", o.Note));
    }

    /// <summary>A mesma validação sem aplicar nada: para o fantasma verde ou vermelho e o motivo do vermelho.</summary>
    public static Result<HomeOutcome> Check(WorldState world, Npc npc, long buildingId, string verb) => Run(world, null, npc, buildingId, verb, commit: false);

    /// <summary>Quem mora na casa (dono do domicílio) e a casa com o catálogo de compra; nulo no que falha, com o motivo.</summary>
    public static (Building? Building, string? Error) HomeOf(WorldState world, Npc npc, long buildingId)
    {
        if (world.ObjectCatalog is not { Home: not null }) return (null, "este mundo não tem o modo comprar");
        if (world.FindBuilding(new BuildingId(buildingId)) is not { Position: not null } building) return (null, "casa não encontrada");
        var household = npc.Household is { } h ? world.FindHousehold(h) : null;
        if (household?.Dwelling != building.Id) return (null, "esta casa não é sua");
        return (building, null);
    }

    internal static Result<HomeOutcome> Run(WorldState world, TickContext? ctx, Npc npc, long buildingId, string verb, bool commit)
    {
        var (building, error) = HomeOf(world, npc, buildingId);
        if (building is null) return Refuse(error!);
        var catalog = world.ObjectCatalog!;
        var home = catalog.Home!;
        var parts = verb.Split(':');
        if (parts[0] is "undo" or "sell" or "wall" or "open" or "door" or "shut" or "extend" or "paint" or "window" or "unwindow" or "line" or "room" or "kind" or "roof" or "storey"
            && LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, buildingId)) // #754: nada se constrói, vende ou desfaz numa casa em chamas ou perigosa
            return Refuse(world.Fire?.OfBuilding(buildingId) is not null ? "a casa está pegando fogo" : "a casa está interditada até o conserto acabar");
        if (LivingWorld.Simulation.Phones.LeaseRules.Forbids(world, npc, building, catalog, parts) is { } lease) return Refuse(lease); // #1366
        try
        {
            return parts[0] switch
            {
                "buy" when parts.Length == 2 => Buy(world, npc, building, catalog, home, parts[1], commit),
                "move" when parts.Length == 6 => Move(world, building, catalog, Int(parts[1]), Int(parts[2]), Int(parts[3]), Int(parts[4]), Int(parts[5]), commit),
                "sell" when parts.Length == 2 => Retire(world, npc, building, catalog, home, Int(parts[1]), sell: true, commit),
                "discard" when parts.Length == 2 => Retire(world, npc, building, catalog, home, Int(parts[1]), sell: false, commit),
                "wall" or "open" or "door" or "shut" when parts.Length == 6 => Edge(world, npc, building, catalog, home, parts[0], Int(parts[1]), Int(parts[2]), Int(parts[3]), Int(parts[4]), Int(parts[5]), commit),
                "extend" when parts.Length == 3 => Extend(world, npc, building, catalog, home, Int(parts[1]), Int(parts[2]), 1, 1, commit),
                "extend" when parts.Length == 5 => Extend(world, npc, building, catalog, home, Int(parts[1]), Int(parts[2]), Int(parts[3]), Int(parts[4]), commit), // #272: um anexo de w×h células
                "paint" when parts.Length == 6 => Paint(world, npc, building, catalog, home, parts[1], Int(parts[2]), Int(parts[3]), Int(parts[4]), parts[5], commit),
                _ => HomeBuilding.Run(world, npc, building, catalog, home, parts, commit) ?? HomeUndo.Run(world, ctx, npc, building, catalog, home, parts, commit) ?? HomeFreight.Run(world, ctx, npc, building, catalog, home, parts, commit) ?? Refuse($"comando de casa desconhecido: {verb}"),
            };
        }
        catch (FormatException)
        {
            return Refuse("números do comando inválidos");
        }
    }

    private static int Int(string text) => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);

    internal static Result<HomeOutcome> Refuse(string reason) => Result<HomeOutcome>.Fail($"{PlayerCommands.Conflict} {reason}");

    internal static Result<HomeOutcome> Ok(long price, long refund, string note, HomeFitSpot? fit = null) => Result<HomeOutcome>.Ok(new HomeOutcome(price, refund, note, fit));

    /// <summary>A loja de móveis do bairro: o local do tipo que o cenário põe como empreiteiro (<c>Home.build.contractor</c>), aberto; vende, recompra e recebe a obra.</summary>
    public static Workplace? Shop(WorldState world, HomeCatalog home) =>
        world.Workplaces.Where(w => w.LocationType.Id == home.Build.Contractor && !w.Closed).OrderBy(w => w.Id.Value).FirstOrDefault();

    // ---------------- comprar ----------------

    /// <summary>#265: pagar não põe o móvel em casa. A compra tira 1 do estoque da loja (ou faz sob encomenda com o material dela, pelo preço com acréscimo e no prazo) e leva a moeda da
    /// carteira ao caixa; o móvel fica reservado na loja em nome da casa (<see cref="Parcel"/>) até alguém o trazer (<see cref="HomeFreight"/>).</summary>
    private static Result<HomeOutcome> Buy(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, string objectId, bool commit)
    {
        if (home.Item(objectId) is not { } item || catalog.Find(objectId) is not { } descriptor) return Refuse("esse móvel não está à venda");
        if (Shop(world, home) is not { } shop) return Refuse("não há loja de móveis no bairro");
        var edit = building.Edit;
        if ((edit?.Added.Count ?? 0) + (edit?.Parcels.Count ?? 0) >= home.Rules.MaxPieces) return Refuse("a casa não comporta mais móveis comprados");

        var resource = new ResourceType(item.Resource);
        long price = item.Price;
        bool inStock = shop.Stock.GetValueOrDefault(resource) >= 1;
        long readyAt = 0;
        if (!inStock)
        {
            if (item.Craft is not { } craft) return Refuse($"{descriptor.Name ?? descriptor.Id} está esgotado na loja");
            foreach (var (key, need) in craft.Materials)
                if (shop.Stock.GetValueOrDefault(new ResourceType(int.Parse(key, CultureInfo.InvariantCulture))) < need)
                    return Refuse($"{descriptor.Name ?? descriptor.Id} está esgotado e a loja está sem material para fazer");
            price = price * (100 + home.Rules.OrderMarkupPercent) / 100;
            readyAt = world.CurrentDate.TotalMilliseconds + craft.Hours * HourMs;
        }

        long missing = price - npc.Wallet.Amount; // #279: o orçamento da casa vale para o jogador também: o cônjuge em casa completa o que falta
        if (missing > 0 && HomePlan.HelpWith(world, npc, missing, commit: false).Helped == 0) return Refuse($"falta dinheiro: custa {price}, você tem {npc.Wallet.Amount}");
        string name = descriptor.Name ?? descriptor.Id;
        if (!commit) return Ok(price, 0, inStock ? name : $"{name} sob encomenda");

        if (missing > 0 && HomePlan.HelpWith(world, npc, missing, commit: true).Helped == 0) return Refuse($"falta dinheiro: custa {price}, você tem {npc.Wallet.Amount}");
        npc.TryDebitWallet(new Money(price));
        shop.CreditTreasury(new Money(price));
        if (inStock) shop.Withdraw(resource, 1);
        else
            foreach (var (key, need) in item.Craft!.Materials) shop.Withdraw(new ResourceType(int.Parse(key, CultureInfo.InvariantCulture)), need);
        world.RecordTrade(shop.Id, resource, world.CurrentDate.TotalHours / world.CurrentDate.Calendar.HoursPerDay, 1, price);

        edit = Editable(world, building);
        int variation = ObjectVariation.Index(descriptor.VariationSeed, HomeFurniture.BaseCount(building, catalog) + edit.Added.Count + edit.NextParcel);
        HomeFreight.Reserve(world, building, objectId, variation, price, readyAt);
        HomePlan.NoteBoughtBy(world, npc, objectId); // a casa que guardava dinheiro para isto deixa de guardar
        Touched(world, building);
        string where = home.Haul is null ? "no depósito da casa" : "na loja, em seu nome";
        // playtest 9: o dinheiro foi, e a casa não tem onde pôr a peça: o motor avisa na hora da compra (antes só na hora de pôr, com o dinheiro já gasto e sem sobra para ampliar)
        string warn = HomeFit.Nearest(building, catalog, home, objectId, 0, null, 0) is null ? ". " + char.ToUpperInvariant(HomeFit.WhyNot(building, catalog, home, objectId)[0]) + HomeFit.WhyNot(building, catalog, home, objectId)[1..] : "";
        return Ok(price, 0, (inStock ? $"Comprou {name}: {where}" : $"{name} encomendado: fica pronto {LivingWorld.Simulation.Careers.CareerWork.When(world, readyAt)}, {where}") + warn);
    }

    // ---------------- mover, vender, descartar ----------------

    private static Result<HomeOutcome> Move(WorldState world, Building building, ObjectCatalog catalog, int piece, int floor, int x, int y, int facing, bool commit)
    {
        var home = catalog.Home!;
        var pieces = HomeFurniture.Of(building, catalog);
        if (piece < 0 || piece >= pieces.Count || pieces[piece].Spot is null) return Refuse("essa peça não existe mais");
        if (Busy(world, building, piece)) return Refuse("alguém está usando essa peça");
        var item = home.Item(pieces[piece].Id) ?? new HomeItem(pieces[piece].Id, "", 0, 0, -1);
        if (Placement(building, catalog, home, pieces, piece, item, floor, new CellCoord(x, y), facing) is { } why) return Refuse(why);
        if (!commit) return Ok(0, 0, "Mover");

        var edit = Editable(world, building);
        int baseCount = HomeFurniture.BaseCount(building, catalog);
        if (piece >= baseCount) edit.Added[piece - baseCount] = edit.Added[piece - baseCount] with { Floor = floor, X = x, Y = y, Facing = facing };
        else
        {
            edit.Moved.RemoveAll(m => m.Piece == piece);
            edit.Moved.Add(new PieceMove(piece, floor, x, y, facing));
        }

        Touched(world, building);
        return Ok(0, 0, "Móvel movido");
    }

    private static Result<HomeOutcome> Retire(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, int piece, bool sell, bool commit)
    {
        var pieces = HomeFurniture.Of(building, catalog);
        if (piece < 0 || piece >= pieces.Count || pieces[piece].Spot is null) return Refuse("essa peça não existe mais");
        if (Busy(world, building, piece)) return Refuse("alguém está usando essa peça");
        var name = catalog.Find(pieces[piece].Id)?.Name ?? pieces[piece].Id;
        long refund = 0;
        Workplace? shop = null;
        if (sell)
        {
            if (home.Item(pieces[piece].Id) is not { } item) return Refuse("a loja não revende essa peça: descarte");
            if (npc.Household is { } owner && FoodSpoilage.RepairCostOf(world, owner.Value, pieces[piece].Id) is not null) return Refuse("a loja não compra peça quebrada: descarte"); // #299
            if ((shop = Shop(world, home)) is null) return Refuse("não há loja de móveis no bairro");
            refund = item.Price * home.Rules.ResalePercent / 100;
            if (shop.Treasury.Amount < refund) return Refuse("a loja não tem caixa para comprar essa peça agora");
        }

        if (!commit) return Ok(0, refund, sell ? $"Vender {name}" : $"Descartar {name}");
        if (sell)
        {
            shop!.TryDebitTreasury(new Money(refund));
            npc.CreditWallet(new Money(refund));
            shop.Deposit(new ResourceType(home.Item(pieces[piece].Id)!.Resource), 1, world.EconomyRules);
            world.RecordTrade(shop.Id, new ResourceType(home.Item(pieces[piece].Id)!.Resource), world.CurrentDate.TotalHours / world.CurrentDate.Calendar.HoursPerDay, 1, refund);
        }

        var edit = Editable(world, building);
        int baseCount = HomeFurniture.BaseCount(building, catalog);
        if (piece >= baseCount) edit.Added[piece - baseCount] = edit.Added[piece - baseCount] with { Gone = true };
        else if (!edit.Removed.Contains(piece)) edit.Removed.Add(piece);
        world.SetLight(building.Id.Value, piece, false);
        Touched(world, building);
        if (npc.Household is { } hid) FoodSpoilage.Retired(world, hid.Value, pieces[piece].Id, world.CurrentDate.TotalMilliseconds); // #299: a peça quebrada foi embora: o conserto não vem mais
        return Ok(0, refund, sell ? $"Vendeu {name} por {refund}" : $"Descartou {name}");
    }

    /// <summary>#745: o fogo levou a peça <paramref name="piece"/> (negativa: a do depósito, −1 − o número do pedido): sai da casa como a descartada e entra na lista do que falta.</summary>
    internal static void Burn(WorldState world, Building building, ObjectCatalog catalog, int piece, string id, long value, IReadOnlyList<LivingWorld.Domain.Population.Family.Household> homes)
    {
        var edit = Editable(world, building);
        int baseCount = HomeFurniture.BaseCount(building, catalog);
        if (piece < 0) edit.Parcels.RemoveAll(p => p.Seq == -1 - piece);
        else if (piece >= baseCount) edit.Added[piece - baseCount] = edit.Added[piece - baseCount] with { Gone = true };
        else if (!edit.Removed.Contains(piece)) edit.Removed.Add(piece);
        (edit.Burnt ??= []).Add(new BurntPiece(id, value));
        if (piece >= 0) world.SetLight(building.Id.Value, piece, false);
        Touched(world, building);
        foreach (var home in homes) FoodSpoilage.Retired(world, home.Id.Value, id, world.CurrentDate.TotalMilliseconds);
    }

    /// <summary>Alguém está usando (ou a caminho de usar) a peça.</summary>
    internal static bool Busy(WorldState world, Building building, int piece)
    {
        foreach (var other in world.AliveNpcIndex.Alive)
            if (other.BodyTask is { Action: ObjectUsage.Action } task && task.Building == building.Id.Value && task.Piece == piece) return true;
        return false;
    }

    // ---------------- lugar ----------------

    /// <summary>Por que a peça não pode ficar ali (ou nulo): piso livre do cômodo, sem bloquear porta, encostada na parede quando o móvel pede, no cômodo certo e com caminho até a porta.</summary>
    public static string? Placement(Building building, ObjectCatalog catalog, HomeCatalog home, IReadOnlyList<HomePiece> pieces, int ignore, HomeItem item, int floor, CellCoord cell, int facing)
    {
        var layout = BuildingLayoutCache.Of(building).Layout;
        var rooms = BuildingRooms.Of(building, catalog);
        if (floor < 0 || floor >= layout.FloorLayouts.Count) return "esse andar não existe";
        if (facing is not (0 or 90 or 180 or 270)) return "giro inválido (0, 90, 180 ou 270)";
        return PlacementOn(FloorOf(layout, rooms, catalog, pieces, ignore, floor), catalog, pieces, ignore, item, floor, cell, facing);
    }

    /// <summary>O andar como a validação do lugar o vê, sem a peça <c>ignore</c>: não depende da célula nem do giro, então quem procura lugar (<see cref="HomeFit.Nearest"/>) o monta uma vez por andar (#304).</summary>
    internal sealed record PlacementFloor(CachedRooms Rooms, Dictionary<CellCoord, BuildingMaterial> Materials, HashSet<CellCoord> Others, HashSet<CellCoord> FloorCells, HashSet<CellCoord> Walkable, HashSet<CellCoord> Doorways, CellCoord? Start)
    {
        /// <summary>Rascunho: as outras peças mais a que se experimenta; quem o usa o devolve como estava.</summary>
        public HashSet<CellCoord> Blocked { get; } = [.. Others];
    }

    internal static PlacementFloor FloorOf(BuildingLayout layout, CachedRooms rooms, ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, int ignore, int floor)
    {
        var materials = layout.FloorLayouts[floor].Cells.ToDictionary(c => c.Cell, c => c.Material);
        var from = FurniturePlanner.StartOf(materials, floor);
        CellCoord? entry = from is { } start ? FurniturePlanner.EntryOf(materials, start, floor) : null;
        return new PlacementFloor(rooms, materials, HomeFurniture.CellsOf(pieces, catalog, floor, ignore),
            materials.Where(kv => kv.Value == BuildingMaterial.Floor).Select(kv => kv.Key).ToHashSet(),
            materials.Where(kv => InteriorWalkability.IsWalkable(kv.Value)).Select(kv => kv.Key).ToHashSet(), HomeEditor.Doorways(rooms.Floors[floor], entry), from);
    }

    internal static string? PlacementOn(PlacementFloor on, ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, int ignore, HomeItem item, int floor, CellCoord cell, int facing)
    {
        var (rooms, materials, others, floorCells, walkable, doorways, start) = on;
        if (!materials.TryGetValue(cell, out var material)) return "aqui não é piso da casa";
        if (material != BuildingMaterial.Floor) return "porta e escada ficam livres";

        // #266: a pegada inteira vale, no giro pedido: em piso, sem outra peça (#265: o que foi comprado espera no depósito, sem lugar reservado), fora da passagem das portas, sem atravessar parede, com lado livre
        var body = FurnitureBody.Of(catalog.Find(item.Object), cell, facing);
        var walls = rooms.Blocked[floor];
        if (FurniturePlacement.Refusal(body, floorCells, others, doorways, walls, walkable, needWall: item.Wall) is { } geometry) return geometry;
        for (int i = 0; i < body.Width; i++)
            for (int j = 0; j < body.Depth; j++)
                if (item.Rooms is { Count: > 0 } allowed && rooms.RoomAt(floor, body.At(i, j)) is { Kind: { } kind } && !allowed.Contains(kind))
                    return $"esse móvel só vai em: {string.Join(", ", allowed)}";

        var blocked = on.Blocked; // a pegada não pisa em outra peça (Refusal), então tirar as células dela devolve o conjunto como estava
        for (int i = 0; i < body.Width; i++)
            for (int j = 0; j < body.Depth; j++) blocked.Add(body.At(i, j));
        string? refusal = null;
        for (int i = 0; refusal is null && i < pieces.Count; i++) // a peça nova não pode deixar outra sem lado livre
        {
            if (i == ignore || pieces[i].Spot is not { } other || other.Floor != floor || catalog.Find(item.Object)?.Near?.Contains(pieces[i].Id) == true) continue; // a cadeira junto da mesa não tira o acesso dela
            var neighbour = FurnitureBody.Of(catalog.Find(pieces[i].Id), other.Cell, other.Facing);
            if (FurniturePlacement.HasAccess(neighbour, others, walls, walkable) && !FurniturePlacement.HasAccess(neighbour, blocked, walls, walkable)) refusal = "tiraria o acesso de outro móvel";
        }

        if (refusal is null && start is { } from && !FurniturePlanner.AllReachable(walkable, blocked, from, walls)) refusal = "fecharia o caminho até a porta";
        for (int i = 0; i < body.Width; i++)
            for (int j = 0; j < body.Depth; j++) blocked.Remove(body.At(i, j));
        return refusal;
    }

    // ---------------- obra ----------------

    private static Result<HomeOutcome> Edge(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, string op,
        int floor, int ax, int ay, int bx, int by, bool commit)
    {
        var layout = BuildingLayoutCache.Of(building).Layout;
        var rooms = BuildingRooms.Of(building, catalog);
        if (floor < 0 || floor >= layout.FloorLayouts.Count) return Refuse("esse andar não existe");
        if (Math.Abs(ax - bx) + Math.Abs(ay - by) != 1) return Refuse("a parede fica entre duas células vizinhas");
        var edge = WallEdge.Between(new CellCoord(ax, ay), new CellCoord(bx, by));
        string state = HomeEditor.EdgeState(layout.FloorLayouts[floor], rooms.Floors[floor], edge);
        if (state is "none" or "outer") return Refuse(state == "none" ? "fora da planta" : "a parede de fora não muda");
        (string need, string result, long price, string wrong) = op switch
        {
            "wall" => ("open", "wall", home.Build.Wall, state == "door" ? "tem uma porta aí: feche-a antes" : "já é parede"),
            "open" => ("wall", "open", home.Build.Demolish, state == "door" ? "é uma porta" : "não há parede aí"),
            "door" => ("wall", "door", home.Build.Door, state == "door" ? "já é porta" : "só se abre porta em parede"),
            _ => ("door", "wall", home.Build.Wall, "não há porta aí"),
        };
        if (state != need) return Refuse(wrong);

        var simulated = building.Edit?.Copy() ?? new HomeEdit();
        simulated.Edges.RemoveAll(e => e.Floor == floor && e.Edge == edge);
        simulated.Edges.Add(new EdgeEdit(floor, edge.A.X, edge.A.Y, edge.B.X, edge.B.Y, result));
        var after = BuildingRooms.With(building, simulated, catalog).Rooms.Floors[floor]; // #1365: vale também no andar que o morador levantou
        var pieces = HomeFurniture.Of(building, catalog);
        var taken = Occupied(building, catalog, pieces, floor);
        if (HomeEditor.Unreached(layout.FloorLayouts[floor], after, taken) is > 0 and var cut && cut > HomeEditor.Unreached(layout.FloorLayouts[floor], rooms.Floors[floor], taken)) return Refuse("deixaria parte da casa sem caminho até a porta");
        if (result == "wall" && HomeBuilding.Splits(pieces, catalog, floor, edge) is { } piece) return Refuse($"a parede atravessaria: {catalog.Find(piece)?.Name ?? piece}");
        if (Pay(world, npc, home, price, commit, "a obra") is { } refusal) return Refuse(refusal);
        if (!commit) return Ok(price, 0, op switch { "wall" => "Levantar parede", "open" => "Derrubar parede", "door" => "Abrir porta", _ => "Fechar porta" });

        var edit = Editable(world, building);
        edit.Edges.RemoveAll(e => e.Floor == floor && e.Edge == edge);
        edit.Edges.Add(new EdgeEdit(floor, edge.A.X, edge.A.Y, edge.B.X, edge.B.Y, result));
        Touched(world, building);
        return Ok(price, 0, op switch { "wall" => "Parede levantada", "open" => "Parede derrubada", "door" => "Porta aberta", _ => "Porta fechada" });
    }

    /// <summary>Amplia a casa com o retângulo de <paramref name="w"/>×<paramref name="h"/> células a partir de (<paramref name="x"/>, <paramref name="y"/>) (#272: um anexo de uma vez; 1×1 é a ampliação de sempre). Tudo ou nada: cada célula
    /// vale como a ampliação de uma (encostada na casa ou na célula nova anterior, dentro do lote, sem rua nem outro prédio, fora da frente da porta, no tamanho máximo, até <c>maxExtraCells</c>); a primeira que falha recusa e diz qual e por quê.
    /// O preço é <c>Home.build.cell</c> por célula, pago à loja (sem dinheiro, recusa com o valor). A célula nova se junta ao cômodo vizinho (ampliar o banheiro é ampliar junto dele).</summary>
    private static Result<HomeOutcome> Extend(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, int x, int y, int w, int h, bool commit)
    {
        if (w < 1 || h < 1 || w * h > MaxAnnexCells) return Refuse($"a ampliação vai de 1 a {MaxAnnexCells} células de uma vez");
        if (Grow(world, building, home, x, y, w, h, out var added) is { } outside) return Refuse(outside);
        long price = home.Build.Cell * added.Count;
        if (Pay(world, npc, home, price, commit, added.Count > 1 ? $"a ampliação de {added.Count} células" : "a ampliação") is { } refusal) return Refuse(refusal);
        if (!commit) return Ok(price, 0, added.Count > 1 ? $"Ampliar a casa em {added.Count} células" : "Ampliar a casa");

        var edit = Editable(world, building);
        foreach (var cell in added) edit.Cells.Add(cell);
        Touched(world, building);
        Building.TouchLayoutVersion();
        return Ok(price, 0, added.Count > 1 ? $"Casa ampliada em {added.Count} células" : "Casa ampliada");
    }

    /// <summary>As células novas do retângulo, na ordem em que encostam na casa, ou por que ele não vale; não muda nada.</summary>
    internal static string? Grow(WorldState world, Building building, HomeCatalog home, int x, int y, int w, int h, out List<CellCoord> added)
    {
        added = [];
        if (w < 1 || h < 1 || w > BuildingShape.MaxSide || h > BuildingShape.MaxSide) return $"a ampliação vai de 1 a {MaxAnnexCells} células de uma vez";
        var layout = BuildingLayoutCache.Of(building).Layout;
        var cells = layout.FloorLayouts[0].Cells.Select(c => c.Cell).ToHashSet();
        var doorOutside = (layout.FloorLayouts[0].Doors ?? []).SelectMany(d => new[] { d.A, d.B }).FirstOrDefault(c => !cells.Contains(c));
        bool hasDoor = layout.FloorLayouts[0].Doors is { Count: > 0 };
        var origin = building.Position!.Value;
        int extra = building.Edit?.Cells.Count ?? 0;
        var pending = new List<CellCoord>();
        for (int dy = 0; dy < h; dy++)
            for (int dx = 0; dx < w; dx++)
                if (!cells.Contains(new CellCoord(x + dx, y + dy))) pending.Add(new CellCoord(x + dx, y + dy));
        // (o anexo pode encostar em células que já são casa: só as novas contam)
        if (pending.Count > MaxAnnexCells) return $"a ampliação vai de 1 a {MaxAnnexCells} células de uma vez";
        if (pending.Count == 0 && w * h == 1) return "aí já é casa";
        while (pending.Count > 0)
        {
            int next = pending.FindIndex(c => HomeEditor.Around.Any(d => cells.Contains(new CellCoord(c.X + d.X, c.Y + d.Y)))); // a próxima célula que encosta na casa (ou no anexo já aceito)
            var cell = pending[next < 0 ? 0 : next];
            string where = w * h > 1 ? $" (célula {cell.X},{cell.Y})" : "";
            if (next < 0) return $"a ampliação começa encostada na casa{where}";
            if (ExtendCellRefusal(world, building, home, cells, origin, extra + added.Count, hasDoor, doorOutside, cell) is { } why) return why + where;
            pending.Remove(cell);
            cells.Add(cell);
            added.Add(cell);
        }

        if (added.Count == 0) return "aí já é casa";
        return null;
    }

    /// <summary>#274: por que a célula <paramref name="cell"/> (já encostada na casa) não pode virar casa agora, ou nulo se pode: o lote cheio, a frente da porta, o tamanho máximo, o lote que não vai até aí ou a rua. A mesma regra de <see cref="Extend"/>,
    /// também para o motor dizer ao modo construção para que lado dá para ampliar (<see cref="ExtendOptions"/>), sem o cliente tentar no escuro.</summary>
    internal static string? ExtendCellRefusal(WorldState world, Building building, HomeCatalog home, HashSet<CellCoord> cells, CellCoord origin, int extra, bool hasDoor, CellCoord doorOutside, CellCoord cell)
    {
        if (extra >= home.Build.MaxExtraCells) return "o lote não comporta mais ampliação";
        if (hasDoor && cell == doorOutside) return "a frente da porta fica livre";
        var xs = cells.Select(c => c.X).Concat([cell.X]);
        var ys = cells.Select(c => c.Y).Concat([cell.Y]);
        if (xs.Max() - xs.Min() + 1 > BuildingShape.MaxSide || ys.Max() - ys.Min() + 1 > BuildingShape.MaxSide) return "a casa não pode passar do tamanho máximo";
        var worldCell = new CellCoord(origin.X + cell.X, origin.Y + cell.Y);
        if (!PlayerGround.Walkable(world, worldCell) || PlayerGround.At(world, worldCell) is not null) return "o lote não vai até aí (rua, outro prédio ou fora do mapa)";
        if (LivingWorld.Simulation.Cities.HillGround.Takes(world, worldCell) || world.Mines?.KeepsClear(worldCell) == true) return "a mina ou a gruta está aí"; // #308
        if (world.Graves?.Any(g => Burials.CellOf(g) == worldCell) == true) return "há um túmulo aí"; // #1461
        if (world.Ground is { } ground && ground.IndexOf(worldCell) is var at and >= 0 && ground.PavingAt(at) != GroundSurface.None) return "a rua está aí";
        return null;
    }

    /// <summary>#274: para que lado dá para ampliar a casa, lido do motor (nada de tentativa e erro no cliente). Cada lado (<c>n</c>, <c>s</c>, <c>l</c>, <c>o</c>: o eixo do mundo, y para baixo) traz as células de piso de fora encostadas na casa
    /// que o motor aceitaria numa ampliação de uma célula e, sem nenhuma, o motivo da primeira recusa.</summary>
    public static IReadOnlyList<HomeExtendSide> ExtendOptions(WorldState world, Building building, HomeCatalog home)
    {
        var layout = BuildingLayoutCache.Of(building).Layout;
        var cells = layout.FloorLayouts[0].Cells.Select(c => c.Cell).ToHashSet();
        var doorOutside = (layout.FloorLayouts[0].Doors ?? []).SelectMany(d => new[] { d.A, d.B }).FirstOrDefault(c => !cells.Contains(c));
        bool hasDoor = layout.FloorLayouts[0].Doors is { Count: > 0 };
        var origin = building.Position!.Value;
        int extra = building.Edit?.Cells.Count ?? 0;
        var sides = new (string Id, string Label, int Dx, int Dy)[] { ("n", "norte", 0, -1), ("s", "sul", 0, 1), ("l", "leste", 1, 0), ("o", "oeste", -1, 0) };
        var result = new List<HomeExtendSide>();
        foreach (var (id, label, dx, dy) in sides)
        {
            var ok = new List<HomeCellView>();
            string? why = null;
            foreach (var c in cells.OrderBy(c => c.Y).ThenBy(c => c.X))
            {
                var next = new CellCoord(c.X + dx, c.Y + dy);
                if (cells.Contains(next) || ok.Any(o => o.X == next.X && o.Y == next.Y)) continue;
                string? refusal = ExtendCellRefusal(world, building, home, cells, origin, extra, hasDoor, doorOutside, next);
                if (refusal is null) ok.Add(new HomeCellView(next.X, next.Y)); else why ??= refusal;
            }

            result.Add(new HomeExtendSide(id, label, ok, ok.Count > 0 ? null : why ?? "não há onde ampliar"));
        }

        return result;
    }

    /// <summary>O anexo de uma vez não passa de tantas células (o resto vai em mais de uma obra).</summary>
    private const int MaxAnnexCells = 12;

    private static Result<HomeOutcome> Paint(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, string kind, int floor, int x, int y,
        string paintId, bool commit)
    {
        if (home.Paint(paintId) is not { } paint) return Refuse("essa tinta não existe");
        if (paint.Kind != kind) return Refuse(kind == "floor" ? "essa tinta é de parede" : "essa tinta é de piso");
        var layout = BuildingLayoutCache.Of(building).Layout;
        var rooms = BuildingRooms.Of(building, catalog);
        if (floor < 0 || floor >= layout.FloorLayouts.Count) return Refuse("esse andar não existe");
        if (rooms.RoomAt(floor, new CellCoord(x, y)) is not { } room) return Refuse("aí não há cômodo");
        var inRoom = room.Cells.ToHashSet();
        var marks = new List<PaintMark>();
        if (kind == "floor")
            foreach (var cell in room.Cells) marks.Add(new PaintMark("floor", floor, cell.X, cell.Y, 0, 0, paintId));
        else
        {
            var closed = rooms.Blocked[floor];
            var seen = new HashSet<WallEdge>();
            foreach (var cell in room.Cells)
                foreach (var d in HomeEditor.Around)
                {
                    var next = new CellCoord(cell.X + d.X, cell.Y + d.Y);
                    var edge = WallEdge.Between(cell, next);
                    if (!inRoom.Contains(next) && closed.Contains(edge) && seen.Add(edge)) marks.Add(new PaintMark("wall", floor, edge.A.X, edge.A.Y, edge.B.X, edge.B.Y, paintId));
                }
        }

        if (marks.Count == 0) return Refuse("esse cômodo não tem o que pintar");
        bool same = marks.All(m => building.Edit?.Paints.Any(p => Same(p, m) && p.Paint == paintId) == true);
        if (same) return Refuse("já está pintado assim");
        long price = paint.Price * marks.Count;
        if (Pay(world, npc, home, price, commit, "a pintura") is { } refusal) return Refuse(refusal);
        if (!commit) return Ok(price, 0, $"Pintar de {paint.Name}");

        var edit = Editable(world, building);
        foreach (var mark in marks)
        {
            edit.Paints.RemoveAll(p => Same(p, mark));
            edit.Paints.Add(mark);
        }

        Touched(world, building);
        return Ok(price, 0, $"Pintou de {paint.Name}");
    }

    internal static bool Same(PaintMark a, PaintMark b) => a.Kind == b.Kind && a.Floor == b.Floor && a.X == b.X && a.Y == b.Y && a.BX == b.BX && a.BY == b.BY;

    /// <summary>Quanto se paga à obra: da carteira para o caixa do empreiteiro (a loja de móveis). Nulo se pode; o motivo se não.</summary>
    internal static string? Pay(WorldState world, Npc npc, HomeCatalog home, long price, bool commit, string what)
    {
        if (price <= 0) return null; // #1365: o que não custa não precisa de loja
        if (Shop(world, home) is not { } shop) return "não há loja de móveis no bairro para fazer a obra";
        if (npc.Wallet.Amount < price) return $"falta dinheiro: {what} custa {price}, você tem {npc.Wallet.Amount}";
        if (!commit) return null;
        npc.TryDebitWallet(new Money(price));
        shop.CreditTreasury(new Money(price));
        return null;
    }

    private static HashSet<CellCoord> Occupied(Building building, ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, int floor)
    {
        var cells = HomeFurniture.CellsOf(pieces, catalog, floor);
        return cells;
    }

    internal static HomeEdit Editable(WorldState world, Building building)
    {
        building.Edit ??= new HomeEdit();
        return building.Edit;
    }

    internal static void Touched(WorldState world, Building building)
    {
        building.Edit!.Touch();
        world.TouchBuildings();
    }
}
