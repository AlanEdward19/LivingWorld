using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergencies;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#1369: uma emergência que se vê agora: o tipo (<c>holdup</c>, <c>robbery</c>, <c>ledge</c>, <c>fall</c>, <c>plane</c>) ou o avião que só passa (<c>flight</c>). De um avião, o cliente
/// desenha o caminho de <c>From</c> a <c>To</c> entre <c>StartMs</c> e <c>EndMs</c> (ms do mundo), da altura <c>HeightM</c>: sem mensagem por quadro. <c>HeldBy</c>: quem o segura no ar.</summary>
public sealed record EmergencyVisual(long Id, string Kind, long? NpcId, int X, int Y, int FromX, int FromY, double HeightM, long StartMs, long EndMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? BuildingId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? HeldBy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Craft = null);

public static class EmergencyProjector
{
    /// <summary>As da cidade em foco e, de qualquer uma, os aviões, que se veem de longe.</summary>
    public static IReadOnlyList<EmergencyVisual> InCity(WorldState world, CityId city)
    {
        if (world.Emergencies is not { Scenes.Count: > 0 } ledger) return [];
        List<EmergencyVisual>? seen = null;
        foreach (var scene in ledger.Scenes)
        {
            if (scene.Stage != EmergencyScene.On || !scene.Aircraft && world.FindNpc(new NpcId(scene.Who))?.City != city) continue;
            (seen ??= []).Add(new EmergencyVisual(scene.Id, scene.Kind, scene.Aircraft ? null : scene.Who, scene.X, scene.Y, scene.FromX, scene.FromY, Math.Round(scene.HeightM, 1), scene.StartMs, scene.EndMs,
                scene.Building > 0 ? scene.Building : null, scene.Aircraft && scene.Helper >= 0 ? scene.Helper : null,
                scene.Aircraft ? world.EmergencyRules?.Flights?.FirstOrDefault(l => l.Id == scene.Line)?.Craft : null));
        }
        return (IReadOnlyList<EmergencyVisual>?)seen ?? [];
    }
}
