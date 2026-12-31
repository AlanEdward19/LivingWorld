using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1452: a barra de atalhos fica com o personagem, no mundo salvo, e a mão leva o que se escolheu nela.</summary>
public class Hotbar1452Tests
{
    private static string?[] Bar(params string?[] first) => [.. first, .. new string?[Hotbar.Size - first.Length]];

    private static (WorldState World, PlayerService Service, Npc Npc) Playing()
    {
        var (world, _) = ScenarioRunner.Create(18, inventionRules: ScenarioRunner.DefaultInventionRules);
        world.UsePlayers(NoPace);
        var npc = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20);
        var service = new PlayerService(new AllEvents());
        Assert.True(service.Incarnate(world, npc.Id, "alan", PossessionMode.Full).IsSuccess);
        return (world, service, npc);
    }

    [Fact]
    public void The_bar_keeps_what_the_body_has_with_the_character_in_the_saved_world()
    {
        var a = PowerArena.Of(3, PowerArena.Power("raio", "\"combat.beam:luz:40:10\"", extra: "\"Forms\": [ { \"Id\": \"grande\" } ]"), "raio");
        string before = a.Hash();
        Assert.Null(PlayerService.Hotbar(a.World, "alan"));
        Assert.DoesNotContain("Hotbars", WorldSnapshot.Serialize(a.World)); // quem nunca arrumou a barra não muda o mundo salvo
        Assert.False(a.Service.SetHotbar(a.World, "alan", Bar("power:outro")).IsSuccess);
        Assert.False(a.Service.SetHotbar(a.World, "alan", ["power:raio"]).IsSuccess);
        Assert.False(a.Service.SetHotbar(a.World, "alan", Bar("item:4")).IsSuccess);
        Assert.Equal(before, a.Hash());
        var bar = Bar("power:raio", null, "form:grande", "power:raio"); // repetir pode
        Assert.True(a.Service.SetHotbar(a.World, "alan", bar).IsSuccess);
        var loaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(bar, loaded.Hotbars!.Bars.Single(b => b.NpcId == a.Hero.Id.Value).Slots);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(loaded));
    }

    [Theory]
    [InlineData(false)] // a maioria dos mundos: sem a regra da carga a coisa sumia da mão
    [InlineData(true)]
    public void What_was_carried_goes_to_the_hand_and_back_and_the_slot_survives_the_last_unit(bool cargo)
    {
        var (world, service, npc) = Playing();
        if (cargo) world.UseInvention(new LivingWorld.Domain.Invention.CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules));
        int food = world.EconomyRules.FoodResourceId;
        int had = world.Invention!.CarriedQuantity(npc.Id.Value, food);
        world.Invention.Carry(npc.Id.Value, food, 2);
        Assert.True(service.SetHotbar(world, "alan", Bar($"item:{food}")).IsSuccess);
        Assert.False(service.Hand(world, "alan", "hold", 999).IsSuccess);
        Assert.True(service.Hand(world, "alan", "hold", food).IsSuccess);
        Assert.Equal((food, (long)had + 2), Hands.Of(world, npc));
        Assert.False(Hands.PickUp(world, npc, new ResourceType(3), 1, 5).IsSuccess); // uma coisa por vez na mão
        npc.SetHunger(5, world.CurrentDate.TotalHours);
        Assert.True(service.Hand(world, "alan", "use").IsSuccess);
        Assert.True(npc.HungerAt(world.CurrentDate.TotalHours) > 5);
        Assert.Equal((long)had + 1, Hands.Of(world, npc).Quantity);
        npc.SetHunger(100, world.CurrentDate.TotalHours);
        Assert.Contains("sem fome", service.Hand(world, "alan", "use").Error); // e a unidade fica
        Assert.Equal((long)had + 1, Hands.Of(world, npc).Quantity);
        Assert.True(service.Hand(world, "alan", "stow").IsSuccess);
        Assert.False(Hands.Busy(world, npc));
        Assert.Equal(had + 1, world.Invention.CarriedQuantity(npc.Id.Value, food));
        world.Invention.Carry(npc.Id.Value, food, -(had + 1));
        Assert.True(service.SetHotbar(world, "alan", Bar(null, $"item:{food}")).IsSuccess); // acabou, mas já estava na barra
        Assert.False(service.Hand(world, "alan", "hold", food).IsSuccess);
    }

    [Fact]
    public void A_work_load_is_never_put_in_the_bag()
    {
        var (world, service, npc) = Playing();
        int food = world.EconomyRules.FoodResourceId;
        world.Invention!.Carry(npc.Id.Value, food, 1);
        Assert.True(Hands.PickUp(world, npc, new ResourceType(3), 2, 2, Hands.Work).IsSuccess);
        Assert.Contains("mãos cheias", service.Hand(world, "alan", "hold", food).Error);
        Assert.Equal((3, 2L), Hands.Of(world, npc));
    }
}
