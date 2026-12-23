using System.Globalization;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Invention;

/// <summary>Química como função inventável (#177, ADR-0045): remédio e contraceptivo nascem de quem viveu o problema. O motivo é evento,
/// nunca varredura: a morte por doença de alguém próximo e a doença sem remédio na casa (<see cref="OnDiseaseDeath"/>,
/// <see cref="Treat"/>), e o parto além dos filhos desejados (<see cref="OnBirth"/>). No mês, só quem busca, quem sabe e quem usa é
/// olhado: tenta uma mistura (julgada pela própria crença, decidida pelo avaliador real), ensina a casa e os amigos, começa ou
/// larga o uso conforme a norma, o preço e quem próximo usa. O preparado tóxico faz mal a quem prova, trata ou usa.</summary>
public static class ChemistryInvention
{
    /// <summary>Causa no payload da morte (<c>npcId|causa</c>) por preparado tóxico.</summary>
    public const string PoisonCause = "intoxicacao";

    /// <summary>Prefixo do evento agendado: <c>R|npc|problema|mistura|pai</c>.</summary>
    internal const string EventPrefix = "R";

    internal static ChemistryRules? Rules(WorldState world) => world.InventionOn ? world.InventionRules!.Chemistry : null;

    // --- o problema vivido ---

    /// <summary>Alguém morreu de uma doença que a química poderia mover: quem o perdeu (casa, pais, cônjuge, filhos e amigos) passa a
    /// buscar, na força da lembrança que ficou (AD-138).</summary>
    internal static void OnDiseaseDeath(WorldState world, Npc dead, int disease, IReadOnlyList<NpcId> household, long now)
    {
        if (Rules(world) is not { } rules || rules.Target(disease) is null) return;
        var bereaved = new SortedSet<long>();
        foreach (var member in household) bereaved.Add(member.Value);
        if (dead.MotherId is { } m) bereaved.Add(m.Value);
        if (dead.FatherId is { } f) bereaved.Add(f.Value);
        if (dead.Spouse is { } s) bereaved.Add(s.Value);
        foreach (var target in world.RelationshipTargetsOf(dead.Id)) bereaved.Add(target.Value);
        bereaved.Remove(dead.Id.Value);
        foreach (long id in bereaved)
        {
            if (world.FindNpc(new NpcId(id)) is not { IsAlive: true } npc) continue;
            int salience = 0;
            if (npc.Psyche is { } psyche)
                foreach (var memory in psyche.Memories)
                    if (memory.Other == dead.Id.Value && memory.Tick == now) salience = Math.Max(salience, memory.Salience);
            if (!world.NeedsRules.Psyche.Enabled && npc.Household == dead.Household) salience = 50; // sem vida interior: só a casa sente
            Frustrate(world, npc, disease, (long)salience * rules.GriefMinutesPerSalience);
        }
    }

    /// <summary>Outro filho numa casa que já tem os que quer (ou com a mãe fraca) pesa na mãe e, pela metade, no pai; pobreza e saúde
    /// ruim pesam mais.</summary>
    internal static void OnBirth(WorldState world, Npc mother, Npc? father)
    {
        if (Rules(world) is not { } rules || rules.Target(ChemistryRules.Fertility) is null || !mother.IsAlive) return;
        if (mother.Household is not { } h || world.FindHousehold(h) is not { } home) return;
        int children = 0;
        foreach (var member in home.Members)
            if (world.FindNpc(member) is { IsAlive: true } child && child.MotherId == mother.Id) children++;
        bool frail = mother.Health < rules.PoorHealthBelow;
        if (children < rules.DesiredChildren && !frail) return;
        long minutes = (long)rules.BirthFrustrationMinutes * (1 + Math.Max(0, children - rules.DesiredChildren));
        bool poor = world.EconomyRules.Enabled
            && mother.Wallet.Amount + (father?.Wallet.Amount ?? 0) < HouseholdMeans.MonthlyCostPerPerson(world) * home.Members.Count;
        minutes = minutes * (1000 + (poor ? rules.HardshipPm : 0) + (frail ? rules.HardshipPm : 0)) / 1000;
        Frustrate(world, mother, ChemistryRules.Fertility, minutes);
        if (father is { IsAlive: true } && father.Household == mother.Household) Frustrate(world, father, ChemistryRules.Fertility, minutes / 2);
    }

    private static void Frustrate(WorldState world, Npc npc, int target, long minutes)
    {
        if (minutes <= 0 || npc.AgeYears(world.CurrentDate) < world.InventionRules!.MinInventorAgeYears) return;
        var ledger = world.Invention!.Chemistry ??= new ChemistryLedger();
        var mind = ledger.MindOf(npc.Id.Value, target);
        ledger.PutMind(mind with { FrustrationMinutes = (int)Math.Min(int.MaxValue / 2, mind.FrustrationMinutes + minutes) });
    }

    // --- o mês ---

    internal static void Month(WorldState world, TickContext ctx, long now)
    {
        if (Rules(world) is not { } rules || world.Invention!.Chemistry is not { } ledger) return;
        Users(world, ctx, rules, ledger, now);
        Minds(world, ctx, rules, ledger, now);
        Teach(world, ctx, rules, ledger, now);
    }

    private static void Minds(WorldState world, TickContext ctx, ChemistryRules rules, ChemistryLedger ledger, long now)
    {
        var physical = world.InventionRules!;
        foreach (var held in ledger.Minds.ToList())
        {
            if (world.FindNpc(new NpcId(held.NpcId)) is not { IsAlive: true } npc) { ledger.DropMind(held.NpcId, held.Target); continue; }
            var mind = held with { FrustrationMinutes = (int)((long)held.FrustrationMinutes * rules.FrustrationKeepPm / 1000) };
            if (mind.FrustrationMinutes < 10 && mind.BusyUntilTick <= now) { ledger.DropMind(mind.NpcId, mind.Target); continue; }
            ledger.PutMind(mind);
            if (mind.Target == ChemistryRules.Fertility && npc.Sex == Sex.Female && mind.FrustrationMinutes >= rules.FrustrationThresholdMinutes / 2)
                Adopt(world, ctx, rules, ledger, npc, now);
            if (mind.BusyUntilTick > now || mind.FrustrationMinutes < rules.FrustrationThresholdMinutes) continue;
            if (npc.Household is null || HomeKnower(world, ledger, npc, mind.Target).FidelityPm > 0) continue; // a casa já sabe resolver

            var rng = ctx.OneShot($"chemistry-{npc.Id.Value}-{mind.Target}-{now}");
            double skill = InventionSystem.Skill(npc, physical);
            double chance = rules.BaseAttemptChancePm / 1000.0
                * Math.Min(3.0, mind.FrustrationMinutes / (double)rules.FrustrationThresholdMinutes)
                * (0.5 + npc.Personality.Openness / 100.0)
                * InventionSystem.FreeHours(npc, physical) / 4.0
                * (0.5 + skill / 100.0);
            if (mind.Target == ChemistryRules.Fertility) chance *= rules.AcceptanceOf(npc.Culture.Id) / 1000.0; // o que a vila não aceita quase ninguém prova
            if (rng.NextDouble() < chance) Conceive(world, ctx, rules, ledger, npc, mind, skill, rng, now);
        }
    }

    /// <summary>Pensa em misturas do que há por perto, a partir da última que não serviu e do que já sabe, julga com a própria crença e
    /// prova a que acredita servir; colher e preparar tomam as horas livres dela.</summary>
    private static void Conceive(WorldState world, TickContext ctx, ChemistryRules rules, ChemistryLedger ledger, Npc npc, ChemistryMind mind,
        double skill, WorldRng rng, long now)
    {
        var target = rules.Target(mind.Target)!;
        bool nearWater = InventionSystem.NearWater(world, npc);
        var usable = rules.Substances.Where(s => nearWater || !s.NeedsWaterNearby).ToList();
        if (usable.Count == 0) return;
        double noise = rules.JudgmentNoisePm / 1000.0 * (100 - skill) / 100.0;
        double Err() => rng.NextDouble() * 2 - 1;
        // a crença: erra a medida do que a planta faz e às vezes vê efeito onde não há
        var belief = rules.Substances.Select(s => s with
        {
            PotencyPm = s.PotencyPm.Select(p => (int)(p * (1 + noise * Err()) + rules.IllusionPm / 1000.0 * (100 - skill) * 10 * Err())).ToList(),
            ToxicityPm = Math.Max(0, (int)(s.ToxicityPm * (1 + noise * Err()))),
        }).ToList();
        var bases = new List<(IReadOnlyList<Ingredient> Parts, int Parent)>();
        if (mind.LastTried is { } tried && Preparation.Decode(tried) is { } failed) bases.Add((failed, 0));
        foreach (var known in ledger.Known)
            if (known.NpcId == npc.Id.Value && ledger.Find(known.DesignId) is { } p) bases.Add((p.Ingredients, p.Id));

        IReadOnlyList<Ingredient>? best = null;
        int bestScore = int.MinValue, bestParent = 0;
        for (int v = 0; v < rules.VariantsPerAttempt; v++)
        {
            bool fromBase = bases.Count > 0 && rng.NextDouble() < 0.5;
            var (seed, parent) = fromBase ? bases[(int)(rng.NextDouble() * bases.Count)] : ([], 0);
            var mix = Variant(seed, usable, rules, rng);
            if (mix.Count == 0) continue;
            var guess = ChemistryEvaluator.Evaluate(mix, target, rules, belief);
            if (!guess.Works) continue;
            int score = guess.EfficacyPm - guess.ToxicityPm / 2 - guess.Minutes / 20;
            if (score > bestScore) (best, bestScore, bestParent) = (mix, score, parent);
        }

        mind = mind with { Attempts = mind.Attempts + 1 };
        if (best is null) { world.InventionTally.Chemistry.IdeasDiscarded++; ledger.PutMind(mind); return; }
        world.InventionTally.Chemistry.Attempts++;
        long hours = Math.Max(1, ChemistryEvaluator.Evaluate(best, target, rules).Minutes / 60);
        long until = now + InventionSystem.DurationTicks(world, npc, hours);
        ledger.PutMind(mind with { BusyUntilTick = until });
        ctx.ScheduleEvent(until, InventionSystem.SystemName, string.Create(CultureInfo.InvariantCulture,
            $"{EventPrefix}|{npc.Id.Value}|{mind.Target}|{Preparation.Encode(best)}|{bestParent}"));
    }

    private static List<Ingredient> Variant(IReadOnlyList<Ingredient> seed, IReadOnlyList<SubstanceSpec> usable, ChemistryRules rules, WorldRng rng)
    {
        int Doses() => 1 + (int)(rng.NextDouble() * rules.MaxDoses);
        short Pick() => (short)usable[(int)(rng.NextDouble() * usable.Count)].Id;
        var mix = new SortedDictionary<short, short>();
        foreach (var part in seed) if (usable.Any(u => u.Id == part.Substance)) mix[part.Substance] = part.Doses;
        if (mix.Count == 0)
        {
            int count = 1 + (int)(rng.NextDouble() * rules.MaxIngredients);
            for (int i = 0; i < count; i++) mix[Pick()] = (short)Doses();
        }
        else
        {
            var change = mix.Keys.ElementAt((int)(rng.NextDouble() * mix.Count));
            switch ((int)(rng.NextDouble() * 3))
            {
                case 0: mix[change] = (short)Doses(); break;
                case 1: mix.Remove(change); mix[Pick()] = (short)Doses(); break;
                default: if (mix.Count < rules.MaxIngredients) mix[Pick()] = (short)Doses(); else mix.Remove(change); break;
            }
        }
        return mix.Select(kv => new Ingredient(kv.Key, kv.Value)).ToList();
    }

    /// <summary>A prova: quem fez sente o que a mistura faz. Serviu → é um preparado novo no mundo, e quem fez sabe; não serviu ou fez
    /// mal → falha que ensina de onde partir.</summary>
    internal static void Complete(WorldState world, TickContext ctx, Npc npc, int targetId, IReadOnlyList<Ingredient> mix, int parent)
    {
        if (Rules(world) is not { } rules || rules.Target(targetId) is not { } target) return;
        var ledger = world.Invention!.Chemistry ??= new ChemistryLedger();
        long now = ctx.CurrentTick;
        var effect = ChemistryEvaluator.Evaluate(mix, target, rules);
        var mind = ledger.MindOf(npc.Id.Value, targetId);
        var tally = world.InventionTally.Chemistry;
        if (effect.Works)
        {
            var made = Preparation.Create(targetId, mix, npc.Id.Value, now, parent);
            if (ledger.Find(made.Id) is null) tally.Inventions++;
            ledger.Add(made);
            ledger.Learn(new KnownDesign(npc.Id.Value, made.Id, 1000, DesignOrigin.Invented, now));
            ledger.PutMind(mind with { LastTried = null });
            ctx.LogEvent(WorldEventKind.DesignPrototyped, string.Create(CultureInfo.InvariantCulture,
                $"{npc.Id.Value}|{made.Id}|{(int)DesignOrigin.Invented}|{parent}|0"), InventionSystem.SystemName);
        }
        else
        {
            if (effect.Failure == FailureMode.Poisons) tally.Poisonous++; else tally.NoEffect++;
            ledger.PutMind(mind with { Failures = mind.Failures + 1, LastTried = Preparation.Encode(mix) });
            ctx.LogEvent(WorldEventKind.PrototypeFailed, string.Create(CultureInfo.InvariantCulture,
                $"{npc.Id.Value}|{(int)effect.Failure}|0"), InventionSystem.SystemName);
        }
        Harm(world, ctx, rules, npc, effect.ToxicityPm, "prova");
    }

    /// <summary>Quem sabe ensina alguém da casa ou um amigo, com perda; o que a norma recusa se ensina menos.</summary>
    private static void Teach(WorldState world, TickContext ctx, ChemistryRules rules, ChemistryLedger ledger, long now)
    {
        if (ledger.Known.Count == 0) return;
        var physical = world.InventionRules!;
        var lessons = new List<(Npc Learner, KnownDesign From)>();
        long last = -1;
        for (int i = 0; i < ledger.Known.Count; i++)
        {
            if (ledger.Known[i].NpcId == last) continue;
            last = ledger.Known[i].NpcId;
            if (world.FindNpc(new NpcId(last)) is not { IsAlive: true } teacher) continue;
            var rng = ctx.OneShot($"chemistry-teach-{last}-{now}");
            if (rng.NextDouble() >= physical.TeachChancePm / 1000.0) continue;
            int count = 1;
            while (i + count < ledger.Known.Count && ledger.Known[i + count].NpcId == last) count++;
            var known = ledger.Known[i + (int)(rng.NextDouble() * count)];
            if (ledger.Find(known.DesignId) is not { } preparation) continue;
            if (preparation.Target == ChemistryRules.Fertility && rng.NextDouble() * 1000 >= rules.AcceptanceOf(teacher.Culture.Id)) continue;
            if (InventionSystem.PickLearner(world, teacher, known.DesignId, rng, id => ledger.Knows(id, known.DesignId)) is { } learner)
                lessons.Add((learner, known));
        }

        foreach (var (learner, from) in lessons)
        {
            int fidelity = (int)Math.Clamp((long)from.FidelityPm * physical.TeachFidelityPm / 1000
                * (850 + 3 * (int)InventionSystem.Skill(learner, physical) / 2) / 1000, 100, 1000);
            ledger.Learn(new KnownDesign(learner.Id.Value, from.DesignId, (short)fidelity, DesignOrigin.Taught, now));
            world.InventionTally.Chemistry.Taught++;
            ctx.LogEvent(WorldEventKind.DesignLearned, string.Create(CultureInfo.InvariantCulture,
                $"{learner.Id.Value}|{from.NpcId}|{from.DesignId}|{(int)DesignOrigin.Taught}|{fidelity}"), InventionSystem.SystemName);
        }
    }

    // --- quem usa para não engravidar ---

    /// <summary>Proteção do ciclo (0..1): o efeito do preparado que ela usa, como sai das mãos de quem o faz; o resto é a taxa de
    /// falha. Quem não usa: 0.</summary>
    internal static double Protection(WorldState world, ChemistryRules rules, Npc woman)
    {
        if (world.Invention?.Chemistry is not { Users.Count: > 0 } ledger) return 0;
        int i = ledger.UserIndex(woman.Id.Value);
        if (i < 0 || ledger.Find(ledger.Users[i].PreparationId) is not { } p) return 0;
        return EffectOf(rules, p).EfficacyPm / 1000.0 * ledger.Users[i].FidelityPm / 1000.0;
    }

    private static void Adopt(WorldState world, TickContext ctx, ChemistryRules rules, ChemistryLedger ledger, Npc woman, long now)
    {
        if (!ledger.Solves(ChemistryRules.Fertility) || woman.PregnantUntil is not null || ledger.UserIndex(woman.Id.Value) >= 0
            || woman.AgeYears(world.CurrentDate) >= rules.StopAgeYears) return;
        int acceptance = rules.AcceptanceOf(woman.Culture.Id);
        if (acceptance <= 0) return;
        int close = 0, using_ = 0;
        var targets = world.RelationshipTargetsOf(woman.Id);
        for (int i = 0; i < targets.Count; i++)
        {
            if (!world.Relationships.TryGetValue(new RelationshipKey(woman.Id, targets[i]), out var tie)
                || tie.Affection < world.InventionRules!.TeachAffection) continue;
            if (world.FindNpc(targets[i]) is not { IsAlive: true, Sex: Sex.Female }) continue;
            close++;
            if (ledger.UserIndex(targets[i].Value) >= 0) using_++;
        }
        double chance = rules.AdoptChancePm / 1000.0 * acceptance / 1000.0 * (0.5 + woman.Personality.Openness / 100.0)
            * (1 + (close == 0 ? 0 : rules.TieGainPm / 1000.0 * using_ / close));
        if (ctx.OneShot($"chemistry-adopt-{woman.Id.Value}-{now}").NextDouble() >= chance) return;
        if (Supply(world, ctx, rules, ledger, woman, ChemistryRules.Fertility) is not { } supply) return;
        ledger.PutUser(new PreparationUse(woman.Id.Value, supply.Preparation.Id, now, supply.FidelityPm));
        world.InventionTally.Chemistry.UseStarts++;
    }

    private static void Users(WorldState world, TickContext ctx, ChemistryRules rules, ChemistryLedger ledger, long now)
    {
        if (ledger.Users.Count == 0) return;
        var tally = world.InventionTally.Chemistry;
        foreach (var use in ledger.Users.ToList())
        {
            if (world.FindNpc(new NpcId(use.NpcId)) is not { IsAlive: true } woman) { ledger.StopUse(use.NpcId); continue; }
            if (woman.PregnantUntil is not null) { tally.UseFailures++; ledger.StopUse(use.NpcId); continue; } // falhou
            tally.UseMonths++;
            if (woman.AgeYears(world.CurrentDate) >= rules.StopAgeYears
                || ctx.OneShot($"chemistry-drop-{use.NpcId}-{now}").NextDouble() * 1000 < rules.DropChancePm)
            { tally.UseStopsOther++; ledger.StopUse(use.NpcId); continue; }
            if (Supply(world, ctx, rules, ledger, woman, ChemistryRules.Fertility) is not { } supply)
            { tally.UseStopsNoSupply++; ledger.StopUse(use.NpcId); continue; } // ninguém mais faz, ou não pôde pagar
            ledger.PutUser(use with { PreparationId = supply.Preparation.Id, FidelityPm = supply.FidelityPm });
            var effect = EffectOf(rules, supply.Preparation);
            Harm(world, ctx, rules, woman, effect.ToxicityPm, "uso");
            if (woman.IsAlive && effect.ToxicityPm > rules.SafeToxicityPm && woman.Health < rules.PoorHealthBelow)
            { tally.UseStopsIllness++; ledger.StopUse(use.NpcId); } // sente que faz mal
        }
    }

    // --- quem se trata ---

    /// <summary>Quem adoeceu procura quem saiba tratar: a casa, um amigo, ou compra de alguém da cidade. Devolve o preparado e o nível de
    /// cuidado (0..1) que ele dá nesta doença; sem ninguém que saiba (ou sem moeda), nulo — e, de cama, o problema fica na cabeça
    /// do doente e de quem cuida.</summary>
    internal static (Preparation Preparation, double Care)? Treat(WorldState world, TickContext ctx, Npc sick, int disease)
    {
        if (Rules(world) is not { } rules || rules.Target(disease) is null) return null;
        if (world.Invention!.Chemistry is not { } ledger || !ledger.Solves(disease)) return null;
        if (Supply(world, ctx, rules, ledger, sick, disease) is not { } supply) return null;
        world.InventionTally.Chemistry.Treated++;
        return (supply.Preparation, EffectOf(rules, supply.Preparation).EfficacyPm / 1000.0 * supply.FidelityPm / 1000.0);
    }

    /// <summary>De cama e sem remédio: o doente e quem cuida passam a buscar (pouco por caso; doença que volta acumula).</summary>
    internal static void OnUntreated(WorldState world, Npc sick, NpcId? caregiver, int disease, double penalty)
    {
        if (Rules(world) is not { } rules || rules.Target(disease) is null) return;
        long minutes = (long)(penalty * rules.IllnessMinutesPerPenalty);
        Frustrate(world, sick, disease, minutes);
        if (caregiver is { } c && world.FindNpc(c) is { IsAlive: true } other) Frustrate(world, other, disease, minutes);
    }

    /// <summary>O mal do remédio em quem tomou. Se matou, a casa deixa de confiar nele.</summary>
    internal static void SideEffects(WorldState world, TickContext ctx, Npc sick, Preparation preparation)
    {
        if (Rules(world) is not { } rules) return;
        var home = sick.Household is { } h ? world.FindHousehold(h)?.Members.ToList() : null;
        Harm(world, ctx, rules, sick, EffectOf(rules, preparation).ToxicityPm, "tratamento");
        if (sick.IsAlive || home is null || world.Invention!.Chemistry is not { } ledger) return;
        foreach (var member in home) ledger.Unlearn(member.Value, preparation.Id);
        BuryIfLost(world, ledger, preparation.Id, ctx.CurrentTick);
    }

    private static void Harm(WorldState world, TickContext ctx, ChemistryRules rules, Npc npc, int toxicityPm, string when)
    {
        var (deathPpm, loss) = ChemistryEvaluator.Harm(toxicityPm, rules);
        if (loss > 0)
        {
            int floor = world.NeedsRules.Physiology.Enabled ? world.NeedsRules.Physiology.HealthFloor : 1;
            int health = Math.Min(npc.Health, Math.Max(floor, npc.Health - loss));
            world.InventionTally.Chemistry.HealthLost += npc.Health - health;
            npc.SetHealth(health);
        }
        if (deathPpm <= 0 || ctx.OneShot($"chemistry-poison-{when}-{npc.Id.Value}-{ctx.CurrentTick}").NextDouble() * 1_000_000 >= deathPpm) return;
        world.InventionTally.Chemistry.PoisonDeaths++;
        NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, PoisonCause);
    }

    // --- de onde vem o preparado ---

    private readonly record struct Supplied(Preparation Preparation, short FidelityPm);

    private static ChemicalEffect EffectOf(ChemistryRules rules, Preparation p) =>
        rules.Target(p.Target) is { } target ? ChemistryEvaluator.Evaluate(p.Ingredients, target, rules) : default;

    /// <summary>O melhor que alguém da casa sabe fazer contra o problema (padrão = ninguém sabe).</summary>
    private static KnownDesign HomeKnower(WorldState world, ChemistryLedger ledger, Npc npc, int target)
    {
        if (ledger.Known.Count == 0) return default;
        var best = ledger.KnownFor(npc.Id.Value, target);
        if (npc.Household is { } h && world.FindHousehold(h) is { } home)
            foreach (var member in home.Members)
            {
                var known = ledger.KnownFor(member.Value, target);
                if (known.FidelityPm > best.FidelityPm || (known.FidelityPm == best.FidelityPm && known.FidelityPm > 0 && known.NpcId < best.NpcId)) best = known;
            }
        return best;
    }

    /// <summary>De graça em casa ou de um amigo; senão, de quem na cidade o faz melhor, pelo tempo que leva ao salário dele. Quem não
    /// tem a moeda (nem alguém de casa) fica sem.</summary>
    private static Supplied? Supply(WorldState world, TickContext ctx, ChemistryRules rules, ChemistryLedger ledger, Npc npc, int target)
    {
        var tally = world.InventionTally.Chemistry;
        var known = HomeKnower(world, ledger, npc, target);
        if (known.FidelityPm == 0)
        {
            var targets = world.RelationshipTargetsOf(npc.Id);
            for (int i = 0; i < targets.Count; i++)
            {
                var friend = ledger.KnownFor(targets[i].Value, target);
                if (friend.FidelityPm <= known.FidelityPm) continue;
                if (world.FindNpc(targets[i]) is { IsAlive: true } who && who.City == npc.City
                    && world.Relationships.TryGetValue(new RelationshipKey(who.Id, npc.Id), out var tie)
                    && tie.Affection >= world.InventionRules!.TeachAffection) known = friend;
            }
        }
        if (known.FidelityPm > 0)
        {
            tally.FreeSupplies++;
            return new Supplied(ledger.Find(known.DesignId)!, known.FidelityPm);
        }
        if (!world.EconomyRules.Enabled) return null;

        Npc? seller = null;
        foreach (var k in ledger.Known)
            if (k.FidelityPm > known.FidelityPm && ledger.Find(k.DesignId)?.Target == target
                && world.FindNpc(new NpcId(k.NpcId)) is { IsAlive: true } who && who.City == npc.City) (known, seller) = (k, who);
        if (seller is null) return null;
        var preparation = ledger.Find(known.DesignId)!;
        long price = Math.Max(1, (long)Math.Ceiling(EffectOf(rules, preparation).Minutes / 60.0 * InventionMarket.HourlyWage(world, seller)));
        var payer = npc.Wallet.Amount >= price ? npc : null;
        if (payer is null && npc.Household is { } h && world.FindHousehold(h) is { } home)
            foreach (var member in home.Members)
                if (world.FindNpc(member) is { IsAlive: true } other && other.Wallet.Amount >= price
                    && (payer is null || other.Wallet.Amount > payer.Wallet.Amount || (other.Wallet.Amount == payer.Wallet.Amount && other.Id.Value < payer.Id.Value)))
                    payer = other;
        if (payer is null || !payer.TryDebitWallet(new Money(price)).IsSuccess) { tally.CouldNotPay++; return null; }
        seller.CreditWallet(new Money(price));
        tally.Sales++;
        tally.SaleCoins += price;
        ctx.LogEvent(WorldEventKind.DesignSold, string.Create(CultureInfo.InvariantCulture,
            $"{payer.Id.Value}|{seller.Id.Value}|{preparation.Id}|{price}"), InventionSystem.SystemName);
        return new Supplied(preparation, known.FidelityPm);
    }

    // --- quem morre leva o que sabia ---

    internal static void Forget(WorldState world, long npcId, long tick)
    {
        if (world.Invention!.Chemistry is not { } ledger) return;
        foreach (int id in ledger.Forget(npcId)) BuryIfLost(world, ledger, id, tick);
    }

    private static void BuryIfLost(WorldState world, ChemistryLedger ledger, int id, long tick)
    {
        if (ledger.Find(id) is not { } p) return;
        foreach (var k in ledger.Known) if (k.DesignId == id) return;
        var city = world.FindNpc(new NpcId(p.InventorId))?.City ?? default;
        ledger.Bury(p, new DesignTombstone(p.Id, p.InventorId, p.Tick, tick, p.Ingredients.Count, city, InventionIntake.Accounts(world, p.Id)));
        world.InventionTally.Chemistry.Lost++;
    }
}
