using System.Runtime.CompilerServices;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Simulation.Cities;

namespace LivingWorld.Simulation.Objects;

/// <summary>Peça de mobília com o lugar que o motor lhe deu (<see cref="FurniturePlanner"/>); <c>Spot</c> nulo = não coube sem fechar o caminho.</summary>
public sealed record HomePiece(string Id, int Variation, FurnitureSpot? Spot);

/// <summary>#237: a mobília de um prédio e onde ela fica, decidida pelo motor (antes o cliente sorteava a célula por conta própria e a cama
/// podia cair na porta). Primeiro a mobília do catálogo para o tipo do prédio, na ordem dele (índice = posição na lista, base da variação),
/// depois as camas de hospedagem que couberam. Função pura da planta e do catálogo. #516: a lista do catálogo é a mobília do térreo, a dos andares de cima
/// (<c>"&lt;tipo&gt;@up"</c>) e as camas da gente da casa (<c>FamilyBeds</c>): o lugar de todas elas, até o máximo do dado, é decidido uma vez (o quarto de baixo
/// primeiro, o que não couber vai para cima) e a que ainda não foi posta fica sem lugar, então pôr mais uma não muda o índice nem o lugar de nenhuma outra.</summary>
public static class HomeFurniture
{
    private sealed record Plan(ObjectCatalog Catalog, CachedBuildingLayout Origin, int Version, int FamilyBeds, IReadOnlyList<HomePiece> Pieces);

    private static readonly ConditionalWeakTable<Building, Plan> Cache = new();

    /// <summary>#894: o plano da casa (o lugar de cada peça, e o de todas as camas da gente dela) não depende de quantas camas já foram postas nem do que o morador mudou: guardado à parte, pôr uma cama a
    /// mais não refaz a conta.</summary>
    private sealed record Layout(ObjectCatalog Catalog, CachedBuildingLayout Origin, IReadOnlyList<HomePiece> Pieces, int FamilyStart, int FamilyMax);

    private static readonly ConditionalWeakTable<Building, Layout> Layouts = new();

    /// <summary>Mobília do prédio com <paramref name="lodgingBeds"/> camas de hospedagem (0 = só a do catálogo; esse caso fica em cache).</summary>
    public static IReadOnlyList<HomePiece> Of(Building building, ObjectCatalog catalog, int lodgingBeds = 0)
    {
        if (lodgingBeds != 0) return Compute(building, catalog, lodgingBeds);
        var origin = BuildingLayoutCache.BaseOf(building); // #154: o prédio que ganha lote pode virar de lado, e a mobília vira com ele
        int version = building.Edit?.Version ?? -1;
        if (Cache.TryGetValue(building, out var cached) && ReferenceEquals(cached.Catalog, catalog) && ReferenceEquals(cached.Origin, origin) && cached.Version == version
            && cached.FamilyBeds == building.FamilyBeds) return cached.Pieces;
        if (!Layouts.TryGetValue(building, out var plan) || !ReferenceEquals(plan.Catalog, catalog) || !ReferenceEquals(plan.Origin, origin))
        {
            if (plan is not null && ReferenceEquals(plan.Origin, origin) && SameFurniture(building, plan, catalog)) plan = plan with { Catalog = catalog };
            else
            {
                var (all, familyStart, familyMax, _) = Planned(building, catalog, 0);
                plan = new Layout(catalog, origin, all, familyStart, familyMax);
            }

            Layouts.AddOrUpdate(building, plan);
        }

        var pieces = Finished(building, catalog, plan.Pieces, plan.FamilyStart, plan.FamilyMax);
        Cache.AddOrUpdate(building, new Plan(catalog, origin, version, building.FamilyBeds, pieces));
        return pieces;
    }

    /// <summary>#1534: o catálogo ganhou uma peça (um invento, um molde) e nada do que o plano desta casa leu mudou: o plano é o mesmo, e refazê-lo em todas as casas a cada invento pesava.</summary>
    private static bool SameFurniture(Building building, Layout plan, ObjectCatalog catalog)
    {
        var old = plan.Catalog;
        if (!ReferenceEquals(old.Rooms, catalog.Rooms) || !ReferenceEquals(old.Home?.Build, catalog.Home?.Build) || old.FamilyBedsFor(building) != catalog.FamilyBedsFor(building)
            || !Same(old.FurnishingFor(building), catalog.FurnishingFor(building)) || !Same(old.UpperFurnishingFor(building), catalog.UpperFurnishingFor(building))
            || !Same(old.RepeatedFurnishingFor(building, false), catalog.RepeatedFurnishingFor(building, false)) || !Same(old.RepeatedFurnishingFor(building, true), catalog.RepeatedFurnishingFor(building, true))) return false;
        foreach (var piece in plan.Pieces)
            if (!ReferenceEquals(old.Find(piece.Id), catalog.Find(piece.Id))) return false;
        return true;

        static bool Same(IReadOnlyList<string> a, IReadOnlyList<string> b) => ReferenceEquals(a, b) || a.Count == 0 && b.Count == 0;
    }

    private static IReadOnlyList<HomePiece> Compute(Building building, ObjectCatalog catalog, int lodgingBeds)
    {
        var (planned, familyStart, familyMax, lodging) = Planned(building, catalog, lodgingBeds);
        var result = Finished(building, catalog, planned, familyStart, familyMax);
        result.AddRange(lodging);
        return result;
    }

    /// <summary>O plano com as camas que já foram postas e o que o morador mudou.</summary>
    private static List<HomePiece> Finished(Building building, ObjectCatalog catalog, IReadOnlyList<HomePiece> planned, int familyStart, int familyMax)
    {
        var result = new List<HomePiece>(planned);
        for (int i = building.FamilyBeds; i < familyMax; i++) result[familyStart + i] = result[familyStart + i] with { Spot = null };
        ApplyEdit(building, result);
        if (building.Edit is not null) YieldToEdits(building, catalog, result, planned.Count); // #1234: nem a peça que ganhou lugar depois
        return result;
    }

    private static (List<HomePiece> Pieces, int FamilyStart, int FamilyMax, List<HomePiece> Lodging) Planned(Building building, ObjectCatalog catalog, int lodgingBeds)
    {
        // #264: o planejador trabalha na planta e nos cômodos de ORIGEM (a obra do morador não reembaralha a mobília do catálogo); a compra, a venda e a mudança entram por cima
        var layout = BuildingLayoutCache.BaseOf(building).Layout;
        var rooms = BuildingRooms.BaseOf(building, catalog);
        long seed = building.Id.Value * 31 + building.BuildingTypeId;
        var furnishing = catalog.FurnishingFor(building, swapped: false); // #1505: o lugar é o do móvel da lista; o da troca entra nele
        var upper = catalog.UpperFurnishingFor(building, swapped: false);
        var family = catalog.FamilyBedsFor(building);
        int familyMax = family?.Max ?? 0;
        var result = new List<HomePiece>();
        if (building.Shape?.Plan is { } drawn) // #46: os móveis onde o jogador os pôs; o interior é o declarado, sem cama de hospedagem a mais
        {
            var spots = drawn.SpotsAt(building.Orientation ?? BuildingFootprintGenerator.DerivedOrientation(building.Id, building.BuildingTypeId));
            for (int slot = 0; slot < furnishing.Count; slot++)
                result.Add(new HomePiece(furnishing[slot], ObjectVariation.Index(catalog.Find(furnishing[slot])?.VariationSeed ?? 0, slot), spots[slot]));
            return (result, result.Count, 0, []); // o que o morador mudou entra depois (`Finished`)
        }

        // as camas de hospedagem tomam os primeiros lugares do térreo; a mobília do catálogo fica com o que sobra, e as camas da gente da casa com o fim.
        // #226: cada peça só vai para os cômodos que atendem ao uso dela (o que o catálogo declara), senão para qualquer um
        string[] onGround = [.. Enumerable.Repeat("bed", lodgingBeds), .. furnishing, .. Enumerable.Repeat(family?.Object ?? "", familyMax)];
        // #266: com cômodos no catálogo (ou pegada declarada) cada peça entra com a pegada dela; sem isso, o plano de uma célula por peça de sempre
        bool footprints = catalog.Rooms is not null || onGround.Concat(upper).Any(id => SizeOf(catalog, id) != (1, 1));
        var near = NearOf(catalog, furnishing, lodgingBeds, familyMax);
        var roomsOf = new Dictionary<(int Floor, string Id), IReadOnlySet<CellCoord>?>();
        var ground = PlanFloor(0, onGround, near);
        if (layout.Floors == 1) ground = HomeEssentials.Yield(catalog, onGround, ground, near, (ids, close, rooms, must) => PlanFloor(0, ids, close, rooms, must)); // #1234: sem andar de cima para onde levar, quem cede é o que não faz falta
        for (int slot = 0; slot < furnishing.Count; slot++) result.Add(Piece(furnishing[slot], slot, ground[lodgingBeds + slot]));

        // #516: os andares de cima: os leitos que faltam, a mobília de cima e as camas da gente da casa que não couberam no quarto de baixo, nessa ordem (as camas são reservadas até o máximo do dado: antes da mobília, tomavam o lugar do banco)
        int remaining = lodgingBeds - ground.Take(lodgingBeds).Count(s => s is not null);
        var familySpots = ground.Skip(lodgingBeds + furnishing.Count).Where(s => s is not null).ToList();
        var upperSpots = new FurnitureSpot?[upper.Count];
        // #1147: a peça do térreo que não coube nele (o fogão da casa de 4 x 4) sobe também, por último: sem fogão, o arroz da despensa não vira comida e a casa passava fome com o andar de cima vazio
        var homeless = Enumerable.Range(0, furnishing.Count).Where(i => ground[lodgingBeds + i] is null).ToList();
        var lodgingUp = new List<FurnitureSpot>();
        for (int floor = 1; floor < layout.Floors; floor++)
        {
            int beds = remaining, kin = familyMax - familySpots.Count;
            var left = Enumerable.Range(0, upper.Count).Where(i => upperSpots[i] is null).ToList();
            if (beds + kin + left.Count + homeless.Count == 0) break;
            var spots = PlanFloor(floor, [.. Enumerable.Repeat("bed", beds), .. left.Select(i => upper[i]), .. Enumerable.Repeat(family?.Object ?? "", kin), .. homeless.Select(i => furnishing[i])], null);
            for (int i = 0; i < spots.Count; i++)
            {
                if (spots[i] is not { } spot) continue;
                if (i < beds) { lodgingUp.Add(spot); remaining--; }
                else if (i < beds + left.Count) upperSpots[left[i - beds]] = spot;
                else if (i < beds + left.Count + kin) familySpots.Add(spot);
                else { int slot = homeless[i - beds - left.Count - kin]; result[slot] = result[slot] with { Spot = spot }; }
            }

            homeless.RemoveAll(slot => result[slot].Spot is not null);
        }

        for (int i = 0; i < upper.Count; i++) result.Add(Piece(upper[i], furnishing.Count + i, upperSpots[i]));
        var (here, above) = (catalog.FurnishingFor(building), catalog.UpperFurnishingFor(building));
        if (catalog.Swaps is not null)
            for (int i = 0; i < result.Count; i++)
                if ((i < here.Count ? here[i] : above[i - here.Count]) is var own && own != result[i].Id) result[i] = Piece(own, i, result[i].Spot);
        Repeat();
        int familyStart = result.Count;
        for (int i = 0; i < familyMax; i++) result.Add(Piece(family!.Object, familyStart + i, i < familySpots.Count ? familySpots[i] : null));
        var lodging = new List<HomePiece>();
        for (int i = 0; i < lodgingBeds; i++)
            if (ground[i] is { } spot) lodging.Add(new HomePiece("bed", 0, spot));
        foreach (var spot in lodgingUp) lodging.Add(new HomePiece("bed", 0, spot));
        return (result, familyStart, familyMax, lodging);

        // #1369: o prédio alto: o andar que se repete é planejado uma vez e copiado; o último pode ter o dele
        void Repeat()
        {
            IReadOnlyList<FurnitureSpot?>? each = null;
            for (int floor = 1; floor < layout.Floors; floor++)
            {
                bool top = floor > 1 && floor == layout.Floors - 1;
                var ids = catalog.RepeatedFurnishingFor(building, top, floor, swapped: false);
                if (ids.Count == 0) continue;
                bool own = top && !ReferenceEquals(ids, catalog.RepeatedFurnishingFor(building, false, swapped: false));
                var spots = own ? PlanFloor(floor, [.. ids], NearOf(catalog, ids, 0, 0)) : each ??= PlanFloor(floor, [.. ids], NearOf(catalog, ids, 0, 0));
                var worn = catalog.RepeatedFurnishingFor(building, top, floor);
                for (int i = 0; i < ids.Count; i++) result.Add(Piece(worn[i], i, spots[i] is { } spot ? spot with { Floor = floor } : null));
            }
        }

        HomePiece Piece(string id, int slot, FurnitureSpot? spot) => new(id, ObjectVariation.Index(catalog.Find(id)?.VariationSeed ?? 0, slot), spot);

        IReadOnlyList<FurnitureSpot?> PlanFloor(int floor, string[] ids, IReadOnlyList<IReadOnlyList<int>?>? near, IReadOnlyList<string>? lastIn = null, IReadOnlyList<bool>? must = null)
        {
            var wanted = ids.Select(id => roomsOf.TryGetValue((floor, id), out var cells) ? cells : roomsOf[(floor, id)] = RoomCells(rooms.Floors[floor], catalog, id)).ToList();
            if (lastIn is not null) wanted[^1] = rooms.Floors[floor].Rooms.Where(r => lastIn.Contains(r.Kind)).SelectMany(r => r.Cells).ToHashSet();
            return footprints
                ? FurniturePlanner.Plan(layout, rooms.Floors[floor], floor, ids.Length, seed, wanted, ids.Select(id => SizeOf(catalog, id)).ToList(), near, PlacesOf(catalog, ids), must)
                : FurniturePlanner.Plan(layout, rooms.Floors[floor], floor, ids.Length, seed, wanted);
        }
    }

    /// <summary>#516, #1234: a peça do plano (o móvel do catálogo ou a cama da gente da casa) cujo lugar o morador já ocupou com outra, comprada ou mudada, não aparece em cima dela. Entre si as do plano
    /// nunca se sobrepõem, então basta olhar o que ele pôs.</summary>
    private static void YieldToEdits(Building building, ObjectCatalog catalog, List<HomePiece> pieces, int planned)
    {
        var edit = building.Edit!;
        if (edit.Moved.Count == 0 && edit.Added.Count == 0 && edit.Stair is null) return;
        var taken = new HashSet<(int, CellCoord)>();
        void Take(int piece)
        {
            if (piece < 0 || piece >= pieces.Count || pieces[piece].Spot is not { } at) return;
            foreach (var cell in FurnitureBody.Of(catalog.Find(pieces[piece].Id), at.Cell, at.Facing).Cells) taken.Add((at.Floor, cell));
        }

        foreach (var move in edit.Moved) Take(move.Piece);
        for (int i = planned; i < pieces.Count; i++) Take(i);
        for (int i = 0; i < planned; i++)
        {
            if (pieces[i].Spot is not { } spot || edit.Moved.Exists(m => m.Piece == i)) continue;
            foreach (var cell in FurnitureBody.Of(catalog.Find(pieces[i].Id), spot.Cell, spot.Facing).Cells)
                if (edit.Stair == cell || taken.Contains((spot.Floor, cell))) // #1365: nem em cima da escada que ele levantou
                {
                    pieces[i] = pieces[i] with { Spot = null };
                    break;
                }
        }
    }

    /// <summary>#1365: as células que o plano da casa guarda para as camas da gente dela no andar, postas ou não.</summary>
    internal static HashSet<CellCoord> FamilyBedCells(Building building, ObjectCatalog catalog, int floor)
    {
        var (all, start, max, _) = Planned(building, catalog, 0);
        return CellsOf(all.GetRange(start, max), catalog, floor);
    }

    /// <summary>#264: por cima da mobília do catálogo, o que o morador fez: a peça vendida some (o índice fica), a movida muda de lugar e as compradas entram no fim, na ordem da compra.</summary>
    private static void ApplyEdit(Building building, List<HomePiece> pieces)
    {
        if (building.Edit is not { } edit) return;
        foreach (var move in edit.Moved)
            if (move.Piece >= 0 && move.Piece < pieces.Count)
                pieces[move.Piece] = pieces[move.Piece] with { Spot = new FurnitureSpot(move.Floor, new CellCoord(move.X, move.Y), move.Facing) };
        foreach (var gone in edit.Removed)
            if (gone >= 0 && gone < pieces.Count) pieces[gone] = pieces[gone] with { Spot = null };
        foreach (var bought in edit.Added)
            pieces.Add(new HomePiece(bought.Id, bought.Variation, bought.Gone ? null : new FurnitureSpot(bought.Floor, new CellCoord(bought.X, bought.Y), bought.Facing)));
    }

    /// <summary>#266: por peça (as camas de hospedagem primeiro), os índices das peças anteriores do catálogo junto das quais ela prefere ficar (<c>near</c> do descritor).</summary>
    private static IReadOnlyList<IReadOnlyList<int>?> NearOf(ObjectCatalog catalog, IReadOnlyList<string> furnishing, int lodgingBeds, int familyBeds)
    {
        var list = new List<IReadOnlyList<int>?>(Enumerable.Repeat<IReadOnlyList<int>?>(null, lodgingBeds));
        for (int i = 0; i < furnishing.Count; i++)
        {
            var near = catalog.Find(furnishing[i])?.Near;
            list.Add(near is null ? null : [.. Enumerable.Range(0, i).Where(j => near.Contains(furnishing[j])).Select(j => lodgingBeds + j)]);
        }

        list.AddRange(Enumerable.Repeat<IReadOnlyList<int>?>(null, familyBeds));
        return list;
    }

    private static (int W, int D) SizeOf(ObjectCatalog catalog, string id) => ObjectFootprint.SizeOf(catalog.Find(id));

    /// <summary>#266: todas as células de piso que as peças do andar ocupam (a pegada de cada uma, no giro dela), com <paramref name="ignore"/> de fora.</summary>
    public static HashSet<CellCoord> CellsOf(IReadOnlyList<HomePiece> pieces, ObjectCatalog catalog, int floor, int ignore = -1)
    {
        var cells = new HashSet<CellCoord>();
        for (int i = 0; i < pieces.Count; i++)
            if (i != ignore && pieces[i].Spot is { } spot && spot.Floor == floor)
                foreach (var cell in FurnitureBody.Of(catalog.Find(pieces[i].Id), spot.Cell, spot.Facing).Cells) cells.Add(cell);
        return cells;
    }

    /// <summary>Quantas peças do catálogo do tipo de prédio há (as compradas vêm depois delas na mobília); #516: com as dos andares de cima e as camas da gente da casa, postas ou não.</summary>
    public static int BaseCount(Building building, ObjectCatalog catalog) =>
        FamilyBedStart(building, catalog) + (catalog.FamilyBedsFor(building)?.Max ?? 0);

    /// <summary>#516: o índice da primeira cama da gente da casa na mobília.</summary>
    internal static int FamilyBedStart(Building building, ObjectCatalog catalog) =>
        catalog.FurnishingFor(building).Count + catalog.UpperFurnishingFor(building).Count + RepeatedCount(building, catalog);

    private static int RepeatedCount(Building building, ObjectCatalog catalog)
    {
        int floors = BuildingLayoutCache.BaseOf(building).Layout.Floors;
        if (floors < 2) return 0;
        int each = catalog.RepeatedFurnishingFor(building, top: false).Count;
        return floors == 2 ? each : each * (floors - 2) + catalog.RepeatedFurnishingFor(building, top: true).Count;
    }

    private static string?[]? PlacesOf(ObjectCatalog catalog, string[] ids)
    {
        string?[]? places = null;
        for (int i = 0; i < ids.Length; i++)
            if (catalog.Find(ids[i])?.Place is { } place) (places ??= new string?[ids.Length])[i] = place;
        return places;
    }

    /// <summary>As células dos cômodos do andar que atendem a algum uso do objeto (pontos de uso com ação, no catálogo, contra os usos do cômodo); nulo = sem
    /// restrição (objeto sem uso declarado, andar sem divisão ou nenhum cômodo que o atenda). Os cômodos nomeados da peça (<c>rooms</c>) vêm antes; sem
    /// nenhum deles no andar, a regra do uso.</summary>
    private static IReadOnlySet<CellCoord>? RoomCells(FloorRooms floor, ObjectCatalog catalog, string objectId)
    {
        if (floor.Rooms.Count < 2 || catalog.Rooms is not { } roomCatalog || catalog.Find(objectId) is not { } descriptor) return null;
        if (descriptor.Rooms is { Count: > 0 } named) // #255: o cenário diz em que cômodos a peça fica (o chuveiro no banheiro)
        {
            var byName = new HashSet<CellCoord>();
            foreach (var room in floor.Rooms)
                if (named.Contains(room.Kind))
                    foreach (var cell in room.Cells) byName.Add(cell);
            if (byName.Count > 0) return byName;
            // #251: o prédio não tem o cômodo nomeado (a oficina sem cozinha): vale a regra do uso, não peça solta em qualquer cômodo
        }

        var uses = descriptor.UsePoints.Where(p => p.Action is not null).Select(p => p.Action!.Value).ToHashSet();
        if (uses.Count == 0) return Elsewhere();
        var cells = new HashSet<CellCoord>();
        foreach (var room in floor.Rooms)
            if (roomCatalog.Kinds.FirstOrDefault(k => k.Id == room.Kind) is { } kind && kind.Uses.Any(uses.Contains))
                foreach (var cell in room.Cells) cells.Add(cell);
        return cells.Count > 0 ? cells : Elsewhere();

        // #1505: sem cômodo certo, qualquer um que aceite a peça dos outros; nulo = todos aceitam
        IReadOnlySet<CellCoord>? Elsewhere()
        {
            bool Closed(Room room) => roomCatalog.Kinds.FirstOrDefault(k => k.Id == room.Kind) is { OwnOnly: true };
            return !floor.Rooms.Any(Closed) || floor.Rooms.All(Closed) ? null : floor.Rooms.Where(r => !Closed(r)).SelectMany(r => r.Cells).ToHashSet();
        }
    }

    /// <summary>O cômodo (tipo do catálogo) em que está o lugar, ou nulo sem divisão; só leitura, para o cliente e para os testes.</summary>
    public static string? RoomOf(Building building, ObjectCatalog? catalog, FurnitureSpot spot) =>
        BuildingRooms.Of(building, catalog).RoomAt(spot.Floor, spot.Cell)?.Kind;

    /// <summary>Lugares das camas do catálogo (peças que atendem a dormir), por andar e na ordem da mobília; vazio sem cama.</summary>
    public static IReadOnlyList<FurnitureSpot> BedSpots(Building building, ObjectCatalog catalog)
    {
        var beds = new List<FurnitureSpot>();
        foreach (var piece in Of(building, catalog))
            if (piece.Spot is { } spot && catalog.Find(piece.Id) is { } descriptor
                && descriptor.UsePoints.Any(p => p.Action == (int)ActionType.Sleep))
                beds.Add(spot);
        return beds;
    }
}
