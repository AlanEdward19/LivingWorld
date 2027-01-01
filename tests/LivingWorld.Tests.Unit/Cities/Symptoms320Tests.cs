using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#320: sintomas no corpo (náusea, febre, tontura, dor, fraqueza) e desmaio de verdade, tudo pelo dado <c>Symptoms</c> do catálogo. Na base o corpo só tinha barras: ninguém passava mal nem
/// desmaiava, a náusea não existia e a febre do motor (diária, de vila) não chegava ao dia do sandbox.</summary>
public class Symptoms320Tests
{
    private sealed record Day14(int Faints, double MaxScore, int SickCalls);

    /// <summary>14 dias sem ninguém conduzindo: os desmaios de todo mundo, a maior nota de risco vista e os avisos de falta por doença.</summary>
    private static Day14 Ordinary(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var downs = new HashSet<(long, long)>();
        double max = 0;
        Live(run, 14, w =>
        {
            long ms = w.CurrentDate.TotalMilliseconds;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.ExtraNeeds is null) continue;
                max = Math.Max(max, Fainting.Score(w, n, ms));
                if (n.BodyTask is { Action: Fainting.FaintAction } t) downs.Add((n.Id.Value, t.StartedAtMs));
            }
        });
        var notices = run.World.Careers?.Notices ?? [];
        return new Day14(downs.Count, max, notices.Count(n => n.Kind == "sick-call"));
    }

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void Fourteen_ordinary_days_have_no_fainting_and_nobody_calls_in_sick(ulong seed)
    {
        var d = Ordinary(seed);

        Assert.Equal(0, d.Faints);
        Assert.Equal(0, d.SickCalls);
        Assert.True(d.MaxScore <= HomeLife.Catalog(Couple(body: false, 7, seed).World)!.Symptoms!.Faint!.Above, $"a nota de risco chegou a {d.MaxScore:F1} num dia comum");
    }

    /// <summary>#1141: a água da rede fechada. A torneira (<c>Shopping.tap</c>) enchia o pote a cada hora cheia, no mesmo passo em que Rafael decide, e só depois <see cref="NoWater"/> o esvaziava.</summary>
    private static void TapShut(System.Text.Json.Nodes.JsonObject root)
    {
        var shopping = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"]!.DeepClone().AsObject();
        Assert.True(shopping.Remove("tap"));
        root["Shopping"] = shopping;
    }

    /// <summary>A casa sem água e a sede de Rafael em zero (o teste as zera a cada passo, como um calor sem água): ele não tem o que beber.</summary>
    private static void NoWater(WorldState w, Npc rafael, long ms)
    {
        rafael.SetBuiltinNeedAtMs("thirst", 0, ms);
        var home = w.FindHousehold(rafael.Household!.Value)!;
        var water = new LivingWorld.Domain.Geography.ResourceType(w.EconomyRules.WaterResourceId);
        if (home.Stock.GetValueOrDefault(water) > 0) home.Withdraw(water, home.Stock[water]);
    }

    /// <summary>Rafael com a sede presa em zero e sem água em casa (sai para comprar): o corpo desmaia onde está, fica de 1 a 4 min no chão (não é dormir) e acorda tonto; quem acode está
    /// no mesmo prédio. Na base nada disso existe: nenhuma tarefa de desmaio nem de socorro.</summary>
    [Fact]
    public void With_thirst_held_at_zero_the_body_faints_where_it_stands_and_wakes_dizzy()
    {
        var run = Couple(body: false, 18, 275, TapShut);
        var (world, rafael) = (run.World, run.Rafael);
        BodyTask? fell = null;
        bool slept = false, wokeDizzy = false;
        long fellCell = -1;
        var aidCells = new HashSet<long>();
        var told = new List<CareerNotice>(); // o livro guarda só os últimos avisos (noticeKeep): o teste os junta enquanto o dia corre
        Live(run, 1, w =>
        {
            Collect(w, told);
            long ms = w.CurrentDate.TotalMilliseconds;
            if (fell is null) NoWater(w, rafael, ms);
            if (rafael.BodyTask is not { Action: Fainting.FaintAction } down)
            {
                wokeDizzy |= fell is not null && BodySymptoms.Intensity(w, rafael, "dizziness", ms) > 0 && rafael.Symptoms?.Episodes.Any(e => e.Cause == "after-faint") == true;
                return;
            }

            fell ??= down;
            slept |= rafael.CurrentAction == ActionType.Sleep;
            fellCell = PlayerGround.InsideBuilding(w, rafael) ?? -1;
            foreach (var n in w.Npcs)
                if (n.BodyTask is { Action: Fainting.AidAction, Partner: var who } && who == rafael.Id.Value) aidCells.Add(PlayerGround.InsideBuilding(w, n) ?? -1);
        });

        Assert.NotNull(fell);
        Assert.InRange(fell!.UntilMs - fell.StartedAtMs, 60_000L, 4 * 60_000L);
        Assert.False(slept); // caído não é dormindo
        Assert.All(aidCells, c => Assert.Equal(fellCell, c)); // só acode quem está no mesmo prédio
        Assert.True(wokeDizzy); // acordou tonto (o episódio after-faint do dado)
        Assert.Contains(told, n => n.Kind == "fainted" && n.Npc == rafael.Id.Value);
    }

    /// <summary>Rafael muito tonto em casa à noite (um episódio que o teste começa: o gancho do calor e da doença) desmaia na sala; Marina, em casa e acordada, larga o que fazia, vai até
    /// ele e fica ao lado (<c>aid</c>) até pouco depois de ele acordar. O aviso de quem acudiu fica no livro da casa.</summary>
    [Fact]
    public void Whoever_is_home_and_awake_comes_to_help_the_fainted_body()
    {
        var run = Couple(body: false, 18, 275);
        var (world, rafael, marina) = (run.World, run.Rafael, run.Marina);
        BodySymptoms.Start(world, rafael, new SymptomCause("test-dizzy", [new SymptomPeak("dizziness", 90)], RiseMin: 0, HoldMin: 600), world.CurrentDate.TotalMilliseconds);
        BodyTask? fell = null;
        bool aided = false, herAsleep = false;
        long fellCell = -1, aidCell = -2;
        var told = new List<CareerNotice>(); // #298: o dia tem mais avisos (a conta de luz de toda casa, o mercado): junta enquanto corre, antes que o limite do livro os tire
        Live(run, 1, w =>
        {
            Collect(w, told);
            if (rafael.BodyTask is not { Action: Fainting.FaintAction } down) return;
            if (fell is null) herAsleep = marina.CurrentAction == ActionType.Sleep;
            fell ??= down;
            fellCell = PlayerGround.InsideBuilding(w, rafael) ?? -1;
            if (marina.BodyTask is { Action: Fainting.AidAction, Partner: var who } && who == rafael.Id.Value) { aided = true; aidCell = PlayerGround.InsideBuilding(w, marina) ?? -1; }
        });

        Assert.NotNull(fell);
        Assert.False(herAsleep, "o teste quer Marina acordada quando ele cai");
        Assert.True(aided, "Marina estava em casa e não acudiu");
        Assert.Equal(fellCell, aidCell);
        Assert.Contains(told, n => n.Kind == "aided" && n.Npc == rafael.Id.Value);
    }

    /// <summary>Junta os avisos novos do livro da casa (pelo id), antes que o limite do livro os tire.</summary>
    internal static void Collect(WorldState w, List<CareerNotice> into)
    {
        long last = into.Count == 0 ? -1 : into[^1].Id;
        foreach (var n in w.Careers?.Notices ?? [])
            if (n.Id > last) into.Add(n);
    }

    [Fact]
    public void Fainting_is_deterministic_same_seed_same_fall()
    {
        long Fall()
        {
            var run = Couple(body: false, 18, 11, TapShut);
            long at = -1;
            Live(run, 1, w =>
            {
                if (at < 0) NoWater(w, run.Rafael, w.CurrentDate.TotalMilliseconds);
                if (at < 0 && run.Rafael.BodyTask is { Action: Fainting.FaintAction } t) at = t.StartedAtMs;
            });
            return at;
        }

        long a = Fall();
        Assert.True(a > 0);
        Assert.Equal(a, Fall());
    }

    /// <summary>Com náusea (um episódio que o teste começa: o gancho da doença e da comida estragada), Rafael com fome não come nem cozinha enquanto ela não chega ao piso do dado (20: aí come mesmo enjoado, #971); sem ela, come. O mesmo vale para a ordem do jogador (409).</summary>
    [Fact]
    public void Nausea_takes_away_the_will_to_eat_and_the_control_eats()
    {
        static double HungerRise(bool nauseous)
        {
            var run = Couple(body: false, 10, 275);
            var (world, rafael) = (run.World, run.Rafael);
            long ms = world.CurrentDate.TotalMilliseconds;
            rafael.SetBuiltinNeedAtMs("hunger", 30, ms);
            if (nauseous) Assert.True(BodySymptoms.Start(world, rafael, new SymptomCause("test-nausea", [new SymptomPeak("nausea", 80)], RiseMin: 0, HoldMin: 600, FallMin: 60), ms));
            double rise = 0, last = 30;
            long stop = ms + 4 * WorldMillis.PerHour;
            while (world.CurrentDate.TotalMilliseconds < stop)
            {
                if (nauseous && last < 21) break;
                run.Host.Cycle(run.Service);
                double now = HomeLife.Value(world, rafael, "hunger", world.CurrentDate.TotalMilliseconds) ?? 0;
                if (now > last + 0.5) rise += now - last;
                last = now;
            }

            if (nauseous) Assert.True(world.CurrentDate.TotalMilliseconds - ms >= 60 * 60_000, "a recusa foi medida por ao menos uma hora");
            return rise;
        }

        Assert.True(HungerRise(nauseous: false) > 20, "sem náusea, com fome, ele come");
        Assert.True(HungerRise(nauseous: true) < 1, "com náusea ele não come");
    }

    [Fact]
    public void Nausea_refuses_the_players_order_to_eat_with_a_reason()
    {
        var run = Couple(body: true, 10, 275);
        var (world, marina) = (run.World, run.Marina);
        long ms = world.CurrentDate.TotalMilliseconds;
        BodySymptoms.Start(world, marina, new SymptomCause("test-nausea", [new SymptomPeak("nausea", 80)], RiseMin: 0, HoldMin: 120), ms);
        var meal = world.ObjectCatalog!.Objects.SelectMany(o => o.Uses ?? []).First(u => u.Effects.Any(e => e.Need == "hunger" && e.PerHour > 0));

        Assert.Contains("Náusea", BodySymptoms.Refusal(world, marina, meal, ms));
        Assert.Equal(ActionType.Idle, BodySymptoms.Constrain(world, marina, ActionType.Eat, ms));
        Assert.Null(BodySymptoms.Refusal(world, run.Rafael, meal, ms)); // quem não está enjoado come
    }

    /// <summary>Marina com febre na véspera de um dia de turno: avisa o trabalho e não vai (sem falta sem aviso), e passa a manhã deitada. Sem febre, sai para o turno.</summary>
    [Fact]
    public void Fever_makes_her_lie_down_and_call_in_sick_and_the_control_goes_to_work()
    {
        static (bool Departed, bool SickCall, bool Absent, int LyingHours) Morning(bool fever)
        {
            var run = Couple(body: false, 20, 275);
            var (world, marina) = (run.World, run.Marina);
            long ms = world.CurrentDate.TotalMilliseconds;
            if (fever) BodySymptoms.Start(world, marina, new SymptomCause("test-fever", [new SymptomPeak("fever", 70)], RiseMin: 60, HoldMin: 36 * 60, FallMin: 240), ms);
            int lying = 0;
            long lastHour = -1;
            Live(run, 1, w =>
            {
                long now = w.CurrentDate.TotalMilliseconds, hour = now / WorldMillis.PerHour;
                if (hour == lastHour || hour % 24 is < 9 or > 13) return;
                lastHour = hour;
                if (marina.CurrentAction == ActionType.Sleep || marina.BodyTask is { Action: ObjectUsage.Action, Use: { } use } task && ObjectUsage.Resolve(w, task.Building, task.Piece, use) is { IsSuccess: true } r && r.Value!.Use.Action == (int)ActionType.Sleep) lying++;
            });
            var notices = world.Careers!.Notices.Where(n => n.Npc == marina.Id.Value).ToList();
            return (notices.Any(n => n.Kind == "departed"), notices.Any(n => n.Kind == "sick-call"), notices.Any(n => n.Kind == "absent"), lying);
        }

        var control = Morning(fever: false);
        Assert.True(control.Departed);
        Assert.False(control.SickCall);

        var sick = Morning(fever: true);
        Assert.False(sick.Departed);
        Assert.True(sick.SickCall);
        Assert.False(sick.Absent);
        Assert.True(sick.LyingHours >= 4, $"com febre deitada só {sick.LyingHours} de 5 horas da manhã");
    }

    [Fact]
    public void Dizziness_slows_the_walk_and_weakness_lowers_the_work()
    {
        var run = Couple(body: false, 10, 275);
        var (world, marina) = (run.World, run.Marina);
        long ms = world.CurrentDate.TotalMilliseconds;
        var def = CareerWork.CatalogOf(world)!.Find("ensino")!;
        double work = CareerWork.Performance(world, marina, def, ms);
        var from = marina.CurrentLocation;
        var to = new LivingWorld.Domain.Geography.CellCoord(from.X + 1, from.Y);
        long pace = PlayerCommands.PaceMs(world, marina, from, to);

        BodySymptoms.Start(world, marina, new SymptomCause("test", [new SymptomPeak("dizziness", 60), new SymptomPeak("weakness", 60)], RiseMin: 0, HoldMin: 60), ms);

        Assert.True(PlayerCommands.PaceMs(world, marina, from, to) > pace * 1.3);
        Assert.True(CareerWork.Performance(world, marina, def, ms) < work * 0.8);
        Assert.Equal(["dizziness", "weakness"], BodySymptoms.Readings(world, marina, ms)!.Select(r => r.Id).Order().ToArray());
    }

    [Fact]
    public void An_episode_rises_holds_and_falls_and_a_need_cause_follows_the_need()
    {
        var run = Couple(body: false, 10, 275);
        var (world, rafael) = (run.World, run.Rafael);
        long ms = world.CurrentDate.TotalMilliseconds, min = 60_000;
        BodySymptoms.Start(world, rafael, new SymptomCause("curve", [new SymptomPeak("pain", 80)], RiseMin: 10, HoldMin: 20, FallMin: 10), ms);

        Assert.Equal(40, BodySymptoms.Intensity(world, rafael, "pain", ms + 5 * min), 6);
        Assert.Equal(80, BodySymptoms.Intensity(world, rafael, "pain", ms + 25 * min), 6);
        Assert.Equal(40, BodySymptoms.Intensity(world, rafael, "pain", ms + 35 * min), 6);
        Assert.Equal(0, BodySymptoms.Intensity(world, rafael, "pain", ms + 41 * min), 6);

        var dehydration = HomeLife.Catalog(world)!.Symptoms!.Cause("dehydration")!;
        rafael.SetBuiltinNeedAtMs("thirst", dehydration.Below / 2, ms);
        Assert.Equal(dehydration.Peaks.First(p => p.Symptom == "dizziness").Peak / 2, BodySymptoms.Intensity(world, rafael, "dizziness", ms), 6);
    }

    [Theory]
    [InlineData("""{"defs": [], "causes": []}""", "Symptoms.defs")]
    [InlineData("""{"defs": [{"id": "x", "name": "X"}], "causes": [{"id": "c", "peak": {"y": 10}, "holdMin": 5}]}""", "Symptoms.causes[0].peak.y")]
    [InlineData("""{"defs": [{"id": "x", "name": "X"}], "causes": [{"id": "c", "need": "thirst", "below": 0, "peak": {"x": 10}}]}""", "Symptoms.causes[0].below")]
    [InlineData("""{"defs": [{"id": "x", "name": "X", "refuse": {"nope": 10}}], "causes": []}""", "Symptoms.defs[0].refuse.nope")]
    [InlineData("""{"defs": [{"id": "x", "name": "X"}], "causes": [], "faint": {"from": {"x": 1}, "above": 60, "perHour": 0.5, "downMin": [3, 1]}}""", "Symptoms.faint.downMin")]
    public void A_bad_symptoms_block_is_refused_with_its_path(string json, string field)
    {
        var r = SymptomLoader.Parse(System.Text.Json.Nodes.JsonNode.Parse(json), id => id is "thirst" or "hunger");
        Assert.False(r.IsSuccess);
        Assert.Contains(field, r.Error);
    }
}
