using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;
using static LivingWorld.Tests.Unit.Players.PlayerWalkTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: o poder que se estuda, no mundo que o dado do jogo traz pronto: varinha, feitiço, erro, aula, segredo, bairro escondido, poção e vassoura.</summary>
public partial class PowerStudyTests
{
    private const string PeriodId = "ladeira-das-andorinhas", PackId = "varinha-e-vassoura", Wand = "varinha";

    private static string Period() => PackFixtures.Edit(PackFixtures.Read("periods", $"{PeriodId}.json"), root => root.Remove(PeriodPacks.Key));

    private static WorldPack Pack(Action<JsonObject>? change = null)
    {
        var pack = WorldPack.Parse(PackFixtures.Edit(PackFixtures.Read("packs", PackId, "pack.json"), root => change?.Invoke(root["blocks"]!["Extraordinary"]!["Study"]!.AsObject())));
        Assert.True(pack.IsSuccess, pack.Error);
        return pack.Value!;
    }

    private sealed class Scene
    {
        public WorldState World { get; }
        public WorldClock Clock { get; }
        public AllEvents Sink { get; } = new();
        public TickContext Ctx => new(World, World.Rng, World.Scheduler, Sink);
        public Npc Hero { get; }
        public Npc Folk { get; }
        public Npc Outsider { get; }
        public CellCoord Start { get; }

        public Scene(int hours = 2, Action<JsonObject>? study = null)
        {
            // o mundo pronto começa no dia da carta (PowerChapterTests); aqui o aluno já tem 17 anos, varinha e o primeiro feitiço
            var (world, clock) = PackFixtures.World(PackFixtures.Edit(Period(), root =>
            {
                var hero = root["AuthoredHouseholds"]![0]!["Members"]![0]!;
                (hero["AgeYears"], hero["ProfessionId"]) = (17, 1);
            }), Pack(block =>
            {
                block["Folk"]!["Born"]!.AsArray().Insert(0, JsonNode.Parse("""{"Power": "acendalha", "People": ["Pedro"]}"""));
                study?.Invoke(block);
            }));
            World = world;
            world.UsePlayers(world.Players with { BodyPace = false });
            Clock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, Sink);
            Clock.Run(world, hours);
            Hero = world.FindNpc(new(0))!;
            Folk = world.Npcs.First(n => n.Household != Hero.Household && Has(n, "mao-vazia") && n.AgeYears(world.CurrentDate) is > 30 and < 60);
            Outsider = world.Npcs.First(n => n.Household != Hero.Household && world.CarrierOf(n.Id) is null && n.AgeYears(world.CurrentDate) is > 25 and < 60
                && world.FindHousehold(n.Household!.Value)!.Members.All(m => world.CarrierOf(m) is null));
            Place(world, Hero, world.FindHousehold(Hero.Household!.Value)!.Location); // a cena é na rua da cidade, não na vila escondida, aonde ele pode ter ido passear
            Start = OpenRun(world, Hero, 7);
        }

        public bool Has(Npc npc, string power) => World.CarrierOf(npc.Id)?.PowerIds.Contains(power) == true;

        /// <summary>Os dois sozinhos em chão aberto, inteiros e com o feitiço sabido (ou não).</summary>
        public void Face(Npc a, Npc b, int apart, int skill = 1000)
        {
            foreach (var npc in World.Npcs) if (npc.Id != a.Id && npc.Id != b.Id && npc.IsAlive) Place(World, npc, new CellCoord(1, 1));
            Place(World, a, Start);
            Place(World, b, new CellCoord(Start.X + apart, Start.Y));
            foreach (var npc in new[] { a, b })
            {
                npc.SetHealth(100);
                npc.SetCombat(null);
                Fill(npc);
                foreach (var spell in World.Extraordinary.Study!.Spells) if (Has(npc, spell.Power)) StudyPeople.Edit(World, npc.Id).Skill[spell.Power] = skill;
            }
        }

        public void Fill(Npc npc)
        {
            if (World.CarrierOf(npc.Id) is { } state) World.UpsertExtraordinaryCarrier(state with { Runtime = new() { EnergyMilli = 100_000, EnergyAtMs = World.CurrentDate.TotalMilliseconds } });
        }

        public string Cast(Npc npc, string power, Npc? at = null, CellCoord? cell = null)
        {
            var used = PowerCommands.Use(World, Ctx, npc, power, at?.Id, cell);
            return used.IsSuccess ? used.Value!.Reason ?? "" : used.Error!;
        }

        public void Wait(int seconds)
        {
            for (int i = 0; i < seconds; i++) Clock.Tick(World, 1000);
        }

        /// <summary>Lança até sair: mesmo o mestre erra de vez em quando.</summary>
        public void Land(Npc npc, string power, Npc? at = null, CellCoord? cell = null)
        {
            string last = "";
            for (int i = 0; i < 6; i++)
            {
                Fill(npc);
                if ((last = Cast(npc, power, at, cell)) == "") return;
                Clock.Tick(World, 10_000);
                if (at is not null) Face(npc, at, 3);
            }
            Assert.Fail($"{power}: {last}");
        }
    }

    [Fact]
    public void The_wizard_world_opens_with_wands_brooms_and_a_first_generation_student()
    {
        var s = new Scene();
        var w = s.World;

        Assert.True(s.Has(s.Hero, "acendalha") && PowerArtifacts.Bears(w, s.Hero.Id, Wand) && PowerArtifacts.Bears(w, s.Hero.Id, "vassoura"));
        Assert.Equal(0, StudyPeople.Skill(w, s.Hero.Id, "puxa-e-leva")); // nasceu de gente de fora: nada sabe
        Assert.True(StudyPeople.Skill(w, s.Folk.Id, "mao-vazia") > 300);
        Assert.False(PowerArtifacts.Bears(w, s.Outsider.Id, Wand));
        Assert.All(StudyPeople.All(w, w.Extraordinary.Study!), n => Assert.Equal(n.AgeYears(w.CurrentDate) >= 11, PowerArtifacts.Bears(w, n.Id, Wand)));
        Assert.InRange(w.Buildings.Count(b => b.Position is { X: >= 46, Y: >= 44 }), 2, 20); // a oficina e a escola estão na rua escondida
    }

    [Fact]
    public void Without_the_wand_no_spell_comes_out_and_disarming_takes_it_from_the_hand()
    {
        var s = new Scene();
        s.Face(s.Hero, s.Folk, 3);
        s.Land(s.Folk, "mao-vazia", s.Hero);
        Assert.Contains("caiu da mão", s.Cast(s.Hero, "acendalha"));

        s.Wait(13);
        Assert.DoesNotContain("caiu da mão", s.Cast(s.Hero, "acendalha"));

        s.World.SetPowerOrigins(s.World.PowerOrigins! with { Artifacts = s.World.PowerOrigins.Artifacts.Where(a => a.BearerId != s.Hero.Id.Value).ToList() });
        Assert.Contains("sem varinha", s.Cast(s.Hero, "acendalha"));
    }

    [Fact]
    public void Who_never_trained_misses_often_learns_by_trying_and_a_master_hardly_misses()
    {
        var s = new Scene();
        int Misses(int skill)
        {
            int missed = 0;
            for (int i = 0; i < 60; i++)
            {
                s.Face(s.Folk, s.Outsider, 6, skill);
                if (s.Cast(s.Folk, "acendalha").StartsWith("resolution:", StringComparison.Ordinal)) missed++;
                s.Clock.Tick(s.World, 2000);
            }
            return missed;
        }
        int novice = Misses(0), master = Misses(1000);
        Assert.InRange(novice, 15, 42); // 45 em cem
        Assert.InRange(master, 0, 4);

        s.Face(s.Folk, s.Outsider, 6, 0);
        int before = StudyPeople.Skill(s.World, s.Folk.Id, "acendalha");
        s.Cast(s.Folk, "acendalha");
        Assert.True(StudyPeople.Skill(s.World, s.Folk.Id, "acendalha") > before);
    }

    [Fact]
    public void A_spell_just_learned_has_one_draw_only_and_what_is_not_a_spell_still_slips()
    {
        var s = new Scene();
        var w = s.World;
        Assert.NotNull(w.Extraordinary.Mastery); // #1444: todo mundo novo com poderes tem níveis de domínio
        s.Face(s.Folk, s.Outsider, 6);
        double Slip(string power)
        {
            var carrier = w.CarrierOf(s.Folk.Id)!;
            var paths = carrier.Runtime!.Paths?.Where(p => p.PowerId != power).ToList() ?? [];
            return PowerMastery.SlipChance(w, carrier with { Runtime = carrier.Runtime with { Paths = [.. paths, new PowerPath { PowerId = power, New = true }] } }, PowerEffects.Find(w, power)!);
        }
        Assert.Equal(0, Slip("acendalha")); // o erro do feitiço é o do estudo
        var other = w.Extraordinary.Descriptors.First(d => w.Extraordinary.Study!.Spell(d.Id) is null && PowerMastery.Teaches(d));
        Assert.True(Slip(other.Id) > 0, other.Id);
    }

    [Fact]
    public void A_missed_spell_can_hurt_whoever_cast_it_but_never_kills()
    {
        var s = new Scene(study: study =>
        {
            foreach (var spell in study["Spells"]!.AsArray()) (spell!["Difficulty"], spell["Floor"], spell["Backfire"]) = (1000, 950, JsonNode.Parse("""[{"Harm":"wound:90","Chance":1000}]"""));
        });
        s.Face(s.Folk, s.Outsider, 3, 0);
        for (int i = 0; i < 6; i++) { s.Fill(s.Folk); s.Cast(s.Folk, "acendalha"); s.Clock.Tick(s.World, 2000); }
        Assert.Contains(s.Sink.Events, e => e.Kind == WorldEventKind.SpellBackfired);
        Assert.True(s.Folk.IsAlive && s.Folk.Health is >= 1 and < 100);
    }

    [Fact]
    public void Light_goes_with_the_caster_and_wakes_the_lamps_of_the_room()
    {
        var s = new Scene();
        var w = s.World;
        s.Face(s.Hero, s.Outsider, 6);
        s.Land(s.Hero, "acendalha");
        Assert.True(SpellActs.Lit(w, s.Hero));
        for (int i = 0; i < 31; i++) s.Clock.Tick(w, 60_000);
        Assert.False(SpellActs.Lit(w, s.Hero));

        var home = w.FindBuilding(w.FindHousehold(s.Hero.Household!.Value)!.Dwelling!.Value)!;
        var lamps = HomeFurniture.Of(home, w.ObjectCatalog!).Select((p, i) => (p, i)).Where(p => p.p.Spot is not null && w.ObjectCatalog!.Find(p.p.Id) is { } lamp && HomeTending.LightUse(lamp, true) is not null).ToList();
        Assert.NotEmpty(lamps);
        foreach (var (_, i) in lamps) w.SetLight(home.Id.Value, i, false);
        foreach (var (piece, _) in lamps.Take(1))
            Place(w, s.Hero, new CellCoord(home.Position!.Value.X + piece.Spot!.Value.Cell.X, home.Position.Value.Y + piece.Spot.Value.Cell.Y));
        SpellActs.Light(w, s.Hero, 60_000);
        Assert.Contains(lamps, l => w.Lights!.IsOn(home.Id.Value, l.i));
    }

    [Fact]
    public void Moving_throws_a_person_and_opening_and_mending_change_the_building()
    {
        var s = new Scene();
        var w = s.World;
        s.Face(s.Folk, s.Outsider, 3);
        s.Outsider.SetCurrentActionAtMs(ActionType.Idle, w.CurrentDate.TotalMilliseconds);
        s.Land(s.Folk, "puxa-e-leva", s.Outsider);
        Assert.True(PlayerGround.PoseOf(w, s.Outsider).X > s.Start.X + 3); // empurrado para longe de quem lançou
        Assert.Contains("longe", s.Cast(s.Folk, "mao-vazia", w.Npcs.First(n => n.IsAlive && n.CurrentLocation == new CellCoord(1, 1))) + s.Cast(s.Folk, "puxa-e-leva", w.Npcs.First(n => n.IsAlive && n.CurrentLocation == new CellCoord(1, 1))));

        var home = w.FindBuilding(w.FindHousehold(s.Outsider.Household!.Value)!.Dwelling!.Value)!;
        var front = Doors.FrontOf(home)!.Value;
        var step = PlayerGround.DoorOf(home)!.Value.Doorstep;
        Place(w, s.Folk, step);
        w.SetDoor(new DoorMark { Building = home.Id.Value, Ax = front.A.X, Ay = front.A.Y, Bx = front.B.X, By = front.B.Y, State = Doors.Locked, Who = -1, Why = Doors.WhyNight }, Doors.Open);
        Assert.True(Doors.FrontIsShut(w, home));
        Assert.Equal(home.Id, SpellActs.ShutDoor(w, s.Folk, step, 8)!.Id);
        Until(s, "abre-tranca", step);
        Assert.False(Doors.FrontIsShut(w, home));

        home.TakeDamage(300);
        Until(s, "junta-caco", step);
        Assert.Equal(180, home.DamagePm);

        static void Until(Scene s, string power, CellCoord at)
        {
            string last = "?";
            for (int i = 0; i < 6 && last != ""; i++)
            {
                s.Fill(s.Folk);
                last = s.Cast(s.Folk, power, null, at);
            }
            Assert.Equal("", last);
        }
    }

    [Fact]
    public void The_ward_holds_part_of_every_kind_of_damage_for_a_while()
    {
        var s = new Scene();
        s.Face(s.Folk, s.Outsider, 3);
        Assert.Equal(1, PowerCombat.Passes(s.World, s.Folk, "impact"));
        s.Land(s.Folk, "casca-de-ar");
        Assert.Equal(0.4, PowerCombat.Passes(s.World, s.Folk, "impact"), 3);
        s.Wait(21);
        Assert.Equal(1, PowerCombat.Passes(s.World, s.Folk, "impact"));
    }

    /// <summary>#1426: o que o feitiço de duelo pesa na decisão de brigar: a chance de acertar, e nada fora do alcance ou sem a varinha na mão.</summary>
    [Fact]
    public void A_duel_spell_counts_by_its_chance_and_not_at_all_out_of_reach_or_disarmed()
    {
        var s = new Scene();
        var other = s.World.Npcs.First(n => n.Id != s.Folk.Id && n.Household != s.Folk.Household && s.Has(n, "mao-vazia"));
        s.Face(s.Folk, other, 3);
        var rules = s.World.Extraordinary.Study!;
        double Chance(string power) => 1 - SpellCasting.MissPm(s.World, s.Folk, rules.Spells.First(x => x.Power == power)) / 1000.0;
        double near = SpellCasting.Dueling(s.World, s.Ctx, s.Folk, other);
        Assert.Contains(rules.Spells, x => Math.Abs(Chance(x.Power) - near) < 1e-9);
        Assert.InRange(near, 0.05, 1);
        s.Face(s.Folk, other, 90);
        Assert.Equal(0, SpellCasting.Dueling(s.World, s.Ctx, s.Folk, other));
        s.Face(s.Folk, other, 3);
        StudyPeople.Edit(s.World, s.Folk.Id).DisarmedUntilMs = s.World.CurrentDate.TotalMilliseconds + 5000;
        Assert.Equal(0, SpellCasting.Dueling(s.World, s.Ctx, s.Folk, other));
    }

    [Fact]
    public void In_a_duel_a_resident_wards_disarms_or_throws_by_the_same_rules()
    {
        var s = new Scene();
        s.Face(s.Folk, s.Hero, 3);
        var other = s.World.Npcs.First(n => n.Id != s.Folk.Id && n.Household != s.Folk.Household && s.Has(n, "mao-vazia"));
        s.Face(s.Folk, other, 3);
        for (int i = 0; i < 8; i++)
        {
            SpellCasting.Duel(s.World, s.Ctx, s.Folk, other);
            s.Clock.Tick(s.World, 1000);
            s.Fill(s.Folk);
        }
        Assert.True(StudyPeople.Of(s.World, s.Folk.Id)!.WardPercent > 0);
        Assert.True(StudyPeople.Of(s.World, other.Id)!.DisarmedUntilMs > 0);
        Assert.Equal(other.Id.Value, s.Folk.Combat!.AnswersTo); // quem responde com feitiço se defende: não é agressor
        Assert.False(SpellCasting.Duel(s.World, s.Ctx, s.Outsider, other)); // quem não é do povo luta como sempre
    }

    [Fact]
    public void Classes_meet_at_the_hidden_school_and_only_who_was_there_learns()
    {
        var s = new Scene(24 * 5);
        var w = s.World;
        var held = s.Sink.Events.Where(e => e.Kind == WorldEventKind.PowerLessonHeld).ToList();
        Assert.True(held.Count >= 3, $"{held.Count} aulas");
        Assert.All(held, e => Assert.NotEqual("0", e.Payload.Split('|')[0]));
        Assert.True(w.PowerStudy!.People.Values.Count(p => p.LessonHours > 0) >= 6);
        Assert.All(w.PowerStudy.People.Values.Where(p => p.LessonHours > 0), p => Assert.InRange(w.FindNpc(new(p.Id))!.AgeYears(w.CurrentDate), 11, 24));
        Assert.Contains(w.PowerStudy.People.Values, p => p.LessonHours > 0 && StudyPeople.Has(w, new(p.Id), "puxa-e-leva"));

        // a mesma regra para quem falta: numa hora de aula, quem está longe não ganha nada
        var roster = w.PowerStudy.Rosters.First(r => r.Class == "primeiras-luzes");
        var lesson = w.Extraordinary.Study!.Classes.First(c => c.Id == roster.Class);
        var teacher = w.FindNpc(new(roster.Teacher))!;
        var place = StudyLessons.PlaceOf(w, lesson.Place, teacher)!.Value;
        Assert.Contains(w.Extraordinary.Study.Hidden, h => h.Has(place));
        Place(w, s.Hero, new CellCoord(1, 1));
        Assert.False(StudyLessons.There(w, s.Hero, place));
        Place(w, s.Hero, place);
        Assert.True(StudyLessons.There(w, s.Hero, place));
    }

    /// <summary>Uma turma marcada agora: quem ensina no lugar, um aluno lá e outro longe.</summary>
    private static (Npc Teacher, Npc There, Npc Away, CellCoord Place, string Spell) Lesson(Scene s, int hour = 16)
    {
        var w = s.World;
        var lesson = w.Extraordinary.Study!.Classes[0];
        while (w.CurrentDate.TotalHours % 24 != hour % 24 || !lesson.Days.Contains(w.Calendar.WeekdayOf((w.CurrentDate.TotalHours - 1) / 24))) s.Clock.Run(w, 1);
        var pupils = StudyPeople.All(w, w.Extraordinary.Study).Where(n => n.Id != s.Folk.Id && n.AgeYears(w.CurrentDate) is > 11 and < 60).Take(2).ToList();
        var place = StudyLessons.PlaceOf(w, lesson.Place, s.Folk)!.Value;
        foreach (var npc in new[] { s.Folk, pupils[0] }) Place(w, npc, place);
        Place(w, pupils[1], new CellCoord(1, 1));
        foreach (var npc in pupils.Append(s.Folk)) npc.SetCurrentActionAtMs(ActionType.Idle, w.CurrentDate.TotalMilliseconds);
        w.PowerStudy!.Rosters.Clear();
        w.PowerStudy.Rosters.Add(new() { Class = lesson.Id, City = s.Folk.City.ToString(), Day = (w.CurrentDate.TotalHours - 1) / 24, Teacher = s.Folk.Id.Value, Students = pupils.ConvertAll(n => n.Id.Value) });
        return (s.Folk, pupils[0], pupils[1], place, lesson.Id);
    }

    private static int Knows(Scene s, Npc npc) => StudyPeople.Of(s.World, npc.Id)?.Skill.Values.Sum() ?? 0;

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a última hora de uma aula que acaba à meia-noite também conta
    public void An_hour_of_class_teaches_who_is_there_and_nothing_to_who_is_away(bool midnight)
    {
        var s = new Scene(study: study => { if (midnight) study["Classes"]![0]!["Hour"] = 22; });
        var (_, there, away, _, _) = Lesson(s, midnight ? 24 : 17);
        int had = Knows(s, there), missed = Knows(s, away);
        StudyLessons.Teach(s.World, s.Ctx, s.World.Extraordinary.Study!);
        Assert.True(Knows(s, there) > had);
        Assert.Equal(missed, Knows(s, away));

        s.World.PowerStudy!.Rosters[0].Day--; // a turma de ontem não dá aula hoje
        had = Knows(s, there);
        StudyLessons.Teach(s.World, s.Ctx, s.World.Extraordinary.Study!);
        Assert.Equal(had, Knows(s, there));
    }

    [Fact]
    public void The_call_waits_for_sleep_and_never_makes_a_teacher_of_who_is_played()
    {
        var s = new Scene();
        var w = s.World;
        var (teacher, there, _, place, _) = Lesson(s);
        long now = w.CurrentDate.TotalHours;
        there.Invite(new(CustomKind.Lesson, place.X, place.Y, now, now + 2, 0, teacher.Id.Value));
        Assert.True(StudyLessons.Calls(w, there, ActionType.Idle, w.CurrentDate.TotalMilliseconds));
        foreach (var need in new[] { ActionType.Sleep, ActionType.Eat, ActionType.Buy }) Assert.False(StudyLessons.Calls(w, there, need, w.CurrentDate.TotalMilliseconds));

        teacher.Incarnate("alguem");
        foreach (var npc in w.Npcs) npc.Invite(null);
        StudyLessons.Call(w, s.Ctx, w.Extraordinary.Study!, StudyPeople.All(w, w.Extraordinary.Study!));
        Assert.All(w.PowerStudy!.Rosters, r => Assert.NotEqual(teacher.Id.Value, r.Teacher));
    }

    [Fact]
    public void What_is_written_before_the_first_hour_does_not_take_the_beginning_from_the_folk()
    {
        var (w, clock) = PackFixtures.World(Period(), Pack());
        StudyPeople.Edit(w, new(0));
        clock.Run(w, 1);
        Assert.True(w.PowerStudy!.People.Count > 5);
        Assert.NotNull(StudyPeople.Of(w, new(0))!.School);
        Assert.True(PowerArtifacts.Bears(w, Named(w, "Lídia").Id, Wand));
    }

    [Fact]
    public void An_outsider_who_sees_magic_costs_a_fine_then_a_ban_and_someone_erases_it()
    {
        var s = new Scene();
        var w = s.World;
        s.Face(s.Folk, s.Outsider, 5);
        s.Folk.CreditWallet(new(100));
        s.Folk.SetCurrentActionAtMs(ActionType.Idle, w.CurrentDate.TotalMilliseconds);
        long wallet = s.Folk.Wallet.Amount, vault = w.ActiveCities().First().Treasury.Amount;
        s.Land(s.Folk, "acendalha");
        Assert.True(StudySecrets.Remembers(w, s.Outsider.Id));
        Assert.Equal((wallet - 15, vault + 15), (s.Folk.Wallet.Amount, w.ActiveCities().First().Treasury.Amount));
        Assert.Contains(s.Outsider.Psyche!.Memories, m => m.Other == s.Folk.Id.Value && m.Kind == Domain.Cognition.LifeEventKind.SawPower);

        StudySecrets.Seen(w, s.Ctx, s.Folk, "acendalha"); // a mesma testemunha não conta duas vezes
        Assert.Equal(1, StudyPeople.Of(w, s.Folk.Id)!.Breaches);

        Assert.Contains(LifeRequests.WithPerson(w, s.Folk, s.Outsider), u => u.Id == "study-erase");
        Assert.True(LifeRequests.Do(w, s.Ctx, s.Folk, s.Outsider.Id.Value, "study-erase").IsSuccess);
        Assert.False(StudySecrets.Remembers(w, s.Outsider.Id));
        Assert.DoesNotContain(s.Outsider.Psyche!.Memories, m => m.Other == s.Folk.Id.Value && m.Kind == Domain.Cognition.LifeEventKind.SawPower);

        for (int i = 0; i < 2; i++)
        {
            StudySecrets.Seen(w, s.Ctx, s.Folk, "acendalha");
            w.PowerStudy!.Secrets.Clear();
        }
        Assert.Contains("suspenso", s.Cast(s.Folk, "acendalha"));
    }

    [Fact]
    public void Outsiders_never_find_the_hidden_street_and_see_nothing_of_it()
    {
        var s = new Scene();
        var w = s.World;
        var hidden = w.Extraordinary.Study!.Hidden[0];
        int row = hidden.Y + hidden.Height / 2; // a semente do mundo escolhe onde a rua fica
        CellCoord inside = new(hidden.X, row), outside = new(hidden.X - 1, row);
        Assert.DoesNotContain(w.Extraordinary.Study.Hidden, h => h.Has(outside));
        Place(w, s.Outsider, outside);
        Place(w, s.Hero, outside);
        Assert.Equal(StudySecrets.TurnedBack, PlayerGround.Step(w, s.Outsider, outside, inside).Error);
        Assert.NotEqual(StudySecrets.TurnedBack, PlayerGround.Step(w, s.Hero, outside, inside).Error);

        s.Face(s.Folk, s.Outsider, 5);
        Assert.Single(StudySecrets.Outsiders(w, w.Extraordinary.Study, s.Folk));
        Place(w, s.Folk, new CellCoord(hidden.X + 1, row));
        Place(w, s.Outsider, outside);
        Assert.Empty(StudySecrets.Outsiders(w, w.Extraordinary.Study, s.Folk));
    }

    [Fact]
    public void A_potion_takes_its_time_heals_by_the_chemistry_and_the_strong_one_poisons()
    {
        var s = new Scene();
        var w = s.World;
        (StudyPeople.Edit(w, s.Folk.Id).Vials, StudyPeople.Edit(w, s.Folk.Id).Brewing) = (null, null);
        foreach (string brew in new[] { "xarope-de-peito", "caldo-forte" }) StudyPeople.Edit(w, s.Folk.Id).Skill[brew] = 1000;

        Assert.True(LifeRequests.Do(w, s.Ctx, s.Folk, -1, "study-brew:xarope-de-peito").IsSuccess);
        Assert.Null(StudyPeople.Of(w, s.Folk.Id)!.Vials);
        s.Clock.Run(w, 8); // 90 min de fogo e 4 h 30 de colheita
        var vial = Assert.Single(StudyPeople.Of(w, s.Folk.Id)!.Vials!);
        Assert.InRange(vial.StrengthPm, 400, 900);

        s.Folk.SetHealth(50);
        Assert.True(LifeRequests.Do(w, s.Ctx, s.Folk, -1, "study-drink:xarope-de-peito").IsSuccess);
        Assert.InRange(s.Folk.Health, 56, 68);
        Assert.Null(StudyPeople.Of(w, s.Folk.Id)!.Vials);

        StudyPeople.Edit(w, s.Folk.Id).Vials = [new("caldo-forte", 938, 500), new("caldo-forte", 0, 1300)];
        s.Folk.SetHealth(40);
        Assert.Null(StudyBrews.Drink(w, s.Ctx, s.Folk, "caldo-forte"));
        Assert.Equal(40 + 38 - 4, s.Folk.Health); // força 938 de 40, menos 200 ‰ acima do seguro × 20
        Assert.Null(StudyBrews.Drink(w, s.Ctx, s.Folk, "caldo-forte"));
        Assert.Equal(74 - 20, s.Folk.Health);
    }

    [Fact]
    public void The_broom_flies_shows_in_the_drawing_and_a_lost_wand_is_bought_at_the_shop()
    {
        var s = new Scene();
        var w = s.World;
        s.Face(s.Hero, s.Folk, 6);
        Assert.Null(StudyKits.LookOf(w, s.Folk));
        var flown = PowerCommands.Use(w, s.Ctx, s.Hero, "voo-de-vassoura", null, null, 20);
        Assert.True(flown.IsSuccess && flown.Value!.Applied, flown.Error ?? flown.Value!.Reason);
        Assert.Equal("voo-de-vassoura", PowerMobility.AirOf(w, s.Hero)!.PowerId);
        Assert.Equal("na-vassoura", StudyKits.LookOf(w, s.Hero));

        var kit = w.Extraordinary.Study!.Kits[0];
        var wand = w.PowerOrigins!.Artifacts.First(a => a.BearerId == s.Folk.Id.Value && a.ArtifactId == Wand);
        w.SetPowerOrigins(w.PowerOrigins with { Artifacts = w.PowerOrigins.Artifacts.Where(a => a.ItemId != wand.ItemId).ToList() });
        Assert.True(StudyKits.Lacks(w, s.Folk, kit));
        s.Folk.CreditWallet(new(kit.Price + 2)); // e a parte de quem troca o dinheiro
        long had = s.Folk.Wallet.Amount;
        Assert.Null(StudyKits.Buy(w, s.Ctx, s.Folk, kit));
        Assert.Equal(had - kit.Price - 2, s.Folk.Wallet.Amount);
        Assert.True(PowerArtifacts.Bears(w, s.Folk.Id, Wand));

        long left = s.Folk.Wallet.Amount;
        s.Folk.LeaveHousehold(w.CurrentDate);
        Assert.NotNull(StudyKits.Buy(w, s.Ctx, s.Folk, kit)); // sem casa não leva, e não paga
        Assert.Equal(left, s.Folk.Wallet.Amount);
    }

    [Fact]
    public void The_same_seed_gives_the_same_world_and_the_save_keeps_the_study()
    {
        var (a, b) = (new Scene(30), new Scene(30));
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(b.World));

        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(a.World.PowerStudy!.People.Count, back.PowerStudy!.People.Count);
        Assert.Equal(a.World.Extraordinary.Study!.Spells.Count, back.Extraordinary.Study!.Spells.Count);
        Assert.All(back.PowerStudy.People.Values, p => Assert.Same(StringComparer.Ordinal, p.Skill.Comparer));
        foreach (var world in new[] { a.World, back }) a.Clock.Run(world, 24);
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(back));
    }

    [Fact]
    public void A_world_without_the_block_keeps_nothing_of_it() =>
        Assert.Null(PackFixtures.World(PackFixtures.Village).World.PowerStudy);

    [Fact]
    public void The_pack_turns_any_world_into_one_with_some_of_the_folk()
    {
        var (w, clock) = PackFixtures.World(PackFixtures.Village, Pack());
        clock.Run(w, 1);
        var folk = StudyPeople.All(w, w.Extraordinary.Study!);
        Assert.NotEmpty(folk);
        Assert.Contains(folk, n => PowerArtifacts.Bears(w, n.Id, Wand));
    }

    public static TheoryData<string, string, string> Bad => new()
    {
        { "Spells[0].Power", "\"nada\"", "Spells[0].Power: poder ausente 'nada'" },
        { "Spells[0].Conduit", "\"colher\"", "Spells[0].Conduit: objeto ausente 'colher'" },
        { "Spells[0].Difficulty", "1001", "Spells[0].Difficulty" },
        { "Spells[0].Backfire", "[{\"Harm\":\"age:3\"}]", "Backfire[0].Harm" },
        { "Spells[0].Novo", "1", "Novo" },
        { "Classes[0].Teaches", "[\"nada\"]", "Classes[0].Teaches: 'nada'" },
        { "Classes[0].Teaches", "[]", "Classes[0].Teaches: diga" },
        { "Classes[0].Days", "[7]", "Classes[0].Days[0]" },
        { "Brews[0].Effects", "[\"spell.open:3\"]", "Brews[0].Effects" },
        { "Folk", "null", "Folk" },
    };

    [Theory]
    [MemberData(nameof(Bad))]
    public void A_wrong_field_is_refused_by_name(string path, string value, string expected)
    {
        var pack = Pack(study =>
        {
            string[] parts = path.Split('.');
            JsonNode at = study;
            foreach (string part in parts[..^1]) at = part.EndsWith("[0]", StringComparison.Ordinal) ? at[part[..^3]]![0]! : at[part]!;
            at[parts[^1]] = JsonNode.Parse(value);
        });
        var merged = WorldPackMerger.Apply(PackFixtures.Village, [pack]);
        string error = merged.IsSuccess ? ScenarioLoaderV2.LoadWorld(merged.Value!.Json).Error! : merged.Error!;
        Assert.Contains(expected, error);
    }

    [Theory]
    [InlineData("Axis", "\"sorte\"", "não é eixo da química")]
    [InlineData("Substances", "[{\"Substance\":77}]", "substância 77 não existe")]
    public void A_recipe_outside_the_chemistry_of_the_world_is_refused(string field, string value, string expected)
    {
        var pack = Pack(study => study["Brews"]![0]![field] = JsonNode.Parse(value));
        Assert.Contains(expected, ScenarioLoaderV2.LoadWorld(WorldPackMerger.Apply(PackFixtures.Village, [pack]).Value!.Json).Error);
    }
}
