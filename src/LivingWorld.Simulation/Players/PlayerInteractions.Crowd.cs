using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Background;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

public static partial class PlayerInteractions
{
    private const int CrowdOffered = 4; // na calçada cheia, só os primeiros

    /// <summary>#257: falar com quem passa (ou golpeá-lo). Oferecer não o tira da conta: ele vira pessoa inteira quando o comando chega.</summary>
    private static void CrowdOffers(WorldState world, Npc npc, CellCoord at, List<InteractionOffer> offers)
    {
        foreach (var city in world.ActiveCities())
        {
            if (city.Background is null || Chebyshev(city.Location, at) > 1000) continue;
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var id in BackgroundCrowd.Passing(world, city, at, 1).Take(CrowdOffered))
            {
                if (BackgroundCrowd.WalkOf(world, city, id, now) is not { } walk) continue;
                var person = BackgroundPromotion.Person(world, city, id, walk.At(now), 0);
                offers.Add(Offer("person", id.Value, PossessorLore.LabelFor(world, npc, person), world.CrimeOn ? ["talk", "strike"] : ["talk"], walk.At(now)));
            }
        }
    }
}
