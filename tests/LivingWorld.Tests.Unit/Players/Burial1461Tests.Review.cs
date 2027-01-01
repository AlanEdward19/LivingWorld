using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1460/#1461: os casos da revisão independente da PR 1485, um teste por ponto.</summary>
public partial class Burial1461Tests
{
    private static long Now(PowerArena a) => a.World.CurrentDate.TotalMilliseconds;

    private static void Blow(PowerArena a, Npc by, Npc who, int harm = 12)
    {
        PlayerCombat.NoteIncoming(who, CombatOutcome.Hit, harm, by.Id.Value, Now(a));
        PlayerCombat.React(a.World, a.Ctx, who, by, Now(a));
    }

    private static bool Shaken(PowerArena a, Npc npc) => Aftershock.Of(a.World, npc) is not null;

    // 1. quem leva, ou vai buscar, apanha e larga o serviço
    [Fact]
    public void Who_carries_the_body_and_is_struck_leaves_it_there_and_later_it_is_taken_on()
    {
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = 1 });
        var near = Near(a, Kill(a));
        CallOffTheWake(a);
        Until(a, () => Mine(a)?.Bearer is not null, 250, 2000);
        Until(a, () => false, 250, 16);
        Assert.Equal(near.Id.Value, Mine(a)!.Bearer);
        var at = PlayerGround.PoseOf(a.World, near);
        Place(a.World, a.Hero, new CellCoord(at.X, at.Y + 1));
        Blow(a, a.Hero, near);
        Until(a, () => Mine(a)!.Bearer != near.Id.Value, 250, 12);
        var left = Mine(a)!;
        Assert.NotEqual(near.Id.Value, left.Bearer); // ninguém, ou outro que ainda vem a pé
        Assert.InRange(Math.Max(Math.Abs(left.X / 1000 - at.X), Math.Abs(left.Y / 1000 - at.Y)), 0, 1);
        Assert.True(Shaken(a, near));
        Until(a, () =>
        {
            var now = Mine(a)!;
            bool held = now.Bearer is { } id && Burials.Holds(a.World, now, a.World.FindNpc(new NpcId(id))!);
            Assert.True(held || (now.X, now.Y) == (left.X, left.Y), "não anda sozinho");
            return held;
        }, 250, 60);
        Until(a, () => Mine(a)!.Bearer is not null, 1000, 3600);
        Assert.NotNull(Mine(a)!.Bearer); // outro, ou ele já refeito, volta para o buscar
    }

    [Fact]
    public void Who_goes_to_fetch_the_body_and_is_struck_gives_up_the_errand()
    {
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = 1 });
        var near = Near(a, Kill(a), 12);
        LyingBodies.Take(a.World, a.Ctx, a.World.LyingDead![0], a.Other, Now(a));
        Assert.Equal(near.Id.Value, a.World.LyingDead![0].Taker);
        var at = PlayerGround.PoseOf(a.World, near);
        Place(a.World, a.Hero, new CellCoord(at.X + 1, at.Y));
        Blow(a, a.Hero, near);
        Until(a, () => a.World.LyingDead![0].Taker is null, 250, 8);
        Assert.Null(a.World.LyingDead![0].Taker);
        Assert.True(Shaken(a, near));
    }

    // 2. um corpo por pessoa, e nenhum salto
    [Fact]
    public void Who_already_carries_one_body_is_not_given_another()
    {
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = 1 });
        var cell = Kill(a);
        var near = Near(a, cell);
        CallOffTheWake(a);
        Until(a, () => Mine(a)?.Bearer is not null, 250, 2000);
        var second = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != near.Id && n.AgeYears(a.World.CurrentDate) >= 18);
        Place(a.World, second, new CellCoord(cell.X, cell.Y + 1));
        NpcDeath.Apply(a.World, a.Ctx, second, WorldEventKind.Death);
        LyingBodies.Take(a.World, a.Ctx, a.World.LyingDead![0], second, Now(a));
        Assert.NotEqual(near.Id.Value, a.World.LyingDead![0].Taker);
        Assert.True(Burials.Serves(a.World, near.Id.Value));
    }

    [Fact]
    public void In_sight_of_someone_the_body_never_jumps_and_the_graves_are_not_rewritten_at_each_step()
    {
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = 1, Rites = [new("wood") { Wake = false }] });
        var cell = Kill(a);
        Near(a, cell);
        a.World.SetGraves([new Burial(999_999, "Antiga", a.Other.City.Value, 1, (cell.X + 25) * 1000L, cell.Y * 1000L, BurialStage.Grave) { Marker = "wood" }]);
        var graves = a.World.Graves;
        Until(a, () => Mine(a) is not null, 250, 2000);
        var last = Mine(a)!;
        int steps = 0;
        Until(a, () =>
        {
            var is_ = Mine(a)!;
            if (is_.Stage == BurialStage.Carried) Assert.Same(graves, a.World.Graves);
            Assert.InRange(Math.Max(Math.Abs(is_.X - last.X), Math.Abs(is_.Y - last.Y)), 0, 3000);
            steps += is_ != last ? 1 : 0;
            last = is_;
            return is_.Stage == BurialStage.Grave;
        }, 250, 8000);
        Assert.Equal(BurialStage.Grave, last.Stage);
        Assert.True(steps > 5);
    }

    [Fact]
    public void With_the_way_to_the_ground_closed_they_choose_ground_that_can_be_reached()
    {
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = 1 });
        var cell = Kill(a);
        Near(a, cell);
        CallOffTheWake(a);
        Until(a, () => Mine(a) is not null, 250, 2000);
        a.World.SetBurials([Mine(a)! with { ToX = -60, ToY = cell.Y }]); // fora do mapa: nenhum caminho chega lá
        var last = Mine(a)!;
        int most = 0;
        Until(a, () =>
        {
            var now = Mine(a)!;
            most = Math.Max(most, now.Tries);
            Assert.InRange(Math.Max(Math.Abs(now.X - last.X), Math.Abs(now.Y - last.Y)), 0, 3000); // e nunca salta
            last = now;
            return now.Stage == BurialStage.Grave;
        }, 250, 4 * 60 * 45);
        Assert.Equal(BurialStage.Grave, last.Stage);
        Assert.Equal(2, most);
        Assert.True(PlayerGround.Walkable(a.World, new CellCoord((int)(last.X / 1000), (int)(last.Y / 1000))));
    }

    [Fact]
    public void When_no_ground_can_be_reached_nobody_tries_again_and_it_is_buried_only_out_of_sight()
    {
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = 1 });
        var cell = Kill(a);
        var near = Near(a, cell);
        CallOffTheWake(a);
        Until(a, () => Mine(a) is not null, 250, 2000);
        a.World.SetBurials([Mine(a)! with { Bearer = null, Tries = 4 }]);
        PlayerCommands.WakeNow(a.World, near);
        Burials.Call(a.World, a.Ctx, Mine(a)!, Now(a));
        Until(a, () => false, 1000, 60 * 12); // o jogador olha
        Assert.Equal((BurialStage.Carried, (long?)null), (Mine(a)!.Stage, Mine(a)!.Bearer));
        Place(a.World, a.Hero, new CellCoord(1, 1));
        foreach (var n in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id))
        {
            n.SetCurrentAction(ActionType.Sleep, a.World.CurrentDate.TotalHours);
            a.World.ReplaceNpcWakeAtMs(n.Id.Value, Now(a) + 20 * 60_000);
        }
        Until(a, () => Mine(a)!.Stage == BurialStage.Grave, 1000, 60 * 12);
        Assert.Equal(BurialStage.Grave, Mine(a)!.Stage);
    }

    [Fact]
    public void At_the_end_of_the_deadline_the_body_stays_while_someone_looks()
    {
        var a = Arena(new LyingDeadRules { Hours = 1, TakeAfterMinutes = 600 });
        Kill(a); // o jogador está a dois passos, acordado
        Until(a, () => false, 10_000, 6 * 65);
        Assert.Single(a.World.LyingDead!);
    }

    // 3. morador contra morador: o abalo é do tamanho do golpe
    [Fact]
    public void Struck_by_a_townsperson_the_shock_is_as_big_as_the_blow()
    {
        var a = Arena();
        var cell = Kill(a);
        var near = Near(a, cell);
        Place(a.World, a.Hero, new CellCoord(cell.X + 5, cell.Y));
        var brawler = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != near.Id && n.AgeYears(a.World.CurrentDate) >= 18);
        Place(a.World, brawler, new CellCoord(cell.X + 7, cell.Y));
        near.SetHealth(100);
        var (harm, lethal) = Violence.Fight(a.World, a.Ctx, brawler, near, "rua", a.World.Rng.OneShot("rua"));
        Assert.True(harm > 0 && !lethal);
        Assert.Equal((harm, brawler.Id.Value), (near.Combat!.LastIncomingDamage, near.Combat.LastIncomingBy));
        Assert.True(near.Combat.Shaken!.UntilMs - near.Combat.Shaken.SinceMs > 54_000, "o mínimo é 54 s");
    }

    // 4. quem ainda não anda não foge; quem o tem no colo foge com ele
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_baby_does_not_run_and_who_holds_it_reacts_for_it(bool held)
    {
        var a = Arena();
        var cell = Kill(a);
        var near = Near(a, cell);
        var baby = Baby(a, new CellCoord(cell.X + 6, cell.Y), near);
        if (held) ChildCare.Lift(a.World, near, baby, a.Ctx.CurrentTick);
        Place(a.World, a.Hero, new CellCoord(cell.X + 5, cell.Y));
        var from = PlayerGround.PoseOf(a.World, baby);
        Blow(a, a.Hero, baby, 5);
        Assert.Null(baby.Combat!.Shaken);
        Assert.Equal(CombatReaction.Cower, baby.Combat.Reaction);
        Assert.DoesNotContain(baby.Id.Value, Aftershock.Found(a.World, a.Ctx, a.Other, a.World.LyingDead![0], Now(a)));
        if (!held) Assert.Equal(from, PlayerGround.PoseOf(a.World, baby));
        else
        {
            Assert.Contains(near.Combat!.Shaken!.How, new[] { CombatReaction.Flee, CombatReaction.CallHelp, CombatReaction.Cower });
            Until(a, () => false, 250, 8);
            Assert.Equal(near.Id.Value, baby.CarriedBy);
            Assert.Equal(PlayerGround.PoseOf(a.World, near), PlayerGround.PoseOf(a.World, baby));
            Assert.NotEqual(from, PlayerGround.PoseOf(a.World, near));
        }
    }

    private static Npc Baby(PowerArena a, CellCoord at, Npc mother)
    {
        var w = a.World;
        var child = new Npc(w.NextNpcIdAndAdvance(), "filho", Sex.Male, w.CurrentDate.AddYears(-1).AddDays(30), new CultureId(1), at, mother.Id, null, household: null, health: 100,
            personality: mother.Personality, profession: new ProfessionType(1), currentLocation: at, city: mother.City);
        child.SetBody(0.8, 12, 4);
        w.AddNpc(child);
        w.ReplaceNpcWake(child.Id.Value, w.CurrentDate.TotalHours + 1);
        var home = w.FindHousehold(mother.Household!.Value)!;
        home.AddMember(child.Id);
        child.JoinHousehold(home.Id);
        return child;
    }

    // 5. o túmulo dura mais do que a ficha de quem morreu
    [Fact]
    public void The_grave_is_still_shown_with_the_name_after_the_record_is_archived_and_the_world_reopened()
    {
        var a = Arena();
        Kill(a);
        a.World.SetLyingDead(null);
        a.World.SetGraves([new Burial(a.Other.Id.Value, a.Other.Name, a.Other.City.Value, 1, 2500, 3500, BurialStage.Grave) { Marker = "stone" }]);
        a.World.RemoveNpc(a.Other.Id);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        var shown = Assert.Single(LyingVisual.In(new ObservableContext(reopened), _ => true));
        Assert.Equal((a.Other.Name, "grave", "stone"), (shown.Observable.Name, shown.Stage, shown.Marker));
    }

    // 6. quem matou não «acha» o corpo
    [Theory]
    [InlineData(0, CombatReaction.Flee)]
    [InlineData(100, CombatReaction.CallHelp)]
    public void The_killer_does_not_find_the_body_he_made(int altruism, CombatReaction how)
    {
        var a = Arena();
        var o = Kill(a);
        a.World.SetLyingDead(null);
        var killer = Near(a, o, 4);
        killer.ImprintPersonality(killer.Personality with { Altruism = altruism, EmotionalStability = altruism, Loyalty = 50 });
        var victim = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != killer.Id && n.AgeYears(a.World.CurrentDate) >= 18);
        Place(a.World, victim, new CellCoord(o.X + 5, o.Y));
        NpcDeath.Apply(a.World, a.Ctx, victim, WorldEventKind.Homicide, killer: killer.Id);
        Assert.Equal(how, killer.Combat!.Shaken!.How);
        Assert.Contains(killer.Id.Value, a.World.LyingDead![0].Seen!);
        var from = PlayerGround.PoseOf(a.World, killer);
        Until(a, () => false, 250, 40);
        Assert.DoesNotContain(a.World.CanonicalMemories.Concat(a.World.VolatileMemories), m => m.OwnerId == killer.Id && m.Content.Contains("encontrou o corpo"));
        if (how == CombatReaction.Flee) Assert.NotEqual(from, PlayerGround.PoseOf(a.World, killer));
    }

    // 7. de cama não corre; ninguém ergue casa sobre um túmulo
    [Fact]
    public void Who_is_ill_in_bed_and_is_struck_does_not_get_up_and_run()
    {
        var a = Arena();
        var near = Near(a, Kill(a));
        a.World.AddInfection(new Infection(near.Id, 1, a.World.CurrentDate.TotalHours + 200) { Symptomatic = true, Bedridden = true });
        var at = PlayerGround.PoseOf(a.World, near);
        Place(a.World, a.Hero, new CellCoord(at.X + 1, at.Y));
        Blow(a, a.Hero, near);
        Until(a, () => false, 250, 12);
        Assert.Equal(at, PlayerGround.PoseOf(a.World, near));
        Assert.Null(near.Combat!.Shaken);
    }

    [Fact]
    public void No_house_is_placed_over_a_grave()
    {
        var a = Arena();
        var cell = Kill(a);
        CellCoord[] plan = [new(0, 0), new(1, 0)];
        bool Fits() => GroundGuard.WithMines(null, a.World)?.Allows(plan, new CellCoord(cell.X - 1, cell.Y), [], null) ?? true;
        Assert.True(Fits());
        a.World.SetGraves([new Burial(1, "Ana", a.Other.City.Value, 1, cell.X * 1000L + 500, cell.Y * 1000L + 500, BurialStage.Grave)]);
        Assert.False(Fits());
    }

    [Fact]
    public void No_house_grows_over_a_grave()
    {
        var world = Cities.Playtest13Tests.Couple(body: false).World;
        var home = world.ObjectCatalog!.Home!;
        var building = world.Buildings.First(b => b.Position is not null && HomeCommands.ExtendOptions(world, b, home).Any(s => s.Cells.Count > 0));
        CellCoord First() => HomeCommands.ExtendOptions(world, building, home).SelectMany(s => s.Cells).Select(c => new CellCoord(c.X, c.Y)).First();
        var free = First();
        var origin = building.Position!.Value;
        world.SetGraves([new Burial(1, "Ana", world.Cities[0].Id.Value, 1, (origin.X + free.X) * 1000L + 500, (origin.Y + free.Y) * 1000L + 500, BurialStage.Grave)]);
        Assert.DoesNotContain(HomeCommands.ExtendOptions(world, building, home).SelectMany(s => s.Cells), c => (c.X, c.Y) == (free.X, free.Y));
    }

    // o que o jogador pode fazer para matar: em todos o corpo fica
    [Theory]
    [InlineData("golpe")]
    [InlineData("poder")]
    [InlineData("choque")]
    [InlineData("vento")]
    public void Whatever_the_player_kills_with_the_body_is_left(string way)
    {
        var a = Of(3, Power("nada"), "nada", 2, rules: r => r with { Impact = new BodyImpactRules() });
        var o = PowerClimbTests.Clearing(a, 15, 7);
        a.ClearOutdoors(o, 90);
        Place(a.World, a.Hero, new CellCoord(o.X + 1, o.Y + 3));
        Place(a.World, a.Other, new CellCoord(o.X + 2, o.Y + 3));
        a.Fast(0);
        var (w, ctx) = (a.World, a.Ctx);
        if (way == "golpe") { a.Other.SetHealth(2); Violence.Fight(w, ctx, a.Hero, a.Other, "jogador", w.Rng.OneShot("golpe")); }
        else if (way == "poder") PowerCombat.Hit(w, ctx, a.Hero, a.Other, "impacto", 5000, Now(a));
        else if (way == "vento") Impacts.WindBurn(w, ctx, a.Other, a.Hero, 500);
        else
        {
            Impacts.Push(w, ctx, a.Other, 1, 0, Impacts.MassKg(w, a.Other) * 90, Impacts.Body, a.Hero, defended: false, shockMps: 90);
            Until(a, () => !a.Other.IsAlive, 50, 400);
        }
        Assert.False(a.Other.IsAlive);
        Assert.Equal(a.Other.Id.Value, Assert.Single(w.LyingDead!).NpcId);
        Until(a, () => false, 250, 40);
        Assert.Single(w.LyingDead!); // não some aos olhos de quem matou
    }
}
