using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#600: usar um móvel de longe. O corpo do jogador está no lugar de uso que o motor diz quando a ação começa: a andada o leva (passo fino) ou o
/// tempo grosso o põe lá. Antes, dentro do prédio e com o Δ de uma hora (o mundo ainda sem tick depois de entrar no corpo), a ação corria com o corpo onde
/// estava e ele sentava no ar.</summary>
public class UseFromAfar600Tests
{
    private const int Hour = 3_600_000;

    private sealed record Setup(WorldState World, WorldClock Clock, PlayerService Service, Npc Body, Building Home, IReadOnlyList<HomePiece> Pieces);

    /// <summary>Marina conduzida, em pé na célula da casa mais longe da peça <paramref name="piece"/> (a 2 células ou mais), dentro ou não do <see cref="Npc.Interior"/>.</summary>
    private static Setup FarFrom(int piece, string use, bool interior)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(SandboxFixtures.CoupleOnly(SandboxFixtures.Parse()).ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var service = new PlayerService(new AllEvents());
        var body = world.Npcs.Single(n => n.Name == "Marina");
        var home = world.Buildings.Single();
        var origin = home.Position!.Value;
        var target = ObjectUsage.Resolve(world, home.Id.Value, piece, use).Value!;
        var far = BuildingLayoutCache.Of(home).Layout.FloorLayouts[0].Cells.Select(c => c.Cell)
            .OrderByDescending(c => Distance(origin, c, target.Cell)).ThenBy(c => c.X).ThenBy(c => c.Y).First();
        Assert.True(Distance(origin, far, target.Cell) >= 2);
        var cell = new CellCoord(origin.X + far.X, origin.Y + far.Y);
        if (body.Interior is not null) body.ExitBuilding();
        body.MoveTo(cell, 0);
        if (interior) body.EnterBuilding(home.Id, new FloorLevel(0), far);
        body.SetFine(new FinePose(cell.X * 1000L + 500, cell.Y * 1000L + 500, 0, 0, world.CurrentDate.TotalMilliseconds));
        return new Setup(world, clock, service, body, home, HomeFurniture.Of(home, world.ObjectCatalog!));
    }

    private static int Distance(CellCoord origin, CellCoord local, CellCoord at) => Math.Max(Math.Abs(origin.X + local.X - at.X), Math.Abs(origin.Y + local.Y - at.Y));

    /// <summary>Quanto falta (em células) do corpo, onde o motor diz que ele está, ao lugar do uso.</summary>
    private static double Gap(WorldState world, Npc body, UseTarget target)
    {
        var at = PlayerWalk.FineOf(world, body, world.CurrentDate.TotalMilliseconds);
        double dx = at.X - target.FineX, dy = at.Y - target.FineY;
        return Math.Sqrt(dx * dx + dy * dy) / FinePose.PerCell;
    }

    /// <summary>Toda peça do térreo da casa com o primeiro uso dela: (índice, objeto, uso).</summary>
    private static List<(int Piece, string Object, string Use)> Uses()
    {
        var (world, _) = ScenarioLoaderV2.LoadWorld(SandboxFixtures.CoupleOnly(SandboxFixtures.Parse()).ToJsonString()).Value;
        var pieces = HomeFurniture.Of(world.Buildings.Single(), world.ObjectCatalog!);
        return Enumerable.Range(0, pieces.Count).Where(i => pieces[i].Spot is { Floor: 0 } && world.ObjectCatalog!.Find(pieces[i].Id)?.Uses is { Count: > 0 })
            .Select(i => (i, pieces[i].Id, world.ObjectCatalog!.Find(pieces[i].Id)!.Uses![0].Id)).ToList();
    }

    [Theory]
    [InlineData(50, false)]
    [InlineData(50, true)]
    [InlineData(Hour, false)]
    [InlineData(Hour, true)]
    public void Using_any_piece_from_afar_starts_with_the_body_on_the_slot(int deltaMs, bool interior)
    {
        var wrong = new List<string>();
        var seen = new HashSet<string>();
        foreach (var (piece, id, use) in Uses())
        {
            var s = FarFrom(piece, use, interior);
            Assert.True(s.Service.SetTickDelta(s.World, "ana", deltaMs).IsSuccess);
            Assert.True(s.Service.Incarnate(s.World, s.Body.Id, "ana", PossessionMode.Full).IsSuccess);
            var target = ObjectUsage.Resolve(s.World, s.Home.Id.Value, piece, use).Value!;
            var begun = s.Service.Interact(s.World, "ana", "object", s.Home.Id.Value * 1000 + piece, "use:" + use);
            if (!begun.IsSuccess && begun.Error!.Contains("despensa")) continue; // sem o que gastar o uso nem começa
            Assert.True(begun.IsSuccess, $"{id}/{use}: {begun.Error}");
            bool walked = false;
            for (int i = 0; i < 1000 && s.Body.BodyTask is { Doing: false }; i++) { walked = true; s.Clock.Tick(s.World, deltaMs); }
            if (deltaMs < Hour) Assert.True(walked, $"{id}/{use}: no passo fino o corpo anda até a peça");
            seen.Add(id);
            double gap = Gap(s.World, s.Body, target);
            if (gap > 0.1) wrong.Add($"{id}/{use}: a {gap:0.00} células do lugar do uso");
        }

        Assert.Empty(wrong);
        Assert.Superset(new HashSet<string> { "chair", "bed", "sofa", "toilet", "shower" }, seen);
    }

    [Fact]
    public void A_use_ordered_before_the_first_tick_walks_to_the_piece_instead_of_jumping()
    {
        int chair = Uses().First(u => u.Object == "chair").Piece;
        var s = FarFrom(chair, "meal", interior: true);
        var host = new SimulationHost(new WorldHost(s.World, s.Clock));
        Assert.True(s.Service.Incarnate(s.World, s.Body.Id, "ana", PossessionMode.Full).IsSuccess);
        host.AdoptRhythm(s.Service); // o que a API faz ao entrar num corpo; o guia aberto segura o relógio, sem tick nenhum
        var target = ObjectUsage.Resolve(s.World, s.Home.Id.Value, chair, "meal").Value!;
        double start = Gap(s.World, s.Body, target);

        Assert.True(s.Service.Interact(s.World, "ana", "object", s.Home.Id.Value * 1000 + chair, "use:meal").IsSuccess);

        Assert.True(s.Body.BodyTask is { Doing: false }, "começa andando");
        Assert.Equal(start, Gap(s.World, s.Body, target), 3);
        double last = start, biggest = 0;
        for (int i = 0; i < 2000 && s.Body.BodyTask is { Doing: false }; i++)
        {
            var before = PlayerWalk.FineOf(s.World, s.Body, s.World.CurrentDate.TotalMilliseconds);
            host.Cycle(s.Service);
            var after = PlayerWalk.FineOf(s.World, s.Body, s.World.CurrentDate.TotalMilliseconds);
            biggest = Math.Max(biggest, Math.Max(Math.Abs(after.X - before.X), Math.Abs(after.Y - before.Y)) / 1000.0);
            last = Gap(s.World, s.Body, target);
        }

        Assert.True(s.Body.BodyTask is { Doing: true, Use: "meal" });
        Assert.InRange(last, 0, 0.1);
        Assert.InRange(biggest, 0.001, 0.2); // nenhum salto: a cada tick de 50 ms, um pedaço de passo
    }

    /// <summary>#1147 pôs no andar de cima a peça que não coube no térreo (a cadeira, a pia, a máquina de lavar): quem está embaixo e a usa vai para o andar dela, e volta ao usar uma de baixo.
    /// Antes só a célula mudava: a pessoa usava o ar do térreo, debaixo da peça. O corpo do jogador em outro andar segue recusado (ele sobe a escada antes).</summary>
    [Fact]
    public void Using_a_piece_on_another_floor_puts_the_body_on_that_floor()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "altos-do-varal.json")))!.AsObject();
        root.Remove("Packs"); // só a cidade
        var (world, _) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var seen = new HashSet<string>();
        int beside = 0;
        foreach (var household in world.Households.Where(h => h.Members.Count > 0).OrderBy(h => h.Id.Value))
        {
            var npc = world.FindNpc(household.Head)!;
            if (HomeLife.HomeOf(world, npc) is not { } home) continue;
            var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
            var uses = Enumerable.Range(0, world.ObjectCatalog!.FurnishingFor(home.BuildingTypeId).Count).Where(i => pieces[i].Spot is not null && world.ObjectCatalog.Find(pieces[i].Id)?.Uses is { Count: > 0 }).ToList();
            foreach (int up in uses.Where(i => pieces[i].Spot!.Value.Floor > 0))
            {
                int down = uses.First(i => pieces[i].Spot!.Value.Floor == 0); // qualquer uma do térreo: no lote estreito até o banheiro sobe
                if (npc.Interior is not null) npc.ExitBuilding();
                var entry = BuildingLayoutCache.Of(home).Layout.FloorLayouts[0].Cells[0].Cell;
                npc.MoveTo(new CellCoord(home.Position!.Value.X + entry.X, home.Position.Value.Y + entry.Y), 0);
                npc.EnterBuilding(home.Id, new FloorLevel(0), entry);
                foreach (int piece in new[] { up, down })
                {
                    var use = world.ObjectCatalog.Find(pieces[piece].Id)!.Uses![0].Id;
                    var target = ObjectUsage.Resolve(world, home.Id.Value, piece, use).Value!;
                    ObjectUsage.Place(world, npc, target);
                    Assert.Equal((target.Floor, target.Cell), (npc.Interior!.Floor.Value, PlayerGround.PoseOf(world, npc)));
                }

                if (household.Members.Select(world.FindNpc).FirstOrDefault(n => n is { IsAlive: true } && n.Id != npc.Id) is { } kin) // e quem vai para o lado de quem está em cima também sobe
                {
                    if (kin.Interior is not null) kin.ExitBuilding();
                    kin.MoveTo(npc.CurrentLocation, 0);
                    kin.EnterBuilding(home.Id, new FloorLevel(0), entry);
                    ObjectUsage.Place(world, npc, ObjectUsage.Resolve(world, home.Id.Value, up, world.ObjectCatalog.Find(pieces[up].Id)!.Uses![0].Id).Value!);
                    SocialInteractions.PlaceBeside(world, kin, npc);
                    Assert.Equal(npc.Interior!.Floor, kin.Interior!.Floor);
                    beside++;
                }

                seen.Add(pieces[up].Id);
            }
        }

        Assert.Superset(new HashSet<string> { "chair", "washer" }, seen);
        Assert.True(beside > 0);
    }

    [Fact]
    public void Adopting_the_rhythm_goes_to_the_log_once_and_moves_no_clock()
    {
        var s = FarFrom(Uses().First(u => u.Object == "chair").Piece, "meal", interior: true);
        var host = new SimulationHost(new WorldHost(s.World, s.Clock));
        long now = s.World.CurrentDate.TotalMilliseconds;
        Assert.True(s.Service.Incarnate(s.World, s.Body.Id, "ana", PossessionMode.Full).IsSuccess);

        host.AdoptRhythm(s.Service);
        host.AdoptRhythm(s.Service);

        Assert.Equal(now, s.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(host.Plan(s.World, s.Service).DeltaMs, s.World.TickDeltaMs);
        Assert.Equal(1, s.Service.Log.Since(0).Count(r => r.Kind == PlayerCommandKind.TickDelta));
    }

    [Fact]
    public void A_world_already_in_the_fine_step_keeps_its_step_when_someone_enters_a_body()
    {
        var s = FarFrom(Uses().First(u => u.Object == "chair").Piece, "meal", interior: true);
        var host = new SimulationHost(new WorldHost(s.World, s.Clock));
        Assert.True(s.Service.SetTickDelta(s.World, "admin", 100).IsSuccess); // quem administra escolheu outro Δ fino
        Assert.True(s.Service.Incarnate(s.World, s.Body.Id, "ana", PossessionMode.Full).IsSuccess);
        Assert.NotEqual(100, host.Plan(s.World, s.Service).DeltaMs);
        int orders = s.Service.Log.Count;

        host.AdoptRhythm(s.Service);

        Assert.Equal(100, s.World.TickDeltaMs);
        Assert.Equal(orders, s.Service.Log.Count); // nenhuma ordem a mais no registro que se repete
    }
}
