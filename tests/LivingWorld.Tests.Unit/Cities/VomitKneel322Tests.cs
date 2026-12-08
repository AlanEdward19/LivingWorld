using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#322: vomitar é ajoelhar diante do vaso, de frente para ele — o dado do uso diz a pose (<c>vomit</c>), o lugar (à frente do assento) e o giro (180°), e o motor
/// põe o corpo ali igual para o jogador e para o NPC (<see cref="ObjectUsage.Resolve"/>). Antes o uso declarava sentar no vaso (pose e lugar do <c>toilet</c>) e o cliente
/// só disfarçava o NPC de dentro; o corpo do jogador sentava.</summary>
public class VomitKneel322Tests
{
    [Fact]
    public void Vomiting_puts_the_body_on_its_knees_in_front_of_the_toilet_facing_it()
    {
        var run = Couple(body: true, 7, 275);
        var world = run.World;
        var house = world.FindBuilding(world.FindHousehold(run.Marina.Household!.Value)!.Dwelling!.Value)!;
        int piece = HomeFurniture.Of(house, world.ObjectCatalog!).ToList().FindIndex(p => p.Id == "toilet");
        Assert.True(piece >= 0, "o sandbox tem vaso");

        var seat = ObjectUsage.Resolve(world, house.Id.Value, piece, "toilet").Value!;
        var kneel = ObjectUsage.Resolve(world, house.Id.Value, piece, "vomit").Value!;

        Assert.Equal("vomit", kneel.Use.Pose);
        Assert.Equal(180.0, Math.Abs(((kneel.Facing - seat.Facing) % 360 + 360) % 360), 3); // de frente para o vaso: o contrário de quem senta
        // à frente do assento (para onde quem senta olha), meio metro de chão: de joelhos, não sentado
        double turns = (seat.Facing - seat.Use.Facing) / 360.0;
        double aheadX = DeterministicMath.SinTurns(turns), aheadY = DeterministicMath.CosTurns(turns);
        double dx = kneel.FineX - seat.FineX, dy = kneel.FineY - seat.FineY;
        double forwardM = (dx * aheadX + dy * aheadY) / FinePose.PerCell * world.Players.CellM;
        Assert.True(forwardM > 0.3, $"ajoelhado à frente do assento ({forwardM:0.00} m)");
        Assert.Equal(kneel.Building.Id, seat.Building.Id);
        Assert.Equal(kneel.Floor, seat.Floor);
    }
}
