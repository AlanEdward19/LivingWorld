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

    /// <summary>A pessoa morreu nesta hora e depois voltou à vida (#217): a morte foi dela, e a data que ela guarda já não é essa. A volta diz há quantos dias.</summary>
    private static bool CameBackFrom(Fact death, NpcId id, WorldState world) =>
        world.HistoryIndex.ByEntity(id).Select(world.FindFact).Any(f => f is { Kind: WorldEventKind.DeadReturned } back && back.Tick >= death.Tick
            && back.Payload.Split('|') is [var who, _, var days, ..] && who == death.Payload && days == $"{(back.Tick - death.Tick) / world.Calendar.HoursPerDay}");

    /// <summary>Os tipos cujo registro começa por um número que não é de pessoa: doença, casa, oficina, dinheiro, empréstimo, espólio, obra, poço, prédio,
    /// planta, animal de tração, luta, livro, relato, vento, acontecimento do céu, cultura, organização ou viagem de quem caiu dele. Tipo novo que comece assim entra aqui.</summary>
    internal static bool StartsWithAnotherNumber(WorldEventKind kind) => kind is
        WorldEventKind.OutbreakStarted or WorldEventKind.OutbreakEnded
        or WorldEventKind.SkySign or WorldEventKind.AsteroidImpact or WorldEventKind.GridFailure or WorldEventKind.WorldEnded or WorldEventKind.WindStorm or WorldEventKind.GaleBegan or WorldEventKind.GaleWarning or WorldEventKind.GalePassed
        or WorldEventKind.DiseaseEmerged or WorldEventKind.DiseaseBecameEndemic or WorldEventKind.DiseaseExtinct or WorldEventKind.DiseaseIntroduced or WorldEventKind.HouseholdQuarantined // #166
        or WorldEventKind.DistantWorldEnded or WorldEventKind.StrangerFell or WorldEventKind.StrangerLost or WorldEventKind.RelicFell
        or WorldEventKind.Evicted or WorldEventKind.HouseAbandoned or WorldEventKind.RentUnpaid or WorldEventKind.AuthoredImmigration
        or WorldEventKind.ProfitDrawn or WorldEventKind.VentureFounded or WorldEventKind.WorkplaceBankrupt or WorldEventKind.AuthoredWorkplaceFounded
        or WorldEventKind.ResourceLost or WorldEventKind.Minted or WorldEventKind.Destroyed
        or WorldEventKind.LoanGranted or WorldEventKind.LoanRepaid or WorldEventKind.LoanDefaulted
        or WorldEventKind.LeavingsLeft or WorldEventKind.LeavingsCollected
        or WorldEventKind.StreetWorkStarted or WorldEventKind.StreetWorkDone or WorldEventKind.BuildWorkStarted or WorldEventKind.BuildWorkDone
        or WorldEventKind.WorkStalled or WorldEventKind.WorkResumed or WorldEventKind.WorkAbandoned
        or WorldEventKind.WorkMaterialArrived or WorldEventKind.WorkMaterialShort or WorldEventKind.WorkWeatherLost
        or WorldEventKind.StructureDamaged or WorldEventKind.PlantMatured
        or WorldEventKind.WellDried or WorldEventKind.WellRefilled or WorldEventKind.WellAbandoned
        or WorldEventKind.DraftAnimalBorn or WorldEventKind.DraftAnimalDied or WorldEventKind.DraftAnimalSold
        or WorldEventKind.TradeEmerged or WorldEventKind.TradeForgotten // #96
        or WorldEventKind.LineageSplit or WorldEventKind.IdeologyFounded or WorldEventKind.IdeologyAdopted or WorldEventKind.IdeologyFaded // #61
        or WorldEventKind.CombatEncounterStarted or WorldEventKind.CombatRound
        or WorldEventKind.FactRecorded or WorldEventKind.ReportConverted or WorldEventKind.BookLost or WorldEventKind.BookRediscovered
        or WorldEventKind.CultureEmerged
        or WorldEventKind.OrganizationFounded or WorldEventKind.OrganizationJoined or WorldEventKind.OrganizationLeft
        or WorldEventKind.OrganizationLeaderChanged or WorldEventKind.OrganizationDissolved;
}
