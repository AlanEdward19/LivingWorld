using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Tenure;

namespace LivingWorld.Simulation.Cities.Houses;

/// <summary>#171 com #186 e #218: quem pode mexer na casa em que mora (reformar, abrir a porta, pôr oficina). A do dono e a da comuna, sim; a de parente
/// ou de aluguel, só com o sim do dono: ele tem de poder responder (vivo, por perto, solto, sem jogador que o conduza), não guardar mágoa de ninguém dali e ter o aluguel em dia.
/// Quem já tem ordem de saída não investe na casa. Onde um jogador conduz alguém da família, a ordem é dele. Sem posse no mundo, como antes.</summary>
internal static class HouseConsent
{
    internal static bool May(WorldState world, Household home, Building building)
    {
        for (int i = 0; i < home.Members.Count; i++)
            if (world.FindNpc(home.Members[i]) is { IsAlive: true, ControllerId: not null }) return false;
        if (!world.TenureOn || world.Titles?.HomeOf(building.Id.Value) is not { } title) return true;
        if (title.LeaveBy != 0) return false;
        if (title.Owner == HomeTitle.Commune) return true;
        string tie = Deeds.TieOf(world, title.Owner, home);
        return tie == "propria" || Answers(world, title.Owner) && (tie == "familia" || home.RentArrearsMonths == 0 && !HoldsGrudge(world, title.Owner, home));
    }

    /// <summary>O dono pode dar o sim, ou receber por um prédio dele.</summary>
    internal static bool Answers(WorldState world, long owner) =>
        world.FindNpc(new NpcId(owner)) is { IsAlive: true, IsAway: false, ControllerId: null } n && !world.IsHeld(n.Id);

    private static bool HoldsGrudge(WorldState world, long owner, Household home)
    {
        if (!world.CrimeOn) return false;
        var rules = world.CrimeRules!.Violence;
        for (int i = 0; i < home.Members.Count; i++)
            if (world.Crime!.GrudgeOf(owner, home.Members[i].Value) is { } grudge
                && Crime.Violence.Intensity(rules, grudge, world.CurrentDate.TotalHours, world.Calendar.HoursPerDay) > rules.GrudgeFloor) return true;
        return false;
    }
}
