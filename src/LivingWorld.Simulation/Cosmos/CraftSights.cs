using LivingWorld.Domain.Cosmos;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cosmos;

/// <summary>#1181: o que alguém deste mundo sabe de uma nave a caminho.</summary>
/// <param name="Id">Um nome sem dizer de onde vem: isso ninguém daqui sabe.</param>
/// <param name="Measured">Um observatório mede o que o olho não dá: distância, velocidade e a hora em que chega.</param>
/// <param name="SinceMs">Desde quando se vê a olho nu; nulo quando só o observatório a vê.</param>
/// <param name="ArriveMs">Quando chega no ritmo de agora.</param>
public sealed record CraftSight(string Id, CraftGlow Glow, Vec3 ToLy, bool Measured, long? SinceMs, long ArriveMs);

/// <summary>#1181: só a luz do motor de quem vem freando conta algo (<see cref="GlowRules"/>). Nada se guarda: é lido quando alguém olha o céu.</summary>
public static class CraftSights
{
    public static IReadOnlyList<CraftSight> Of(WorldState world)
    {
        if (world.Cosmos is not { } cosmos || cosmos.Rules.Events.Flight.Craft?.Glow is not { } rules) return [];
        long now = world.CurrentDate.TotalMilliseconds;
        double eye = cosmos.Rules.Events.NakedEyeMagnitude, aided = Aided(world, rules);
        var seen = new List<CraftSight>();
        foreach (var who in VoyageOrders.Underway(world))
            if (who.Passage!.Glow(rules, now) is { } glow && glow.Magnitude <= Math.Max(eye, aided))
            {
                // quem mede agora não sabe dos perigos que ainda vêm: a previsão é a do caminho livre
                var plan = Passage.Of(cosmos, who, world.Sky?.Orders, new Outlook(now, null));
                seen.Add(new CraftSight(IdOf(world, who.Id), glow, who.Voyage.ToLy, glow.Magnitude <= aided, glow.Magnitude <= eye ? who.Passage.SeenFromMs(rules, eye) : null, plan.EndMs));
            }
        return seen;
    }

    /// <summary>A magnitude mais fraca que os observatórios em funcionamento mostram.</summary>
    private static double Aided(WorldState world, GlowRules rules)
    {
        double best = double.NegativeInfinity;
        foreach (var aid in rules.Aids)
            if (aid.Magnitude > best && world.Workplaces.Any(w => !w.Closed && w.Employees.Count > 0 && w.LocationType.Id == aid.LocationType)) best = aid.Magnitude;
        return best;
    }

    private static string IdOf(WorldState world, string voyage)
    {
        ulong mix = world.Seed;
        foreach (char c in voyage) mix = CosmosMath.Mix(mix, c);
        return $"light-{mix:x16}";
    }
}
