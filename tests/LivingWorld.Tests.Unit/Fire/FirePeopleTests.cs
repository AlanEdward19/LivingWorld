using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#210 (segunda revisão): cada um acorda por si, quem não anda sai com quem foi buscá-lo, o preso por poder não larga tudo, o que se viveu vira
/// decisão, quem mata com fogo responde por homicídio e o fogão só pega onde há quem cozinhe.</summary>
public class FirePeopleTests
{
    private const int Step = 300_000;
    private static readonly FireRules Alone = FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0 };

    private static double Age(FireWorlds v, Npc n) => n.AgeYears(v.World.CurrentDate);

    /// <summary>A casa em que dormem ao menos dois adultos capazes e uma criança pequena, na primeira semente que a tem.</summary>
    private static (FireWorlds V, Building House, Npc Child) Family(FireRules rules, int children = 1)
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var v = new FireWorlds(seed, rules);
            foreach (var house in v.World.Buildings.Where(b => b.Position is not null))
            {
                var asleep = v.Sleepers(house.Id.Value).ToList();
                var small = asleep.Where(n => Age(v, n) < 5).ToList();
                if (small.Count >= children && asleep.Count(n => FireCrew.CanFight(v.World, rules, n)) >= 1) return (v, house, small[0]);
            }
        }

        throw new InvalidOperationException("nenhuma casa com criança pequena e adulto");
    }

    // ---------------------------------------------------------------- acordar

    [Fact]
    public void Each_sleeper_wakes_on_their_own_and_children_sleep_deeper_than_adults()
    {
        int split = 0, adults = 0, adultsUp = 0, children = 0, childrenUp = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var v = new FireWorlds(seed, Alone with { WakePerStep = 0.3, NoticeCells = 0, VoiceWake = 0 });
            var house = v.SleepingHouse();
            var asleep = v.Sleepers(house.Id.Value).ToList();
            Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 60);
            v.Clock.Tick(v.World, Step);
            v.Clock.Tick(v.World, 1_000);
            bool Woke(Npc n) => n.CurrentAction != ActionType.Sleep && Fires.Holds(n) && n.BodyTask!.Use != FireRescue.Carried;
            int up = asleep.Count(Woke);
            if (up > 0 && up < asleep.Count) split++;
            foreach (var n in asleep)
                if (Age(v, n) >= 14) { adults++; if (Woke(n)) adultsUp++; }
                else if (Age(v, n) >= 5) { children++; if (Woke(n)) childrenUp++; }
        }

        Assert.True(split >= 5, $"a casa inteira acordou (ou não) junta em quase todas: {split} de 20 divididas");
        Assert.True(adultsUp * children > childrenUp * adults, $"adultos {adultsUp}/{adults}, crianças {childrenUp}/{children}");
    }

    [Fact]
    public void A_shout_beside_wakes_and_from_afar_does_not()
    {
        int near = 0, far = 0;
        for (ulong seed = 1; seed <= 12; seed++)
            foreach (int reach in new[] { 60, 0 })
            {
                var v = new FireWorlds(seed, Alone with { WakePerStep = 0, NoticeCells = 0, VoiceWake = 1, ShoutCells = reach });
                var house = v.SleepingHouse();
                var asleep = v.Sleepers(house.Id.Value).Where(n => FireCrew.CanFight(v.World, v.World.FireRules!, n)).ToList();
                if (asleep.Count < 2) continue;
                asleep[0].SetCurrentActionAtMs(ActionType.Idle, v.World.CurrentDate.TotalMilliseconds); // um já estava acordado
                Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 60);
                v.Clock.Tick(v.World, Step);
                int up = asleep.Skip(1).Count(n => n.CurrentAction != ActionType.Sleep);
                if (reach > 0) near += up; else far += up;
            }

        Assert.True(near > far, $"perto {near}, sem alcance {far}");
    }

    // ---------------------------------------------------------------- quem não anda

    [Fact]
    public void A_small_child_leaves_only_with_the_adult_who_reached_it_by_the_same_way_at_the_same_time()
    {
        var (v, house, child) = Family(Alone with { WakePerStep = 1, ChildWake = 1, RunMps = 0.5, CarryMps = 0.5 });
        var from = FireCrew.IndoorCell(v.World, child, new ActiveFire { Kind = FireTarget.Building, Target = house.Id.Value });
        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 100);
        bool fetched = false, carried = false;
        for (int i = 0; i < 1200 && v.World.Fire!.Burning; i++)
        {
            v.Clock.Tick(v.World, 1_000);
            var seeker = v.World.AliveNpcIndex.Alive.FirstOrDefault(n => n.BodyTask is { Action: FireCrew.Action } t && t.Partner == child.Id.Value);
            if (child.BodyTask is not { Use: FireRescue.Carried } held)
            {
                if (seeker?.BodyTask!.Use == FireRescue.Fetch) { fetched = true; Assert.Equal(house.Id.Value, PlayerGround.InsideBuilding(v.World, child)); }
                if (carried) break;
                continue;
            }

            Assert.True(fetched, "saiu sem que ninguém tivesse chegado");
            if (child.CurrentAction != ActionType.Travel) continue;
            var bearer = v.World.FindNpc(new NpcId(held.Partner))!;
            Assert.Equal(FireRescue.Carry, bearer.BodyTask!.Use);
            Assert.Equal(("carried", (long?)bearer.Id.Value), (FireCrew.ViewOf(v.World, child)!.Pose, FireCrew.ViewOf(v.World, child)!.With)); // #869: o cliente põe a criança no colo de quem a leva
            Assert.Equal(("carry", (long?)child.Id.Value), (FireCrew.ViewOf(v.World, bearer)!.Pose, FireCrew.ViewOf(v.World, bearer)!.With));
            Assert.True(FireCrew.CanFight(v.World, v.World.FireRules!, bearer));
            Assert.Equal(PlayerGround.PoseOf(v.World, bearer), PlayerGround.PoseOf(v.World, child));
            if (!carried) Assert.Equal(from, child.CurrentLocation);
            carried = true;
        }

        Assert.True(carried, "ninguém levou a criança");
        Assert.True(child.IsAlive);
        Assert.Null(PlayerGround.InsideBuilding(v.World, child));
    }

    [Fact]
    public void When_only_children_are_inside_someone_from_the_street_goes_in_and_may_get_burnt()
    {
        int entered = 0, burnt = 0, saved = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var v = new FireWorlds(seed, FireWorlds.Quiet with { SpreadPerStep = 0, WakePerStep = 0, VoiceWake = 0, HelpWill = 1, DangerPm = 400, HeatPmPerLitre = 0, BeatPm = 0, GrowthPerStep = 0.05 });
            var child = v.World.AliveNpcIndex.Alive.FirstOrDefault(n => Age(v, n) < 5 && n.CurrentAction == ActionType.Sleep && PlayerGround.InsideBuilding(v.World, n) is not null);
            if (child is null) continue;
            var house = v.World.FindBuilding(new BuildingId(PlayerGround.InsideBuilding(v.World, child)!.Value))!;
            var kin = v.Sleepers(house.Id.Value).Where(n => n != child).ToList();
            foreach (var n in kin) // os pais estavam acordados na rua
            {
                n.ExitBuilding();
                n.MoveTo(new CellCoord(house.Position!.Value.X - 6, house.Position.Value.Y - 6), v.World.CurrentDate.TotalHours);
                n.SetCurrentActionAtMs(ActionType.Idle, v.World.CurrentDate.TotalMilliseconds);
            }

            Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 500);
            var health = v.World.AliveNpcIndex.Alive.ToDictionary(n => n.Id, n => n.Health);
            var went = new HashSet<Npc>();
            for (int i = 0; i < 12 * 30 && v.World.Fire!.Burning && child.IsAlive && PlayerGround.InsideBuilding(v.World, child) is not null; i++)
            {
                v.Clock.Tick(v.World, 10_000);
                foreach (var n in v.World.AliveNpcIndex.Alive)
                    if (n.BodyTask is { Use: FireRescue.Fetch or FireRescue.Carry } t && t.Partner == child.Id.Value) went.Add(n);
            }

            if (went.Count > 0) entered++;
            burnt += went.Count(n => n.Health < health[n.Id] - 5);
            if (went.Count > 0 && child.IsAlive && PlayerGround.InsideBuilding(v.World, child) is null) saved++;
        }

        Assert.True(entered >= 3, $"entraram em {entered}");
        Assert.True(saved >= 1, "ninguém foi salvo");
        Assert.True(burnt >= 1, "entrar num fogo de meio calor nunca feriu ninguém");
    }

    [Fact]
    public void The_way_to_a_room_and_back_goes_by_the_door_and_never_through_a_wall()
    {
        var (v, house, child) = Family(Alone);
        var bed = PlayerGround.PoseOf(v.World, child);
        var adult = v.Sleepers(house.Id.Value).First(n => FireCrew.CanFight(v.World, v.World.FireRules!, n));
        var door = PlayerGround.DoorOf(house)!.Value;
        var outside = FireCrew.SpotsAround(v.World, new ActiveFire { Kind = FireTarget.Building, Target = house.Id.Value }, house)[0];
        var into = FireExit.Path(v.World, adult, outside, bed);
        Assert.Equal(outside, into[0]);
        Assert.Equal(bed, into[^1]);
        Assert.Equal(into.Reverse(), FireExit.Path(v.World, adult, bed, outside));
        int sill = into.ToList().IndexOf(door.Doorstep);
        Assert.Equal(door.Door, into[sill + 1]);
        PlayerGround.Spot? At(CellCoord c) => PlayerGround.At(v.World, c);
        var across = FireExit.Path(v.World, adult, PlayerGround.PoseOf(v.World, adult), bed);
        foreach (var path in new[] { into.Reverse().ToList(), across.ToList() })
            for (int i = 0; i + 1 < path.Count && At(path[i + 1]) is not null; i++)
                Assert.True(PlayerGround.TerrainRefusal(v.World, 0, null, path[i], path[i + 1], At) is null || PlayerGround.TerrainRefusal(v.World, 0, null, path[i + 1], path[i], At) is null, "atravessou uma parede");
    }

    // ---------------------------------------------------------------- preso por poder

    [Fact]
    public void Who_is_held_by_a_power_neither_fights_the_fire_nor_walks_out_of_it()
    {
        var v = new FireWorlds(rules: FireWorlds.Quiet with { HelpWill = 1, SpreadPerStep = 0 });
        var house = v.SleepingHouse();
        var inside = v.Sleepers(house.Id.Value).First(n => Age(v, n) >= 16);
        inside.SetCurrentActionAtMs(ActionType.Idle, v.World.CurrentDate.TotalMilliseconds);
        var helper = v.World.AliveNpcIndex.Alive.First(n => Age(v, n) is > 20 and < 50 && n.CurrentAction == ActionType.Sleep && PlayerGround.InsideBuilding(v.World, n) is { } b && b != house.Id.Value);
        var holder = v.World.AliveNpcIndex.Alive.First(n => Age(v, n) is > 20 and < 50 && n != helper && PlayerGround.InsideBuilding(v.World, n) != house.Id.Value);
        foreach (var n in new[] { inside, helper })
            n.SetCombat((n.Combat ?? new CombatState()) with { HeldUntilMs = v.World.CurrentDate.TotalMilliseconds + 3_600_000, HeldBy = holder.Id.Value });
        Assert.True(PowerCombat.IsHeld(v.World, helper));
        Assert.True(FireCrew.Bound(v.World, helper));
        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 200);
        for (int i = 0; i < 8; i++)
        {
            v.Clock.Tick(v.World, Step);
            Assert.False(Fires.Holds(helper));
            Assert.False(Fires.Holds(inside));
        }
    }

    /// <summary>Suspenso no ar por um poder: não é chamado para apagar nem anda para fora; no chão, a mesma pessoa vai.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_hangs_in_the_air_by_a_power_is_not_called_and_does_not_run(bool inside)
    {
        foreach (bool aloft in new[] { true, false })
        {
            var a = PowerArena.Of(3, PowerArena.Power("pairar"), "pairar", player: false);
            a.World.UseFire(FireWorlds.Quiet with { HelpWill = 1, WakePerStep = 1, SpreadPerStep = 0 });
            var house = a.World.Buildings.First(b => b.Position is not null && b.UnderWork is null && PlayerGround.DoorOf(b) is not null && a.World.Households.Any(h => h.Dwelling == b.Id) && a.World.FindHousehold(a.Hero.Household!.Value)!.Dwelling != b.Id);
            var (door, step) = PlayerGround.DoorOf(house)!.Value;
            ChildCare.Release(a.World, a.Hero); // com uma criança no colo não ajudaria
            a.Hero.ExitBuilding();
            a.Hero.MoveTo(step, a.Ctx.CurrentTick);
            if (inside) a.Hero.EnterBuilding(house.Id, new Domain.Geography.Spatial.FloorLevel(0), new CellCoord(door.X - house.Position!.Value.X, door.Y - house.Position.Value.Y));
            a.Hero.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
            long now = a.World.CurrentDate.TotalMilliseconds;
            if (aloft) a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { Air = new PowerAir("pairar", PowerAir.Flight, now, now, 200, 200) { ClimbMps = 1 } } });
            Fires.IgniteBuilding(a.World, a.Ctx, "cozinha", house, 300);
            bool went = false;
            for (int i = 0; i < 6; i++)
            {
                a.Clock.Tick(a.World, Step);
                Assert.Equal(aloft, PowerMobility.Aloft(a.World, a.Hero));
                went |= Fires.Holds(a.Hero);
            }

            Assert.Equal(!aloft, went);
        }
    }

    // ---------------------------------------------------------------- memória que decide

    [Fact]
    public void Who_escaped_a_fire_remembers_the_place_as_danger_and_goes_there_less()
    {
        Assert.Equal(KnowledgeKind.Danger, KnowledgeCatalog.Of(LifeEventKind.HouseFire));
        var v = new FireWorlds(rules: Alone with { WakePerStep = 1, ChildWake = 1 });
        var guest = v.World.AliveNpcIndex.Alive.First(n => Age(v, n) is > 20 and < 50 && PlayerGround.InsideBuilding(v.World, n) is not null);
        var house = v.World.Buildings.First(b => b.Position is not null && b.Id.Value != PlayerGround.InsideBuilding(v.World, guest) && v.World.Households.Any(h => h.Dwelling == b.Id));
        var where = house.Position!.Value;
        long now = v.World.CurrentDate.TotalHours;
        Assert.Equal(1, KnowledgeMechanic.PlaceAppeal(v.World, guest, where, now));
        guest.EnterBuilding(house.Id, new Domain.Geography.Spatial.FloorLevel(0), PlayerGround.DoorOf(house)!.Value.Door is var d ? new CellCoord(d.X - where.X, d.Y - where.Y) : default);
        guest.SetCurrentActionAtMs(ActionType.Idle, v.World.CurrentDate.TotalMilliseconds);
        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 300);
        v.Clock.Tick(v.World, Step);

        var memory = Assert.Single(guest.Psyche!.Memories, m => m.Kind == LifeEventKind.HouseFire);
        Assert.Equal(where, memory.Place);
        // a decisão: a companhia e o passeio pesam o lugar por isto (AD da #145): meses depois do susto ele ainda vai menos, e um dia volta
        double soon = KnowledgeMechanic.PlaceAppeal(v.World, guest, where, now + 24), year = KnowledgeMechanic.PlaceAppeal(v.World, guest, where, now + 24 * 360 * 3);
        Assert.True(soon < 0.85, $"{soon}");
        Assert.True(year > soon);
        Assert.Equal(1, KnowledgeMechanic.PlaceAppeal(v.World, guest, new CellCoord(where.X + 60, where.Y), now + 24));
    }

    // ---------------------------------------------------------------- homicídio

    /// <summary>Do ódio ao homicídio pelo caminho do motor: ele anda até a porta, acende (<c>Arson</c>), e o caso que alguém abriu recebe os mortos.</summary>
    [Fact]
    public void Who_dies_in_a_set_fire_turns_the_open_case_into_homicide_with_the_dead_in_it()
    {
        int lit = 0, judged = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var v = new FireWorlds(seed, Alone with { WakePerStep = 0, VoiceWake = 0, NoticeCells = 0, DangerPm = 0, HarmMin = 100, HarmMax = 100 });
            var house = v.SleepingHouse();
            var victim = v.Sleepers(house.Id.Value).First(n => n.Household is { } h && v.World.FindHousehold(h)!.Dwelling == house.Id);
            var author = v.World.AliveNpcIndex.Alive.First(n => Age(v, n) > 20 && !FireCrew.Bound(v.World, n)
                && v.World.FindHousehold(n.Household!.Value)!.Dwelling is { } own && own != house.Id && n.City == house.City);
            Arson.Set(v.World, v.Ctx, v.World.FireRules!, "criminoso", author.Id.Value, victim.Id.Value, 500);
            for (int i = 0; i < 12 * 60 * 2 && v.World.Fire!.Total == 0; i++) v.Clock.Tick(v.World, 5_000);
            if (v.World.Fire!.Active.Find(f => f.Target == house.Id.Value) is not { } fire) continue; // alguém o deteve no caminho
            lit++;
            Assert.Equal(author.Id.Value, fire.Author);
            var opened = fire.Case is { } id ? v.World.Crime!.Cases.Single(c => c.Id == id) : null;
            if (opened is not null) Assert.Equal(CrimeKind.Arson, opened.Kind);
            var inside = v.World.AliveNpcIndex.Alive.Where(n => PlayerGround.InsideBuilding(v.World, n) == house.Id.Value).ToList();
            v.Clock.Tick(v.World, Step);

            var dead = inside.Where(n => !n.IsAlive).ToList();
            Assert.NotEmpty(dead);
            Assert.Equal(dead.Count, v.Log.Events.Count(e => e.Kind == WorldEventKind.Homicide && e.Payload.EndsWith("|fogo")));
            Assert.DoesNotContain(v.Log.Events, e => e.Kind == WorldEventKind.Accident && e.Payload.EndsWith("|fogo"));
            if (opened is null) continue;
            Assert.Equal(CrimeKind.Homicide, opened.Kind);
            Assert.Equal(author.Id.Value, opened.Offender);
            Assert.Equal(dead.Select(n => n.Id.Value).Order(), opened.Dead!.Order());
            judged++;
        }

        Assert.True(lit >= 10 && judged > 0, $"{lit} acesos, {judged} com caso");
    }

    [Fact]
    public void Who_dies_in_an_accidental_fire_is_nobodys_crime()
    {
        var v = new FireWorlds(rules: Alone with { WakePerStep = 0, VoiceWake = 0, NoticeCells = 0, DangerPm = 0, HarmMin = 100, HarmMax = 100 });
        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", v.SleepingHouse(), 500);
        v.Clock.Tick(v.World, Step);
        Assert.Contains(v.Log.Events, e => e.Kind == WorldEventKind.Accident && e.Payload.EndsWith("|fogo"));
        Assert.DoesNotContain(v.Log.Events, e => e.Kind == WorldEventKind.Homicide);
    }

    // ---------------------------------------------------------------- o fogo de casa

    [Fact]
    public void The_kitchen_catches_only_at_cooking_hours_with_someone_awake_at_home_and_the_heater_only_on_cold_nights()
    {
        var v = new FireWorlds(3, FireWorlds.Quiet with { MaxCrew = 24, Causes = [new("cozinha", FireCause.Hearth, 6), new("lareira", FireCause.Heating, 6) { BelowC = 12 }] }, hours: 0);
        int kitchen = 0, heater = 0;
        for (int h = 0; h < 24 * 60 && (kitchen < 6 || heater < 4); h++)
        {
            int before = v.Log.Events.Count;
            v.Clock.Run(v.World, 1);
            foreach (var start in v.Log.Events.Skip(before).Where(e => e.Kind == WorldEventKind.FireStarted))
            {
                int hour = (int)((v.World.CurrentDate.TotalHours - 1) % 24);
                var p = start.Payload.Split('|');
                if (p[5] == "cozinha") { kitchen++; Assert.Contains(hour, new FireCause("x", FireCause.Hearth).LitHours); }
                else { heater++; Assert.Contains(hour, new FireCause("x", FireCause.Heating).LitHours); }
            }
        }

        Assert.True(kitchen >= 3, $"cozinha {kitchen}");
        Assert.True(heater >= 1, $"lareira {heater}");

        var empty = new FireWorlds(3, FireWorlds.Quiet with { Causes = [new("cozinha", FireCause.Hearth, 50)] }, hours: 1);
        foreach (var n in empty.World.AliveNpcIndex.Alive.ToList()) n.ExitBuilding();
        var evt = $"hearth|cozinha|{empty.World.Buildings.Count}";
        new FireSystem().HandleEvent(empty.World, empty.Ctx, new Simulation.Scheduling.ScheduledEvent(1, empty.World.CurrentDate.TotalMilliseconds, FireSystem.SystemName, evt));
        Assert.Equal(0, empty.World.Fire!.Total); // ninguém em casa: não há fogo aceso
    }
}
