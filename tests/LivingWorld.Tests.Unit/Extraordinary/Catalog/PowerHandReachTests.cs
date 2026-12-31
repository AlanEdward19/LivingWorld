using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Catalog;

/// <summary>#1368: as mãos alcançam em três dimensões: do ar não se abre porta, não se pega nem se fala com quem está no chão, e do chão não se toca em quem voa.</summary>
public class PowerHandReachTests
{
    private const string Flight = "voo-do-poente";

    /// <summary>Quem recebeu o voo, na soleira aberta de outra família, e a oferta da porta.</summary>
    private static (GiftVillage V, InteractionOffer Door) AtTheDoor()
    {
        var v = new GiftVillage();
        Assert.True(v.Service.Incarnate(v.World, v.Hero.Id, "p", PossessionMode.Full).IsSuccess);
        Assert.True(v.Give(Flight).IsSuccess);
        v.Clock.Tick(v.World, 50);
        foreach (var family in v.World.Households.Where(h => !h.IsEmpty && h.Id != v.Hero.Household && h.City == v.Hero.City && h.Dwelling is not null))
        {
            var house = v.World.FindBuilding(family.Dwelling!.Value)!;
            if (PlayerGround.DoorOf(house) is not { } door || PowerMobility.ObstacleM(v.World, door.Doorstep) > 0) continue;
            Place(v.World, v.Hero, door.Doorstep);
            return (v, PlayerInteractions.Offers(v.World, v.Hero).Single(o => o.Kind == "door" && o.Id == house.Id.Value));
        }
        throw new InvalidOperationException("nenhuma casa com soleira aberta");
    }

    private static void Rise(GiftVillage v, double height)
    {
        var up = PowerCommands.Use(v.World, v.Context, v.Hero, Flight, null, null, height);
        Assert.True(up.IsSuccess, up.Error);
        for (int i = 0; i < 80; i++) v.Clock.Tick(v.World, 50);
        Assert.Equal(height, PowerMobility.HeightM(v.World, v.Hero), 1);
    }

    private static List<string> Within(GiftVillage v) => [.. PlayerInteractions.Offers(v.World, v.Hero).SelectMany(o => o.Verbs.Select(verb => $"{o.Kind} {o.Id} {verb}"))];

    [Fact]
    public void From_the_air_the_door_and_the_bell_below_are_neither_offered_nor_accepted_and_landing_gives_them_back()
    {
        var (v, offer) = AtTheDoor();
        Rise(v, 9);
        Assert.DoesNotContain(PlayerInteractions.Offers(v.World, v.Hero), o => o.Kind is "door" or "stock" or "person" or "object" or "stall" or "bed" or "house" or "water" or "nature");
        string before = WorldSnapshot.CanonicalHash(v.World);
        foreach (string verb in offer.Verbs)
        {
            var asked = PlayerInteractions.Interact(v.World, v.Context, v.Hero, offer.Kind, offer.Id, verb);
            Assert.False(asked.IsSuccess, $"{offer.Kind} {verb} do alto");
            Assert.Contains("pouse antes", asked.Error);
        }
        Assert.Equal(before, WorldSnapshot.CanonicalHash(v.World));

        Rise(v, 0);
        Assert.Null(PowerMobility.AirOf(v.World, v.Hero));
        Assert.Contains($"{offer.Kind} {offer.Id} {offer.Verbs[0]}", Within(v));
    }

    [Fact]
    public void The_door_asks_for_the_feet_on_the_ground()
    {
        var (v, door) = AtTheDoor();
        Rise(v, 1);
        Assert.DoesNotContain(PlayerInteractions.Offers(v.World, v.Hero), o => o.Kind == "door");
        Assert.False(PlayerInteractions.Interact(v.World, v.Context, v.Hero, "door", door.Id, door.Verbs[0]).IsSuccess);
    }

    [Fact]
    public void Neither_timber_nor_firewood_is_gathered_from_the_air()
    {
        var (v, _) = AtTheDoor();
        var tree = v.World.Map.Cells.Select(c => c.Coord).Where(c => PlayerNature.TreeAt(v.World, c) is not null).OrderBy(c => c.Y).ThenBy(c => c.X).First();
        Place(v.World, v.Hero, tree);
        var woods = PlayerInteractions.Offers(v.World, v.Hero).Single(o => o.Kind == PlayerFirewood.Kind);
        Rise(v, 0.5);
        Assert.DoesNotContain(PlayerInteractions.Offers(v.World, v.Hero), o => o.Kind is "nature" or PlayerFirewood.Kind);
        Assert.Contains("pouse antes", PlayerInteractions.Interact(v.World, v.Context, v.Hero, woods.Kind, woods.Id, PlayerFirewood.Verb).Error);
    }

    /// <summary>Quem voa e quem está embaixo, um conduzido e o outro não, nos dois papéis.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_is_on_the_ground_and_who_flies_over_do_not_talk_or_touch(bool flyerIsPlayer)
    {
        var v = new GiftVillage(9, SandboxFixtures.Parse());
        var world = v.World;
        var below = world.Npcs.First(n => n.IsAlive && n.Id != v.Hero.Id && n.City == v.Hero.City && n.AgeYears(world.CurrentDate) is >= 20 and < 60);
        var doorstep = world.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).First(c => c is { } open && PowerMobility.ObstacleM(world, open) <= 0)!.Value;
        Assert.True(v.Service.Incarnate(world, (flyerIsPlayer ? v.Hero : below).Id, "p", PossessionMode.Full).IsSuccess);
        Assert.True(v.Give(Flight).IsSuccess);
        v.Clock.Tick(world, 50);
        void Meet()
        {
            Place(world, below, doorstep);
            Place(world, v.Hero, doorstep);
        }
        Meet();
        var catalog = SocialInteractions.CatalogOf(world)!;
        bool Sees() => SocialInteractions.InSight(world, catalog, v.Hero, below) || SocialInteractions.InSight(world, catalog, below, v.Hero);
        bool Near()
        {
            bool known = false;
            long? inside = null;
            return SocialInteractions.InReach(world, below, PlayerGround.PoseOf(world, below), v.Hero, ref known, ref inside);
        }
        bool Offered() => PlayerInteractions.Offers(world, below).Any(o => o.Kind == "person" && o.Id == v.Hero.Id.Value);
        Assert.True(Sees() && Near() && Offered());

        Rise(v, 9);
        Place(world, below, PlayerGround.PoseOf(world, v.Hero));
        Assert.False(Sees());
        Assert.False(Near());
        Assert.False(Offered());
        Assert.False(SocialInteractions.Start(world, v.Context, below, v.Hero, catalog.Interactions[0].Id).IsSuccess);
        Assert.False(SocialInteractions.Call(world, v.Context, below, v.Hero).IsSuccess);
        Assert.False(DialogueOffers.Choose(world, v.Context, below, v.Hero.Id.Value, "bye").IsSuccess);
        foreach (string verb in new[] { "talk", "strike" })
            Assert.False(PlayerInteractions.Interact(world, v.Context, below, "person", v.Hero.Id.Value, verb).IsSuccess, verb);

        Rise(v, 0);
        Meet();
        Assert.True(Sees() && Near() && Offered());
    }

    /// <summary>#1361: no ar também se conversa, com quem está ao lado na mesma altura; a porta e o colo continuam a pedir o chão.</summary>
    [Fact]
    public void Two_in_the_air_at_the_same_height_talk_and_one_of_them_landing_ends_it()
    {
        var v = new GiftVillage(20, SandboxFixtures.Parse());
        var world = v.World;
        var other = world.Npcs.First(n => n.IsAlive && n.Id != v.Hero.Id && n.City == v.Hero.City && n.AgeYears(world.CurrentDate) is >= 20 and < 60
            && !LivingWorld.Simulation.Careers.CareerWork.IsAway(world, n)); // quem está no trabalho não está ali
        var street = world.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).First(c => c is { } open && PowerMobility.ObstacleM(world, open) <= 0)!.Value;
        Assert.True(v.Service.Incarnate(world, v.Hero.Id, "p", PossessionMode.Full).IsSuccess);
        Assert.True(v.Give(Flight).IsSuccess);
        Assert.True(v.Give(Flight, to: other).IsSuccess);
        v.Clock.Tick(world, 50);
        Place(world, v.Hero, street);
        Place(world, other, street);
        void To(Npc who, double height)
        {
            Assert.True(PowerCommands.Use(world, v.Context, who, Flight, null, null, height).IsSuccess);
            for (int i = 0; i < 80; i++) v.Clock.Tick(world, 50);
            Place(world, v.Hero, street);
            Place(world, other, street);
        }
        InteractionOffer? Person() => PlayerInteractions.Offers(world, v.Hero).SingleOrDefault(o => o.Kind == "person" && o.Id == other.Id.Value);
        string social = SocialInteractions.CatalogOf(world)!.Interactions[0].Id;

        To(v.Hero, 9);
        Assert.Null(Person());
        Assert.Contains("pouse antes", v.Service.Interact(world, "p", "person", other.Id.Value, "talk").Error);
        Assert.Contains("pouse antes", v.Service.Interact(world, "p", "person", other.Id.Value, "social:" + social).Error);

        To(other, 9);
        Assert.Equal(9, PowerMobility.HeightM(world, other), 1);
        Assert.NotEmpty(Person()!.Social!);
        Assert.Contains("talk", Person()!.Verbs);
        Assert.DoesNotContain(LiftedPeople.LiftVerb, Person()!.Verbs);
        Assert.DoesNotContain(PlayerInteractions.Offers(world, v.Hero), o => o.Kind is "door" or "object" or "stock");
        var talk = v.Service.Interact(world, "p", "person", other.Id.Value, "talk");
        Assert.True(talk.IsSuccess, talk.Error);
        var greet = v.Service.Interact(world, "p", "person", other.Id.Value, "social:" + social);
        Assert.True(greet.IsSuccess, greet.Error);
        for (int i = 0; i < 40; i++) v.Clock.Tick(world, 50);
        Assert.Equal(9, PowerMobility.HeightM(world, v.Hero), 1); // conversar não derruba ninguém

        To(other, 0);
        Assert.Null(Person());
    }
}
