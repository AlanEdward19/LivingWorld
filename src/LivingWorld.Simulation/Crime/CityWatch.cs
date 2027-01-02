using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>A guarda da cidade (#165): vizinhos pagos pelo caixa dela para fazer a ronda. Quem passa na hora do crime
/// vê, aparta a briga e prende: com <see cref="CourtRules.Patrol"/>, quem anda por perto (<see cref="CivicDuty"/>); sem ela, uma chance. Sem caixa, não há guarda.</summary>
internal static class CityWatch
{
    private const int MinHealth = 60;

    /// <summary>Guardas vivos por 100 moradores (os da última revista do posto).</summary>
    public static double Density(WorldState world, CityId city)
    {
        if (world.CrimeRules?.CourtOn is null || world.Crime?.Court?.CityOf(city.Value) is not { Guards.Count: > 0, Residents: > 0 } court) return 0;
        int alive = 0;
        foreach (long id in court.Guards)
            if (world.FindNpc(new NpcId(id)) is { IsAlive: true }) alive++;
        return alive * 100.0 / court.Residents;
    }

    private static double Scaled(CourtRules rules, double each, double density) => Math.Min(rules.GuardCeiling, each * density);

    /// <summary>Quanto a guarda tira do sucesso de um furto (e quanto assusta quem pensa em furtar).</summary>
    public static double TheftEffect(WorldState world, CityId city) =>
        world.CrimeRules?.CourtOn is { } rules ? Scaled(rules, rules.GuardTheftEffect, Density(world, city)) : 0;

    /// <summary>#1020: no ato, com a guarda andando pelo mapa, só atrapalha o guarda que está à vista.</summary>
    public static double TheftEffect(WorldState world, Npc thief, CellCoord where) => CivicDuty.Rules(world) is not { } patrol ? TheftEffect(world, thief.City) * (world.Neighborhoods?.PatrolAt(where) ?? 1)
        : CivicDuty.GuardInSight(world, patrol, thief.City, where, thief.Id.Value, -1) is null ? 0 : patrol.NearEffect;

    public static double ArrestChance(WorldState world, CityId city) =>
        world.CrimeRules?.CourtOn is { } rules ? Scaled(rules, rules.GuardArrestChance, Density(world, city)) : 0;

    /// <summary>O guarda que passou na hora (fora o autor e a vítima), ou nulo. Sem guarda na cidade não gasta sorteio.</summary>
    public static Npc? OnRound(WorldState world, CityId city, CellCoord where, Npc offender, Npc? victim, WorldRng rng)
    {
        if (CivicDuty.Rules(world) is { } patrol) return CivicDuty.GuardInSight(world, patrol, city, where, offender.Id.Value, victim?.Id.Value ?? -1); // #1020
        if (world.CrimeRules?.CourtOn is not { } rules || world.Crime?.Court?.CityOf(city.Value) is not { Guards.Count: > 0 } court) return null;
        if (rng.NextDouble() >= Scaled(rules, rules.RoundChance, Density(world, city)) * (world.Neighborhoods?.PatrolAt(where) ?? 1)) return null; // #1367: a ronda passa menos no bairro esquecido
        int first = Math.Min(court.Guards.Count - 1, (int)(rng.NextDouble() * court.Guards.Count));
        for (int i = 0; i < court.Guards.Count; i++)
        {
            long id = court.Guards[(first + i) % court.Guards.Count];
            if (id != offender.Id.Value && id != victim?.Id.Value && world.FindNpc(new NpcId(id)) is { IsAlive: true } guard) return guard;
        }
        return null;
    }

    /// <summary>A revista do posto: paga o mês dos guardas que servem, dispensa quem não pode mais (ou quem o caixa não paga) e chama
    /// gente nova até o número que a cidade quer, dos sem emprego primeiro e dos mais fortes, nunca de má fama.</summary>
    public static void Review(WorldState world, TickContext ctx)
    {
        var rules = world.CrimeRules!.CourtOn!;
        if (rules.GuardsPerHundred <= 0 && rules.GuardPlaces is null && world.Crime!.Court is null) return;
        long now = ctx.CurrentTick;
        var residents = new Dictionary<Guid, int>();
        foreach (var npc in world.AliveNpcIndex.Alive) residents[npc.City.Value] = residents.GetValueOrDefault(npc.City.Value) + 1;
        long wage = Math.Max(1, (long)Math.Round(rules.GuardWageShare * LowestWage(world)));
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value).ToList())
        {
            int people = residents.GetValueOrDefault(city.Id.Value);
            var court = world.Crime!.Court?.CityOf(city.Id.Value);
            if (rules.GuardPlaces is { } places && Police(world, city.Id, places) is { Count: > 0 } police) // #1504: quem é da polícia é a guarda
            {
                court ??= (world.Crime.Court ??= new CourtLedger()).EnsureCity(city.Id.Value);
                court.Residents = people;
                court.Guards.Clear();
                court.Guards.AddRange(police.Where(id => Serves(world, city.Id, id, court, now)));
                continue;
            }
            int posts = (int)Math.Round(people * rules.GuardsPerHundred / 100.0, MidpointRounding.AwayFromZero);
            if (posts == 0 && court is not { Guards.Count: > 0 }) { if (court is not null) court.Residents = people; continue; }
            court ??= (world.Crime.Court ??= new CourtLedger()).EnsureCity(city.Id.Value);
            court.Residents = people;
            court.Guards.RemoveAll(id => !Serves(world, city.Id, id, court, now));
            for (int i = 0; i < court.Guards.Count; i++)
            {
                if (i < posts && rules.GuardWageShare > 0 && Pay(world, city, court.Guards[i], wage, now)) continue;
                if (i < posts && rules.GuardWageShare <= 0) continue;
                court.Guards.RemoveRange(i, court.Guards.Count - i);
                break;
            }
            if (court.Guards.Count >= posts) continue;
            foreach (var recruit in Recruits(world, city.Id, court, now).Take(posts - court.Guards.Count).ToList())
            {
                if (city.Treasury.Amount < wage) break; // ninguém serve a uma cidade que não paga
                court.Guards.Add(recruit.Id.Value);
                ctx.LogEvent(WorldEventKind.OfficeTaken, $"{recruit.Id.Value}|{city.Id.Value}|guarda|contratado", Theft.SourceName);
            }
        }
    }

    /// <summary>Quem tem cargo num destes lugares da cidade, em ordem de id.</summary>
    private static List<long> Police(WorldState world, CityId city, IReadOnlyList<int> places)
    {
        var shops = world.Workplaces.Where(w => !w.Closed && w.City == city && places.Contains(w.LocationType.Id)).Select(w => w.Id.Value).ToHashSet();
        return shops.Count == 0 || world.Careers is not { } careers ? [] : [.. careers.Jobs.Where(j => shops.Contains(j.Employer)).Select(j => j.Npc).Order()];
    }

    private static long LowestWage(WorldState world)
    {
        long lowest = 0;
        foreach (long wage in world.EconomyRules.WageByProfession.Values)
            if (wage > 0 && (lowest == 0 || wage < lowest)) lowest = wage;
        return lowest;
    }

    private static bool Pay(WorldState world, LivingWorld.Domain.Cities.City city, long guard, long wage, long now)
    {
        if (world.FindNpc(new NpcId(guard)) is not { } npc || !city.TryDebitTreasury(new Money(wage)).IsSuccess) return false;
        npc.CreditWallet(new Money(wage));
        world.RecordTreasury(city.Id, now, revenue: 0, spending: wage);
        return true;
    }

    private static bool Serves(WorldState world, CityId city, long id, CityCourt court, long now) =>
        world.FindNpc(new NpcId(id)) is { IsAlive: true } npc && Fit(world, city, npc, court, now);

    private static bool Fit(WorldState world, CityId city, Npc npc, CityCourt court, long now) =>
        npc.City == city && npc.Health >= MinHealth && npc.Id.Value != court.Judge && npc.PregnantUntil is null
        && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Adult
        && !world.Crime!.Holds(npc.Id.Value) && Justice.InfamyOf(world, npc.Id.Value, now).All < 10;

    private static IEnumerable<Npc> Recruits(WorldState world, CityId city, CityCourt court, long now)
    {
        var fit = new List<Npc>();
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (!court.Guards.Contains(npc.Id.Value) && Fit(world, city, npc, court, now)) fit.Add(npc);
        return fit.OrderBy(n => world.HasWork(n) ? 1 : 0).ThenByDescending(n => n.MuscleMass).ThenBy(n => n.Id.Value);
    }
}
