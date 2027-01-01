using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1461: o corpo não some: é achado, levado, velado e enterrado; sem ninguém, a cidade cuida; numa terra vazia ficam os restos.</summary>
public partial class Burial1461Tests
{
    private static PowerArena Arena(LyingDeadRules? rules = null) => Of(3, Power("nada"), "nada", 2, rules: r => r with { Dead = rules });

    private static CellCoord Kill(PowerArena a)
    {
        var o = Clearing(a, 15, 7);
        a.ClearOutdoors(o, 90);
        Place(a.World, a.Hero, new CellCoord(o.X + 1, o.Y + 3));
        Place(a.World, a.Other, new CellCoord(o.X + 3, o.Y + 3));
        a.Fast(0);
        NpcDeath.Apply(a.World, a.Ctx, a.Other, WorldEventKind.Homicide, "golpe", a.Hero.Id);
        return new CellCoord(o.X + 3, o.Y + 3);
    }

    private static Npc Near(PowerArena a, CellCoord cell, int cells = 6)
    {
        var near = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18 && n.City == a.Other.City);
        Place(a.World, near, new CellCoord(cell.X + cells, cell.Y));
        a.World.ReplaceNpcWakeAtMs(near.Id.Value, a.World.CurrentDate.TotalMilliseconds + 20 * 60_000);
        return near;
    }

    private static void Until(PowerArena a, Func<bool> done, int delta, int ticks)
    {
        Assert.True(a.Service.SetTickDelta(a.World, "admin", delta).IsSuccess);
        for (int i = 0; i < ticks && !done(); i++) a.Clock.Tick(a.World, delta);
    }

    private static Burial? Mine(PowerArena a) => Burials.Of(a.World, a.Other.Id.Value);

    private static void CallOffTheWake(PowerArena a)
    {
        foreach (var n in a.World.Npcs.Where(n => n.IsAlive && n.Invitation is not null)) n.Invite(null);
    }

    [Fact]
    public void Who_lifts_the_body_walks_with_it_and_a_grave_with_the_name_is_left()
    {
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = 1 });
        var near = Near(a, Kill(a));
        CallOffTheWake(a);
        Until(a, () => Mine(a) is not null, 250, 2000);
        var carried = Mine(a)!;
        Assert.Null(a.World.LyingDead); // saiu do chão
        Assert.Equal((BurialStage.Carried, (long?)near.Id.Value), (carried.Stage, carried.Bearer));
        var places = new HashSet<(long, long)>();
        Until(a, () => { places.Add((Mine(a)!.X, Mine(a)!.Y)); return Mine(a)!.Stage == BurialStage.Grave; }, 250, 6000);
        var grave = Mine(a)!;
        Assert.Equal(BurialStage.Grave, grave.Stage);
        Assert.True(places.Count >= 5, $"foi de braço em braço, não de repente: {places.Count}");
        Assert.Equal(a.Other.Name, grave.Name);
        Assert.Contains(grave.Marker, BurialRite.Markers);
        Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.Buried && e.Payload!.StartsWith($"{a.Other.Id.Value}|{near.Id.Value}|"));
        Assert.Null(PlayerGround.BuildingIdAt(a.World, new CellCoord((int)(grave.X / 1000), (int)(grave.Y / 1000))));
    }

    [Fact]
    public void Called_to_a_wake_they_take_the_body_there_and_bury_it_when_it_ends()
    {
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = 1 });
        var cell = Kill(a);
        var near = Near(a, cell);
        CallOffTheWake(a);
        long hour = a.World.CurrentDate.TotalHours;
        near.Invite(new Invitation(CustomKind.Funeral, cell.X + 5, cell.Y + 2, hour + 1, hour + 2, 1, a.Other.Id.Value));
        Until(a, () => Mine(a)?.Stage == BurialStage.Wake, 1000, 1200);
        var wake = Mine(a)!;
        Assert.Equal(BurialStage.Wake, wake.Stage);
        Assert.Null(wake.Bearer);
        Assert.InRange(Math.Abs(wake.X / 1000 - (cell.X + 5)), 0, 1);
        Until(a, () => Mine(a)!.Stage == BurialStage.Grave, 60_000, 60 * 40);
        Assert.Equal(BurialStage.Grave, Mine(a)!.Stage);
        Assert.True(Mine(a)!.RestedMs >= (hour + 2) * 3_600_000L, "só depois do velório");
    }

    [Fact]
    public void Nobody_takes_it_and_the_city_buries_them_and_in_an_empty_land_only_remains_are_left()
    {
        foreach (bool empty in new[] { false, true })
        {
            var a = Arena(new LyingDeadRules { Hours = 1, TakeAfterMinutes = 600 });
            Kill(a);
            var body = a.World.LyingDead![0];
            if (empty) foreach (var n in a.World.Npcs.Where(n => n.IsAlive).ToList()) n.Die(a.World.CurrentDate);
            if (empty) foreach (var n in a.World.Npcs) a.World.AliveNpcIndex.OnDied(n);
            LyingBodies.Forget(a.World, body.NpcId);
            Burials.LeftAlone(a.World, a.Ctx, body, a.Other, body.UntilMs);
            if (!empty) Place(a.World, a.Hero, new CellCoord(LyingBodies.CellOf(body).X + 90, LyingBodies.CellOf(body).Y)); // ninguém à vista
            if (!empty) Until(a, () => Mine(a)!.Stage == BurialStage.Grave, 60_000, 60 * 30);
            Assert.Equal(empty ? BurialStage.Remains : BurialStage.Grave, Mine(a)!.Stage);
            Assert.Equal("mound", Mine(a)!.Marker);
        }
    }

    [Fact]
    public void Who_passes_finds_the_body_once_and_who_loved_them_weeps_beside_it()
    {
        var a = Arena();
        var cell = Kill(a);
        var kin = Near(a, cell, 5);
        var bond = a.World.GetOrCreateRelationship(new RelationshipKey(kin.Id, a.Other.Id), 0);
        bond.Shift(RelationshipAxis.Trust, 95 - bond.Trust);
        bond.Shift(RelationshipAxis.Affection, 95 - bond.Affection);
        Until(a, () => kin.Combat?.Shaken is not null, 250, 60);
        Assert.Equal(CombatReaction.Mourn, kin.Combat!.Shaken!.How);
        Assert.Contains(kin.Id.Value, a.World.LyingDead![0].Seen!);
        Until(a, () => false, 250, 80);
        var at = PlayerGround.PoseOf(a.World, kin);
        Assert.InRange(Math.Max(Math.Abs(at.X - cell.X), Math.Abs(at.Y - cell.Y)), 0, 1);
        Assert.Contains(a.World.CanonicalMemories.Concat(a.World.VolatileMemories), m => m.OwnerId == kin.Id && m.Content.Contains("encontrou o corpo"));
        Assert.Empty(Aftershock.Found(a.World, a.Ctx, a.Other, a.World.LyingDead![0], a.World.CurrentDate.TotalMilliseconds)); // uma vez só
    }

    [Fact]
    public void Graves_are_saved_kept_side_by_side_and_only_as_many_as_the_world_keeps()
    {
        var a = Arena(new LyingDeadRules { MaxGraves = 2 });
        Kill(a);
        var body = a.World.LyingDead![0];
        LyingBodies.Forget(a.World, body.NpcId);
        var dead = a.World.Npcs.Where(n => n.Id != a.Hero.Id && n.City == a.Other.City).Take(3).ToList();
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 3_600_000).IsSuccess); // de hora em hora o caminho inteiro cabe no passo
        foreach (var n in dead) Burials.LeftAlone(a.World, a.Ctx, body with { NpcId = n.Id.Value }, n, body.UntilMs);
        Assert.Equal(dead.Skip(1).Select(n => n.Id.Value), a.World.Graves!.Select(b => b.NpcId)); // o mais antigo se perdeu
        Assert.Equal(2, a.World.Graves!.Select(b => (b.X, b.Y)).Distinct().Count());
        Assert.InRange(Math.Abs(a.World.Graves![0].X - a.World.Graves![1].X), 0, 4000);
        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.World.Graves, restored.Graves);
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(restored));
    }

    [Fact]
    public void Rites_follow_the_culture_and_a_wrong_mark_is_refused()
    {
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = 1, Rites = [new("cairn") { Wake = false }] });
        Near(a, Kill(a));
        Until(a, () => Mine(a)?.Stage == BurialStage.Grave, 1000, 2000);
        Assert.Equal((BurialStage.Grave, "cairn"), (Mine(a)!.Stage, Mine(a)!.Marker));
        Assert.Contains("Rites", new LyingDeadRules { Rites = [new("plastico")] }.Validate());
    }
}
