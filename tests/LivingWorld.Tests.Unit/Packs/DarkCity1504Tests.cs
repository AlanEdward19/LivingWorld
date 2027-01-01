using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1504: a cidade do vigilante e a cidade irmã dela: o que o dado das duas pede ao motor.</summary>
public class DarkCity1504Tests(DarkCity1504Tests.Seen seen) : IClassFixture<DarkCity1504Tests.Seen>
{
    public sealed class Seen
    {
        internal WorldState World { get; } = PackFixtures.World(PackFixtures.Edit(PackFixtures.Read("periods", "campina-do-poente.json"), root => root.Remove(PeriodPacks.Key))).World;
    }

    private Npc Who(string name) => seen.World.Npcs.Single(n => n.Name == name);

    [Fact]
    public void One_drives_from_any_hero_city_to_the_dark_one_and_to_its_sister()
    {
        var world = seen.World;
        var streets = world.Map.Settlements.SelectMany(s => s.Streets).ToHashSet();
        var reached = new HashSet<CellCoord> { streets.First() };
        var next = new Queue<CellCoord>(reached);
        while (next.TryDequeue(out var at))
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (new CellCoord(at.X + dx, at.Y + dy) is var near && streets.Contains(near) && reached.Add(near)) next.Enqueue(near);
        foreach (string name in new[] { "Megalópolis", "Centrolândia", "Goteira City", "Blefaven" })
        {
            var city = world.ActiveCities().Single(c => c.Name == name);
            Assert.Contains(reached, c => Math.Abs(c.X - city.Location.X) <= 12 && Math.Abs(c.Y - city.Location.Y) <= 12);
        }
    }

    /// <summary>As famílias do crime são patrões: o chefe é dono da fachada, e quem trabalha nela recebe dele.</summary>
    [Fact]
    public void The_crime_families_own_their_fronts_and_give_jobs()
    {
        var world = seen.World;
        foreach (var (boss, kinds) in new[] { ("Carmino Falcão", new[] { 208, 212 }), ("Salvador Maronita", [211]), ("Osvaldo Copa-Pote", [209, 210]), ("Rolando Demonte", [224]) })
        {
            var who = Who(boss);
            Assert.Contains(world.Organizations!.Of(who.Id.Value), o => o.CurrentLeader == who.Id.Value && o.Treasury.Amount > 0);
            foreach (int kind in kinds)
            {
                var front = world.Workplaces.Single(w => w.LocationType.Id == kind);
                Assert.Equal(who.Id, front.Owner);
                Assert.Contains(world.Npcs, n => world.Careers!.JobOf(n.Id.Value)?.Employer == front.Id.Value);
            }
        }
    }

    [Fact]
    public void The_young_helpers_live_with_who_raises_them_and_only_go_to_school()
    {
        var tito = Who("Tito Dracco");
        Assert.InRange(tito.AgeYears(seen.World.CurrentDate), 13, 17);
        Assert.Equal(Who("Breno Uéine").Household, tito.Household);
        Assert.Null(seen.World.Careers?.JobOf(tito.Id.Value));
        Assert.True(Who("Ricardo Graúna").AgeYears(seen.World.CurrentDate) >= 18 && Who("Bárbara Jordão").AgeYears(seen.World.CurrentDate) >= 18);
    }

    /// <summary>O pacote e o jogo traduzem cada um os seus textos: o que está nos dois tem o mesmo nome em inglês.</summary>
    [Fact]
    public void In_english_everyone_has_a_single_name()
    {
        var game = JsonNode.Parse(PackFixtures.Read("..", "client", "godot", "lang", "en_US", "worlds.json"))!.AsObject();
        var pack = JsonNode.Parse(PackFixtures.Read("packs", "noite-de-goteira", "pack.json"))!;
        var both = pack["texts"]!["en_US"]!.AsArray().Select(p => (Text: p![0]!.GetValue<string>(), English: p[1]!.GetValue<string>())).Where(p => game.ContainsKey(p.Text)).ToList();
        Assert.NotEmpty(both);
        Assert.All(both, p => Assert.Equal(game[p.Text]!.GetValue<string>(), p.English));
    }
}
