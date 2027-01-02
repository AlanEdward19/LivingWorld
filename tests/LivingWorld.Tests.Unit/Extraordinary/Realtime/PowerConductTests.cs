using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Opportunity;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: o NPC usa, esconde ou protege conforme o temperamento e a cultura; a cidade que vê reage conforme a cultura dela.</summary>
public class PowerConductTests
{
    private const string Seen = "\"Manifestations\": [\"brilho\"]";
    private static readonly string Ray = Power("raio", "\"combat.beam:luz:40:20\"", extra: Seen);
    private static readonly Personality Bold = Traits(agreeable: 40, risk: 0, extroversion: 90, ambition: 90, altruism: 90);
    private static readonly Personality Shy = Traits(agreeable: 40, risk: 95, extroversion: 10, ambition: 10, altruism: 50);

    private static Personality Traits(int agreeable, int risk, int extroversion, int ambition, int altruism) =>
        Personality.Create(extroversion, agreeable, 50, 60, 60, ambition, 80, altruism, 80, risk).Value!;

    /// <summary>A mesma reação para toda cultura da vila.</summary>
    private static string City(string reaction) => "\"CulturalResponses\": ["
        + string.Join(", ", Enumerable.Range(0, 6).Select(c => $$"""{ "CultureId": {{c}}, "Manifestation": "brilho", "Response": "costume", "Reaction": "{{reaction}}" }""")) + "]";

    private static void Strike(PowerArena a, Npc from, Npc to) => Violence.Fight(a.World, a.Ctx, from, to, "temperamento", a.Ctx.OneShot("teste-briga"));

    private static bool UsedPower(PowerArena a, Npc npc) => a.Sink.Events.Any(e =>
        e.Kind == WorldEventKind.ExtraordinaryUseAttempted && e.Payload.StartsWith($"{npc.Id.Value}|", StringComparison.Ordinal) && e.Payload.Contains("|raio|", StringComparison.Ordinal));

    /// <summary>O jogador (sem poder útil) bate em quem porta o raio, e o tempo do revide passa.</summary>
    private static PowerArena Provoked(Personality temper, string block = "", int bystanders = 1)
    {
        var a = Of(3, Ray, "raio", apart: 1, block: block);
        ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Hero.Id, "raio");
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "raio").IsSuccess);
        a.Other.RewritePersonality(temper);
        var at = PlayerGround.PoseOf(a.World, a.Other);
        foreach (var other in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id))
            other.SetCurrentActionAtMs(ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds);
        foreach (var other in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.Household != a.Other.Household).Take(bystanders))
        {
            Place(a.World, other, new CellCoord(at.X + 1, at.Y));
            other.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
        }
        a.Fast(0);
        a.Sink.Events.Clear();
        PlayerCombat.ScheduleRetaliation(a.World, a.Other, a.Hero, a.World.CurrentDate.TotalMilliseconds);
        a.Fast(1500);
        return a;
    }

    [Fact]
    public void An_npc_answers_a_blow_with_the_power_it_carries_through_the_same_door_as_the_player()
    {
        var a = Provoked(Bold);
        Assert.True(UsedPower(a, a.Other));
        Assert.True(a.Hero.Health < 100);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.Assault && e.Payload.StartsWith($"{a.Other.Id.Value}|{a.Hero.Id.Value}|poder|", StringComparison.Ordinal)
            && e.Payload.EndsWith("|0|-1", StringComparison.Ordinal)); // em defesa: sem caso na justiça
    }

    /// <summary>#1370: a fraqueza de uma forma conta contra ela: quem briga não a assume por isso, e entre duas fica com a que protege.</summary>
    [Theory]
    [InlineData("\"combat.weak:luz:80\", \"combat.weak:som:80\"", "\"combat.weak:frio:80\"", null)]
    [InlineData("\"combat.weak:luz:80\", \"combat.weak:som:80\", \"combat.resist:impact:10\"", "\"combat.resist:impact:10\"", "dura")]
    public void A_weakness_is_no_reason_to_take_a_form(string soft, string firm, string? taken)
    {
        string forms = $"\"Forms\": [ {{ \"Id\": \"mole\", \"Effects\": [{soft}] }}, {{ \"Id\": \"dura\", \"Effects\": [{firm}] }} ]";
        var a = Of(3, Power("raio", "\"combat.beam:luz:40:20\"", extra: Seen + ", " + forms), "raio", apart: 1, player: false);
        a.Fast(0);
        PowerConduct.Answer(a.World, a.Ctx, a.Hero, a.Other);
        Assert.Equal(taken, a.World.CarrierOf(a.Hero.Id)!.Runtime?.FormId);
    }

    // --- #1426: quem porta conta com o que porta ---

    /// <summary>#1460, #1426: encurralado, sem ter para onde correr: quem não tem nada se encolhe; quem tem com que se defender revida.</summary>
    [Theory]
    [InlineData(true, CombatReaction.Retaliate)]
    [InlineData(false, CombatReaction.Cower)]
    public void Cornered_who_has_the_means_defends_and_who_has_none_cowers(bool carries, CombatReaction expected)
    {
        var a = Cautious(Ray, "raio", risk: 100, stability: 0);
        a.Fast(0);
        if (!carries) ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Other.Id, "raio");
        a.Other.SetHealth(75);
        Place(a.World, a.Other, new CellCoord(0, 0)); // o canto do mapa, com quem bate do lado de dentro
        Place(a.World, a.Hero, new CellCoord(1, 1));
        Assert.Equal(expected, PlayerCombat.React(a.World, a.Ctx, a.Other, a.Hero, a.World.CurrentDate.TotalMilliseconds));
        Assert.Equal(carries ? a.Hero.Id.Value : 0, a.Other.Combat!.RetaliateTarget);
    }

    /// <summary>Um cauteloso de corpo igual ao de quem bate: sem nada a mais, foge.</summary>
    private static PowerArena Cautious(string powers, string granted, int risk = 80, int stability = 50, string block = "")
    {
        var a = Of(3, powers, granted, apart: 1, block: block);
        ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Hero.Id, granted);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, granted).IsSuccess);
        a.Hero.SetBody(1.75, 70, 28);
        a.Other.SetBody(1.75, 70, 28);
        a.Other.RewritePersonality(Personality.Create(20, 40, 50, stability, 50, 50, 50, 50, 50, risk).Value!);
        return a;
    }

    private static CombatReaction Decides(PowerArena a) => PlayerCombat.Decide(a.World, a.Ctx, a.Other, a.Hero, a.World.CurrentDate.TotalMilliseconds);

    [Fact]
    public void Who_carries_an_attack_that_works_now_counts_on_it_and_who_does_not_decides_as_before()
    {
        var a = Cautious(Ray, "raio");
        Assert.Equal(CombatReaction.Retaliate, Decides(a));
        ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Other.Id, "raio");
        Assert.Equal(CombatReaction.Flee, Decides(a));
        Assert.Equal(1, PowerConduct.Backing(a.World, a.Ctx, a.Other, a.Hero));
    }

    [Fact]
    public void A_power_useless_in_a_fight_gives_no_courage_and_one_that_shields_does()
    {
        Assert.Equal(CombatReaction.Flee, Decides(Cautious(Power("faro", "\"attribute.perception:5\""), "faro")));
        Assert.Equal(CombatReaction.Retaliate, Decides(Cautious(Power("couro", "\"combat.resist:all:80\"", mode: "Passive"), "couro")));
    }

    [Fact]
    public void A_coward_or_a_wounded_person_still_flees_and_who_loves_the_aggressor_does_not_strike()
    {
        var coward = Cautious(Ray, "raio", risk: 100, stability: 0);
        coward.Other.SetHealth(75);
        Assert.Equal(CombatReaction.Flee, Decides(coward));
        var hurt = Cautious(Ray, "raio");
        hurt.Other.SetHealth(35);
        Assert.Equal(CombatReaction.Flee, Decides(hurt));
        var fond = Cautious(Ray, "raio");
        long now = fond.World.CurrentDate.TotalHours;
        fond.World.GetOrCreateRelationship(new RelationshipKey(fond.Other.Id, fond.Hero.Id), now).CopyAxesFrom(Relationship.FromAxes(90, 95, 50, 0, now));
        Assert.NotEqual(CombatReaction.Retaliate, Decides(fond));
    }

    /// <summary>Quem só sabe prender conta com isso mesmo sem ser gentil: é o que ele faria na hora.</summary>
    [Fact]
    public void A_power_that_only_binds_counts_for_who_would_use_it()
    {
        var a = Cautious(Power("laco", "\"combat.grab:14:9000\""), "laco");
        Assert.True(PowerConduct.Backing(a.World, a.Ctx, a.Other, a.Hero) > 2);
        Assert.Equal(CombatReaction.Retaliate, Decides(a));
    }

    /// <summary>Dois que portam: quem começou e levou o troco não recomeça a briga.</summary>
    [Fact]
    public void Who_started_it_and_got_the_answer_does_not_start_again()
    {
        var a = Cautious(Ray, "raio", risk: 20, stability: 90);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "raio").IsSuccess);
        a.Hero.ReleaseController();
        a.Hero.RewritePersonality(Personality.Create(20, 40, 50, 90, 50, 50, 50, 50, 50, 5).Value!);
        a.Fast(0);
        long now = a.World.CurrentDate.TotalMilliseconds;
        PowerConduct.Defends(a.World, a.Other, a.Hero, now);
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Other, "raio", a.Hero.Id, null).IsSuccess);
        Assert.True(a.Hero.Health < 100);
        Assert.Equal(0, a.Hero.Combat!.RetaliateAtMs);
    }

    [Theory]
    [InlineData(1.0, true)]
    [InlineData(0.05, false)]
    public void Without_the_energy_it_costs_a_power_gives_no_courage(double start, bool counts)
    {
        string ray = Power("raio", "\"combat.beam:luz:40:20\"", costs: "\"energy.spend:30\"", extra: FormattableString.Invariant($"\"Energy\": {{ \"Max\": 100, \"Start\": {start} }}"));
        var a = Cautious(ray, "raio");
        Assert.Equal(counts, PowerConduct.Backing(a.World, a.Ctx, a.Other, a.Hero) > 1.5);
        Assert.Equal(counts ? CombatReaction.Retaliate : CombatReaction.Flee, Decides(a));
    }

    /// <summary>#1426: o ataque que vem de um objeto (um canhão no braço, sem estar na mão) conta para quem o porta; largado no chão, não.</summary>
    [Fact]
    public void An_attack_that_comes_from_an_object_counts_only_while_one_carries_it()
    {
        string cannon = "\"Origins\": { \"Artifacts\": [{ \"Id\": \"canhao\", \"Parts\": [{ \"Shape\": \"Cylinder\", \"LengthMm\": 300, \"WidthMm\": 90, \"HeightMm\": 90, \"WallMm\": 5, \"Material\": 1 }], \"Powers\": [\"jato\"], \"LifeHours\": 5000, \"Value\": 500 }] }";
        var a = Of(3, Power("jato", "\"combat.beam:frio:40:20\"") + ", " + Ray, "raio", apart: 1, block: cannon);
        ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Hero.Id, "raio");
        var piece = Assert.Single(a.World.PowerOrigins!.Artifacts);
        var bearer = a.World.FindNpc(new LivingWorld.Domain.Shared.NpcId(piece.BearerId))!;
        var foe = a.Hero.Id == bearer.Id ? a.Other : a.Hero;
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        Place(a.World, foe, at);
        Place(a.World, bearer, new CellCoord(at.X + 1, at.Y));
        Assert.False(a.World.Invention!.Holds(bearer.Id.Value, piece.ItemId));
        Assert.True(PowerConduct.Backing(a.World, a.Ctx, bearer, foe) > 1.5);
        Assert.True(PowerArtifacts.CastOut(a.World, a.Ctx, piece, new CellCoord(at.X + 30, at.Y)));
        Assert.Equal(1, PowerConduct.Backing(a.World, a.Ctx, bearer, foe));
    }

    [Fact]
    public void What_recharges_or_what_one_hides_from_onlookers_does_not_count()
    {
        var a = Cautious(Power("raio", "\"combat.beam:luz:40:20\"", extra: Seen + ", \"Cast\": { \"CooldownMs\": 60000 }"), "raio");
        Assert.True(PowerConduct.Backing(a.World, a.Ctx, a.Other, a.Hero) > 1.5);
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Other, "raio", a.Hero.Id, null).IsSuccess);
        a.Hero.SetHealth(100);
        Assert.Equal(1, PowerConduct.Backing(a.World, a.Ctx, a.Other, a.Hero));
        a.Fast(61_000);
        a.Hero.SetHealth(100);
        a.Other.SetHealth(100);
        Place(a.World, a.Other, new CellCoord(PlayerGround.PoseOf(a.World, a.Hero).X + 1, PlayerGround.PoseOf(a.World, a.Hero).Y));
        Assert.True(PowerConduct.Backing(a.World, a.Ctx, a.Other, a.Hero) > 1.5); // passou a recarga, volta a contar

        var secret = Cautious(Ray, "raio", risk: 95, block: City("hostility:80"));
        var at = PlayerGround.PoseOf(secret.World, secret.Other);
        var onlooker = secret.World.Npcs.First(n => n.IsAlive && n.Id != secret.Hero.Id && n.Id != secret.Other.Id && n.Household != secret.Other.Household);
        Place(secret.World, onlooker, new CellCoord(at.X + 1, at.Y));
        onlooker.SetCurrentActionAtMs(ActionType.Idle, secret.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(1, PowerConduct.Backing(secret.World, secret.Ctx, secret.Other, secret.Hero));
        DoubleLife.Begin(secret.World, secret.Other, HiddenLife.Outlaw, "Vulto"); // de máscara, quem olha não sabe quem ele é: não há o que esconder
        Assert.Equal(1, PowerConduct.Backing(secret.World, secret.Ctx, secret.Other, secret.Hero));
        secret.World.SetDoubleLife(secret.World.DoubleLifeOf(secret.Other.Id.Value)! with { Masked = true });
        Assert.True(PowerConduct.Backing(secret.World, secret.Ctx, secret.Other, secret.Hero) > 1.5);
    }

    [Fact]
    public void Who_lives_where_powers_are_hated_hides_it_before_witnesses_and_shows_it_when_alone_or_bold()
    {
        Assert.False(UsedPower2(Provoked(Shy, City("hostility:80"))));
        Assert.True(UsedPower2(Provoked(Shy, City("hostility:80"), bystanders: 0)));
        Assert.True(UsedPower2(Provoked(Shy, City("awe:80"))));
        Assert.True(UsedPower2(Provoked(Bold, City("fear:30"))));
        static bool UsedPower2(PowerArena a) => UsedPower(a, a.Other);
    }

    [Fact]
    public void Who_cares_goes_against_the_aggressor_and_who_does_not_stays_out()
    {
        bool Helped(int altruism, int risk)
        {
            var a = Of(3, Ray, "raio", apart: 4, player: false);
            a.Hero.RewritePersonality(Traits(40, risk, 50, 50, altruism));
            var victim = a.World.Npcs.First(n => n.IsAlive && n.Household == a.Hero.Household && n.Id != a.Hero.Id);
            Place(a.World, victim, new CellCoord(PlayerGround.PoseOf(a.World, a.Other).X, PlayerGround.PoseOf(a.World, a.Other).Y + 1));
            victim.SetHealth(100);
            a.Hero.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
            a.Fast(Fine);
            Strike(a, a.Other, victim);
            a.Fast(1500);
            return UsedPower(a, a.Hero) && a.Other.Health < 100;
        }

        Assert.True(Helped(altruism: 95, risk: 5));
        Assert.False(Helped(altruism: 0, risk: 100));
    }

    [Theory]
    [InlineData("movement.leap:20:4", false)]
    [InlineData("movement.ascend:12:6", true)]
    public void Who_flees_leaves_by_the_air_and_who_rose_comes_down_when_the_fight_is_over(string effect, bool rises)
    {
        var a = Of(3, Power("fuga", $"\"{effect}\""), "fuga", apart: 1, player: false);
        a.Fast(0);
        a.Hero.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
        Assert.True(PowerConduct.Escape(a.World, a.Ctx, a.Hero, a.Other));
        a.Fast(3000);
        if (!rises)
        {
            Assert.True(PlayerCombat.MetersBetween(a.World, a.Hero, a.Other) > 6);
            return;
        }
        Assert.True(PowerMobility.HeightM(a.World, a.Hero) > 5);
        PowerMobility.CheckHold(a.World, a.Ctx, a.Hero, hourly: true);
        a.Fast(5000);
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));
    }

    /// <summary>#659: perto da borda, a mira a toda distância cai fora do mapa e o uso a recusa: quem tinha para onde saltar ficava parado diante de quem
    /// ataca. Em todo chão aberto do mapa de onde um salto afasta mais de 6 m, a pessoa foge, caia a mira fora do mapa, na água ou num prédio.</summary>
    [Fact]
    public void Who_has_somewhere_to_leap_flees_whatever_the_far_aim_falls_on()
    {
        var a = Of(3, Power("fuga", "\"movement.leap:20:4\""), "fuga", apart: 1, player: false);
        var (world, map) = (a.World, a.World.Map);
        a.Fast(0);
        Assert.True(LivingWorld.Simulation.Extraordinary.Mechanics.LeapMechanic.Leap.TryParse("movement.leap:20:4", out var leap));
        var rested = a.State;
        bool Free(CellCoord c) => map.TryGetCell(c, out _) && PowerMobility.ObstacleM(world, c) <= 0;
        int far = (int)(leap.RangeM * 0.95 / world.Players.CellM), outside = 0, water = 0, building = 0;
        foreach (var cell in map.Cells.Select(c => c.Coord))
        {
            var beside = new CellCoord(cell.X + 1, cell.Y);
            if (!Free(cell) || !Free(beside)) continue;
            Place(world, a.Hero, cell);
            Place(world, a.Other, beside);
            var (hx, hy) = PlayerCombat.Where(world, a.Hero);
            if ((int)hx != cell.X || (int)hy != cell.Y) continue;
            bool canLeap = new[] { (0, -1), (0, 1), (-1, 0) }.Any(d => Enumerable.Range(4, 5).Any(n =>
                PowerMobility.PlanLeap(world, a.Hero, "fuga", leap, new CellCoord(cell.X + d.Item1 * n, cell.Y + d.Item2 * n)) is { IsSuccess: true, Value.Landing: { } l }
                && map.TryGetCell(l, out _) && Math.Max(Math.Abs(l.X - cell.X), Math.Abs(l.Y - cell.Y)) >= 5));
            if (!canLeap) continue;
            foreach (var (dx, dy) in new[] { (0, -1), (0, 1), (-1, 0) })
            {
                var aim = new CellCoord(cell.X + dx * far, cell.Y + dy * far);
                if (!map.TryGetCell(aim, out var on)) outside++;
                else if (on.HasWater) water++;
                else if (PowerMobility.ObstacleM(world, aim) > 0) building++;
            }
            Assert.True(PowerConduct.Escape(world, a.Ctx, a.Hero, a.Other), $"parado em {cell}");
            var air = PowerMobility.AirOf(world, a.Hero)!;
            Assert.True(map.TryGetCell(new CellCoord((int)(air.ToX / FinePose.PerCell), (int)(air.ToY / FinePose.PerCell)), out _));
            world.UpsertExtraordinaryCarrier(rested);
        }
        Assert.True(outside > 50 && water > 50 && building > 50, $"miras fora {outside}, na água {water}, em prédio {building}");
    }

    [Theory]
    [InlineData("fear:80")]
    [InlineData("awe:80")]
    [InlineData("hostility:80")]
    public void The_city_that_sees_feels_what_its_culture_teaches_once_a_day(string reaction)
    {
        var a = Of(3, Power("lume", "\"energy.restore:5\"", extra: "\"Energy\": { \"Max\": 50, \"Start\": 0.5 }, " + Seen), "lume", apart: 6, block: City(reaction));
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        var others = a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.Household != a.Hero.Household).Take(2).ToList();
        foreach (var o in others) Place(a.World, o, new CellCoord(at.X + 1, at.Y));
        others[0].SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
        others[1].SetCurrentActionAtMs(ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds);
        var before = PsycheMechanic.AffectOf(a.World, others[0], a.World.CurrentDate.TotalHours);

        for (int i = 0; i < 2; i++) Assert.True(a.Service.UsePower(a.World, "alan", "lume", null, null, null).Value!.Applied);

        var after = PsycheMechanic.AffectOf(a.World, others[0], a.World.CurrentDate.TotalHours);
        Assert.Single(others[0].Psyche!.Memories, m => m.Kind == LifeEventKind.SawPower && m.Other == a.Hero.Id.Value);
        Assert.DoesNotContain(others[1].Psyche?.Memories ?? [], m => m.Kind == LifeEventKind.SawPower); // dormia
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.ExtraordinaryCulturalReaction && e.Payload.EndsWith("|brilho|costume", StringComparison.Ordinal));
        double infamy = Justice.InfamyOf(a.World, a.Hero.Id.Value, a.World.CurrentDate.TotalHours).All;
        var grudge = a.World.Crime!.GrudgeOf(others[0].Id.Value, a.Hero.Id.Value);
        if (reaction.StartsWith("fear", StringComparison.Ordinal)) Assert.True(after.Fear > before.Fear);
        if (reaction.StartsWith("awe", StringComparison.Ordinal)) Assert.True(after.Joy > before.Joy);
        if (reaction.StartsWith("hostility", StringComparison.Ordinal)) Assert.True(after.Anger > before.Anger && grudge is not null && infamy > 0);
        else Assert.Null(grudge);
    }

    /// <summary>Fase 16: a mesma semente, o mesmo poder e as mesmas pessoas; só o costume muda, e o sentimento por quem porta o poder vai para lados contrários.</summary>
    [Fact]
    public void The_same_power_in_the_same_world_pulls_opposite_cultures_in_opposite_directions()
    {
        for (ulong seed = 1; seed <= 10; seed++)
        {
            double admired = Affection(seed, "awe:80"), hated = Affection(seed, "hostility:80");
            Assert.True(admired > 0 && hated < 0, $"semente {seed}: quem admira {admired:0.###}, quem odeia {hated:0.###}");
        }

        static double Affection(ulong seed, string reaction)
        {
            var a = Of(seed, Power("lume", "\"energy.restore:5\"", extra: "\"Energy\": { \"Max\": 50, \"Start\": 0.5 }, " + Seen), "lume", apart: 6, block: City(reaction));
            var at = PlayerGround.PoseOf(a.World, a.Hero);
            var witness = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.Household != a.Hero.Household);
            Place(a.World, witness, new CellCoord(at.X + 1, at.Y));
            witness.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
            var key = new RelationshipKey(witness.Id, a.Hero.Id);
            var known = a.World.GetOrCreateRelationship(key, 0);
            for (int i = 0; i < 10; i++) known.ApplyEvent(RelationshipEventType.Help, a.World.FamilyRules); // conhecidos de antes: há o que ganhar e o que perder
            double before = known.Affection;
            Assert.True(a.Service.UsePower(a.World, "alan", "lume", null, null, null).Value!.Applied);
            return a.World.Relationships[key].Affection - before;
        }
    }

    [Fact]
    public void A_response_without_a_reaction_only_goes_to_the_record()
    {
        var a = Of(3, Ray, "raio", apart: 6, block: City("fear:80").Replace(", \"Reaction\": \"fear:80\"", ""));
        a.Service.UsePower(a.World, "alan", "raio", a.Other.Id.Value, null, null);
        Assert.DoesNotContain(a.Other.Psyche?.Memories ?? [], m => m.Kind == LifeEventKind.SawPower);
        Assert.Null(a.State.Runtime?.Witnesses);
    }

    [Fact]
    public void The_free_time_offer_skips_what_recharges_what_aims_at_someone_and_includes_what_the_form_gives()
    {
        string calm = Power("calma", "\"energy.restore:5\"", extra: "\"Energy\": { \"Max\": 50, \"Start\": 0.5 }, \"Cast\": { \"CooldownMs\": 5000 }, "
            + "\"Forms\": [{ \"Id\": \"alta\", \"Powers\": [\"sopro\"] }]");
        var a = Of(3, string.Join(", ", calm, Ray, Power("sopro", "\"energy.restore:1\"")), "calma", player: false);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "raio").IsSuccess);
        IEnumerable<string> Offered() => PowerOpportunityProvider.ApplicableTo(a.World, a.Hero, 0).Select(o => o.PowerId);
        Assert.Equal(["calma"], Offered());
        Assert.True(PowerCommands.Form(a.World, a.Ctx, a.Hero, "alta").IsSuccess);
        Assert.Equal(["calma", "sopro"], Offered());
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "calma", null, null).Value!.Applied);
        Assert.Equal(["sopro"], Offered());
    }

    [Fact]
    public void An_idle_npc_with_a_low_reserve_recharges_and_the_player_body_does_not_by_itself()
    {
        string core = Power("nucleo", extra: "\"Energy\": { \"Max\": 100, \"Start\": 0.1, \"ChargePerSecond\": 1 }");
        long? Charging(bool player)
        {
            var a = Of(3, core, "nucleo", player: player);
            a.Hero.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
            PowerConduct.Rest(a.World, a.Ctx, a.Hero);
            return a.State.Runtime?.ChargeFromMs;
        }

        Assert.NotNull(Charging(player: false));
        Assert.Null(Charging(player: true));
    }

    [Fact]
    public void A_malformed_reaction_is_refused_at_load_citing_the_field() =>
        Assert.Contains("Extraordinary.CulturalResponses[].Reaction", LoadError(Ray, City("raiva:10")));
}
