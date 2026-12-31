using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1365: desfazer (<c>undo</c>). Cada mudança que quem joga faz na casa fica guardada por <c>Home.build.undoMin</c> minutos de mundo, da última para a primeira. Desfazer a obra tira só o que ela
/// pôs, repõe o que ela tirou e devolve o dinheiro do caixa da loja; desfazer a venda paga de volta o que se recebeu e tira a peça do estoque. É um comando como os outros: vale a mesma validação
/// (ninguém preso, nenhum móvel sem chão) e nenhuma moeda nasce.</summary>
public static class HomeUndo
{
    private const int MaxEntries = 20;
    private const long MinuteMs = 60_000;

    /// <summary>A casa antes do comando, para saber depois o que ele mudou.</summary>
    internal sealed record Snapshot(Building Building, HomeEdit Edit, string[] Parts, HomePiece? Piece, int Index, bool Broken);

    /// <summary>Guarda como a casa estava, se é alguém que joga e o mundo deixa desfazer; nulo se não.</summary>
    internal static Snapshot? Before(WorldState world, Npc npc, long buildingId, string verb)
    {
        if (npc.ControllerId is null || world.ObjectCatalog is not { Home.Build.UndoMin: > 0 } catalog || HomeCommands.HomeOf(world, npc, buildingId).Building is not { } building) return null;
        var parts = verb.Split(':');
        HomePiece? piece = null;
        int index = -1;
        if (parts[0] is "move" or "sell" or "discard" or "stash" && parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out index))
        {
            var pieces = HomeFurniture.Of(building, catalog);
            if (index >= 0 && index < pieces.Count) piece = pieces[index];
        }

        bool broken = piece is not null && npc.Household is { } owner && FoodSpoilage.RepairCostOf(world, owner.Value, piece.Id) is not null;
        return new Snapshot(building, building.Edit?.Copy() ?? new HomeEdit(), parts, piece, index, broken);
    }

    /// <summary>Depois do comando feito: soma o que se pagou de obra e guarda como voltar atrás.</summary>
    internal static void Note(WorldState world, Npc npc, Snapshot before, HomeOutcome done)
    {
        var building = before.Building;
        if (before.Parts[0] == "undo" || building.Edit is not { } edit) return;
        long now = world.CurrentDate.TotalMilliseconds;
        int start = HomeFurniture.BaseCount(building, world.ObjectCatalog!);
        string? spot = before.Piece?.Spot is { } s ? $"{s.Floor}:{s.Cell.X}:{s.Cell.Y}:{s.Facing}" : null;
        string? verb = before.Parts[0] switch
        {
            "move" when spot is not null => $"move:{before.Index}:{spot}",
            "place" or "autoplace" when edit.Added.Count > before.Edit.Added.Count => $"unplace:{start + edit.Added.Count - 1}:{before.Parts[1]}",
            "stash" when spot is not null => $"restore:{before.Index}:{spot}:{edit.NextParcel - 1}",
            "sell" or "discard" when spot is not null && !before.Broken => $"restore:{before.Index}:{spot}:-1",
            "buy" => $"cancel:{edit.NextParcel - 1}",
            _ => null,
        };
        string did = string.Join(':', before.Parts);
        WorkUndo entry;
        if (verb is not null) entry = new WorkUndo(now, npc.Id.Value, before.Parts[0] == "sell" ? -done.Refund : done.Price, done.Note, verb, Did: did);
        else if (Changed(before.Edit, edit))
        {
            edit.WorkPaid += done.Price;
            entry = new WorkUndo(now, npc.Id.Value, done.Price, done.Note, null, Minus(edit, before.Edit), Minus(before.Edit, edit),
                before.Edit.Roof == edit.Roof ? null : new RoofChange(before.Edit.Roof, edit.Roof),
                before.Edit.Storeys == edit.Storeys ? null : new StoreyChange(before.Edit.Storeys, edit.Storeys, before.Edit.Stair), did);
        }
        else return;

        var list = edit.Undo ??= [];
        list.RemoveAll(e => Expired(world, e));
        list.Add(entry);
        if (list.Count > MaxEntries) list.RemoveAt(0);
    }

    private static bool Changed(HomeEdit a, HomeEdit b) =>
        a.Roof != b.Roof || a.Storeys != b.Storeys || a.Stair != b.Stair || !a.Edges.SequenceEqual(b.Edges) || !a.Cells.SequenceEqual(b.Cells) || !a.Paints.SequenceEqual(b.Paints)
        || !(a.Windows ?? []).SequenceEqual(b.Windows ?? []) || !(a.Kinds ?? []).SequenceEqual(b.Kinds ?? []);

    private static WorkParts Minus(HomeEdit a, HomeEdit b) => new(Only(a.Edges, b.Edges), Only(a.Cells, b.Cells), Only(a.Paints, b.Paints), Only(a.Windows, b.Windows), Only(a.Kinds, b.Kinds));

    private static List<T>? Only<T>(List<T>? a, List<T>? b)
    {
        if (a is null) return null;
        var other = (b ?? []).ToHashSet();
        var only = a.Where(x => !other.Contains(x)).ToList();
        return only.Count > 0 ? only : null;
    }

    private static bool Expired(WorldState world, WorkUndo entry) => world.CurrentDate.TotalMilliseconds - entry.AtMs > (world.ObjectCatalog?.Home?.Build.UndoMin ?? 0) * MinuteMs;

    /// <summary>#745, #754: o fogo ou o dano levou parte da casa: o que se fez antes já não volta inteiro, e desfazê-lo devolveria dinheiro pelo que se perdeu.</summary>
    internal static void Forget(WorldState world, Building building)
    {
        if (building.Edit is not { Undo: not null } edit) return;
        edit.Undo = null;
        HomeCommands.Touched(world, building);
    }

    /// <summary>A última mudança que esta pessoa ainda pode desfazer, ou nulo. A compra que já saiu da loja não volta por aqui (vende-se), a que a loja ainda faz espera ficar pronta, e a obra que
    /// outra pessoa já mudou por cima não é mais desta: nos três casos a de antes fica à vista.</summary>
    public static WorkUndo? Last(WorldState world, Npc npc, Building building)
    {
        if (building.Edit?.Undo is not { } list) return null;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (Expired(world, list[i])) return null;
            if (list[i].By != npc.Id.Value) continue;
            if (list[i].Verb is { } verb && verb.StartsWith("cancel:", StringComparison.Ordinal) && (HomeFreight.Find(building, Int(verb[7..])) is not { Where: "shop" } order || order.ReadyAtMs > world.CurrentDate.TotalMilliseconds)) continue;
            if (list[i].Verb is null && Overtaken(building, building.Edit, list, i)) continue;
            return list[i];
        }

        return null;
    }

    /// <summary>A casa já não está como a obra <paramref name="at"/> a deixou: outra mudança mexeu no mesmo telhado, andar, parede, tinta, janela ou tipo de cômodo. Desfazê-la devolveria dinheiro por algo que não existe
    /// mais, ou apagaria a obra do outro.</summary>
    private static bool Overtaken(Building building, HomeEdit edit, List<WorkUndo> list, int at)
    {
        var entry = list[at];
        if (entry.Roof is { } roof && (edit.Roof != roof.To || Later(e => e.Roof is not null))) return true;
        if (entry.Storeys is { } storeys && (edit.Storeys != storeys.To || Later(e => e.Storeys is not null) || storeys.To > storeys.From && Worked(edit, BuildingLayoutCache.BaseOf(building).Layout.Floors + storeys.To - 1))) return true;
        return Touched(edit.Edges, entry.Came?.Edges, entry.Gone?.Edges) || Touched(edit.Cells, entry.Came?.Cells, entry.Gone?.Cells) || Touched(edit.Paints, entry.Came?.Paints, entry.Gone?.Paints)
            || Touched(edit.Windows ?? [], entry.Came?.Windows, entry.Gone?.Windows) || Touched(edit.Kinds ?? [], entry.Came?.Kinds, entry.Gone?.Kinds);

        bool Later(Func<WorkUndo, bool> same) => list.Skip(at + 1).Any(same);
        static bool Worked(HomeEdit now, int floor) => now.Edges.Exists(e => e.Floor == floor) || now.Paints.Exists(p => p.Floor == floor) || now.Windows?.Exists(w => w.Floor == floor) == true || now.Kinds?.Exists(k => k.Floor == floor) == true;
        static bool Touched<T>(List<T> now, IReadOnlyList<T>? came, IReadOnlyList<T>? gone) => came?.All(now.Contains) == false || gone?.Any(now.Contains) == true;
    }

    private static int Int(string text) => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);

    internal static Result<HomeOutcome>? Run(WorldState world, TickContext? ctx, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, string[] parts, bool commit)
    {
        if (parts[0] != "undo" || parts.Length != 1) return null;
        if (Last(world, npc, building) is not { } entry) return HomeCommands.Refuse("não há o que desfazer");
        var result = entry.Verb is { } verb ? Piece(world, ctx, npc, building, catalog, home, entry, verb.Split(':'), commit) : Work(world, npc, building, catalog, home, entry, commit);
        if (!result.IsSuccess || !commit) return result;
        var edit = building.Edit!;
        edit.Undo!.Remove(entry);
        if (edit.Undo.Count == 0) edit.Undo = null;
        return result;
    }

    private static Result<HomeOutcome> Work(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, WorkUndo entry, bool commit)
    {
        var draft = building.Edit!.Copy();
        Swap(draft.Edges, entry.Came?.Edges, entry.Gone?.Edges);
        Swap(draft.Cells, entry.Came?.Cells, entry.Gone?.Cells);
        Swap(draft.Paints, entry.Came?.Paints, entry.Gone?.Paints);
        Swap(draft.Windows ??= [], entry.Came?.Windows, entry.Gone?.Windows);
        Swap(draft.Kinds ??= [], entry.Came?.Kinds, entry.Gone?.Kinds);
        if (entry.Roof is { } roof) draft.Roof = roof.From;
        if (entry.Storeys is { } storeys) (draft.Storeys, draft.Stair) = (storeys.From, storeys.Stair);
        if (HomeBuilding.Trouble(world, building, catalog, draft) is { } why) return HomeCommands.Refuse($"não dá para desfazer agora: {why}");
        if (entry.Paid > 0 && (HomeCommands.Shop(world, home) is not { } shop || shop.Treasury.Amount < entry.Paid)) return HomeCommands.Refuse("a loja não tem caixa para devolver agora");
        if (!commit) return HomeCommands.Ok(0, entry.Paid, $"Desfazer: {entry.Note}");
        if (entry.Paid > 0)
        {
            HomeCommands.Shop(world, home)!.TryDebitTreasury(new Money(entry.Paid));
            npc.CreditWallet(new Money(entry.Paid));
        }

        building.Edit.WorkPaid = Math.Max(0, building.Edit.WorkPaid - entry.Paid);
        HomeBuilding.Adopt(world, building, draft);
        return HomeCommands.Ok(0, entry.Paid, $"Desfeito: {entry.Note}");
    }

    private static void Swap<T>(List<T> list, IReadOnlyList<T>? came, IReadOnlyList<T>? gone)
    {
        foreach (var item in came ?? []) list.Remove(item);
        list.AddRange(gone ?? []);
    }

    private static Result<HomeOutcome> Piece(WorldState world, TickContext? ctx, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, WorkUndo entry, string[] verb, bool commit)
    {
        if (verb[0] == "unplace")
        {
            int index = Int(verb[1]), seq = Int(verb[2]);
            long paid = building.Edit!.Added.ElementAtOrDefault(index - HomeFurniture.BaseCount(building, catalog))?.Paid ?? 0;
            var stashed = HomeCommands.Run(world, ctx, npc, building.Id.Value, $"stash:{index}", commit);
            if (!stashed.IsSuccess || !commit) return stashed.IsSuccess ? HomeCommands.Ok(0, 0, $"Desfazer: {entry.Note}") : stashed;
            var parcels = building.Edit!.Parcels;
            parcels[^1] = parcels[^1] with { Seq = seq, Paid = paid }; // o mesmo móvel pago de antes
            return HomeCommands.Ok(0, 0, $"Desfeito: {entry.Note}");
        }

        if (verb[0] == "restore") return Restore(world, npc, building, catalog, home, entry, Int(verb[1]), Int(verb[2]), new CellCoord(Int(verb[3]), Int(verb[4])), Int(verb[5]), Int(verb[6]), commit);
        var done = HomeCommands.Run(world, ctx, npc, building.Id.Value, string.Join(':', verb), commit);
        return done.IsSuccess ? HomeCommands.Ok(0, done.Value!.Refund, $"{(commit ? "Desfeito" : "Desfazer")}: {entry.Note}") : done;
    }

    /// <summary>A peça vendida, descartada ou guardada volta ao lugar em que estava.</summary>
    private static Result<HomeOutcome> Restore(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, WorkUndo entry, int index, int floor, CellCoord cell, int facing, int parcel, bool commit)
    {
        var pieces = HomeFurniture.Of(building, catalog);
        if (index < 0 || index >= pieces.Count || pieces[index].Spot is not null) return HomeCommands.Refuse("essa peça já voltou");
        string id = pieces[index].Id;
        if (parcel >= 0 && HomeFreight.Find(building, parcel) is not { Where: "depot" }) return HomeCommands.Refuse("esse móvel já saiu do depósito");
        var item = home.Item(id) ?? new HomeItem(id, "", 0, 0, -1);
        if (HomeCommands.Placement(building, catalog, home, pieces, index, item, floor, cell, facing) is { } why) return HomeCommands.Refuse($"não dá para desfazer agora: {why}");
        long owed = Math.Max(0, -entry.Paid);
        var shop = HomeCommands.Shop(world, home);
        var resource = new ResourceType(item.Resource);
        if (entry.Paid < 0)
        {
            if (shop is null || shop.Stock.GetValueOrDefault(resource) < 1) return HomeCommands.Refuse("a loja já vendeu essa peça");
            if (npc.Wallet.Amount < owed) return HomeCommands.Refuse($"falta dinheiro: para desfazer a venda são {owed}, você tem {npc.Wallet.Amount}");
        }

        if (!commit) return HomeCommands.Ok(owed, 0, $"Desfazer: {entry.Note}");
        if (entry.Paid < 0)
        {
            npc.TryDebitWallet(new Money(owed));
            shop!.CreditTreasury(new Money(owed));
            shop.Withdraw(resource, 1);
        }

        var edit = building.Edit!;
        if (parcel >= 0) edit.Parcels.RemoveAll(p => p.Seq == parcel);
        int start = HomeFurniture.BaseCount(building, catalog);
        if (index >= start) edit.Added[index - start] = edit.Added[index - start] with { Gone = false };
        else edit.Removed.Remove(index);
        HomeCommands.Touched(world, building);
        return HomeCommands.Ok(owed, 0, $"Desfeito: {entry.Note}");
    }
}
