using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Queries;

namespace LivingWorld.Simulation.Llm;

/// <summary>Monta o <see cref="LlmContext"/> de um turno de conversa — só a
/// partir do conhecimento do próprio NPC: <see cref="NpcBeliefQuery"/> para crença (nunca
/// <c>HistoryTruthQuery</c>/<c>WorldState</c> global) e <see cref="MemoryRecall"/>
/// para memória recuperada. Quem monta o resumo/ações permitidas fora da crença
/// (personalidade, profissão, `AllowedActions(npc, ctx)`) é responsabilidade do chamador — este
/// assembler só liga crença + memória ao transporte (<see cref="LlmContext"/>) sem reimplementar
/// nada que já exista.</summary>
public static class LlmContextAssembler
{
    public static LlmContext Assemble(
        WorldState world, Npc npc, ConversationSession session, string playerUtterance,
        IReadOnlyList<string> allowedIntents, IReadOnlyList<string> allowedActions,
        LlmRules? llmRules = null, int recallCount = 5, long? tick = null, IReadOnlyList<DialogueLine>? transcript = null)
    {
        var beliefFacts = NpcBeliefQuery.BeliefsOf(world, npc.Id);
        if (HeardFactText.Of(world, npc) is { Count: > 0 } heard) beliefFacts = [.. beliefFacts, .. heard]; // #144: a versão dele
        string summary = $"{npc.Name}, {npc.Profession}, {npc.City}";

        var rules = llmRules ?? LlmRules.Default;
        var recalledMemories = MemoryRecall.Recall(world, npc.Id, playerUtterance, recallCount, rules);
        var relevantMemories = recalledMemories.Select(m => new MemoryCandidate(m.Content, m.Importance)).ToList();

        return new LlmContext(
            NpcKnowledgeSummary: summary,
            PlayerUtterance: playerUtterance,
            AllowedIntents: allowedIntents,
            BeliefFacts: beliefFacts,
            RelevantMemories: relevantMemories,
            AllowedActions: allowedActions,
            SessionId: session.SessionId,
            SessionOpenedAtTick: session.OpenedAtTick,
            State: StateOf(world, npc, tick ?? session.OpenedAtTick),
            Transcript: transcript);
    }

    /// <summary>Necessidade mais apertada a partir da qual o NPC "fala disso" (satisfação ≤ 35 de 100).</summary>
    private const int UrgentSatisfaction = 35;

    /// <summary>#237: estado do próprio NPC para o provider sem LLM — só leitura (não cria relação nem muda nada).</summary>
    private static NpcDialogueState StateOf(WorldState world, Npc npc, long tick)
    {
        var needs = new (string Name, int Level)[]
        {
            ("hunger", npc.HungerAt(tick)), ("thirst", npc.ThirstAt(tick)), ("sleep", npc.SleepAt(tick)), ("social", npc.SocialAt(tick)),
        };
        var worst = needs[0];
        foreach (var need in needs)
            if (need.Level < worst.Level) worst = need;

        double? affection = null, trust = null;
        var targets = world.RelationshipTargetsOf(npc.Id);
        var relations = world.RelationshipsFrom(npc.Id);
        for (int i = 0; relations is not null && i < targets.Count && i < relations.Count; i++)
        {
            if (targets[i] != ConversationEffectsApplier.PlayerNpcId) continue;
            affection = relations[i].Affection;
            trust = relations[i].Trust;
            break;
        }

        var p = npc.Personality;
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        var (relation, speaker) = SpeakerRelation(world, npc);
        return new NpcDialogueState(
            npc.Health, worst.Level <= UrgentSatisfaction ? worst.Name : null,
            affection, trust, p.Agreeableness, p.Extroversion, p.Altruism,
            relation, world.CurrentDate.Hour, world.CurrentDate.Calendar.HoursPerDay,
            Activity: npc.CurrentAction?.ToString(),
            Mood: LivingWorld.Simulation.Objects.MoodMechanic.EmotionOf(world, npc, world.CurrentDate.TotalMilliseconds)?.Name,
            Illness: IllnessOf(world, npc),
            HasHome: home is not null,
            AtHome: home is not null && home.Location == npc.CurrentLocation,
            Symptoms: SymptomsOf(world, npc, world.CurrentDate.TotalMilliseconds),
            Betrothal: LivingWorld.Simulation.Population.Family.EngagementText.Said(world, npc, speaker));
    }

    /// <summary>#320: abaixo disto o sintoma quase não se sente e não entra na fala; daqui a <see cref="StrongSymptom"/>, leve; daí a
    /// <see cref="SevereSymptom"/>, forte; acima, muito forte (escala 0–100 do catálogo de sintomas).</summary>
    private const int FeltSymptom = 10, StrongSymptom = 35, SevereSymptom = 70;

    /// <summary>#320: os sintomas que o NPC sente, em palavras (nome do catálogo + intensidade sem número), e "acabou de desmaiar"
    /// enquanto dura o episódio que o desmaio começa (o <c>after</c> do dado). Só leitura; nulo se nada.</summary>
    internal static IReadOnlyList<string>? SymptomsOf(WorldState world, Npc npc, long ms)
    {
        List<string>? felt = null;
        if (LivingWorld.Simulation.Objects.BodySymptoms.RulesOf(world) is { Faint.After: { } after }
            && npc.Symptoms is { Episodes: var episodes } && episodes.Any(e => e.Cause == after && e.StartMs <= ms && ms < e.EndMs))
            (felt ??= []).Add("acabou de desmaiar");
        foreach (var reading in LivingWorld.Simulation.Objects.BodySymptoms.Readings(world, npc, ms) ?? [])
        {
            if (reading.Intensity < FeltSymptom) continue;
            string level = reading.Intensity < StrongSymptom ? "leve" : reading.Intensity < SevereSymptom ? "forte" : "muito forte";
            (felt ??= []).Add(reading.Name.ToLowerInvariant() + " " + level);
        }

        return felt;
    }

    /// <summary>#303: o que o NPC sente da doença em curso: de cama, doente, ou nada (antes do sintoma ele não sabe que pegou).
    /// Nunca o nome da doença: o NPC sente, não diagnostica.</summary>
    private static string? IllnessOf(WorldState world, Npc npc)
    {
        int index = world.FirstInfectionIndex(npc.Id);
        string? felt = null;
        for (int i = index; index >= 0 && i < world.Infections.Count && world.Infections[i].Npc == npc.Id; i++)
        {
            var infection = world.Infections[i];
            if (infection.Bedridden) return "bedridden";
            if (infection.Symptomatic) felt = "sick";
        }

        return felt;
    }

    /// <summary>#260: o laço de quem fala com o NPC. Quem fala é um jogador, que conduz um corpo (<see cref="Npc.ControllerId"/>): cônjuge, noivo (#1186), pai ou mãe,
    /// filho ou filha, lidos do estado da família, e que corpo é; nulo se o corpo de quem fala não é da família do NPC.</summary>
    private static (string? Relation, long? Body) SpeakerRelation(WorldState world, Npc npc)
    {
        foreach (var other in world.Npcs)
        {
            if (!other.IsAlive || other.ControllerId is null || other.Id == npc.Id) continue;
            if (npc.Spouse == other.Id) return ("spouse", other.Id.Value);
            if (npc.CourtingWith == other.Id) return ("betrothed", other.Id.Value);
            if (npc.Engagement is { Over: true } past && past.With == other.Id.Value) return (null, other.Id.Value);
            if (npc.MotherId == other.Id || npc.FatherId == other.Id) return ("parent", other.Id.Value);
            if (other.MotherId == npc.Id || other.FatherId == npc.Id) return ("child", other.Id.Value);
        }

        return (null, null);
    }

    /// <summary>#96: a pergunta de como o povo de alguém chama o ofício novo dele: só o nome da pessoa, o trabalho dela e como já o dizem.</summary>
    public static LlmContext AssembleForNaming(string? speaker, string work, string calledNow, int maxWords) =>
        new(
            NpcKnowledgeSummary: $"{speaker ?? "alguém da vila"}, que há anos vive de {work.ToLowerInvariant()}",
            PlayerUtterance: $"Na sua terra, quem vive disso já tem um ofício só dele. Por ora dizem \"{calledNow.ToLowerInvariant()}\". "
                + $"Que nome curto o seu povo dá a esse ofício? Responda só o nome, de uma a {maxWords} palavras, entre aspas.",
            AllowedIntents: ["answer"]);

    /// <summary>#61: o mesmo para uma coisa que alguém inventou ou descobriu: só o que ela é e como já a chamam.</summary>
    public static LlmContext AssembleForThingNaming(string? speaker, string what, string calledNow, int maxWords) =>
        new(
            NpcKnowledgeSummary: $"{speaker ?? "alguém da vila"}, que conhece {what}",
            PlayerUtterance: $"Por ora chamam essa novidade de \"{calledNow}\". "
                + $"Que nome curto o seu povo dá a ela? Responda só o nome, de uma a {maxWords} palavras, entre aspas.",
            AllowedIntents: ["answer"]);

    /// <summary>Mesmo funil, para o caso de uso de narrativa — a LLM só
    /// reescreve a prosa dos claims já aprovados (ancorados em evento), sem sessão de NPC nem
    /// crença/memória envolvidas.</summary>
    public static LlmContext AssembleForNarrative(IReadOnlyList<string> approvedClaimTexts) =>
        new(
            NpcKnowledgeSummary: string.Join(" ", approvedClaimTexts),
            PlayerUtterance: "narrar",
            AllowedIntents: []);
}
