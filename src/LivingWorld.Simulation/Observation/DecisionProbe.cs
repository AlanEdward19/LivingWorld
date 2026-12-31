using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Observation;

/// <summary>Escuta das decisões (issue #143): o motivo real de cada escolha, no instante em que ela é feita. Fica fora do snapshot e do
/// hash (<see cref="WorldState.DecisionProbe"/> é nulo fora do observatório) e só ouve nas janelas que o observador amostra
/// (<see cref="Listening"/>); nenhum sistema lê o que ela guarda.</summary>
internal sealed class DecisionProbe(LivelinessTally tally)
{
    private readonly double[] _weights = new double[Enum.GetValues<DecisionMotive>().Length];

    public bool Listening { get; set; }

    /// <summary>Decisão por utilidade: cada termo da ação vencedora pesa pelo tamanho que teve na soma. Se a resposta do corpo trocou
    /// a escolha depois (a água, a cama), o motivo é a urgência, não o que a utilidade tinha pesado.</summary>
    public void Urgent(IReadOnlyList<UtilityContribution>? terms, ActionType chosen, ActionType final)
    {
        Array.Clear(_weights);
        double total = 0;
        if (terms is not null && chosen == final)
            foreach (var term in terms)
            {
                if (term.Action != chosen) continue;
                double weight = Math.Abs(term.Value);
                _weights[(int)MotiveOf(term.Term)] += weight;
                total += weight;
            }

        if (total <= 0) { tally.AddMotive(DecisionMotive.Urgency, 1); return; }
        for (int i = 0; i < _weights.Length; i++)
            if (_weights[i] > 0) tally.AddMotive((DecisionMotive)i, _weights[i] / total);
    }

    /// <summary>Decisão sem urgência: a rotina, salvo se a despensa baixa, o humor, o corpo, a necessidade de dentro ou o cérebro trocou a ação. Vale a última troca,
    /// a que ficou. Cólica e adolescência são o jeito de ser, como em <see cref="MotiveOf"/>; a ceia antes de dormir é rotina.</summary>
    public void Calm(ActionType routine, ActionType afterMood, bool byBody, bool bySelf) => tally.AddMotive(
        bySelf || byBody ? DecisionMotive.Self
        : afterMood != routine ? DecisionMotive.Emotion
        : routine == ActionType.Buy ? DecisionMotive.Planning
        : DecisionMotive.Routine, 1);

    /// <summary>Em que motivo cada termo da utilidade cai. Termo novo sem motivo reprova no teste, em vez de sumir da medida.</summary>
    internal static DecisionMotive MotiveOf(UtilityTerm term) => term switch
    {
        UtilityTerm.Hunger or UtilityTerm.Thirst or UtilityTerm.Sleep or UtilityTerm.Social or UtilityTerm.EmptyPantry
            or UtilityTerm.Cry or UtilityTerm.BodyOverride => DecisionMotive.Urgency,
        UtilityTerm.Baseline or UtilityTerm.Continuity or UtilityTerm.Habit or UtilityTerm.PeerImitation => DecisionMotive.Routine,
        UtilityTerm.Provision or UtilityTerm.IncomeNeed or UtilityTerm.SiteWork or UtilityTerm.Foresight
            or UtilityTerm.FutureDiscount => DecisionMotive.Planning,
        UtilityTerm.ThreatMemory or UtilityTerm.ScarcityBelief or UtilityTerm.StrongBond or UtilityTerm.FamineMemory
            or UtilityTerm.Belief => DecisionMotive.Memory,
        UtilityTerm.Grief or UtilityTerm.Fear or UtilityTerm.Joy or UtilityTerm.Shame or UtilityTerm.Solitude => DecisionMotive.Emotion,
        UtilityTerm.Comfort or UtilityTerm.Personality or UtilityTerm.Menstruation or UtilityTerm.Adolescence
            or UtilityTerm.Culture or UtilityTerm.LossAversion or UtilityTerm.InnerNeed => DecisionMotive.Self,
        _ => throw new ArgumentOutOfRangeException(nameof(term), term, "termo da utilidade sem motivo no índice de vivacidade (#143)"),
    };
}
