using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1085: quem dorme ou está longe não vê o que o corpo tomado faz; quem está onde ele devia estar nota a falta, e quem dormia dá pela cama vazia ao acordar.</summary>
public class PossessionAbsence1085Tests
{
    private static readonly CellCoord Far = new(1, 1);

    /// <summary>De noite, o corpo e um familiar adulto em casa; todo o resto da vila longe.</summary>
    private static (PowerArena A, Npc Kin, CellCoord Home) Night()
    {
        for (ulong seed = 1; ; seed++)
        {
            var a = Of(seed, Power("comum"), "comum");
            if (a.Hero.Household is not { } id || a.World.FindHousehold(id) is not { IsHomeless: false } home
                || home.Members.Select(a.World.FindNpc).FirstOrDefault(n => n is { IsAlive: true } && n.Id != a.Hero.Id && n.AgeYears(a.World.CurrentDate) >= 18) is not { } kin) continue;
            while (a.World.CurrentDate.Hour != 1) a.World.CurrentDate = a.World.CurrentDate.AddHours(1);
            foreach (var n in a.World.Npcs.Where(n => n.IsAlive)) Place(a.World, n, Far);
            Place(a.World, a.Hero, home.Location);
            Place(a.World, kin, home.Location);
            return (a, kin, home.Location);
        }
    }

    private static void Does(Npc npc, ActionType action, WorldState world) => npc.SetCurrentActionAtMs(action, world.CurrentDate.TotalMilliseconds);

    private static Suspicion? Felt(PowerArena a, Npc who) => a.World.Possession?.Suspicions.FirstOrDefault(s => s.Observer == who.Id.Value && s.Body == a.Hero.Id.Value);

    /// <summary>Um ato estranho fora do costume da hora.</summary>
    private static void Odd(PowerArena a, ActionType action = ActionType.Work)
    {
        Does(a.Hero, action, a.World);
        PossessionWitness.OnAction(a.World, a.Ctx, a.Hero, action);
    }

    [Fact]
    public void Who_is_awake_beside_it_notices_and_who_is_far_does_not()
    {
        var (a, kin, _) = Night();
        Does(kin, ActionType.Idle, a.World);
        Odd(a);
        Assert.True(Felt(a, kin)!.Value > 0);

        (a, kin, _) = Night();
        Place(a.World, kin, Far);
        Does(kin, ActionType.Idle, a.World);
        PossessionWitness.OnOrder(a.World, a.Ctx, a.Hero, 40); // um ato, e não uma falta
        Assert.Null(Felt(a, kin));
    }

    [Fact]
    public void Who_sleeps_sees_nothing_then_and_on_waking_finds_the_bed_empty_even_after_saving_and_opening()
    {
        var (a, kin, _) = Night();
        Does(kin, ActionType.Sleep, a.World);
        Place(a.World, a.Hero, Far);
        Odd(a);
        Odd(a);
        var night = Felt(a, kin)!;
        Assert.Equal(0, night.Value);
        Assert.True(night.Overnight > 0);

        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(night.Overnight, back.Possession!.Suspicions.Single(s => s.Observer == kin.Id.Value).Overnight);

        PossessionWitness.TellLater(a.World, a.Ctx, kin.Id.Value, a.World.CurrentDate.TotalMilliseconds, a.Hero.Id.Value);
        Assert.Equal(0, night.Value); // ainda dorme
        double owed = night.Overnight;
        Does(kin, ActionType.Idle, a.World);
        PossessionWitness.TellLater(a.World, a.Ctx, kin.Id.Value, a.World.CurrentDate.TotalMilliseconds, a.Hero.Id.Value);
        Assert.Equal((owed, 0.0), (night.Value, night.Overnight));
    }

    [Fact]
    public void Who_is_awake_at_home_misses_who_should_be_there_and_who_is_not_there_does_not()
    {
        var (a, kin, home) = Night();
        Place(a.World, a.Hero, Far);
        Does(kin, ActionType.Idle, a.World);
        Assert.True(PossessionAbsence.Misses(a.World, kin, a.Hero, ActionType.Sleep, together: true) > 0);
        Odd(a);
        Assert.True(Felt(a, kin)!.Value > 0);

        Place(a.World, kin, new CellCoord(home.X + 40 < a.World.Map.Width ? home.X + 40 : home.X - 40, home.Y));
        Assert.Equal(0, PossessionAbsence.Misses(a.World, kin, a.Hero, ActionType.Sleep, together: true));
    }
}
