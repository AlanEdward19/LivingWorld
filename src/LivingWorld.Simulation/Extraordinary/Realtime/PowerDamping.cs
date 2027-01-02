using System.Globalization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1155: um efeito cortado em parte: o mesmo token com o número menor. O que multiplica volta em direção a 1; o que soma, alcança ou fere
/// encolhe. O efeito sem tamanho (sentir, controlar, o teto do voo) fica inteiro até o corte ser total.</summary>
internal static class PowerDamping
{
    private enum Shape { Multiplier, LastWhole, Last, First }

    private static Shape? ShapeOf(string token)
    {
        int cut = token.IndexOf(':');
        string key = cut < 0 ? token : token[..cut];
        if (key.StartsWith(TransferMechanic.KeyPrefix, StringComparison.Ordinal) || NpcStatAccessors.TryGet(key, NpcStatMechanic.KeyPrefix, out _)) return Shape.LastWhole;
        return key switch
        {
            "attribute.fertility" or "attribute.strength" or "attribute.reaction-speed" or "skill.learn-rate" or "movement.speed-multiplier" or "movement.flight" => Shape.Multiplier,
            "combat.strike" or ProjectileMechanic.Key or BeamMechanic.Key or BurstMechanic.Key or GrabMechanic.Key or "attribute.perception" or "energy.restore" => Shape.LastWhole,
            ResistMechanic.Key or CombatWeakMechanic.Key or DangerSenseMechanic.Key or SeeThroughMechanic.Key => Shape.Last,
            LeapMechanic.Key or GlideMechanic.Key or TetherMechanic.Key or SprintMechanic.Key or ClimbMechanic.Key => Shape.First,
            _ => null,
        };
    }

    /// <summary>Os efeitos com <paramref name="left"/> (0 a 1) do que valem; o que chega a zero sai da lista.</summary>
    internal static IReadOnlyList<string> Of(WorldState world, ExtraordinaryCarrierState carrier, IReadOnlyList<string> effects, double left)
    {
        var kept = new List<string>(effects.Count);
        foreach (string effect in effects)
            if (One(world, carrier, effect, left) is { } smaller) kept.Add(smaller);
        return kept;
    }

    private static string? One(WorldState world, ExtraordinaryCarrierState carrier, string token, double left)
    {
        // o corpo de outra gravidade é uma força a mais, que também volta em direção à de todos
        if (PowerBody.Native(world, carrier, token, out var native))
            return string.Create(CultureInfo.InvariantCulture,
                $"{NativeBodyMechanic.Key}:{(1 + (PowerBody.GravityFactor(world, native) - 1) * left) * PowerBody.EnvironmentOf(world).GravityG:0.######}:{native.Star:0.######}");
        if (ShapeOf(token) is not { } shape) return token;
        string tail = token.EndsWith(TransferMechanic.FromTargetSuffix, StringComparison.Ordinal) ? TransferMechanic.FromTargetSuffix : "";
        var parts = token[..^tail.Length].Split(':');
        int at = shape == Shape.First ? 1 : parts.Length - 1;
        if (at < 1 || !double.TryParse(parts[at], NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return token;
        value = shape == Shape.Multiplier ? 1 + (value - 1) * left : value * left;
        if (shape == Shape.LastWhole) value = Math.Round(value, MidpointRounding.AwayFromZero);
        parts[at] = value.ToString("0.######", CultureInfo.InvariantCulture);
        return parts[at] is "0" or "-0" && shape != Shape.Multiplier ? null : string.Join(':', parts) + tail;
    }
}
