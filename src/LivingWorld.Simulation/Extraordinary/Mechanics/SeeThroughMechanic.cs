using System.Runtime.CompilerServices;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>#825: <c>perception.see-through:&lt;m&gt;</c>. Enquanto age, a parede não esconde ninguém até essa distância: quem o tem reage ao poder usado dentro
/// de casa, é olhar de que o outro se esconde, e testemunha o crime que vê.</summary>
public sealed class SeeThroughMechanic : ExtraordinaryMechanic
{
    public const string Key = "perception.see-through";
    public override string Prefix => Key;
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    public static readonly ExtraordinaryPrimitive<double> Sight = new(
        Key, Key + ":<m>", false, "carrier", PrimitiveSyntax.PositiveNumber(Key), allowTyped: false);

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Sight];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration) =>
        Sight.Parse(declaration) is { IsSuccess: false, Error: { } error } ? Result<PreparedMutation?>.Fail(error) : Result<PreparedMutation?>.Ok(null);

    private static readonly ConditionalWeakTable<IReadOnlyList<PowerDescriptor>, StrongBox<bool>> Declared = [];

    /// <summary>Algum poder ou forma do cenário o declara? Lido do dado uma vez por catálogo.</summary>
    internal static bool Exists(WorldState world) => Declared.GetValue(world.Extraordinary.Descriptors, static catalog => new StrongBox<bool>(
        catalog.Any(d => d.Effects.Concat(d.Forms?.SelectMany(f => f.Effects) ?? []).Any(e => Sight.TryParse(e, out _))))).Value;

    /// <summary>O poder de <paramref name="npc"/> alcança, agora, através das paredes, de <paramref name="from"/> até <paramref name="to"/>?</summary>
    internal static bool Reaches(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        if (world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return false;
        double dx = (from.X - to.X) * world.Players.CellM, dy = (from.Y - to.Y) * world.Players.CellM;
        foreach (string effect in PowerEffects.Of(world, carrier))
            if (Sight.TryParse(effect, out double meters) && dx * dx + dy * dy <= meters * meters) return true;
        return false;
    }

    /// <summary>#1369: até quantos metros ele vê através da parede agora, já sem o que a fraqueza, o sol e a reserva cortam; 0 = não vê.</summary>
    internal static double ReachM(WorldState world, Npc npc)
    {
        double most = 0;
        if (Exists(world) && world.CarrierOf(npc.Id) is { IsManifested: true } carrier)
            foreach (string effect in PowerEffects.Of(world, carrier))
                if (Sight.TryParse(effect, out double meters)) most = Math.Max(most, meters);
        return most;
    }
}
