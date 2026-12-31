using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#1365: janela, telhado, andar, cômodo pronto, parede de uma vez, desfazer e a conta da casa. O motor valida e cobra; a moeda só muda de mão; ninguém fica preso.</summary>
public class HomeBuildingTests
{
    private sealed record Play(WorldState World, PlayerService Service, Npc Body, Npc Other, Building House)
    {
        public Result<InteractionResult> Do(string verb) => Service.Interact(World, "alan", "home", House.Id.Value, verb);
        public Result<HomeOutcome> Check(string verb) => HomeCommands.Check(World, Body, House.Id.Value, verb);
        public BuildingLayout Layout => BuildingLayoutCache.Of(House).Layout;
        public CachedRooms Rooms => BuildingRooms.Of(House, World.ObjectCatalog);
        public HomeStudioView Studio => HomeView.Of(World, Body)!.Studio!;
        public HomeBuild Build => World.ObjectCatalog!.Home!.Build;
        public long Coins => World.Npcs.Sum(n => n.Wallet.Amount) + World.Workplaces.Sum(w => w.Treasury.Amount);
    }

    private static Play Start(ulong seed = 264, long money = 5000, bool familyBeds = false)
    {
        var root = LivingWorld.Tests.Unit.Cities.SandboxFixtures.Parse();
        var households = root["AuthoredHouseholds"]!.AsArray();
        while (households.Count > 1) households.RemoveAt(households.Count - 1);
        LivingWorld.Tests.Unit.Cities.SandboxFixtures.DropOrphanStarts(root);
        root["Seed"] = seed;
        if (familyBeds) // a cama que a casa dá a cada morador, do catálogo padrão
        {
            var basic = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(LivingWorld.Tests.Unit.Cities.SandboxFixtures.RepoRoot(), "scenarios", "catalog", "default-objects.json")))!;
            root["FamilyBeds"] = basic["FamilyBeds"]!.DeepClone();
            root["Objects"] ??= new System.Text.Json.Nodes.JsonArray();
            root["Objects"]!.AsArray().Add(basic["Objects"]!.AsArray().Single(o => o!["id"]!.ToString() == "straw-bed")!.DeepClone());
        }
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var world = result.Value.World;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", 250).IsSuccess);
        var body = world.Npcs.Single(n => n.Name == "Marina");
        Assert.True(service.Incarnate(world, body.Id, "alan", PossessionMode.Full).IsSuccess);
        body.TryDebitWallet(body.Wallet);
        body.CreditWallet(new Money(money));
        var house = world.FindBuilding(world.FindHousehold(body.Household!.Value)!.Dwelling!.Value)!;
        return new Play(world, service, body, world.Npcs.Single(n => n.Name == "Rafael"), house);
    }

    private static string Ask(WallEdge e, int floor = 0) => $"{floor}:{e.A.X}:{e.A.Y}:{e.B.X}:{e.B.Y}";

    [Fact]
    public void A_window_opens_only_on_an_outer_wall_costs_money_and_makes_the_room_nicer()
    {
        var p = Start();
        var walls = p.Layout.FloorLayouts[0].Walls!.Select(w => w.Edge).ToList();
        var wall = walls.First(e => p.Check($"window:{Ask(e)}").IsSuccess);
        var cells = p.Layout.FloorLayouts[0].Cells.Select(c => c.Cell).ToHashSet();
        var inside = cells.Contains(wall.A) ? wall.A : wall.B;
        double before = RoomBeauty.At(p.House, p.World.ObjectCatalog, 0, inside)!.Value;
        long coins = p.Coins, wallet = p.Body.Wallet.Amount;

        var done = p.Do($"window:{Ask(wall)}");

        Assert.True(done.IsSuccess, done.Error);
        Assert.Equal(wallet - p.Build.Window!.Price, p.Body.Wallet.Amount);
        Assert.Equal(coins, p.Coins);
        Assert.Equal(before + p.Build.Window.Beauty, RoomBeauty.At(p.House, p.World.ObjectCatalog, 0, inside)!.Value, 2);
        Assert.Contains("já tem", p.Do($"window:{Ask(wall)}").Error);
        var inner = p.Rooms.Floors[0].Walls[0].Edge;
        Assert.Contains("parede de fora", p.Do($"window:{Ask(inner)}").Error);
        Assert.Contains("porta da rua", p.Do($"window:{Ask(p.Layout.FloorLayouts[0].Doors![0].Edge)}").Error);
        Assert.True(p.Do($"unwindow:{Ask(wall)}").IsSuccess);
        Assert.Null(p.House.Edit!.Windows); // voltou ao que a fachada tem: nada fica gravado
    }

    [Fact]
    public void A_new_storey_gets_a_stair_a_bedroom_and_a_bed_where_a_resident_can_sleep()
    {
        var p = Start();
        int capacity = DwellingCapacity.Of(p.World, p.House);
        Assert.Equal(1, p.Layout.Floors);
        long price = p.Check("storey:add").Value!.Price, coins = p.Coins;
        Assert.Equal(p.Build.Storey * p.Layout.FloorLayouts[0].Cells.Count, price);

        Assert.True(p.Do("storey:add") is { IsSuccess: true });

        Assert.Equal(2, p.Layout.Floors);
        Assert.Equal(coins, p.Coins);
        var stair = p.Layout.FloorLayouts[0].Cells.Single(c => c.Material == BuildingMaterial.Stair).Cell;
        Assert.Equal(stair, p.Layout.FloorLayouts[1].Cells.Single(c => c.Material == BuildingMaterial.Stair).Cell);
        Assert.Equal("quarto", Assert.Single(p.Rooms.Floors[1].Rooms).Kind);
        Assert.Equal(capacity, DwellingCapacity.Of(p.World, p.House)); // o andar é da família: não abre vaga para outra

        // a cama comprada vai para cima, e o motor a oferece ao outro morador quando a de baixo sai
        for (int i = 0; i < HomeFurniture.Of(p.House, p.World.ObjectCatalog!).Count; i++)
            if (HomeFurniture.Of(p.House, p.World.ObjectCatalog!)[i] is { Spot: not null } piece && p.World.ObjectCatalog!.Find(piece.Id)!.Uses?.Any(u => u.SleepPlaces > 0) == true) Assert.True(p.Do($"discard:{i}").IsSuccess);
        var edit = p.House.Edit!;
        edit.Parcels.Add(new Parcel(edit.NextParcel++, "bed", 0, 125, "depot"));
        string verb = p.Layout.FloorLayouts[1].Cells.SelectMany(c => new[] { 0, 90, 180, 270 }.Select(f => $"place:{edit.Parcels[^1].Seq}:1:{c.Cell.X}:{c.Cell.Y}:{f}")).First(v => p.Check(v).IsSuccess);
        Assert.True(p.Do(verb).IsSuccess);
        p.Other.MoveTo(p.World.FindHousehold(p.Other.Household!.Value)!.Location, p.World.CurrentDate.TotalHours);
        Assert.True(SleepPlace.Settle(p.World, p.Other));
        Assert.Equal(1, p.Other.Interior!.Floor.Value);
    }

    [Fact]
    public void A_storey_with_furniture_stays_and_an_empty_one_comes_down()
    {
        var p = Start();
        Assert.Contains("que você levantou", p.Do("storey:drop").Error);
        Assert.True(p.Do("storey:add").IsSuccess);
        Assert.True(p.Do("storey:add").IsSuccess);
        Assert.Contains("vai até 3 andares", p.Do("storey:add").Error);
        var edit = p.House.Edit!;
        edit.Parcels.Add(new Parcel(edit.NextParcel++, "plant", 0, 8, "depot"));
        string verb = p.Layout.FloorLayouts[2].Cells.Select(c => $"place:{edit.Parcels[^1].Seq}:2:{c.Cell.X}:{c.Cell.Y}:0").First(v => p.Check(v).IsSuccess);
        Assert.True(p.Do(verb).IsSuccess);
        Assert.Contains("móveis", p.Do("storey:drop").Error);
        Assert.True(p.Do("undo").IsSuccess); // a planta volta ao depósito
        Assert.True(p.Do("storey:drop").IsSuccess);
        Assert.Equal(2, p.Layout.Floors);
    }

    [Fact]
    public void A_ready_room_upstairs_comes_with_walls_door_paint_and_kind_and_the_rest_keeps_its_own()
    {
        var p = Start();
        Assert.True(p.Do("storey:add").IsSuccess);
        var plan = p.Build.Rooms!.Single(r => r.Id == "bathroom");
        string verb = p.Layout.FloorLayouts[1].Cells.Select(c => $"room:bathroom:1:{c.Cell.X}:{c.Cell.Y}:{plan.Width}:{plan.Depth}").First(v => p.Check(v).IsSuccess);
        long price = p.Check(verb).Value!.Price, wallet = p.Body.Wallet.Amount, coins = p.Coins;

        Assert.True(p.Do(verb).IsSuccess);

        Assert.Equal(wallet - price, p.Body.Wallet.Amount);
        Assert.Equal(coins, p.Coins);
        var bath = Assert.Single(p.Rooms.Floors[1].Rooms, r => r.Kind == "banheiro");
        Assert.Equal(plan.Width * plan.Depth, bath.Cells.Count);
        Assert.All(p.Rooms.Floors[1].Rooms.Where(r => r != bath), r => Assert.Equal("quarto", r.Kind));
        Assert.Single(p.Rooms.Floors[1].Doors);
        Assert.True(HomeEditor.AllConnected(p.Layout.FloorLayouts[1], p.Rooms.Floors[1], new HashSet<CellCoord>()));
        Assert.Contains(p.House.Edit!.Paints, m => m.Paint == plan.Floor);
    }

    [Fact]
    public void A_line_of_wall_that_would_close_a_part_of_the_house_gets_a_door()
    {
        var p = Start();
        Assert.True(p.Do("storey:add").IsSuccess);
        var cells = p.Layout.FloorLayouts[1].Cells.Select(c => c.Cell).ToList();
        int x0 = cells.Min(c => c.X), width = cells.Max(c => c.X) - x0 + 1, y = cells.Min(c => c.Y) + 1;
        var done = p.Do($"line:wall:1:{x0}:{y}:{x0}:{y + 1}:{width}");
        Assert.True(done.IsSuccess, done.Error);
        Assert.Equal(2, p.Rooms.Floors[1].Rooms.Count);
        Assert.Single(p.Rooms.Floors[1].Doors);
        Assert.Equal(width - 1, p.Rooms.Floors[1].Walls.Count);
        Assert.True(p.Do($"line:open:1:{x0}:{y}:{x0}:{y + 1}:{width}").IsSuccess);
        Assert.Single(p.Rooms.Floors[1].Rooms); // sobrou só o vão da porta, sem parede dos lados
    }

    [Fact]
    public void Undo_walks_back_works_and_furniture_and_gives_the_money_back()
    {
        var p = Start();
        string Shape() => System.Text.Json.JsonSerializer.Serialize(new { p.House.Edit?.Edges, p.House.Edit?.Cells, p.House.Edit?.Roof, p.House.Edit?.Storeys, Paints = p.House.Edit?.Paints.Count, Walls = p.Rooms.Floors.Select(f => f.Walls), Pieces = HomeFurniture.Of(p.House, p.World.ObjectCatalog!).Where(x => x.Spot is not null) });
        long wallet = p.Body.Wallet.Amount, coins = p.Coins;
        var pieces = HomeFurniture.Of(p.House, p.World.ObjectCatalog!);
        int sofa = Enumerable.Range(0, pieces.Count).First(i => pieces[i] is { Id: "sofa", Spot: not null });
        var steps = new List<string>();
        void Step(string verb) { steps.Add(Shape()); var done = p.Do(verb); Assert.True(done.IsSuccess, verb + " " + done.Error); }
        p.House.Edit = new HomeEdit();
        Step("roof:hipped");
        Step("storey:add");
        Step(p.Layout.FloorLayouts[1].Cells.Select(c => $"room:bedroom:1:{c.Cell.X}:{c.Cell.Y}:3:3").First(v => p.Check(v).IsSuccess));
        Step($"sell:{sofa}");
        Assert.True(p.Body.Wallet.Amount < wallet);
        Assert.True(p.Studio.Account.Works > 0);

        for (int i = steps.Count - 1; i >= 0; i--)
        {
            var undone = p.Do("undo");
            Assert.True(undone.IsSuccess, undone.Error);
            Assert.Equal(steps[i], Shape());
        }

        Assert.Equal(wallet, p.Body.Wallet.Amount);
        Assert.Equal(coins, p.Coins);
        Assert.Equal(0, p.Studio.Account.Works);
        Assert.Contains("não há o que desfazer", p.Do("undo").Error);
    }

    [Fact]
    public void The_street_and_the_open_house_show_the_works()
    {
        var p = Start();
        int orientation = p.House.Orientation ?? 0;
        var before = LivingWorld.Api.Visual.Observable.ObservableProjector.Plan(p.House, orientation);
        Assert.Null(LivingWorld.Api.Visual.Observable.HomeLooks.Of(p.World, p.House, null));
        Assert.Null(LivingWorld.Api.Visual.Projection.InteriorProjector.Build(p.World, p.House.Id).Value!.Windows);

        Assert.True(p.Do("storey:add").IsSuccess);
        Assert.True(p.Do("roof:slate").IsSuccess);
        var wall = p.Layout.FloorLayouts[1].Walls!.Select(w => w.Edge).First(e => p.Check($"window:{Ask(e, 1)}").IsSuccess);
        Assert.True(p.Do($"window:{Ask(wall, 1)}").IsSuccess);

        var after = LivingWorld.Api.Visual.Observable.ObservableProjector.Plan(p.House, orientation);
        Assert.Equal(before.Floors + 1, after.Floors);
        var look = LivingWorld.Api.Visual.Observable.HomeLooks.Of(p.World, p.House, null)!;
        Assert.Equal(p.Build.Roof("slate")!.Form, look.Form);
        Assert.Equal((1, wall.A, wall.B, true), look.Windows.Select(w => (w.Floor, w.A, w.B, w.Open)).Single());
        Assert.Same(look, LivingWorld.Api.Visual.Observable.HomeLooks.Of(p.World, p.House, look)); // nada mudou: o mesmo registro, nenhum delta
        var inside = LivingWorld.Api.Visual.Projection.InteriorProjector.Build(p.World, p.House.Id).Value!;
        Assert.Equal(2, inside.Layout.Floors);
        Assert.Single(inside.Windows!);
    }

    [Fact]
    public void Undo_expires_and_belongs_to_who_did_it()
    {
        var p = Start();
        Assert.True(p.Do("roof:slate").IsSuccess);
        var edit = p.House.Edit!;
        Assert.Null(HomeUndo.Last(p.World, p.Other, p.House));
        Assert.NotNull(HomeUndo.Last(p.World, p.Body, p.House));
        edit.Undo![0] = edit.Undo[0] with { AtMs = edit.Undo[0].AtMs - (p.Build.UndoMin + 1) * 60_000L };
        Assert.Contains("não há o que desfazer", p.Do("undo").Error);
    }

    /// <summary>Dois jogadores na mesma casa: Marina ("alan") e Rafael ("bia").</summary>
    private static (Play P, Func<string, Result<InteractionResult>> Bia) Two()
    {
        var p = Start();
        Assert.True(p.Service.SetTickDelta(p.World, "bia", 250).IsSuccess);
        var taken = p.Service.Incarnate(p.World, p.Other.Id, "bia", PossessionMode.Full);
        Assert.True(taken.IsSuccess, taken.Error);
        p.Other.CreditWallet(new Money(5000));
        return (p, verb => p.Service.Interact(p.World, "bia", "home", p.House.Id.Value, verb));
    }

    [Fact]
    public void Undo_never_takes_back_or_gives_away_what_someone_else_built()
    {
        var (p, bia) = Two();
        var floor = p.Layout.FloorLayouts[0].Cells[0].Cell;
        string paint = p.World.ObjectCatalog!.Home!.Paints.Where(x => x.Kind == "floor").Select(x => $"paint:floor:0:{floor.X}:{floor.Y}:{x.Id}").First(v => p.Check(v).IsSuccess);

        // Alan levanta o andar, Bia pinta: o desfazer de cada um só mexe no que é dele
        Assert.True(p.Do("storey:add").IsSuccess);
        Assert.True(bia(paint).IsSuccess);
        Assert.True(p.Do("undo").IsSuccess);
        Assert.Equal(1, p.Layout.Floors);
        Assert.True(bia("undo").IsSuccess);
        Assert.Equal((1, 0), (p.Layout.Floors, p.House.Edit!.Storeys)); // nenhum andar de graça
        Assert.Empty(p.House.Edit.Paints);

        // Alan pinta, Bia levanta: desfazer a tinta não derruba o andar pago por ela
        Assert.True(p.Do(paint).IsSuccess);
        Assert.True(bia("storey:add").IsSuccess);
        Assert.True(p.Do("undo").IsSuccess);
        Assert.Equal(2, p.Layout.Floors);

        // Bia faz uma parede no andar de Alan: ele já não o desfaz por baixo dela
        Assert.True(bia("undo").IsSuccess);
        Assert.True(p.Do("storey:add").IsSuccess);
        var up = p.Layout.FloorLayouts[1].Cells.Select(c => c.Cell).ToHashSet();
        string wall = up.Where(c => up.Contains(new CellCoord(c.X + 1, c.Y))).Select(c => $"wall:{Ask(WallEdge.Between(c, new CellCoord(c.X + 1, c.Y)), 1)}").First(v => p.Check(v).IsSuccess);
        Assert.True(bia(wall).IsSuccess);
        Assert.Contains("não há o que desfazer", p.Do("undo").Error);
        Assert.True(bia("undo").IsSuccess);
        Assert.True(p.Do("undo").IsSuccess);
        Assert.Equal(1, p.Layout.Floors);
        Assert.True(bia("storey:add").IsSuccess);

        // Alan tira o andar de Bia: ela não recebe por um andar que não existe mais; se ele volta atrás, ela pode de novo
        Assert.True(p.Do("storey:drop").IsSuccess);
        Assert.Contains("não há o que desfazer", bia("undo").Error);
        Assert.True(p.Do("undo").IsSuccess);
        Assert.True(bia("undo").IsSuccess);
        Assert.Equal(1, p.Layout.Floors);
        Assert.Equal(0, p.House.Edit.WorkPaid);
    }

    [Fact]
    public void An_order_the_shop_is_still_making_does_not_hold_back_the_works_before_it()
    {
        var p = Start();
        Assert.True(p.Do("roof:slate").IsSuccess);
        Assert.True(p.Do("buy:sofa").IsSuccess);
        Assert.Equal("buy:sofa", p.Studio.UndoVerb);
        var parcels = p.House.Edit!.Parcels;
        parcels[^1] = parcels[^1] with { ReadyAtMs = p.World.CurrentDate.TotalMilliseconds + 3_600_000 };
        Assert.Equal("roof:slate", p.Studio.UndoVerb);
        Assert.True(p.Do("undo").IsSuccess);
        Assert.Null(p.House.Edit.Roof);
        Assert.Single(p.House.Edit.Parcels);
    }

    [Fact]
    public void Single_walls_and_doors_work_on_the_storey_the_player_raised()
    {
        var p = Start();
        Assert.True(p.Do("storey:add").IsSuccess);
        var cells = p.Layout.FloorLayouts[1].Cells.Select(c => c.Cell).ToHashSet();
        var edges = cells.Where(c => cells.Contains(new CellCoord(c.X + 1, c.Y))).Select(c => WallEdge.Between(c, new CellCoord(c.X + 1, c.Y)));
        var edge = edges.First(e => p.Check($"wall:{Ask(e, 1)}").IsSuccess);
        foreach (string op in new[] { "wall", "door", "shut", "open" })
        {
            var done = p.Do($"{op}:{Ask(edge, 1)}");
            Assert.True(done.IsSuccess, $"{op}: {done.Error}");
        }
    }

    [Theory]
    [InlineData(264)]
    [InlineData(7)]
    [InlineData(19)]
    public void The_new_stair_never_ends_up_under_a_bed_of_the_family(ulong seed)
    {
        var p = Start(seed, familyBeds: true);
        Assert.True(p.Do("storey:add").IsSuccess);
        int have = p.Studio.Needs.Single(n => n.Id == "sleep").Have;
        p.House.FamilyBeds = p.World.ObjectCatalog!.FamilyBedsFor(p.House)!.Max; // a família cresceu tudo o que podia
        Assert.True(p.Studio.Needs.Single(n => n.Id == "sleep").Have > have, "a cama que a casa dá também é lugar de dormir");
        Assert.DoesNotContain(p.House.Edit!.Stair!.Value, HomeFurniture.CellsOf(HomeFurniture.Of(p.House, p.World.ObjectCatalog!), p.World.ObjectCatalog!, 0));
        Assert.True(p.Check("roof:slate").IsSuccess, p.Check("roof:slate").Error);
    }

    [Fact]
    public void A_big_ready_room_that_needs_few_new_cells_is_not_refused_for_its_size()
    {
        var p = Start();
        var cells = p.Layout.FloorLayouts[0].Cells.Select(c => c.Cell).ToHashSet();
        var spots = Enumerable.Range(-4, 14).SelectMany(x => Enumerable.Range(-4, 14).Select(y => (x, y)));
        foreach (var (x, y) in spots)
        {
            int added = Enumerable.Range(0, 16).Count(i => !cells.Contains(new CellCoord(x + i % 4, y + i / 4)));
            string? why = p.Check($"room:living:0:{x}:{y}:4:4").Error;
            if (added is > 0 and <= 12) Assert.DoesNotContain("células de uma vez", why ?? "");
            if (added > 12) Assert.Contains("células de uma vez", why);
        }
    }

    [Fact]
    public void A_broken_reference_in_the_data_is_refused_with_its_path()
    {
        foreach (var (path, change) in new (string, Action<System.Text.Json.Nodes.JsonNode>)[]
                 { ("Home.build.storeyKind", b => b["storeyKind"] = "nada"), ("Home.build.rooms[0].kind", b => b["rooms"]![0]!["kind"] = "nada") })
        {
            var root = LivingWorld.Tests.Unit.Cities.SandboxFixtures.Parse();
            root["Home"] ??= System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(LivingWorld.Tests.Unit.Cities.SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-build.json")))!["Home"]!.DeepClone();
            change(root["Home"]!["build"]!);
            Assert.Contains(path, ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
        }
    }

    [Fact]
    public void The_same_works_make_the_same_world_and_it_opens_again_as_it_was()
    {
        static WorldState Built()
        {
            var p = Start();
            foreach (string verb in new[] { "roof:gambrel", "storey:add", "kind:sala:1:2:2" }) Assert.True(p.Do(verb).IsSuccess, verb);
            return p.World;
        }

        var (a, b) = (Built(), Built());
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a))));
    }

    [Fact]
    public void What_is_missing_to_live_there_is_listed_with_the_cheapest_way_to_solve_it()
    {
        var p = Start(money: 10);
        var pieces = HomeFurniture.Of(p.House, p.World.ObjectCatalog!);
        int toilet = Enumerable.Range(0, pieces.Count).First(i => pieces[i] is { Id: "toilet", Spot: not null });
        Assert.True(p.Do($"discard:{toilet}").IsSuccess);
        var studio = p.Studio;
        var need = Assert.Single(studio.Needs, n => n.Id == "toilet");
        Assert.Equal((1, 0, "toilet", 15L), (need.Need, need.Have, need.Buy, need.Cost));
        Assert.False(studio.Livable);
        Assert.Equal(studio.Needs.Sum(n => n.Cost), studio.Account.ToLive);
        Assert.Equal(Math.Max(0, studio.Account.ToLive - 10), studio.Account.Short);
        Assert.Equal(2, studio.Needs.Single(n => n.Id == "sleep").Need); // um lugar por morador; a cama de casal vale dois
        Assert.True(p.Do("undo").IsSuccess);
        Assert.Equal(1, p.Studio.Needs.Single(n => n.Id == "toilet").Have);
    }

    [Fact]
    public void Without_money_no_work_is_done_and_nothing_changes()
    {
        var p = Start(money: 0);
        foreach (var verb in new[] { "roof:hipped", "storey:add" })
            Assert.Contains("falta dinheiro", p.Do(verb).Error);
        Assert.True(p.House.Edit is null or { IsEmpty: true });
    }

    [Fact]
    public void The_works_survive_saving_and_opening_the_world()
    {
        var p = Start();
        Assert.True(p.Do("roof:gambrel").IsSuccess);
        Assert.True(p.Do("storey:add").IsSuccess);
        string json = System.Text.Json.JsonSerializer.Serialize(p.House.Edit);
        var back = System.Text.Json.JsonSerializer.Deserialize<HomeEdit>(json)!;
        Assert.Equal((p.House.Edit!.Roof, p.House.Edit.Storeys, p.House.Edit.Stair, p.House.Edit.WorkPaid, 2), (back.Roof, back.Storeys, back.Stair, back.WorkPaid, back.Undo!.Count));
        Assert.DoesNotContain("Windows\":", json.Replace("\"Windows\":null", ""));
        Assert.DoesNotContain("Roof", System.Text.Json.JsonSerializer.Serialize(new HomeEdit())); // a casa sem obra grava o de antes
    }

    [Theory]
    [InlineData("roof:nada", "não existe")]
    [InlineData("room:nada:0:0:0:2:2", "não existe")]
    [InlineData("kind:nada:0:1:1", "não existe")]
    [InlineData("window:9:0:0:0:1", "andar não existe")]
    [InlineData("line:wall:0:0:0:5:5:2", "vizinhas")]
    [InlineData("line:wall:0:0:0:0:1:99", "de uma vez")]
    [InlineData("storey:add:99:99", "piso da casa")]
    public void A_nonsense_request_is_refused_with_a_reason(string verb, string why) => Assert.Contains(why, Start().Do(verb).Error);
}
