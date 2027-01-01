using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Phones;

/// <summary>#1366: num prédio de apartamentos cada contrato tem o próprio relógio de água e de luz. Quem mora de favor na casa de outra família continua numa conta só (#355).</summary>
internal static class SharedMeters
{
    /// <summary>As duas casas têm contrato próprio no mesmo prédio: a conta de uma não vale pela outra.</summary>
    internal static bool Apart(CareerLedger ledger, long household, long other) =>
        ledger.TenancyOf(household) is { Rent: > 0 } && ledger.TenancyOf(other) is { Rent: > 0 };

    /// <summary>A parte de <paramref name="household"/> nas <paramref name="lit"/> lâmpadas acesas do prédio: tudo, se ela mora só; senão a divisão entre os contratos, com o resto para os primeiros. A soma das partes é o total.</summary>
    internal static int ShareOfLights(WorldState world, CareerLedger ledger, Household household, int lit)
    {
        if (lit == 0 || ledger.TenancyOf(household.Id.Value) is not { Rent: > 0 }) return lit;
        int before = 0, total = 0;
        foreach (var other in world.Households)
        {
            if (other.Dwelling != household.Dwelling || ledger.TenancyOf(other.Id.Value) is not { Rent: > 0 }) continue;
            total++;
            if (other.Id.Value < household.Id.Value) before++;
        }

        return lit / total + (before < lit % total ? 1 : 0);
    }

    /// <summary>Há outro contrato no prédio além do de <paramref name="household"/>: a luz da escada e a do vizinho seguem acesas quando a dela é cortada.</summary>
    internal static bool HasNeighbour(WorldState world, long household)
    {
        if (world.Careers is not { } ledger || world.FindHousehold(new HouseholdId(household)) is not { Dwelling: { } dwelling }) return false;
        foreach (var other in world.Households)
            if (other.Id.Value != household && other.Dwelling == dwelling && Apart(ledger, household, other.Id.Value)) return true;
        return false;
    }
}
