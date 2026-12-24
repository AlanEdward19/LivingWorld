using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>#908: o domicílio de um só. No motor a água, a comida e a pensão são da casa da pessoa: quem não tem domicílio nenhum (chegou de fora, é cópia de alguém, voltou depois de
/// dado por morto) não bebia nem comprava, e morria de sede com dinheiro no bolso. O domicílio se desfaz sozinho quando a pessoa casa, é acolhida ou volta à casa do cônjuge.</summary>
internal static class SoloHousehold
{
    /// <summary>Funda o domicílio só de <paramref name="npc"/>, onde ele está, na cidade dele.</summary>
    internal static Household Found(WorldState world, Npc npc)
    {
        var household = new Household(world.NextHouseholdIdAndAdvance(), npc.CurrentLocation, npc.Id, [npc.Id], city: npc.City);
        world.AddHousehold(household);
        npc.JoinHousehold(household.Id);
        return household;
    }

    /// <summary>A primeira necessidade urgente de quem não tem domicílio: passa a ter o seu, sem teto. Sem economia a refeição não sai de casa nenhuma, e quem volta hoje ao
    /// agregado da cidade não chega a precisar (chefe de domicílio não volta). Quem morreu na hora em que ia decidir também não (#583): a casa dele acabou de se desfazer, e a nova
    /// ficaria para sempre com um morto dentro.</summary>
    internal static void EnsureFor(WorldState world, Npc npc)
    {
        if (!npc.IsAlive || npc.Household is not null || !world.EconomyRules.Enabled || MaterializationSystem.ReturnsToPoolToday(world, npc)) return;
        Found(world, npc).Evict(world.CurrentDate.TotalHours);
    }

    /// <summary>A casa é só de alguém que um jogador conduz? Então mudar de cidade, erguer ou comprar casa é escolha dele, não do motor. Sem teto, a pensão do mês
    /// o acolhe se pode pagar e ele ocupa uma casa vazia da cidade (<c>BuildWorks</c>), como qualquer pessoa, até haver ordem para isso (#1065).</summary>
    internal static bool IsConductedAlone(WorldState world, Household household) =>
        household.Members.Count == 1 && world.FindNpc(household.Head) is { ControllerId: not null };
}
