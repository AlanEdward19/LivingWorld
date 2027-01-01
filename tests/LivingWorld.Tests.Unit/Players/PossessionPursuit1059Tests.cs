using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1059: quem procura o corpo possuído só usa o que sabe, e o caminho é buscado uma vez.</summary>
public sealed partial class PossessionPursuit954Tests
{
    /// <summary>Uma célula de rua a mais de <paramref name="apart"/> células de todas as <paramref name="from"/>.</summary>
    private static CellCoord FarFrom(PowerArena a, int apart, params CellCoord[] from) => a.World.Map.Cells.Select(c => c.Coord)
        .Where(c => from.All(f => Math.Max(Math.Abs(c.X - f.X), Math.Abs(c.Y - f.Y)) > apart) && PlayerGround.At(a.World, c) is null)
        .OrderBy(c => Math.Abs(c.X - from[0].X) + Math.Abs(c.Y - from[0].Y)).ThenBy(c => c.Y).ThenBy(c => c.X).First();

    private static Suspicion Book(PowerArena a) => a.World.PossessionBook().Of(a.Other.Id.Value, a.Hero.Id.Value);

    private static void Hide(PowerArena a, CellCoord at)
    {
        Place(a.World, a.Hero, at);
        a.Hero.SetFine(null);
    }

    /// <summary>Uma casa pronta com a soleira na rua; <paramref name="floors"/> andares ou mais.</summary>
    private static Building House(PowerArena a, int floors = 1) => a.World.Buildings.First(b => b.Position is not null
        && b.CompletedAtTick <= a.World.CurrentDate.TotalHours && BuildingLayoutCache.Of(b).Layout.Floors >= floors
        && PlayerGround.DoorOf(b) is { } d && PlayerGround.At(a.World, d.Doorstep) is null && a.World.Map.TryGetCell(d.Doorstep, out _));

    [Fact]
    public void Unseen_the_body_is_looked_for_where_it_was_last_seen_and_not_where_it_is()
    {
        var a = Scene(7);
        var seen = Pose(a, a.Hero);
        Assert.True(PossessionPursuit.Notice(a.World, Book(a), a.Other, a.Hero));
        var truth = FarFrom(a, 20, Pose(a, a.Other), seen);
        Hide(a, truth);

        var s = React(a);
        a.Fast(500);
        Assert.Equal((seen.X, seen.Y), (a.Other.BodyTask!.CellX, a.Other.BodyTask.CellY));
        Until(a, () => Ends(a).Count > 0);

        Assert.Equal(["vigilia"], Ends(a));
        Assert.Empty(Blows(a));
        Assert.True(s.Vigil);
        Assert.Equal(seen, a.Other.CurrentLocation);
    }

    [Fact]
    public void Never_seen_the_body_is_looked_for_at_its_home()
    {
        var a = Scene(7);
        var w = a.World;
        var house = House(a);
        var door = PlayerGround.DoorOf(house)!.Value;
        w.FindHousehold(a.Hero.Household!.Value)!.MoveIn(house.Id, door.Door);
        a.Hero.Fire();
        Place(w, a.Other, new CellCoord(door.Doorstep.X, door.Doorstep.Y));
        Awake(a, a.Other);
        Hide(a, FarFrom(a, 20, door.Doorstep));

        Assert.Null(Book(a).Seen);
        React(a);
        a.Fast(100);
        Assert.Equal((door.Door.X, door.Door.Y), (a.Other.BodyTask!.CellX, a.Other.BodyTask.CellY));
        Until(a, () => Ends(a).Count > 0);
        Assert.Equal(["vigilia"], Ends(a));
        Assert.Empty(Blows(a));
        Assert.Equal(house.Id.Value, PlayerGround.InsideBuilding(w, a.Other));
    }

    [Fact]
    public void In_the_house_the_upper_floor_is_searched_too()
    {
        var a = Scene(7);
        var w = a.World;
        var house = House(a, floors: 2);
        var door = PlayerGround.DoorOf(house)!.Value;
        w.FindHousehold(a.Hero.Household!.Value)!.MoveIn(house.Id, door.Door);
        a.Hero.Fire();
        var up = BuildingLayoutCache.Of(house).WalkableByFloor[1].First(c => c.Material == BuildingMaterial.Floor).Cell;
        a.Hero.MoveTo(house.Position!.Value, w.CurrentDate.TotalHours);
        a.Hero.EnterBuilding(house.Id, new FloorLevel(1), up);
        a.Hero.SetFine(null);
        Place(w, a.Other, door.Doorstep);
        Awake(a, a.Other);

        React(a);
        Until(a, () => Ends(a).Count > 0);

        Assert.Equal(["ataque"], Ends(a));
        Assert.Equal(1, PlayerGround.FloorOf(a.Other));
    }

    [Fact]
    public void An_old_sighting_gives_way_to_the_habit_and_the_scenario_says_when()
    {
        var a = Scene(7, rules: r => r with { Possession = r.Possession with { SightingMinutesValue = 1 } });
        var w = a.World;
        var house = House(a);
        var door = PlayerGround.DoorOf(house)!.Value;
        w.FindHousehold(a.Hero.Household!.Value)!.MoveIn(house.Id, door.Door);
        a.Hero.Fire();
        Hide(a, FarFrom(a, 20, Pose(a, a.Other)));
        long now = w.CurrentDate.TotalMilliseconds;
        Book(a).Seen = new BodySighting(Pose(a, a.Other).X + 3, Pose(a, a.Other).Y, 0, BodySighting.Street, now - 60_001);
        React(a);
        a.Fast(50);
        Assert.Equal((door.Door.X, door.Door.Y), (a.Other.BodyTask!.CellX, a.Other.BodyTask.CellY));
    }

    /// <summary>Uma pessoa de outra casa, onde passa a morar quem estranha o corpo: dela, só o boato chega.</summary>
    private static Npc Housemate(PowerArena a)
    {
        var w = a.World;
        var mate = w.AliveNpcIndex.Alive.First(n => n.Id != a.Other.Id && n.City == a.Hero.City && n.Household is { } h && h != a.Hero.Household
            && n.AgeYears(w.CurrentDate) >= 18 && !w.Relationships.ContainsKey(new LivingWorld.Domain.Population.Family.RelationshipKey(n.Id, a.Hero.Id)));
        var home = w.FindHousehold(mate.Household!.Value)!;
        a.Other.JoinHousehold(home.Id);
        home.AddMember(a.Other.Id);
        return mate;
    }

    private static Suspicion? Heard(PowerArena a, Npc who) => a.World.Possession!.Suspicions.Find(s => s.Observer == who.Id.Value && s.Body == a.Hero.Id.Value);

    private static void Gap(PowerArena a) => PossessionWitness.OnGap(a.World, a.Ctx, a.Hero, a.World.Players.Possession.RumorAt, a.Other, PossessionManner.WrongName);

    [Fact]
    public void The_rumour_carries_the_place_to_who_can_hear()
    {
        var a = Scene(7);
        var mate = Housemate(a);
        var by = Pose(a, a.Other);
        Place(a.World, mate, new CellCoord(by.X + 6, by.Y)); // perto de quem conta, longe do corpo
        Awake(a, mate);
        Gap(a);

        var seen = Book(a).Seen;
        Assert.NotNull(seen);
        Assert.Equal(seen, Heard(a, mate)!.Seen); // não o viu: contaram
        Assert.Equal(Book(a).Value / 2, Heard(a, mate)!.Value);
        Assert.DoesNotContain(mate.Id.Value, Book(a).Untold ?? []);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_is_far_or_asleep_neither_suspects_nor_hears_until_they_meet(bool asleep)
    {
        var a = Scene(7);
        var w = a.World;
        var mate = Housemate(a);
        var by = Pose(a, a.Other);
        var beside = new CellCoord(by.X + 6, by.Y);
        Place(w, mate, asleep ? beside : FarFrom(a, 20, by, Pose(a, a.Hero)));
        mate.SetCurrentActionAtMs(asleep ? ActionType.Sleep : ActionType.Idle, w.CurrentDate.TotalMilliseconds);
        Gap(a);

        Assert.Null(Heard(a, mate)); // nem o estranhamento, nem o lugar
        Assert.Contains(mate.Id.Value, Book(a).Untold!);
        long since = w.CurrentDate.TotalMilliseconds;
        PossessionWitness.TellLater(w, a.Ctx, a.Other.Id.Value, since, a.Hero.Id.Value);
        Assert.Null(Heard(a, mate)); // passou a hora e nada mudou

        Place(w, mate, beside);
        Awake(a, mate);
        PossessionWitness.TellLater(w, a.Ctx, a.Other.Id.Value, since, a.Hero.Id.Value);
        Assert.Equal(Book(a).Seen, Heard(a, mate)!.Seen);
        Assert.DoesNotContain(mate.Id.Value, Book(a).Untold ?? []);
    }

    [Fact]
    public void The_untold_rumour_runs_by_itself_and_survives_the_save()
    {
        var a = Scene(7);
        var w = a.World;
        var mate = Housemate(a);
        Place(w, mate, FarFrom(a, 20, Pose(a, a.Other), Pose(a, a.Hero)));
        Awake(a, mate);
        Gap(a);
        Assert.NotNull(Book(a).Untold);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(w));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(Book(a).Untold, back.Possession!.Suspicions.Find(s => s.Observer == a.Other.Id.Value)!.Untold);

        for (int hour = 0; hour < 72 && Book(a).Untold is not null; hour++) a.Clock.Run(w, 1);
        Assert.Null(Book(a).Untold); // moram juntos: cedo ou tarde se encontram acordados
    }

    [Theory]
    [InlineData("morreu")]
    [InlineData("mudou")]
    [InlineData("mercado")]
    public void What_happens_out_of_sight_is_only_found_out_on_arrival(string how)
    {
        var a = Scene(12);
        var w = a.World;
        var seen = Pose(a, a.Hero);
        Assert.True(PossessionPursuit.Notice(w, Book(a), a.Other, a.Hero) || (Book(a).Seen = new BodySighting(seen.X, seen.Y, 0, BodySighting.Street, w.CurrentDate.TotalMilliseconds)) is not null);
        Hide(a, FarFrom(a, 20, Pose(a, a.Other), seen));
        React(a);
        a.Fast(500);
        Assert.Empty(Ends(a));

        if (how == "morreu") a.Hero.Die(w.CurrentDate);
        else if (how == "mudou") a.Hero.JoinCity(new LivingWorld.Domain.Shared.CityId(new Guid(9, 9, 9, new byte[8])));
        else
        {
            Place(w, a.Hero, seen); // o mapa ainda o põe ali, mas ele está no mercado: não é visto nem apanha
            Away(a, a.Hero);
        }

        Until(a, () => a.Other.BodyTask is null);
        Assert.Equal(seen, a.Other.CurrentLocation); // foi até lá
        Assert.Empty(Blows(a));
        Assert.Equal(how == "morreu" ? [] : new[] { "vigilia" }, Ends(a));
        Assert.True(Book(a).Vigil);
    }

    private static void Away(PowerArena a, Npc npc)
    {
        a.World.IllnessLedger().Errands.Add(new LivingWorld.Simulation.Objects.IllnessErrand { Npc = npc.Id.Value });
        Assert.True(LivingWorld.Simulation.Careers.CareerWork.IsAway(a.World, npc));
    }

    [Fact]
    public void A_walk_saved_before_does_not_take_the_street_for_the_building_of_id_zero()
    {
        var a = Scene(7);
        var w = a.World;
        Assert.NotNull(w.FindBuilding(new LivingWorld.Domain.Shared.BuildingId(0)));
        var seen = Pose(a, a.Hero);
        React(a);
        a.Fast(500);
        Hide(a, FarFrom(a, 20, Pose(a, a.Other), seen));
        a.Other.SetBodyTask(a.Other.BodyTask! with { CellX = seen.X, CellY = seen.Y, Piece = 0, Building = 0 }); // como o #954 gravava a rua
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(w));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));

        Until(a, () =>
        {
            Assert.Null(PlayerGround.InsideBuilding(w, a.Other));
            return Ends(a).Count > 0;
        });
        Assert.Equal(["vigilia"], Ends(a));
        Assert.Equal(seen, a.Other.CurrentLocation);
    }

    [Fact]
    public void Nobody_noticing_leaves_no_empty_book_and_the_world_reopens_with_the_same_hash()
    {
        var a = Scene(7);
        foreach (var n in a.World.AliveNpcIndex.Alive) if (n.Id != a.Hero.Id && n.Household == a.Hero.Household) n.JoinHousehold(Housemate(a).Household!.Value);
        Place(a.World, a.Hero, FarFrom(a, 5, a.World.AliveNpcIndex.Alive.Where(n => n.Id != a.Hero.Id).Select(n => n.CurrentLocation).ToArray()));
        PossessionWitness.OnGap(a.World, a.Ctx, a.Hero, 10, null, PossessionManner.Order);
        Assert.Null(a.World.Possession);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World))));
    }

    [Fact]
    public void Who_is_held_by_a_fire_does_not_leave_it_to_strike()
    {
        var a = Scene(7);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Other.SetBodyTask(new BodyTask(LivingWorld.Simulation.Fire.FireCrew.Action, now, now + 3_600_000));
        Assert.True(LivingWorld.Simulation.Fire.Fires.Holds(a.Other));

        var s = React(a);
        a.Fast(500);

        Assert.Equal(["vigilia"], Ends(a));
        Assert.True(s.Vigil);
        Assert.Empty(Blows(a));
        Assert.Equal(LivingWorld.Simulation.Fire.FireCrew.Action, a.Other.BodyTask!.Action); // segue no fogo
    }

    [Fact]
    public void A_still_target_costs_one_search_and_the_kept_path_changes_nothing()
    {
        static (PowerArena Arena, int Searches, List<CellCoord> Path) Walk(bool keep)
        {
            var a = Scene(12);
            Assert.True(PlayerGround.At(a.World, Pose(a, a.Hero)) is null);
            var at = Pose(a, a.Hero);
            Book(a).Seen = new BodySighting(at.X, at.Y, 0, BodySighting.Street, a.World.CurrentDate.TotalMilliseconds);
            React(a);
            int searches = 0;
            var path = new List<CellCoord> { Pose(a, a.Other) };
            Until(a, () =>
            {
                if (a.World.PursuitPaths is { } kept) searches = Math.Max(searches, kept.Searches);
                if (!keep) a.World.PursuitPaths = null;
                if (path[^1] != Pose(a, a.Other)) path.Add(Pose(a, a.Other));
                return Ends(a).Count > 0;
            });
            return (a, searches, path);
        }

        var (with, one, path) = Walk(keep: true);
        var (without, _, again) = Walk(keep: false);
        Assert.Equal(["ataque"], Ends(with));
        Assert.True(path.Count >= 10, $"andou {path.Count} células");
        Assert.Equal(1, one);
        Assert.Equal(path, again);
        Assert.Equal(with.Hash(), without.Hash());
        Assert.Equal(0, with.World.PursuitPaths!.Kept); // terminou: nada fica guardado
    }

    [Fact]
    public void A_world_saved_before_the_place_was_kept_opens_with_the_same_hash()
    {
        var a = Scene(7);
        var s = Book(a);
        s.Value = 50;
        s.Rumored = s.Concluded = s.Vigil = true; // já contou: antes do #1059 ninguém ficava por ouvir
        string today = WorldSnapshot.Serialize(a.World);
        Assert.DoesNotContain("\"Untold\"", today);
        Assert.Null(JsonNode.Parse(today)!["Possession"]!["Suspicions"]![0]!["Seen"]); // sem lugar, o save é o de antes
        Assert.Null(JsonNode.Parse(today)!["PlayerRules"]!["Possession"]!["SightingMinutesValue"]);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(today)));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _))));
        foreach (var opened in new[] { WorldSnapshot.Deserialize(today), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _)) })
        {
            var kept = Assert.Single(opened.Possession!.Suspicions);
            Assert.Null(kept.Untold);
            Assert.Null(kept.Seen);
            Assert.Equal(JsonNode.Parse(today)!["Possession"]!.ToJsonString(), JsonNode.Parse(WorldSnapshot.Serialize(opened))!["Possession"]!.ToJsonString()); // regravado, sai igual: sem os campos novos
        }

        Assert.True(PossessionPursuit.Notice(a.World, s, a.Other, a.Hero));
        s.Untold = [4, 9];
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(s.Seen, back.PossessionBook().Of(a.Other.Id.Value, a.Hero.Id.Value).Seen);
        Assert.Equal(s.Untold, back.PossessionBook().Of(a.Other.Id.Value, a.Hero.Id.Value).Untold);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _))));
    }
}
