using System.Globalization;
using LivingWorld.Domain.Health;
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
/// olhado: prova uma mistura pela própria crença, e o que não lhe fez mal vira suspeita; o efeito nunca se lê, só se vê quem sarou, quem
/// morreu e quem engravidou (<see cref="Outcome"/>), e dá para acreditar no que não serve. O confirmado se ensina à casa e aos amigos. O
/// uso começa e acaba conforme a norma, o preço e quem próximo usa; o que evita gravidez é só de adultos. O preparado tóxico faz mal a quem prova, trata ou usa.</summary>
public static class ChemistryInvention
{
    /// <summary>Causa no payload da morte (<c>npcId|causa</c>) por preparado tóxico.</summary>
    public const string PoisonCause = "intoxicacao";

    /// <summary>Prefixo do evento agendado: <c>R|npc|problema|mistura|pai|esperança</c>.</summary>
    internal const string EventPrefix = "R";

    internal static ChemistryRules? Rules(WorldState world) => world.InventionOn ? world.InventionRules!.Chemistry : null;

    /// <summary>O que evita gravidez é assunto de adulto: buscar, provar, aprender, ensinar, fornecer e usar.</summary>
    private static bool Allowed(WorldState world, ChemistryRules rules, Npc npc, int target) =>
        target != ChemistryRules.Fertility || npc.AgeYears(world.CurrentDate) >= rules.AdultAgeYears;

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
            if (!world.NeedsRules.Psyche.Enabled && npc.Household == dead.Household) salience = rules.HomeLossSalience; // sem vida interior: só a casa sente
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
            if (world.FindNpc(member) is { IsAlive: true } child && child.MotherId == mother.Id
                && child.BirthDate.TotalHours < world.CurrentDate.TotalHours) children++; // os que já estavam em casa antes deste parto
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
        if (minutes <= 0 || npc.AgeYears(world.CurrentDate) < world.InventionRules!.MinInventorAgeYears
            || !Allowed(world, world.InventionRules.Chemistry!, npc, target)) return;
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
            if (PrototypeBench.Busy(world, npc.Id.Value) || PrototypeBench.TooFrail(world, npc)) continue; // já tem outra peça por fazer
            if (npc.ControllerId is not null || !Allowed(world, rules, npc, mind.Target)) continue; // quem o jogador conduz não prova nada por conta própria
            if (npc.Household is null || HomeKnower(world, rules, ledger, npc, mind.Target).WorthPm > 0) continue; // a casa já sabe, ou acha que sabe

            var rng = ctx.OneShot($"chemistry-{npc.Id.Value}-{mind.Target}-{now}");
            double skill = InventionSystem.Skill(npc, physical);
            double chance = rules.BaseAttemptChancePm / 1000.0
                * Math.Min(3.0, mind.FrustrationMinutes / (double)rules.FrustrationThresholdMinutes)
                * (0.5 + npc.Personality.Openness / 100.0)
                * InventionSystem.FreeHours(world, npc, physical) / 4.0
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
        int bestScore = int.MinValue, bestParent = 0, hope = 0;
        for (int v = 0; v < rules.VariantsPerAttempt; v++)
        {
            bool fromBase = bases.Count > 0 && rng.NextDouble() < 0.5;
            var (seed, parent) = fromBase ? bases[(int)(rng.NextDouble() * bases.Count)] : ([], 0);
            var mix = Variant(seed, usable, rules, rng);
            if (mix.Count == 0 || Preparation.Encode(mix) == mind.LastTried) continue; // a que já não serviu, não
            var guess = ChemistryEvaluator.Evaluate(mix, target, rules, belief);
            if (!guess.Works) continue;
            int score = guess.EfficacyPm - (int)((long)guess.ToxicityPm * rules.DoubtPerToxicityPm / 1000) - (int)((long)guess.Minutes * rules.DoubtPerMinutePm / 1000);
            if (score > bestScore) (best, bestScore, bestParent, hope) = (mix, score, parent, guess.EfficacyPm);
        }

        mind = mind with { Attempts = mind.Attempts + 1 };
        if (best is null) { world.InventionTally.Chemistry.IdeasDiscarded++; ledger.PutMind(mind); return; }
        world.InventionTally.Chemistry.Attempts++;
        string payload = string.Create(CultureInfo.InvariantCulture, $"{EventPrefix}|{npc.Id.Value}|{mind.Target}|{Preparation.Encode(best)}|{bestParent}|{hope}");
        if (PrototypeBench.On(world)) // #936: colhe onde a substância nasce e prepara na bancada, pelas horas em que está lá
        {
            ledger.PutMind(mind);
            PrototypeBench.OpenMixture(world, ctx, npc, payload, [.. best.Select(p => (rules.Substance(p.Substance)!, (int)p.Doses))], rules.PrepareMinutes);
            return;
        }
        long hours = Math.Max(1, ChemistryEvaluator.Evaluate(best, target, rules).Minutes / 60);
        long until = now + InventionSystem.DurationTicks(world, npc, hours);
        ledger.PutMind(mind with { BusyUntilTick = until });
        ctx.ScheduleEvent(until, InventionSystem.SystemName, payload);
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

    /// <summary>A prova: quem fez só sente o mal que a mistura lhe faz. Passou mal → larga e aprende de onde não partir; não passou → é uma
    /// suspeita, com a esperança que ela já tinha (<paramref name="hopePm"/>). Se serve, só os casos dizem.
    /// Devolve o preparado de que agora suspeita; 0 = passou mal.</summary>
    internal static int Complete(WorldState world, TickContext ctx, Npc npc, int targetId, IReadOnlyList<Ingredient> mix, int parent, int hopePm)
    {
        if (Rules(world) is not { } rules || rules.Target(targetId) is not { } target) return 0;
        var ledger = world.Invention!.Chemistry ??= new ChemistryLedger();
        long now = ctx.CurrentTick;
        int toxicity = ChemistryEvaluator.Evaluate(mix, target, rules).ToxicityPm; // o corpo sente; o efeito contra o problema, não
        var mind = ledger.MindOf(npc.Id.Value, targetId);
        bool sickened = toxicity > rules.TolerablePm;
        if (sickened) Drop(world, ctx, ledger, npc.Id.Value, targetId, mix, FailureMode.Poisons);
        int lost = Harm(world, ctx, rules, npc, toxicity, "prova");
        if (sickened || !npc.IsAlive) return 0;
        var made = Preparation.Create(targetId, mix, npc.Id.Value, now, parent);
        ledger.Add(made);
        ledger.Learn(new KnownPreparation(npc.Id.Value, made.Id, 1000, DesignOrigin.Invented, now, hopePm, lost * rules.HarmWeightPm));
        Naming.Denominating.AtBirth(world, ctx, Naming.Denominating.OfRemedy(made.Id), npc.Culture.Id, npc.Id.Value); // #61
        ledger.PutMind(mind with { LastTried = null });
        world.InventionTally.Chemistry.Suspicions++;
        return made.Id;
    }

    private static void Drop(WorldState world, TickContext ctx, ChemistryLedger ledger, long npcId, int target, IReadOnlyList<Ingredient> mix, FailureMode why)
    {
        var tally = world.InventionTally.Chemistry;
        if (why == FailureMode.Poisons) tally.Poisonous++; else tally.NoEffect++;
        var mind = ledger.MindOf(npcId, target);
        ledger.PutMind(mind with { Failures = mind.Failures + 1, LastTried = Preparation.Encode(mix) });
        ctx.LogEvent(WorldEventKind.PrototypeFailed, string.Create(CultureInfo.InvariantCulture, $"{npcId}|{(int)why}|0"), InventionSystem.SystemName);
    }

    // --- acreditar ---

    /// <summary>A doença de quem se tratou acabou: a casa e quem deu o preparado viram no que deu. Morreu, não serviu; sarou, o preparado leva o
    /// crédito com uma chance que cresce se foi mais rápido que o costume, então o que não faz nada também ganha fama.</summary>
    internal static void Outcome(WorldState world, TickContext ctx, Infection infection, IReadOnlyList<NpcId> home, bool survived)
    {
        if (infection.RemedyId == 0 || Rules(world) is not { } rules || world.Invention!.Chemistry is not { } ledger) return;
        bool good = false;
        if (survived && world.FindDisease(infection.Disease) is { } profile)
        {
            double usual = Math.Max(1, profile.DurationDays * (1 - Math.Clamp(world.DiseaseRules.CareLevel * profile.DurationReductionAtFullCare, 0, 0.9))) * world.Calendar.HoursPerDay;
            double sooner = Math.Max(0, 1 - (infection.EndTick - infection.OnsetTick) / usual);
            good = ctx.OneShot($"chemistry-outcome-{infection.Npc.Value}-{infection.Disease}-{infection.OnsetTick}").NextDouble() < rules.RecoveryCreditPm / 1000.0 + 2 * sooner;
        }
        Witness(world, ctx, rules, ledger, infection.RemedyId, home, infection.RemedyFrom, good);
    }

    /// <summary>Cada um que sabe o preparado e viu o caso muda o que acha; com casos bastantes, confirma ou larga.</summary>
    private static void Witness(WorldState world, TickContext ctx, ChemistryRules rules, ChemistryLedger ledger, int preparationId,
        IReadOnlyList<NpcId> home, long? supplier, bool good)
    {
        for (int i = 0; i < home.Count; i++) Judge(world, ctx, rules, ledger, home[i].Value, preparationId, good);
        if (supplier is { } s && !home.Contains(new NpcId(s))) Judge(world, ctx, rules, ledger, s, preparationId, good);
        BuryIfLost(world, ledger, preparationId, ctx.CurrentTick);
    }

    private static void Judge(WorldState world, TickContext ctx, ChemistryRules rules, ChemistryLedger ledger, long npcId, int preparationId, bool good)
    {
        int at = ledger.KnownIndex(npcId, preparationId);
        if (at < 0 || ledger.Find(preparationId) is not { } preparation) return;
        var known = ledger.Known[at] with { Trials = ledger.Known[at].Trials + 1, Good = ledger.Known[at].Good + (good ? 1 : 0) };
        if (known.Trials >= rules.ConfirmTrials && known.PerceivedPm < rules.BelievePm)
        {
            ledger.Unlearn(npcId, preparationId);
            Drop(world, ctx, ledger, npcId, preparation.Target, preparation.Ingredients, FailureMode.NoEffect);
            return;
        }
        if (known.Trials >= rules.ConfirmTrials) known = known with { Confirmed = true };
        ledger.PutKnown(at, known);
        if (!known.Confirmed || !ledger.Confirm(preparationId, ctx.CurrentTick)) return;
        world.InventionTally.Chemistry.Inventions++;
        ctx.LogEvent(WorldEventKind.DesignPrototyped, string.Create(CultureInfo.InvariantCulture,
            $"{npcId}|{preparationId}|{(int)DesignOrigin.Invented}|{preparation.ParentId}|0"), InventionSystem.SystemName);
    }

    /// <summary>Quem sabe fazer viu alguém passar mal com ele: o maior mal visto fica na conta.</summary>
    private static void Felt(ChemistryRules rules, ChemistryLedger ledger, IReadOnlyList<NpcId> home, int preparationId, int lost)
    {
        if (lost <= 0) return;
        for (int i = 0; i < home.Count; i++)
            if (ledger.KnownIndex(home[i].Value, preparationId) is >= 0 and var at)
                ledger.PutKnown(at, ledger.Known[at] with { HarmPm = Math.Max(ledger.Known[at].HarmPm, lost * rules.HarmWeightPm) });
    }

    private static IReadOnlyList<NpcId> HomeOf(WorldState world, Npc npc) =>
        npc.Household is { } h && world.FindHousehold(h) is { } home ? home.Members : [npc.Id];

    /// <summary>Quem confirmou ensina alguém da casa ou um amigo, com perda; a suspeita não se ensina, e o que a norma recusa se ensina menos.</summary>
    private static void Teach(WorldState world, TickContext ctx, ChemistryRules rules, ChemistryLedger ledger, long now)
    {
        if (ledger.Known.Count == 0) return;
        var physical = world.InventionRules!;
        var lessons = new List<(Npc Learner, KnownPreparation From)>();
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
            if (!known.Confirmed || ledger.Find(known.DesignId) is not { } preparation || !Allowed(world, rules, teacher, preparation.Target)) continue;
            if (preparation.Target == ChemistryRules.Fertility && rng.NextDouble() * 1000 >= rules.AcceptanceOf(teacher.Culture.Id)) continue;
            if (InventionSystem.PickLearner(world, teacher, known.DesignId, rng, id => ledger.Knows(id, known.DesignId)
                || world.FindNpc(new NpcId(id)) is not { } pupil || !Allowed(world, rules, pupil, preparation.Target)) is { } learner)
                lessons.Add((learner, known));
        }

        foreach (var (learner, from) in lessons)
        {
            int fidelity = (int)Math.Clamp((long)from.FidelityPm * physical.TeachFidelityPm / 1000
                * (850 + 3 * (int)InventionSystem.Skill(learner, physical) / 2) / 1000, 100, 1000);
            ledger.Learn(new KnownPreparation(learner.Id.Value, from.DesignId, (short)fidelity, DesignOrigin.Taught, now, from.PerceivedPm, from.HarmPm, Confirmed: true)); // acredita no que lhe contaram
            Naming.Denominating.AtBirth(world, ctx, Naming.Denominating.OfRemedy(from.DesignId), learner.Culture.Id, learner.Id.Value); // #61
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
            || woman.AgeYears(world.CurrentDate) >= rules.StopAgeYears || woman.ControllerId is not null // quem decide pelo corpo conduzido é o jogador
            || !Allowed(world, rules, woman, ChemistryRules.Fertility)) return;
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
            if (woman.ControllerId is not null) { tally.UseStopsOther++; ledger.StopUse(use.NpcId); continue; } // #1120: o corpo conduzido não toma nem paga nada sozinho
            if (woman.PregnantUntil is not null)
            {
                tally.UseFailures++;
                ledger.StopUse(use.NpcId);
                Witness(world, ctx, rules, ledger, use.PreparationId, HomeOf(world, woman), null, good: false);
                continue;
            }
            tally.UseMonths++;
            if (woman.AgeYears(world.CurrentDate) >= rules.StopAgeYears
                || ctx.OneShot($"chemistry-drop-{use.NpcId}-{now}").NextDouble() * 1000 < rules.DropChancePm)
            { tally.UseStopsOther++; ledger.StopUse(use.NpcId); continue; }
            if (Supply(world, ctx, rules, ledger, woman, ChemistryRules.Fertility) is not { } supply)
            { tally.UseStopsNoSupply++; ledger.StopUse(use.NpcId); continue; } // ninguém mais faz, ou não pôde pagar
            bool same = supply.Preparation.Id == use.PreparationId;
            ledger.PutUser(use with { PreparationId = supply.Preparation.Id, FidelityPm = supply.FidelityPm, SinceTick = same ? use.SinceTick : now });
            long months = (now - use.SinceTick) / world.Calendar.HoursPerMonth;
            if (same && months > 0 && months % rules.UseMonthsPerTrial == 0) Witness(world, ctx, rules, ledger, use.PreparationId, HomeOf(world, woman), null, good: true);
            var effect = EffectOf(rules, supply.Preparation);
            var home = HomeOf(world, woman);
            Felt(rules, ledger, home, supply.Preparation.Id, Harm(world, ctx, rules, woman, effect.ToxicityPm, "uso"));
            if (woman.IsAlive && effect.ToxicityPm > rules.SafeToxicityPm && woman.Health < rules.PoorHealthBelow)
            { tally.UseStopsIllness++; ledger.StopUse(use.NpcId); } // sente que faz mal
        }
    }

    // --- quem se trata ---

    /// <summary>Quem adoeceu procura quem saiba tratar: a casa, um amigo, ou compra de alguém da cidade. Devolve o preparado e o nível de
    /// cuidado (0..1) que ele dá nesta doença; sem ninguém que saiba (ou sem moeda), nulo — e, de cama, o problema fica na cabeça
    /// do doente e de quem cuida.</summary>
    internal static (Preparation Preparation, double Care, long From)? Treat(WorldState world, TickContext ctx, Npc sick, int disease)
    {
        if (sick.ControllerId is not null || Rules(world) is not { } rules || rules.Target(disease) is null) return null; // o corpo conduzido não toma nada sozinho
        if (world.Invention!.Chemistry is not { } ledger || !ledger.Solves(disease)) return null;
        if (Supply(world, ctx, rules, ledger, sick, disease) is not { } supply) return null;
        world.InventionTally.Chemistry.Treated++;
        return (supply.Preparation, EffectOf(rules, supply.Preparation).EfficacyPm / 1000.0 * supply.FidelityPm / 1000.0, supply.From);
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
        int lost = Harm(world, ctx, rules, sick, EffectOf(rules, preparation).ToxicityPm, "tratamento");
        if (home is null || world.Invention!.Chemistry is not { } ledger) return;
        if (sick.IsAlive) { Felt(rules, ledger, home, preparation.Id, lost); return; }
        foreach (var member in home) ledger.Unlearn(member.Value, preparation.Id);
        BuryIfLost(world, ledger, preparation.Id, ctx.CurrentTick);
    }

    /// <summary>O mal que o preparado faz a quem o toma; devolve a saúde perdida.</summary>
    private static int Harm(WorldState world, TickContext ctx, ChemistryRules rules, Npc npc, int toxicityPm, string when)
    {
        var (deathPpm, loss) = ChemistryEvaluator.Harm(toxicityPm, rules);
        int before = npc.Health;
        if (loss > 0)
        {
            int floor = world.NeedsRules.Physiology.Enabled ? world.NeedsRules.Physiology.HealthFloor : 1;
            int health = Math.Min(npc.Health, Math.Max(floor, npc.Health - loss));
            world.InventionTally.Chemistry.HealthLost += npc.Health - health;
            npc.SetHealth(health);
        }
        int seen = before - npc.Health + Gestation(world, ctx, rules, npc, toxicityPm);
        if (deathPpm <= 0 || ctx.OneShot($"chemistry-poison-{when}-{npc.Id.Value}-{ctx.CurrentTick}").NextDouble() * 1_000_000 >= deathPpm) return seen;
        world.InventionTally.Chemistry.PoisonDeaths++;
        NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, PoisonCause);
        return before;
    }

    /// <summary>#937: o veneno na gestação em curso: pode acabá-la agora; senão tira saúde de quem vai nascer. Devolve quanto a perda pesa, aos olhos
    /// da casa, em pontos de saúde.</summary>
    private static int Gestation(WorldState world, TickContext ctx, ChemistryRules rules, Npc npc, int toxicityPm)
    {
        long over = toxicityPm - rules.SafeToxicityPm;
        if (over <= 0 || npc.Reproduction is not { Pregnancy: { } pregnancy } body) return 0;
        var tally = world.InventionTally.Chemistry;
        if (ctx.OneShot($"chemistry-gestation-{npc.Id.Value}-{ctx.CurrentTick}").NextDouble() * 1_000_000 < over * rules.GestationLossPpmPerPm)
        {
            tally.GestationsLost++;
            NatalitySystem.LosePregnancy(world, ctx, npc);
            return rules.GestationLossWeighsHealth;
        }
        int harm = (int)Math.Min(99, pregnancy.PoisonHarm + over * rules.NewbornHealthMilliPerPm / 1000);
        if (harm == pregnancy.PoisonHarm) return 0;
        tally.NewbornsHarmed++;
        npc.SetReproduction(body with { Pregnancy = pregnancy with { PoisonHarm = harm } });
        return 0;
    }

    // --- de onde vem o preparado ---

    /// <summary>#936: o que custaria a <paramref name="who"/> fazer este preparado agora: colhe o que não tem guardado (se nasce por perto) e prepara.
    /// Nulo = não dá: de cama, sem a substância ou sem horas livres.</summary>
    private static Preparer? Making(WorldState world, ChemistryRules rules, ChemistryLedger ledger, Npc who, Preparation preparation)
    {
        if (Health.SickBehavior.IsBedridden(world, who.Id)) return null;
        long now = world.CurrentDate.TotalHours, day = world.Calendar.HoursPerDay;
        var was = ledger.Preparers?.GetValueOrDefault(who.Id.Value) ?? new Preparer(who.Id.Value, now, 0, [], now);
        if (now - was.SinceTick >= rules.PreparerDays * day) was = was with { SinceTick = now, Minutes = 0 };
        if (now - was.StockTick > rules.StockKeepDays * day) was = was with { Stock = [] };
        var stock = new SortedDictionary<short, int>();
        foreach (var held in was.Stock) stock[held.Substance] = held.Doses;
        long minutes = rules.PrepareMinutes;
        long picked = was.Stock.Count == 0 ? now : was.StockTick; // o guardado vale pela dose mais velha
        foreach (var part in preparation.Ingredients)
        {
            int have = stock.GetValueOrDefault(part.Substance);
            if (have < part.Doses)
            {
                if (rules.Substance(part.Substance) is not { } substance || (substance.NeedsWaterNearby && !InventionSystem.NearWater(world, who))) return null;
                int gather = Math.Max(rules.GatherDoses, part.Doses - have);
                minutes += (long)gather * substance.GatherMinutes;
                have += gather;
            }
            stock[part.Substance] = have - part.Doses;
        }
        long free = rules.PreparerDays * 60L * InventionSystem.FreeHours(world, who, world.InventionRules!);
        if (was.Minutes + minutes > free) return null;
        return was with
        {
            Minutes = was.Minutes + (int)minutes,
            Stock = [.. stock.Where(s => s.Value > 0).Select(s => new Ingredient(s.Key, (short)Math.Min(s.Value, short.MaxValue)))],
            StockTick = picked,
        };
    }

    /// <summary>O doente (ou alguém da casa dele) conhece quem prepara, ou um amigo dele conhece e indica.</summary>
    private static bool Reaches(WorldState world, Npc npc, NpcId healer)
    {
        if (world.Relationships.ContainsKey(new RelationshipKey(npc.Id, healer))) return true;
        foreach (var member in HomeOf(world, npc))
            if (world.Relationships.ContainsKey(new RelationshipKey(member, healer))) return true;
        var targets = world.RelationshipTargetsOf(npc.Id);
        for (int i = 0; i < targets.Count; i++)
            if (world.Relationships.TryGetValue(new RelationshipKey(npc.Id, targets[i]), out var tie) && tie.Affection >= world.InventionRules!.TeachAffection
                && world.Relationships.ContainsKey(new RelationshipKey(targets[i], healer))) return true;
        return false;
    }

    private readonly record struct Supplied(Preparation Preparation, short FidelityPm, long From);

    private static ChemicalEffect EffectOf(ChemistryRules rules, Preparation p) =>
        rules.Target(p.Target) is { } target ? ChemistryEvaluator.Evaluate(p.Ingredients, target, rules) : default;

    /// <summary>Aquilo em que a casa mais confia contra o problema, suspeita ou não (padrão = nada que valha).</summary>
    private static KnownPreparation HomeKnower(WorldState world, ChemistryRules rules, ChemistryLedger ledger, Npc npc, int target)
    {
        if (ledger.Known.Count == 0) return default;
        var best = Allowed(world, rules, npc, target) ? ledger.KnownFor(npc.Id.Value, target) : default;
        if (npc.Household is { } h && world.FindHousehold(h) is { } home)
            foreach (var member in home.Members)
            {
                var known = ledger.KnownFor(member.Value, target);
                if (known.WorthPm <= 0 || world.FindNpc(member) is not { } who || !Allowed(world, rules, who, target)) continue;
                if (known.WorthPm > best.WorthPm || (known.WorthPm == best.WorthPm && known.NpcId < best.NpcId)) best = known;
            }
        return best;
    }

    /// <summary>De graça em casa ou de um amigo que já confirmou, o que valer mais (<see cref="KnownPreparation.WorthPm"/>); senão compra de quem ele
    /// conhece ou lhe indicaram, pelo tempo que leva ao salário dele. Só vale quem pode fazê-lo agora (#936), e fazê-lo gasta as horas e a
    /// substância dele. Quem não tem a moeda (nem alguém de casa) fica sem.</summary>
    private static Supplied? Supply(WorldState world, TickContext ctx, ChemistryRules rules, ChemistryLedger ledger, Npc npc, int target)
    {
        var tally = world.InventionTally.Chemistry;
        KnownPreparation known = default;
        Npc? seller = null;
        Preparer? making = null;
        bool refused = false;
        void Consider(KnownPreparation k, Npc who, bool sells)
        {
            if (k.WorthPm < known.WorthPm || k.WorthPm <= 0 || (k.WorthPm == known.WorthPm && (sells || k.NpcId >= known.NpcId))) return;
            if (Making(world, rules, ledger, who, ledger.Find(k.DesignId)!) is not { } cost) { refused = true; return; }
            (known, seller, making) = (k, sells ? who : null, cost);
        }

        foreach (var member in HomeOf(world, npc))
            if (ledger.KnownFor(member.Value, target) is { WorthPm: > 0 } k && world.FindNpc(member) is { IsAlive: true } who && Allowed(world, rules, who, target)) Consider(k, who, sells: false);
        var targets = world.RelationshipTargetsOf(npc.Id);
        for (int i = 0; i < targets.Count; i++)
            if (ledger.KnownFor(targets[i].Value, target, confirmed: true) is { WorthPm: > 0 } k
                && world.FindNpc(targets[i]) is { IsAlive: true } who && who.City == npc.City && Allowed(world, rules, who, target)
                && world.Relationships.TryGetValue(new RelationshipKey(who.Id, npc.Id), out var tie)
                && tie.Affection >= world.InventionRules!.TeachAffection) Consider(k, who, sells: false);
        if (known.WorthPm <= 0 && world.EconomyRules.Enabled)
            foreach (var k in ledger.Known)
                if (k.Confirmed && k.WorthPm > known.WorthPm && ledger.Find(k.DesignId)?.Target == target
                    && world.FindNpc(new NpcId(k.NpcId)) is { IsAlive: true } who && who.City == npc.City && Allowed(world, rules, who, target)
                    && Reaches(world, npc, who.Id)) Consider(k, who, sells: true);
        if (making is not { } made) { if (refused) tally.NoHandsFree++; return null; }

        var preparation = ledger.Find(known.DesignId)!;
        if (seller is null) tally.FreeSupplies++;
        else if (!Pay(world, ctx, rules, npc, seller, preparation)) { tally.CouldNotPay++; return null; }
        tally.Prepared++;
        tally.PreparerMinutes += made.Minutes - (ledger.Preparers?.GetValueOrDefault(made.NpcId) is { } was && was.SinceTick == made.SinceTick ? was.Minutes : 0);
        ledger.PutPreparer(made);
        return new Supplied(preparation, known.FidelityPm, known.NpcId);
    }

    private static bool Pay(WorldState world, TickContext ctx, ChemistryRules rules, Npc npc, Npc seller, Preparation preparation)
    {
        var tally = world.InventionTally.Chemistry;
        long price = Math.Max(1, (long)Math.Ceiling(EffectOf(rules, preparation).Minutes / 60.0 * InventionMarket.HourlyWage(world, seller)));
        var payer = npc.Wallet.Amount >= price ? npc : null;
        if (payer is null && npc.Household is { } h && world.FindHousehold(h) is { } home)
            foreach (var member in home.Members)
                if (world.FindNpc(member) is { IsAlive: true } other && other.Wallet.Amount >= price
                    && (payer is null || other.Wallet.Amount > payer.Wallet.Amount || (other.Wallet.Amount == payer.Wallet.Amount && other.Id.Value < payer.Id.Value)))
                    payer = other;
        if (payer is null || !payer.TryDebitWallet(new Money(price)).IsSuccess) return false;
        seller.CreditWallet(new Money(price));
        tally.Sales++;
        tally.SaleCoins += price;
        ctx.LogEvent(WorldEventKind.DesignSold, string.Create(CultureInfo.InvariantCulture,
            $"{payer.Id.Value}|{seller.Id.Value}|{preparation.Id}|{price}"), InventionSystem.SystemName);
        return true;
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
        if (p.ConfirmedTick is null) { ledger.Bury(p, null); return; } // era só uma suspeita
        var city = world.FindNpc(new NpcId(p.InventorId))?.City ?? default;
        ledger.Bury(p, new DesignTombstone(p.Id, p.InventorId, p.Tick, tick, p.Ingredients.Count, city, InventionIntake.Accounts(world, p.Id)));
        world.InventionTally.Chemistry.Lost++;
    }
}
