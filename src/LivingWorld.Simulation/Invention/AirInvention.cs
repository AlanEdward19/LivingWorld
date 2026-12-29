using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Invention;

/// <summary>Ir por cima da água (#178), dentro do problema da travessia (AD-141): quem perde tempo no vau e resolve inventar às vezes pensa no
/// ar, mais quanto mais já falhou na água. A ideia nasce do pano que o vento leva e da fumaça que sobe: uma lâmina e um oco de cada material
/// que a pessoa conhece, do tamanho que ela acha que ergue o que precisa. Mesma busca, mesmo protótipo, mesmo ensino e cópia; o que muda é a
/// sonda. Nenhum nome aqui: a peça presa por linha leva a linha para a outra margem; a que ergue uma pessoa a leva a bordo.</summary>
internal static class AirInvention
{
    public const byte Function = 4;

    /// <summary>O que a física diz que a ideia resolve: levar gente, levar a linha ou nada; como falha e quanto vale a pena.</summary>
    internal readonly record struct Judgment(bool Works, bool Aboard, FailureMode Failure, long Score, long BuildMinutes = 0);

    internal static Judgment Judge(IReadOnlyList<DesignPart> parts, long riderG, int metres, InventionRules rules, IReadOnlyList<MaterialSpec> materials)
    {
        var air = rules.Air!;
        var f = PhysicsEvaluator.Fly(parts, rules, materials);
        if (!f.Works)
            return new Judgment(false, false, f.Failure, f.Failure switch
            {
                FailureMode.Breaks or FailureMode.Capsizes => 300_000,
                FailureMode.TooHeavy => 200_000 - Math.Min(150_000, (f.MassG - Math.Max(f.WindLiftG, f.GasLiftG)) / 10),
                _ => 0,
            });
        bool aboard = f.FreeG(air, SecondsOver(metres, air.WindMmS)) >= riderG;
        long line = f.LineG(air, air.WindMmS), needG = (long)metres * air.LineGramsPerM;
        if (!aboard && line < needG) return new Judgment(false, false, FailureMode.TooSmall, 400_000 + Math.Min(line, 100_000));
        return new Judgment(true, aboard, FailureMode.None, InventionSystem.WorksScore + (aboard ? 400_000 : 100_000) - f.BuildMinutes * 20L - f.MassG / 100, f.BuildMinutes);
    }

    internal static long SecondsOver(long metres, int speedMmS) => metres * 1000 / Math.Max(1, speedMmS);

    /// <summary>Pensa em ir por cima? Só quem já cruzou água a pé, com o problema que a trouxe até aqui.</summary>
    internal static bool Thinks(WorldState world, Npc npc, InventionMind water, WorldRng rng)
    {
        if (world.InventionRules!.Air is not { } air || world.Invention!.AirMindOf(npc.Id.Value) is not { NeedMl: > 0 }) return false;
        double chance = air.IdeaPm / 1000.0 * (0.5 + npc.Personality.Openness / 100.0) * (1 + water.Failures);
        return rng.NextDouble() < chance;
    }

    /// <summary>A água cruzada a pé, em metros, fica na ideia de ar da pessoa: é o que a peça precisa vencer.</summary>
    internal static void Crossed(WorldState world, Npc npc, int waterCells)
    {
        int metres = AirCrossing.Metres(world, waterCells);
        var mind = world.Invention!.AirMindOf(npc.Id.Value) ?? new InventionMind(npc.Id.Value, 0, 0, 0, 0, FailureMode.None, null, 0);
        if (metres > mind.NeedMl) world.Invention.PutAirMind(mind with { NeedMl = metres });
    }

    /// <summary>Os minutos de trabalho que cabem nas horas livres da pessoa pelos dias que ela aceita (<see cref="AirRules.MaxBuildDays"/>).</summary>
    private static long Patience(WorldState world, Npc npc) =>
        world.InventionRules!.Air!.MaxBuildDays * 60L * Math.Max(1, InventionSystem.FreeHours(world, npc, world.InventionRules));

    /// <summary>A pessoa termina esta peça no prazo que aceita? Vale para a que inventa, a que copia e a que já sabe fazer.</summary>
    internal static bool InTime(WorldState world, Npc npc, IReadOnlyList<DesignPart> parts) =>
        PhysicsEvaluator.Fly(parts, world.InventionRules!, world.InventionRules!.AllMaterials).BuildMinutes <= Patience(world, npc);

    internal static void Start(WorldState world, TickContext ctx, Npc npc, InventionMind water, double skill, WorldRng rng, long now)
    {
        var rules = world.InventionRules!;
        var air = rules.Air!;
        var ledger = world.Invention!;
        if (ledger.AirMindOf(npc.Id.Value) is not { } mind) return;
        world.InventionTally.AirIdeas++;
        bool nearWater = InventionSystem.NearWater(world, npc);
        var usable = rules.AllMaterials.Where(m => (nearWater || !m.NeedsWaterNearby) && m.Id != mind.DistrustedMaterial && RawMaterials.Within(world, npc, m)).ToList();
        var known = ledger.KnownBy(npc.Id.Value).Where(k => ledger.IsAir(k.DesignId)).Select(k => ledger.FindDesign(k.DesignId)?.Parts)
            .OfType<IReadOnlyList<DesignPart>>().ToList();
        var belief = InventionSystem.Belief(rules, usable, skill, rng, air: true);
        // quem não tem ofício erra também o quanto o vento e o fogo erguem
        double eye = rules.JudgmentNoisePm / 1000.0 * (100 - skill) / 100.0;
        // a rajada e o peso de lado só se aprendem vendo uma peça voar ou perdendo uma: antes disso ninguém os põe na conta
        bool green = known.Count == 0 && mind.Failures == 0;
        var judged = rules with
        {
            Air = air with
            {
                LiftPm = Math.Max(0, (int)(air.LiftPm * (1 + eye * (rng.NextDouble() * 2 - 1)))),
                FireHeatK = Math.Max(0, (int)(air.FireHeatK * (1 + eye * (rng.NextDouble() * 2 - 1)))),
                GustPm = green ? 1000 : air.GustPm,
                TiltPm = green ? 1000 : air.TiltPm,
            },
        };
        long riderG = InventionSystem.RiderKg(npc, rules) * 1000L;
        int metres = mind.NeedMl;
        var seeds = new List<IReadOnlyList<DesignPart>>();
        if (mind.LastTried is { } tried && Design.Decode(tried) is { } failed) seeds.Add(failed);
        seeds.AddRange(known);
        foreach (var m in belief)
        {
            if (m.CoatingOnly || !usable.Exists(u => u.Id == m.Id)) continue;
            if (Panel(m, (long)metres * air.LineGramsPerM, judged) is { } panel) seeds.Add([panel]);
            if (Hollow(m, (long)metres * air.LineGramsPerM, judged) is { } small) seeds.Add([small]);
            if (Hollow(m, riderG, judged) is { } large) seeds.Add([large]);
        }

        List<DesignPart>? best = null;
        Judgment verdict = default;
        long patience = Patience(world, npc);
        for (int v = 0; v < rules.VariantsPerAttempt && seeds.Count > 0; v++)
        {
            var seed = seeds[v == 0 && mind.LastTried is not null ? 0 : (int)(rng.NextDouble() * seeds.Count)];
            var variant = DesignSearch.Variant(seed, known, usable, mind.LastFailure, rng, air: true);
            var j = Judge(variant, riderG, metres, judged, belief);
            if (j.Works && j.BuildMinutes > patience) j = new Judgment(false, false, FailureMode.None, 500_000 - Math.Min(j.BuildMinutes / 1000, 90_000)); // voa, e não acaba nunca: a busca parte dela e encolhe
            if (best is null || j.Score > verdict.Score) { verdict = j; best = variant; }
        }
        ledger.PutAirMind(mind with { Attempts = mind.Attempts + 1 });
        ledger.PutMind(water with { Attempts = water.Attempts + 1 });
        if (best is null || !InventionSystem.Serves(verdict.Score)) { world.InventionTally.AirIdeasDiscarded++; return; } // nada parece voar, ou nada que se termine
        Schedule(world, ctx, npc, best, DesignOrigin.Invented, 0, verdict.Aboard, now);
    }

    /// <summary>Copia a peça que viu voar, se a termina no prazo que aceita.</summary>
    internal static void StartCopy(WorldState world, TickContext ctx, Npc npc, Design design, DesignOrigin origin, IReadOnlyList<DesignPart> parts, long now)
    {
        var rules = world.InventionRules!;
        long riderG = InventionSystem.RiderKg(npc, rules) * 1000L;
        int metres = Math.Max(1, world.Invention!.AirMindOf(npc.Id.Value)?.NeedMl ?? 1);
        if (!InTime(world, npc, parts)) { world.InventionTally.AirIdeasDiscarded++; return; }
        Schedule(world, ctx, npc, parts, origin, design.Id, Judge(design.Parts, riderG, metres, rules, rules.AllMaterials).Aboard, now);
    }

    private static void Schedule(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<DesignPart> parts, DesignOrigin origin, int parent, bool aboard, long now)
    {
        var rules = world.InventionRules!;
        var ledger = world.Invention!;
        long work = PhysicsEvaluator.Fly(parts, rules, rules.AllMaterials).BuildMinutes;
        long hours = Math.Max(1, work / 60);
        bool ready = InventionSystem.PrototypeMaterial(world, npc, parts, ref hours, out var got);
        long until = now + InventionSystem.DurationTicks(world, npc, hours);
        int index = ledger.MindIndex(npc.Id.Value);
        bool bench = ready && PrototypeBench.On(world); // #196: anda pelas horas de quem está na bancada
        if (index >= 0 && !bench) ledger.PutMind(ledger.Minds[index] with { BusyUntilTick = until });
        if (!ready) return;
        world.InventionTally.AirAttempts++;
        string payload = $"A|{npc.Id.Value}|{(int)origin}|{parent}|{(aboard ? 1 : 0)}|0|{Design.Encode(parts)}";
        if (bench) PrototypeBench.Open(world, ctx, npc, payload, parts, work, floats: false, got.Picked);
        else ctx.ScheduleEvent(until, InventionSystem.SystemName, payload);
    }

    /// <summary>A prova: a peça como saiu das mãos vai ao vento ou ao fogo. A que devia erguer gente e quebra derruba quem está nela.</summary>
    internal static int CompletePrototype(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<DesignPart> intended, DesignOrigin origin, int parent, bool aboard)
    {
        var rules = world.InventionRules!;
        var air = rules.Air!;
        var ledger = world.Invention!;
        long now = ctx.CurrentTick;
        double skill = InventionSystem.Skill(npc, rules);
        var rng = ctx.OneShot($"prototype-air-{npc.Id.Value}-{now}");
        var built = DesignSearch.AsBuilt(intended, rules.AllMaterials, (int)(rules.ManufacturingNoisePm * (100 - skill) / 100), rng);
        var mind = ledger.AirMindOf(npc.Id.Value) ?? new InventionMind(npc.Id.Value, 0, 0, 0, 0, FailureMode.None, null, 0);
        var judged = Judge(built, InventionSystem.RiderKg(npc, rules) * 1000L, Math.Max(1, mind.NeedMl), rules, rules.AllMaterials);
        if (!judged.Works)
        {
            if (RawMaterials.On(world)) DesignWorkshop.Salvage(world, npc, intended);
            CountFailure(world.InventionTally, judged.Failure);
            ledger.PutAirMind(mind with
            {
                Failures = mind.Failures + 1,
                LastFailure = judged.Failure,
                LastTried = Design.Encode(built),
                DistrustedMaterial = judged.Failure == FailureMode.Breaks ? built[^1].Material : mind.DistrustedMaterial,
            });
            ctx.LogEvent(WorldEventKind.PrototypeFailed, string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|{(int)judged.Failure}|0"), InventionSystem.SystemName);
            if (aboard && judged.Failure == FailureMode.Breaks) Fall(world, ctx, npc, built, 0, air.TrialHeightMm, rng);
            return 0;
        }

        var design = Design.Create(built, npc.Id.Value, now, parent, 0, origin);
        bool isNew = ledger.FindDesign(design.Id) is null;
        ledger.AddDesign(design);
        ledger.MarkAirDesign(design.Id);
        if (isNew) DesignNovelty.Register(world, design);
        ledger.Learn(new KnownDesign(npc.Id.Value, design.Id, 1000, origin, now));
        InventionSystem.AddItem(world, npc, design, skill, now);
        ledger.PutAirMind(mind with { LastTried = null, LastFailure = FailureMode.None });
        if (ledger.MindIndex(npc.Id.Value) is >= 0 and var w) ledger.PutMind(ledger.Minds[w] with { FrustrationMinutes = 0 });
        if (isNew && origin == DesignOrigin.Invented) world.InventionTally.AirInventions++;
        if (judged.Aboard) world.InventionTally.AirAboardDesigns++;
        ctx.LogEvent(WorldEventKind.DesignPrototyped,
            string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|{design.Id}|{(int)origin}|{parent}|0"), InventionSystem.SystemName);
        Naming.Denominating.AtBirth(world, ctx, Naming.Denominating.OfDesign(world, design.Id), npc.Culture.Id, npc.Id.Value); // #61
        if (aboard && judged.Aboard && rng.NextDouble() * 1000 < air.MishapPm) Fall(world, ctx, npc, built, design.Id, air.TrialHeightMm, rng);
        return design.Id;
    }

    /// <summary>A construção de quem sabe, conferida pela mesma sonda; devolve como falhou.</summary>
    internal static FailureMode Check(WorldState world, Npc npc, IReadOnlyList<DesignPart> built)
    {
        var rules = world.InventionRules!;
        int metres = Math.Max(1, world.Invention!.AirMindOf(npc.Id.Value)?.NeedMl ?? 1);
        return Judge(built, InventionSystem.RiderKg(npc, rules) * 1000L, metres, rules, rules.AllMaterials).Failure;
    }

    private static void CountFailure(InventionTally tally, FailureMode mode)
    {
        tally.AirPrototypeFailures++;
        if (mode is FailureMode.Breaks or FailureMode.Capsizes) tally.AirBroke++;
        else if (mode == FailureMode.TooHeavy) tally.AirTooHeavy++;
        else tally.AirTooSmall++;
    }

    /// <summary>A queda de quem estava a bordo: a lâmina aberta freia (a altura que conta é h' = H·(1 − e^(−h/H)), com H = massa ÷ (ρ·C·A)), a
    /// altura que conta fere, e mata metade a <see cref="AirRules.HalfLethalFallMm"/>. A ferida segue pela saúde dinâmica; a morte é acidente,
    /// com a causa dita.</summary>
    internal static void Fall(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<DesignPart> parts, int designId, int heightMm, WorldRng rng)
    {
        if (!npc.IsAlive || heightMm <= 0) return;
        var rules = world.InventionRules!;
        var air = rules.Air!;
        var f = PhysicsEvaluator.Fly(parts, rules, rules.AllMaterials);
        double metres = heightMm / 1000.0;
        if (f.PanelMm2 > 0)
        {
            double brake = (InventionSystem.RiderKg(npc, rules) + f.MassG / 1000.0) / (air.DensityGM3 / 1000.0 * air.FallDragPm / 1000.0 * f.PanelMm2 / 1_000_000.0);
            metres = brake * (1 - DeterministicMath.Exp(-metres / brake));
        }
        double share = metres * 1000 / air.HalfLethalFallMm;
        int harm = Math.Max(1, (int)Math.Round(100 * share / 1.5 * (0.7 + 0.6 * rng.NextDouble())));
        bool lethal = rng.NextDouble() < 0.5 * share * share || npc.Health - harm <= AliveNpcIndex.EndangeredHealth;
        world.InventionTally.AirFalls++;
        ctx.LogEvent(WorldEventKind.FlightFell, string.Create(CultureInfo.InvariantCulture,
            $"{npc.Id.Value}|{designId}|{heightMm}|{harm}|{(lethal ? "morto" : "ferido")}"), InventionSystem.SystemName);
        if (!lethal) { npc.SetHealth(npc.Health - harm); return; }
        world.InventionTally.AirDeaths++;
        NpcDeath.Apply(world, ctx, npc, WorldEventKind.Accident, FallCause);
    }

    internal const string FallCause = "queda no ar";

    /// <summary>Uma lâmina quadrada do material, da espessura mínima, com a área que o vento precisa para erguer a carga e ela mesma, com metade
    /// de folga; nulo se o material pesa mais do que o vento ergue (na conta de quem pensa).</summary>
    internal static DesignPart? Panel(MaterialSpec m, long loadG, InventionRules rules)
    {
        var air = rules.Air!;
        long liftGM2 = (long)air.DensityGM3 * air.LiftPm / 1000 * air.WindMmS / 1000 * air.WindMmS / 1000 / 2 * 1000 / rules.GravityMmS2;
        long selfGM2 = (long)m.DensityKgM3 * m.MinWallMm;
        if (liftGM2 <= selfGM2) return null;
        long side = PhysicsEvaluator.ISqrt(loadG * 3 / 2 * 1_000_000 / (liftGM2 - selfGM2));
        side = Math.Clamp((side + 9) / 10 * 10, m.MinWallMm * air.PanelThinness, m.MaxPieceMm);
        var p = new DesignPart(PartShape.Box, (short)side, (short)side, (short)m.MinWallMm, 0, (short)m.Id, 0, JointKind.Fixed, -1, 0, 0, 0);
        return PhysicsEvaluator.IsBuildable([p], [m]) ? p : null;
    }

    /// <summary>Um oco redondo de parede mínima, do menor tamanho que o ar quente ergue com a carga; nulo se nem o maior que o material dá sobe.</summary>
    internal static DesignPart? Hollow(MaterialSpec m, long loadG, InventionRules rules)
    {
        if (!m.Formable || m.ImpermeabilityPm < rules.Air!.GasTightPm) return null;
        for (int d = 200; d <= m.MaxPieceMm; d += Math.Max(100, d / 10))
        {
            var p = new DesignPart(PartShape.Sphere, (short)d, (short)d, (short)d, (short)m.MinWallMm, (short)m.Id, 0, JointKind.Fixed, -1, 0, 0, 0);
            var f = PhysicsEvaluator.Fly([p], rules, [m]);
            if (f.Works && f.FreeG(rules.Air, 0) >= loadG) return p;
        }
        return null;
    }
}
