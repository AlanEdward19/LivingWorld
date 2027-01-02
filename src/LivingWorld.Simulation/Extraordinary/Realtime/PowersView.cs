using LivingWorld.Simulation.Extraordinary.Mechanics;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>Um poder do corpo: o que declara, em quanto tempo volta a sair e por que não sai agora (<c>Refusal</c>, omitido se sai).
/// <c>Aim</c>, <c>RangeM</c>, <c>RadiusM</c> e <c>NeedsTarget</c> são a mira (<see cref="PowerAim"/>); <c>MaxHeightM</c> é o teto do voo que ele dá.
/// <c>Manner</c> (#1452): <c>hold</c> age enquanto se segura e <c>charge</c> carrega por <c>WindupMs</c> e sai ao soltar; omitido, sai num toque.</summary>
public sealed record PowerView(
    string Id, string Mode, IReadOnlyList<string> Effects, IReadOnlyList<string> Costs, bool FromForm, long ReadyInMs, bool Usable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EffectId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Refusal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Aim,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? RangeM,
    bool NeedsTarget,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? RadiusM = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? MaxHeightM = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerPriceView? Price = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Manner = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? WindupMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AimsPitch = false);

/// <summary>Uma forma: se já a sabe, como se aprende, se está ativa, em quanto tempo volta a valer e por que não vale agora.</summary>
public sealed record PowerFormView(
    string Id, string PowerId, bool Known, bool Active, IReadOnlyList<string> Learn, IReadOnlyList<string> Costs, double Scale,
    double DrainPerSecond, long DurationMs, long ReadyInMs, bool Usable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EffectId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Refusal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerPriceView? Price = null);

/// <summary>#1158: o que usar agora cobra do corpo; omitido no poder que não cobra. Os custos já vêm com o esforço (<c>Strain</c>); <c>Health</c> é a saúde
/// que sai com certeza; <c>Dangerous</c> pede confirmação antes do uso (<c>DeathPercent</c> volta no pedido: o motor recusa se o risco subiu); <c>WearPerDay</c> é a saúde máxima que só portar o poder tira por dia.</summary>
public sealed record PowerPriceView(
    IReadOnlyList<string> Costs, double Strain, int Health, bool Dangerous, double DeathPercent, IReadOnlyList<PowerHarmView> Harms, double WearPerDay)
{
    internal static PowerPriceView? Of(WorldState world, TickContext ctx, Npc npc, PowerDescriptor power, IReadOnlyList<string> costs) =>
        Of(power, PowerToll.PriceOf(world, ctx, npc, power, costs));

    private static PowerPriceView? Of(PowerDescriptor power, PowerPrice? of) =>
        of is not { } price ? null : new PowerPriceView(
            price.Costs, Math.Round(price.Strain, 1), price.Health, price.Overdrawn || price.DeathChance > 0 || price.Harms.Count > 0, Math.Round(100 * price.DeathChance, 1),
            [.. price.Harms.Select(h => new PowerHarmView(h.Harm, Math.Round(100 * h.Chance, 1), h.CareDays))], power.Toll!.WearPerDay);

    /// <summary>O preço de usar <paramref name="power"/> agora, com todas as etapas se ele abre uma passagem (#1166); quem já voa ou escala por ele só muda de altura, e isso não cobra nada.</summary>
    internal static PowerPriceView? OfUse(WorldState world, TickContext ctx, Npc npc, PowerDescriptor power) =>
        Of(power, PowerToll.PriceOfUse(world, ctx, npc, power)) is not { } price ? null : !PowerCommands.Holds(world, npc, power.Id) ? price
            : price with { Costs = [], Health = 0, Dangerous = false, DeathPercent = 0, Harms = [] };

    /// <summary>Por que não sai, se o risco de morrer passou do que o jogador leu ao confirmar (<paramref name="seen"/>, em %; nulo = não disse); senão, nulo.</summary>
    internal static string? RiskRefusal(PowerPriceView? price, double? seen) => seen switch
    {
        null => null,
        not (>= 0 and <= 100) => "seenDeathPercent: use de 0 a 100",
        _ when price?.DeathPercent > seen => string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{PlayerCommands.Conflict} seenDeathPercent: o risco de morrer subiu para {price.DeathPercent}%"),
        _ => null,
    };
}

/// <summary>#1158: um dano que este uso pode deixar (<c>wound</c>, <c>health</c>, <c>sight</c>, <c>hearing</c> ou <c>age</c>, com o tanto), a chance e em
/// quantos dias de cuidado sara (0 = nunca).</summary>
public sealed record PowerHarmView(string Harm, double Percent, double CareDays);

/// <summary>#1158: o que já ficou no corpo: quanto falta de saúde máxima, visão ou audição, e se sara com cuidado.</summary>
public sealed record BodyHarmView(string Kind, double Lost, bool Heals);

/// <summary>#1155: algo que o enfraquece agora: a força (0 a 100) e o tipo, omitido enquanto ele não descobriu o que é.</summary>
public sealed record PowerWeakenedView([property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Type, double Strength)
{
    /// <summary>#1435: o nome de tela do tipo, quando o catálogo lhe dá um; o tipo é só o id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Name => Type is null ? null : Catalog.PowerCatalogData.Embedded.Words.GetValueOrDefault(Type);
}

/// <summary>ADR-0073: tudo o que o jogador precisa para listar, usar, carregar (<c>Charges</c>: só se o dado o permite) e trocar de forma, e o fôlego da corrida (<c>Breath</c>, 0 a 1). <c>SeesThroughM</c> (#1013): até onde a parede não lhe esconde ninguém agora. Só lê.</summary>
public sealed record PowersView(
    bool Manifested, double Energy, double EnergyMax, double EnergyPerSecond, bool Charging, double Mastery,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FormId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? FormEndsInMs,
    IReadOnlyList<PowerView> Powers, IReadOnlyList<PowerFormView> Forms,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PowerWeakenedView>? Weakened = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<BodyHarmView>? Harms = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerSunView? Sun = null,
    bool Charges = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Breath = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? SeesThroughM = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SecretView? Secret = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LivingWorld.Simulation.Emergencies.EmergencyAlert>? Alerts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Emergencies.EmergencyEnd? News = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Focus = null)
{
    public static PowersView Of(WorldState world, TickContext ctx, Npc npc)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { } carrier) return new(false, 0, 0, 0, false, 0, null, null, [], []) { Secret = DoubleLife.View(world, npc), Alerts = LivingWorld.Simulation.Emergencies.EmergencyOffers.Alerts(world, npc), News = LivingWorld.Simulation.Emergencies.EmergencyOffers.NewsOf(world, npc) };
        long now = world.CurrentDate.TotalMilliseconds;
        var energy = PowerEnergy.DescriptorOf(world, carrier);
        var words = PowerCatalogData.Embedded;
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
                string? refusal = words.Explain(PowerCommands.UseRefusal(world, ctx, npc, power.Id), power.Effects);
                var aim = PowerAim.Of(power, world.Players.StrikeReachM);
                return new PowerView(power.Id, power.Mode, power.Effects, PowerMastery.Costs(world, carrier, power.Id, power.Costs), !carrier.PowerIds.Contains(power.Id, StringComparer.Ordinal),
                    PowerCasts.ReadyInMs(world, carrier, PowerCasts.TimerKey(power.Id)), refusal is null, power.Cast?.EffectId, refusal, aim.Kind, aim.RangeM, aim.Required,
                    words.Label(power.Id)?.Name ?? power.Name, aim.RadiusM, PowerMobility.CeilingM(power.Effects) is > 0 and var ceiling ? ceiling : null,
                    PowerPriceView.OfUse(world, ctx, npc, power), PowerHolds.MannerOf(power) is not PowerHolds.Tap and var manner ? manner : null,
                    PowerHolds.MannerOf(power) == PowerHolds.Charge ? power.Cast!.WindupMs : null,
                    power.Effects.Any(e => PowerShots.TryRead(e, out var shot) && shot.Kind == PowerShotKind.Beam));
            }).ToList(),
            PowerForms.All(world, carrier).Select(found =>
            {
                string? refusal = words.Explain(PowerForms.Refusal(world, ctx, npc, found.Form.Id), []);
                return new PowerFormView(found.Form.Id, found.Power.Id, PowerForms.Knows(carrier, found.Form), carrier.Runtime?.FormId == found.Form.Id,
                    found.Form.Learn, found.Form.Costs, found.Form.Scale, found.Form.DrainPerSecond, found.Form.DurationMs,
                    PowerCasts.ReadyInMs(world, carrier, PowerForms.TimerKey(found.Form.Id)), refusal is null, found.Form.EffectId, refusal, found.Form.Name,
                    PowerPriceView.Of(world, ctx, npc, found.Power, found.Form.Costs));
            }).ToList(),
            PowerWeakness.Felt(npc, carrier),
            npc.Harms?.Select(h => new BodyHarmView(h.Kind, Math.Round(h.LostMilli / 1000.0, 1), h.HealMilli > 0)).ToList(),
            PowerSun.View(world, npc, carrier),
            energy is { ChargePerSecond: > 0 }, // #1361: só quem o dado diz concentra a energia
            PowerBreath.Share(world, npc) is { } breath ? Math.Round(breath, 3) : null,
            Mechanics.SeeThroughMechanic.RangeM(world, npc),
            DoubleLife.View(world, npc), // #1369
            LivingWorld.Simulation.Emergencies.EmergencyOffers.Alerts(world, npc),
            LivingWorld.Simulation.Emergencies.EmergencyOffers.NewsOf(world, npc),
            Mechanics.TimeFocusMechanic.Of(world, carrier) is null ? null : PowerCommands.FocusOf(world, npc) is not null); // #1369: nulo = não tem a câmera lenta
    }
}
