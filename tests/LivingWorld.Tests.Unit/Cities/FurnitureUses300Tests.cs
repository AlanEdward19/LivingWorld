using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Simulation.Objects;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#300: todo uso de todo móvel da casa do casal acontece em 14 dias, ou o dado diz por que é raro (<see cref="ObjectUseDef.Rare"/>); o móvel que a
/// mobília de partida deixa de fora e que o lazer do plano usaria (a banheira) tem o motivo no cenário (<c>FurnishingsLeftOut</c>).</summary>
public class FurnitureUses300Tests(ITestOutputHelper output)
{
    /// <summary>Os usos (objeto, uso) que aconteceram na casa do casal: o corpo começou o uso numa peça da casa, dormiu na casa (o uso que delega a dormir)
    /// ou a luz da peça mudou de estado (o uso que liga ou desliga). Devolve também os objetos da casa no fim (a compra entra).</summary>
    internal static (HashSet<(string Object, string Use)> Used, HashSet<string> Pieces, ObjectCatalog Catalog) Watch(ulong seed, int days, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var world = run.World;
        var catalog = world.ObjectCatalog!;
        var home = HomeLife.HomeOf(world, run.Marina)!;
        var used = new HashSet<(string, string)>();
        var lights = new Dictionary<int, bool>();
        var seen = new HashSet<(long, long)>();
        Live(run, days, w =>
        {
            var now = HomeFurniture.Of(home, catalog);
            foreach (var npc in w.Npcs)
            {
                if (!npc.IsAlive) continue;
                if (npc.BodyTask is { Action: ObjectUsage.Action, Doing: true, Use: { } use } t && t.Building == home.Id.Value && t.Piece >= 0 && t.Piece < now.Count && seen.Add((npc.Id.Value, t.StartedAtMs)))
                    used.Add((now[t.Piece].Id, use));
                if (npc.CurrentAction == ActionType.Sleep && npc.Household == run.Marina.Household && CriticalNeeds.AtHomeNow(w, npc))
                    foreach (var p in now)
                        foreach (var u in catalog.Find(p.Id)?.Uses ?? [])
                            if (u.Action == (int)ActionType.Sleep) used.Add((p.Id, u.Id));
            }

            for (int i = 0; i < now.Count; i++)
            {
                bool on = w.Lights?.On.Any(l => l.Building == home.Id.Value && l.Piece == i) == true;
                if (lights.TryGetValue(i, out bool was) && was != on)
                    foreach (var u in catalog.Find(now[i].Id)?.Uses ?? [])
                        if (u.Toggle == (on ? ObjectToggles.LightOn : ObjectToggles.LightOff)) used.Add((now[i].Id, u.Id));
                lights[i] = on;
            }
        });
        var pieces = HomeFurniture.Of(home, catalog).Where(p => p.Spot is not null).Select(p => p.Id).ToHashSet(); // a mobília do fim (a peça vendida fica na lista sem lugar): a compra entra; a peça trocada (a cama pela de luxo) saiu e a nova responde pelos usos dela
        return (used, pieces, catalog);
    }

    /// <summary>Os usos de toda peça da casa que nem aconteceram nem têm motivo no dado.</summary>
    internal static List<string> Missing(HashSet<(string Object, string Use)> used, HashSet<string> pieces, ObjectCatalog catalog) =>
        [.. pieces.SelectMany(id => (catalog.Find(id)?.Uses ?? []).Select(u => (id, u))).Where(x => !used.Contains((x.id, x.u.Id)) && x.u.Rare is null).Select(x => $"{x.id}.{x.u.Id}")];

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    public void Every_use_of_every_piece_of_the_couple_house_happens_in_14_days_or_the_data_says_why_it_is_rare(ulong seed)
    {
        var (used, pieces, catalog) = Watch(seed, 14);
        output.WriteLine($"{seed} peças: {string.Join(", ", pieces)}");
        output.WriteLine($"{seed}: {string.Join(", ", used.OrderBy(u => u.Object).Select(u => $"{u.Object}.{u.Use}"))}");
        Assert.Empty(Missing(used, pieces, catalog));
        // o motivo é para o raro de verdade: nenhum uso com motivo é dos que a casa usa todo dia. #369: o carinho na cama é proposto na hora de deitar (initiative.bedtime), não sorteado contra a
        // conversa: acontece na maioria das noites (BedCuddle369Tests), e o "cuddle-left" daqui não depende mais de a semente cair numa das janelas raras de antes (3 em 14 noites)
        foreach (var use in new[] { "sleep", "together-left", "cuddle-left", "dishes", "off" })
        {
            Assert.Contains(used, u => u.Use == use);
            Assert.All(catalog.Objects.SelectMany(o => o.Uses ?? []).Where(u => u.Id == use), u => Assert.Null(u.Rare));
        }
    }

    [Fact]
    public void Without_the_invite_in_the_tv_pastime_watching_tv_together_never_happens_and_the_check_catches_it()
    {
        var (used, pieces, catalog) = Watch(275UL, 14, root =>
        {
            var plan = root["DayPlan"]?.DeepClone() ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
            var items = plan["pastimes"]!["items"]!.AsArray();
            foreach (var item in items) item!.AsObject().Remove("invite");
            root["DayPlan"] = plan;
            // o outro caminho até a TV a dois é a iniciativa social (diversão abaixo do limite): sem os dois, ninguém chama o outro para o sofá
            var social = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.DeepClone();
            foreach (var i in social["interactions"]!.AsArray().Where(i => i!["id"]!.ToString() == "tv-together")) i!.AsObject().Remove("initiative");
            root["Social"] = social;
        });
        Assert.Contains("sofa.together-left", Missing(used, pieces, catalog));
    }

    [Fact]
    public void Every_leisure_use_of_the_plan_is_in_the_house_or_the_scenario_says_why_the_piece_is_left_out()
    {
        var run = Couple(body: false, 7, 275UL);
        var catalog = run.World.ObjectCatalog!;
        var home = HomeLife.HomeOf(run.World, run.Marina)!;
        var pieces = HomeFurniture.Of(home, catalog).Where(p => p.Spot is not null).Select(p => p.Id).ToHashSet();
        var leftOut = catalog.LeftOut!["-1"];
        foreach (var item in HomePlan.Of(run.World)!.Pastimes!.Items.Where(i => i.Kind == "use"))
        {
            var owners = catalog.Objects.Where(o => o.Uses?.Any(u => u.Id == item.Use) == true).Select(o => o.Id).ToList();
            Assert.True(owners.Any(pieces.Contains) || owners.Any(leftOut.ContainsKey), $"o lazer '{item.Id}' usa '{item.Use}', que a casa não tem e o cenário não explica");
        }

        Assert.DoesNotContain("bathtub", pieces);
        Assert.False(string.IsNullOrWhiteSpace(leftOut["bathtub"]));
    }
}
