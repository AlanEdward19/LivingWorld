using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#281 (rodada 17, B): o ritmo pessoal vem do estado da pessoa (cronotipo, hábito aprendido, luz do motor, cônjuge, compromisso), não de uma janela do relógio. Cada teste diz o controle que o faria falhar
/// (o botão do dado ou do código que o desliga).</summary>
public class Round17RhythmTests
{
    private static long DayMs(WorldState world) => (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;

    private static Npc Named(WorldState world, string name) => world.Npcs.Single(n => n.Name == name);

    /// <summary>O bloco <c>DayPlan.rhythm</c> do catálogo com o ajuste de <paramref name="edit"/>.</summary>
    private static Action<JsonObject> RhythmData(Action<JsonObject> edit) => root =>
    {
        var all = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var plan = JsonNode.Parse(all["DayPlan"]!.ToJsonString())!.AsObject();
        edit(plan["rhythm"]!.AsObject());
        root["DayPlan"] = plan;
    };

    private static double HourOf(WorldState world, long ms) => ms % DayMs(world) / (double)WorldMillis.PerHour;

    // ---------------------------------------------------------------- cronotipo

    [Fact]
    public void Neighbours_with_other_personalities_wake_at_other_hours_and_without_the_chronotype_they_wake_together()
    {
        // controle: `rhythm.chrono.spreadMin = 0` e `drawMin = 0` (sem cronotipo todos acordam no mesmo instante)
        var run = Couple(body: false, startHour: 5, seed: 281);
        var world = run.World;
        var r = Rhythm_(world);
        var wakes = new[] { "Marina", "Rafael", "Helena", "Marcos" }.Select(n => HourOf(world, Rhythm.ExpectedWakeMs(world, Named(world, n), r, 2))).ToList();
        Assert.True(wakes.Max() - wakes.Min() >= 0.75, $"acordares esperados: {string.Join(" ", wakes.Select(w => w.ToString("F2")))}");

        var flat = Couple(body: false, startHour: 5, seed: 281, edit: RhythmData(rh => { rh["chrono"]!["spreadMin"] = 0; rh["chrono"]!["drawMin"] = 0; }));
        var fr = Rhythm_(flat.World);
        var same = new[] { "Marina", "Rafael", "Helena", "Marcos" }.Select(n => Rhythm.ExpectedWakeMs(flat.World, Named(flat.World, n), fr, 2)).Distinct().Count();
        Assert.Equal(1, same);
    }

    private static LivingWorld.Domain.Objects.PlanRhythm Rhythm_(WorldState world) => Rhythm.Rules(world)!;

    // ---------------------------------------------------------------- o vigia da noite

    [Fact]
    public void The_night_watchman_sleeps_by_day_and_has_breakfast_in_the_evening_while_the_teacher_sleeps_at_night()
    {
        // controle (mesma personalidade, mesmo mundo): Marcos com o emprego de escritório do dia, em vez do plantão da noite, dorme à noite; só o turno (compromisso) e o cansaço o fazem dormir de dia
        (int DaySleep, int NightSleep, int Work, int MarinaDay, int MarinaNight, double? BreakfastHour, double? MarinaBreakfastHour, List<(long At, bool Tired, bool Back)> Breaks) Live(bool watchman, bool backToBed = true, int? wallDb = null, ulong seed = 277)
        {
            var run = Couple(body: false, startHour: 6, seed: seed, edit: root =>
            {
                SandboxFixtures.WithoutTradesman(root); // #431: o elenco medido (o Paulo renumera as ids e a agenda de cada um)
                if (!watchman) foreach (var start in root["CareerStart"]!.AsArray()) if (start!["Member"]!.GetValue<string>() == "Marcos") start["Career"] = "escritorio";
                if (!backToBed || wallDb is not null) // controle: sem o caminho de volta à cama; #314: e as paredes abertas
                {
                    var all = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
                    var plan = JsonNode.Parse(all["DayPlan"]!.ToJsonString())!.AsObject();
                    if (!backToBed) plan["wake"]!["backToBedMin"] = 0;
                    if (wallDb is { } wall) plan["rhythm"]!["noise"]!["wallDb"] = wall;
                    root["DayPlan"] = plan;
                }
            });
            var world = run.World;
            var marcos = Named(world, "Marcos");
            int daySleep = 0, nightSleep = 0, marinaDay = 0, marinaNight = 0, work = 0;
            long lastBreak = 0;
            var breaks = new List<(long At, bool Tired, bool Back)>(); // cada vez que o barulho o acordou e se ele voltou a dormir
            Playtest16Tests.Measure(run, 6, w =>
            {
                long now = w.CurrentDate.TotalMilliseconds;
                if (w.Careers!.RhythmOf(marcos.Id.Value) is { InterruptedMs: > 0 } pr && pr.InterruptedMs != lastBreak)
                {
                    // #301: o barulho só acorda quem dorme (Noise.Wake): outra interrupção a tempo diz que ele já tinha voltado à cama entre duas amostras (acordado, abraçado e de novo deitado em 5 min)
                    if (breaks.Count > 0 && breaks[^1] is (var prevAt, var prevTired, false) && pr.InterruptedMs - prevAt <= (HomePlan.Of(w)!.Wake!.BackToBedMin + 30) * 60_000L) breaks[^1] = (prevAt, prevTired, true);
                    lastBreak = pr.InterruptedMs; breaks.Add((pr.InterruptedMs, (HomeLife.Value(w, marcos, "sleep", now) ?? 100) < HomePlan.Of(w)!.Wake!.ReBedBelow && HourOf(w, pr.InterruptedMs) < 17, false));
                }
                if (breaks.Count > 0 && breaks[^1] is (var at, var tired, false) && marcos.CurrentAction == ActionType.Sleep && now > at && now - at <= (HomePlan.Of(w)!.Wake!.BackToBedMin + 30) * 60_000L) breaks[^1] = (at, tired, true);
                if (now < 2 * DayMs(w)) return; // o primeiro turno ainda não ensinou o dia dele
                double hour = HourOf(w, now);
                if (hour is >= 9 and < 15) { if (marcos.CurrentAction == ActionType.Sleep) daySleep++; if (run.Marina.CurrentAction == ActionType.Sleep) marinaDay++; }
                if (hour is >= 1 and < 4) { if (marcos.CurrentAction == ActionType.Sleep) nightSleep++; if (run.Marina.CurrentAction == ActionType.Sleep) marinaNight++; }
                if (hour is >= 22 or < 4 && CareerWork.IsAway(w, marcos)) work++;
            });
            var b = world.Careers!.HabitDoneOf(marcos.Id.Value, "breakfast");
            var mb = world.Careers.HabitDoneOf(run.Marina.Id.Value, "breakfast");
            return (daySleep, nightSleep, work, marinaDay, marinaNight, b is null ? null : HourOf(world, b.AtMs), mb is null ? null : HourOf(world, mb.AtMs), breaks);
        }

        var night = Live(true);
        var day = Live(false);
        // #314: o vigia dorme na cama, no quarto (antes deitava onde parou: o vaso, a cozinha), e a parede abafa a casa: o barulho o acorda cansado mais raro. O par de controle abre as paredes
        // (`noise.wallDb` 0) nos dois lados, para haver despertares cansados; a única diferença entre eles é `wake.backToBedMin`
        var openWalls = Live(true, wallDb: 0);
        var noReturn = Live(true, backToBed: false, wallDb: 0);
        Assert.True(night.DaySleep > 0 && day.DaySleep == 0, $"o vigia dorme de dia (amostras {night.DaySleep}); com o emprego do dia, não ({day.DaySleep})");
        Assert.True(day.NightSleep > 0, "com o emprego do dia ele dorme de madrugada");
        Assert.True(night.Work > 0 && day.Work == 0, "só o vigia está no turno da noite");
        // o barulho o acorda de dia várias vezes; quem fica cansado (sono abaixo de `wake.reBedBelow`, antes das 17 h) volta à cama em até `backToBedMin` mais meia hora. O total de sono do dia não serve de medida: o sono sobe 9/h e ele deita com ~55, então 4 a 6,5 h por dia é o que a fisiologia dá, com ou sem o caminho
        var tired = night.Breaks.Where(x => x.Tired).ToList();
        // #302+#314: com o vizinho que não fica uma hora à porta e o vigia no quarto, as paredes fechadas podem não ter despertar cansado nenhum (é o realismo do quarto); a existência deles é exigida no par de paredes abertas
        Assert.True(tired.All(x => x.Back), $"cada vez que o barulho o acorda cansado de dia ele volta à cama ({tired.Count(x => x.Back)} de {tired.Count})");
        var openTired = openWalls.Breaks.Where(x => x.Tired).ToList();
        Assert.True(openTired.Count > 0 && openTired.All(x => x.Back), $"paredes abertas, com o caminho: volta à cama ({openTired.Count(x => x.Back)} de {openTired.Count})");
        Assert.True(noReturn.Breaks.Any(x => x.Tired && !x.Back), "controle: sem `wake.backToBedMin` quem o barulho acorda cansado fica de pé"); // toggle do item 3
        Assert.Equal(0, night.MarinaDay); // a professora não dorme de dia
        Assert.True(night.MarinaNight > 0, "a professora dorme de madrugada");
        // #961 (convenção da #380: a semente fica, outras somam, o mesmo limite): na 277 o barulho das 10:25 o acorda com fome e ele come antes de voltar à cama (11,0 h); na main o mesmo despertar o achava sem fome por um ponto
        var nights = new[] { 275UL, 11UL, 280UL, 263UL }.AsParallel().Select(s => Live(true, seed: s)).Append(night).ToList();
        double watchmanBreakfast = nights.Average(x => x.BreakfastHour!.Value), teacherBreakfast = nights.Average(x => x.MarinaBreakfastHour!.Value);
        Assert.True(nights.All(x => x.BreakfastHour > x.MarinaBreakfastHour) && watchmanBreakfast - teacherBreakfast >= 4, $"o café do vigia vem horas depois do da professora ({watchmanBreakfast:F1} h contra {teacherBreakfast:F1} h, {nights.Count} sementes): o dia dele começa quando ele acorda de dia, não de manhã"); // 17c: não é mais "depois do meio-dia" (relógio) e sim relativo ao dia da casa
        Assert.True(day.BreakfastHour is < 10, $"com o emprego de escritório o café dele é de manhã ({day.BreakfastHour:F1} h)");
        Assert.True(night.MarinaBreakfastHour is < 10, $"o café da professora é de manhã ({night.MarinaBreakfastHour:F1} h)");
    }

    // ---------------------------------------------------------------- cama: cônjuge, tempo de pé

    [Fact]
    public void A_sleeping_spouse_and_the_hours_on_ones_feet_push_the_person_to_bed_and_the_data_knobs_turn_them_off()
    {
        // controles: `bed.spousePts = 0` e `bed.awakePts = 0`
        double Line(Action<JsonObject>? edit, bool mateAsleep, double awakeHours)
        {
            var run = Couple(body: false, startHour: 6, seed: 281, edit: edit is null ? null : RhythmData(edit));
            var world = run.World;
            var r = Rhythm.Rules(world)!;
            long at = world.CurrentDate.TotalMilliseconds + (long)(awakeHours * WorldMillis.PerHour);
            run.Rafael.SetCurrentActionAtMs(mateAsleep ? ActionType.Sleep : ActionType.Idle, at);
            return Rhythm.BedLine(world, run.Marina, at, r, 97);
        }

        Assert.True(Line(null, true, 8) > Line(null, false, 8) + 4, "o cônjuge dormindo pesa na linha");
        Assert.Equal(Line(rh => rh["bed"]!["spousePts"] = 0, false, 8), Line(rh => rh["bed"]!["spousePts"] = 0, true, 8)); // sem o botão, dormindo ou não é o mesmo
        Assert.True(Line(null, false, 17.8) > Line(rh => rh["bed"]!["awakePts"] = 0, false, 17.8) + 10, "quem está de pé há muito tempo tem mais sono");
        Assert.Equal(Line(rh => rh["bed"]!["awakePts"] = 0, false, 17.8), Line(rh => rh["bed"]!["awakePts"] = 0, false, 17.8)); // (determinístico)
        Assert.Equal(Line(rh => rh["bed"]!["awakePts"] = 0, false, 8), Line(rh => { rh["bed"]!["awakePts"] = 0; rh["bed"]!["awakeFromMin"] = 60; }, false, 8));
    }

    // ---------------------------------------------------------------- uma ida ao banheiro de madrugada não é o acordar do dia

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    [Fact]
    public void A_night_trip_to_the_bathroom_does_not_move_the_wake_the_anchor_or_the_learned_bedtime()
    {
        // controle: `minSleepHours = 0` e `tripReturnMin = 0` (qualquer levantar vale como o acordar do dia): a madrugada vira o começo do dia dela
        (long Woke, double Shift, double Bed, long Anchor, bool Asleep) Trip(Action<JsonObject>? edit)
        {
            var run = Couple(body: false, startHour: 6, seed: 281, edit: edit is null ? null : RhythmData(edit));
            var world = run.World;
            var marina = run.Marina;
            var ctx = Ctx(world);
            long day = DayMs(world), t0 = world.CurrentDate.TotalMilliseconds;
            long bed = t0 + 16 * (long)WorldMillis.PerHour, trip = bed + 5 * (long)WorldMillis.PerHour; // deitou às 22:00 e levanta às 03:00
            marina.SetCurrentActionAtMs(ActionType.Sleep, bed);
            Rhythm.Sync(world, ctx, marina, bed);
            var pr = world.Careers!.RhythmOf(marina.Id.Value)!;
            long woke0 = pr.WokeMs;
            double shift0 = pr.WakeShiftMin, bed0 = pr.BedMin;
            marina.SetCurrentActionAtMs(ActionType.Idle, trip);
            Rhythm.Sync(world, ctx, marina, trip + 60_000);
            Rhythm.Sync(world, ctx, marina, trip + 30 * 60_000L);
            marina.SetCurrentActionAtMs(ActionType.Sleep, trip + 40 * 60_000L); // voltou à cama
            Rhythm.Sync(world, ctx, marina, trip + 41 * 60_000L);
            long anchor = Rhythm.AnchorMs(world, marina, trip + 41 * 60_000L);
            _ = day;
            return (pr.WokeMs - woke0, pr.WakeShiftMin - shift0, pr.BedMin - bed0, anchor - (trip + 41 * 60_000L), pr.Asleep);
        }

        var shipped = Trip(null);
        Assert.True(shipped.Asleep && shipped.Woke == 0 && shipped.Shift == 0 && shipped.Bed == 0, "a ida ao banheiro não ensina nada");
        var control = Trip(rh => { rh["minSleepHours"] = 0; rh["tripReturnMin"] = 0; });
        Assert.True(control.Woke != 0 && control.Shift != 0, "sem os botões a madrugada vira o acordar do dia e ensina o desvio");
        Assert.True(shipped.Anchor > 60 * 60_000L, "o dia dela ainda começa na hora esperada da manhã, não às 03:00");
    }

    // ---------------------------------------------------------------- o barulho acorda (17c)

    /// <summary>Quantas vezes (de 40 barulhos independentes) o Rafael, dormindo na cama há <paramref name="hoursIn"/> horas, acorda com um barulho de <paramref name="loud"/> dB vindo da cama (mesmo cômodo) ou do chuveiro (outro cômodo).</summary>
    private static int NoiseWakes(Action<JsonObject>? edit, double loud, bool sameRoom, double hoursIn, int sleepLevel = 50, bool player = false)
    {
        var run = Couple(body: player, startHour: 6, seed: 281, edit: edit is null ? null : RhythmData(edit));
        var world = run.World;
        var nz = Rhythm.Rules(world)!.Noise;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        int bedPiece = Enumerable.Range(0, pieces.Count).First(k => pieces[k].Spot is not null && world.ObjectCatalog!.Find(pieces[k].Id)!.Uses!.Any(u => u.Action == (int)ActionType.Sleep));
        var bed = pieces[bedPiece].Spot!.Value;
        var shower = pieces.First(p => p.Id == "shower").Spot!.Value;
        var rooms = LivingWorld.Simulation.Cities.BuildingRooms.Of(home, world.ObjectCatalog!);
        Assert.False(ReferenceEquals(rooms.RoomAt(bed.Floor, bed.Cell), rooms.RoomAt(shower.Floor, shower.Cell)), "o banheiro é outro cômodo");
        var source = sameRoom ? bed : shower;
        if (!sameRoom && LivingWorld.Simulation.Objects.Doors.Rules(world) is not null) // #325: o banho fecha a porta do banheiro (o uso de verdade passa por Doors.BeginPrivate; aqui o barulho é emitido direto)
            foreach (var door in rooms.Floors[shower.Floor].Doors.Where(d => ReferenceEquals(rooms.RoomAt(shower.Floor, d.A), rooms.RoomAt(shower.Floor, shower.Cell)) || ReferenceEquals(rooms.RoomAt(shower.Floor, d.B), rooms.RoomAt(shower.Floor, shower.Cell))))
                world.SetDoor(new LivingWorld.Simulation.Objects.DoorMark { Building = home.Id.Value, Floor = shower.Floor, Ax = door.Edge.A.X, Ay = door.Edge.A.Y, Bx = door.Edge.B.X, By = door.Edge.B.Y, State = LivingWorld.Simulation.Objects.Doors.Closed, Who = run.Marina.Id.Value, Why = LivingWorld.Simulation.Objects.Doors.WhyPrivacy }, LivingWorld.Simulation.Objects.Doors.Open);
        int woke = 0;
        for (int k = 0; k < 40; k++)
        {
            long start = world.CurrentDate.TotalMilliseconds + (k + 1) * 11 * (long)WorldMillis.PerHour, now = start + (long)(hoursIn * WorldMillis.PerHour);
            run.Rafael.SetCurrentActionAtMs(ActionType.Sleep, start);
            run.Rafael.SetSleep(sleepLevel, start / WorldMillis.PerHour);
            LivingWorld.Simulation.Cities.InteriorEntry.TryEnter(world, run.Rafael, home.Id, new FloorLevel(bed.Floor), bed.Cell); // o corpo está na cama (a passada de ocupação faz isto de hora em hora)
            LivingWorld.Simulation.Objects.Noise.Emit(world, Ctx(world), home, source.Floor, source.Cell.X, source.Cell.Y, loud, run.Marina.Id.Value, now, nz);
            if (run.Rafael.CurrentAction != ActionType.Sleep) woke++;
        }

        return woke;
    }

    [Fact]
    public void A_loud_noise_in_the_same_room_wakes_a_light_sleeper_and_a_deaf_threshold_does_not()
    {
        // controle: `noise.thresholdDb = 120` (nada acorda ninguém)
        Assert.True(NoiseWakes(null, 58, true, 5, 90) >= 38, "o chuveiro ao lado da cama acorda quem dorme leve");
        Assert.Equal(0, NoiseWakes(rh => rh["noise"]!["thresholdDb"] = 120, 58, true, 5, 90));
    }

    [Fact]
    public void The_same_noise_does_not_wake_a_deep_sleeper_early_in_the_bout()
    {
        // controle: `noise.deepDb = 0` e `tiredDb = 0` e `sensitivityDb = 0` (o sono não pesa): o mesmo barulho acorda
        Assert.Equal(0, NoiseWakes(null, 40, true, 0.1, 30));
        Assert.True(NoiseWakes(rh => { rh["noise"]!["deepDb"] = 0; rh["noise"]!["tiredDb"] = 0; rh["noise"]!["sensitivityDb"] = 0; }, 40, true, 0.1, 30) >= 20, "sem o sono fundo o barulho acorda");
        Assert.True(NoiseWakes(null, 40, true, 6, 95) >= 1, "o mesmo barulho perto do fim do sono acorda alguém");
    }

    [Fact]
    public void A_wall_or_distance_keeps_the_same_noise_from_waking()
    {
        // controle: `noise.wallDb = 0` e `perMeterDb = 0` (sem parede nem distância o chuveiro chega inteiro)
        Assert.Equal(0, NoiseWakes(null, 42, false, 5, 90));
        Assert.True(NoiseWakes(rh => { rh["noise"]!["wallDb"] = 0; rh["noise"]!["perMeterDb"] = 0; }, 42, false, 5, 90) >= 20, "sem a parede o barulho acorda");
    }

    [Fact]
    public void The_players_own_noise_wakes_a_sleeping_npc_through_the_same_rule()
    {
        // o corpo do jogador (Marina) começa o uso do chuveiro; controle: sem os usos barulhentos (`noise.uses` vazio) ninguém acorda
        bool Wakes(Action<JsonObject>? edit)
        {
            var run = Couple(body: true, startHour: 6, seed: 281, edit: edit is null ? null : RhythmData(edit));
            var world = run.World;
            var home = HomeLife.HomeOf(world, run.Rafael)!;
            var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
            int shower = Enumerable.Range(0, pieces.Count).First(k => pieces[k].Id == "shower");
            var woke = false;
            for (int k = 0; k < 40 && !woke; k++)
            {
                long start = world.CurrentDate.TotalMilliseconds + (k + 1) * 11 * (long)WorldMillis.PerHour;
                run.Rafael.SetCurrentActionAtMs(ActionType.Sleep, start);
                run.Rafael.SetSleep(90, start / WorldMillis.PerHour);
                var bedSpot = pieces.First(q => q.Spot is not null && world.ObjectCatalog!.Find(q.Id)!.Uses!.Any(u => u.Action == (int)ActionType.Sleep)).Spot!.Value;
                LivingWorld.Simulation.Cities.InteriorEntry.TryEnter(world, run.Rafael, home.Id, new FloorLevel(bedSpot.Floor), bedSpot.Cell);
                long now = start + 5 * (long)WorldMillis.PerHour;
                var target = ObjectUsage.Resolve(world, home.Id.Value, shower, "shower").Value!;
                var nz = Rhythm.Rules(world)!.Noise;
                if (nz.Uses.ContainsKey("shower")) LivingWorld.Simulation.Objects.Noise.FromUse(world, Ctx(world), run.Marina, target with { Cell = target.Cell with { X = target.Cell.X + (k % 2) } }, now);
                woke = run.Rafael.CurrentAction != ActionType.Sleep;
            }

            Assert.NotNull(run.Marina.ControllerId);
            return woke;
        }

        Assert.True(Wakes(null));
        Assert.False(Wakes(rh => rh["noise"]!["uses"] = new JsonObject()));
    }

    // ---------------------------------------------------------------- hábito aprendido

    [Fact]
    public void A_meal_taken_late_moves_the_habit_only_from_the_next_wake_and_survives_save_and_load()
    {
        // controle: `rhythm.learnShare = 0` (nada se aprende)
        (Run Run, MealShift? Entry) Eat(Action<JsonObject>? edit)
        {
            var run = Couple(body: false, startHour: 6, seed: 277, edit: edit is null ? null : RhythmData(edit));
            var world = run.World;
            var plan = HomePlan.Of(world)!;
            var lunch = plan.Habits.Single(h => h.Id == "lunch");
            var window = HomePlan.Window(world, run.Marina, plan, lunch, world.CurrentDate.TotalMilliseconds + 5 * (long)WorldMillis.PerHour);
            HomePlan.NoteServed(world, run.Marina, "hunger", window.From + 150 * 60_000L); // almoçou 150 min depois da abertura da janela
            return (run, world.Careers!.RhythmOf(run.Marina.Id.Value)?.Meals?.Find(m => m.Habit == "lunch"));
        }

        var (run, entry) = Eat(null);
        Assert.NotNull(entry);
        Assert.True(entry!.Pending > 20 && entry.Min == 0, $"aprendeu {entry.Pending:F0} min, vale desde o próximo acordar (hoje {entry.Min:F0})");
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(run.World));
        var again = reopened.Careers!.RhythmOf(run.Marina.Id.Value)!.Meals!.Single(m => m.Habit == "lunch");
        Assert.Equal((entry.Min, entry.Pending), (again.Min, again.Pending));
        Assert.Equal(WorldSnapshot.CanonicalHash(run.World), WorldSnapshot.CanonicalHash(reopened));

        var (_, none) = Eat(rh => rh["learnShare"] = 0);
        Assert.True(none is null || none.Pending == 0, "sem aprender, o hábito não se move");
    }

    // ---------------------------------------------------------------- estado canônico

    [Fact]
    public void The_rhythm_ledger_is_deterministic_and_reopens_to_the_same_world_after_days_of_living()
    {
        string Lived(ulong seed)
        {
            var run = Couple(body: false, startHour: 6, seed: seed);
            Playtest16Tests.Measure(run, 3);
            return WorldSnapshot.CanonicalHash(run.World);
        }

        Assert.Equal(Lived(281), Lived(281)); // mesma semente, mesmo mundo
        Assert.NotEqual(Lived(281), Lived(282));
        var live = Couple(body: false, startHour: 6, seed: 281);
        Playtest16Tests.Measure(live, 3);
        Assert.NotEmpty(live.World.Careers!.Rhythms!); // o livro do ritmo existe (e entra no hash) quando há ritmo
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(live.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(live.World), WorldSnapshot.CanonicalHash(reopened));
        Assert.Equal(live.World.Careers.Rhythms!.Select(r => (r.Npc, r.Asleep, r.WokeMs, r.SleptMs, r.BedMin)), reopened.Careers!.Rhythms!.Select(r => (r.Npc, r.Asleep, r.WokeMs, r.SleptMs, r.BedMin)));
    }

    // ---------------------------------------------------------------- o loader recusa as janelas globais de antes

    [Theory]
    [InlineData("habits", 0, "from")]
    [InlineData("pastimes", -1, "from")]
    [InlineData("goals", -1, "checkHour")]
    public void The_old_global_clock_windows_are_refused_by_the_loader_naming_the_field(string where, int index, string key)
    {
        var run = Couple(body: false, startHour: 6, seed: 281, edit: null);
        string text = File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json"));
        var plan = JsonNode.Parse(JsonNode.Parse(text)!["DayPlan"]!.ToJsonString())!.AsObject();
        var target = index >= 0 ? plan[where]!.AsArray()[index]!.AsObject() : plan[where]!.AsObject();
        target[key] = 8;
        var root = SandboxFixtures.Parse();
        root["DayPlan"] = plan;
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(result.IsSuccess);
        Assert.Contains(key, result.Error);
        _ = run;
    }
    // ---------------------------------------------------------------- a curva de partida segue o acordar de cada um

    [Fact]
    public void The_start_curve_is_read_from_each_persons_own_wake_not_from_the_world_clock()
    {
        // controle: sem `rhythm` (ou com o acordar aprendido igual) a mesma hora do relógio dá a mesma hora na curva; quem acorda duas horas mais tarde está duas horas atrás dela
        var run = Couple(body: false, startHour: 13, seed: 275);
        var (world, marina) = (run.World, run.Marina);
        long at = 13L * WorldMillis.PerHour;
        double early = HomeLife.CurveHour(world, marina, at);
        world.CareersLedger().RhythmFor(marina.Id.Value).WakeShiftMin = 120;
        double late = HomeLife.CurveHour(world, marina, at);
        Assert.Equal(2.0, early - late, 2); // acordou duas horas depois: a mesma hora do relógio é duas horas mais cedo no dia dela
        Assert.InRange(early, 12, 15);
    }
    [Theory]
    [InlineData("untilHour")]
    [InlineData("applyOpenHour")]
    [InlineData("applyCloseHour")]
    public void The_catalogs_refuse_the_clock_window_fields_that_left_by_name(string key)
    {
        // controle: sem o campo antigo o mesmo catálogo carrega (o outro teste do arquivo carrega o mundo inteiro)
        string dir = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog");
        var root = SandboxFixtures.Parse();
        if (key == "untilHour")
        {
            var social = JsonNode.Parse(JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "social.json")))!["Social"]!.ToJsonString())!.AsObject();
            social["rules"]!["visits"]!["retry"]!.AsObject()[key] = 20;
            root["Social"] = social;
        }
        else
        {
            var careers = JsonNode.Parse(JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "careers.json")))!["Careers"]!.ToJsonString())!.AsObject();
            careers["careers"]!.AsArray()[0]!.AsObject()[key] = 8;
            root["Careers"] = careers;
        }

        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(result.IsSuccess);
        Assert.Contains(key, result.Error);
    }
    [Fact]
    public void The_rhythm_book_of_someone_who_died_is_dropped_at_midnight_and_the_living_keep_theirs()
    {
        // controle: sem a poda (o RemoveAll de CareerSystem) o registro do morto ficaria no livro para sempre
        var run = Couple(body: false, startHour: 5, seed: 281);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        var ledger = world.CareersLedger();
        ledger.RhythmFor(marina.Id.Value);
        ledger.RhythmFor(rafael.Id.Value);
        marina.Die(world.CurrentDate);
        Live(run, 2);
        Assert.Null(world.Careers!.RhythmOf(marina.Id.Value));
        Assert.NotNull(world.Careers!.RhythmOf(rafael.Id.Value));
    }
}
