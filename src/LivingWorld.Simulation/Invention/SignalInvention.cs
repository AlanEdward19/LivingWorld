using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Naming;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Invention;

/// <summary>Inventar um meio para o recado (#187), pelo mesmo caminho das outras invenções: mensal, só quem já esperou demais. A ideia sempre
/// parte de um oco que a pessoa conhece ou tem em casa (percutido, ele se ouve): sem ele não há ideia, e o design novo guarda de qual veio.
/// Quem já tem uma peça que não alcança tenta superá-la. O avaliador do som decide; nenhum nome, nenhuma lista de técnicas.</summary>
internal static class SignalInvention
{
    public const byte Function = 3;

    public static void Month(WorldState world, TickContext ctx, long now)
    {
        if (Messages.Rules(world) is not { } signals || world.Invention!.Signals is not { } ledger) return;
        Messages.ForgetEmptyHouses(world);
        Teach(world, ctx, ledger, now);
        var rules = world.InventionRules!;
        foreach (var mind in ledger.Minds.ToList())
        {
            if (world.FindNpc(new NpcId(mind.NpcId)) is not { IsAlive: true } npc) { Messages.Forget(world, mind.NpcId); continue; }
            int frustration = (int)((long)mind.FrustrationMinutes * rules.FrustrationKeepPm / 1000);
            var current = mind with { FrustrationMinutes = frustration };
            if (current != mind) ledger.Put(current);
            if (frustration < 10 && mind.BusyUntilTick <= now && mind.Attempts == 0) { Messages.Forget(world, mind.NpcId); continue; }
            if (mind.BusyUntilTick > now || frustration < rules.FrustrationThresholdMinutes || Busy(world, mind.NpcId, now)) continue;
            if (npc.AgeYears(world.CurrentDate) < rules.MinInventorAgeYears || npc.Household is not { } home) continue;
            var own = Messages.Best(world, signals, ledger, home.Value);
            if (own.RangeM >= current.NeedMl) continue; // já alcança: falta combinar o código, não a peça

            var rng = ctx.OneShot($"invent-signal-{npc.Id.Value}-{now}");
            double skill = InventionSystem.Skill(npc, rules);
            double chance = rules.BaseAttemptChancePm / 1000.0 * Math.Min(3.0, frustration / (double)rules.FrustrationThresholdMinutes)
                * (0.5 + npc.Personality.Openness / 100.0) * InventionSystem.FreeHours(world, npc, rules) / 4.0 * (0.5 + skill / 100.0);
            if (rng.NextDouble() >= chance) continue;
            var known = Known(world, ledger, npc.Id.Value).FirstOrDefault(d => PhysicsEvaluator.Sound(d.Parts, rules, signals).RangeM > own.RangeM);
            if (known is not null) Schedule(world, ctx, signals, npc, current, known.Parts, DesignOrigin.Copied, known.Id, now);
            else Start(world, ctx, signals, ledger, npc, home.Value, own.DesignId, current, skill, rng, now);
        }
    }

    private static IEnumerable<Design> Known(WorldState world, SignalLedger ledger, long npc) => world.Invention!.KnownBy(npc)
        .Where(k => ledger.Designs.BinarySearch(k.DesignId) >= 0).Select(k => world.Invention.FindDesign(k.DesignId)).OfType<Design>();

    /// <summary>Quem está fazendo outra peça não começa esta.</summary>
    private static bool Busy(WorldState world, long npc, long now)
    {
        var ledger = world.Invention!;
        int crossing = ledger.MindIndex(npc), carry = ledger.CarryMindIndex(npc);
        return ledger.OrderIndex(npc) >= 0 || PrototypeBench.Busy(world, npc) || (crossing >= 0 && ledger.Minds[crossing].BusyUntilTick > now) || (carry >= 0 && ledger.CarryMinds[carry].BusyUntilTick > now);
    }

    private static void Start(WorldState world, TickContext ctx, SignalRules signals, SignalLedger ledger, Npc npc, long home, int improveOn,
        InventionMind mind, double skill, WorldRng rng, long now)
    {
        var rules = world.InventionRules!;
        var invention = world.Invention!;
        bool nearWater = InventionSystem.NearWater(world, npc);
        var usable = rules.Materials.Where(m => (nearWater || !m.NeedsWaterNearby) && m.Id != mind.DistrustedMaterial).ToList();
        // o que a pessoa pode bater: a peça da casa a superar, senão os ocos que sabe fazer ou que tem em casa
        var bases = new SortedDictionary<int, Design>();
        void Add(int id) { if (invention.FindDesign(id) is { } d && d.Parts.Any(p => p.IsHollow)) bases[id] = d; }
        if (improveOn > 0) Add(improveOn);
        else
        {
            foreach (var k in invention.KnownBy(npc.Id.Value)) Add(k.DesignId);
            foreach (var item in invention.Items) if (item.HouseholdId == home && !item.ForSale) Add(item.DesignId);
        }
        if (bases.Count == 0) { world.InventionTally.SignalNoBase++; ledger.Put(mind with { Attempts = mind.Attempts + 1 }); return; } // nada oco para bater: sem ideia

        var seeds = bases.Values.ToList();
        long bar = InventionSystem.ServesFrom;
        if (improveOn > 0) bar = Math.Max(bar, Score(PhysicsEvaluator.Sound(seeds[0].Parts, rules, signals), mind, rules) + 1);
        var belief = InventionSystem.Belief(rules, usable, skill, rng);
        var parts = seeds.Select(d => d.Parts).ToList();
        List<DesignPart>? best = null;
        long bestScore = long.MinValue;
        int parent = 0;
        for (int v = 0; v < rules.VariantsPerAttempt; v++)
        {
            int from = (int)(rng.NextDouble() * seeds.Count);
            var variant = v == 0 && improveOn == 0 ? seeds[from].Parts.ToList() : DesignSearch.Variant(seeds[from].Parts, parts, usable, mind.LastFailure, rng);
            long score = Score(PhysicsEvaluator.Sound(variant, rules, signals, belief), mind, rules);
            if (score > bestScore) (bestScore, best, parent) = (score, variant, seeds[from].Id);
        }
        if (best is null || bestScore < bar) { world.InventionTally.IdeasDiscarded++; ledger.Put(mind with { Attempts = mind.Attempts + 1 }); return; }
        Schedule(world, ctx, signals, npc, mind, best, DesignOrigin.Derived, parent, now);
    }

    /// <summary>Quanto se espera que resolva: alcance até quem não ouviu, menos o peso e o trabalho.</summary>
    internal static long Score(Sounding s, InventionMind mind, InventionRules rules) => s.Failure switch
    {
        FailureMode.None => InventionSystem.WorksScore + Math.Min(s.RangeM, Math.Max(1, mind.NeedMl)) * 100 - s.MassG - s.BuildMinutes * 20L,
        FailureMode.Breaks => 300_000 + Math.Min(100_000, s.RangeM),
        FailureMode.Faint => 100_000 + s.RangeM,
        _ => 0,
    };

    private static void Schedule(WorldState world, TickContext ctx, SignalRules signals, Npc npc, InventionMind mind, IReadOnlyList<DesignPart> parts,
        DesignOrigin origin, int parent, long now)
    {
        long minutes = PhysicsEvaluator.Sound(parts, world.InventionRules!, signals).BuildMinutes;
        world.InventionTally.SignalAttempts++;
        string payload = $"S|{npc.Id.Value}|{(int)origin}|{parent}|0|0|{Design.Encode(parts)}";
        if (PrototypeBench.On(world)) // #196: anda pelas horas de quem está na bancada
        {
            world.Invention!.Signals!.Put(mind with { Attempts = mind.Attempts + 1 });
            PrototypeBench.Open(world, ctx, npc, payload, parts, minutes, floats: false);
            return;
        }
        long until = now + InventionSystem.DurationTicks(world, npc, Math.Max(1, minutes / 60));
        world.Invention!.Signals!.Put(mind with { BusyUntilTick = until, Attempts = mind.Attempts + 1 });
        ctx.ScheduleEvent(until, InventionSystem.SystemName, payload);
    }

    /// <summary>A peça como saiu das mãos é batida: ou se ouve além da voz, ou não serve.</summary>
    internal static int CompletePrototype(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<DesignPart> intended, DesignOrigin origin, int parent)
    {
        if (Messages.Rules(world) is not { } signals) return 0;
        var rules = world.InventionRules!;
        var invention = world.Invention!;
        var ledger = invention.Signals ??= new SignalLedger();
        long now = ctx.CurrentTick;
        double skill = InventionSystem.Skill(npc, rules);
        var rng = ctx.OneShot($"prototype-signal-{npc.Id.Value}-{now}");
        var built = DesignSearch.AsBuilt(intended, rules.Materials, (int)(rules.ManufacturingNoisePm * (100 - skill) / 100), rng);
        int i = ledger.MindIndex(npc.Id.Value);
        var mind = i >= 0 ? ledger.Minds[i] : new InventionMind(npc.Id.Value, 0, 0, 0, 0, FailureMode.None, null, 0);
        var sound = PhysicsEvaluator.Sound(built, rules, signals);
        if (!sound.Works)
        {
            world.InventionTally.SignalFailures++;
            ledger.Put(mind with { Failures = mind.Failures + 1, LastFailure = sound.Failure });
            ctx.LogEvent(WorldEventKind.PrototypeFailed, string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|{(int)sound.Failure}|0"), InventionSystem.SystemName);
            return 0;
        }
        var design = Design.Create(built, npc.Id.Value, now, parent == Design.IdOf(built) ? 0 : parent, 0, origin);
        bool isNew = invention.FindDesign(design.Id) is null;
        invention.AddDesign(design);
        ledger.Mark(design.Id);
        if (isNew) DesignNovelty.Register(world, design);
        invention.Learn(new KnownDesign(npc.Id.Value, design.Id, 1000, origin, now));
        InventionSystem.AddItem(world, npc, design, skill, now);
        ledger.Put(mind with { FrustrationMinutes = 0, LastFailure = FailureMode.None, BusyUntilTick = now });
        if (isNew && origin == DesignOrigin.Derived)
        {
            world.InventionTally.SignalInventions++;
            world.InventionTally.SignalChain = Math.Max(world.InventionTally.SignalChain, DesignQuery.Lineage(invention, design)?.Count ?? 1);
        }
        ctx.LogEvent(WorldEventKind.DesignPrototyped, string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|{design.Id}|{(int)origin}|{design.ParentId}|0"), InventionSystem.SystemName);
        Denominating.AtBirth(world, ctx, Denominating.OfDesign(world, design.Id), npc.Culture.Id, npc.Id.Value);
        return design.Id;
    }

    /// <summary>Quem sabe fazer ensina a alguém da casa ou a um amigo próximo, como nas outras peças.</summary>
    private static void Teach(WorldState world, TickContext ctx, SignalLedger ledger, long now)
    {
        if (ledger.Designs.Count == 0) return;
        var rules = world.InventionRules!;
        var invention = world.Invention!;
        long last = -1;
        foreach (var known in invention.Known.ToList())
        {
            if (known.NpcId == last || ledger.Designs.BinarySearch(known.DesignId) < 0) continue;
            last = known.NpcId;
            if (world.FindNpc(new NpcId(known.NpcId)) is not { IsAlive: true, Household: not null } teacher) continue;
            var rng = ctx.OneShot($"teach-signal-{teacher.Id.Value}-{now}");
            if (rng.NextDouble() >= rules.TeachChancePm / 1000.0 || InventionSystem.PickLearner(world, teacher, known.DesignId, rng) is not { } learner) continue;
            int fidelity = (int)Math.Clamp((long)known.FidelityPm * rules.TeachFidelityPm / 1000 * (700 + 3 * (int)InventionSystem.Skill(learner, rules)) / 1000, 100, 1000);
            fidelity = Math.Max(100, fidelity * Denominating.UnderstoodPm(world, teacher, learner, known.DesignId) / 1000);
            invention.Learn(new KnownDesign(learner.Id.Value, known.DesignId, (short)fidelity, DesignOrigin.Taught, now));
            world.InventionTally.SignalTaught++;
            ctx.LogEvent(WorldEventKind.DesignLearned, string.Create(CultureInfo.InvariantCulture,
                $"{learner.Id.Value}|{teacher.Id.Value}|{known.DesignId}|{(int)DesignOrigin.Taught}|{fidelity}"), InventionSystem.SystemName);
            Denominating.AtBirth(world, ctx, Denominating.OfDesign(world, known.DesignId), learner.Culture.Id, learner.Id.Value);
        }
    }
}
