using System.Text.Json.Serialization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1534: uma peça na lista do jogador (a arara da loja ou a peça solta do guarda-roupa). <c>Verb</c>: o que fazer com ela (comprar, vestir). <c>Return</c>: o verbo de devolver, na loja em que foi comprada.</summary>
public sealed record FashionItem(string Verb, string Slot, string Shape, string Name, string Color, string Size, long Price, int Condition,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Print = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Return = null);

/// <summary>#1534: uma roupa montada do guarda-roupa: o verbo de vestir, o tipo, as peças e o estado dela.</summary>
public sealed record FashionOutfit(string Verb, string Name, IReadOnlyList<PartView> Parts, int Condition, bool Worn, bool Clean);

/// <summary>#1534: o que o jogador vê na loja de roupa ou diante do próprio guarda-roupa.</summary>
public sealed record FashionPanel(string Place, string Name, IReadOnlyList<FashionItem> Racks, IReadOnlyList<FashionItem> Spare, IReadOnlyList<FashionOutfit> Outfits, long Money);

/// <summary>#1534: a loja de roupa por dentro, para quem está lá: ver a arara, comprar, vestir no provador, devolver; e em casa, montar a roupa com as peças soltas. A arara, o preço, o estoque e o caixa são os
/// mesmos do NPC (<see cref="Fashion.Racks"/>, <see cref="Wardrobe"/>).</summary>
public static class FashionShop
{
    public const string Kind = "fashion", BuyPrefix = "buy:", ReturnPrefix = "return:", SwapPrefix = "swap:", WearPrefix = "wear:";

    /// <summary>A loja de roupa aberta em que a pessoa está, com as regras; nula fora de uma.</summary>
    private static Workplace? StoreAt(WorldState world, FashionRules rules, BuildingId? inside)
    {
        if (inside is not { } building) return null;
        foreach (var w in world.Workplaces.OrderBy(w => w.Id.Value))
            if (w.Building == building && !w.Closed && rules.StoreOf(w.LocationType.Id) is not null)
                return CareerWork.CatalogOf(world) is { } careers && !CareerWork.PlaceIsOpen(world, careers, w.LocationType.Id, world.CurrentDate.TotalMilliseconds) ? null : w;
        return null;
    }

    private static string Key(RackItem r) => $"{BuyPrefix}{r.Piece.Id}:{r.Color}:{r.Print}";

    private static FashionItem Item(FashionRules rules, string verb, GarmentPart part, long price, double condition, string? back = null)
    {
        var piece = rules.Find(part.Piece);
        return new(verb, piece?.Slot ?? "", piece?.Shape ?? "", piece?.Name ?? part.Piece, part.Color, part.Size, price, (int)Math.Round(condition), part.Print, back);
    }

    /// <summary>O painel do lugar: a loja em que está, ou o guarda-roupa de casa. Nulo fora dos dois ou sem moda no dado. <paramref name="id"/>: o da oferta (a loja; 0, em casa).</summary>
    public static (long Id, FashionPanel Panel)? PanelFor(WorldState world, Npc npc, BuildingId? inside, string storeName)
    {
        if (Wardrobe.Rules(world) is not { Fashion: { } rules, Shop: { } shop } clothes || npc.Wardrobe is not { } closet || inside is null) return null;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        var store = StoreAt(world, rules, inside);
        bool home = npc.Household is { } hid && world.FindHousehold(hid)?.Dwelling == inside;
        if (store is null && !home) return null;
        string size = Fashion.SizeOf(rules, npc, npc.AgeYears(world.CurrentDate));
        var racks = store is null ? [] : Fashion.Racks(world, rules, store, shop.Resource, nowMs).Select(r => Item(rules, Key(r), new GarmentPart(r.Piece.Id, r.Color, size, r.Print), r.Price, r.Condition)).ToList();
        var spare = (closet.Spare ?? []).Select(s => Item(rules, $"{SwapPrefix}{s.Id}", s.Part, s.Part.Paid, s.Condition, store is not null && CanReturn(world, rules, store, s, nowMs) ? $"{ReturnPrefix}{s.Id}" : null)).ToList();
        var outfits = new List<FashionOutfit>();
        foreach (var g in closet.Items)
            if (Fashion.View(rules, g) is { } parts && (g.Id == closet.Worn || home && g.Place == GarmentPlace.Closet))
                outfits.Add(new FashionOutfit($"{WearPrefix}{g.Id}", clothes.Find(g.Kind)?.Name ?? g.Kind, parts, (int)Math.Round(g.Condition), g.Id == closet.Worn, Wardrobe.DirtOf(clothes, closet, g, nowMs) < 1));
        return (store?.Id.Value ?? 0, new FashionPanel(store is null ? "home" : "store", store is null ? "" : storeName, racks, spare, outfits, npc.Wallet.Amount));
    }

    /// <summary>Os verbos que o painel oferece agora (a interação só aceita estes).</summary>
    public static IReadOnlyList<string> VerbsOf(FashionPanel panel) =>
        [.. panel.Racks.Select(r => r.Verb), .. panel.Spare.Select(s => s.Verb), .. panel.Spare.Select(s => s.Return).OfType<string>(), .. panel.Outfits.Where(o => !o.Worn && panel.Place == "home").Select(o => o.Verb)];

    private static bool CanReturn(WorldState world, FashionRules rules, Workplace store, SparePart s, long nowMs) =>
        s.Store == store.Id.Value && s.Part.Paid > 0 && nowMs - s.BoughtMs <= rules.ReturnDays * world.Calendar.HoursPerDay * (long)WorldMillis.PerHour && store.Treasury.Amount >= s.Part.Paid;

    /// <summary>Faz o que o verbo diz. Devolve o valor que mudou de mão e a frase, ou o motivo da recusa.</summary>
    public static (string? Error, long Value, string Note) Apply(WorldState world, TickContext ctx, Npc npc, long id, string verb)
    {
        if (Wardrobe.Rules(world) is not { Fashion: { } rules, Shop: { } shop } clothes || npc.Wardrobe is not { } closet) return ("sem moda neste mundo", 0, "");
        long nowMs = world.CurrentDate.TotalMilliseconds;
        var store = world.FindWorkplace(new WorkplaceId(id));
        if (verb.StartsWith(BuyPrefix, StringComparison.Ordinal))
        {
            if (store is null || Fashion.Racks(world, rules, store, shop.Resource, nowMs).FirstOrDefault(r => Key(r) == verb) is not { } rack) return ("essa peça já saiu da arara", 0, "");
            if (!Wardrobe.Pay(world, npc, shop, store, 0, nowMs, rack.Price)) return ("o dinheiro não dá para essa peça", 0, "");
            var part = new GarmentPart(rack.Piece.Id, rack.Color, Fashion.SizeOf(rules, npc, npc.AgeYears(world.CurrentDate)), rack.Print, rack.Price);
            npc.SetWardrobe(closet with { Spare = [.. closet.Spare ?? [], new SparePart(NextId(closet), part, rack.Condition, store.Id.Value, nowMs)] });
            return (null, rack.Price, $"Comprou: {rack.Piece.Name}");
        }

        if (!int.TryParse(verb[(verb.IndexOf(':') + 1)..], System.Globalization.CultureInfo.InvariantCulture, out int at)) return ("verbo desconhecido", 0, "");
        if (verb.StartsWith(WearPrefix, StringComparison.Ordinal)) return Wardrobe.Wear(world, ctx, npc, at) is { } no ? (no, 0, "") : (null, 0, "Foi ao guarda-roupa se trocar");
        if (closet.Spare?.FirstOrDefault(s => s.Id == at) is not { } spare || rules.Find(spare.Part.Piece) is not { } piece) return ("essa peça não está mais aqui", 0, "");
        if (verb.StartsWith(ReturnPrefix, StringComparison.Ordinal))
        {
            if (store is null || !CanReturn(world, rules, store, spare, nowMs) || !store.TryDebitTreasury(new Money(spare.Part.Paid)).IsSuccess) return ("a loja não aceita mais a devolução", 0, "");
            npc.CreditWallet(new Money(spare.Part.Paid));
            store.Deposit(new ResourceType(shop.Resource), 1, world.EconomyRules);
            npc.SetWardrobe(closet with { Spare = Without(closet, at) });
            return (null, spare.Part.Paid, $"Devolveu: {piece.Name}");
        }

        return Swap(world, npc, clothes, rules, closet, spare, piece);
    }

    private static int NextId(WardrobeState closet) => (closet.Spare ?? []).Select(s => s.Id).DefaultIfEmpty(0).Max() + 1;

    private static IReadOnlyList<SparePart>? Without(WardrobeState closet, int id)
    {
        List<SparePart> rest = [.. (closet.Spare ?? []).Where(s => s.Id != id)];
        return rest.Count == 0 ? null : rest;
    }

    /// <summary>A peça solta entra na roupa do corpo, no lugar da que ocupava o mesmo lugar (que fica solta). Quem veste uma peça inteira e escolhe só a de cima precisa ter também a de baixo.</summary>
    private static (string? Error, long Value, string Note) Swap(WorldState world, Npc npc, ClothesRules clothes, FashionRules rules, WardrobeState closet, SparePart spare, FashionPiece piece)
    {
        var target = piece.Slot == Fashion.Over ? closet.OverGarment ?? closet.Items.FirstOrDefault(g => clothes.Find(g.Kind)?.Outer == true && g.Parts is not null) : closet.WornGarment;
        if (target is not { Parts: { } parts } || clothes.Find(target.Kind) is not { } kind) return ("vista uma roupa antes", 0, "");
        if (kind.Issued) return ("tire o uniforme antes", 0, "");
        string SlotOf(GarmentPart p) => rules.Find(p.Piece)?.Slot ?? "";
        bool Leaves(string slot) => slot == piece.Slot || piece.Slot == Fashion.Full && slot is Fashion.Top or Fashion.Bottom || piece.Slot is Fashion.Top or Fashion.Bottom && slot == Fashion.Full;
        var gone = parts.Where(p => Leaves(SlotOf(p))).ToList();
        List<GarmentPart> now = [.. parts.Where(p => !Leaves(SlotOf(p))), spare.Part];
        var left = Without(closet, spare.Id)?.ToList() ?? [];
        double condition = Math.Min(spare.Condition, target.Condition);
        if (gone.Any(p => SlotOf(p) == Fashion.Full) && piece.Slot is Fashion.Top or Fashion.Bottom) // do vestido para a blusa: falta a outra metade
        {
            string other = piece.Slot == Fashion.Top ? Fashion.Bottom : Fashion.Top;
            if (left.Find(s => SlotOf(s.Part) == other) is not { } half) return (piece.Slot == Fashion.Top ? "falta a parte de baixo: tenha uma calça ou saia solta" : "falta a parte de cima: tenha uma blusa solta", 0, "");
            left.Remove(half);
            now.Add(half.Part);
            condition = Math.Min(condition, half.Condition);
        }

        int next = NextId(closet);
        foreach (var p in gone) left.Add(new SparePart(next++, p with { Paid = 0 }, target.Condition));
        now.Sort((a, b) => Order(SlotOf(a)).CompareTo(Order(SlotOf(b))));
        npc.SetWardrobe(closet with { Items = [.. closet.Items.Select(g => g.Id == target.Id ? g with { Parts = now, Condition = condition } : g)], Spare = left.Count == 0 ? null : left });
        return (null, 0, $"Vestiu: {piece.Name}");
    }

    private static int Order(string slot)
    {
        for (int i = 0; i < Fashion.Slots.Count; i++) if (Fashion.Slots[i] == slot) return i;
        return Fashion.Slots.Count;
    }
}
