using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Objects;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Invention;

/// <summary>#47: a invenção descrita como os outros objetos: forma e materiais tirados das partes, o ponto de uso (onde o corpo fica, para onde olha, a ação e a pose, do vocabulário
/// de <see cref="ObjectPoses"/>) tirado da função medida, e o que a sonda física mediu como efeito. <c>Category</c> é a função do design (<c>crossing</c>, <c>carry</c>, <c>haul</c>, <c>signal</c>, <c>air</c>).</summary>
public sealed record DesignObject(
    string Id, string Category, IReadOnlyList<DesignPartView> Shape, IReadOnlyList<MaterialLookView> Materials,
    IReadOnlyList<ObjectUsePoint> UsePoints, IReadOnlyList<ObjectEffect> Effects);

/// <summary>#47: a ponte do <see cref="Design"/> para a descrição de objeto. Volátil (ADR-0014): função pura do design e das regras, recomputável a qualquer hora, fora do snapshot e do hash,
/// e sem escrever nada no mundo. Só descreve: quem aplica o que a peça faz (a velocidade na água, a carga, o volume) continua sendo o motor da invenção, uma vez só.</summary>
public static class DesignObjects
{
    /// <summary>O que a sonda mediu, no nome do efeito. Nenhum é alvo de <see cref="ObjectEffectTargets"/>: a descrição não entra na conta de dormir, comer ou beber.</summary>
    public const string SpeedMps = "water-speed-mps", PayloadKg = "payload-kg", VolumeL = "volume-l", WatertightL = "watertight-l", AudibleM = "audible-m",
        LiftKg = "lift-kg", AirSpeedMps = "air-speed-mps";

    /// <summary>Do corpo à peça que ele segura ou puxa (m): o braço meio estendido.</summary>
    private const double ArmM = 0.45;

    /// <summary>Quem vai pendurado sob o oco de ar quente: os pés abaixo da boca dele (m).</summary>
    private const double HangM = 1.9;
    private const double M = 0.001;

    public static string IdOf(int designId) => FormattableString.Invariant($"design-{designId}");

    /// <summary>A descrição do design <paramref name="id"/>; nula se ele não existe, se virou lápide (não sobrou peça nem quem saiba) ou se não funciona pela sonda da sua função.</summary>
    public static DesignObject? Of(WorldState world, int id)
    {
        if (world.Invention is not { } ledger || world.InventionRules is not { } rules || ledger.FindDesign(id) is not { } design) return null;
        return Describe(design, ledger.FunctionOf(id), rules);
    }

    /// <summary>A descrição de todo design que funciona, na ordem do id.</summary>
    public static IReadOnlyList<DesignObject> All(WorldState world)
    {
        if (world.Invention is not { } ledger || world.InventionRules is not { } rules) return [];
        return ledger.Designs.OrderBy(d => d.Id).Select(d => Describe(d, ledger.FunctionOf(d.Id), rules)).OfType<DesignObject>().ToList();
    }

    internal static DesignObject? Describe(Design design, byte function, InventionRules rules)
    {
        var (point, effects) = function switch
        {
            HaulInvention.Function => Hauled(design.Parts, rules),
            CarryInvention.Function => Carried(design.Parts, rules),
            SignalInvention.Function => Struck(design.Parts, rules),
            AirInvention.Function => Lifted(design.Parts, rules), // #178
            0 => Crossed(design.Parts, rules),
            _ => (null, []), // função nova sem descrição ainda: calar é melhor que chamá-la de embarcação
        };
        return point is null ? null : new DesignObject(IdOf(design.Id), DesignQuery.FunctionName(function), DesignQuery.PartsOf(design), DesignQuery.LooksOf(design, rules), [point], effects);
    }

    /// <summary>Quem atravessa a água vai dentro da peça, no lugar em que a sonda a pesou, virado para o comprimento, impelindo-a.</summary>
    private static (ObjectUsePoint?, IReadOnlyList<ObjectEffect>) Crossed(IReadOnlyList<DesignPart> parts, InventionRules rules)
    {
        var p = PhysicsEvaluator.Evaluate(parts, rules, rules.ReferenceRiderKg);
        if (!p.Works) return (null, []);
        int seat = -1, height = int.MinValue; // a mesma regra da sonda (a pessoa no fundo do oco estanque mais baixo; sem oco, em cima de tudo)
        for (int i = 0; i < parts.Count; i++)
            if (parts[i].IsHollow && Tight(parts[i]) && (seat < 0 || parts[i].OffsetZMm + parts[i].WallMm < height)) (seat, height) = (i, parts[i].OffsetZMm + parts[i].WallMm);
        if (seat < 0)
            for (int i = 0; i < parts.Count; i++)
                if (seat < 0 || parts[i].Top > height) (seat, height) = (i, parts[i].Top);
        return (new ObjectUsePoint("ride", [parts[seat].OffsetXMm * M, height * M, parts[seat].OffsetYMm * M], 90, (int)ActionType.Travel, "work"),
            [new ObjectEffect(SpeedMps, p.SpeedMmS * M), new ObjectEffect(PayloadKg, p.PayloadG * M)]);

        bool Tight(DesignPart part) => Math.Max(rules.Material(part.Material)?.ImpermeabilityPm ?? 0, part.Coating > 0 ? rules.Material(part.Coating)?.ImpermeabilityPm ?? 0 : 0) >= rules.WatertightPm;
    }

    /// <summary>O que se leva consigo: nas costas, o corpo fica de costas para a peça que se prende a ele; nas mãos, fica atrás dela.</summary>
    private static (ObjectUsePoint?, IReadOnlyList<ObjectEffect>) Carried(IReadOnlyList<DesignPart> parts, InventionRules rules)
    {
        var c = PhysicsEvaluator.Contain(parts, rules);
        if (!c.Works) return (null, []);
        var (minX, _, _, _) = Bounds(parts);
        var point = c.Worn
            ? new ObjectUsePoint("wear", [minX * M, 0, 0], 270, (int)ActionType.Travel, "walk")
            : new ObjectUsePoint("hold", [minX * M - ArmM, 0, 0], 90, (int)ActionType.Travel, "walk");
        return (point, [new ObjectEffect(PayloadKg, c.CapacityG * M), new ObjectEffect(VolumeL, c.InnerMl * M), new ObjectEffect(WatertightL, c.WatertightMl * M)]);
    }

    /// <summary>Quem puxa por terra vai à frente da peça, de costas para ela, no sentido em que ela resiste menos.</summary>
    private static (ObjectUsePoint?, IReadOnlyList<ObjectEffect>) Hauled(IReadOnlyList<DesignPart> parts, InventionRules rules)
    {
        var h = PhysicsEvaluator.Haul(parts, rules);
        if (!h.Works) return (null, []);
        var (_, maxX, _, maxY) = Bounds(parts);
        bool across = PhysicsEvaluator.HaulsAcross(parts, rules);
        var point = across
            ? new ObjectUsePoint("pull", [0, 0, maxY * M + ArmM], 0, (int)ActionType.Travel, "walk")
            : new ObjectUsePoint("pull", [maxX * M + ArmM, 0, 0], 90, (int)ActionType.Travel, "walk");
        return (point, [new ObjectEffect(PayloadKg, h.CapacityG * M)]);
    }

    /// <summary>#187: quem bate na peça que se ouve longe fica em pé ao lado do comprimento dela, de frente, com ela ao alcance do braço. O alcance é o da peça bem feita.</summary>
    private static (ObjectUsePoint?, IReadOnlyList<ObjectEffect>) Struck(IReadOnlyList<DesignPart> parts, InventionRules rules)
    {
        if (rules.Signals is not { } signals || PhysicsEvaluator.Sound(parts, rules, signals) is not { Works: true } heard) return (null, []);
        var (_, _, minY, _) = Bounds(parts);
        return (new ObjectUsePoint("strike", [0, 0, minY * M - ArmM], 0, (int)ActionType.Socialize, "work"), [new ObjectEffect(AudibleM, heard.RangeM)]);
    }

    /// <summary>#178: a peça que ergue uma pessoa leva-a a bordo (sob o oco de ar quente, ou em cima da asa que ela mesma move); a que não a ergue sobe
    /// presa por uma linha, que alguém segura do chão, contra o vento. O que ergue é medido no vento de referência, a peça bem feita.</summary>
    private static (ObjectUsePoint?, IReadOnlyList<ObjectEffect>) Lifted(IReadOnlyList<DesignPart> parts, InventionRules rules)
    {
        if (rules.Air is not { } air || PhysicsEvaluator.Fly(parts, rules, rules.AllMaterials) is not { Works: true } flight) return (null, []);
        long seconds = air.MinFireMinutes * 60L, free = flight.FreeG(air, seconds), line = flight.LineG(air, air.WindMmS);
        var (minX, _, _, _) = Bounds(parts);
        if (free >= rules.ReferenceRiderKg * 1000L)
        {
            bool own = flight.ByOwnForce(air, seconds);
            double height = own ? parts.Max(p => p.Top) * M : parts.Min(p => p.OffsetZMm) * M - HangM;
            var aboard = new ObjectUsePoint("ride", [0, height, 0], 90, (int)ActionType.Travel, own ? "work" : "idle");
            return (aboard, own ? [new ObjectEffect(LiftKg, free * M), new ObjectEffect(AirSpeedMps, flight.OwnSpeedMmS * M)] : [new ObjectEffect(LiftKg, free * M)]);
        }
        return line <= 0 ? (null, []) : (new ObjectUsePoint("line", [minX * M - ArmM, 0, 0], 90, (int)ActionType.Travel, "work"), [new ObjectEffect(LiftKg, line * M)]);
    }

    private static (int MinX, int MaxX, int MinY, int MaxY) Bounds(IReadOnlyList<DesignPart> parts)
    {
        int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
        foreach (var p in parts)
        {
            minX = Math.Min(minX, p.OffsetXMm - p.LengthMm / 2);
            maxX = Math.Max(maxX, p.OffsetXMm + p.LengthMm / 2);
            minY = Math.Min(minY, p.OffsetYMm - p.SpanY / 2);
            maxY = Math.Max(maxY, p.OffsetYMm + p.SpanY / 2);
        }

        return (minX, maxX, minY, maxY);
    }
}
