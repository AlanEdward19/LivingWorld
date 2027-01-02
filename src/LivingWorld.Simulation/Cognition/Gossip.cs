using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.History.Distortion;

namespace LivingWorld.Simulation.Cognition;

/// <summary>O assunto da conversa (#144). Um fato da história entra na cabeça de quem o viveu ou viu; daí só sai de boca em boca, um relato
/// por conversa, com o erro de quem lembra e a distorção da tradição oral (Fase 10). Quem não viu nem ouviu não sabe. O que se ouve pesa:
/// a escassez na compra, o perigo no lugar aonde se vai.</summary>
internal static class Gossip
{
    private const double Ln2 = 0.6931471805599453;

    internal static bool On(WorldState world, out GossipRules rules)
    {
        rules = world.NeedsRules.Psyche.GossipOrDefault;
        return world.HistoryRules.Enabled && world.NeedsRules.Psyche.Enabled && rules is { Topic: true, Capacity: > 0 };
    }

    // ---------------- quem viu ----------------

    /// <summary>O fato acabou de entrar na história: sabem dele quem fazia parte e, com a chance de ver do crime, até
    /// <see cref="GossipRules.MaxWitnesses"/> pessoas que estavam na mesma célula.</summary>
    public static void OnFact(WorldState world, Fact fact)
    {
        if (!On(world, out var rules) || fact.Participants.Count == 0) return;
        var first = world.FindNpc(fact.Participants[0]);
        if (first is null) return;
        var place = first.CurrentLocation;
        var version = VersionOf(fact, place);
        if (fact.Kind == WorldEventKind.NewsPublished) version = Press.PressReaders.Marked(world, fact, version); // #1566
        foreach (var id in fact.Participants)
            if (world.FindNpc(id) is { IsAlive: true } lived) Learn(world, lived, version, rules);

        var here = world.AliveNpcIndex.At(place);
        if (here.Count == 0) return;
        var justice = Testimony.RulesOf(world);
        int seen = 0;
        foreach (var other in here.Count == 1 ? here : here.OrderBy(n => n.Id.Value).ToList())
        {
            if (seen == rules.MaxWitnesses) return;
            if (fact.Participants.Contains(other.Id) || version.Folk && !Press.PressSystem.Folk(world, other)) continue;
            double chance = other.CurrentAction == ActionType.Sleep ? justice.SleepingSeeChance : justice.WitnessSeeChance;
            if (other.Harms is not null) chance = chance * other.Left(BodyHarm.Sight) / 100; // #1158: vê menos
            if (world.Rng.DrawFor("gossip-saw", unchecked(fact.Id.Value * 1_000_003L + other.Id.Value)) >= chance) continue;
            Learn(world, other, version, rules);
            seen++;
        }
    }

    /// <summary>#1361: o fato que acaba de entrar na história, na versão de cada um que o viu de longe: quem reconheceu guarda o nome, quem só viu um rastro não.</summary>
    /// <returns>O fato, se há um.</returns>
    internal static long? LearnSight(WorldState world, WorldEventKind kind, IReadOnlyList<(Npc Who, long Named)> seen)
    {
        if (!On(world, out var rules) || world.Facts.Count == 0 || world.Facts[^1] is not { } fact || fact.Kind != kind) return null;
        foreach (var (who, named) in seen)
            if (who.IsAlive) Learn(world, who, VersionOf(fact, who.CurrentLocation) with { Who = named, Whom = Knowledge.Nobody }, rules);
        return fact.Id.Value;
    }

    /// <summary>#1361: já lhe contaram, ou viu, algo deste tipo?</summary>
    internal static bool HeardOf(Npc npc, WorldEventKind kind)
    {
        if (npc.Psyche?.Heard is not { } heard) return false;
        for (int i = 0; i < heard.Count; i++) if (heard[i].What == kind) return true;
        return false;
    }

    /// <summary>#1361: o nome do relato mais recente deste tipo que ele conhece, certo ou trocado no caminho; -1 = nenhum.</summary>
    internal static long NameIn(Npc npc, WorldEventKind kind)
    {
        if (npc.Psyche?.Heard is not { } heard) return Knowledge.Nobody;
        for (int i = heard.Count - 1; i >= 0; i--) if (heard[i].What == kind && heard[i].Who >= 0) return heard[i].Who;
        return Knowledge.Nobody;
    }

    /// <summary>O relato de quem esteve lá.</summary>
    private static HeardFact VersionOf(Fact fact, CellCoord place) => new(fact.Id.Value, fact.Kind, KnowledgeCatalog.Of(fact.Kind), fact.Participants[0].Value,
        fact.Participants.Count > 1 ? fact.Participants[1].Value : Knowledge.Nobody, fact.Tick,
        (int)Math.Round(Math.Clamp(fact.Significance, 0, 1) * 100), Hops: 0, From: Knowledge.Nobody, fact.Tick,
        KnowledgeCatalog.Of(fact.Kind) == KnowledgeKind.Danger ? place : null)
    {
        About = fact.Kind switch
        {
            WorldEventKind.PowerWeakened => fact.Payload[(fact.Payload.IndexOf('|') + 1)..], // #1155: npcId|tipo
            WorldEventKind.Death => PowerToll.CauseIn(fact.Payload), // #1158: de que poder se morre se conta
            _ => null,
        },
    };

    /// <summary>#1158: quem enluta por quem o próprio poder matou guarda de que ele morreu: viu (sem <paramref name="from"/>) ou soube depois.</summary>
    internal static void LearnDeath(WorldState world, Npc mourner, Fact fact, CellCoord place, long? from, long tick)
    {
        if (!On(world, out var rules) || Knows(mourner, fact.Id.Value)) return;
        var version = VersionOf(fact, place);
        Learn(world, mourner, from is { } teller ? version with { Hops = 1, From = teller, Tick = tick } : version, rules);
    }

    /// <summary>O fato que acaba de entrar na história, se é a morte de <paramref name="dead"/> pelo próprio poder.</summary>
    internal static Fact? OwnPowerDeath(WorldState world, NpcId dead) =>
        world.Facts.Count > 0 && world.Facts[^1] is { Kind: WorldEventKind.Death } last && last.Participants.Contains(dead) && PowerToll.CauseIn(last.Payload) is not null ? last : null;

    // ---------------- a conversa ----------------

    /// <summary>Uma conversa de verdade entre os dois: primeiro a notícia de uma morte que um dos dois ainda espera; senão, um relato que
    /// quem puxou a conversa conhece, ou um do outro. No máximo um por conversa.</summary>
    public static void Converse(WorldState world, Npc speaker, Npc listener, long tick, Scheduling.TickContext ctx)
    {
        if (DeathNews.PassOn(world, ctx, speaker, listener)) return;
        if (BiasMechanic.TellPrice(world, speaker, listener, tick) || BiasMechanic.TellPrice(world, listener, speaker, tick)) return; // #163
        if ((speaker.Psyche?.Heard ?? listener.Psyche?.Heard) is null || !On(world, out var rules)) return;
        if (!Tell(world, speaker, listener, tick, rules, ctx)) Tell(world, listener, speaker, tick, rules, ctx);
    }

    private static bool Tell(WorldState world, Npc teller, Npc hearer, long tick, GossipRules rules, Scheduling.TickContext ctx)
    {
        if (teller.Psyche?.Heard is not { Count: > 0 } known || !world.HistoryRules.MediumFidelityByType.TryGetValue(TransmissionMediumType.OralTradition, out var oral)) return false;
        double affection = world.Relationships.TryGetValue(new RelationshipKey(teller.Id, hearer.Id), out var bond) ? Math.Clamp(bond.Affection, 0, 100) : 0;
        long key = unchecked((teller.Id.Value * 1_000_003L + hearer.Id.Value) * 1_000_003L + tick);
        if (world.Rng.DrawFor("gossip-tell", key) >= rules.TellBase + rules.TellPerAffection * affection / 100) return false;

        if (hearer.Harms is not null && 100 * world.Rng.DrawFor("gossip-deaf", key) >= hearer.Left(BodyHarm.Hearing)) return false; // #1158: não ouviu

        int best = -1;
        double bestScore = rules.ForgetBelow;
        for (int i = 0; i < known.Count; i++)
        {
            var fact = known[i];
            if (fact.Hops >= oral.ReachHops || fact.From == hearer.Id.Value || fact.Who == hearer.Id.Value || fact.Whom == hearer.Id.Value || fact.Folk && !Press.PressSystem.Folk(world, hearer) || Knows(hearer, fact.Fact)
                || fact.What == WorldEventKind.PowerWeakened && fact.Who == teller.Id.Value) continue; // #1155: ninguém conta a própria fraqueza
            double score = InterestOf(world, teller, hearer, fact, tick, rules);
            if (score > bestScore) { bestScore = score; best = i; }
        }
        if (best < 0) return false;
        var told = Retold(world, teller, hearer, known[best], tick);
        Learn(world, hearer, told, rules);
        if (IsDeath(told.What)) DeathNews.HeardOf(world, ctx, told.Who, hearer, teller.Id.Value); // o nome que chegou, certo ou trocado
        else LivingWorld.Simulation.Players.SnareNews.Heard(world, ctx, hearer, told); // #1361
        return true;
    }

    private static bool IsDeath(WorldEventKind kind) => kind is WorldEventKind.Death or WorldEventKind.Starvation or WorldEventKind.Dehydration
        or WorldEventKind.Exhaustion or WorldEventKind.Disease or WorldEventKind.MaternalDeath or WorldEventKind.Homicide or WorldEventKind.Executed
        or WorldEventKind.Accident or WorldEventKind.OldAge;

    /// <summary>Fazia parte do fato da morte que acaba de entrar na história: sabe já.</summary>
    internal static bool KnowsOfDeath(Npc npc, long dead, long tick)
    {
        if (npc.Psyche?.Heard is not { } heard) return false;
        for (int i = 0; i < heard.Count; i++) if (heard[i].Who == dead && heard[i].Tick == tick && IsDeath(heard[i].What)) return true;
        return false;
    }

    /// <summary>O que vale a pena contar: a gravidade, o quanto ainda é novidade, o quanto toca quem conta (lembrança dele com a pessoa) e se
    /// quem ouve conhece a pessoa.</summary>
    private static double InterestOf(WorldState world, Npc teller, Npc hearer, in HeardFact fact, long tick, GossipRules rules)
    {
        double fresh = FreshnessOf(world, fact, tick, rules);
        if (fresh * fact.Magnitude / 100 <= rules.ForgetBelow) return 0;
        double touched = 0;
        var lived = teller.Psyche!.Memories;
        for (int i = 0; i < lived.Count; i++)
            if (lived[i].Other == fact.Who && lived[i].Other != 0)
                touched = Math.Max(touched, PsycheMechanic.StrengthOf(world.NeedsRules.Psyche, lived[i], tick, world.Calendar.HoursPerDay) / 100);
        return fact.Magnitude / 100.0 * fresh * (1 + 0.5 * touched + 0.5 * (1 - Testimony.DistanceTo(world, hearer, fact.Who)));
    }

    private static double FreshnessOf(WorldState world, in HeardFact fact, long tick, GossipRules rules) =>
        DeterministicMath.Exp(-Ln2 * Math.Max(0, tick - fact.Tick) / (rules.InterestHalfLifeDays * world.Calendar.HoursPerDay));

    /// <summary>A versão que chega ao ouvinte: a lembrança de quem conta mais uma passagem da tradição oral. A troca da pessoa certa é a
    /// da testemunha, não uma pessoa inventada.</summary>
    internal static HeardFact Retold(WorldState world, Npc teller, Npc hearer, in HeardFact fact, long tick)
    {
        var said = Testimony.RecallOf(world, teller, fact, tick);
        var people = new List<NpcId>(2);
        if (said.Who >= 0) people.Add(new NpcId(said.Who));
        if (said.Whom >= 0) people.Add(new NpcId(said.Whom));
        var before = new DistortedPayload(people, said.Magnitude / 100.0, said.When, "", "", 0, said.Kind);
        var after = DistortionEngine.Retell(before, TransmissionMediumType.OralTradition, world.HistoryRules,
            world.Rng.OneShot(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"gossip-{fact.Fact}-{teller.Id.Value}-{hearer.Id.Value}-{tick}")), world);
        long who = after.Participants.Count > 0 ? after.Participants[0].Value : Knowledge.Nobody;
        long whom = after.Participants.Count > 1 ? after.Participants[1].Value : Knowledge.Nobody;
        if (said.Who < 0) (who, whom) = (Knowledge.Nobody, said.Whom < 0 ? Knowledge.Nobody : who); // #1361: do rastro ninguém sabe o nome
        int adults = Testimony.AdultsFrom(world, said.What);
        if (adults > 0 && (who != said.Who && Younger(who) || whom != said.Whom && Younger(whom))) (who, whom) = (said.Who, said.Whom); // #1367
        bool Younger(long id) => id >= 0 && world.FindNpc(new NpcId(id)) is { } one && one.AgeYears(world.CurrentDate) < adults;
        if (who >= 0 && who != said.Who && who != said.Whom) who = Testimony.WrongPerson(world, teller.Id, new NpcId(said.Who), [], tick, adults);
        return said with
        {
            Who = who,
            Whom = whom,
            When = after.Tick,
            Magnitude = (int)Math.Round(Math.Clamp(after.Magnitude, 0, 1) * 100),
            Kind = after.Kind,
            Hops = fact.Hops + 1,
            From = teller.Id.Value,
            Tick = tick,
            About = said is { About: { } about, What: WorldEventKind.PowerWeakened } ? Misheard(world, about, unchecked((fact.Fact * 1_000_003L + teller.Id.Value) * 1_000_003L + hearer.Id.Value)) : said.About,
        };
    }

    /// <summary>#1155: o que enfraquece alguém também se troca de boca em boca, com a chance de trocar uma pessoa, por outra coisa que enfraquece neste mundo.</summary>
    private static string Misheard(WorldState world, string about, long key)
    {
        if (world.Rng.DrawFor("gossip-type", key) >= Testimony.RulesOf(world).MisidentifyChance) return about;
        var others = (world.Extraordinary.Origins?.Weaknesses ?? []).Where(w => w.Type != about).ToList();
        return others.Count == 0 ? about : others[(int)(world.Rng.DrawFor("gossip-other-type", key) * others.Count)].Type;
    }

    private static bool Knows(Npc npc, long fact)
    {
        if (npc.Psyche?.Heard is not { } heard) return false;
        for (int i = 0; i < heard.Count; i++) if (heard[i].Fact == fact) return true;
        return false;
    }

    /// <summary>Guarda o relato: os esquecidos saem e, no teto, o menos interessante dá lugar.</summary>
    internal static void Learn(WorldState world, Npc npc, in HeardFact fact, GossipRules rules)
    {
        var psyche = npc.Psyche ?? PsycheState.Empty;
        var kept = _kept ??= new List<HeardFact>(rules.Capacity + 1); // #1428: a lista é a mesma de um relato ao outro; só a cópia exata fica com a pessoa
        kept.Clear();
        if (psyche.Heard is { } had)
            for (int i = 0; i < had.Count; i++)
                if (had[i].Fact != fact.Fact && Weight(had[i], fact.Tick) > rules.ForgetBelow) kept.Add(had[i]);
        kept.Add(fact);
        if (kept.Count > rules.Capacity)
        {
            int weakest = 0;
            for (int i = 1; i < kept.Count; i++) if (Weight(kept[i], fact.Tick) < Weight(kept[weakest], fact.Tick)) weakest = i;
            kept.RemoveAt(weakest);
        }
        npc.SetPsyche(psyche with { Heard = kept.ToArray() });

        double Weight(in HeardFact f, long at) => f.Magnitude / 100.0 * FreshnessOf(world, f, at, rules);
    }

    [ThreadStatic] private static List<HeardFact>? _kept;

    // ---------------- o que pesa na decisão ----------------

    private sealed record Merged(IReadOnlyList<Knowledge> Common, IReadOnlyList<Knowledge> All);

    /// <summary>As crenças que pesam na decisão: as da cidade (o cânone) e as que esta pessoa viu ou ouviu. Reaproveitadas enquanto nem a
    /// cabeça dela nem o cânone mudam; sem relato com tipo, a lista da cidade passa direto.</summary>
    public static IReadOnlyList<Knowledge> BeliefsWith(IReadOnlyList<Knowledge> common, PsycheState? psyche)
    {
        if (psyche?.Heard is not { } heard) return common;
        int typed = 0;
        for (int i = 0; i < heard.Count; i++) if (heard[i].Kind != KnowledgeKind.None) typed++;
        if (typed == 0) return common;
        if (Cache.TryGetValue(psyche, out var had) && ReferenceEquals(had.Common, common)) return had.All;
        var all = new List<Knowledge>(common.Count + typed);
        all.AddRange(common);
        foreach (var fact in heard) if (fact.Kind != KnowledgeKind.None) all.Add(fact.ToKnowledge());
        var merged = new Merged(common, all.ToArray());
        Cache.AddOrUpdate(psyche, merged);
        return merged.All;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PsycheState, Merged> Cache = new();
}
