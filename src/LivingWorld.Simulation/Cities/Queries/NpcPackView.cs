using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;

namespace LivingWorld.Simulation.Cities.Queries;

/// <summary>#456 (AD-341): a mochila da ficha, lida do motor sob pedido. O recipiente é o item que a pessoa levou de casa
/// (<see cref="InventionLedger.Held"/>, o mesmo dado do objeto na mão do corpo); sem item, as mãos. Os conteúdos são a carga da
/// saída (<see cref="InventionLedger.Carried"/>, AD-147) e a carga nas mãos (<see cref="Npc.CarriedResourceId"/>). Leitura pura e
/// sem cache: a física do recipiente é medida aqui (pura) em vez de pelos memos do livro, que a thread do passo escreve.</summary>
public static class NpcPackView
{
    public static NpcPackDto? Of(WorldState world, Npc npc)
    {
        var rules = world.InventionRules;
        var ledger = world.Invention;
        bool book = rules is not null && ledger is not null;
        if (!book && !npc.IsCarrying) return null;

        var contents = new List<NpcPackItemDto>();
        long loadG = 0, filledMl = 0;
        void Add(int resourceId, long quantity, bool inHands)
        {
            long grams = rules is null ? 0 : quantity * rules.UnitGramsOf(resourceId);
            long ml = rules is null ? 0 : quantity * rules.UnitMlOf(resourceId);
            contents.Add(new NpcPackItemDto(resourceId, quantity, grams, ml, rules?.IsLiquid(resourceId) ?? false, inHands, Kind: KindOf(world, resourceId)));
            loadG += grams;
            filledMl += ml;
        }

        if (book && ledger!.Carried.Count > 0)
        {
            int i = ledger.CarriedIndex(npc.Id.Value, int.MinValue);
            for (i = i >= 0 ? i : ~i; i < ledger.Carried.Count && ledger.Carried[i].NpcId == npc.Id.Value; i++)
                if (ledger.Carried[i].Quantity > 0 && !Hands.IsLaid(ledger.Carried[i].Owner)) Add(ledger.Carried[i].ResourceId, ledger.Carried[i].Quantity, inHands: ledger.Carried[i].Owner != Hands.Pack);
        }
        if (npc.IsCarrying) Add(npc.CarriedResourceId, npc.CarriedQuantity, inHands: true);
        if (!book) return new NpcPackDto("hands", false, 0, loadG, 0, filledMl, contents);

        long body = rules!.FootCarryKg * 1000L;
        long itemId = ledger!.HeldBy(npc.Id.Value);
        if (itemId != 0 && ItemOf(ledger, itemId) is { } item && DesignOf(ledger, item.DesignId) is { } design)
        {
            byte function = ledger.FunctionOf(design.Id);
            if (function == 1)
            {
                var c = PhysicsEvaluator.Contain(design.Parts, rules);
                long capacity = c.CapacityG * item.QualityPm / 1000;
                long hands = c.Worn ? rules.HandsVolumeMl : 0; // segurar o recipiente ocupa as mãos (o mesmo de PersonalCarry.RoomOf)
                long weight = Math.Max(0, Math.Min(body - c.MassG, capacity + hands * rules.WaterDensityKgM3 / 1000));
                return new NpcPackDto("carrier", c.Worn, weight, loadG, hands + c.InnerMl, filledMl, contents, itemId, design.Id);
            }
            if (function == 2)
            {
                var h = PhysicsEvaluator.Haul(design.Parts, rules);
                long capacity = h.Works ? h.CapacityG * item.QualityPm / 1000 : 0;
                return new NpcPackDto("hauler", false, capacity, loadG, 0, filledMl, contents, itemId, design.Id);
            }
        }
        // AD-191: a água que não cabe nas mãos vai no cântaro simples da casa (WaterFetch.Fill: o volume é o maior entre o recipiente
        // e o cântaro do dado); quem volta da fonte com ele mostra o cântaro, não as mãos
        long jarMl = world.NaturalWaterRules?.Fetch.VesselMl ?? 0;
        if (jarMl > rules.HandsVolumeMl && filledMl > rules.HandsVolumeMl && contents.Exists(c => c.Liquid && !c.InHands))
            return new NpcPackDto("jar", false, body, loadG, jarMl, filledMl, contents);
        return new NpcPackDto("hands", false, body, loadG, rules.HandsVolumeMl, filledMl, contents);
    }

    /// <summary>#1452: para que o mundo usa este recurso, lido das regras; nulo sem papel próprio.</summary>
    internal static string? KindOf(WorldState world, int id)
    {
        var econ = world.EconomyRules;
        if (id == econ.WaterResourceId) return "drink";
        if (world.WildlifeRules is { } wild && id == wild.Hunting.MeatResourceId) return "meat";
        if (world.InventionRules?.Cargo is { } cargo)
        {
            if (cargo.FishResourceId > 0 && id == cargo.FishResourceId) return "fish";
            if (cargo.GravelResourceId > 0 && id == cargo.GravelResourceId) return "stone";
        }
        if (id == econ.FoodResourceId || econ.FreshFoodResourceId > 0 && id == econ.FreshFoodResourceId) return "food";
        if (world.HearthRules is { } hearth)
        {
            if (id == hearth.FuelResourceId) return "fuel";
            if (id == hearth.FibreResourceId) return "cloth";
            if (id == hearth.LampResourceId) return "light";
        }
        var streets = world.StreetRules;
        return id == streets.HouseMaterialResourceId ? "wood" : id == streets.StoneResourceId ? "stone" : null;
    }

    private static CraftedItem? ItemOf(InventionLedger ledger, long itemId)
    {
        foreach (var item in ledger.Items) if (item.Id == itemId) return item;
        return null;
    }

    private static Design? DesignOf(InventionLedger ledger, int designId)
    {
        foreach (var design in ledger.Designs) if (design.Id == designId) return design;
        return null;
    }
}
