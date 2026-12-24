using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Invention;

/// <summary>#179: o que se sabe de uma peça inventada ao olhá-la. A ideia geral é de qualquer um: <see cref="Load"/> diz se leva "less", "same" ou
/// "more" do que uma pessoa nas costas ("none" = não funciona); <see cref="Wear"/>, se está "good", "worn" ou "failing" (os terços da vida). Os números
/// só vêm para quem a usa ou possui: peso e carga em gramas, e a vida que resta em ‰ e em horas do mundo, se ninguém mais a gastar. A peça que voa
/// (#178) não tem leitura.</summary>
public sealed record ItemReading(
    string Load, string Wear,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? MassG = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? CapacityG = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? LifeLeftPm = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? HoursLeft = null)
{
    /// <summary>A leitura de <paramref name="item"/> por <paramref name="viewer"/> (nulo = alguém de fora). Nula no mundo sem o bloco
    /// <c>Haul</c>. Pura e sem os memos do livro, que a thread do passo escreve.</summary>
    public static ItemReading? Of(WorldState world, CraftedItem item, Npc? viewer)
    {
        if (world.InventionRules is not { Haul: not null } rules || world.Invention is not { } ledger
            || ledger.FindDesign(item.DesignId) is not { } design) return null;
        if (ledger.IsAir(design.Id)) return null; // #178: mostrar o que ela ergue espera a aprovação do dono; a conta da água daria um número errado
        var (mass, capacity) = Measure(design, ledger.FunctionOf(design.Id), rules);
        capacity = capacity * item.QualityPm / 1000;
        long body = rules.FootCarryKg * 1000L;
        string load = capacity <= 0 ? "none" : capacity < body ? "less" : capacity > body ? "more" : "same";

        // o quanto a peça durava ao ficar pronta (material × qualidade, como em NewItem); o conserto não a faz melhor que nova
        long full = Math.Max(1, InventionSystem.FullLifeTicks(world, design) * item.QualityPm / 1000);
        long left = Math.Clamp(item.ExpiresTick - world.CurrentDate.TotalHours, 0, full);
        int leftPm = (int)(left * 1000 / full);
        string wear = left * 3 > full * 2 ? "good" : left * 3 > full ? "worn" : "failing";
        return Knows(ledger, item, viewer) ? new ItemReading(load, wear, mass, capacity, leftPm, left) : new ItemReading(load, wear);
    }

    /// <summary>Quem a leva agora, quem é da casa dona e quem a fez e ainda a tem à venda.</summary>
    private static bool Knows(InventionLedger ledger, CraftedItem item, Npc? viewer) =>
        viewer is not null && (ledger.HeldBy(viewer.Id.Value) == item.Id || viewer.Household is { } home && home.Value == item.HouseholdId
            || item.ForSale && item.SellerId == viewer.Id.Value);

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
