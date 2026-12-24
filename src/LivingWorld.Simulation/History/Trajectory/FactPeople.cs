using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.History.Trajectory;

/// <summary>O fato fala mesmo das pessoas que ele cita? O registro lê o primeiro número do evento como o de uma pessoa, e nem sempre é:
/// no surto é o da doença (#970), no despejo o da casa (#969), no asteroide o do acontecimento, na oficina o dela, e bicho e planta têm conta
/// própria (#856). O lugar do fato é o da pessoa citada, então nesses a cidade também está errada. O fato que a origem gravar com a
/// pessoa certa, ou sem pessoa, passa.</summary>
public static class FactPeople
{
    public static bool AreRight(Fact fact, WorldState world)
    {
        switch (fact.Kind)
        {
            case WorldEventKind.CompensatingCorrection:
                return true; // o número é o do fato corrigido, e as pessoas quem corrigiu disse
            case var kind when EventPeople.OfHouse(kind) && LivesInTheHouse(fact, world):
                return true; // quem mora só na casa de mesmo número que o seu
            case var kind when StartsWithAnotherNumber(kind):
                var fields = fact.Payload.Split('|');
                return fact.Participants is not [var only] || !long.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out long number)
                    || only.Value != number || (fact.Kind == WorldEventKind.OutbreakStarted && fields.Length > 1 && fields[1] == fields[0]);
            case WorldEventKind.Birth: // gente tem quatro campos (filho, mãe, pai, casa); a ninhada, três; a muda, dois
                return fact.Payload.Count(c => c == '|') is not (1 or 2);
            case WorldEventKind.Death or WorldEventKind.Starvation
                when long.TryParse(fact.Payload, NumberStyles.None, CultureInfo.InvariantCulture, out long id):
                if (CameBackFrom(fact, new NpcId(id), world)) return true;
                if (world.FindNpc(new NpcId(id)) is { } npc) return npc.DeathDate?.TotalHours == fact.Tick;
                if (world.ColdArchive.Lookup(id) is { DeathDate: { } died }) return died.TotalHours == fact.Tick;
                // Mundo reaberto sem o arquivo frio, que não vai no snapshot: quem morreu pesa menos que quem vivia, e o peso do fato guarda qual dos dois era.
                return id < world.NextNpcId
                    && fact.Significance <= SignificanceCalculator.Compute(new WorldEvent(fact.Tick, fact.Kind, fact.Payload), world, world.HistoryRules) + 1e-9;
            default:
                return true;
        }
    }

    private static bool LivesInTheHouse(Fact fact, WorldState world) => fact.Participants is [var only]
        && world.FindHousehold(new HouseholdId(only.Value)) is { } home && home.Members.Contains(only);

    /// <summary>A pessoa morreu nesta hora e depois voltou à vida (#217): a morte foi dela, e a data que ela guarda já não é essa. A volta diz há quantos dias.</summary>
    private static bool CameBackFrom(Fact death, NpcId id, WorldState world) =>
        world.HistoryIndex.ByEntity(id).Select(world.FindFact).Any(f => f is { Kind: WorldEventKind.DeadReturned } back && back.Tick >= death.Tick
            && back.Payload.Split('|') is [var who, _, var days, ..] && who == death.Payload && days == $"{(back.Tick - death.Tick) / world.Calendar.HoursPerDay}");

    /// <summary>O primeiro número do registro não é de pessoa: quem diz é a tabela da gravação (<see cref="EventPeople"/>, #969).</summary>
    internal static bool StartsWithAnotherNumber(WorldEventKind kind) => EventPeople.FieldsOf(kind) is { } fields && !fields.Contains(0);
}
