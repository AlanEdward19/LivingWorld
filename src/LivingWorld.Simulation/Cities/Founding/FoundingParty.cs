using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Founding;

/// <summary>Quem funda uma cidade-filha (#173): as casas que moram no aglomerado decidem, uma a uma, se vão. A cidade só nasce se as que vão
/// somam as famílias e as pessoas de <see cref="KinRules.FoundingFamilies"/> e <see cref="KinRules.FoundingPeople"/>.</summary>
internal static class FoundingParty
{
    /// <summary>As casas da mãe que moram no aglomerado, por id: a moradia é um dos prédios dele (esteja o chefe em casa ou no trabalho);
    /// quem não tem moradia conta onde o chefe está.</summary>
    internal static List<Household> Settled(WorldState world, CityId mother, HashSet<BuildingId> buildings, CityBounds bounds)
    {
        var homes = new List<Household>();
        foreach (var home in world.Households)
        {
            if (home.City != mother || home.PendingRelocationCity is not null || world.FindNpc(home.Head) is not { IsAlive: true } head) continue;
            if (home.Dwelling is { } dwelling ? buildings.Contains(dwelling) : bounds.Contains(head.CurrentLocation)) homes.Add(home);
        }
        homes.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        return homes;
    }

    /// <summary>Onde a casa vive: a moradia, ou onde o chefe está se ela não tem uma.</summary>
    internal static CellCoord PlaceOf(WorldState world, Household home) =>
        home.Dwelling is not null ? home.Location : world.FindNpc(home.Head)!.CurrentLocation;

    /// <summary>As que decidem ir. O ânimo vem do chefe (abertura e ambição contra aversão a risco) e cai com os pais que ficariam na mãe; a
    /// resposta vale pelo ano. Casa de despensa vazia não vai: começar do zero sem comida é morrer na vila nova. As famílias de um mesmo teto vão juntas, pela maioria delas; teto onde mora um adulto conduzido por jogador
    /// não decide sem ele (#923), e fica.</summary>
    internal static List<Household> Willing(WorldState world, TickContext ctx, IReadOnlyList<Household> settled)
    {
        var here = settled.Select(h => h.Id).ToHashSet();
        var going = new List<Household>();
        long year = ctx.CurrentTick / world.Calendar.HoursPerYear;
        foreach (var roof in settled.GroupBy(h => h.Dwelling?.Value ?? -1 - h.Id.Value)) // sem moradia, cada casa é um grupo
        {
            if (roof.Any(h => MigrationSystem.HasConductedAdult(world, h) || h.Members.Any(world.IsHeld))) continue; // #165: ninguém parte e deixa um dos seus preso
            if (2 * roof.Count(Wants) > roof.Count()) going.AddRange(roof);
        }
        going.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        return going;

        bool Wants(Household home)
        {
            if (world.EconomyRules.Enabled && MigrationSystem.LacksFood(world, world.CityRules, home)) return false;
            var head = world.FindNpc(home.Head)!;
            double nerve = 0.6 + (head.Personality.Openness + head.Personality.Ambition - 2 * head.Personality.RiskAversion) / 400.0;
            if (HasParentLeftBehind(world, head, here)) nerve -= 0.2;
            return ctx.DrawFor("founding-go", unchecked(home.Id.Value * 1_000_003L + year)) < nerve;
        }
    }

    /// <summary>Quem serve na casa não conta: o criado volta para a dele quando a casa se muda (#192).</summary>
    internal static bool Sustains(WorldState world, IReadOnlyList<Household> homes, KinRules rules)
    {
        int people = 0, families = 0;
        foreach (var home in homes)
        {
            int adults = 0, children = 0;
            bool couple = false;
            foreach (var id in home.Members)
            {
                if (world.FindNpc(id) is not { IsAlive: true, Service: null } m) continue;
                people++;
                if (world.LifeStageRules.LifeStageOf(m.AgeYears(world.CurrentDate)) == LifeStage.Child) children++;
                else adults++;
                if (m.Spouse is { } spouse && home.Members.Contains(spouse)) couple = true;
            }
            if (couple || (adults > 0 && children > 0)) families++;
        }
        return people >= rules.FoundingPeople && families >= rules.FoundingFamilies;
    }

    private static bool HasParentLeftBehind(WorldState world, Npc head, HashSet<HouseholdId> here)
    {
        foreach (var parentId in new[] { head.MotherId, head.FatherId })
            if (parentId is { } id && world.FindNpc(id) is { IsAlive: true } parent && parent.City == head.City
                && !(parent.Household is { } home && here.Contains(home))) return true;
        return false;
    }
}
