using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1448: nenhum lugar da rua em que o corpo entra fica sem saída, e quem mesmo assim ficou preso se solta sem atravessar casa.</summary>
public class WayOut1448Tests(ITestOutputHelper output)
{
    private static readonly (int X, int Y)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    private static Npc Body(WorldState world, double age)
    {
        var who = world.Npcs.Where(n => n.IsAlive && n.ControllerId is null).OrderBy(n => Math.Abs(n.AgeYears(world.CurrentDate) - age)).ThenBy(n => n.Id.Value).First();
        who.SetHealth(100);
        who.SetSleep(100, world.CurrentDate.TotalHours);
        return who;
    }

    /// <summary>Toda célula de rua do mapa, ligada às vizinhas pela regra do passo: em volta de casas, cercas, carros parados e montes de mina, no plano e na subida.</summary>
    [Theory]
    [InlineData("grande-metropole", 1, 7)]
    [InlineData("grande-metropole", 1, 28)]
    [InlineData("vila-pequena", 2, 7)]
    [InlineData("vila-pequena", 2, 28)]
    public void Nowhere_on_the_street_is_without_a_way_out(string period, ulong seed, int age)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        var who = Body(world, age);
        var seen = new HashSet<CellCoord>();
        var closed = new List<string>();
        int cells = 0, climbs = 0, pockets = 0, fences = 0;
        for (int y = 0; y < world.Map.Height; y++)
            for (int x = 0; x < world.Map.Width; x++)
            {
                var first = new CellCoord(x, y);
                if (PlayerGround.At(world, first) is not null || !seen.Add(first)) continue;
                Place(world, who, first);
                var pocket = new List<CellCoord> { first };
                bool door = false, fence = false;
                for (int i = 0; i < pocket.Count; i++)
                    foreach (var (dx, dy) in Sides)
                    {
                        var (from, to) = (pocket[i], new CellCoord(pocket[i].X + dx, pocket[i].Y + dy));
                        if (!world.Map.TryGetCell(to, out var there)) continue;
                        string? no = PlayerGround.StepRefusal(world, who, from, to);
                        bool climb = world.Map.TryGetCell(from, out var here) && Math.Abs(world.Map.ClimbHeight(there) - world.Map.ClimbHeight(here)) > 0;
                        if (no is null)
                        {
                            climbs += climb ? 1 : 0;
                            if (PlayerGround.At(world, to) is not null) door = true;
                            else if (seen.Add(to)) pocket.Add(to);
                        }
                        else if (no.Contains("cerca")) (fence, fences) = (true, fences + 1);
                        else Assert.True(no.Contains("parede") || no.Contains("carro") || no.Contains("mina"), no); // o desnível nunca barra
                    }
                cells += pocket.Count;
                if (pocket.Count >= 1000 || door) continue;
                pockets++;
                foreach (var cell in pocket)
                {
                    Place(world, who, cell);
                    who.SetFine(new FinePose(cell.X * FinePose.PerCell + 500, cell.Y * FinePose.PerCell + 500, 0, 0, world.CurrentDate.TotalMilliseconds));
                    if (!(fence && PlayerJump.Clearable(world, who)) && PlayerGround.WayOut(world, who) is null) closed.Add($"{cell}");
                }
            }
        output.WriteLine($"{period}, {age} anos: {cells} células de rua, {climbs} passos em desnível, {fences} lados de cerca, {pockets} vãos fechados, sem saída: {string.Join(" ", closed.Take(20))}");
        Assert.True(cells > 2000 && fences > 20);
        Assert.Empty(closed);
    }

    /// <summary>Cansado, ferido ou carregado demais, a cerca barra; inteiro, passa.</summary>
    [Fact]
    public void Tired_hurt_or_loaded_he_does_not_clear_the_fence()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 2);
        var who = Body(world, 28);
        Assert.True(PlayerJump.Clearable(world, who));
        double whole = PlayerJump.ReachM(world, who);
        who.SetArms(new LivingWorld.Domain.Population.Family.ArmsLoad([], (int)(who.Weight * 1000)));
        output.WriteLine($"inteiro {whole:0.00} m, com outro igual nos braços {PlayerJump.ReachM(world, who):0.00} m");
        Assert.False(PlayerJump.Clearable(world, who));
        who.SetArms(null);
        who.SetHealth(world.Players.ExertionMinHealth + 1);
        who.SetSleep((int)world.Players.JumpMinSleep + 1, world.CurrentDate.TotalHours);
        output.WriteLine($"exausto e ferido {PlayerJump.ReachM(world, who):0.00} m");
        Assert.False(PlayerJump.Clearable(world, who));
    }

    [Fact]
    public void At_super_speed_he_jumps_much_higher_and_farther()
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        double At(int mps)
        {
            a.Hero.SetFine(new FinePose(start.X * 1000L + 500, start.Y * 1000L + 500, 1000, 0, a.World.CurrentDate.TotalMilliseconds) { Run = true, Cmps = mps * 100 });
            return PlayerJump.RiseM(a.World, a.Hero);
        }
        var (run, fast) = (At(4), At(100));
        output.WriteLine($"correndo {run:0.00} m, a 100 m/s {fast:0.00} m");
        Assert.True(fast > run * 2);
    }

    /// <summary>Um quintal que ficou sem portão: quem não pula a cerca sai por cima dela, com quem leva nos braços; quem pula não está preso, e fica.</summary>
    [Fact]
    public void Shut_in_a_yard_he_gets_over_the_fence_with_whom_he_carries_and_never_through_a_house()
    {
        var (world, _) = MenuWorlds.Load("grande-metropole", 1);
        var service = new PlayerService(new PlayerAbsenceTests.AllEvents());
        var who = Body(world, 28);
        var held = world.Npcs.First(n => n.IsAlive && n != who && n.ControllerId is null && n.Arms is null && n.CarriedBy is null);
        Assert.True(service.Incarnate(world, who.Id, "alan").IsSuccess);
        var yards = (from city in world.ActiveCities()
                     from placed in CityStreets.Placed(world, city)
                     select CityStreets.LotOf(world, city, placed.Building, placed.Origin, placed.Croft)).Where(l => l.Croft.Count > 0 && l.Gates.Count > 0).Take(12).ToList();
        LivingWorld.Simulation.Cities.Streets.StreetRoutes.StateOf(world).Gates.Clear();
        int freed = 0;
        foreach (var yard in yards)
        {
            var inside = yard.Croft[0];
            var walls = Sides.Where(s => PlayerGround.StepRefusal(world, who, inside, new CellCoord(inside.X + s.X, inside.Y + s.Y)) is not null).ToList();
            if (walls.Count == 0) continue;
            Place(world, who, inside);
            Place(world, held, inside);
            who.SetFine(new FinePose(inside.X * 1000L + 500 + walls[0].X * 300, inside.Y * 1000L + 500 + walls[0].Y * 300, 0, 0, world.CurrentDate.TotalMilliseconds));
            who.SetSleep(100, world.CurrentDate.TotalHours);
            Assert.Null(PlayerGround.WayOut(world, who)); // pula: não está preso
            who.SetSleep(1, world.CurrentDate.TotalHours); // cansado: o caminho guardado, por cima da cerca, já não serve
            Assert.False(PlayerGround.LeadsOut(world, who, inside, jumps: false));
            var free = PlayerGround.WayOut(world, who);
            Assert.NotNull(free);
            who.SetArms(new LivingWorld.Domain.Population.Family.ArmsLoad([held.Id.Value], (int)(held.Weight * 1000)) { Lifted = true, SinceMs = world.CurrentDate.TotalMilliseconds });
            held.SetCarriedBy(who.Id.Value);
            var pose = who.Fine!;
            who.SetCombat(new CombatState { HeldUntilMs = world.CurrentDate.TotalMilliseconds + 60_000, HeldBy = held.Id.Value });
            Assert.False(service.Walk(world, "alan", walls[0].X * 1000, walls[0].Y * 1000, push: true).IsSuccess); // seguro por um poder: nem empurra
            who.SetCombat(null);
            who.SetFine(pose with { CmdMs = world.CurrentDate.TotalMilliseconds });
            Assert.True(service.Walk(world, "alan", walls[0].X * 1000, walls[0].Y * 1000, push: true).IsSuccess);
            Assert.Equal(inside, who.CurrentLocation); // já se procurou neste segundo
            who.SetFine(pose);
            Assert.True(service.Walk(world, "alan", walls[0].X * 1000, walls[0].Y * 1000, push: true).IsSuccess);
            Assert.Equal((free, free), ((CellCoord?)who.CurrentLocation, (CellCoord?)held.CurrentLocation));
            Assert.Null(PlayerGround.At(world, free!.Value));
            Assert.True(Math.Abs(free.Value.X - inside.X) + Math.Abs(free.Value.Y - inside.Y) < 20, $"{inside} para {free}");
            freed++;
            who.SetArms(null);
            held.SetCarriedBy(null);
        }
        output.WriteLine($"{freed} quintais fechados");
        Assert.True(freed >= 5);
    }

    /// <summary>Só casas em volta: não há por onde soltar sem atravessar uma, e ele ouve o que o barra. No aberto, empurrar uma parede não o tira do lugar.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pushing_a_wall_never_puts_him_behind_a_house(bool walled)
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        var at = new CellCoord(start.X + 5, start.Y);
        Raise(a, new CellCoord(at.X + 1, at.Y - 1), 3, 3, 1);
        if (walled)
        {
            Raise(a, new CellCoord(at.X - 3, at.Y - 1), 3, 3, 1);
            Raise(a, new CellCoord(at.X - 1, at.Y - 4), 3, 3, 1);
            Raise(a, new CellCoord(at.X - 1, at.Y + 1), 3, 3, 1);
        }
        Place(a.World, a.Hero, at);
        for (int i = 0; i < 40; i++)
        {
            Assert.True(a.Service.Walk(a.World, "alan", 1000, 0, push: true).IsSuccess);
            a.Clock.Tick(a.World, 100);
            Assert.Equal(at, a.Hero.CurrentLocation);
        }
    }

    /// <summary>Num pátio fechado só por casas a busca é uma: a resposta vale enquanto as casas são as mesmas, e uma casa nova a refaz.</summary>
    [Fact]
    public void A_courtyard_of_houses_is_searched_once_until_the_houses_change()
    {
        var (a, start) = SeenInTime1441Tests.Arena();
        var at = new CellCoord(start.X + 5, start.Y);
        Raise(a, new CellCoord(at.X + 1, at.Y - 1), 3, 3, 1);
        Raise(a, new CellCoord(at.X - 3, at.Y - 1), 3, 3, 1);
        Raise(a, new CellCoord(at.X - 2, at.Y - 4), 3, 3, 1); // de lado: a porta de uma e de outra não dá para ele
        Raise(a, new CellCoord(at.X - 2, at.Y + 1), 3, 3, 1);
        Place(a.World, a.Hero, at);
        Assert.False(PlayerGround.LeadsOut(a.World, a.Hero, at, PlayerJump.Clearable(a.World, a.Hero)));
        Assert.Null(PlayerGround.WayOut(a.World, a.Hero));
        int first = PlayerGround.Searches;
        for (int i = 0; i < 20; i++) Assert.Null(PlayerGround.WayOut(a.World, a.Hero));
        Assert.Equal(first, PlayerGround.Searches);
        Raise(a, new CellCoord(at.X + 10, at.Y - 1), 3, 3, 1);
        Assert.Null(PlayerGround.WayOut(a.World, a.Hero));
        Assert.True(first + 1 == PlayerGround.Searches, $"DBG in {PlayerGround.InsideBuilding(a.World, a.Hero)} cov {BuildingGroundIndex.Covering(a.World, at)?.Id} fine {a.Hero.Fine} at {at} start {start} map {a.World.Map.Width}x{a.World.Map.Height} n {a.World.Buildings.Count} floor {PlayerGround.FloorOf(a.Hero)} out {PlayerGround.LeadsOut(a.World, a.Hero, at, false)} s {PlayerGround.Searches}");
    }

    /// <summary>O que barra vai à tela sem o «move: »: cada uma dessas frases tem inglês assim, e não só com o prefixo.</summary>
    [Fact]
    public void Every_barrier_is_said_in_English_too()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "LivingWorld.sln"))) root = Path.GetDirectoryName(root)!;
        var said = new HashSet<string>();
        foreach (string name in new[] { "engine", "client" })
        {
            using var file = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "client/godot/lang/en_US", name + ".json")));
            foreach (var pair in file.RootElement.EnumerateObject()) said.Add(pair.Name);
        }
        string code = string.Concat(new[] { "Players/PlayerGround.cs", "Extraordinary/Study/StudySecrets.cs" }.Select(f => File.ReadAllText(Path.Combine(root, "src/LivingWorld.Simulation", f))));
        var phrases = System.Text.RegularExpressions.Regex.Matches(code, "\"move: ([^\"]{3,})\"").Select(m => m.Groups[1].Value).Where(p => !p.StartsWith("cerca do quintal"))
            .Append("%s está ali").Select(p => char.ToUpperInvariant(p[0]) + p[1..]).Distinct().ToList();
        Assert.True(phrases.Count >= 7, string.Join(" / ", phrases));
        Assert.DoesNotContain(phrases, p => !p.Contains('{') && !said.Contains(p));
    }

    /// <summary>No ar, só a cerca do rumo pedido deixa de segurar: a mesa ou a folha do portão que o desenho segura continua segurando, também no quintal.</summary>
    [Fact]
    public void Jumping_in_a_yard_he_does_not_go_through_what_is_not_a_fence()
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 2);
        var who = Body(world, 28);
        var service = new PlayerService(new PlayerAbsenceTests.AllEvents());
        Assert.True(service.Incarnate(world, who.Id, "alan").IsSuccess);
        var (from, side) = (from city in world.ActiveCities()
                            from placed in CityStreets.Placed(world, city)
                            from cell in CityStreets.LotOf(world, city, placed.Building, placed.Origin, placed.Croft).Croft
                            from s in Sides
                            where PlayerGround.StepRefusal(world, who, cell, new CellCoord(cell.X + s.X, cell.Y + s.Y))?.Contains("cerca") == true
                                && PlayerGround.StepRefusal(world, who, cell, new CellCoord(cell.X - s.X, cell.Y - s.Y)) is null
                            select (cell, s)).First();
        foreach (int way in new[] { -1, 1 }) // para dentro do quintal; para a cerca
        {
            Place(world, who, from);
            var pose = new FinePose(from.X * 1000L + 500 + side.X * way * 250, from.Y * 1000L + 500 + side.Y * way * 250, 0, 0, world.CurrentDate.TotalMilliseconds);
            who.SetFine(pose);
            who.Jump(0, 0, world.CurrentDate.TotalMilliseconds);
            Assert.True(service.Jump(world, "alan").IsSuccess);
            Assert.True(service.Walk(world, "alan", side.X * way * 1000, side.Y * way * 1000, push: true).IsSuccess);
            clock.Tick(world, 100);
            Assert.Equal(way > 0, (who.Fine!.X, who.Fine.Y) != (pose.X, pose.Y));
        }
    }

    /// <summary>Quem o desenho segura a um ombro da cerca manda para onde quer ir: o corpo fica, e o motor diz o que há ali; quem não pula ouve do portão.</summary>
    [Fact]
    public void Pushing_the_fence_without_a_step_tells_what_is_there()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 2);
        var who = Body(world, 28);
        var service = new PlayerService(new PlayerAbsenceTests.AllEvents());
        Assert.True(service.Incarnate(world, who.Id, "alan").IsSuccess);
        var (from, side) = (from city in world.ActiveCities()
                            from placed in CityStreets.Placed(world, city)
                            from cell in CityStreets.LotOf(world, city, placed.Building, placed.Origin, placed.Croft).Croft
                            from s in Sides
                            where PlayerGround.StepRefusal(world, who, cell, new CellCoord(cell.X + s.X, cell.Y + s.Y))?.Contains("cerca") == true
                            select (cell, s)).First();
        Place(world, who, from);
        var pose = new FinePose(from.X * 1000L + 500 + side.X * 280, from.Y * 1000L + 500 + side.Y * 280, 0, 0, world.CurrentDate.TotalMilliseconds);
        who.SetFine(pose);
        Assert.True(service.Walk(world, "alan", side.X * 1000, side.Y * 1000, push: true).IsSuccess);
        Assert.Equal((pose.X, pose.Y, 0, 0), (who.Fine!.X, who.Fine.Y, who.Fine.HeadingX, who.Fine.HeadingY));
        Assert.Null(PlayerGround.Barrier(world, who));
        Assert.Contains("pule por cima", PlayerGround.Barrier(world, who, (side.X * 1000, side.Y * 1000)));
        who.SetSleep(1, world.CurrentDate.TotalHours);
        Assert.Contains("alta demais", PlayerGround.Barrier(world, who, (side.X * 1000, side.Y * 1000)));
    }
}
