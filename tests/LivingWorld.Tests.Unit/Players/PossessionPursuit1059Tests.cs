using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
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

    [Fact]
    public void The_rumour_carries_the_place()
    {
        var a = Scene(3);
        var w = a.World;
        var third = w.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.City == a.Hero.City);
        var home = w.FindHousehold(a.Hero.Household!.Value)!;
        if (!home.Members.Contains(a.Other.Id)) home.AddMember(a.Other.Id);
        if (!home.Members.Contains(third.Id)) home.AddMember(third.Id);
        third.JoinHousehold(home.Id);
        Place(w, third, FarFrom(a, 20, Pose(a, a.Hero)));
        PossessionWitness.OnGap(w, a.Ctx, a.Hero, w.Players.Possession.RumorAt, null);

        var seen = Book(a).Seen;
        Assert.NotNull(seen);
        Assert.Equal(seen, w.PossessionBook().Of(third.Id.Value, a.Hero.Id.Value).Seen); // não o viu: contaram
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
        string today = WorldSnapshot.Serialize(a.World);
        Assert.Null(JsonNode.Parse(today)!["Possession"]!["Suspicions"]![0]!["Seen"]); // sem lugar, o save é o de antes
        Assert.Null(JsonNode.Parse(today)!["PlayerRules"]!["Possession"]!["SightingMinutesValue"]);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(today)));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _))));

        Assert.True(PossessionPursuit.Notice(a.World, s, a.Other, a.Hero));
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(s.Seen, back.PossessionBook().Of(a.Other.Id.Value, a.Hero.Id.Value).Seen);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _))));
    }
}
