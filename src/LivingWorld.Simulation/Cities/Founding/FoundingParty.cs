using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Founding;

/// <summary>Quem funda uma cidade-filha (#173): as casas que vivem no aglomerado decidem, uma a uma, se vão. A cidade só nasce se as que vão
/// somam as famílias e as pessoas de <see cref="KinRules.FoundingFamilies"/> e <see cref="KinRules.FoundingPeople"/>.</summary>
internal static class FoundingParty
{
    /// <summary>As casas da mãe cujo chefe está no aglomerado, por id.</summary>
    internal static List<Household> Settled(WorldState world, CityId mother, CityBounds bounds)
    {
        var homes = new List<Household>();
        foreach (var home in world.Households)
            if (home.City == mother && world.FindNpc(home.Head) is { IsAlive: true } head && bounds.Contains(head.CurrentLocation)) homes.Add(home);
        homes.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        return homes;
    }

    /// <summary>As que decidem ir. O ânimo vem do chefe (abertura e ambição contra aversão a risco) e cai com os pais que ficariam na mãe.</summary>
    internal static List<Household> Willing(WorldState world, TickContext ctx, CityId mother, CityBounds bounds)
    {
        var going = new List<Household>();
        foreach (var home in Settled(world, mother, bounds))
        {
            var head = world.FindNpc(home.Head)!;
            double nerve = 0.6 + (head.Personality.Openness + head.Personality.Ambition - 2 * head.Personality.RiskAversion) / 400.0;
            if (HasParentLeftBehind(world, head, mother, bounds)) nerve -= 0.2;
            if (ctx.DrawFor("founding-go", unchecked(home.Id.Value * 1_000_003L + ctx.CurrentTick)) < nerve) going.Add(home);
        }
        return going;
    }

    internal static bool Sustains(WorldState world, IReadOnlyList<Household> homes, KinRules rules)
    {
        int people = 0, families = 0;
        foreach (var home in homes)
        {
            int adults = 0, children = 0;
            bool couple = false;
            foreach (var id in home.Members)
            {
                if (world.FindNpc(id) is not { IsAlive: true } m) continue;
                people++;
                if (world.LifeStageRules.LifeStageOf(m.AgeYears(world.CurrentDate)) == LifeStage.Child) children++;
                else adults++;
                if (m.Spouse is { } spouse && home.Members.Contains(spouse)) couple = true;
            }
            if (couple || (adults > 0 && children > 0)) families++;
        }
        return people >= rules.FoundingPeople && families >= rules.FoundingFamilies;
    }

    private static bool HasParentLeftBehind(WorldState world, Npc head, CityId mother, CityBounds bounds)
    {
        foreach (var parentId in new[] { head.MotherId, head.FatherId })
            if (parentId is { } id && world.FindNpc(id) is { IsAlive: true } parent && parent.City == mother && !bounds.Contains(parent.CurrentLocation)) return true;
        return false;
    }
}
