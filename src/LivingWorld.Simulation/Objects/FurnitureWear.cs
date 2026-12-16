using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Objects;

/// <summary>#424: um móvel gasto ou quebrado da casa, para o cliente (a etiqueta do conserto, a marca do gasto) e para o painel: o índice da peça, o objeto, a parte que gasta, a fração da vida já
/// usada e o estado. #428: <c>Run</c>, o que gasta pelo tempo ligado (<c>lit</c>: a lâmpada, que queima e a casa troca; <c>on</c>: a geladeira); nulo no móvel que gasta só pelo uso.</summary>
public sealed record PieceWearView(int Piece, string Object, string Name, double Wear, bool Worn, bool Broken,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Run = null);

/// <summary>#424 (AD-331): os móveis gastam pelo uso, em dado (<c>Wear</c> do catálogo). Cada hora de uso de uma peça que gasta (a fatia do uso, <see cref="ObjectUsage"/>; a noite na cama, de hora em
/// hora) soma à vida gasta dela, e a chance de quebrar sobe com o quadrado do desgaste (sorteio semeado por peça e instante). A peça gasta e a quebrada mudam o uso de verdade (<see cref="WearEffect"/>:
/// o que ele sobe, quanto dura, se é recusado, o momento do humor, o vazamento na conta de água); quebrada, entra na lista de conserto da casa (a mesma da geladeira, #298: o técnico vem, a casa
/// paga a quem conserta; a troca é a cláusula <c>broken</c> dos desejos, #299) e o conserto devolve o desgaste do dado. A peça de partida já veio usada (um sorteio fixo por peça); a comprada
/// chega nova. A mesma regra para o jogador e para o NPC: o uso é o mesmo caminho. Sem o bloco, nada muda. #428 (AD-359): o tempo ligado também gasta (<c>run</c>): a lâmpada pelas horas acesa
/// (queimada, o cômodo fica escuro até a troca) e a geladeira e o freezer pelas horas gelando (no lugar do sorteio diário fixo da #298).</summary>
public static class FurnitureWear
{
    public static WearRules? RulesOf(WorldState world) => HomeLife.Catalog(world)?.Wear;

    /// <summary>A casa que mora no prédio <paramref name="building"/> (a de <paramref name="npc"/> primeiro: a visita gasta o vaso da casa visitada, que paga o conserto).</summary>
    private static Household? OwnerOf(WorldState world, Npc? npc, long building)
    {
        if (npc?.Household is { } h && world.FindHousehold(h) is { Dwelling: { } d } own && d.Value == building) return own;
        foreach (var x in world.Households)
            if (!x.IsEmpty && x.Dwelling is { } dw && dw.Value == building) return x;
        return null;
    }

    /// <summary>As horas de vida com que a peça de partida veio (de 0 a <c>StartAge</c> da vida, um sorteio fixo por prédio e peça); a peça comprada (índice depois da mobília do catálogo) chega nova.</summary>
    internal static double StartHours(WorldState world, Building building, int piece, WearItem item, ObjectCatalog catalog) =>
        item.StartAge <= 0 || piece >= catalog.FurnishingFor(building.BuildingTypeId).Count ? 0
        : world.Rng.OneShot($"wear-age-{building.Id.Value}-{piece}").NextDouble() * item.StartAge * item.LifeHours;

    private static int IndexOf(List<PieceWear> list, long building, int piece)
    {
        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            int cmp = list[mid].Building != building ? list[mid].Building.CompareTo(building) : list[mid].Piece.CompareTo(piece);
            if (cmp == 0) return mid;
            if (cmp < 0) lo = mid + 1;
            else hi = mid - 1;
        }

        return ~lo;
    }

    /// <summary>A fração da vida da peça já gasta: o registro (horas da partida mais o uso) ou, sem uso ainda, a idade de partida.</summary>
    public static double WearOf(WorldState world, Building building, int piece, WearItem item, HouseFood? house, ObjectCatalog catalog) =>
        (house?.Wear is { } list && IndexOf(list, building.Id.Value, piece) is >= 0 and var i ? list[i].Hours : StartHours(world, building, piece, item, catalog)) / item.LifeHours;

    /// <summary>A peça <paramref name="piece"/> do objeto <paramref name="obj"/> está na lista de conserto da casa.</summary>
    internal static bool IsBroken(HouseFood? house, int piece, string obj)
    {
        if (house?.Broken is not { } broken) return false;
        foreach (var b in broken)
            if (b.Piece == piece && b.Object == obj) return true;
        return false;
    }

    /// <summary>O que o estado da peça faz com o uso <paramref name="useId"/> agora: <see cref="WearEffect.None"/> se ela não gasta, se o uso não a gasta ou se está inteira e não gasta.</summary>
    internal static WearEffect EffectOf(WorldState world, long buildingId, int piece, string useId)
    {
        if (RulesOf(world) is not { } rules || world.ObjectCatalog is not { } catalog || world.FindBuilding(new BuildingId(buildingId)) is not { } building) return WearEffect.None;
        var pieces = HomeFurniture.Of(building, catalog);
        if (piece < 0 || piece >= pieces.Count || rules.Item(pieces[piece].Id) is not { } item || !item.Uses.Contains(useId)) return WearEffect.None;
        return StateEffect(world, building, piece, item, OwnerOf(world, null, buildingId) is { } owner ? world.Food?.Of(owner.Id.Value) : null, catalog);
    }

    private static WearEffect StateEffect(WorldState world, Building building, int piece, WearItem item, HouseFood? house, ObjectCatalog catalog) =>
        IsBroken(house, piece, item.Object) ? item.Broken : WearOf(world, building, piece, item, house, catalog) >= item.WornAt ? item.Worn : WearEffect.None;

    /// <summary>O motivo da recusa do uso na peça quebrada que não serve (<c>broken.block</c>: o fogão quebrado não cozinha), ou nulo.</summary>
    public static string? Refusal(WorldState world, long buildingId, int piece, string useId)
    {
        if (RulesOf(world) is not { } rules || !EffectOf(world, buildingId, piece, useId).Block) return null;
        string obj = HomeFurniture.Of(world.FindBuilding(new BuildingId(buildingId))!, world.ObjectCatalog!).ElementAtOrDefault(piece)?.Id ?? "";
        string name = world.ObjectCatalog?.Find(obj)?.Name ?? "a peça";
        return (rules.Item(obj) is { } item ? rules.Text(item, "blocked") : rules.Texts?.GetValueOrDefault("blocked"))?.Replace("{item}", name) ?? $"{name} quebrou: espera o conserto";
    }

    /// <summary>A fatia de uso de <paramref name="fromMs"/> a <paramref name="toMs"/> na peça: soma as horas à vida gasta dela e sorteia a quebra (a chance da hora no fim da vida vezes o desgaste ao
    /// quadrado, pelas horas da fatia). Só dentro do tick.</summary>
    internal static void Used(WorldState world, Npc npc, long buildingId, int piece, string useId, long fromMs, long toMs)
    {
        if (toMs <= fromMs || RulesOf(world) is not { } rules || world.ObjectCatalog is not { } catalog || world.FindBuilding(new BuildingId(buildingId)) is not { } building) return;
        var pieces = HomeFurniture.Of(building, catalog);
        if (piece < 0 || piece >= pieces.Count || rules.Item(pieces[piece].Id) is not { } item || !item.Uses.Contains(useId)) return;
        if (OwnerOf(world, npc, buildingId) is not { } owner || FoodSpoilage.Open(world, owner, toMs) is not { } house) return;
        Accrue(world, rules, owner, house, building, piece, item, catalog, (toMs - fromMs) / (double)WorldMillis.PerHour, toMs);
    }

    private static void Accrue(WorldState world, WearRules rules, Household owner, HouseFood house, Building building, int piece, WearItem item, ObjectCatalog catalog, double hours, long nowMs)
    {
        var list = house.Wear ??= [];
        int at = IndexOf(list, building.Id.Value, piece);
        if (at < 0)
        {
            at = ~at;
            list.Insert(at, new PieceWear { Building = building.Id.Value, Piece = piece, Object = item.Object, Hours = StartHours(world, building, piece, item, catalog) });
        }

        var w = list[at];
        w.Hours += hours;
        world.FoodChanged();
        if (item.BreakPerHour <= 0 || IsBroken(house, piece, item.Object)) return;
        double wear = w.Hours / item.LifeHours;
        double chance = item.BreakPerHour * wear * wear * hours;
        if (chance <= 0 || world.Rng.OneShot($"wear-break-{building.Id.Value}-{piece}-{nowMs}").NextDouble() >= chance) return;
        (house.Broken ??= []).Add(new BrokenStorage { Object = item.Object, UntilMs = nowMs + (long)(item.RepairHours * WorldMillis.PerHour), Cost = item.RepairCost, Piece = piece });
        if (item.Run == WearItem.Lit) world.SetLight(building.Id.Value, piece, false); // #428: a lâmpada queimou acesa: o cômodo fica escuro até a troca
        Tell(world, rules, owner, nowMs, "broke", item, item.RepairCost);
    }

    /// <summary>O conserto da peça quebrada pelo uso chegou e foi pago (<see cref="FoodSpoilage"/>, o mesmo caminho da geladeira): o desgaste volta ao do dado (<c>repair.to</c>) e a casa é avisada.
    /// #427: <paramref name="text"/> e <paramref name="coins"/>: o aviso de quem consertou (o morador que sabe, o ofício chamado) e o que a casa pagou.</summary>
    internal static void Fixed(WorldState world, Household household, HouseFood house, BrokenStorage b, long nowMs, string? text = null, long? coins = null)
    {
        if (RulesOf(world) is not { } rules || rules.Item(b.Object) is not { } item || b.Piece is not { } piece || household.Dwelling is not { } dwelling) return;
        if (house.Wear is { } list && IndexOf(list, dwelling.Value, piece) is >= 0 and var at) list[at].Hours = Math.Min(list[at].Hours, item.RepairTo * item.LifeHours);
        world.FoodChanged();
        Tell(world, rules, household, nowMs, "fixed", item, coins ?? b.Cost, text);
    }

    /// <summary>De hora em hora, por casa (no passo da conta da casa, <see cref="FoodSpoilage.Hourly"/>): a noite na cama (cada morador que dorme nela agora soma uma hora à melhor cama da casa, a mesma
    /// do fator da noite), o vazamento da peça quebrada na conta de água e o registro das peças que saíram de casa.</summary>
    internal static void Hourly(WorldState world, Household household, HouseFood house, long nowMs)
    {
        if (RulesOf(world) is not { } rules || world.ObjectCatalog is not { } catalog || household.Dwelling is not { } dwelling || world.FindBuilding(dwelling) is not { } home) return;
        var pieces = HomeFurniture.Of(home, catalog);
        if (house.Wear is { } list && list.RemoveAll(w => w.Building != dwelling.Value || w.Piece >= pieces.Count || pieces[w.Piece].Spot is null || pieces[w.Piece].Id != w.Object) > 0)
        {
            if (list.Count == 0) house.Wear = null;
            world.FoodChanged();
        }

        for (int i = 0; i < pieces.Count; i++) // #428: o tempo ligado gasta (a lâmpada acesa, a geladeira gelando), uma hora por hora cheia
        {
            if (pieces[i].Spot is null || rules.Item(pieces[i].Id) is not { Run: { } run } runner) continue;
            if (run == WearItem.Lit ? world.LightIsOn(dwelling.Value, i) : FoodSpoilage.Running(world, household, house, runner.Object))
                Accrue(world, rules, household, house, home, i, runner, catalog, 1, nowMs);
        }

        int bed = BedQuality.BestBed(world, home, catalog);
        if (bed >= 0 && rules.Item(pieces[bed].Id) is { Sleep: true } bedItem)
            foreach (var m in household.Members)
                if (world.FindNpc(m) is { IsAlive: true, CurrentAction: ActionType.Sleep } n && PlayerGround.InsideBuilding(world, n) == dwelling.Value)
                    Accrue(world, rules, household, house, home, bed, bedItem, catalog, 1, nowMs);
        if (house.Broken is not { Count: > 0 } broken || world.Careers is not { Bills.Count: > 0 } ledger || CareerWork.CatalogOf(world) is not { } careers) return;
        foreach (var b in broken)
        {
            if (b.Piece is null || rules.Item(b.Object) is not { Broken.LeakPerHour: > 0 } item) continue;
            foreach (var bill in careers.Bills)
                if (bill.PerHour > 0 && item.Uses.Any(bill.MeterUses.Contains) && ledger.BillOf(household.Id.Value, bill.Id) is { } state)
                {
                    state.Usage += item.Broken.LeakPerHour;
                    world.CareersChanged();
                }
        }
    }

    /// <summary>O fator da cama <paramref name="piece"/> pelo estado dela (<c>worn.rate</c> da cama gasta; 1 inteira ou sem dado).</summary>
    internal static double BedRate(WorldState world, Building home, int piece, ObjectCatalog catalog)
    {
        if (RulesOf(world) is not { } rules || rules.Item(HomeFurniture.Of(home, catalog)[piece].Id) is not { Sleep: true } item) return 1;
        return StateEffect(world, home, piece, item, OwnerOf(world, null, home.Id.Value) is { } owner ? world.Food?.Of(owner.Id.Value) : null, catalog).Rate;
    }

    /// <summary>#424: a maior fração gasta entre as peças do objeto <paramref name="obj"/> postas na casa de <paramref name="npc"/> (a cláusula <c>worn</c> dos desejos: o fogão que já cansou), ou nulo sem peça.</summary>
    internal static double? WornOf(WorldState world, Npc npc, Building home, ObjectCatalog catalog, string obj)
    {
        if (RulesOf(world) is not { } rules || rules.Item(obj) is not { } item) return null;
        var house = npc.Household is { } h ? world.Food?.Of(h.Value) : null;
        double? worst = null;
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && pieces[i].Id == obj) worst = Math.Max(worst ?? 0, WearOf(world, home, i, item, house, catalog));
        return worst;
    }

    /// <summary>Os móveis gastos ou quebrados da casa, para o cliente; nulo sem nenhum.</summary>
    internal static IReadOnlyList<PieceWearView>? ViewOf(WorldState world, Household household, HouseFood house)
    {
        if (RulesOf(world) is not { } rules || world.ObjectCatalog is not { } catalog || household.Dwelling is not { } dwelling || world.FindBuilding(dwelling) is not { } home) return null;
        List<PieceWearView>? views = null;
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is null || rules.Item(pieces[i].Id) is not { } item) continue;
            double wear = WearOf(world, home, i, item, house, catalog);
            bool broken = IsBroken(house, i, item.Object);
            if (broken || wear >= item.WornAt) (views ??= []).Add(new PieceWearView(i, item.Object, item.Name, Math.Round(wear, 3), wear >= item.WornAt, broken, item.Run));
        }

        return views;
    }

    private static void Tell(WorldState world, WearRules rules, Household household, long nowMs, string kind, WearItem item, long coins, string? ready = null)
    {
        if ((ready ?? rules.Text(item, kind)) is not { } text || CareerWork.CatalogOf(world) is not { } careers) return;
        var who = household.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().FirstOrDefault(n => n.IsAlive);
        if (who is null) return;
        world.CareersLedger().Notify(nowMs, who.Id.Value, household.Id.Value, "wear-" + kind,
            ready ?? text.Replace("{who}", who.Name).Replace("{item}", item.Name).Replace("{coins}", coins.ToString(System.Globalization.CultureInfo.InvariantCulture)), coins, null, careers.Rules.NoticeKeep);
        world.CareersChanged();
    }
}
