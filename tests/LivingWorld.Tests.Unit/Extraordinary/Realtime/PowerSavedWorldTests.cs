using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Snapshot;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: o mundo gravado antes de formas, energia e origem continua abrindo. Nenhum campo novo sai no JSON de quem não os usa, e o
/// JSON sem eles reabre com o mesmo conteúdo e o mesmo hash.</summary>
public sealed class PowerSavedWorldTests
{
    private const string Culture = "\"CulturalResponses\": [ { \"CultureId\": 0, \"Manifestation\": \"brilho\", \"Response\": \"reverencia\" } ]";
    private const string Shines = "\"Manifestations\": [\"brilho\"]";

    /// <summary>Os campos que o ADR-0073 pôs em estado gravado, pelo campo que identifica o dono (nulo = o nome só existe nele).</summary>
    private static readonly (string? Owner, string Field)[] Added =
    [
        ("Reliability", "Energy"), ("Reliability", "Forms"), ("Reliability", "Cast"), ("Reliability", "Name"), ("PowerIds", "Runtime"), ("Manifestation", "Reaction"),
        ("CulturalResponses", "Origins"), (null, "PowerOrigins"), (null, "DamagePm"), (null, "RepairPm"), (null, "HeldUntilMs"), (null, "HeldBy"), (null, "AnswersTo"),
        (null, "AnswersUntilMs"), (null, "Aggressors"),
    ];

    [Fact]
    public void A_world_with_powers_of_the_old_kind_writes_none_of_the_new_fields_and_reopens_with_the_same_hash()
    {
        var a = Of(3, Power("luz", "\"npc.health:5\"", costs: "\"carrier.sleep:5\"", extra: Shines) + "," + Power("forca", mode: "Passive"), "luz",
            player: false, block: Culture);
        a.Clock.Run(a.World, 48);
        string json = WorldSnapshot.Serialize(a.World);
        var saved = JsonNode.Parse(json)!;

        Assert.Equal(0, Strip(saved));
        var reopened = WorldSnapshot.Deserialize(json);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(reopened));
    }

    [Fact]
    public void A_save_without_the_new_fields_reopens_to_the_same_canonical_json()
    {
        var a = Of(3, Power("luz", "\"combat.projectile:fogo:24:40:20\"", extra: $$"""
            {{Shines}}, "Name": "Luz", "Energy": { "Max": 100, "Regen": ["rest:4"] }, "Cast": { "EffectId": "risco", "WindupMs": 500 },
            "Forms": [ { "Id": "dourada" } ]
            """), "luz", apart: 6, block: Culture.Replace("\"Response\"", "\"Reaction\": \"awe:40\", \"Response\"", StringComparison.Ordinal)
            + ", \"Origins\": { \"Emitters\": [ { \"Id\": \"pedra\", \"Type\": \"brasa\", \"Source\": \"place:2:2\", \"RadiusM\": 3 } ] }");
        Assert.True(PowerCommands.Form(a.World, a.Ctx, a.Hero, "dourada").IsSuccess);
        Fight(a);
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(a.World))!;

        int stripped = Strip(saved);
        Assert.True(stripped >= 10, $"{stripped}");
        var reopened = JsonNode.Parse(WorldSnapshot.Serialize(WorldSnapshot.Deserialize(saved.ToJsonString())));
        Assert.Equal(Lasting(saved), Lasting(reopened!));
    }

    [Fact]
    public void The_positional_format_brings_back_the_runtime_the_damage_and_the_fight_with_the_same_hash()
    {
        var a = Of(3, Power("luz", "\"combat.projectile:fogo:24:40:20\", \"movement.ascend:30:10:5\"", extra: $$"""
            {{Shines}}, "Name": "Luz", "Energy": { "Max": 100, "Regen": ["rest:4"], "MasteryPerUse": 1 }, "Cast": { "EffectId": "risco", "WindupMs": 500, "DurationMs": 9000, "CooldownMs": 9000 },
            "Forms": [ { "Id": "dourada", "Name": "Forma dourada", "DurationMs": 60000 } ]
            """), "luz", apart: 6);
        Assert.True(PowerCommands.Form(a.World, a.Ctx, a.Hero, "dourada").IsSuccess);
        Fight(a);
        Assert.NotNull(a.State.Runtime);
        Assert.NotNull(a.Other.Combat!.Aggressors);
        Assert.Contains(a.World.Buildings, b => b.DamagePm > 0);

        var reopened = PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(reopened));
        Assert.Equal(("Luz", "Forma dourada"), (reopened.Extraordinary.Descriptors[0].Name, reopened.Extraordinary.Descriptors[0].Forms![0].Name));
        Assert.Equal(JsonSerializer.Serialize(a.State.Runtime), JsonSerializer.Serialize(reopened.CarrierOf(a.Hero.Id)!.Runtime));
        Assert.Equal(JsonSerializer.Serialize(a.Other.Combat), JsonSerializer.Serialize(reopened.FindNpc(a.Other.Id)!.Combat));
    }

    /// <summary>Um disparo que acerta a outra pessoa, ela presa, e um prédio danificado.</summary>
    private static void Fight(PowerArena a)
    {
        a.Fast(0);
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "luz", a.Other.Id, null).Value!.Applied);
        a.Fast(1000);
        PowerCombat.Grab(a.World, a.Ctx, a.Hero, a.Other, new LivingWorld.Simulation.Extraordinary.Mechanics.PowerGrab(20, 4000));
        StructureDamage.Strike(a.World, a.Ctx, a.Hero, a.World.Buildings.First(b => b.Position is not null), 40);
    }

    /// <summary>O JSON sem os contadores de sessão (<c>[Volatile]</c>), que a reabertura zera de propósito.</summary>
    private static string Lasting(JsonNode world)
    {
        foreach (string counter in new[] { nameof(WorldState.ResourceProduced), nameof(WorldState.ResourceConsumed) }) world.AsObject().Remove(counter);
        return world.ToJsonString();
    }

    private static int Strip(JsonNode? node)
    {
        int removed = 0;
        if (node is JsonObject o)
        {
            foreach (var (owner, field) in Added)
                if ((owner is null || o.ContainsKey(owner)) && o.Remove(field)) removed++;
            foreach (var (_, child) in o.ToList()) removed += Strip(child);
        }
        else if (node is JsonArray array)
            foreach (var child in array) removed += Strip(child);
        return removed;
    }
}
