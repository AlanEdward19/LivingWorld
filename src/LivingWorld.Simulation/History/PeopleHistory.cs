using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;

namespace LivingWorld.Simulation.History;

/// <summary>A história é de gente (#856). Bicho e planta têm numeração própria: o animal 7 não é a pessoa 7, e a cria de um não pode entrar
/// na vida do outro. O evento deles fica no log; não vira <see cref="Fact"/>.</summary>
public static class PeopleHistory
{
    /// <summary>O evento fala de bicho ou de planta: os números dele não são de gente.</summary>
    internal static bool IsOfCreature(string sourceSystem) =>
        sourceSystem is FaunaLifecycleSystem.SystemName or FloraLifecycleSystem.SystemName;

    /// <summary>Mundo salvo antes da #856 traz fatos de bicho misturados aos de gente. O fato não guarda quem o gravou; o que o entrega é a
    /// forma do registro. Nascimento de gente tem quatro campos (filho, mãe, pai e casa); a ninhada tem três e a muda, dois. A morte de bicho
    /// traz só o número, e a pessoa com esse número está viva, morreu em outra hora ou ainda nem nasceu. De quem já foi para o arquivo frio, vale
    /// o que o fato guarda: a pessoa já não vivia quando ele foi escrito. A resposta não muda quando o mundo é salvo e reaberto.</summary>
    public static bool IsAboutPeople(Fact fact, WorldState world)
    {
        if (fact.Kind == WorldEventKind.Birth) return fact.Payload.Count(c => c == '|') is not (1 or 2);
        if (fact.Kind is not (WorldEventKind.Death or WorldEventKind.Starvation)
            || !long.TryParse(fact.Payload, NumberStyles.None, CultureInfo.InvariantCulture, out long id)) return true;
        return world.FindNpc(new NpcId(id)) is { } npc ? npc.DeathDate?.TotalHours == fact.Tick
            : id < world.NextNpcId && !SignificanceCalculator.WrittenWhileAlive(fact);
    }
}
