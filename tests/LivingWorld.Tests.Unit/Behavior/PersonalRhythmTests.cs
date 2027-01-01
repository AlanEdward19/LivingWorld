using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior;

/// <summary>#282 (ADR-0065): no mundo grande a rotina sai do estado de cada pessoa (cronotipo, turno do lugar, folga, cônjuge, noite,
/// cansaço), não de uma tabela global por hora. Cada teste nomeia o controle que o faria falhar.</summary>
public class PersonalRhythmTests
{
    private static Personality Traits(int conscientiousness, int impulsivity, int extroversion) =>
        Personality.Create(extroversion, 50, conscientiousness, 50, 50, 50, 50, 50, impulsivity, 50).Value!;

    private static readonly Personality Lark = Traits(conscientiousness: 95, impulsivity: 5, extroversion: 5);
    private static readonly Personality Owl = Traits(conscientiousness: 5, impulsivity: 95, extroversion: 95);

    private static WorldState World(ActionCatalog? catalog = null)
    {
        var world = ScenarioRunner.Create(1, initialPopulation: 0, actionCatalog: catalog).World;
        world.CurrentDate = world.CurrentDate.AddHours((24 - world.CurrentDate.Hour) % 24); // meia-noite de um dia cheio
        return world;
    }

    private static Npc Person(WorldState world, long id, Personality personality, ProfessionType profession, int age = 30)
    {
        var city = world.ActiveCities().First();
        var npc = new Npc(new NpcId(1000 + id), $"p{id} Galmor", Sex.Female, world.CurrentDate.AddYears(-age), ScenarioRunner.DefaultCulture, city.Location,
            motherId: null, fatherId: null, household: null, health: 100, personality: personality, profession: profession, currentLocation: city.Location, city: city.Id);
        world.AddNpc(npc);
        return npc;
    }

    private static ActionType At(WorldState world, Npc npc, long absHour)
    {
        var stage = world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));
        return CareerRoutine.At(world, npc, world.ActionCatalog, npc.Profession == ProfessionType.None ? null : npc.Profession, stage, absHour);
    }

    /// <summary>A primeira hora do dia <paramref name="day"/> (contado de hoje) com a ação; -1 se não há.</summary>
    private static int First(WorldState world, Npc npc, ActionType action, int day = 1, int fromHour = 0)
    {
        long start = (world.CurrentDate.TotalHours / 24 + day) * 24;
        for (int h = fromHour; h < 24; h++) if (At(world, npc, start + h) == action) return h;
        return -1;
    }

    private static int Count(WorldState world, Npc npc, ActionType action, int day)
    {
        long start = (world.CurrentDate.TotalHours / 24 + day) * 24;
        int n = 0;
        for (int h = 0; h < 24; h++) if (At(world, npc, start + h) == action) n++;
        return n;
    }

    private static ActionCatalog With(LivingRhythmRules rules) => ScenarioRunner.DefaultActionCatalog with { Rhythm = rules };

    private static LivingWorld.Domain.Economy.Workplace Farm(WorldState world) => world.Workplaces.First(w => w.LocationType.Id == 1);
    private static LivingWorld.Domain.Economy.Workplace Forge(WorldState world) => world.Workplaces.First(w => w.LocationType.Id == 2);

    /// <summary>#1428: o temperamento anda o fim do turno, menos no corpo a que um jogador deu uma ordem. Soltar o corpo no meio do dia refaz o plano, como faria o mundo reaberto do save.</summary>
    [Fact]
    public void Releasing_a_body_rebuilds_the_plan_of_the_day()
    {
        var world = World();
        var npc = Person(world, 1, Traits(conscientiousness: 0, impulsivity: 50, extroversion: 50), new ProfessionType(2));
        npc.Hire(Forge(world).Id);
        int free = Count(world, npc, ActionType.Work, 1);
        Assert.True(free > 0);
        npc.SetControlledAction(ActionType.Idle);
        int ordered = Count(world, npc, ActionType.Work, 1);
        Assert.Equal(free + 2, ordered);
        npc.ReleaseController();
        Assert.Equal(free, Count(world, npc, ActionType.Work, 1));
    }

    /// <summary>#1428: as horas que o indisciplinado tira do fim do turno viram convívio, e não horas parado em casa até a hora de sempre.</summary>
    [Fact]
    public void Who_leaves_the_shift_early_starts_the_evening_early()
    {
        var world = World();
        var npc = Person(world, 1, Traits(conscientiousness: 0, impulsivity: 50, extroversion: 50), new ProfessionType(2));
        npc.Hire(Forge(world).Id);
        int work = Count(world, npc, ActionType.Work, 1), company = Count(world, npc, ActionType.Socialize, 1);
        npc.SetControlledAction(ActionType.Idle); // o turno do lugar, sem o temperamento
        Assert.Equal(work + 2, Count(world, npc, ActionType.Work, 1));
        Assert.Equal(company - 2, Count(world, npc, ActionType.Socialize, 1));
    }

    /// <summary>#1428: a hora a mais de quem aspira a algo (#148) só conta depois do fim do turno do lugar. Quem larga cedo por falta de disciplina não a recebe sem fazer, e quem fica por
    /// disciplina não recebe além da que queria.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(50, 1)]
    [InlineData(100, 1)]
    public void Only_hours_past_the_shift_of_the_place_are_paid_as_extra(int conscientiousness, int hours)
    {
        var world = World();
        var npc = Person(world, 1, Traits(conscientiousness, impulsivity: 50, extroversion: 50), new ProfessionType(2));
        npc.Hire(Forge(world).Id);
        npc.MoveTo(Forge(world).Location, world.CurrentDate.TotalHours);
        npc.SetAspiration(new LivingWorld.Domain.Cognition.Aspirations.AspirationState(long.MaxValue) { Id = "savings", ExtraHours = 1 });
        long midnight = (world.CurrentDate.TotalHours / 24 + 1) * 24;
        int start = First(world, npc, ActionType.Work), worked = Count(world, npc, ActionType.Work, 1);
        Assert.True(worked > 0);
        world.CurrentDate = world.CurrentDate.AddHours(midnight + start - world.CurrentDate.TotalHours);
        npc.SetCurrentAction(ActionType.Work, world.CurrentDate.TotalHours);
        LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.CountStay(world, npc, LivingWorld.Domain.Population.Body.LifeStage.Adult, (midnight + start + worked) * WorldMillis.PerHour);
        Assert.Equal(hours * WorldMillis.PerHour, npc.Aspiration!.Stay?.UnpaidMs ?? 0);
    }

    [Fact]
    public void Large_world_scenarios_have_no_global_hour_table_and_carry_the_rhythm_in_data()
    {
        Assert.Empty(ScenarioRunner.DefaultActionCatalog.RoutineSlots);
        Assert.NotNull(ScenarioRunner.DefaultActionCatalog.Rhythm);
        foreach (var id in LivingWorld.Api.Periods.DefaultPeriodSeeder.PresetIds)
        {
            var payload = JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor(id))!.AsObject();
            Assert.False(payload.ContainsKey("RoutineSlots"), id);
            Assert.True(payload["Rhythm"]?["Shifts"] is JsonArray { Count: > 0 }, id);
        }
        // o cenário padrão e os períodos de mundo autorados; o sandbox (sandbox-casal, ritmo do DayPlan, ADR-0055) e os test-* seguem na tabela de propósito
        string root = LivingWorld.Tests.Unit.Observation.ObservatoryFixture.RepoRoot();
        foreach (var file in new[] { "default.json", "periods/medieval.json", "periods/modern.json", "periods/futuristic.json", "periods/prehistoric.json", "periods/creatures.json" })
        {
            var live = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "scenarios", file)))!.AsObject();
            Assert.False(live.ContainsKey("RoutineSlots"), file);
            Assert.True(live["Rhythm"]?["Shifts"] is JsonArray { Count: > 0 }, file);
        }
    }

    [Fact]
    public void The_lark_and_the_owl_of_the_same_farm_wake_work_and_sleep_at_different_hours()
    {
        var world = World();
        var lark = Person(world, 1, Lark, new ProfessionType(1));
        var owl = Person(world, 2, Owl, new ProfessionType(1));
        lark.Hire(Farm(world).Id);
        owl.Hire(Farm(world).Id);

        Assert.True(First(world, lark, ActionType.Work) < First(world, owl, ActionType.Work), $"turno {First(world, lark, ActionType.Work)} x {First(world, owl, ActionType.Work)}");
        Assert.True(First(world, lark, ActionType.Sleep, fromHour: 12) < First(world, owl, ActionType.Sleep, fromHour: 12), "a coruja deita mais tarde");

        // controle: sem cronotipo (peso e sorteio zerados) os dois vivem o mesmo dia, como na tabela global de antes
        var flat = World(With(ScenarioRunner.DefaultLivingRhythm with { ChronoSpreadHours = 0, ChronoDrawHours = 0 }));
        var a = Person(flat, 1, Lark, new ProfessionType(1));
        var b = Person(flat, 2, Owl, new ProfessionType(1));
        a.Hire(Farm(flat).Id);
        b.Hire(Farm(flat).Id);
        Assert.Equal(First(flat, a, ActionType.Work), First(flat, b, ActionType.Work));
    }

    [Fact]
    public void The_shift_is_the_place_s_and_the_forge_rests_on_its_weekday()
    {
        var world = World();
        var smith = Person(world, 1, Traits(50, 50, 50), new ProfessionType(1)); // ofício de lavrador, empregado na forja
        smith.Hire(Forge(world).Id);
        var farmer = Person(world, 2, Traits(50, 50, 50), new ProfessionType(1)); // sem empregador: o turno do ofício (a lavoura)
        long today = world.CurrentDate.TotalHours / 24;
        int rest = Enumerable.Range(1, 7).First(d => (today + d) % 7 == 6);
        int work = rest == 1 ? 2 : 1;

        Assert.Equal(0, Count(world, smith, ActionType.Work, rest)); // a forja folga no dia dela
        Assert.Equal(8, Count(world, smith, ActionType.Work, work));
        Assert.Equal(8, Count(world, farmer, ActionType.Work, rest)); // controle: a lavoura não folga
        Assert.InRange(First(world, smith, ActionType.Work, work), 6, 8); // a forja abre às 7 (±1 h de folga do lugar)
    }

    [Fact]
    public void On_the_rest_day_she_wakes_later_and_seeks_company_earlier()
    {
        var world = World();
        var smith = Person(world, 1, Traits(50, 50, 50), new ProfessionType(2));
        smith.Hire(Forge(world).Id);
        long today = world.CurrentDate.TotalHours / 24;
        int rest = Enumerable.Range(2, 7).First(d => (today + d) % 7 == 6);

        int workdayWake = First(world, smith, ActionType.Sleep, rest - 1) < 0 ? 0 : AwakeFrom(world, smith, rest - 1);
        Assert.True(AwakeFrom(world, smith, rest) > workdayWake, $"acorda {AwakeFrom(world, smith, rest)} na folga, {workdayWake} no dia de turno");
        Assert.True(First(world, smith, ActionType.Socialize, rest) < First(world, smith, ActionType.Socialize, rest - 1), "na folga a companhia começa mais cedo");
    }

    [Fact]
    public void After_the_shift_the_company_lasts_until_bed_and_not_a_short_window_the_commute_eats()
    {
        // #282 (AD-288): o turno que acaba mais tarde e a volta para casa comiam a janela curta de antes de deitar (2,5 h acabando 1 h antes):
        // 20% dos adultos da cidade do menu ficavam com social 0 e caíam na solidão recolhida. A noite livre é de companhia até deitar
        static (int Bed, int Social, ActionType BeforeBed) Evening(ActionCatalog? catalog)
        {
            var world = World(catalog);
            var smith = Person(world, 1, Traits(50, 50, 50), new ProfessionType(2));
            smith.Hire(Forge(world).Id);
            long start = (world.CurrentDate.TotalHours / 24 + 1) * 24;
            int bed = BedFrom(world, smith), social = 0;
            for (int h = 12; h < bed; h++) if (At(world, smith, start + h) == ActionType.Socialize) social++;
            return (bed, social, At(world, smith, start + bed - 1));
        }

        var now = Evening(null);
        Assert.Equal(ActionType.Socialize, now.BeforeBed);
        Assert.True(now.Social >= 3, $"{now.Social} h de companhia na noite de turno");

        // controle: a janela antiga (2,5 h, acabando 1 h antes de deitar) deixa a hora antes da cama fora da companhia
        var old = Evening(With(ScenarioRunner.DefaultLivingRhythm with { SocialBeforeBedHours = 1, SocialHours = 2.5 }));
        Assert.NotEqual(ActionType.Socialize, old.BeforeBed);
        Assert.True(old.Social < now.Social);
    }

    /// <summary>A hora em que deita na noite do dia 1, contada do começo dele (passa de 24 depois da meia-noite).</summary>
    private static int BedFrom(WorldState world, Npc npc)
    {
        long start = (world.CurrentDate.TotalHours / 24 + 1) * 24;
        for (int h = 12; h < 36; h++) if (At(world, npc, start + h) == ActionType.Sleep) return h;
        return 36;
    }

    private static int AwakeFrom(WorldState world, Npc npc, int day)
    {
        long start = (world.CurrentDate.TotalHours / 24 + day) * 24;
        for (int h = 0; h < 14; h++) if (At(world, npc, start + h) != ActionType.Sleep) return h;
        return 14;
    }

    [Fact]
    public void The_long_night_and_tiredness_bring_the_bed_earlier()
    {
        var rules = ScenarioRunner.DefaultLivingRhythm;
        var shortNight = World(With(rules with { FallbackSunriseHour = 5, FallbackSunsetHour = 21 }));
        var longNight = World(With(rules with { FallbackSunriseHour = 5, FallbackSunsetHour = 16 }));
        var a = Person(shortNight, 1, Traits(50, 50, 50), ProfessionType.None, age: 70);
        var b = Person(longNight, 1, Traits(50, 50, 50), ProfessionType.None, age: 70);
        Assert.True(First(longNight, b, ActionType.Sleep, fromHour: 12) < First(shortNight, a, ActionType.Sleep, fromHour: 12), "o escuro cedo chama a cama");

        // controle: sem o puxão da noite (BedAfterSunsetHours 0) a cama é a mesma nas duas estações
        var winter = World(With(rules with { FallbackSunriseHour = 5, FallbackSunsetHour = 16, BedAfterSunsetHours = 0 }));
        var summer = World(With(rules with { FallbackSunriseHour = 5, FallbackSunsetHour = 21, BedAfterSunsetHours = 0 }));
        var c = Person(winter, 1, Traits(50, 50, 50), ProfessionType.None, age: 70);
        var d = Person(summer, 1, Traits(50, 50, 50), ProfessionType.None, age: 70);
        Assert.Equal(First(summer, d, ActionType.Sleep, fromHour: 12), First(winter, c, ActionType.Sleep, fromHour: 12));

        var world = World();
        var rested = Person(world, 2, Traits(50, 50, 50), ProfessionType.None);
        var tired = Person(world, 3, Traits(50, 50, 50), ProfessionType.None);
        rested.SetSleep(90, world.CurrentDate.TotalHours);
        tired.SetSleep(5, world.CurrentDate.TotalHours);
        Assert.True(First(world, tired, ActionType.Sleep, day: 0, fromHour: 12) < First(world, rested, ActionType.Sleep, day: 0, fromHour: 12), "o cansado deita antes");
    }

    [Fact]
    public void The_spouse_at_home_pulls_the_chronotype()
    {
        (WorldState World, Npc Married, Npc Single) Couple(ActionCatalog? catalog)
        {
            var world = World(catalog);
            var single = Person(world, 1, Owl, ProfessionType.None);
            var married = Person(world, 2, Owl, ProfessionType.None);
            var lark = Person(world, 3, Lark, ProfessionType.None);
            var home = new LivingWorld.Domain.Population.Family.Household(new HouseholdId(77), married.CurrentLocation, married.Id, [married.Id, lark.Id], city: married.City);
            world.AddHousehold(home);
            married.JoinHousehold(home.Id);
            lark.JoinHousehold(home.Id);
            married.Marry(lark.Id);
            lark.Marry(married.Id);
            return (world, married, single);
        }
        var (pulled, married, single) = Couple(null);
        var (alone, apart, _) = Couple(With(ScenarioRunner.DefaultLivingRhythm with { SpouseShare = 0 }));

        Assert.True(BedFrom(pulled, married) < BedFrom(pulled, single), $"a coruja casada com a cotovia deita mais cedo ({BedFrom(pulled, married)} x {BedFrom(pulled, single)})");
        // controle: a mesma pessoa (o mesmo sorteio) sem o puxão do cônjuge (SpouseShare 0) deita na hora dela
        Assert.True(BedFrom(pulled, married) < BedFrom(alone, apart), $"o puxão vem do cônjuge, não do sorteio ({BedFrom(alone, apart)})");
    }

    [Fact]
    public void The_rhythm_survives_the_snapshot_and_the_world_stays_identical()
    {
        var (a, clock) = ScenarioRunner.Create(42, initialPopulation: 40);
        clock.Run(a, 30);
        var b = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a));
        Assert.Equal(a.ActionCatalog.Rhythm!.Shifts.Count, b.ActionCatalog.Rhythm!.Shifts.Count);
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
        clock.Run(a, 30);
        clock.Run(b, 30);
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
    }

    [Fact]
    public void Same_seed_same_days_and_other_seed_other_days()
    {
        var (a, ca) = ScenarioRunner.Create(42, initialPopulation: 40);
        var (b, cb) = ScenarioRunner.Create(42, initialPopulation: 40);
        var (c, cc) = ScenarioRunner.Create(43, initialPopulation: 40);
        ca.Run(a, 72);
        cb.Run(b, 72);
        cc.Run(c, 72);
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
        Assert.NotEqual(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(c));
    }

    /// <summary>#469 (AD-345): o plano guardado por pessoa (que vale enquanto o que a conta lê é igual) dá o mesmo mundo que refazê-lo a
    /// cada pergunta nova, cruzando dias, folgas, cansaço e a virada do mês.</summary>
    [Trait("Speed", "Slow")]
    [Fact]
    public void The_plan_kept_per_person_does_not_change_the_world()
    {
        var (kept, clockA) = ScenarioRunner.Create(6);
        var (fresh, clockB) = ScenarioRunner.Create(6);
        long hours = kept.Calendar.HoursPerMonth + 3 * kept.Calendar.HoursPerDay;

        clockA.Run(kept, hours);
        LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.MemoOff = true;
        try { clockB.Run(fresh, hours); }
        finally { LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.MemoOff = false; }

        Assert.Equal(WorldSnapshot.CanonicalHash(fresh), WorldSnapshot.CanonicalHash(kept));
    }

    /// <summary>#525 (custo): os planos em páginas por id respondem o mesmo que o plano refeito a cada pergunta, com gente bastante para muitas páginas, visitada fora de ordem, perguntando por hoje e
    /// pelos dias vizinhos (os dois lugares de cada um), com ids além da primeira tabela de páginas e com outro mundo no meio (as páginas voltam ao estoque e servem de novo).</summary>
    [Fact]
    public void Plans_in_pages_answer_like_plans_made_anew()
    {
        var (world, clock) = LivingWorld.Tests.Shared.Performance.ScaleScenarioFixture.CreateWorld(42, 1_100);
        var (other, _) = LivingWorld.Tests.Shared.Performance.ScaleScenarioFixture.CreateWorld(43, 60);
        var changes = new HashSet<ActionType>();
        for (int step = 0; step < 4; step++)
        {
            clock.Run(world, 7);
            long now = world.CurrentDate.TotalHours;
            var kept = new List<(Npc Npc, long At, (long, ActionType Next, int, long) Answer)>();
            for (int k = 0; k < world.Npcs.Count; k++)
            {
                var npc = world.Npcs[(k * 7 + step) % world.Npcs.Count];
                if (!npc.IsAlive) continue;
                foreach (long at in new[] { now, now + 24, now + 5, now }) kept.Add((npc, at, Ask(world, npc, at, false)));
            }

            for (int i = step; i < kept.Count; i += 5)
            {
                Ask(other, other.Npcs[0], other.CurrentDate.TotalHours, false); // o outro mundo esvazia: a resposta seguinte não vem de plano nenhum
                Assert.Equal(Ask(world, kept[i].Npc, kept[i].At, true), kept[i].Answer);
                changes.Add(kept[i].Answer.Next);
            }
        }
        Assert.True(world.Npcs.Max(n => n.Id.Value) > 1_024, "os ids não passaram da primeira tabela de páginas");
        Assert.True(changes.Count >= 3, "a rotina quase não mudou: o teste não mediu nada");
    }

    /// <summary>#606 com #525: o plano guardado é o da luz do dia de hoje. Nos mundos do menu a cama segue o pôr do sol, então o plano feito no dia curto não serve no dia longo (nem o contrário), quer a
    /// pessoa seja a última que perguntou (a resposta rápida), quer esteja numa página de antes. Sem a luz na chave, a vila dormiria na hora de outra estação.</summary>
    [Fact]
    public void A_kept_plan_does_not_outlive_the_daylight_it_was_made_for()
    {
        var (world, clock) = LivingWorld.Tests.Shared.Cities.MenuWorlds.Load("vila-pequena", 1);
        var (other, _) = LivingWorld.Tests.Shared.Cities.MenuWorlds.Load("vila-pequena", 2);
        clock.Run(world, 30);
        Assert.NotNull(world.ActionCatalog.Rhythm!.Light);
        var sky = world.Weather!;
        long now = world.CurrentDate.TotalHours;
        var people = world.Npcs.Where(n => n.IsAlive).ToList();
        int[] days = [8 * 60, 16 * 60, 8 * 60];
        var kept = new List<(Npc Npc, long At, int Daylight, (long, ActionType, int, long ToBed) Answer)>();

        foreach (int daylight in days) // todos, e a luz muda com as páginas cheias
        {
            sky.DaylightMinutes = daylight;
            foreach (var npc in people)
                foreach (long at in new[] { now, now + 24 }) kept.Add((npc, at, daylight, Ask(world, npc, at, false)));
        }
        foreach (var npc in people) // a mesma pessoa, seguida, com a luz mudando entre uma pergunta e outra
            foreach (int daylight in days)
            {
                sky.DaylightMinutes = daylight;
                kept.Add((npc, now, daylight, Ask(world, npc, now, false)));
            }

        foreach (var (npc, at, daylight, answer) in kept)
        {
            sky.DaylightMinutes = daylight;
            Ask(other, other.Npcs[0], other.CurrentDate.TotalHours, false); // o outro mundo esvazia: a resposta seguinte não vem de plano nenhum
            Assert.Equal(Ask(world, npc, at, true), answer);
        }
        int moved = kept.Where(k => k.At == now).GroupBy(k => k.Npc).Count(g => g.Select(k => k.Answer).Distinct().Count() > 1);
        Assert.True(moved > people.Count / 2, $"só {moved} de {people.Count} mudaram de hora com a luz: o teste não mediu nada");
    }

    private static (long AtMs, ActionType Next, int Until, long ToBed) Ask(WorldState w, Npc npc, long hour, bool anew)
    {
        var rules = w.ActionCatalog.Rhythm!;
        var stage = w.LifeStageRules.LifeStageOf(npc.AgeYears(w.CurrentDate));
        var job = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        long ms = hour * WorldMillis.PerHour;
        LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.MemoOff = anew;
        try
        {
            var (atMs, next) = LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.NextChangeMs(w, npc, rules, job, stage, ms);
            return (atMs, next, LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.HoursUntilChange(w, npc, rules, job, stage, hour),
                LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.HoursToBed(w, npc, rules, stage, hour));
        }
        finally { LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.MemoOff = false; }
    }
}
