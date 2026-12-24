using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>Um poder do corpo: o que declara, em quanto tempo volta a sair e por que não sai agora (<c>Refusal</c>, omitido se sai).
/// <c>Aim</c>, <c>RangeM</c>, <c>RadiusM</c> e <c>NeedsTarget</c> são a mira (<see cref="PowerAim"/>); <c>MaxHeightM</c> é o teto do voo que ele dá.</summary>
public sealed record PowerView(
    string Id, string Mode, IReadOnlyList<string> Effects, IReadOnlyList<string> Costs, bool FromForm, long ReadyInMs, bool Usable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EffectId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Refusal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Aim,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? RangeM,
    bool NeedsTarget,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? RadiusM = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? MaxHeightM = null);

/// <summary>Uma forma: se já a sabe, como se aprende, se está ativa, em quanto tempo volta a valer e por que não vale agora.</summary>
public sealed record PowerFormView(
    string Id, string PowerId, bool Known, bool Active, IReadOnlyList<string> Learn, IReadOnlyList<string> Costs, double Scale,
    double DrainPerSecond, long DurationMs, long ReadyInMs, bool Usable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EffectId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Refusal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null);

/// <summary>#1155: algo que o enfraquece agora: a força (0 a 100) e o tipo, omitido enquanto ele não descobriu o que é.</summary>
public sealed record PowerWeakenedView([property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Type, double Strength);

/// <summary>ADR-0073: tudo o que o jogador precisa para listar, usar, carregar e trocar de forma. Só lê.</summary>
public sealed record PowersView(
    bool Manifested, double Energy, double EnergyMax, double EnergyPerSecond, bool Charging, double Mastery,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FormId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? FormEndsInMs,
    IReadOnlyList<PowerView> Powers, IReadOnlyList<PowerFormView> Forms,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PowerWeakenedView>? Weakened = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerSunView? Sun = null)
{
    public static PowersView Of(WorldState world, TickContext ctx, Npc npc)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { } carrier) return new(false, 0, 0, 0, false, 0, null, null, [], []);
        long now = world.CurrentDate.TotalMilliseconds;
        var energy = PowerEnergy.DescriptorOf(world, carrier);
        return new PowersView(
            carrier.IsManifested,
            Math.Round(PowerEnergy.NowMilli(world, carrier) / 1000.0, 1),
            Math.Round(PowerEnergy.MaxMilli(world, carrier) / 1000.0, 1),
            energy is null ? 0 : Math.Round(PowerEnergy.RatePerHour(world, npc, carrier, energy) / 3600, 4),
            carrier.Runtime?.ChargeFromMs is not null,
            Math.Round((carrier.Runtime?.MasteryMilli ?? 0) / 1000.0, 1),
            carrier.Runtime?.FormId,
            carrier.Runtime is { FormUntilMs: > 0 } runtime ? Math.Max(0, runtime.FormUntilMs - now) : null,
            PowerEffects.Powers(world, carrier).Select(power =>
            {
                string? refusal = PowerCommands.UseRefusal(world, ctx, npc, power.Id);
                var aim = PowerAim.Of(power, world.Players.StrikeReachM);
                return new PowerView(power.Id, power.Mode, power.Effects, power.Costs, !carrier.PowerIds.Contains(power.Id, StringComparer.Ordinal),
                    PowerCasts.ReadyInMs(world, carrier, PowerCasts.TimerKey(power.Id)), refusal is null, power.Cast?.EffectId, refusal, aim.Kind, aim.RangeM, aim.Required,
                    power.Name, aim.RadiusM, PowerMobility.CeilingM(power.Effects) is > 0 and var ceiling ? ceiling : null);
            }).ToList(),
            PowerForms.All(world, carrier).Select(found =>
            {
                string? refusal = PowerForms.Refusal(world, ctx, npc, found.Form.Id);
                return new PowerFormView(found.Form.Id, found.Power.Id, PowerForms.Knows(carrier, found.Form), carrier.Runtime?.FormId == found.Form.Id,
                    found.Form.Learn, found.Form.Costs, found.Form.Scale, found.Form.DrainPerSecond, found.Form.DurationMs,
                    PowerCasts.ReadyInMs(world, carrier, PowerForms.TimerKey(found.Form.Id)), refusal is null, found.Form.EffectId, refusal, found.Form.Name);
            }).ToList(),
            PowerWeakness.Felt(npc, carrier),
            PowerSun.View(world, npc, carrier));
    }
}
