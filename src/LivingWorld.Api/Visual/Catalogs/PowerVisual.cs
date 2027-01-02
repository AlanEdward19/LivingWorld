using System.Text.Json.Serialization;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Study;

namespace LivingWorld.Api.Visual.Catalogs;

/// <summary>O ponto do mundo em que o golpe bate: células (fracionárias) e metros de altura.</summary>
public sealed record PowerHitVisual(double X, double Y, double H);

/// <summary>Um uso de poder em curso: o efeito (id do bloco <c>Presentation</c>), quando começou (ms de mundo), quanto dura e o alvo. No que dispara,
/// quando o golpe sai do corpo, e quando e onde ele bate (a parede, o corpo ou o chão): o instante e o ponto em que o dano acontece.</summary>
public sealed record PowerCastVisual(
    string EffectId, long StartMs, long DurationMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? TargetNpcId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CellCoord? TargetCell,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ReleaseMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? HitMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerHitVisual? HitAt = null);

/// <summary>O ponto em que o fio prende: células (fracionárias) e metros de altura.</summary>
public sealed record PowerAnchorVisual(double X, double Y, double Height);

/// <summary>O corpo fora do chão: <c>Kind</c> é <c>flight</c>, <c>leap</c>, <c>tether</c>, <c>climb</c> (grudado por fora do prédio
/// <c>AnchorBuildingId</c>, no ponto <c>Anchor</c>) ou <c>roof</c> (de pé no telhado dele, na altura do alto da parede); <c>Height</c> em metros agora. No salto e na amarra vêm
/// a saída, a chegada (ms de mundo), a célula do pouso, o ápice do arco, a altura da saída
/// (omitida do chão), a da chegada (<c>ToHeight</c>, só num telhado) e o prédio e o ponto em que o fio prende. Na viagem voando de um NPC vêm as células do caminho e a altura em cada uma (a subida e a
/// descida repetem a célula), percorridas da saída à chegada da viagem.</summary>
public sealed record PowerAirVisual(
    string Kind, double Height,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? StartMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? EndMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Apex = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CellCoord? ToCell = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? AnchorBuildingId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? FromHeight = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerAnchorVisual? Anchor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ValueList<CellCoord>? Route = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ValueList<double>? RouteHeights = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ToHeight = null);

/// <summary>ADR-0073: o uso de poder visível de um NPC (contrato do épico #687). <c>Charge</c> é a fração da reserva enquanto carrega (0 parado);
/// <c>Energy</c>/<c>EnergyMax</c> em unidades inteiras, para o delta não mudar a cada quadro.</summary>
public sealed record PowerVisual(
    bool Manifested,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FormId,
    double Charge, int Energy, int EnergyMax, ValueList<PowerCastVisual> Casts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerAirVisual? Air = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerWeakVisual? Weak = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StudyGarb? Garb = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Veiled = false)
{
    /// <summary>Nulo para quem não porta poder. Só lê; quem não porta custa uma busca na lista de portadores.</summary>
    public static PowerVisual? Of(WorldState world, NpcId npcId)
    {
        if (world.CarrierOf(npcId) is not { PowerIds.Count: > 0 } carrier || world.FindNpc(npcId) is not { } npc)
            return RailOf(world, npcId) is { } rail ? new PowerVisual(false, null, 0, 0, 0, ValueList<PowerCastVisual>.Empty, rail) : LivingWorld.Simulation.Emergencies.EmergencyOffers.LedgeOf(world, npcId) is { } ledge // #1369: sem poder nenhum, no alto de um prédio
                ? new PowerVisual(false, null, 0, 0, 0, ValueList<PowerCastVisual>.Empty, new PowerAirVisual("roof", ledge.HeightM, AnchorBuildingId: ledge.Building)) : null;
        long now = world.CurrentDate.TotalMilliseconds;
        double energy = PowerEnergy.NowMilli(world, carrier) / 1000.0, max = PowerEnergy.MaxMilli(world, carrier) / 1000.0;
        var casts = (carrier.Runtime?.Casts ?? []).Where(c => c.StartMs + c.DurationMs > now)
            .Select(c => new PowerCastVisual(c.EffectId, c.StartMs, c.DurationMs, c.TargetNpcId,
                c.TargetX is { } x && c.TargetY is { } y ? new CellCoord(x, y) : null, c.Strike?.ReleaseMs, c.Strike?.HitMs,
                c.Strike is { } hit ? new PowerHitVisual(hit.X / 1000.0, hit.Y / 1000.0, hit.H / 1000.0) : null)).ToList();
        return new PowerVisual(carrier.IsManifested, carrier.Runtime?.FormId ?? StudyKits.LookOf(world, npc),
            max > 0 && carrier.Runtime?.ChargeFromMs is not null ? Math.Round(energy / max, 2) : 0,
            (int)Math.Floor(energy), (int)Math.Round(max), ValueList<PowerCastVisual>.Of(casts), AirOf(world, npc), PowerWeakVisual.Of(world, carrier), StudyRobes.Of(world, npc), StudyVeil.Covers(world, npc));
    }

    /// <summary>#1505: a bordo do trem: só a altura do trilho; onde o trem está o cliente sabe pelo relógio.</summary>
    private static PowerAirVisual? RailOf(WorldState world, NpcId id) => LivingWorld.Simulation.Railways.RailTrips.Aboard(world, id) is { } trip
        ? new PowerAirVisual("rail", trip.Line.HeightM) : null;

    private static PowerAirVisual? AirOf(WorldState world, LivingWorld.Domain.Population.Npc npc)
    {
        if (RailOf(world, npc.Id) is { } rail) return rail;
        double height = Math.Round(PowerMobility.HeightM(world, npc), 1);
        if (PowerMobility.AirOf(world, npc) is not { } air)
            return PowerMobility.FlightOf(world, npc) is not { } flight ? null
                : new PowerAirVisual(PowerAir.Flight, height, npc.ActionStartedAtMs, npc.TravelLegEndMs, Route: ValueList<CellCoord>.Of(flight.Cells),
                    RouteHeights: ValueList<double>.Of(flight.HeightsM.Select(h => Math.Round(h, 1)).ToList()));
        const double cell = LivingWorld.Domain.Population.FinePose.PerCell;
        if (air.Kind == PowerAir.Climb)
            return PowerMobility.OnRoof(world, npc) ? new PowerAirVisual("roof", height, AnchorBuildingId: air.AnchorBuilding)
                : new PowerAirVisual(air.Kind, height, AnchorBuildingId: air.AnchorBuilding,
                    Anchor: PowerMobility.HoldOf(world, npc) is { } hold ? new PowerAnchorVisual(hold.X, hold.Y, height) : null);
        return air.Kind == PowerAir.Flight && air.EndMs <= world.CurrentDate.TotalMilliseconds ? new PowerAirVisual(air.Kind, height)
            : air.Kind == PowerAir.Flight ? new PowerAirVisual(air.Kind, height, air.StartMs, air.EndMs, FromHeight: air.FromCm > 0 ? air.FromCm / 100.0 : null, ToHeight: air.ToCm > 0 ? air.ToCm / 100.0 : null) // #1361
            : new PowerAirVisual(air.Kind, height, air.StartMs, air.EndMs, air.ApexCm / 100.0,
                new CellCoord((int)Math.Floor(air.ToX / cell), (int)Math.Floor(air.ToY / cell)), air.AnchorBuilding,
                air.FromCm > 0 ? air.FromCm / 100.0 : null,
                air.AnchorBuilding is null ? null : new PowerAnchorVisual(air.AnchorX / cell, air.AnchorY / cell, air.AnchorCm / 100.0),
                ToHeight: air.ToCm > 0 ? air.ToCm / 100.0 : null);
    }
}

/// <summary>#1369: o que se vê de fora em quem está enfraquecido: <see cref="Strength"/> de 0 a 100 e, do que o atinge, o tipo mais forte (o cliente só o usa para a cor da luz).</summary>
public sealed record PowerWeakVisual(string Type, int Strength, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Color = null)
{
    /// <summary>De quanto em quanto a força muda para quem olha: cada passo perto da pedra não vira uma mensagem.</summary>
    private const int Step = 5;

    public static PowerWeakVisual? Of(WorldState world, ExtraordinaryCarrierState carrier)
    {
        string? ColorOf(string type) => ThrownVisual.LookOf(world, type)?.Color;
        if (carrier.Runtime?.WeakenedBy is { } silenced) return new(silenced, 100, ColorOf(silenced));
        return carrier.Runtime?.Weakened?.MaxBy(w => w.StrengthPm) is { StrengthPm: > 0 } strongest
            ? new(strongest.Type, (int)Math.Ceiling(strongest.StrengthPm / 10.0 / Step) * Step, ColorOf(strongest.Type)) : null;
    }
}
