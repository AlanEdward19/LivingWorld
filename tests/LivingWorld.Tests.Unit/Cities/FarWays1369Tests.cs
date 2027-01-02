using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1369: num mapa de quilômetros, a pé e de carro se acha o caminho de uma cidade à outra, e a estradinha da fazenda é de terra.</summary>
public sealed class FarWays1369Tests
{
    private const string Country = "campina-do-poente";

    private static (WorldState World, LivingWorld.Domain.Population.Npc Npc) OnFoot()
    {
        var world = CarBays1418Tests.World(Country);
        var npc = world.AliveNpcIndex.LivingIn(world.ActiveCities().First().Id).First(n => n.BodyTask is null);
        npc.ExitBuilding();
        return (world, npc);
    }

    private static List<CellCoord>? Way(WorldState world, LivingWorld.Domain.Population.Npc npc, CellCoord from, CellCoord to) =>
        PlayerWalk.Route(world, npc, 0, from, to, c => PlayerGround.At(world, c));

    [Fact]
    public void From_the_country_to_the_big_city_there_is_a_way_step_by_step_and_always_the_same()
    {
        var (world, npc) = OnFoot();
        var (from, to) = (new CellCoord(131, 45), new CellCoord(1634, 45));
        var way = Way(world, npc, from, to)!;
        Assert.Equal(to, way[^1]);
        var last = from;
        foreach (var cell in way)
        {
            Assert.Equal(1, Math.Max(Math.Abs(cell.X - last.X), Math.Abs(cell.Y - last.Y)));
            last = cell;
        }
        Assert.Equal(way, Way(world, npc, from, to));
    }

    /// <summary>#1505: de uma margem à outra vai-se pela ponte, e não por dentro do rio ao lado dela; quem já está na água sai, e o lugar que só se alcança molhado continua alcançável.</summary>
    [Fact]
    public void Across_the_river_one_takes_the_bridge()
    {
        var (world, npc) = OnFoot();
        bool Wet(CellCoord c) => world.Map.TryGetCell(c, out var ground) && ground.HasWater && world.Ground!.PavingAt(c.Y * world.Map.Width + c.X) == GroundSurface.None;
        int crossed = 0;
        for (int y = 30; y < world.Map.Height - 30; y++)
            for (int x = 30; x < world.Map.Width - 60; x++)
            {
                var a = new CellCoord(x, y);
                if (Wet(a) || !Wet(new(x + 1, y))) continue;
                int over = x + 1;
                while (over - x < 40 && Wet(new(over, y))) over++;
                var b = new CellCoord(over, y);
                // a ponte: oito células rio acima, a mesma travessia é toda seca, e a margem até ela também
                if (over - x is < 6 or >= 40 || PlayerGround.At(world, a) is not null || PlayerGround.At(world, b) is not null
                    || !Enumerable.Range(x - 2, over - x + 5).All(k => !Wet(new(k, y - 8)) && PlayerGround.At(world, new(k, y - 8)) is null)
                    || !Enumerable.Range(y - 8, 9).All(k => !Wet(new(x, k)) && !Wet(new(over, k)) && PlayerGround.At(world, new(x, k)) is null && PlayerGround.At(world, new(over, k)) is null)) continue;
                crossed++;
                Assert.DoesNotContain(Way(world, npc, a, b)!, Wet);
                var mid = new CellCoord((x + over) / 2, y);
                Assert.NotNull(Way(world, npc, mid, b));
                Assert.Equal(mid, Way(world, npc, a, mid)![^1]);
                x = over;
            }
        Assert.True(crossed > 0);
    }

    /// <summary>#1505: sem ponte por perto vai-se pela água, e procurar não sai caro: há um teto de chão olhado por passo do trajeto inteiro.</summary>
    [Fact]
    public void Across_the_water_with_no_bridge_the_search_has_a_ceiling()
    {
        var (world, npc) = OnFoot();
        bool Water(CellCoord c) => world.Map.TryGetCell(c, out var ground) && ground.HasWater;
        int walks = 0, most = 0;
        for (int y = 20; y < world.Map.Height - 20 && walks < 4; y += 15)
            for (int x = 100; x < world.Map.Width - 50 && walks < 4; x++)
            {
                var from = new CellCoord(x, y);
                if (Water(from) || !Water(new(x + 1, y))) continue;
                int over = x + 1;
                while (over < world.Map.Width - 1 && Water(new(over, y))) over++;
                var to = new CellCoord(over, y);
                if (over - x is < 4 or > 40 || PlayerGround.At(world, to) is not null || Way(world, npc, from, to) is not { } way || !way.Exists(Water)) continue;
                walks++;
                int looks = 0;
                foreach (var step in way.Prepend(from).SkipLast(1)) // como quem anda: a cada célula, a rota de novo
                    Assert.NotNull(PlayerWalk.Route(world, npc, 0, step, to, c => { looks++; return PlayerGround.At(world, c); }));
                most = Math.Max(most, looks / way.Count);
            }
        Assert.True(walks > 0);
        Assert.True(most < 4_000, $"{most} olhadas por passo");
    }

    [Fact]
    public void To_a_place_with_no_way_in_the_long_search_says_no()
    {
        var (world, npc) = OnFoot();
        var (from, to) = (new CellCoord(131, 45), new CellCoord(1634, 45));
        var ring = Enumerable.Range(-3, 7).SelectMany(x => Enumerable.Range(-3, 7).Select(y => (x, y))).Where(c => Math.Max(Math.Abs(c.x), Math.Abs(c.y)) == 3)
            .Select(c => new CellCoord(to.X + c.x, to.Y + c.y)).ToHashSet();
        foreach (var at in new[] { from, new CellCoord(1600, 45) })
            Assert.Null(PlayerWalk.Route(world, npc, 0, at, to, c => PlayerGround.At(world, c), ring));
        // com uma abertura só, ela é achada, de qualquer lado que se abra
        int gates = 0;
        foreach (var gate in ring.ToList())
        {
            ring.Remove(gate);
            bool open = Way(world, npc, gate, to) is not null && PlayerWalk.Route(world, npc, 0, new CellCoord(1600, 45), to, c => PlayerGround.At(world, c), ring) is not null; // de perto, a busca de sempre diz se dá para entrar por ela
            var way = PlayerWalk.Route(world, npc, 0, from, to, c => PlayerGround.At(world, c), ring);
            Assert.Equal(open, way is not null);
            if (open) Assert.Contains(gate, way!);
            if (open) gates++;
            ring.Add(gate);
        }
        Assert.True(gates > 4, $"{gates} aberturas");
    }

    /// <summary>Saber se o carro sai do mapa: descer pelas distâncias até a saída responde o mesmo que varrer o chão inteiro, também numa série de tentativas e sem saída nenhuma.</summary>
    [Theory]
    [InlineData("sandbox-casal")]
    [InlineData("altos-do-varal")]
    [InlineData("bairro-das-horas")]
    public void The_quick_answer_about_the_way_out_is_the_same_as_the_full_search(string id)
    {
        var world = CarBays1418Tests.World(id);
        var city = world.ActiveCities().First();
        var net = CityStreets.Of(world, city);
        var lot = CarBays.Of(world)!;
        var body = CarGround.BodyOf(world, null)!.Value;
        var ground = lot.FitOf(body).Ground;
        var exits = CarRoad.Exits(net, world.Map.Width, world.Map.Height);
        var inside = Enumerable.Range(0, world.Map.Width * world.Map.Height).Select(i => new CellCoord(i % world.Map.Width, i / world.Map.Width)).First(c => c.X > 3 && c.Y > 3 && !ground.Open(c.X, c.Y) && !ground.Open(c.X + 1, c.Y) && !ground.Open(c.X, c.Y + 1)); // ninguém estaciona dentro de um prédio
        int asked = 0;
        foreach (var ends in new[] { exits, [inside] })
        {
            var away = CarRoad.Away(world, ground, ends);
            foreach (var bays in DailyCar.InCity(world, city.Id).Select(c => lot.Of[c.Home]).Chunk(4))
            {
                var slow = bays.Select(b => CarRoad.Find(world, net, lot, body, b.At, b.Axis, ends, null, new HashSet<CellCoord>()) is not null).ToList();
                Assert.Equal(slow, bays.Select(b => CarRoad.Find(world, net, lot, body, b.At, b.Axis, ends, null, new HashSet<CellCoord>(), away: away) is not null));
                int series = CarRoad.Series;
                Assert.Equal(slow.Any(out_ => out_), bays.Any(b => CarRoad.Find(world, net, lot, body, b.At, b.Axis, ends, null, new HashSet<CellCoord>(), series, away: away) is not null));
                asked += bays.Length;
            }
        }
        Assert.True(asked > 0);
    }

    [Fact]
    public void The_lane_to_the_farm_is_dirt_also_after_saving_and_opening()
    {
        var world = CarBays1418Tests.World(Country);
        foreach (var now in new[] { world, WorldSnapshot.FromNode(WorldSnapshot.BuildPersistentTree(world)) })
        {
            var dirt = now.Map.Settlements.First(s => s.Id == "vila" || s.Name == "vila").Dirt!;
            Assert.Contains(new CellCoord(192, 55), dirt);
            Assert.All(dirt, c => Assert.Contains(c, now.Map.Settlements[0].Streets));
            var highway = now.Map.Settlements.Where(s => s.Dirt is null).SelectMany(s => s.Streets).ToHashSet(); // onde a estradinha encosta na rodovia, vale o asfalto dela
            Assert.All(dirt.Where(c => !highway.Contains(c)), c => Assert.True(now.Ground!.SurfaceAt(c) < GroundSurface.Gravel));
            Assert.Equal(GroundSurface.Stone, now.Ground!.SurfaceAt(new CellCoord(131, 45)));
        }
    }

    /// <summary>Quem foge de uma cidade à outra contorna o prédio que a rua de sempre atravessa, célula a célula e sem voltar atrás.</summary>
    [Fact]
    public void Who_runs_between_cities_goes_around_the_building_on_the_way()
    {
        var (world, npc) = OnFoot();
        var doors = world.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>().ToList();
        int through = 0, clear = 0;
        foreach (var from in doors.Where(d => d.X < 200).Where((_, i) => i % 6 == 0))
            foreach (var to in doors.Where(d => d.X > 1500).Where((_, i) => i % 12 == 0))
            {
                if (!StreetRoutes.PathOf(world, from, to).Skip(1).Any(Built)) continue;
                through++;
                var path = LivingWorld.Simulation.Fire.FireExit.Path(world, npc, from, to);
                Assert.Equal((from, to), (path[0], path[^1]));
                for (int i = 1; i < path.Count; i++) Assert.Equal(1, Math.Max(Math.Abs(path[i].X - path[i - 1].X), Math.Abs(path[i].Y - path[i - 1].Y)));
                if (!path.Any(Built)) clear++;
            }
        Assert.True(through > 0, "nenhuma rota passava por um prédio: nada foi medido");
        Assert.Equal(through, clear);

        bool Built(CellCoord cell) => BuildingGroundIndex.Covering(world, cell) is not null;
    }
}
