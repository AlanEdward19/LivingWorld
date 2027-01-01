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
