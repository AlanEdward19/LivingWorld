using System.Globalization;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1369: o gelo (<c>ice</c>) ou a queimadura (<c>scorch</c>) no chão: o centro (milésimos de célula), o raio (cm) e até quando fica (ms de mundo).</summary>
public sealed record ElementMark(long Id, string Kind, long X, long Y, int RadiusCm, long UntilMs)
{
    public const string Ice = "ice", Scorch = "scorch";

    internal bool Covers(double x, double y, double cellM)
    {
        double dx = (X / 1000.0 - x) * cellM, dy = (Y / 1000.0 - y) * cellM, r = RadiusCm / 100.0;
        return dx * dx + dy * dy <= r * r;
    }
}

/// <summary>#1369: o que o frio e o calor de um disparo fazem com o mundo, seja de quem for o poder (<see cref="ElementRules"/>): o frio apaga fogo, mata lavoura, gela o chão e prende quem
/// pega; o feixe de calor marca o chão e pode arrancar um braço ou uma perna. O que pega fogo é do incêndio (<see cref="Fire.Fires"/>).</summary>
public static class PowerElements
{
    /// <summary>Marcas ao mesmo tempo: a mais velha some para a nova entrar.</summary>
    private const int MostMarks = 60;

    private const double BeamScorchM = 0.9;
    private const int AdultAge = 18;
    private const long MostHeldMs = 12_000;

    internal static bool IsCold(WorldState world, string type) => Has(world.Players.ElementsNow.Cold, type);

    private static bool Has(IReadOnlyList<string> types, string type)
    {
        for (int i = 0; i < types.Count; i++) if (types[i] == type) return true;
        return false;
    }

    /// <summary>O disparo chegou: o que ele faz com o chão, o fogo e a lavoura.</summary>
    /// <param name="open">Nada de pé o parou: bateu no chão ou se abriu ali.</param>
    internal static void Ground(WorldState world, TickContext ctx, PowerShot shot, ShotPoint stop, bool open)
    {
        var rules = world.Players.ElementsNow;
        bool burst = shot.Kind == PowerShotKind.Burst, low = stop.H <= StructureDamage.GroundM + (burst ? shot.RadiusM : 0);
        if (Has(rules.Cold, shot.Type))
        {
            double radius = burst ? shot.RadiusM : BeamScorchM;
            Fire.Fires.Quench(world, ctx, stop.X, stop.Y, radius, (int)Math.Min(1000, shot.Damage * rules.QuenchPmPerDamage));
            if (!low || !open) return;
            Blight(world, stop, radius, (int)Math.Min(1000, shot.Damage * rules.BlightPmPerDamage));
            var at = new CellCoord((int)Math.Floor(stop.X), (int)Math.Floor(stop.Y));
            double warmth = WeatherNow.TemperatureAt(world, at, world.CurrentDate.TotalHours), lasts = Math.Clamp(1.9 - 0.045 * warmth, 0.4, 6); // no calor o gelo some logo; no inverno fica
            Mark(world, ElementMark.Ice, stop, radius, shot.Damage * rules.IceSecondsPerDamage * lasts * 1000);
        }
        else if (low && open && Has(rules.Hot, shot.Type))
        {
            double radius = burst ? shot.RadiusM * 0.7 : BeamScorchM;
            Thaw(world, stop, radius);
            Blight(world, stop, radius, 1000); // a planta verde não pega fogo, mas ali ela torrou; a madura é do incêndio
            Mark(world, ElementMark.Scorch, stop, radius, rules.ScorchHours * WorldMillis.PerHour);
        }
    }

    /// <summary>O disparo feriu esta pessoa em <paramref name="harm"/>: o frio a prende; o feixe que corta pode levar um membro.</summary>
    internal static void Body(WorldState world, TickContext ctx, Npc by, Npc struck, PowerShot shot, int harm, string? powerId)
    {
        if (harm <= 0 || !struck.IsAlive) return;
        var rules = world.Players.ElementsNow;
        if (Has(rules.Cold, shot.Type) && rules.HoldSecondsPerDamage > 0)
        {
            Freeze(world, ctx, by, struck, (long)Math.Round(harm * rules.HoldSecondsPerDamage * 1000));
        }
        else Heat(world, struck, shot, harm);
        if (shot.Kind == PowerShotKind.Beam && !Has(rules.Cold, shot.Type) && struck.Health <= rules.CutBelowHealth && Has(rules.Cuts, shot.Type)) Sever(world, ctx, by, struck, rules, harm, powerId);
    }

    /// <summary>#1426: o gelo engrossa até o limite. Quem ninguém joga já começa a forçar: o tempo sai descontado do que a força dele e o próprio calor tiram, pelo mesmo preço de quem joga.</summary>
    private static void Freeze(WorldState world, TickContext ctx, Npc by, Npc struck, long addsMs)
    {
        bool ice = struck.Combat is { IcedUntilMs: > 0 } cold && cold.IcedUntilMs == cold.HeldUntilMs;
        if (!ice && PowerCombat.IsHeld(world, struck) && struck.Combat!.HeldBy != struck.Id.Value) return; // a corda ou a mão que já o segura não vira gelo, nem solta antes por causa dele
        long now = world.CurrentDate.TotalMilliseconds, left = Math.Max(0, (struck.Combat?.HeldUntilMs ?? 0) - now), since = IsIced(world, struck) ? struck.Combat!.IcedAtMs : now;
        if (struck.ControllerId is null)
        {
            long melts = OwnHeat(world, ctx, struck, by, addsMs), effort = (long)Math.Round((addsMs - melts) / (1 + Struggles(world, struck)));
            if (effort < addsMs - melts) Tire(world, struck, effort);
            addsMs = effort;
        }
        if (!struck.IsAlive) return; // o preço do próprio poder o levou
        PowerCombat.Seize(world, ctx, by, struck, Math.Min(MostHeldMs, left + addsMs));
        struck.SetCombat(struck.Combat! with { IcedUntilMs = struck.Combat.HeldUntilMs, IcedAtMs = since });
    }

    /// <summary>#1426: está preso no gelo agora (e não na mão de alguém, nem caído)?</summary>
    public static bool IsIced(WorldState world, Npc npc) =>
        npc.Combat is { IcedUntilMs: > 0, Thrown: null } c && c.IcedUntilMs == c.HeldUntilMs && PowerCombat.IsHeld(world, npc);

    /// <summary>Quantos segundos de gelo cada segundo de esforço tira: pela força do corpo contra a de um adulto comum; sem saúde, descanso ou fôlego, nenhum.</summary>
    private static double Struggles(WorldState world, Npc npc) =>
        !PlayerWalk.CanExert(world, npc, pace: 0) || PowerBreath.Share(world, npc) is <= 0 ? 0
            : world.Players.ElementsNow.StrugglePerSecond * Math.Clamp((npc.MuscleMass + 5) * AttributeMechanic.StrengthMultiplier(world, npc) / AdultForce, 0.25, 10);

    /// <summary>A força (massa muscular mais 5, como em <see cref="PowerCombat.Grip"/>) de um adulto comum.</summary>
    private const double AdultForce = 28;

    /// <summary>#1426: quem joga tenta andar preso: o esforço desde o último pedido gasta fôlego e encurta a prisão.</summary>
    internal static void Struggle(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds, since = now - npc.Combat!.StruggleAtMs;
        npc.SetCombat(npc.Combat with { StruggleAtMs = now });
        if (since <= 0 || since > world.Players.WalkIdleStop || Struggles(world, npc) is not (> 0 and var each)) return; // parou de forçar: recomeça agora
        Tire(world, npc, since);
        Melt(world, npc, (long)Math.Round(since * each));
    }

    private static void Tire(WorldState world, Npc npc, long ms)
    {
        var players = world.Players;
        npc.Step(npc.StepReadyAtMs, players.StepSleep * players.RunSleepFactor * players.ElementsNow.StruggleEffort * ms / WorldMillis.PerHour, world.CurrentDate.TotalMilliseconds);
        PowerBreath.Strain(world, npc, ms);
    }

    private static void Melt(WorldState world, Npc npc, long ms)
    {
        long until = Math.Max(world.CurrentDate.TotalMilliseconds, npc.Combat!.HeldUntilMs - ms);
        npc.SetCombat(npc.Combat with { HeldUntilMs = until, IcedUntilMs = until });
        if (world.FineTime && npc.ControllerId is null) world.ReplaceNpcWakeAtMs(npc.Id.Value, until);
    }

    /// <summary>#1426: o calor derrete o gelo que prende este corpo, tanto quanto o mesmo dano de frio prenderia: o que sai dele mesmo e o que o atinge.</summary>
    internal static void Heat(WorldState world, Npc npc, PowerShot shot, double damage)
    {
        var rules = world.Players.ElementsNow;
        if (Has(rules.Hot, shot.Type) && IsIced(world, npc)) Melt(world, npc, (long)Math.Round(damage * rules.HoldSecondsPerDamage * 1000));
    }

    /// <summary>O que o próprio calor de quem ninguém joga tira deste gelo: usa o primeiro disparo quente que estiver pronto, e paga por ele. Quem esconde o que porta não o usa à vista de outros (<see cref="PowerConduct.Shy"/>), e quem usa é visto.</summary>
    private static long OwnHeat(WorldState world, TickContext ctx, Npc npc, Npc by, long addsMs)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier || PowerConduct.Shy(world, npc, by)) return 0;
        var rules = world.Players.ElementsNow;
        foreach (var power in PowerEffects.Powers(world, carrier))
            foreach (string effect in power.Effects)
            {
                if (!PowerShots.TryRead(effect, out var shot) || !Has(rules.Hot, shot.Type)) continue;
                if (PowerCommands.UseRefusal(world, ctx, npc, power.Id) is not null || PowerToll.Accepts(world, ctx, npc, power, power.Costs, null) <= 0
                    || !ExtraordinaryInvocationEngine.PayCosts(world, ctx, npc, power.Id, power.Costs).IsSuccess) break;
                if (power.Cast is { } cast && world.CarrierOf(npc.Id) is { } paid)
                    world.UpsertExtraordinaryCarrier(paid with { Runtime = PowerCasts.WithTimer(paid.Runtime ?? new PowerRuntime(), PowerCasts.TimerKey(power.Id), world.CurrentDate.TotalMilliseconds + cast.CooldownMs, world.CurrentDate.TotalMilliseconds) });
                PowerWitness.Shown(world, ctx, npc, power);
                return Math.Min(addsMs, (long)Math.Round(shot.Damage * rules.HoldSecondsPerDamage * 1000));
            }
        return 0;
    }

    /// <summary>Um braço ou uma perna a menos, para sempre: anda e trabalha com o que sobrou. Só em adulto, e a ferida do calor já fecha.</summary>
    private static void Sever(WorldState world, TickContext ctx, Npc by, Npc struck, ElementRules rules, int harm, string? powerId)
    {
        if (struck.AgeYears(world.CurrentDate) < AdultAge) return;
        var rng = ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"sever-{by.Id.Value}-{struck.Id.Value}-{powerId}-{world.CurrentDate.TotalMilliseconds}"));
        if (rng.NextDouble() >= rules.CutChance * harm / Math.Max(1, rules.CutPerHarm)) return;
        string limb = rng.NextDouble() < 0.6 ? BodyHarm.Arm : BodyHarm.Leg;
        if (struck.Left(limb) <= 0) return;
        PowerToll.Harm(struck, limb, 50_000, careDays: 0);
        string lost = limb == BodyHarm.Arm ? "um braço" : "uma perna";
        world.AddNpcMemory(struck.Id, MemoryCategory.Episodic, $"{struck.Name} perdeu {lost} no feixe de {by.Name}", 95, ctx.CurrentTick, [by.Id], struck.CurrentLocation,
            LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, null);
    }

    /// <summary>O gelo que há nesta célula agora.</summary>
    internal static bool Iced(WorldState world, CellCoord cell)
    {
        if (world.GroundMarks is not { } marks) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        for (int i = 0; i < marks.Count; i++)
            if (marks[i].Kind == ElementMark.Ice && marks[i].UntilMs > now && marks[i].Covers(cell.X + 0.5, cell.Y + 0.5, world.Players.CellM)) return true;
        return false;
    }

    /// <summary>De hora em hora: o que derreteu ou a grama cobriu sai da lista.</summary>
    internal static void Fade(WorldState world)
    {
        if (world.GroundMarks is not { } marks) return;
        long now = world.CurrentDate.TotalMilliseconds;
        for (int i = 0; i < marks.Count; i++)
            if (marks[i].UntilMs <= now) { world.SetGroundMarks(Left(marks, now)); return; }

        static List<ElementMark> Left(IReadOnlyList<ElementMark> marks, long now) => [.. marks.Where(m => m.UntilMs > now)]; // à parte: a hora sem marca não aloca
    }

    private static void Mark(WorldState world, string kind, ShotPoint at, double radiusM, double lastsMs)
    {
        long x = (long)Math.Round(at.X * 1000), y = (long)Math.Round(at.Y * 1000), now = world.CurrentDate.TotalMilliseconds, until = now + (long)lastsMs;
        var had = world.GroundMarks ?? [];
        // o mesmo lugar outra vez renova a marca, não empilha outra
        var near = had.FirstOrDefault(m => m.Kind == kind && m.Covers(at.X, at.Y, world.Players.CellM * 2));
        if (near is not null)
        {
            world.SetGroundMarks([.. had.Select(m => m == near ? m with { UntilMs = kind == ElementMark.Ice ? Math.Max(m.UntilMs, Math.Min(now + WorldMillis.PerHour, Math.Max(m.UntilMs, now) + (long)lastsMs)) : Math.Max(m.UntilMs, until), RadiusCm = Math.Max(m.RadiusCm, (int)(radiusM * 100)) } : m)]);
            return;
        }
        long id = had.Count == 0 ? 1 : had.Max(m => m.Id) + 1;
        world.SetGroundMarks([.. had.Skip(Math.Max(0, had.Count - MostMarks + 1)), new ElementMark(id, kind, x, y, (int)(radiusM * 100), until)]);
    }

    private static void Thaw(WorldState world, ShotPoint at, double radiusM)
    {
        if (world.GroundMarks is { } had && had.Any(m => m.Kind == ElementMark.Ice && m.Covers(at.X, at.Y, world.Players.CellM)))
            world.SetGroundMarks([.. had.Where(m => m.Kind != ElementMark.Ice || !m.Covers(at.X, at.Y, world.Players.CellM))]);
    }

    /// <summary>A lavoura é uma célula no motor e um campo no mundo: morre a parte do campo que o frio cobriu.</summary>
    private static void Blight(WorldState world, ShotPoint at, double radiusM, int pm)
    {
        const int reach = Fire.Fires.CropRadius;
        double cellM = world.Players.CellM, field = (2 * reach + 1) * (2 * reach + 1) * cellM * cellM, share = Math.Min(1, Math.PI * radiusM * radiusM / field);
        foreach (var crop in world.ActiveCropBatches)
        {
            if (Math.Abs(crop.Plot.X + 0.5 - at.X) > reach + 0.5 || Math.Abs(crop.Plot.Y + 0.5 - at.Y) > reach + 0.5) continue;
            crop.Blight((int)Math.Round(pm * share));
            world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.CropBatches));
        }
    }
}
