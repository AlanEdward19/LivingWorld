using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Simulation.Favors;

/// <summary>Um capítulo de "Minha história": <c>Id</c> do dado, o título e as frases.</summary>
public sealed record StoryChapter(string Id, string Title, IReadOnlyList<string> Lines);

/// <summary>#1444: a história de quem o jogador conduz, lida do passado e da situação que o motor guarda: família, perda, segredo, rival e origem do poder. Nenhum capítulo é
/// escrito à mão: sem o fato, não há capítulo. As palavras são do dado (<c>scenarios/catalog/life-story.json</c>); só lê, e só sob pedido.</summary>
public static class LifeStory
{
    private sealed record Words(IReadOnlyDictionary<string, string> Chapters, IReadOnlyDictionary<string, string> Texts, IReadOnlyDictionary<string, string> Deeds, IReadOnlyDictionary<string, string> Motives);

    private static readonly Lazy<Words> Data = new(() => (HomeLifeLoader.Embedded("life-story")?["LifeStory"] as JsonObject).Deserialize<Words>()
        ?? throw new InvalidOperationException("catálogo life-story ausente"));

    public static IReadOnlyList<StoryChapter> Of(WorldState world, Npc npc)
    {
        var story = new List<StoryChapter>();
        void Add(string id, List<string> lines) { if (lines.Count > 0) story.Add(new StoryChapter(id, Data.Value.Chapters[id], lines)); }
        Add("family", Family(world, npc));
        Add("loss", Loss(world, npc));
        Add("secret", Secrets(world, npc));
        Add("rival", Rivals(world, npc));
        Add("power", Powers(world, npc));
        return story;
    }

    private static string Say(string id, params (string Key, string Value)[] with)
    {
        string text = Data.Value.Texts[id];
        foreach (var (key, value) in with) text = text.Replace("{" + key + "}", value);
        return text;
    }

    private static string NameOf(WorldState world, Npc npc, Npc other) => PossessorLore.NameFor(world, npc, other);

    private static List<string> Family(WorldState world, Npc npc)
    {
        var lines = new List<string>();
        var parents = new[] { npc.MotherId, Fatherhood.Lawful(world, npc) }.OfType<NpcId>().Select(world.FindNpc).OfType<Npc>().ToList();
        if (parents.Count == 0) lines.Add(Say("noParents"));
        else
        {
            var gone = parents.Where(p => !p.IsAlive && !FavorBook.Unheard(world, p.Id.Value, npc)).ToList();
            string line = Say("parents", ("child", Gendered.Pick("filho", "filha", npc.Sex)), ("names", string.Join(" e ", parents.Select(p => NameOf(world, npc, p)))));
            if (gone.Count == 2) line += " " + Say("parentsDead");
            else if (gone.Count == 1) line += " " + Say("parentDead", ("names", NameOf(world, npc, gone[0])));
            lines.Add(line);
        }
        long? Unheard(LifeEventKind kind) => world.DeathNews?.Entries.Find(e => e.Waiting.Exists(w => w.Id == npc.Id.Value && w.Kind == kind))?.Dead; // morreu longe, e ele ainda não sabe
        var wed = npc.Spouse is { } s && world.FindNpc(s) is { IsAlive: true } living ? living : Unheard(LifeEventKind.SpouseDied) is { } far ? world.FindNpc(new NpcId(far)) : null;
        if (wed is { } spouse) lines.Add(Say("spouse", ("names", NameOf(world, npc, spouse))));
        int children = world.AliveNpcIndex.Alive.Count(n => n.MotherId == npc.Id || Fatherhood.Lawful(world, n) == npc.Id)
            + (world.DeathNews?.Entries.Count(e => e.Waiting.Exists(w => w.Id == npc.Id.Value && w.Kind == LifeEventKind.ChildDied)) ?? 0);
        if (children > 0) lines.Add(Say("children", ("count", children == 1 ? "um" : children.ToString(CultureInfo.InvariantCulture)), ("children", children == 1 ? "filho ou filha" : "filhos")));
        return lines;
    }

    private static List<string> Loss(WorldState world, Npc npc)
    {
        var dead = (npc.Psyche?.Memories ?? [])
            .Where(m => m.Kind is LifeEventKind.ChildDied or LifeEventKind.SpouseDied or LifeEventKind.ParentDied or LifeEventKind.SiblingDied or LifeEventKind.FriendDied)
            .OrderByDescending(m => m.Salience).ThenBy(m => m.Other).Select(m => m.Other).Distinct().Select(id => world.FindNpc(new NpcId(id))).OfType<Npc>().ToList();
        if (dead.Count == 0) return [];
        string name = NameOf(world, npc, dead[0]);
        return dead.Count == 1 ? [Say("loss", ("names", name))]
            : [Say("loss", ("names", name)), Say("lossMany", ("names", name), ("count", dead.Count == 2 ? "uma pessoa" : $"{dead.Count - 1} pessoas"))];
    }

    private static List<string> Secrets(WorldState world, Npc npc)
    {
        var lines = new List<string>();
        if (npc.Union?.AffairWith is { } lover && world.FindNpc(new NpcId(lover)) is { IsAlive: true } other && npc.AgeYears(world.CurrentDate) >= 18 && other.AgeYears(world.CurrentDate) >= 18)
            lines.Add(Say("affair", ("names", NameOf(world, npc, other))));
        if (world.Crime is { } crime)
            lines.AddRange(crime.Cases.Where(c => c.Offender == npc.Id.Value && c.Accused != c.Offender && !c.Caught && Data.Value.Deeds.ContainsKey(c.Kind.ToString()))
                .Select(c => c.Kind).Distinct().Select(k => Say("crime", ("deed", Data.Value.Deeds[k.ToString()]))));
        return lines;
    }

    private static List<string> Rivals(WorldState world, Npc npc)
    {
        if (!world.CrimeOn) return [];
        long now = world.CurrentDate.TotalHours;
        return [.. world.Crime!.Grudges.Where(g => g.Holder == npc.Id.Value && Data.Value.Motives.ContainsKey(g.Motive))
            .Select(g => (Grudge: g, Heat: Violence.Intensity(world.CrimeRules!.Violence, g, now, world.Calendar.HoursPerDay), Who: world.FindNpc(new NpcId(g.Target))))
            .Where(g => g.Heat > 0 && g.Who is { IsAlive: true }).OrderByDescending(g => g.Heat).ThenBy(g => g.Grudge.Target).Take(3)
            .Select(g => Say("rival", ("names", NameOf(world, npc, g.Who!)), ("motive", Data.Value.Motives[g.Grudge.Motive])))];
    }

    private static List<string> Powers(WorldState world, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return [];
        var origins = new Dictionary<string, string>(StringComparer.Ordinal);
        if (NpcBiographyQuery.Timeline(world, npc.Id) is { IsSuccess: true } timeline)
            foreach (var fact in timeline.Value!.Where(f => f.Kind == WorldEventKind.ExtraordinaryAcquired))
                if (fact.Payload.Split('|') is [_, var power, var origin, ..]) origins[power] = origin;
        return [.. PowerEffects.Powers(world, carrier).Select(p => origins.TryGetValue(p.Id, out var from) && PowerCatalogData.Embedded.Origin(from) is { } origin
            ? Say("power", ("power", PowerLessons.NameOf(p)), ("origin", origin.Name.ToLowerInvariant()))
            : Say("powerPlain", ("power", PowerLessons.NameOf(p))))];
    }
}
