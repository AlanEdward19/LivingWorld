using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1452: o jeito de usar um poder que age enquanto se segura (<see cref="Hold"/>) ou que se carrega segurando e sai ao soltar (<see cref="Charge"/>); o resto é de um
/// toque. O que passa da duração de um uso cobra e fere na proporção do tempo: segurar 3 s rende o mesmo que o dado diz por segundo. Quem segura avisa de novo a mira; calado por
/// <see cref="KeepMs"/> de quem segura (o prazo cresce com o ritmo do mundo, <see cref="KeepFor"/>), o poder para sozinho.</summary>
public static class PowerHolds
{
    public const string Tap = "tap", Hold = "hold", Charge = "charge";

    internal const long KeepMs = 2000;

    /// <summary>O silêncio que vale quando o mundo anda <paramref name="pace"/> vezes o relógio de quem joga: os avisos vêm no tempo dele.</summary>
    internal static long KeepFor(double pace) => (long)Math.Clamp(KeepMs * pace, KeepMs, KeepMs * 3600.0);

    private const long LongMs = 1000; // o preparo que vale a pena segurar, e a explosão que dura como um sopro

    internal static bool IsManner(string manner) => manner is Tap or Hold or Charge;

    /// <summary>O que o dado diz (<see cref="PowerCastDescriptor.Manner"/>); calado, sai do tipo do disparo e dos tempos dele.</summary>
    public static string MannerOf(PowerDescriptor power)
    {
        if (power.Cast is not { } cast) return Tap;
        bool shoots = false, lasts = false;
        foreach (string effect in power.Effects)
        {
            if (!PowerShots.TryRead(effect, out var shot)) continue;
            shoots = true;
            lasts |= cast.DurationMs > 0 && (shot.Kind == PowerShotKind.Beam
                || shot.Kind == PowerShotKind.Burst && cast.DurationMs >= LongMs && cast.WindupMs * 2 < cast.DurationMs);
        }
        if (!shoots) return Tap;
        return cast.Manner ?? (cast.WindupMs >= LongMs ? Charge : lasts ? Hold : Tap);
    }

    /// <summary>Ele segura este poder agora?</summary>
    internal static bool Live(WorldState world, NpcId npc, string powerId, long keep = KeepMs) =>
        world.CarrierOf(npc)?.Runtime?.Held is { } held && held.PowerId == powerId && world.CurrentDate.TotalMilliseconds - held.LastMs <= Math.Max(keep, held.KeepMs ?? KeepMs);

    /// <summary>O preparo que ainda falta: quem carregou segurando já fez parte dele.</summary>
    internal static long WindupMs(WorldState world, NpcId npc, PowerDescriptor power)
    {
        long windup = power.Cast?.WindupMs ?? 0;
        return windup > 0 && MannerOf(power) == Charge && Live(world, npc, power.Id)
            ? Math.Max(0, windup - (world.CurrentDate.TotalMilliseconds - world.CarrierOf(npc)!.Runtime!.Held!.StartMs)) : windup;
    }

    /// <summary>Passou a segurar agora (o uso contínuo já saiu; o carregado ainda não), ou continua.</summary>
    /// <param name="firstCase">O número do próximo caso de crime antes deste uso.</param>
    internal static void Begin(WorldState world, Npc npc, PowerDescriptor power, long keep = KeepMs, long? firstCase = null)
    {
        if (!world.FineTime || world.CarrierOf(npc.Id) is not { } carrier) return;
        long now = world.CurrentDate.TotalMilliseconds;
        long? kept = keep > KeepMs ? keep : null;
        var held = Live(world, npc.Id, power.Id, keep) ? carrier.Runtime!.Held! with { LastMs = now, KeepMs = kept } : new PowerHeld(power.Id, now, FirstMs(power, now), now, kept, firstCase);
        var runtime = (carrier.Runtime ?? new PowerRuntime()) with { Held = held };
        if (kept is not null && MannerOf(power) == Hold) // com o tempo acelerado o primeiro disparo acabava antes do aviso seguinte
            runtime = runtime with
            {
                Casts = runtime.Casts?.Select(c => c.PowerId != power.Id || c.StartMs != held.StartMs ? c
                    : c with { DurationMs = Math.Max(c.DurationMs, now - c.StartMs + keep) }).ToList(),
            };
        Save(world, npc, carrier, runtime);
    }

    private static long FirstMs(PowerDescriptor power, long startMs) => startMs + power.Cast!.WindupMs + power.Cast.DurationMs;

    /// <summary>Continua segurando: cobra e fere pelo tempo que passou desde a última vez, na mira de agora. Sem fôlego, para; sem alvo ao alcance, segue sem cobrar.</summary>
    internal static PowerUseResult Go(WorldState world, TickContext ctx, Npc npc, PowerDescriptor power, NpcId? target, CellCoord? cell, long keep = KeepMs, double? pitch = null)
    {
        var carrier = world.CarrierOf(npc.Id)!;
        var held = carrier.Runtime!.Held!;
        var cast = power.Cast!;
        long now = world.CurrentDate.TotalMilliseconds, first = FirstMs(power, held.StartMs), since = held.PaidMs;
        if (now <= since)
        {
            Begin(world, npc, power, keep);
            return new PowerUseResult(power.Id, true, null, 0);
        }
        long Begun(long at) => (at - first + cast.DurationMs - 1) / cast.DurationMs; // quantos usos além do primeiro já começaram
        long Part(double whole) => PowerEnergy.Whole(whole / cast.DurationMs, now - first, now - since);
        var aimed = target is { } id && world.FindNpc(id) is { IsAlive: true } other ? other : npc;
        var shots = new List<(string Token, PowerShot Shot)>();
        string? blocked = null;
        foreach (string effect in PowerEffects.Effects(world, carrier, power, ExtraordinaryPowerStageSystem.EffectiveEffects(power, npc.AgeYears(world.CurrentDate), carrier.UseCount)))
        {
            if (!PowerShots.TryRead(effect, out var shot)) continue;
            shot = shot with { PitchDeg = pitch };
            blocked ??= PowerShots.Refusal(world, npc, aimed, cell, shot);
            shots.Add((effect, shot with { Damage = (int)Part(shot.Damage * Inheritance.PowerGeneticsMechanic.Intensity(world, npc, power.Id)) }));
        }
        if (blocked is null)
        {
            var costs = new List<string>();
            foreach (string cost in PowerMastery.Costs(world, carrier, power.Id, power.Costs)) // o desconto do domínio é no uso inteiro: em cada parte ele sumiria no arredondar
                if (cost.LastIndexOf(':') is > 0 and var at && int.TryParse(cost.AsSpan(at + 1), out int whole) && Part(whole) is > 0 and var part) costs.Add($"{cost[..at]}:{part}");
            long attempt = world.NextEventId;
            bool real = PowerMastery.IsReal(world, npc.Id, power.Id, aimed.Id);
            bool slipped = Slips(world, ctx, carrier, power, Begun(now) - Begun(since), attempt)
                && ExtraordinaryInvocationEngine.CostsNow(world, ctx, npc, power.Id, costs).Missing == 0;
            if (slipped) costs.RemoveAll(c => c.StartsWith(ExtraordinaryInvocationEngine.HealthCost, StringComparison.Ordinal));
            if (ExtraordinaryInvocationEngine.PayCosts(world, ctx, npc, power.Id, costs, use: false, eased: true) is { IsSuccess: false, Error: var broke })
            {
                Stop(world, npc, power);
                return new PowerUseResult(power.Id, false, broke, PowerCasts.ReadyInMs(world, world.CarrierOf(npc.Id)!, PowerCasts.TimerKey(power.Id)));
            }
            if (!npc.IsAlive) return new PowerUseResult(power.Id, true, null, 0);
            if (slipped)
            {
                Stop(world, npc, power);
                PowerMastery.Slipped(world, ctx, npc.Id, power.Id, attempt);
                return new PowerUseResult(power.Id, false, PowerMastery.SlipReason, PowerCasts.ReadyInMs(world, world.CarrierOf(npc.Id)!, PowerCasts.TimerKey(power.Id)));
            }
            carrier = world.CarrierOf(npc.Id)!;
            double practiced = PowerCasts.Practiced(world, power, carrier, costs.Count > 0) * (real ? world.Extraordinary.Mastery?.RealFactor ?? 1 : 1) * (now - since) / cast.DurationMs;
            if (practiced > 0)
                carrier = carrier with
                {
                    Runtime = PowerMastery.Practiced(world, PowerEnergy.Settled(world, carrier) with { MasteryMilli = PowerEnergy.Practice(carrier.Runtime!.MasteryMilli, practiced) }, power.Id, practiced),
                };
        }
        var runtime = carrier.Runtime!;
        var casts = runtime.Casts?.Select(c => c.PowerId != power.Id || c.StartMs != held.StartMs ? c
            : c with { DurationMs = now - held.StartMs + keep, TargetNpcId = aimed == npc ? null : aimed.Id.Value, TargetX = cell?.X, TargetY = cell?.Y }).ToList();
        Save(world, npc, carrier, PowerCasts.WithTimer(runtime, PowerCasts.TimerKey(power.Id), now + keep + PowerMastery.CooldownMs(world, carrier, power.Id, cast.CooldownMs), now) with
        {
            Casts = casts,
            Held = held with { PaidMs = now, LastMs = now, KeepMs = keep > KeepMs ? keep : null },
        });
        if (blocked is not null) return new PowerUseResult(power.Id, false, blocked, 0);
        foreach (var (token, shot) in shots)
            if (shot.Damage > 0) PowerShots.Stream(world, ctx, npc, aimed, cell, token, shot, new ShotUse(power.Id, held.StartMs));
        return new PowerUseResult(power.Id, true, null, 0);
    }

    /// <summary>#1444: segurar é usar de novo a cada duração: em cada uma o poder ainda não controlado pode escapar, com a chance de um uso.</summary>
    private static bool Slips(WorldState world, TickContext ctx, ExtraordinaryCarrierState carrier, PowerDescriptor power, long uses, long attempt)
    {
        if (uses <= 0 || PowerMastery.SlipChance(world, carrier, power) is not (> 0 and var chance)) return false;
        double stays = 1;
        for (long i = 0; i < uses && stays > 0.001; i++) stays *= 1 - chance;
        return ctx.DrawFor("power-slip", attempt) < 1 - stays;
    }

    /// <summary>Soltou: o que se via acaba agora e a recarga corre daqui. Quem soltou antes de o disparo sair deu um toque: ele sai como sempre.
    /// No que se carrega é a desistência: a carga acaba sem sair, sem custo e sem recarga.</summary>
    internal static void Stop(WorldState world, Npc npc, PowerDescriptor power)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime: { Held: { } held } runtime } carrier || held.PowerId != power.Id) return;
        long now = world.CurrentDate.TotalMilliseconds;
        runtime = runtime with { Held = null };
        if (MannerOf(power) == Hold && now >= held.StartMs + power.Cast!.WindupMs)
        {
            var casts = runtime.Casts?.Select(c => c.PowerId != power.Id || c.StartMs != held.StartMs ? c
                : c with { DurationMs = Math.Min(c.DurationMs, Math.Max(now, c.Strike?.HitMs ?? 0) - c.StartMs) }).Where(c => c.StartMs + c.DurationMs > now).ToList();
            runtime = runtime with { Casts = casts is { Count: > 0 } ? casts : null };
            if (held.PaidMs > FirstMs(power, held.StartMs)) runtime = PowerCasts.WithTimer(runtime, PowerCasts.TimerKey(power.Id), now + PowerMastery.CooldownMs(world, carrier, power.Id, power.Cast.CooldownMs), now);
        }
        Save(world, npc, carrier, runtime);
    }

    private static void Save(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerRuntime runtime) =>
        PowerEnergy.Commit(world, npc, carrier with { Runtime = runtime });
}
