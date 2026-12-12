using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#288 (a fisiologia do sono: a curva da noite), #284 (as pontas soltas do sono: a volta à cama, o barulho, a entrevista) e #318 (o "deitar juntos" das 21 h que devolvia o sono e punha o casal de pé).
/// Cada teste tem o controle: o dado (ou o estado) de antes, que falha.</summary>
public class Sleep288Tests
{
    private static string Catalog(string name) => File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", $"{name}.json"));

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static void SetSleep(WorldState world, Npc npc, double level) => HomeLife.Add(world, npc, "sleep", level - (HomeLife.Value(world, npc, "sleep", Now(world)) ?? 0), Now(world));

    // --- #288: a noite de quem se deita cansado dura o que uma noite dura ---

    /// <summary>As horas do deitar de Rafael (sono 45 às 21 h) até o sono dele chegar ao descansado, e o quanto faltava ao deitar.</summary>
    private static (double Hours, double Missing) HoursToRested(Action<JsonObject>? edit)
    {
        // #301: a medida é a curva da noite, não o barulho da casa: sem o barulho acordar ninguém (`noise.thresholdDb` 120) nas duas corridas. Com a bexiga que enche com a água, Marina acorda às 06:00
        // para o turno e cozinha às 06:05; o sorteio do barulho (Noise.Wake) acordava Rafael a 1 ponto do descansado e a medida não chegava ao fim (antes ela cozinhava às 06:00 e o sorteio não o acordava)
        var run = Couple(body: false, 21, 275, root =>
        {
            var all = JsonNode.Parse(Catalog("home-life"))!;
            var plan = JsonNode.Parse(all["DayPlan"]!.ToJsonString())!.AsObject();
            plan["rhythm"]!["noise"]!["thresholdDb"] = 120;
            root["DayPlan"] = plan;
            BedCuddle369Tests.WithoutBedtime(root); // #369: a curva da noite, não o carinho de antes de dormir (que adia o deitar e a medida passa da hora de levantar)
            edit?.Invoke(root);
        });
        var (world, rafael) = (run.World, run.Rafael);
        foreach (var n in new[] { run.Marina, rafael }) SetSleep(world, n, 45);
        long lay = 0, rested = 0;
        double missing = 0;
        Live(run, 1, w =>
        {
            long t = Now(w);
            if (rested > 0) return;
            if (lay == 0 && rafael.CurrentAction == ActionType.Sleep && rafael.SleepNeed.DecayRatePerHour < 0) { lay = t; missing = ObjectUse.RestedLevel(w, rafael) - rafael.SleepNeed.ValueAtLastEvent; }
            else if (lay > 0 && (HomeLife.Value(w, rafael, "sleep", t) ?? 0) >= ObjectUse.RestedLevel(w, rafael)) rested = t;
        });
        Assert.True(lay > 0 && rested > 0, "deitou e descansou");
        return ((rested - lay) / (double)WorldMillis.PerHour, missing);
    }

    [Fact]
    public void Who_lies_down_tired_at_night_takes_a_whole_night_to_be_rested_not_six_hours()
    {
        var (hours, missing) = HoursToRested(null);
        var (linear, _) = HoursToRested(root => root.Remove("SleepNightHours")); // o controle: a taxa linear de 9/h

        Assert.InRange(missing, 45, 65);
        Assert.InRange(hours, 7.5, 8.75); // a curva: ~8 h para ~60 pontos (a cama de sempre)
        Assert.True(hours - linear > 1, $"o controle (taxa linear, {missing / 9:F2} h) descansa em {linear:F2} h; a curva em {hours:F2} h");
    }

    [Fact]
    public void The_night_curve_grows_with_the_tiredness_but_far_less_than_in_proportion()
    {
        var rules = Couple(body: false, 21, 275).World.NeedsRules;

        Assert.Equal(7.5, rules.SleepHoursFor(50), 3);
        Assert.Equal(0, rules.SleepHoursFor(0));
        Assert.True(rules.SleepHoursFor(10) >= 2, "um cochilo para pouco cansaço");
        Assert.True(rules.SleepHoursFor(60) - rules.SleepHoursFor(40) < 20 / 9.0 * 0.6, "20 pontos a mais custam bem menos que as 2,2 h da taxa linear");
        Assert.InRange(rules.SleepHoursFor(100), 9, 10.5); // exausto: a noite longa, não 11 h
    }

    [Theory]
    [InlineData("[[0, 0]]")]
    [InlineData("[[5, 1], [50, 7]]")]
    [InlineData("[[0, 0], [50, 7], [40, 8]]")]
    [InlineData("[[0, 0], [50, 7], [60, 6]]")]
    [InlineData("[[0, 0], [120, 9]]")]
    public void A_malformed_night_curve_is_refused_by_the_loader(string curve)
    {
        var root = SandboxFixtures.Parse();
        root["SleepNightHours"] = JsonNode.Parse(curve);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("SleepNightHours", loaded.Error);
    }

    // --- #318: o "deitar juntos" na hora de dormir termina em sono, não em casal de pé até as 23 h ---

    private static JsonObject CuddleSleepPerHour(JsonObject root, double perHour)
    {
        var objects = JsonNode.Parse(Catalog("home-life"))!["Objects"]!.AsArray();
        var beds = new JsonArray();
        foreach (var bed in objects.Where(o => o!["id"]!.ToString() is "bed" or "bed-deluxe"))
        {
            var copy = bed!.DeepClone();
            foreach (var use in copy["uses"]!.AsArray().Where(u => u!["id"]!.ToString().StartsWith("cuddle", StringComparison.Ordinal)))
                foreach (var effect in use!["effects"]!.AsArray().Where(e => e!["need"]!.ToString() == "sleep")) effect!["perHour"] = perHour;
            beds.Add(copy);
        }

        root["Objects"] = beds;
        return root;
    }

    /// <summary>Às 21 h, com sono 48 e a diversão da noite já feita, Rafael chama Marina para deitar juntos. Devolve se os dois dormiam 1 h depois do fim do abraço (o vaso, o lanche e a cama no meio) e o sono dele
    /// ao fim do abraço. #363: a diversão cheia é pré-condição explícita: com o casal dentro de casa durante o abraço (a passada das 21 h não o tira mais do prédio), a diversão baixa da semente levava Marina à TV
    /// antes da cama e o sono ficava para +70 min; com ela cheia, 6 de 6 sementes dormem antes de +60 min (com e sem a guarda) e o controle segue acordado em 6 de 6.</summary>
    private static (bool BothAsleep, double SleepAfter) BedtimeCuddle(Action<JsonObject>? edit)
    {
        var run = Couple(body: false, 21, 275, edit);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        foreach (var n in new[] { marina, rafael })
        {
            SetSleep(world, n, 48);
            HomeLife.Add(world, n, "fun", 100 - (HomeLife.Value(world, n, "fun", Now(world)) ?? 0), Now(world));
        }

        var begun = SocialInteractions.Start(world, new TickContext(world, world.Rng, world.Scheduler), rafael, marina, "cuddle");
        Assert.True(begun.IsSuccess && begun.Value!.Accepted, begun.Error ?? begun.Value?.Note);
        long end = 0;
        double after = 0;
        bool asleep = false;
        Live(run, 1, w =>
        {
            long t = Now(w);
            if (end == 0 && rafael.BodyTask is not { Use: "cuddle-left" or "cuddle-right" } && marina.BodyTask is not { Use: "cuddle-left" or "cuddle-right" }) { end = t; after = HomeLife.Value(w, rafael, "sleep", t) ?? 0; }
            else if (end > 0 && t >= end + 60 * 60_000L && t < end + 61 * 60_000L) asleep |= marina.CurrentAction == ActionType.Sleep && rafael.CurrentAction == ActionType.Sleep;
        });
        Assert.True(end > 0, "o abraço acabou");
        return (asleep, after);
    }

    [Fact]
    public void Who_lies_down_together_at_bedtime_falls_asleep_after_instead_of_getting_up_rested()
    {
        var (asleep, after) = BedtimeCuddle(null);
        var (controlAsleep, controlAfter) = BedtimeCuddle(root => CuddleSleepPerHour(root, 18)); // o controle: deitar juntos recuperava 18/h (o dobro da noite)

        Assert.True(asleep, $"os dois dormiam 1 h depois do abraço (sono {after:F1})");
        Assert.True(after < 50, $"abraçar não é dormir: o sono quase não sobe ({after:F1})");
        Assert.True(!controlAsleep && controlAfter > after + 8, $"o controle: sono {controlAfter:F1}, dormindo {controlAsleep}");
    }

    private static bool CuddleWished(Action<JsonObject>? edit, double sleep)
    {
        var run = Couple(body: false, 21, 275, edit);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        SetSleep(world, marina, sleep);
        marina.SetMoods((marina.Moods ?? MoodState.Empty) with { Wishes = [new WishInstance("cuddle", rafael.Id.Value + 1, Now(world) - 60_000)] });
        return MoodMechanic.WishesInteraction(world, marina, "cuddle", rafael.Id.Value, Now(world));
    }

    [Fact]
    public void The_wish_to_sleep_cuddled_lapses_once_she_is_rested_and_does_not_pull_a_morning_cuddle()
    {
        static void WithoutOnlyWhile(JsonObject root)
        {
            var wish = JsonNode.Parse(Catalog("moods"))!["Moods"]!["wishes"]!.AsArray().Single(w => w!["id"]!.ToString() == "cuddle")!.DeepClone();
            wish.AsObject().Remove("onlyWhile");
            root["Moods"] = new JsonObject { ["wishes"] = new JsonArray(wish) };
        }

        Assert.True(CuddleWished(null, 50), "cansada à noite: o desejo puxa o abraço");
        Assert.False(CuddleWished(null, 96), "descansada de manhã: o desejo da noite passou");
        Assert.True(CuddleWished(WithoutOnlyWhile, 96), "o controle: sem onlyWhile, o desejo seguia vivo de manhã");
    }

    // --- #284 ---

    [Fact]
    public void Who_goes_back_to_bed_after_a_noise_gets_up_at_her_own_hour_not_two_hours_after_it()
    {
        var run = Couple(body: false, 4, 275);
        var (world, rafael) = (run.World, run.Rafael);
        long now = Now(world);
        rafael.SetCurrentActionAtMs(ActionType.Idle, now);
        SetSleep(world, rafael, 75);
        rafael.SetCurrentActionAtMs(ActionType.Sleep, now); // deitou de novo agora
        var rhythm = world.CareersLedger().RhythmFor(rafael.Id.Value);
        rhythm.InterruptedMs = now - 10 * 60_000L; // o barulho o acordou há 10 min
        long capped = ObjectUse.RestedAtMs(world, rafael, now);
        rhythm.InterruptedMs = 0; // o controle: o mesmo sono sem a volta à cama (o fim de antes)
        long free = ObjectUse.RestedAtMs(world, rafael, now);
        rhythm.InterruptedMs = now - 10 * 60_000L;

        Assert.True(capped > now && capped <= Rhythm.WakeTargetMs(world, rafael, now), $"levanta na hora dele: {capped / 3.6e6 % 24:F2} h");
        Assert.True(free - capped > WorldMillis.PerHour, $"sem o limite ficava até as {free / 3.6e6 % 24:F2} h");
        Assert.True(ObjectUse.Rested(world, rafael, capped), "a noite acaba na hora dele, descansado ou não");
    }

    [Fact]
    public void The_sleep_restarted_in_the_middle_of_the_night_keeps_the_depth_of_the_real_start()
    {
        var run = Couple(body: false, 21, 275);
        var (world, rafael) = (run.World, run.Rafael);
        long lay = Now(world);
        rafael.SetCurrentActionAtMs(ActionType.Idle, lay);
        SetSleep(world, rafael, 40);
        rafael.SetCurrentActionAtMs(ActionType.Sleep, lay);
        rafael.SetCurrentActionAtMs(ActionType.Sleep, lay + 3 * WorldMillis.PerHour); // a ação venceu a duração e recomeçou

        Assert.Equal(lay + 3 * WorldMillis.PerHour, rafael.ActionStartedAtMs); // o que o fundo do sono lia antes: "deitou agora", sono fundo de novo
        Assert.Equal(lay, Noise.SleepStartMs(rafael));
    }

    [Fact]
    public void The_free_will_body_that_falls_asleep_at_home_lies_on_the_bed_inside_the_house_where_the_noise_reaches()
    {
        var run = Couple(body: true, 21, 275);
        var (world, marina) = (run.World, run.Marina);
        Assert.Equal(ActionType.Idle, marina.ControlledAction); // a ordem "à toa": a vontade própria conduz o corpo
        Assert.Equal(world.FindHousehold(marina.Household!.Value)!.Location, marina.CurrentLocation);
        long now = Now(world);
        SetSleep(world, marina, 40);
        marina.SetCurrentActionAtMs(ActionType.Sleep, now);

        Assert.True(SleepPlace.Settle(world, marina), "antes: o corpo conduzido dormia onde estava, fora do prédio até a passada de hora");
        var home = HomeLife.HomeOf(world, marina)!;
        Assert.Contains(world.AliveNpcIndex.InsideOf(home.Id.Value) ?? [], n => n.Id == marina.Id);
    }

    [Fact]
    public void After_the_family_moves_away_the_old_house_is_no_longer_home_for_who_sleeps_in_it()
    {
        // #291: no mundo principal a mudança de cidade (AD-190) leva a célula de sono da família e deixa o Dwelling antigo; a regra da #284 lia
        // "dentro do Dwelling" como "em casa", e quem dormia na casa velha não seguia mais para a nova (o default.json saiu do baseline de diversidade)
        var run = Couple(body: false, 21, 275);
        var (world, marina) = (run.World, run.Marina);
        var household = world.FindHousehold(marina.Household!.Value)!;
        var home = world.FindBuilding(household.Dwelling!.Value)!;
        var origin = home.Position!.Value;
        var other = BuildingLayoutCache.Of(home).WalkableByFloor[0].Select(c => c.Cell)
            .First(c => new CellCoord(origin.X + c.X, origin.Y + c.Y) != household.Location); // outra célula do térreo da casa
        marina.MoveTo(new CellCoord(origin.X + other.X, origin.Y + other.Y), world.CurrentDate.TotalHours);
        Assert.True(InteriorEntry.TryEnter(world, marina, home.Id, new FloorLevel(0), other).IsSuccess);
        marina.SetCurrentActionAtMs(ActionType.Sleep, Now(world));
        var occupancy = new BuildingOccupancySystem();

        Assert.True(BuildingOccupancySystem.InOwnHome(world, marina, household, home.Id), "o controle (#284): noutra célula da própria casa ela está em casa");
        occupancy.Tick(world, new TickContext(world, world.Rng, world.Scheduler));
        Assert.Equal(home.Id, marina.Interior?.Building);

        household.JoinCity(household.City, new CellCoord(origin.X - 40, origin.Y)); // a família dorme noutro lugar; o Dwelling fica o antigo
        Assert.False(BuildingOccupancySystem.InOwnHome(world, marina, household, home.Id), "a casa velha não é mais a casa");
        occupancy.Tick(world, new TickContext(world, world.Rng, world.Scheduler));
        Assert.Null(marina.Interior);
    }

    [Fact]
    public void A_noise_from_a_cell_outside_the_rooms_crosses_no_extra_wall_into_the_first_room()
    {
        var run = Couple(body: false, 21, 275);
        var home = HomeLife.HomeOf(run.World, run.Rafael)!;
        var rooms = BuildingRooms.Of(home, run.World.ObjectCatalog);
        (int X, int Y)[] steps = [(-1, 0), (1, 0), (0, -1), (0, 1)];
        var (room, inside, outside) = rooms.Floors[0].Rooms.SelectMany(r => r.Cells.SelectMany(c => steps.Select(s => (Room: r, Inside: c, Outside: new CellCoord(c.X + s.X, c.Y + s.Y)))))
            .First(p => rooms.RoomAt(0, p.Outside) is null); // a célula fora da planta encostada num cômodo
        var other = rooms.Floors[0].Rooms.FirstOrDefault(r => !ReferenceEquals(r, room))?.Cells[0];

        Assert.Equal(0, Noise.Walls(rooms, 0, outside, 0, inside)); // antes: 1 (a saída do "nenhum cômodo" contava parede)
        Assert.Equal(0, Noise.Walls(rooms, 0, inside, 0, room.Cells[^1]));
        if (other is { } far) Assert.True(Noise.Walls(rooms, 0, inside, 0, far) >= 1, "outro cômodo ainda conta parede");
    }

    [Fact]
    public void The_interview_safety_net_waits_its_own_hours_not_the_shift_grace()
    {
        static bool RanAfterHalfAnHour(int interviewLate)
        {
            var careers = JsonNode.Parse(Catalog("careers"))!["Careers"]!.DeepClone();
            careers["rules"]!["graceHours"] = 0; // a tolerância do turno a zero não pode encurtar a rede da entrevista
            careers["rules"]!["interviewLateHours"] = interviewLate;
            var run = Couple(body: false, 10, 275, root => root["Careers"] = careers);
            var world = run.World;
            long now = Now(world);
            world.CareersLedger().AddSearch(new JobSearched { Npc = run.Rafael.Id.Value, LeaveMs = now - WorldMillis.PerHour, BackMs = now + 3 * WorldMillis.PerHour, Out = true, InterviewAtMs = now - 30 * 60_000L });
            CareerSystem.RunDue(world, now);
            return world.Careers!.SearchOf(run.Rafael.Id.Value) is not { InterviewAtMs: > 0 };
        }

        Assert.False(RanAfterHalfAnHour(1), "a viagem marcada: a entrevista espera o evento dela (ou interviewLateHours)");
        Assert.True(RanAfterHalfAnHour(0), "o controle: com a rede a zero (a tolerância do turno de antes) rodava sem o corpo chegar");
    }
}
