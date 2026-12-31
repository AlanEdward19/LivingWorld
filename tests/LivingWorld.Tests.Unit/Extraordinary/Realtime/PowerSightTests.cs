using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Snapshot;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#825: quem enxerga o poder, por dado: ver através de parede, o alcance da vista, a testemunha do golpe de poder e o prazo da defesa.</summary>
public class PowerSightTests
{
    private static readonly string Glow = Power("lume", "\"energy.restore:5\"", extra: "\"Energy\": { \"Max\": 50, \"Start\": 0.5 }, \"Manifestations\": [\"brilho\"]");
    private static readonly string Fear = "\"CulturalResponses\": ["
        + string.Join(", ", Enumerable.Range(0, 6).Select(c => $$"""{ "CultureId": {{c}}, "Manifestation": "brilho", "Response": "costume", "Reaction": "fear:80" }""")) + "]";

    private static string Eye(int meters) => Power("olho", $"\"perception.see-through:{meters}\"", mode: "Passive");

    /// <summary>Uma pessoa de outra casa, acordada, a <paramref name="cells"/> células de quem usa o poder, com todo o resto da vila dormindo.</summary>
    private static Npc Alone(PowerArena a, int cells)
    {
        long now = a.World.CurrentDate.TotalMilliseconds;
        foreach (var n in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id)) n.SetCurrentActionAtMs(ActionType.Sleep, now);
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        Place(a.World, a.Other, new CellCoord(at.X + cells, at.Y));
        a.Other.SetCurrentActionAtMs(ActionType.Idle, now);
        return a.Other;
    }

    /// <summary>O observador dentro de uma casa e quem usa o poder na rua, à porta dela.</summary>
    private static (PowerArena A, Npc Observer) BehindTheWall(string eye, bool sighted)
    {
        var a = Of(3, Glow + ", " + eye, "lume", block: Fear);
        var observer = Alone(a, 2);
        var door = PlayerGround.DoorOf(a.World.Buildings.First(b => b.Position is not null && b.UnderWork is null))!.Value;
        Place(a.World, a.Hero, door.Doorstep);
        Place(a.World, observer, door.Door);
        Assert.NotNull(PlayerGround.InsideBuilding(a.World, observer));
        Assert.Null(PlayerGround.InsideBuilding(a.World, a.Hero));
        if (sighted) Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, observer.Id, "olho").IsSuccess);
        return (a, observer);
    }

    [Theory]
    [InlineData(20, true, true)]
    [InlineData(20, false, false)] // sem o poder, a parede esconde
    [InlineData(1, true, false)] // o poder não alcança
    public void Who_sees_through_walls_reacts_to_what_happens_behind_them(int meters, bool sighted, bool sees)
    {
        var (a, observer) = BehindTheWall(Eye(meters), sighted);
        Assert.Equal(sees, PowerWitness.Sees(a.World, observer, a.Hero));
        Assert.Equal(sees, PowerWitness.AnyoneSees(a.World, a.Hero)); // é olhar de que o portador se esconde
        Assert.True(a.Service.UsePower(a.World, "alan", "lume", null, null, null).Value!.Applied);
        Assert.Equal(sees, observer.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.SawPower && m.Other == a.Hero.Id.Value) == true);
    }

    [Fact]
    public void Who_sleeps_or_is_weakened_sees_nothing_through_the_wall()
    {
        var (a, observer) = BehindTheWall(Eye(20), sighted: true);
        var carrier = a.World.CarrierOf(observer.Id)!;
        a.World.UpsertExtraordinaryCarrier(carrier with { Runtime = new() { WeakenedBy = "pedra" } });
        Assert.False(PowerWitness.Sees(a.World, observer, a.Hero));
        a.World.UpsertExtraordinaryCarrier(carrier);
        Assert.True(PowerWitness.Sees(a.World, observer, a.Hero));
        observer.SetCurrentActionAtMs(ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds);
        Assert.False(PowerWitness.Sees(a.World, observer, a.Hero));
    }

    [Theory]
    [InlineData("", 20, true)]
    [InlineData("", 21, false)]
    [InlineData("\"Conduct\": { \"SightM\": 10000 }", 21, true)]
    [InlineData("\"Conduct\": { \"SightM\": 1 }", 20, false)]
    [InlineData("\"Conduct\": {}", 21, false)] // campo ausente: o de sempre
    public void How_far_people_see_comes_from_the_data(string block, int cells, bool sees)
    {
        var a = Of(3, Glow, "lume", block: block);
        Assert.Equal(sees, PowerWitness.Sees(a.World, Alone(a, cells), a.Hero));
    }

    [Theory]
    [InlineData("", 59_000, true)]
    [InlineData("", 61_000, false)]
    [InlineData("\"Conduct\": { \"DefenseSeconds\": 5 }", 6_000, false)]
    [InlineData("\"Conduct\": { \"DefenseSeconds\": 300 }", 299_000, true)]
    public void How_long_hitting_back_is_defense_comes_from_the_data(string block, int laterMs, bool defending)
    {
        var a = Of(3, Glow, "lume", block: block);
        long now = a.World.CurrentDate.TotalMilliseconds;
        Assert.False(PowerCombat.NoteAttack(a.World, a.Other, a.Hero, now));
        Assert.Equal(defending, PowerCombat.NoteAttack(a.World, a.Hero, a.Other, now + laterMs));
    }

    /// <summary>Oito pessoas veem de longe um tiro na rua: com o dado, o caso tem testemunha; sem ele, só quem está na célula conta. O soco não muda.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_sees_the_attacker_from_afar_is_a_witness_when_the_data_says_so(bool on)
    {
        var a = Of(3, Power("raio", "\"combat.beam:luz:40:20\""), "raio", apart: 6, block: on ? "\"Conduct\": { \"SeenStrikes\": true }" : "");
        Alone(a, 6);
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        var crowd = a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id).Take(8).ToList();
        foreach (var n in crowd)
        {
            Place(a.World, n, new CellCoord(at.X + 1, at.Y)); // ao lado do autor, longe da célula da vítima
            n.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
        }
        var where = a.Other.CurrentLocation;
        Assert.Equal(on, crowd.TrueForAll(PowerWitness.Of(a.World, a.Hero, where, PowerCombat.Motive).Contains));
        Assert.DoesNotContain(crowd[0], PowerWitness.Of(a.World, a.Hero, where, "briga"));

        Assert.True(a.Service.UsePower(a.World, "alan", "raio", a.Other.Id.Value, null, null).Value!.Applied);
        a.Fast(200);
        var assault = Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.Assault && e.Payload.StartsWith($"{a.Hero.Id.Value}|{a.Other.Id.Value}|poder|", StringComparison.Ordinal));
        Assert.Equal(on, int.Parse(assault.Payload.Split('|')[5], System.Globalization.CultureInfo.InvariantCulture) > 0);
    }

    /// <summary>A procura por perto acha as mesmas pessoas que a varredura de todos os vivos: na rua, viajando e dentro dos prédios, ao longo do dia.</summary>
    [Fact]
    public void The_witnesses_found_nearby_are_the_ones_a_scan_of_everyone_finds()
    {
        var a = Of(3, Glow, "lume", player: false, block: "\"Conduct\": { \"SeenStrikes\": true }");
        const int Minute = 60_000;
        Assert.True(a.Service.SetTickDelta(a.World, "admin", Minute).IsSuccess);
        int found = 0, inside = 0, travelling = 0;
        for (int round = 0; round < 24 * 6; round++)
        {
            for (int i = 0; i < 10; i++) a.Clock.Tick(a.World, Minute);
            foreach (var author in a.World.Npcs.Where(n => n.IsAlive))
            {
                var here = a.World.AliveNpcIndex.At(author.CurrentLocation).Where(n => n.Id != author.Id);
                bool Stranger(Npc n) => n.Household is null || n.Household != author.Household;
                var scan = a.World.Npcs.Where(n => PowerWitness.Sees(a.World, n, author)).Union(here.Where(Stranger)).OrderBy(n => n.Id.Value).ToList();
                Assert.Equal(scan, PowerWitness.Of(a.World, author, author.CurrentLocation, PowerCombat.Motive).Where(Stranger));
                found += scan.Count;
                inside += scan.Count(n => n.Interior is not null);
                travelling += scan.Count(n => PlayerGround.PoseOf(a.World, n) != n.CurrentLocation && n.Interior is null);
            }
        }
        Assert.True(found > 100 && inside > 0 && travelling > 0, $"{found} {inside} {travelling}");
    }

    [Theory]
    [InlineData("\"SightM\": 0", "SightM")]
    [InlineData("\"DefenseSeconds\": -1", "DefenseSeconds")]
    [InlineData("\"SeenStrikes\": 1", "SeenStrikes")]
    [InlineData("\"Vista\": 1", "Vista")]
    public void A_bad_conduct_block_is_refused_citing_the_field(string field, string cited) =>
        Assert.Contains("Extraordinary.Conduct." + cited, LoadError(Glow, "\"Conduct\": { " + field + " }"));

    [Fact]
    public void The_block_is_saved_with_the_world_and_absent_it_leaves_no_trace()
    {
        Assert.DoesNotContain("\"Conduct\"", WorldSnapshot.Serialize(Of(3, Glow, "lume").World), StringComparison.Ordinal);
        var a = Of(3, Glow, "lume", block: "\"Conduct\": { \"SightM\": 90, \"DefenseSeconds\": 5, \"SeenStrikes\": true }");
        foreach (var world in new[] { WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World)), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _)) })
        {
            Assert.Equal(a.World.Extraordinary.Conduct, world.Extraordinary.Conduct);
            Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(world));
        }
    }
}
