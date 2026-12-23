using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.History.Trajectory;

/// <summary>O fato fala mesmo das pessoas que ele cita? O registro lê o primeiro número do evento como o de uma pessoa, e nem sempre é:
/// no surto é o da doença (#970), no despejo o da casa (#969), na oficina o dela, e bicho e planta têm conta própria (#856). O lugar do
/// fato é o da pessoa citada, então nesses a cidade também está errada. O fato que a origem gravar com a
/// pessoa certa, ou sem pessoa, passa.</summary>
public static class FactPeople
{
    public static bool AreRight(Fact fact, WorldState world)
    {
        switch (fact.Kind)
        {
            case WorldEventKind.OutbreakStarted or WorldEventKind.OutbreakEnded or WorldEventKind.Evicted
                or WorldEventKind.ProfitDrawn or WorldEventKind.VentureFounded or WorldEventKind.WorkplaceBankrupt:
                var fields = fact.Payload.Split('|');
                return fact.Participants is not [var only] || !long.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out long number)
                    || only.Value != number || (fact.Kind == WorldEventKind.OutbreakStarted && fields.Length > 1 && fields[1] == fields[0]);
            case WorldEventKind.Birth: // gente tem quatro campos (filho, mãe, pai, casa); a ninhada, três; a muda, dois
                return fact.Payload.Count(c => c == '|') is not (1 or 2);
            case WorldEventKind.Death or WorldEventKind.Starvation
                when long.TryParse(fact.Payload, NumberStyles.None, CultureInfo.InvariantCulture, out long id):
                if (world.FindNpc(new NpcId(id)) is { } npc) return npc.DeathDate?.TotalHours == fact.Tick;
                // já no arquivo frio: quem morreu pesa menos que quem vivia, e o peso do fato guarda qual dos dois ele era
                return id < world.NextNpcId
                    && fact.Significance <= SignificanceCalculator.Compute(new WorldEvent(fact.Tick, fact.Kind, fact.Payload), world, world.HistoryRules) + 1e-9;
            default:
                return true;
        }
    }
}
