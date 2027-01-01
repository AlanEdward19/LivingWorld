using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: quem é do povo que estuda poder e o que cada um sabe.</summary>
internal static class StudyPeople
{
    internal const int Full = 1000;

    internal static PowerStudyRules? Rules(WorldState world) => world.Extraordinary is not { Enabled: true, Study: { } rules } ? null
        : world.PowerStudy is { Commons: { } commons } book && (commons.Founded is not null || commons.Fallen is not null) ? StudyFoundations.Effective(book, rules) : rules;

    internal static StudyPerson? Of(WorldState world, NpcId id) => world.PowerStudy?.People.GetValueOrDefault(id.Value);

    /// <summary>O livro deste mundo; nasce na primeira vez que alguém escreve nele.</summary>
    internal static StudyLedger Book(WorldState world)
    {
        if (world.PowerStudy is null) world.SetPowerStudy(new StudyLedger());
        return world.PowerStudy!;
    }

    /// <summary>A página dela no livro, para mudar.</summary>
    internal static StudyPerson Edit(WorldState world, NpcId id)
    {
        var book = Book(world);
        world.TouchPowerStudy();
        if (!book.People.TryGetValue(id.Value, out var person)) book.People[id.Value] = person = new StudyPerson { Id = id.Value };
        return person;
    }

    /// <summary>Quem o bloco diz que nasce com um poder, pelo nome (<see cref="StudyFolk.Born"/>). Falta alguém da lista neste mundo: ela não é dele, e ninguém recebe nada.</summary>
    internal static IEnumerable<(NpcId Id, IReadOnlyList<string> Powers)> Born(WorldState world)
    {
        if (world.Extraordinary is not { Enabled: true, Study.Folk.Born: { Count: > 0 } born }) return [];
        var byName = new Dictionary<string, NpcId>(StringComparer.Ordinal);
        foreach (var npc in world.Npcs) byName.TryAdd(npc.Name, npc.Id);
        if (born.Any(b => b.People.Any(name => !byName.ContainsKey(name)))) return [];
        return born.SelectMany(b => b.People.Select(name => (Id: byName[name], b.Power))).GroupBy(p => p.Id).OrderBy(g => g.Key.Value)
            .Select(g => (g.Key, (IReadOnlyList<string>)[.. g.Select(p => p.Power).Order(StringComparer.Ordinal)]));
    }

    /// <summary>É do povo: porta o poder que marca. Antes da primeira hora do mundo ninguém o recebeu ainda: vale quem o dado diz que nasce com ele.</summary>
    internal static bool Folk(WorldState world, PowerStudyRules rules, Npc npc) => Folk(world, rules, npc.Id);

    private static bool Folk(WorldState world, PowerStudyRules rules, NpcId id) =>
        Has(world, id, rules.Folk.Power) || world.PowerStudy is not { Started: true } && Born(world).Any(b => b.Id == id && b.Powers.Contains(rules.Folk.Power));

    /// <summary>Pode saber do segredo: é do povo ou mora com alguém que é.</summary>
    internal static bool Knows(WorldState world, PowerStudyRules rules, Npc npc)
    {
        if (Folk(world, rules, npc)) return true;
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return false;
        foreach (var member in home.Members)
            if (Folk(world, rules, member) && world.FindNpc(member) is { IsAlive: true }) return true;
        return false;
    }

    internal static bool Has(WorldState world, NpcId id, string power) => world.CarrierOf(id)?.PowerIds.Contains(power, StringComparer.Ordinal) == true;

    internal static int Skill(WorldState world, NpcId id, string what) => Of(world, id)?.Skill.GetValueOrDefault(what) ?? 0;

    /// <summary>Treinar rende menos a quem já sabe muito.</summary>
    internal static void Train(StudyPerson person, string what, double amount)
    {
        int had = person.Skill.GetValueOrDefault(what);
        if (amount <= 0 || had >= Full) return;
        person.Skill[what] = Math.Min(Full, had + Math.Max(1, (int)Math.Round(amount * (Full - had) / Full)));
    }

    /// <summary>Os vivos do povo, em ordem de id.</summary>
    internal static List<Npc> All(WorldState world, PowerStudyRules rules)
    {
        var all = new List<Npc>();
        foreach (var (state, npc) in world.LivingCarriers())
            if (npc.IsAlive && !npc.IsAway && state.PowerIds.Contains(rules.Folk.Power, StringComparer.Ordinal)) all.Add(npc);
        all.Sort(static (a, b) => a.Id.Value.CompareTo(b.Id.Value));
        return all;
    }
}
