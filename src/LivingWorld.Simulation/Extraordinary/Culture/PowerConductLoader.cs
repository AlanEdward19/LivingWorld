using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerRealtimeLoader;

namespace LivingWorld.Simulation.Extraordinary.Culture;

/// <summary>#825: o bloco opcional <c>Extraordinary.Conduct</c>. Estrito como o resto: o erro cita o campo.</summary>
internal static class PowerConductLoader
{
    private const string Root = "Extraordinary.Conduct";

    internal static Result<PowerConductRules?> Load(JsonObject extraordinary)
    {
        if (extraordinary["Conduct"] is not { } node) return Result<PowerConductRules?>.Ok(null);
        try
        {
            var block = Object(node, Root, "SightM", "DefenseSeconds", "SeenStrikes");
            bool seen = false;
            if (block["SeenStrikes"] is { } flag && !(flag is JsonValue value && value.TryGetValue(out seen))) throw new FieldError($"{Root}.SeenStrikes: use true ou false");
            return Result<PowerConductRules?>.Ok(new PowerConductRules(
                block["SightM"] is null ? null : Number(block, Root, "SightM", 0, 1, 10_000), Number(block, Root, "DefenseSeconds", 60, 0, 3600), seen));
        }
        catch (FieldError error)
        {
            return Result<PowerConductRules?>.Fail(error.Message);
        }
    }
}
