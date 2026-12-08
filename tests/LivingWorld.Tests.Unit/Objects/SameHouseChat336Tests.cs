using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#336: dois NPCs na mesma casa, um num cômodo (com <see cref="Npc.Interior"/>) e o outro andando pela casa por célula (sem ele: quem acabou de chegar, quem come ou lava a
/// louça no térreo), não puxavam conversa: a iniciativa só via quem tinha o mesmo campo <c>Interior</c> (a regra do prédio de cada um valia só para o corpo do jogador, #259).
/// Agora "estar junto" é o prédio de cada um para jogador e NPC; a parede continua separando quem está dentro de quem está na rua.</summary>
public class SameHouseChat336Tests
{
    /// <summary>O casal do sandbox às 19h, à toa e com vontade de companhia; Rafael num cômodo (com <c>Interior</c>), Marina sem ele numa célula do mundo: o primeiro dos lugares de
    /// <paramref name="place"/> em que um vê o outro (<see cref="SocialInteractions.InSight"/>) igual a <paramref name="seen"/>.</summary>
    private static (WorldState World, TickContext Ctx, Npc Marina, Npc Rafael) Home(Func<WorldState, Building, IEnumerable<(CellCoord RafaelLocal, CellCoord MarinaAt)>> place, bool seen)
    {
        var root = SandboxFixtures.CoupleOnly(SandboxFixtures.Parse());
        root["Seed"] = 336;
        root["StartHour"] = 19;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        world.ClearOpeningPass(); // a passada de abertura decidiria antes do estado que o teste monta
        var house = world.Buildings.Single();
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        long ms = world.CurrentDate.TotalMilliseconds, hours = world.CurrentDate.TotalHours;
        if (marina.Interior is not null) marina.ExitBuilding();
        bool placed = false;
        foreach (var (local, cell) in place(world, house))
        {
            rafael.EnterBuilding(house.Id, new FloorLevel(0), local);
            marina.MoveTo(cell, hours);
            if (placed = SocialInteractions.InSight(world, world.ObjectCatalog!.Social!, rafael, marina) == seen) break;
        }

        Assert.True(placed, "nenhum lugar do teste serve");
        foreach (var npc in new[] { marina, rafael })
        {
            npc.SetBodyTask(null);
            npc.SetCurrentAction(ActionType.Idle, hours);
            HomeLife.Add(world, npc, "social", 50 - HomeLife.Value(world, npc, "social", ms)!.Value, ms); // só (abaixo do initiateBelow), longe do urgente
        }

        foreach (var (from, to) in new[] { (marina, rafael), (rafael, marina) })
        {
            var rel = world.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), 0);
            rel.Shift(RelationshipAxis.Affection, 5 - rel.Affection); // só a conversa (o abraço e o elogio pedem mais afeto): a de aceitação mais alta do catálogo
            rel.Shift(RelationshipAxis.Trust, 50 - rel.Trust);
        }

        return (world, new TickContext(world, world.Rng, world.Scheduler), marina, rafael);
    }

    /// <summary>Na sala: Rafael no sofá (num cômodo), Marina numa célula livre de piso a <paramref name="ring"/> células dele, na mesma casa.</summary>
    private static IEnumerable<(CellCoord, CellCoord)> SameRoom(WorldState world, Building house, int ring)
    {
        var origin = house.Position!.Value;
        var sofa = HomeFurniture.Of(house, world.ObjectCatalog!).First(p => p.Id == "sofa").Spot!.Value.Cell;
        var taken = HomeFurniture.CellsOf(HomeFurniture.Of(house, world.ObjectCatalog!), world.ObjectCatalog!, 0);
        for (int dy = -ring; dy <= ring; dy++)
            for (int dx = -ring; dx <= ring; dx++)
            {
                var cell = new CellCoord(origin.X + sofa.X + dx, origin.Y + sofa.Y + dy);
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring || taken.Contains(new CellCoord(sofa.X + dx, sofa.Y + dy)) || PlayerGround.At(world, cell) is not { } spot
                    || spot.Building.Id != house.Id || !InteriorWalkability.IsWalkable(spot.Material)) continue;
                yield return (sofa, cell);
            }
    }

    /// <summary>Parede no meio: Rafael numa célula de piso junto à parede de fora, Marina na rua do outro lado dela (longe da porta).</summary>
    private static IEnumerable<(CellCoord, CellCoord)> ThroughTheWall(WorldState world, Building house)
    {
        var origin = house.Position!.Value;
        var door = PlayerGround.DoorOf(house)!.Value;
        for (int y = origin.Y - 1; y < origin.Y + 30; y++)
            for (int x = origin.X - 1; x < origin.X + 30; x++)
            {
                var inside = new CellCoord(x, y);
                if (PlayerGround.At(world, inside) is not { Material: BuildingMaterial.Floor } spot || spot.Building.Id != house.Id) continue;
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var outside = new CellCoord(x + dx, y + dy);
                    if (PlayerGround.BuildingIdAt(world, outside) is not null || Math.Max(Math.Abs(outside.X - door.Doorstep.X), Math.Abs(outside.Y - door.Doorstep.Y)) <= 3) continue;
                    yield return (new CellCoord(x - origin.X, y - origin.Y), outside);
                }
            }
    }

    /// <summary>O par começou uma interação agora: os dois corpos nela (aceita) ou a lembrança da recusa marcada no instante.</summary>
    private static bool Talking(WorldState world, Npc a, Npc b) =>
        a.BodyTask is { Action: SocialInteractions.Action } mine && mine.Partner == b.Id.Value && b.BodyTask is { Action: SocialInteractions.Action } theirs && theirs.Partner == a.Id.Value
        || world.Relationships.TryGetValue(new RelationshipKey(a.Id, b.Id), out var rel) && rel.LastSocial is not null && rel.LastSocialMs == world.CurrentDate.TotalMilliseconds;

    [Fact]
    public void A_npc_in_a_room_starts_a_chat_with_the_housemate_who_walks_the_house_by_cell()
    {
        var (world, ctx, marina, rafael) = Home((w, h) => SameRoom(w, h, 2), seen: true); // a duas células: quem puxa a conversa vai até o outro
        long house = world.Buildings.Single().Id.Value;
        Assert.Null(marina.Interior); // ela anda pela casa por célula; ele está num cômodo: o caso que a regra antiga perdia
        Assert.Equal(house, PlayerGround.InsideBuilding(world, marina));

        Assert.True(SocialInteractions.TryInitiate(world, ctx, rafael), "Rafael, sozinho na sala, puxou conversa com Marina a duas células");
        Assert.True(rafael.BodyTask is { Action: SocialInteractions.Action, Doing: true } mine && mine.Partner == marina.Id.Value, "a conversa foi aceita e começou");
        // quem puxou foi até ela por dentro: segue no cômodo, ao lado, e não em cima dela nem na rua
        Assert.NotNull(rafael.Interior);
        Assert.Equal(house, PlayerGround.InsideBuilding(world, rafael));
        Assert.NotEqual(PlayerGround.PoseOf(world, marina), PlayerGround.PoseOf(world, rafael));
    }

    [Fact]
    public void The_housemate_who_walks_the_house_by_cell_also_starts_a_chat_with_the_one_in_a_room()
    {
        var (world, ctx, marina, rafael) = Home((w, h) => SameRoom(w, h, 1), seen: true);

        Assert.True(SocialInteractions.TryInitiate(world, ctx, marina), "Marina puxou conversa com Rafael no sofá ao lado");
        Assert.True(Talking(world, marina, rafael));
        Assert.Equal(world.Buildings.Single().Id.Value, PlayerGround.InsideBuilding(world, marina));
    }

    [Fact]
    public void Control_nobody_starts_a_chat_through_the_outside_wall()
    {
        var (world, ctx, marina, rafael) = Home(ThroughTheWall, seen: false);
        Assert.Null(PlayerGround.InsideBuilding(world, marina)); // ela está na rua, ele dentro, a uma célula com a parede no meio

        Assert.False(SocialInteractions.TryInitiate(world, ctx, rafael), "Rafael conversou com quem está na rua através da parede");
        Assert.False(SocialInteractions.TryInitiate(world, ctx, marina), "Marina conversou com quem está dentro através da parede");
        Assert.Null(rafael.BodyTask);
        Assert.Null(marina.BodyTask);
    }
}
