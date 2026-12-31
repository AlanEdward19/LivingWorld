using LivingWorld.Domain.History;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Trajectory;

namespace LivingWorld.Simulation.History.Towns;

/// <summary>O que a casa faz com a história que uma cidade conta de si (#987), na hora de ficar ou mudar: a fome, a sede e o surto lembrados afastam,
/// quem se orgulha de a cidade ter nascido ali e aguentado uma crise fica, e a cidade que conta crimes de gente de outra não quer ir para lá. A fonte é só
/// o que ela conta (<see cref="SocietyTaleQuery"/>), e a casa só sabe disso por um conhecido que mora lá: quem acabou de chegar não sabe.
/// Vale por um tick, e só lê a cidade que alguém pesou.</summary>
internal sealed class TownTales
{
    private readonly WorldState _world;
    private readonly TownMemoryRules _rules;
    private readonly Dictionary<CityId, Said> _said = [];

    private sealed record Said(double Dread, bool Proud, IReadOnlyDictionary<CityId, int> Crimes);

    private TownTales(WorldState world, TownMemoryRules rules) => (_world, _rules) = (world, rules);

    /// <summary>Nulo se este mundo não tem a regra.</summary>
    public static TownTales? Of(WorldState world) =>
        world.HistoryRules is { Enabled: true, Towns.Memory: { } rules } ? new TownTales(world, rules) : null;

    /// <summary>Fator da nota de <paramref name="city"/> para a casa que mora em <paramref name="home"/>; 1 = ninguém lhe contou nada que pese.</summary>
    public double Pull(Household household, CityId home, CityId city)
    {
        double pull = 1;
        // de onde ninguém lhe contou nada, supõe o que sabe da sua: senão todo lugar desconhecido pareceria melhor, e a casa viveria de mudança
        var known = city != home && !IsTold(household, city) ? home : city;
        if (SaidIn(known) is { } there && (there.Dread > 0 || there.Proud && city == home) && (known != home || IsTold(household, home)))
        {
            pull /= 1 + _rules.DreadWeight * there.Dread;
            if (there.Proud && city == home) pull *= 1 + _rules.PrideWeight;
        }
        if (city != home && SaidIn(home) is { } here && here.Crimes.TryGetValue(city, out int crimes) && IsTold(household, home))
            pull /= 1 + _rules.GrudgeWeight * crimes;
        return pull;
    }

    private Said? SaidIn(CityId id)
    {
        if (_said.TryGetValue(id, out var known)) return known;
        double dread = 0;
        bool founded = false, crisis = false;
        var crimes = new Dictionary<CityId, int>();
        if (_world.FindCity(id) is { CanonSlots.Count: > 0 } city)
        {
            foreach (var tale in SocietyTaleQuery.Of(_world, id).Value ?? [])
            {
                if (tale.Milestone is SocietyMilestones.Famine or SocietyMilestones.Thirst || tale.Kind == nameof(WorldEventKind.OutbreakStarted))
                {
                    double years = Math.Max(0, _world.CurrentDate.TotalHours - tale.ToldTick) / (double)_world.Calendar.HoursPerYear;
                    dread = Math.Max(dread, tale.ToldMagnitude * DeterministicMath.Exp(-0.6931471805599453 * years / _rules.DreadHalfLifeYears)); // o pior que se conta, e não a soma
                    crisis = true;
                }
                else if (tale.Kind == nameof(WorldEventKind.SettlementFounded)) founded = true;
            }
            foreach (var from in SocietyTaleQuery.CrimesFromElsewhere(_world, city)) crimes[from] = crimes.GetValueOrDefault(from) + 1;
        }
        return _said[id] = new Said(dread, founded && crisis, crimes);
    }

    /// <summary>Alguém da casa tem, em <paramref name="city"/>, um conhecido de fora dela com quem conversa.</summary>
    private bool IsTold(Household household, CityId city)
    {
        foreach (var member in household.Members)
        {
            if (_world.RelationshipsFrom(member) is not { } ties) continue;
            foreach (var tie in ties)
                if (tie.Affection >= _rules.TellAffection && !household.Members.Contains(tie.To)
                    && _world.FindNpc(tie.To) is { IsAlive: true } friend && friend.City == city) return true;
        }
        return false;
    }
}
