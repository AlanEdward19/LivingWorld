using System.Text.Json.Serialization;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Api.Visual.Catalogs;

/// <summary>Um uso de poder em curso: o efeito (id do bloco <c>Presentation</c>), quando começou (ms de mundo), quanto dura e o alvo.</summary>
public sealed record PowerCastVisual(
    string EffectId, long StartMs, long DurationMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? TargetNpcId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CellCoord? TargetCell);

/// <summary>O corpo fora do chão: <c>Kind</c> é <c>flight</c>, <c>leap</c> ou <c>tether</c>; <c>Height</c> em metros agora. No salto e na amarra vêm
/// a saída, a chegada (ms de mundo), a célula do pouso, o ápice do arco e o prédio em que o fio prende.</summary>
public sealed record PowerAirVisual(
    string Kind, double Height,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? StartMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? EndMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Apex = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CellCoord? ToCell = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? AnchorBuildingId = null);

/// <summary>ADR-0073: o uso de poder visível de um NPC (contrato do épico #687). <c>Charge</c> é a fração da reserva enquanto carrega (0 parado);
/// <c>Energy</c>/<c>EnergyMax</c> em unidades inteiras, para o delta não mudar a cada quadro.</summary>
public sealed record PowerVisual(
    bool Manifested,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FormId,
    double Charge, int Energy, int EnergyMax, ValueList<PowerCastVisual> Casts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerAirVisual? Air = null)
{
    /// <summary>Nulo para quem não porta poder. Só lê; quem não porta custa uma busca na lista de portadores.</summary>
    public static PowerVisual? Of(WorldState world, NpcId npcId)
    {
        if (world.CarrierOf(npcId) is not { PowerIds.Count: > 0 } carrier || world.FindNpc(npcId) is not { } npc) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        double energy = PowerEnergy.NowMilli(world, npc, carrier) / 1000.0, max = PowerEnergy.MaxMilli(world, carrier) / 1000.0;
        var casts = (carrier.Runtime?.Casts ?? []).Where(c => c.StartMs + c.DurationMs > now)
            .Select(c => new PowerCastVisual(c.EffectId, c.StartMs, c.DurationMs, c.TargetNpcId,
                c.TargetX is { } x && c.TargetY is { } y ? new CellCoord(x, y) : null)).ToList();
        return new PowerVisual(carrier.IsManifested, carrier.Runtime?.FormId,
            max > 0 && PowerEnergy.IsCharging(npc, carrier) ? Math.Round(energy / max, 2) : 0,
            (int)Math.Floor(energy), (int)Math.Round(max), ValueList<PowerCastVisual>.Of(casts), AirOf(world, npc));
    }

    private static PowerAirVisual? AirOf(WorldState world, LivingWorld.Domain.Population.Npc npc)
    {
        double height = Math.Round(PowerMobility.HeightM(world, npc), 1);
        if (PowerMobility.AirOf(world, npc) is not { } air) return height > 0 ? new PowerAirVisual(PowerAir.Flight, height) : null;
        return air.Kind == PowerAir.Flight ? new PowerAirVisual(air.Kind, height)
            : new PowerAirVisual(air.Kind, height, air.StartMs, air.EndMs, air.ApexCm / 100.0,
                new CellCoord((int)(air.ToX / LivingWorld.Domain.Population.FinePose.PerCell), (int)(air.ToY / LivingWorld.Domain.Population.FinePose.PerCell)), air.AnchorBuilding);
    }
}
