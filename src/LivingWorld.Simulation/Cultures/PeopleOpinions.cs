using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cultures;

/// <summary>O que <see cref="Npc"/> acha do povo <see cref="People"/>, em milésimos (−1000 a 1000).</summary>
public sealed record PeopleOpinion(long Npc, int People, int Value);

/// <summary>A opinião sobre outro povo (#1226), uma vez por ano: o adulto começa pela estranheza entre os povos, a criança recebe a de quem a cria, o amigo, o
/// cônjuge e o vizinho de lá melhoram, e o crime de que se acusa alguém de lá piora. Pesa em quem se ajuda e com quem se casa (<see cref="Factor"/>).
/// Sem <see cref="CultureRules.Opinions"/>, nada roda.</summary>
public static class PeopleOpinions
{
    private const int Full = 1000;

    /// <summary>O fator de uma escolha de <paramref name="who"/> sobre <paramref name="other"/>; 1 entre gente do mesmo povo ou sem a regra.</summary>
    public static double Factor(WorldState world, Npc who, Npc other)
    {
        if (world.CultureModel?.Rules.Opinions is not { } rules || who.Culture == other.Culture) return 1;
        return Math.Max(0, 1 + rules.DecisionWeight * Of(world, who, other.Culture.Id));
    }

    /// <summary>De −1 a 1; 0 = não tem opinião.</summary>
    public static double Of(WorldState world, Npc who, int people)
    {
        if (world.Cultures is not { Opinions: { } all } ledger) return 0;
        ledger.OpinionIndex ??= all.ToDictionary(o => (o.Npc, o.People), o => o.Value);
        return ledger.OpinionIndex.GetValueOrDefault((who.Id.Value, people)) / (double)Full;
    }

    internal static void Tick(WorldState world, CultureLedger ledger, List<City> cities, Dictionary<CityId, List<Npc>> residents)
    {
        if (world.CultureModel?.Rules is not { Opinions: { } rules } culture) return;
        var had = (ledger.Opinions ?? []).ToDictionary(o => (o.Npc, o.People), o => (double)o.Value / Full);
        var next = new List<PeopleOpinion>();
        long yearAgo = world.CurrentDate.TotalHours - world.Calendar.HoursPerYear;
        var blamed = new Dictionary<(long, int), int>();
        foreach (var crime in world.Crime?.Cases ?? [])
            if (crime.Tick > yearAgo && crime.Accused >= 0 && world.FindNpc(new NpcId(crime.Accused)) is { } accused)
                blamed[(crime.Victim, accused.Culture.Id)] = blamed.GetValueOrDefault((crime.Victim, accused.Culture.Id)) + 1;

        double First(Npc npc, CultureRecord people) => ledger.Find(npc.Culture.Id) is { } own
            ? Math.Max(-1, -rules.StrangenessWeight * CultureModel.Distance(own.Reference, people.Reference)) : 0;
        double Now(Npc npc, CultureRecord people) => had.TryGetValue((npc.Id.Value, people.Id), out double value) ? value : First(npc, people);

        foreach (var city in cities)
        {
            var here = residents[city.Id];
            var count = here.GroupBy(n => n.Culture.Id).ToDictionary(g => g.Key, g => g.Count());
            foreach (var npc in here)
            {
                bool child = CultureSystem.IsChild(world, npc);
                var caregivers = child ? CultureSystem.CaregiversOf(world, npc).ToList() : [];
                HashSet<int>? friends = null;
                foreach (var people in ledger.Cultures)
                {
                    if (people.Id == npc.Culture.Id) continue;
                    double value;
                    if (caregivers.Count > 0)
                    {
                        // quem cria e é daquele povo gosta dele
                        double home = caregivers.Average(c => c.Culture.Id == people.Id ? 1 : Now(c, people));
                        value = had.TryGetValue((npc.Id.Value, people.Id), out double own) ? own + rules.UpbringingPerYear * (home - own) : home;
                    }
                    else value = Now(npc, people);
                    friends ??= FriendsOf(world, culture, npc);
                    if (friends.Contains(people.Id)) value += rules.FriendPerYear * (1 - value);
                    value += rules.NeighbourPerYear * count.GetValueOrDefault(people.Id) / here.Count * (1 - value);
                    value -= rules.CrimeDrop * blamed.GetValueOrDefault((npc.Id.Value, people.Id));
                    int kept = (int)Math.Round(Math.Clamp(value, -1, 1) * Full);
                    next.Add(new PeopleOpinion(npc.Id.Value, people.Id, kept));
                }
            }
        }
        next.Sort(static (a, b) => a.Npc != b.Npc ? a.Npc.CompareTo(b.Npc) : a.People.CompareTo(b.People));
        ledger.Opinions = next.Count == 0 ? null : next;
        ledger.OpinionIndex = null;
    }

    /// <summary>Os povos de quem ele é amigo ou cônjuge.</summary>
    private static HashSet<int> FriendsOf(WorldState world, CultureRules rules, Npc npc)
    {
        var peoples = new HashSet<int>();
        if (npc.Spouse is { } spouse && world.FindNpc(spouse) is { IsAlive: true } partner) peoples.Add(partner.Culture.Id);
        if (world.RelationshipsFrom(npc.Id) is not { } ties) return peoples;
        var targets = world.RelationshipTargetsOf(npc.Id);
        for (int i = 0; i < ties.Count; i++)
            if (ties[i].Affection >= rules.PeerMinAffection && world.FindNpc(targets[i]) is { IsAlive: true } friend) peoples.Add(friend.Culture.Id);
        return peoples;
    }
}
