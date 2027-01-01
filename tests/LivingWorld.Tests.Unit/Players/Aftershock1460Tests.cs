using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;
using static LivingWorld.Tests.Unit.Players.PlayerWalkTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1460: quem apanha larga o que fazia, reage e só volta à vida dele depois; quem está perto percebe; e o golpe deixa rastro.</summary>
public class Aftershock1460Tests
{
    private const int Fine = 50;

    private static (Arm Arm, Npc Body, Npc Target, PlayerService Service) Scene(ulong seed = 15)
    {
        var arm = Village(seed, NoPace);
        var w = arm.World;
        var body = Pick(w);
        var start = OpenRun(w, body, 4);
        Place(w, body, start);
        var target = w.AliveNpcIndex.Alive.First(n => n.Id != body.Id && n.City == body.City && n.ControllerId is null
            && n.AgeYears(w.CurrentDate) >= 18 && n.Household != body.Household && !w.Relationships.ContainsKey(new RelationshipKey(body.Id, n.Id)));
        Place(w, target, new CellCoord(start.X + 1, start.Y));
        Temper(target, risk: 50, stability: 60, impulsivity: 30, extroversion: 20);
        body.SetHealth(100);
        target.SetHealth(100);
        var service = new PlayerService(arm.Sink);
        Assert.True(service.Incarnate(w, body.Id, "alan", PossessionMode.Full).IsSuccess);
        Fast(arm, service, 1);
        Place(w, body, start);
        Place(w, target, new CellCoord(start.X + 1, start.Y));
        return (arm, body, target, service);
    }

    private static void Temper(Npc npc, int risk, int stability, int impulsivity, int extroversion) =>
        npc.ImprintPersonality(npc.Personality with
        {
            RiskAversion = risk,
            EmotionalStability = stability,
            Impulsivity = impulsivity,
            Extroversion = extroversion,
            Loyalty = 50,
            Altruism = 50,
        });

    private static void Fast(Arm arm, PlayerService service, int ticks)
    {
        if (arm.World.TickDeltaMs != Fine) Assert.True(service.SetTickDelta(arm.World, "admin", Fine).IsSuccess);
        for (int i = 0; i < ticks; i++) arm.Clock.Tick(arm.World, Fine);
    }

    private static long Now(WorldState w) => w.CurrentDate.TotalMilliseconds;

    private static void Hit(PlayerService service, WorldState w, Npc target)
    {
        var hit = service.Strike(w, "alan", target.Id);
        Assert.True(hit.IsSuccess, hit.Error);
        Assert.False(hit.Value!.Lethal);
        Assert.NotEqual(CombatReaction.None, hit.Value.Reaction);
    }

    [Fact]
    public void A_blow_does_not_take_a_prisoner_out_of_the_cell()
    {
        var (arm, _, target, service) = Scene();
        var w = arm.World;
        var cell = PlayerGround.PoseOf(w, target);
        Assert.NotNull(w.Crime);
        CourtCustody.Put(w, target, CustodyKind.Sentence, 0, cell, w.CurrentDate.TotalHours + 2400, w.CurrentDate.TotalHours);
        Temper(target, risk: 95, stability: 10, impulsivity: 5, extroversion: 90); // solto, fugiria
        Hit(service, w, target);
        Assert.Equal(CombatReaction.Cower, target.Combat!.Reaction);
        for (int i = 0; i < 200; i++)
        {
            Assert.Equal(cell, PlayerGround.PoseOf(w, target));
            Fast(arm, service, 1);
        }
        Assert.True(w.IsHeld(target.Id));
    }

    // ------------------------------------------------------------------------------------------------ larga o que fazia

    [Theory]
    [InlineData(ActionType.Work)]
    [InlineData(ActionType.Sleep)]
    [InlineData(ActionType.Eat)]
    [InlineData(ActionType.Socialize)]
    [InlineData(ActionType.Travel)]
    public void Whatever_the_person_was_doing_stops_and_does_not_come_back_seconds_later(ActionType doing)
    {
        var (arm, _, target, service) = Scene();
        var w = arm.World;
        target.SetCurrentActionAtMs(doing, Now(w));
        Hit(service, w, target);
        Assert.Equal(ActionType.Idle, target.CurrentAction);
        long since = target.Combat!.Shaken!.SinceMs;
        long until = target.Combat.Shaken.UntilMs;
        Assert.True(until - since >= 30_000, $"abalado por {until - since} ms");
        for (int i = 0; i < 400; i++) // vinte segundos: antes a rotina a devolvia ao posto em meio segundo
        {
            Fast(arm, service, 1);
            Assert.Equal(ActionType.Idle, target.CurrentAction);
        }

        Assert.True(service.SetTickDelta(w, "admin", 1000).IsSuccess);
        while (Now(w) < until + 5000) arm.Clock.Tick(w, 1000);
        Assert.Null(Aftershock.Of(w, target)); // passa
        Assert.True(w.PendingWakeMsOf(target.Id.Value) > Now(w) - 1000, "volta a decidir");
    }

    [Fact]
    public void Who_carried_something_keeps_it_in_their_hands_and_still_reacts()
    {
        var (arm, _, target, service) = Scene();
        var w = arm.World;
        if (!target.IsCarrying) Assert.True(target.PickUp(new ResourceType(1), 1).IsSuccess);
        target.SetCurrentActionAtMs(ActionType.Travel, Now(w));
        Hit(service, w, target);
        Assert.Equal(ActionType.Idle, target.CurrentAction);
        Assert.True(target.IsCarrying);
    }

    [Fact]
    public void Who_works_outside_on_the_plot_leaves_the_post_and_gets_away()
    {
        var (arm, body, target, service) = Scene();
        var w = arm.World;
        Temper(target, risk: 100, stability: 10, impulsivity: 10, extroversion: 20);
        target.SetBody(1.55, 50, 12);
        body.SetBody(1.85, 95, 45);
        // o posto do campo: "no prédio", com a célula fora da planta dele (como o lavrador do mundo do dono)
        var building = w.Buildings.First(b => b.Position is not null);
        var at = target.CurrentLocation;
        target.EnterBuilding(building.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new CellCoord(at.X - building.Position!.Value.X, at.Y - building.Position.Value.Y));
        target.SetCurrentActionAtMs(ActionType.Work, Now(w));
        Assert.Equal(at, PlayerGround.PoseOf(w, target));
        Hit(service, w, target);
        Assert.Null(target.Interior);
        double near = PlayerCombat.MetersBetween(w, body, target);
        Fast(arm, service, 100);
        Assert.True(PlayerCombat.MetersBetween(w, body, target) >= Math.Max(near, 6), "correu para longe");
        Assert.NotEqual(ActionType.Work, target.CurrentAction);
    }

    // ------------------------------------------------------------------------------------------------ o jeito de cada um

    [Fact]
    public void A_small_child_who_hits_an_adult_is_told_off_and_the_shock_is_half_of_a_grown_ups()
    {
        var (arm, body, target, service) = Scene();
        var w = arm.World;
        var child = w.AliveNpcIndex.Alive.First(n => w.LifeStageRules.LifeStageOf(n.AgeYears(w.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Child);
        Temper(target, risk: 100, stability: 10, impulsivity: 10, extroversion: 20); // de um adulto, fugiria
        target.SetBody(1.55, 50, 12);
        Assert.Equal(CombatReaction.Argue, Aftershock.Suits(w, target, child, CombatReaction.Flee, arm.Ctx.CurrentTick));
        Assert.Equal(CombatReaction.Argue, Aftershock.Suits(w, target, child, CombatReaction.Retaliate, arm.Ctx.CurrentTick));
        Assert.Equal(CombatReaction.Flee, Aftershock.Suits(w, target, body, CombatReaction.Flee, arm.Ctx.CurrentTick));

        long Shock(Npc by)
        {
            target.SetCombat(new CombatState { LastIncoming = CombatOutcome.Hit, LastIncomingBy = by.Id.Value, LastIncomingDamage = 12, LastIncomingAtMs = Now(w) });
            Aftershock.Begin(w, arm.Ctx, target, by, CombatReaction.Argue, Now(w));
            return target.Combat!.Shaken!.UntilMs - Now(w);
        }

        Assert.InRange((Shock(child) - 40_000) / (double)(Shock(body) - 40_000), 0.45, 0.55);
    }

    [Fact]
    public void Badly_hurt_they_do_not_go_back_to_work_that_day_and_the_next_day_they_do()
    {
        var (arm, body, target, _) = Scene();
        var w = arm.World;
        long now = Now(w), day = w.Calendar.HoursPerDay * WorldMillis.PerHour;
        Temper(target, risk: 80, stability: 0, impulsivity: 10, extroversion: 20);
        target.SetHealth(30);
        target.SetCombat(new CombatState { LastIncoming = CombatOutcome.Hit, LastIncomingBy = body.Id.Value, LastIncomingDamage = 60, LastIncomingAtMs = now });
        Aftershock.Begin(w, arm.Ctx, target, body, CombatReaction.Flee, now);
        var shaken = target.Combat!.Shaken!;
        Assert.Equal((now / day + 1) * day, shaken.OffWorkUntilMs);
        Assert.True(Aftershock.KeepsFromWork(w, target));
        Assert.True(shaken.UntilMs < shaken.OffWorkUntilMs, "o abalo passa antes: come, dorme e fala, só não vai ao posto");
    }

    /// <summary>Quem está só à espera de quem bateu ir embora e apanha de novo, agora muito: esse golpe tem o seu sorteio, e a espera de minutos não o dispensa.</summary>
    [Fact]
    public void Hit_again_while_waiting_for_the_aggressor_to_leave_the_second_blow_counts()
    {
        var (arm, body, target, _) = Scene();
        var w = arm.World;
        long now = Now(w), day = w.Calendar.HoursPerDay * WorldMillis.PerHour;
        Temper(target, risk: 80, stability: 0, impulsivity: 10, extroversion: 20);
        int home = 0;
        for (int i = 0; i < 20; i++)
        {
            target.SetHealth(30);
            target.SetCombat(new CombatState
            {
                LastIncoming = CombatOutcome.Hit,
                LastIncomingBy = body.Id.Value,
                LastIncomingDamage = 60,
                LastIncomingAtMs = now + i,
                Shaken = new ShakenState(now, now, body.Id.Value, CombatReaction.Wary) { OffWorkUntilMs = now + 300_000 },
            });
            Aftershock.Begin(w, arm.Ctx, target, body, CombatReaction.Flee, now + i);
            if (target.Combat!.Shaken!.OffWorkUntilMs == (now / day + 1) * day) home++;
        }

        Assert.InRange(home, 12, 20); // o teto do sorteio é 95%

        long tomorrow = (now / day + 1) * day;
        target.SetHealth(100);
        target.SetCombat(target.Combat! with { LastIncomingDamage = 1, Shaken = new ShakenState(now, now, body.Id.Value, CombatReaction.Wary) { OffWorkUntilMs = tomorrow } });
        Aftershock.Begin(w, arm.Ctx, target, body, CombatReaction.Argue, now + 50);
        Assert.Equal(tomorrow, target.Combat!.Shaken!.OffWorkUntilMs); // e o tapa leve não desfaz o dia que o golpe forte lhe tirou
    }

    /// <summary>Passado o abalo, o posto espera enquanto quem bateu está lá; quando ele vai embora, volta-se ao trabalho. Vale para quem apanhou e para quem viu e fugiu.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void They_do_not_go_back_to_the_post_while_the_aggressor_is_still_there(bool onlyWatched)
    {
        var (arm, body, target, _) = Scene();
        var w = arm.World;
        var worker = w.AliveNpcIndex.Alive.First(n => n.Id != body.Id && n.Id != target.Id && n.City == body.City && n.AgeYears(w.CurrentDate) >= 18
            && n.Employer is { } job && w.FindWorkplace(job) is not null);
        var post = w.FindWorkplace(worker.Employer!.Value)!.Location;
        void Shock(CombatReaction how) => worker.SetCombat(new CombatState
        {
            Shaken = new ShakenState(Now(w), Now(w), body.Id.Value, how) { Victim = onlyWatched ? target.Id.Value : null },
        });

        Place(w, body, post);
        Shock(CombatReaction.Wary);
        Assert.False(Aftershock.Holds(w, arm.Ctx, worker, Now(w)), "o abalo passou: come, fala, vai para casa");
        Assert.True(Aftershock.KeepsFromWork(w, worker), "quem bateu está no posto");
        var shaken = worker.Combat!.Shaken!;
        long day = w.Calendar.HoursPerDay * WorldMillis.PerHour;
        Assert.False(Aftershock.Holds(w, arm.Ctx, worker, (Now(w) / day + 1) * day + 300_000));
        Assert.Null(worker.Combat.Shaken); // no dia seguinte decide de novo, mesmo com ele ainda ali: um colega ou o patrão não lhe tira o emprego
        worker.SetCombat(worker.Combat with { Shaken = shaken });

        Place(w, body, new CellCoord(post.X + 60, post.Y));
        worker.SetCombat(worker.Combat! with { Shaken = worker.Combat.Shaken! with { OffWorkUntilMs = Now(w) } });
        Assert.False(Aftershock.Holds(w, arm.Ctx, worker, Now(w)));
        Assert.False(Aftershock.KeepsFromWork(w, worker), "foi embora: volta ao trabalho");
        Assert.Null(worker.Combat!.Shaken);

        if (!onlyWatched) return;
        Place(w, body, post);
        Shock(CombatReaction.Watch);
        Aftershock.Holds(w, arm.Ctx, worker, Now(w));
        Assert.Null(worker.Combat!.Shaken); // viu e não fugiu: segue a vida
    }

    [Fact]
    public void Cornered_indoors_with_nowhere_to_run_they_cower()
    {
        var (arm, body, target, service) = Scene();
        var w = arm.World;
        Temper(target, risk: 100, stability: 10, impulsivity: 10, extroversion: 20);
        target.SetBody(1.55, 50, 12);
        body.SetBody(1.85, 95, 45);
        // gente em todas as células do lado de lá: sem para onde ir
        var at = PlayerGround.PoseOf(w, target);
        var crowd = w.AliveNpcIndex.Alive.Where(n => n.Id != body.Id && n.Id != target.Id).Take(3).ToList();
        for (int i = 0; i < 3; i++) Place(w, crowd[i], new CellCoord(at.X + 1, at.Y - 1 + i));
        var before = PlayerGround.PoseOf(w, target);
        var hit = service.Strike(w, "alan", target.Id);
        Assert.True(hit.IsSuccess, hit.Error);
        if (PlayerGround.PoseOf(w, target) == before) Assert.Equal(CombatReaction.Cower, hit.Value!.Reaction);
        else Assert.Equal(CombatReaction.Flee, hit.Value!.Reaction); // havia passagem entre as pessoas
    }

    // ------------------------------------------------------------------------------------------------ quem está perto

    [Fact]
    public void Who_is_near_stops_looks_and_remembers_and_who_loves_the_victim_goes_to_them()
    {
        var (arm, body, target, service) = Scene();
        var w = arm.World;
        var others = w.AliveNpcIndex.Alive.Where(n => n.Id != body.Id && n.Id != target.Id && n.City == body.City && n.Household != body.Household
            && n.Household != target.Household && n.AgeYears(w.CurrentDate) >= 18 && n.ControllerId is null).Take(2).ToList();
        var (stranger, friend) = (others[0], others[1]);
        var at = target.CurrentLocation;
        Place(w, stranger, new CellCoord(at.X, at.Y + 4));
        Place(w, friend, new CellCoord(at.X + 1, at.Y + 4));
        foreach (var who in others)
        {
            who.SetCurrentActionAtMs(ActionType.Work, Now(w));
            Temper(who, risk: 20, stability: 80, impulsivity: 30, extroversion: 50);
        }

        var bond = w.GetOrCreateRelationship(new RelationshipKey(friend.Id, target.Id), 0);
        bond.Shift(RelationshipAxis.Trust, 95 - bond.Trust);
        bond.Shift(RelationshipAxis.Affection, 95 - bond.Affection);
        friend.ImprintPersonality(friend.Personality with { Loyalty = 100, Altruism = 90 });
        w.FamilyRules = w.FamilyRules with // o que uma traição tira, como no mundo do menu
        {
            RelationshipDeltas = new Dictionary<(RelationshipEventType, RelationshipAxis), double>(w.FamilyRules.RelationshipDeltas) { [(RelationshipEventType.Betrayal, RelationshipAxis.Trust)] = -8 },
        };
        w.GetOrCreateRelationship(new RelationshipKey(friend.Id, body.Id), 0).Shift(RelationshipAxis.Trust, 30); // a confiança vai de 0 a 100: conheciam-se de vista
        double trusted = w.Relationships[new RelationshipKey(friend.Id, body.Id)].Trust;
        Hit(service, w, target);

        Assert.Equal(CombatReaction.Aid, friend.Combat!.Shaken!.How);
        Assert.Contains(stranger.Combat!.Shaken!.How, new[] { CombatReaction.Watch, CombatReaction.Flee, CombatReaction.Aid });
        Assert.All(others, who =>
        {
            Assert.Equal(ActionType.Idle, who.CurrentAction);
            Assert.Contains(who.Psyche!.Memories, m => m.Kind == LifeEventKind.SawViolence && m.Other == body.Id.Value);
            Assert.Contains(w.CanonicalMemories.Concat(w.VolatileMemories), m => m.OwnerId == who.Id && m.Content.Contains(target.Name) && m.Content.Contains(body.Name));
        });
        Assert.Equal(trusted - 8, w.Relationships[new RelationshipKey(friend.Id, body.Id)].Trust, 3); // quem gosta da vítima passa a desconfiar de quem bateu
        double far = PlayerCombat.MetersBetween(w, friend, target);
        Fast(arm, service, 160);
        Assert.True(PlayerCombat.MetersBetween(w, friend, target) < far, "foi até ela");
    }

    /// <summary>Os que fugiram para o mesmo canto da oficina voltam andando, cada um a um posto só dele, antes de trabalhar.</summary>
    [Fact]
    public void Who_ran_to_the_same_corner_of_the_shop_walks_back_to_a_post_of_their_own()
    {
        var (arm, body, _, _) = Scene();
        var w = arm.World;
        var (shop, building, stands) = w.Workplaces.Where(p => p.Building is not null && !p.Closed && !LivingWorld.Simulation.Cities.WorkStands.IsField(p))
            .Select(p => (p, b: w.FindBuilding(p.Building!.Value)!)).Where(x => x.b.Position is not null)
            .Select(x => (x.p, x.b, s: LivingWorld.Simulation.Cities.WorkStands.StandsOf(w, x.b, x.p).Where(c => PlayerGround.BuildingIdAt(w, c) == x.b.Id.Value).ToArray()))
            .First(x => x.s.Length >= 4);
        var crew = w.AliveNpcIndex.Alive.Where(n => n.Id != body.Id && n.City == body.City && n.AgeYears(w.CurrentDate) >= 18 && n.ControllerId is null).Take(3).ToList();
        var corner = stands[^1];
        var origin = building.Position!.Value;
        foreach (var n in crew)
        {
            Place(w, n, shop.Location);
            if (n.Employer is not null) n.Fire();
            n.Hire(shop.Id);
            n.EnterBuilding(building.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new CellCoord(corner.X - origin.X, corner.Y - origin.Y));
            n.SetCombat(new CombatState { Shaken = new ShakenState(Now(w), Now(w), body.Id.Value, CombatReaction.Watch) { Victim = body.Id.Value + 1_000_000 } });
        }

        bool Works(Npc n, long at) => LivingWorld.Simulation.Careers.CareerRoutine.AtMs(w, n, w.ActionCatalog, n.Profession == ProfessionType.None ? null : n.Profession,
            w.LifeStageRules.LifeStageOf(n.AgeYears(w.CurrentDate)), at) == ActionType.Work;
        var hours = Enumerable.Range(0, 7 * 24).Select(h => Now(w) + h * WorldMillis.PerHour).ToList();
        long off = hours.First(h => crew.All(n => !Works(n, h))), now = hours.First(h => crew.All(n => Works(n, h) && Works(n, h + 60_000)));
        foreach (var n in crew) // fora do turno ninguém volta a posto nenhum
        {
            var (shock, from) = (n.Combat, PlayerGround.PoseOf(w, n));
            Assert.False(Aftershock.Holds(w, arm.Ctx, n, off));
            Assert.Null(n.Combat!.Shaken);
            Assert.Equal(from, PlayerGround.PoseOf(w, n));
            n.SetCombat(shock);
        }

        for (int i = 0; i < 40; i++, now += 1000)
            foreach (var n in crew.Where(n => n.Combat!.Shaken is not null))
            {
                var from = PlayerGround.PoseOf(w, n);
                Aftershock.Holds(w, arm.Ctx, n, now);
                var to = PlayerGround.PoseOf(w, n);
                Assert.True(Math.Abs(from.X - to.X) <= 1 && Math.Abs(from.Y - to.Y) <= 1, "anda, não aparece lá");
            }

        Assert.All(crew, n => Assert.Null(n.Combat!.Shaken));
        Assert.Equal(crew.Count, crew.Select(n => PlayerGround.PoseOf(w, n)).Distinct().Count());
        Assert.All(crew, n => Assert.Contains(PlayerGround.PoseOf(w, n), stands));
    }

    [Fact]
    public void Who_saw_someone_killed_does_not_work_that_day()
    {
        var (arm, body, target, _) = Scene();
        var w = arm.World;
        var witness = w.AliveNpcIndex.Alive.First(n => n.Id != body.Id && n.Id != target.Id && n.City == body.City && n.AgeYears(w.CurrentDate) >= 18 && n.ControllerId is null);
        Place(w, witness, new CellCoord(target.CurrentLocation.X, target.CurrentLocation.Y + 4));
        witness.SetCurrentActionAtMs(ActionType.Work, Now(w));
        Aftershock.Seen(w, arm.Ctx, body, target, 5, lethal: false);
        Assert.False(Aftershock.KeepsFromWork(w, witness));
        Aftershock.Seen(w, arm.Ctx, body, target, 100, lethal: true);
        Assert.True(Aftershock.KeepsFromWork(w, witness));
    }

    [Fact]
    public void Who_sleeps_or_is_behind_a_wall_notices_nothing()
    {
        var (arm, body, target, service) = Scene();
        var w = arm.World;
        var asleep = w.AliveNpcIndex.Alive.First(n => n.Id != body.Id && n.Id != target.Id && n.ControllerId is null && n.City == body.City);
        Place(w, asleep, new CellCoord(target.CurrentLocation.X, target.CurrentLocation.Y + 3));
        asleep.SetCurrentActionAtMs(ActionType.Sleep, Now(w));
        Hit(service, w, target);
        Assert.Null(asleep.Combat?.Shaken);
        Assert.Equal(ActionType.Sleep, asleep.CurrentAction);
    }

    [Fact]
    public void The_blow_seen_in_the_open_is_reported_with_its_witnesses()
    {
        var (arm, body, target, service) = Scene();
        var w = arm.World;
        var near = w.AliveNpcIndex.Alive.Where(n => n.Id != body.Id && n.Id != target.Id && n.City == body.City && n.ControllerId is null).Take(4).ToList();
        for (int i = 0; i < near.Count; i++) Place(w, near[i], new CellCoord(target.CurrentLocation.X + i, target.CurrentLocation.Y + 3));
        var seen = Simulation.Extraordinary.Realtime.PowerWitness.Of(w, body, target.CurrentLocation, "jogador", open: true).Select(n => n.Id).ToList();
        Assert.All(near, n => Assert.Contains(n.Id, seen));
        Assert.DoesNotContain(near[0].Id, Simulation.Extraordinary.Realtime.PowerWitness.Of(w, body, target.CurrentLocation, "jogador").Select(n => n.Id));
        Hit(service, w, target);
        Assert.NotNull(w.Crime!.GrudgeOf(target.Id.Value, body.Id.Value));
    }

    // ------------------------------------------------------------------------------------------------ as mesmas regras, e o mundo salvo

    [Fact]
    public void A_townsperson_who_strikes_another_gets_the_same_reaction()
    {
        var (arm, body, target, _) = Scene();
        var w = arm.World;
        var brawler = w.AliveNpcIndex.Alive.First(n => n.Id != body.Id && n.Id != target.Id && n.ControllerId is null && n.AgeYears(w.CurrentDate) >= 18 && n.Household != target.Household);
        Place(w, brawler, new CellCoord(target.CurrentLocation.X, target.CurrentLocation.Y + 1));
        target.SetCurrentActionAtMs(ActionType.Work, Now(w));
        var (harm, lethal) = Violence.Fight(w, arm.Ctx, brawler, target, "rua", w.Rng.OneShot("rua"));
        Assert.True(harm > 0 && !lethal);
        Assert.Equal(brawler.Id.Value, target.Combat!.Shaken!.By);
        Assert.Equal(ActionType.Idle, target.CurrentAction);
    }

    [Fact]
    public void Hour_by_hour_with_nobody_watching_a_blow_leaves_no_shock_behind()
    {
        var arm = Village(15, NoPace);
        var w = arm.World;
        var two = w.AliveNpcIndex.Alive.Where(n => n.AgeYears(w.CurrentDate) >= 18).Take(2).ToList();
        Place(w, two[1], two[0].CurrentLocation);
        Violence.Fight(w, arm.Ctx, two[0], two[1], "rua", w.Rng.OneShot("rua"));
        Assert.All(w.Npcs, n => Assert.Null(n.Combat?.Shaken));
    }

    [Fact]
    public void The_shock_is_saved_replays_to_the_same_world_and_is_left_out_when_there_is_none()
    {
        var arm = Village(15, NoPace);
        var w = arm.World;
        var body = Pick(w);
        var start = OpenRun(w, body, 4);
        Place(w, body, start);
        var target = w.AliveNpcIndex.Alive.First(n => n.Id != body.Id && n.City == body.City && n.AgeYears(w.CurrentDate) >= 18 && n.Household != body.Household);
        Place(w, target, new CellCoord(start.X + 1, start.Y));
        string before = WorldSnapshot.Serialize(w);
        Assert.DoesNotContain("Shaken", before);
        var service = new PlayerService(arm.Sink);
        Assert.True(service.Incarnate(w, body.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.True(service.SetTickDelta(w, "admin", Fine).IsSuccess);
        arm.Clock.Tick(w, Fine);
        Assert.True(service.Strike(w, "alan", target.Id).IsSuccess);
        for (int i = 0; i < 100; i++) arm.Clock.Tick(w, Fine);
        Assert.NotNull(target.Combat!.Shaken);

        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(w));
        Assert.Equal(target.Combat, restored.FindNpc(target.Id)!.Combat);
        Assert.Equal(WorldSnapshot.CanonicalHash(w), WorldSnapshot.CanonicalHash(restored));
        var replayed = PlayerReplay.Run(before, service.Log.Records, new WorldClock(ScenarioRunner.DefaultSystems(), sink: new BufferingWorldEventSink()), new BufferingWorldEventSink(), Now(w));
        Assert.Equal(WorldSnapshot.CanonicalHash(w), WorldSnapshot.CanonicalHash(replayed));
    }
}
