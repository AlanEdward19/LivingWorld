using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Shared.Snapshot;

/// <summary>O mundo como se gravava entre a #860 e a #1025: com a planta inteira, e não só com o que ela muda.</summary>
public static class WholeLayoutSave
{
    public static JsonNode Of(WorldState world)
    {
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        var rules = saved["CityRules"]!.AsObject();
        if (!rules.Remove("LayoutChanges")) throw new InvalidOperationException("o mundo já grava a planta inteira, ou nenhuma");
        rules["Layout"] = JsonNode.Parse(JsonSerializer.Serialize(world.CityRules.Layout, WorldSnapshot.PersistedJson));
        return saved;
    }

    /// <summary>O mesmo mundo, aberto de um salvo assim: ele continua gravado inteiro, com o hash daquela época.</summary>
    public static WorldState Reopen(WorldState world) => WorldSnapshot.Deserialize(Of(world).ToJsonString());
}
