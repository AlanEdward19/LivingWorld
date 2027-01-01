using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — o livro de carreiras e contas da casa (#263).
public sealed partial class WorldState
{
    /// <summary>Empregos, contas e avisos. Nulo enquanto o cenário não emprega ninguém: omitido do snapshot e do hash (o mundo sem carreira fica idêntico ao de antes).</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CareerLedger? Careers { get; private set; }

    /// <summary>#694: a pessoa tem trabalho, pelo vínculo da economia ou por um cargo do livro de carreiras. É a pergunta de quem quer saber a condição dela (se casa, se se muda, o que a aflige);
    /// <c>Npc.Employer</c> continua a dizer em que local ela trabalha.</summary>
    internal bool HasWork(Npc npc) => npc.Employer is not null || Careers?.JobOf(npc.Id.Value) is not null;

    /// <summary>O livro, criado na primeira vez que algo entra nele.</summary>
    internal CareerLedger CareersLedger()
    {
        if (Careers is null)
        {
            Careers = new CareerLedger();
            CanonicalHashCache.MarkPropertyDirty(nameof(Careers));
        }

        return Careers;
    }

    /// <summary>Marca o livro como mudado (o hash o relê); chamado depois de qualquer mutação dele.</summary>
    internal void CareersChanged() => CanonicalHashCache.MarkPropertyDirty(nameof(Careers));

    /// <summary>Restaura do snapshot; livro vazio volta a nulo.</summary>
    internal void RestoreCareers(CareerLedger? ledger)
    {
        Careers = HasEntries(ledger) ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Careers));
    }

    /// <summary>#398: o livro que esvaziou (a última lembrança de lugar vazio esquecida, na vila de código sem emprego no livro) volta a nulo, como o snapshot o restaura; senão o
    /// mundo vivo e o reidratado teriam hashes diferentes.</summary>
    internal void TrimCareers()
    {
        if (Careers is null || HasEntries(Careers)) return;
        Careers = null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Careers));
    }

    private static bool HasEntries(CareerLedger? ledger) =>
        ledger is { Jobs.Count: > 0 } or { Bills.Count: > 0 } or { Notices.Count: > 0 } or { Searches.Count: > 0 } or { FreeWillSet.Count: > 0 } or { Visits.Count: > 0 } or { VisitIntents.Count: > 0 } or { HabitsDone.Count: > 0 } or { Rhythms.Count: > 0 } or { GoalsBought.Count: > 0 } or { GoalSavings.Count: > 0 } or { HomeMarks.Count: > 0 } or { PlainPaids.Count: > 0 } or { HasOutings: true } or { Outings.Count: > 0 } or { Crafts.Count: > 0 } or { Rentals.Count: > 0 } or { Phone.Count: > 0 };
}
