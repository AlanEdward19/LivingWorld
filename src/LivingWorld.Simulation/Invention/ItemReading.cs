using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Invention;

/// <summary>#179: o que se sabe de uma peça inventada ao olhá-la. A ideia geral é de qualquer um: <see cref="Load"/> diz se leva "less", "same" ou
/// "more" do que uma pessoa nas costas ("none" = não funciona); <see cref="Wear"/>, se está "good", "worn" ou "failing" (os terços da vida). Os números
/// só vêm para quem a usa ou possui: peso e carga em gramas, e a vida que resta em ‰ e em horas do mundo, se ninguém mais a gastar. Na peça que voa
/// (#178, <see cref="Flies"/>) a carga é o que ela ergue com o vento de hoje, <see cref="Load"/> a compara com o peso de uma pessoa ("same" e "more" =
/// leva uma pessoa) e <see cref="PersonShortG"/> diz quanto falta para erguer quem olha (0 = ergue).</summary>
public sealed record ItemReading(
    string Load, string Wear,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? MassG = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? CapacityG = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? LifeLeftPm = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? HoursLeft = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Flies = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? PersonShortG = null)
{
    /// <summary>A leitura de <paramref name="item"/> por <paramref name="viewer"/> (nulo = alguém de fora). Nula no mundo sem o bloco
    /// <c>Haul</c>. Pura e sem os memos do livro, que a thread do passo escreve.</summary>
    public static ItemReading? Of(WorldState world, CraftedItem item, Npc? viewer)
    {
        if (world.InventionRules is not { Haul: not null } rules || world.Invention is not { } ledger
            || ledger.FindDesign(item.DesignId) is not { } design) return null;
        bool flies = ledger.IsAir(design.Id) && rules.Air is not null, knows = Knows(ledger, item, viewer);
        long mass, capacity, bodyG, against;
        long? shortG = null;
        if (flies)
        {
            (mass, capacity, long aboard) = Lift(world, design, item, rules);
            bodyG = rules.ReferenceRiderKg * 1000L;
            if (knows) shortG = Math.Max(0, InventionSystem.RiderKg(viewer!, rules) * 1000L - aboard);
            against = capacity > 0 ? Math.Max(1, aboard) : 0; // com gente conta só o que ela ergue solta: a linha não leva ninguém, por mais que puxe
        }
        else
        {
            (mass, capacity) = Measure(design, ledger.FunctionOf(design.Id), rules);
            capacity = capacity * item.QualityPm / 1000;
            bodyG = rules.FootCarryKg * 1000L;
            against = capacity;
        }
        string load = against <= 0 ? "none" : against < bodyG ? "less" : against > bodyG ? "more" : "same";

        // o quanto a peça durava ao ficar pronta (material × qualidade, como em NewItem); o conserto não a faz melhor que nova
        long full = Math.Max(1, InventionSystem.FullLifeTicks(world, design) * item.QualityPm / 1000);
        long left = Math.Clamp(item.ExpiresTick - world.CurrentDate.TotalHours, 0, full);
        int leftPm = (int)(left * 1000 / full);
        string wear = left * 3 > full * 2 ? "good" : left * 3 > full ? "worn" : "failing";
        bool? air = flies ? true : null;
        return knows ? new ItemReading(load, wear, mass, capacity, leftPm, left, air, shortG) : new ItemReading(load, wear, Flies: air);
    }

    /// <summary>Quem a leva agora, quem é da casa dona e quem a fez e ainda a tem à venda.</summary>
    private static bool Knows(InventionLedger ledger, CraftedItem item, Npc? viewer) =>
        viewer is not null && (ledger.HeldBy(viewer.Id.Value) == item.Id || viewer.Household is { } home && home.Value == item.HouseholdId
            || item.ForSale && item.SellerId == viewer.Id.Value);

    /// <summary>O que a peça pesa e ergue com o vento de hoje no lugar da casa dona, presa pela linha ou solta, e o que ergue com gente a bordo (nada
    /// no vento forte demais).</summary>
    private static (long MassG, long LiftG, long AboardG) Lift(WorldState world, Design design, CraftedItem item, InventionRules rules)
    {
        var air = rules.Air!;
        var at = world.FindHousehold(new LivingWorld.Domain.Shared.HouseholdId(item.HouseholdId))?.Location;
        int wind = at is { } cell && LivingWorld.Simulation.Climate.WeatherNow.RowAt(world, cell) is { } row ? row.WindDecims * 100 : air.WindMmS;
        var f = PhysicsEvaluator.Fly(design.Parts, rules, rules.AllMaterials);
        long aboard = wind > air.SafeWindMmS ? 0 : f.FreeG(air, 0) * item.QualityPm / 1000;
        return (f.MassG, Math.Max(aboard, f.LineG(air, wind) * item.QualityPm / 1000), aboard);
    }

    private static (long MassG, long CapacityG) Measure(Design design, byte function, InventionRules rules)
    {
        if (function == HaulInvention.Function)
        {
            var h = PhysicsEvaluator.Haul(design.Parts, rules);
            return (h.MassG, h.Works ? h.CapacityG : 0);
        }
        if (function == CarryInvention.Function)
        {
            var c = PhysicsEvaluator.Contain(design.Parts, rules);
            return (c.MassG, c.Works ? c.CapacityG : 0);
        }
        var p = PhysicsEvaluator.Evaluate(design.Parts, rules, rules.ReferenceRiderKg);
        return (p.MassG, p.Works ? p.PayloadG : 0);
    }
}
