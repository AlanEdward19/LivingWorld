using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cognition;

/// <summary>#145: o conhecimento por tipo, pessoa e lugar que a decisão lê. Junta as memórias de registro (<see cref="NpcMemory"/>: jogador,
/// conversa, crença assimilada), as lembranças da própria vida e as crenças pessoais que nascem da fusão delas. Só lê, menos
/// <see cref="Fuse"/>, que é puro sobre as listas. Nenhum caminho aqui olha o texto.</summary>
public static class KnowledgeMechanic
{
    // ---------------- recordação para a decisão ----------------

    /// <summary>As <paramref name="n"/> memórias com tipo que mais pesam agora (importância, recência e relevância do tipo para a
    /// necessidade mais apertada, com os pesos do cenário; empate pelo menor id), pelo índice de dono. Sem memória, nada é alocado.</summary>
    public static IReadOnlyList<Knowledge> Recall(WorldState world, NpcId npcId, NeedsSnapshot needs, int n, LlmRules rules)
    {
        var owned = world.TypedMemoriesOf(npcId);
        if (owned.Count == 0 || n <= 0) return Array.Empty<Knowledge>();
        if (owned.Count == 1) return [owned[0].ToKnowledge()];

        long now = world.CurrentDate.TotalHours;
        var ranked = new List<(double Score, NpcMemory Memory)>(owned.Count);
        for (int i = 0; i < owned.Count; i++) ranked.Add((ScoreOf(owned[i], needs, now, rules), owned[i]));
        ranked.Sort(static (a, b) => a.Score != b.Score ? b.Score.CompareTo(a.Score) : a.Memory.Id.CompareTo(b.Memory.Id));
        var result = new Knowledge[Math.Min(n, ranked.Count)];
        for (int i = 0; i < result.Length; i++) result[i] = ranked[i].Memory.ToKnowledge();
        return result;
    }

    private static double ScoreOf(NpcMemory memory, NeedsSnapshot needs, long now, LlmRules rules) =>
        rules.RecallImportanceWeight * memory.Importance / 100.0
        + rules.RecallRecencyWeight / (1.0 + Math.Max(0, now - memory.OriginTick))
        + (IsRelevant(memory.Kind ?? KnowledgeKind.None, needs) ? rules.RecallRelevanceWeight : 0);

    /// <summary>O tipo serve à necessidade mais apertada: comida para a fome, gente para o convívio. O perigo serve sempre.</summary>
    private static bool IsRelevant(KnowledgeKind kind, NeedsSnapshot needs)
    {
        if (kind == KnowledgeKind.Danger) return true;
        int lowest = Math.Min(Math.Min(needs.Hunger, needs.Thirst), Math.Min(needs.Sleep, needs.Social));
        if (lowest >= 100) return false;
        return kind switch
        {
            KnowledgeKind.Scarcity or KnowledgeKind.FoodMarket or KnowledgeKind.JobOpening => needs.Hunger == lowest,
            KnowledgeKind.Betrayal or KnowledgeKind.Aid => needs.Social == lowest,
            _ => false,
        };
    }

    // ---------------- lugar de perigo ----------------

    /// <summary>Perigo lembrado (0–1) de uma célula: a lembrança, crença ou memória mais forte de perigo ali perto, caindo com a distância
    /// (<see cref="KnowledgeRules.DangerCells"/>) e com o tempo. Zero para quem não lembra de nada (sem alocar).</summary>
    public static double DangerAt(WorldState world, Npc npc, CellCoord cell, long tick)
    {
        var psycheRules = world.NeedsRules.Psyche;
        if (!psycheRules.Enabled) return 0;
        var registered = world.TypedMemoriesOf(npc.Id);
        if (registered.Count == 0 && npc.Psyche is null) return 0;
        var rules = psycheRules.KnowledgeOrDefault;
        if (!rules.Enabled) return 0;
        int hpd = world.Calendar.HoursPerDay;
        double worst = 0;
        if (npc.Psyche is { } psyche)
        {
            var memories = psyche.Memories;
            for (int i = 0; i < memories.Count; i++)
                if (memories[i].Place is { } place && Nearness(rules, place, cell) is > 0 and var near)
                    worst = Math.Max(worst, near * FearOf(psycheRules, memories[i], tick, hpd));
            if (psyche.Beliefs is { } beliefs)
                for (int i = 0; i < beliefs.Count; i++)
                    if (beliefs[i].Place is { } place && Nearness(rules, place, cell) is > 0 and var near)
                        worst = Math.Max(worst, near * Faded(beliefs[i].Strength, tick - beliefs[i].Tick, rules.PlaceFearHalfLifeDays * rules.LastingFearFactor * hpd));
            if (psyche.Heard is { } heard) // #144: o lugar de que lhe falaram afasta como um susto só
                for (int i = 0; i < heard.Count; i++)
                    if (heard[i].Place is { } place && Nearness(rules, place, cell) is > 0 and var near)
                        worst = Math.Max(worst, near * Faded(heard[i].Magnitude, tick - heard[i].Tick, rules.PlaceFearHalfLifeDays * hpd));
        }
        for (int i = 0; i < registered.Count; i++)
            if (registered[i].Kind == KnowledgeKind.Danger && Nearness(rules, registered[i].Location, cell) is > 0 and var near)
                worst = Math.Max(worst, near * FearOf(psycheRules, AsLived(registered[i]) with { MarkedTick = registered[i].Importance >= psycheRules.ImprintSalience ? registered[i].OriginTick : null }, tick, hpd));
        return worst / 100.0;
    }

    /// <summary>O medo (0–100) que uma lembrança ainda põe do lugar. Apaga em meses, muito antes da lembrança: quem levou um susto volta a
    /// passar ali. O que se repetiu, ou devastou (<see cref="PsycheRules.ImprintSalience"/>), dura mais; rever quem
    /// fez, por outro motivo, reaviva a lembrança mas não o medo.</summary>
    private static double FearOf(PsycheRules psyche, in EpisodicMemory m, long tick, int hoursPerDay)
    {
        var rules = psyche.KnowledgeOrDefault;
        return Faded(m.Salience, tick - (m.MarkedTick ?? m.Tick), rules.PlaceFearHalfLifeDays * (m.MarkedTick is null ? 1 : rules.LastingFearFactor) * hoursPerDay);
    }

    /// <summary>A vontade (0–1) de sair de perto que uma ameaça ou traição registrada ainda dá: dias, não a vida toda. Zero abaixo de
    /// <see cref="KnowledgeRules.FleeFrom"/> e no que não é perigo nem traição.</summary>
    public static double AlarmOf(KnowledgeRules rules, in Knowledge known, long tick) =>
        known.Kind is KnowledgeKind.Danger or KnowledgeKind.Betrayal
        && Faded(known.Importance, tick - known.Tick, rules.AlarmHalfLifeHours) / 100 is var alarm && alarm >= rules.FleeFrom ? alarm : 0;

    private static double Faded(double strength, long elapsed, double halfLifeHours) =>
        elapsed <= 0 ? strength : strength * DeterministicMath.Exp(-0.6931471805599453 * elapsed / halfLifeHours);

    /// <summary>Fração (0–1) da vontade de ir a <paramref name="cell"/> que sobra depois do perigo lembrado dali.</summary>
    public static double PlaceAppeal(WorldState world, Npc npc, CellCoord cell, long tick) =>
        DangerAt(world, npc, cell, tick) is > 0 and var danger
            ? 1 - world.NeedsRules.Psyche.KnowledgeOrDefault.DangerAvoidance * danger : 1;

    /// <summary>O perigo lembrado dali já basta para não ir atrás de companhia.</summary>
    public static bool Shuns(WorldState world, Npc npc, CellCoord cell, long tick) =>
        DangerAt(world, npc, cell, tick) is > 0 and var danger && danger >= world.NeedsRules.Psyche.KnowledgeOrDefault.DangerRefuses;

    /// <summary>O perigo mais forte que a pessoa conhece (lugar e quem), para conferir um aviso dado em conversa; nulo se não sabe de nenhum.</summary>
    public static Knowledge? StrongestDanger(WorldState world, Npc npc, long tick)
    {
        var rules = world.NeedsRules.Psyche;
        int hpd = world.Calendar.HoursPerDay;
        Knowledge? best = null;
        double strongest = 0;
        void Offer(double strength, long person, CellCoord? place, long at)
        {
            if (strength <= strongest) return;
            strongest = strength;
            best = new Knowledge(KnowledgeKind.Danger, person, place, (int)Math.Round(strength), at);
        }
        if (rules.Enabled && npc.Psyche is { } psyche)
        {
            foreach (var m in psyche.Memories)
                if (KnowledgeCatalog.Of(m.Kind) == KnowledgeKind.Danger) Offer(PsycheMechanic.StrengthOf(rules, m, tick, hpd), m.Other, m.Place, m.Tick);
            foreach (var b in psyche.Beliefs ?? [])
                if (b.Kind == KnowledgeKind.Danger) Offer(StrengthOf(rules, b, tick, hpd), b.Person, b.Place, b.Tick);
        }
        foreach (var m in world.TypedMemoriesOf(npc.Id))
            if (m.Kind == KnowledgeKind.Danger)
                Offer(PsycheMechanic.StrengthOf(rules, AsLived(m), tick, hpd), m.Subject?.Value ?? Knowledge.Nobody, m.Location, m.OriginTick);
        return best;
    }

    private static EpisodicMemory AsLived(NpcMemory m) => new(LifeEventKind.None, 0, m.OriginTick, m.Importance, m.OriginTick);

    private static double Nearness(KnowledgeRules rules, CellCoord place, CellCoord cell)
    {
        int d = Math.Max(Math.Abs(place.X - cell.X), Math.Abs(place.Y - cell.Y));
        return d > rules.DangerCells ? 0 : 1 - d / (rules.DangerCells + 1.0);
    }

    // ---------------- crença pessoal ----------------

    /// <summary>Força atual (0–100) de uma crença: decai como a lembrança, mais devagar.</summary>
    public static double StrengthOf(PsycheRules rules, in PersonalBelief belief, long tick, int hoursPerDay)
    {
        double factor = rules.KnowledgeOrDefault.BeliefHalfLifeFactor;
        long elapsed = (long)(Math.Max(0, tick - belief.Tick) / factor);
        return PsycheMechanic.StrengthOf(rules, new EpisodicMemory(LifeEventKind.None, 0, belief.Tick, belief.Strength, belief.Tick), belief.Tick + elapsed, hoursPerDay);
    }

    /// <summary>Força (0–100) da crença mais forte do tipo; com <paramref name="person"/>, só a que é sobre ela.</summary>
    public static double StrongestBelief(WorldState world, PsycheState psyche, KnowledgeKind kind, long tick, long person = Knowledge.Nobody)
    {
        if (psyche.Beliefs is not { Count: > 0 } beliefs) return 0;
        var rules = world.NeedsRules.Psyche;
        double best = 0;
        for (int i = 0; i < beliefs.Count; i++)
        {
            if (beliefs[i].Kind != kind || (person != Knowledge.Nobody && beliefs[i].Person != person)) continue;
            double strength = StrengthOf(rules, beliefs[i], tick, world.Calendar.HoursPerDay);
            if (beliefs[i].Season >= 0 && beliefs[i].Season != SeasonOf(world.Calendar, tick)) strength *= rules.KnowledgeOrDefault.OffSeasonWeight;
            best = Math.Max(best, strength);
        }
        return best;
    }

    /// <summary>O quarto do ano (0–3) de um tick, no calendário do cenário.</summary>
    public static int SeasonOf(WorldCalendar calendar, long tick) =>
        (int)(Math.Max(0, tick) % calendar.HoursPerYear * 4 / Math.Max(1, calendar.HoursPerYear));

    /// <summary>A memória está cheia: procura lembranças fracas (<see cref="KnowledgeRules.WeakBelow"/>) do mesmo tipo que se repetem — da
    /// mesma pessoa, senão do mesmo lugar, senão só do mesmo tipo — e as troca por uma crença. Uma lembrança que já foi reforçada por outro
    /// episódio igual conta por dois. Mexe em <paramref name="kept"/> e devolve as crenças novas; nulo quando nada se repete.</summary>
    internal static IReadOnlyList<PersonalBelief>? Fuse(
        WorldState world, List<EpisodicMemory> kept, IReadOnlyList<PersonalBelief>? beliefs, long tick)
    {
        var psycheRules = world.NeedsRules.Psyche;
        var rules = psycheRules.KnowledgeOrDefault;
        if (!rules.Enabled || rules.BeliefCapacity == 0) return null;
        int hpd = world.Calendar.HoursPerDay;
        for (int pass = 0; pass < 3; pass++)
            for (int i = 0; i < kept.Count; i++)
            {
                var kind = KnowledgeCatalog.Of(kept[i].Kind);
                if (kind == KnowledgeKind.None || PsycheMechanic.StrengthOf(psycheRules, kept[i], tick, hpd) >= rules.WeakBelow) continue;
                if ((pass == 0 && kept[i].Other == 0) || (pass == 1 && kept[i].Place is null)) continue;
                if (pass == 2 && kept[i].Place is not null) continue; // perigos de lugares diferentes não viram um medo sem lugar
                int evidence = 0;
                double strongest = 0;
                bool samePerson = true, samePlace = true;
                int season = SeasonOf(world.Calendar, kept[i].Tick);
                for (int j = 0; j < kept.Count; j++)
                {
                    double strength = PsycheMechanic.StrengthOf(psycheRules, kept[j], tick, hpd);
                    if (!Joins(kept[i], kept[j], kind, pass) || strength >= rules.WeakBelow) continue;
                    evidence += EvidenceOf(kept[j]);
                    strongest = Math.Max(strongest, strength);
                    samePerson &= kept[j].Other == kept[i].Other;
                    samePlace &= kept[j].Place == kept[i].Place;
                    if (SeasonOf(world.Calendar, kept[j].Tick) != season || SeasonOf(world.Calendar, kept[j].RehearsedTick) != season) season = -1;
                }
                if (evidence < 2) continue;
                var seed = kept[i];
                kept.RemoveAll(m => Joins(seed, m, kind, pass) && PsycheMechanic.StrengthOf(psycheRules, m, tick, hpd) < rules.WeakBelow);
                return Believe(world, beliefs, new PersonalBelief(kind,
                    samePerson && seed.Other != 0 ? seed.Other : Knowledge.Nobody, samePlace ? seed.Place : null,
                    kind == KnowledgeKind.Scarcity ? season : -1,
                    (int)Math.Min(100, Math.Round(strongest + rules.BeliefBoost * (evidence - 1))), evidence, tick), tick);
            }
        return null;
    }

    private static int EvidenceOf(in EpisodicMemory m) => m.Other is 0 or Knowledge.Nobody && m.RehearsedTick > m.Tick ? 2 : 1;

    private static bool Joins(in EpisodicMemory seed, in EpisodicMemory other, KnowledgeKind kind, int pass) =>
        KnowledgeCatalog.Of(other.Kind) == kind && (pass == 0 ? other.Other == seed.Other : other.Place == seed.Place || pass == 2 && other.Place is null);

    private static IReadOnlyList<PersonalBelief> Believe(WorldState world, IReadOnlyList<PersonalBelief>? had, PersonalBelief fresh, long tick)
    {
        var psycheRules = world.NeedsRules.Psyche;
        var rules = psycheRules.KnowledgeOrDefault;
        int hpd = world.Calendar.HoursPerDay;
        var next = new List<PersonalBelief>((had?.Count ?? 0) + 1);
        foreach (var belief in had ?? [])
        {
            double strength = StrengthOf(psycheRules, belief, tick, hpd);
            if (strength < psycheRules.ForgetBelow) continue;
            if (belief.Kind == fresh.Kind && belief.Person == fresh.Person && belief.Place == fresh.Place)
                fresh = fresh with
                {
                    Evidence = fresh.Evidence + belief.Evidence,
                    Strength = (int)Math.Min(100, Math.Round(Math.Max(strength, fresh.Strength) + rules.BeliefBoost)),
                    Season = belief.Season == fresh.Season ? fresh.Season : -1,
                };
            else next.Add(belief);
        }
        next.Add(fresh);
        while (next.Count > rules.BeliefCapacity)
        {
            int weakest = 0;
            for (int i = 1; i < next.Count; i++)
                if (StrengthOf(psycheRules, next[i], tick, hpd) < StrengthOf(psycheRules, next[weakest], tick, hpd)) weakest = i;
            next.RemoveAt(weakest);
        }
        return next.ToArray();
    }
}
