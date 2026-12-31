using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#210 com #1361: a pessoa crescida que alguém leva nos braços, no prédio em chamas. Desmaiada, sai com quem já a está levando, e ninguém a toma dele;
/// se ele fica parado, um vizinho entra e a busca; desperta, ela foge com as próprias pernas. Quem sai dos braços sai dos dois lados do vínculo.</summary>
public class FireInArmsTests
{
    private const int Step = 300_000;
    private static readonly FireRules Rules = FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0, GrowthPerStep = 0.1, HelpWill = 1, HelpWillAltruism = 1, WakePerStep = 1 };

    /// <summary>O jogador leva nos braços alguém de outra casa, dentro da casa em que mais gente dorme.</summary>
    private static (FireWorlds V, Building House, Npc Bearer, Npc Held) Scene(bool fainted)
    {
        var v = new FireWorlds(3, Rules);
        var house = v.SleepingHouse();
        long id = house.Id.Value, now = v.World.CurrentDate.TotalHours;
        var cell = PlayerGround.PoseOf(v.World, v.Sleepers(id).First());
        var grown = v.World.AliveNpcIndex.Alive.Where(n => n.AgeYears(v.World.CurrentDate) is >= 20 and <= 60 && n.City == house.City && n.Arms is null
            && PlayerGround.InsideBuilding(v.World, n) != id && FireCrew.Able(v.World, n)).Take(2).ToList();
        foreach (var npc in grown)
        {
            npc.ExitBuilding();
            Kidnapping.Put(npc, cell, now);
            npc.SetCurrentActionAtMs(ActionType.Idle, v.Ctx.CurrentMs);
        }

        var (bearer, held) = (grown[0], grown[1]);
        Assert.True(bearer.Incarnate("p1").IsSuccess);
        bearer.MarkPlayerCharacter("p1");
        bearer.ChooseCare(false);
        bearer.SetControlledAction(ActionType.Idle);
        if (fainted) held.SetBodyTask(new BodyTask(Fainting.FaintAction, v.Ctx.CurrentMs, v.Ctx.CurrentMs + 10 * Step));
        held.SetCarriedBy(bearer.Id.Value);
        bearer.SetArms(new ArmsLoad([held.Id.Value], 60_000) { Lifted = true });
        Assert.Equal(held, LiftedPeople.Held(v.World, bearer));
        Assert.NotNull(Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 100));
        return (v, house, bearer, held);
    }

    private static bool Sought(FireWorlds v, Npc held) => v.World.AliveNpcIndex.Alive.Any(n => n.BodyTask is { Action: FireCrew.Action, Use: FireRescue.Fetch or FireRescue.Carry } task && task.Partner == held.Id.Value);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nobody_takes_the_unconscious_from_who_is_already_carrying_them_out(bool walking)
    {
        var (v, _, bearer, held) = Scene(fainted: true);
        var at = bearer.CurrentLocation;
        bearer.SetFine(new FinePose(at.X * 1000L + 500, at.Y * 1000L + 500, walking ? 1000 : 0, 0, v.Ctx.CurrentMs));
        bool sought = false;
        for (int i = 0; i < 3; i++)
        {
            v.Clock.Tick(v.World, Step);
            sought |= Sought(v, held);
        }

        Assert.Equal(!walking, sought);
        Assert.Equal(walking, LiftedPeople.Held(v.World, bearer) == held);
        Assert.Equal(walking, held.CarriedBy is not null);
        Assert.Equal(walking, bearer.Arms is not null);
    }

    [Fact]
    public void Awake_in_the_arms_of_who_stands_still_they_run_out_and_the_arms_are_free()
    {
        var (v, house, bearer, held) = Scene(fainted: false);
        v.Clock.Tick(v.World, Step);
        v.Clock.Tick(v.World, Step);
        Assert.NotEqual(house.Id.Value, PlayerGround.InsideBuilding(v.World, held));
        Assert.Null(held.CarriedBy);
        Assert.Null(bearer.Arms);
        Assert.Equal(house.Id.Value, PlayerGround.InsideBuilding(v.World, bearer)); // sair é com o jogador
    }

    /// <summary>O aviso de colo do cliente é o da criança; a pessoa crescida tem o dela (<c>heldBy</c>).</summary>
    [Fact]
    public void The_grown_person_is_not_shown_as_a_child_in_arms()
    {
        var (v, _, bearer, held) = Scene(fainted: false);
        bearer.SetCurrentActionAtMs(ActionType.Travel, v.Ctx.CurrentMs);
        Assert.Equal(bearer, LiftedPeople.BearerOf(v.World, held));
        Assert.Null(ChildCare.ViewOf(v.World, bearer));
        Assert.Null(ChildCare.ViewOf(v.World, held));
    }
}
