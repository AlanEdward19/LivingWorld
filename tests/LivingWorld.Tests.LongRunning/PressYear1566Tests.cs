using System.Diagnostics;
using System.Text.Json.Nodes;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Press;
using LivingWorld.Simulation.Scenarios;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning;

/// <summary>#1566: o jornal vivendo sozinho: quantas matérias por mês, de que assunto e como saem. A noite roda um mês; o ano inteiro se pede com
/// <c>LW_PRESS_MONTHS=12</c>, outro mundo com <c>LW_PRESS_WORLD</c>, outra semente com <c>LW_PRESS_SEED</c>, e <c>LW_PRESS_OFF=1</c> mede sem o bloco.</summary>
[Trait("Category", "Heavy")]
public class PressYear1566Tests(ITestOutputHelper output)
{
    private static string Env(string name, string otherwise) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } said ? said : otherwise;

    [Fact]
    public void The_newspaper_comes_out_by_itself()
    {
        string period = Env("LW_PRESS_WORLD", "campina-do-poente");
        int months = int.Parse(Env("LW_PRESS_MONTHS", "1")), seed = int.Parse(Env("LW_PRESS_SEED", "694"));
        bool off = Env("LW_PRESS_OFF", "") == "1";
        string root = Scenarios();
        var scenario = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "periods", $"{period}.json")))!.AsObject();
        var packs = (scenario["Packs"] as JsonArray ?? []).Select(p => WorldPack.Parse(File.ReadAllText(Path.Combine(root, "packs", p!.GetValue<string>(), "pack.json"))).Value!).ToList();
        scenario.Remove("Packs");
        scenario["Seed"] = seed;
        if (off) scenario.Remove("Press");
        string json = scenario.ToJsonString();
        if (packs.Count > 0)
        {
            var merged = WorldPackMerger.Apply(json, packs);
            Assert.True(merged.IsSuccess, merged.Error);
            json = merged.Value!.Json;
        }
        var places = new Dictionary<int, string>();
        foreach (var place in JsonNode.Parse(json)!["Descriptors"]?["LocationType"] as JsonArray ?? []) places[(int)place!["Id"]!] = (string)place["Name"]!;
        var loaded = ScenarioLoaderV2.LoadWorld(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, first) = loaded.Value;
        var tally = new Tally();
        var (year, papers) = (new SortedDictionary<string, int>(StringComparer.Ordinal), new SortedDictionary<string, int>(StringComparer.Ordinal));
        var named = new SortedSet<string>(StringComparer.Ordinal);
        var clock = new WorldClock(first.Systems, first.MaxIterationsPerTick, tally);
        var lines = new List<string>();
        int written = 0;
        void Save() // o ano leva horas: cada mês fica gravado quando acaba
        {
            if (Env("LW_PRESS_OUT", "") is { Length: > 0 } path) File.AppendAllLines(path, lines.Skip(written));
            written = lines.Count;
        }

        var seen = new HashSet<long>();
        var (fell, held) = (new HashSet<long>(), new HashSet<long>()); // cada queda de avião é uma pista só, qualquer que seja o número de matérias
        var watch = Stopwatch.StartNew();
        long npcTicks = 0, bytes = GC.GetTotalAllocatedBytes();
        for (int month = 1; month <= months; month++)
        {
            var topics = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var covers = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var texts = new List<string>();
            int editions = 0;
            for (int hour = 0; hour < world.Calendar.HoursPerMonth; hour++)
            {
                clock.Tick(world);
                npcTicks += world.AliveNpcIndex.Alive.Count;
                if (world.Press is null || hour % 24 != 23) continue;
                foreach (var lead in world.Press.Leads) if (lead.Topic == "plane-crash") fell.Add(lead.Id); else if (lead.Topic == "rescue-plane") held.Add(lead.Id);
                foreach (var desk in world.Press.Desks)
                    foreach (var edition in desk.Editions)
                    {
                        bool fresh = false;
                        for (int i = 0; i < edition.Articles.Count; i++)
                        {
                            var a = edition.Articles[i];
                            if (!seen.Add(a.Id)) continue;
                            fresh = true;
                            year[a.Topic] = year.GetValueOrDefault(a.Topic) + 1;
                            if (a is { Topic: "identity", Who: not null })
                            {
                                named.Add(a.Who);
                                texts.Insert(0, $"  quem entregou {a.Who} ao jornal {desk.Outlet}: {Trail(world, desk.Outlet, a)}");
                            }
                            topics[a.Topic] = topics.GetValueOrDefault(a.Topic) + 1;
                            if (i == 0) covers[a.Topic] = covers.GetValueOrDefault(a.Topic) + 1;
                            var outlet = world.PressRules!.Outlets.First(o => o.Id == desk.Outlet);
                            var (title, body) = PressWriter.Of(world, outlet, a, places.GetValueOrDefault);
                            if (a.Actor >= 0 || texts.Count < 6) texts.Add($"  [{outlet.Name} nº {edition.No}{(i == 0 ? ", capa" : "")}] {title.Pt} | {body.Pt} || {title.En} | {body.En}");
                        }
                        if (!fresh) continue;
                        editions++;
                        papers[desk.Outlet] = papers.GetValueOrDefault(desk.Outlet) + 1;
                    }
            }
            lines.Add($"{period} semente {seed} mês {month}: {editions} edições, {topics.Values.Sum()} matérias [{string.Join(", ", topics.Select(t => $"{t.Key} {t.Value}"))}]; capas [{string.Join(", ", covers.Select(t => $"{t.Key} {t.Value}"))}]; decisões {world.Press?.Deals.Count}; identidades até aqui {named.Count} [{string.Join(", ", named)}]");
            lines.AddRange(texts.Take(14));
            Save();
        }
        lines.Add($"  ao todo: {year.Count} assuntos [{string.Join(", ", year.OrderByDescending(t => t.Value).Select(t => $"{t.Key} {t.Value}"))}]; edições por jornal [{string.Join(", ", papers.Select(t => $"{t.Key} {t.Value}"))}]; identidades reveladas {named.Count} [{string.Join(", ", named)}]");
        lines.Add($"  aviões: {fell.Count} caíram, {held.Count} foram segurados no ar");
        lines.Add($"  fatos do mundo: {string.Join(", ", tally.Kinds.OrderByDescending(k => k.Value).Take(60).Select(k => $"{k.Key} {k.Value}"))}");
        lines.Add($"{period} semente {seed}{(off ? " sem jornal" : "")}: {watch.Elapsed.TotalMilliseconds * 1000 / npcTicks:0.000} us e {(GC.GetTotalAllocatedBytes() - bytes) / (double)npcTicks:0} bytes por NPC-tick, {world.AliveNpcIndex.Alive.Count} vivos");
        foreach (string line in lines) output.WriteLine(line);
        Save();
        if (!off) Assert.NotEmpty(seen);
    }

    /// <summary>De onde veio o nome: as fontes do jornal, os dias de apuração e quem já sabia.</summary>
    private static string Trail(WorldState world, string outlet, PressArticle a)
    {
        string Name(long id) => world.FindNpc(new NpcId(id)) is { } n ? $"{n.Name} ({(n.Household == world.FindNpc(new NpcId(a.Actor))?.Household ? "da casa" : n.Employer == world.FindNpc(new NpcId(a.Actor))?.Employer ? "do trabalho" : "de fora")})" : $"{id}";
        var probe = world.Press!.ProbeOf(outlet, a.Actor);
        var knowers = world.DoubleLifeOf(a.Actor)?.Knowers ?? [];
        return $"fontes [{string.Join(", ", (probe?.Sources ?? []).Select(Name))}], {probe?.Days} dias, {probe?.Asked.Count} ouvidos, repórter {Name(a.Reporter)}; sabiam [{string.Join(", ", knowers.Where(k => k.Percent >= 100).Select(k => $"{Name(k.Npc)} no dia {k.Day}{(k.From is { } from ? $" por {Name(from)}" : "")}"))}]";
    }

    private sealed class Tally : IWorldEventSink
    {
        public Dictionary<WorldEventKind, int> Kinds { get; } = [];

        public void Record(WorldEvent evt) => Kinds[evt.Kind] = Kinds.GetValueOrDefault(evt.Kind) + 1;
    }

    private static string Scenarios()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "scenarios");
    }
}
