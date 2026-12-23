using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#323 (épico #246): a gravidez do motor vivida no corpo do sandbox, pela semana e pelo dado (<c>Pregnancy</c> do catálogo da casa). No 1º trimestre o enjoo da manhã faz vomitar ou
/// recusar o café; no 2º ele some; perto do parto, a licença; nas semanas do dado, o pré-natal no posto. Sem a gravidez (o controle), nada disso. Antes, a gravidez não mudava o corpo nem o dia.</summary>
public class Pregnancy323Tests
{
    /// <summary>Marina grávida de Rafael na semana <paramref name="week"/> da gestação (contada da última menstruação, como o dado: a concepção foi <c>week − 2</c> semanas atrás).</summary>
    internal static void Pregnant(Run run, double week, int prenatalWeek = 0)
    {
        var world = run.World;
        long now = world.CurrentDate.TotalHours;
        long conceived = now - (long)Math.Round((week - 2) * 7 * world.Calendar.HoursPerDay);
        long end = conceived + 270L * world.Calendar.HoursPerDay;
        run.Marina.BecomePregnant(world.CurrentDate.AddHours(end - now));
        run.Marina.SetReproduction(new ReproductiveState(LastConceptionTick: conceived, Pregnancy: new PregnancyState(conceived, end, run.Rafael.Id.Value, "F", 270, false, prenatalWeek)));
    }

    private static Action<JsonObject> Edit(Action<JsonObject> change) => root =>
    {
        var block = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Pregnancy"]!.DeepClone().AsObject();
        change(block);
        root["Pregnancy"] = block;
    };

    private static void For(Run run, int hours, Action<WorldState> each)
    {
        long stop = run.World.CurrentDate.TotalMilliseconds + hours * WorldMillis.PerHour;
        while (run.World.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            each(run.World);
        }
    }

    private static int HourOf(WorldState w) => (int)(w.CurrentDate.TotalMilliseconds / WorldMillis.PerHour % 24);

    /// <summary>Os dias (de 14) em que Marina, de manhã (05–12 h), vomitou ou recusou a comida (o enjoo que recusa acordada por meia hora ou mais, sem comer nada até as 12 h).</summary>
    internal static (int SickDays, int Vomits, double MaxNausea) Mornings(ulong seed, double? week, int days = 14)
    {
        var run = Couple(body: false, 18, seed);
        if (week is { } w) Pregnant(run, w);
        var marina = run.Marina;
        var vomited = new HashSet<long>();
        var refusedMin = new Dictionary<long, int>();
        var ate = new HashSet<long>();
        var vomits = new HashSet<long>();
        double maxNausea = 0;
        long lastMs = run.World.CurrentDate.TotalMilliseconds;
        For(run, days * 24, world =>
        {
            long ms = world.CurrentDate.TotalMilliseconds, day = ms / (24 * WorldMillis.PerHour);
            int hour = HourOf(world);
            int stepMin = (int)((ms - lastMs) / 60_000L);
            lastMs = ms;
            if (marina.BodyTask is { Action: ObjectUsage.Action, Use: "vomit" } or { Action: Fainting.RetchAction } && marina.BodyTask.StartedAtMs is var at) vomits.Add(at);
            if (hour is < 5 or >= 12) return;
            maxNausea = Math.Max(maxNausea, BodySymptoms.Intensity(world, marina, "nausea", ms));
            if (marina.BodyTask is { Action: ObjectUsage.Action, Use: "vomit" } or { Action: Fainting.RetchAction }) vomited.Add(day);
            if (marina.BodyTask is { Action: ObjectUsage.Action, Use: "meal" or "meal-together" or "snack" } || marina.CurrentAction == ActionType.Eat) ate.Add(day);
            if (marina.CurrentAction != ActionType.Sleep && BodySymptoms.Refusing(world, marina, "hunger", ms) is not null) refusedMin[day] = refusedMin.GetValueOrDefault(day) + stepMin;
        });
        int sick = 0;
        foreach (var day in vomited.Union(refusedMin.Keys).Distinct())
            if (vomited.Contains(day) || refusedMin[day] >= 30 && !ate.Contains(day)) sick++;
        return (sick, vomits.Count, maxNausea);
    }

    /// <summary>Aceite: no 1º trimestre (semana 8,5 a 10,5) Marina vomita ou recusa a comida de manhã em vários dos 14 dias; a mesma casa, a mesma semente, sem a gravidez, em nenhum.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void First_trimester_morning_sickness_makes_her_vomit_or_refuse_food_on_several_mornings_and_not_without_pregnancy()
    {
        var pregnant = Mornings(275, 8.5);
        var control = Mornings(275, null);
        Assert.True(pregnant.SickDays >= 5, $"grávida: {pregnant.SickDays} manhãs de enjoo em 14 ({pregnant.Vomits} vômitos, náusea máxima {pregnant.MaxNausea:F0})");
        Assert.Equal(0, control.SickDays);
        Assert.Equal(0, control.Vomits);
    }

    /// <summary>Aceite: no 2º trimestre (semana 17) o enjoo some: nenhuma manhã de enjoo, nenhuma náusea de manhã.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Second_trimester_sickness_is_gone()
    {
        var second = Mornings(275, 17);
        Assert.Equal((0, 0), (second.SickDays, second.Vomits));
        Assert.True(second.MaxNausea < 1, $"náusea {second.MaxNausea:F0} no 2º trimestre");
    }
    /// <summary>Aceite: a licença pelo dado. Marina (monitora da escola) na semana 35,3: trabalha até a semana 36, avisa uma vez e não volta mais ao turno, com o dia pago (<c>pay</c> 1). Sem o
    /// <c>leave</c> no dado, segue indo ao trabalho depois da semana 36.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Near_birth_she_goes_on_paid_leave_by_the_data_rule()
    {
        static (int Leave, int WorkedAfter, int WorkedBefore, long Paid) Run(Action<JsonObject>? edit)
        {
            var run = Couple(body: false, 18, 275, edit);
            Pregnant(run, 35.3, prenatalWeek: 34);
            long leaveMs = run.World.CurrentDate.TotalMilliseconds + (long)(0.7 * 7 * 24 * WorldMillis.PerHour);
            var told = new List<CareerNotice>();
            var job = run.World.Careers!.JobOf(run.Marina.Id.Value)!;
            long earned = 0;
            For(run, 12 * 24, w =>
            {
                Symptoms320Tests.Collect(w, told);
                if (w.CurrentDate.TotalMilliseconds < leaveMs) earned = job.Earned;
            });
            var mine = told.Where(n => n.Npc == run.Marina.Id.Value).ToList();
            return (mine.Count(n => n.Kind == "leave"), mine.Count(n => n.Kind == "returned" && n.Ms >= leaveMs), mine.Count(n => n.Kind == "returned" && n.Ms < leaveMs), job.Earned - earned);
        }

        var leave = Run(null);
        var control = Run(Edit(p => p.Remove("leave")));
        Assert.Equal(1, leave.Leave);
        Assert.Equal(0, leave.WorkedAfter);
        Assert.True(leave.WorkedBefore >= 1, "antes da semana 36 ela ainda trabalha");
        Assert.True(leave.Paid > 0, "a licença é paga pelo dado");
        Assert.Equal(0, control.Leave);
        Assert.True(control.WorkedAfter >= 3, $"sem a licença no dado foi ao trabalho {control.WorkedAfter} vezes depois da semana 36");
    }

    /// <summary>Aceite: o pré-natal pelo dado. Na semana 11,6 (a última consulta na 8), Marina vai ao posto de saúde quando chega a semana 12, uma vez (a próxima é na 16); sem o <c>prenatal</c>
    /// no dado, não vai.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Prenatal_appointments_follow_the_data_weeks()
    {
        static (int Visits, int Week) Run(Action<JsonObject>? edit)
        {
            var run = Couple(body: false, 18, 275, edit);
            Pregnant(run, 11.6, prenatalWeek: 8);
            var told = new List<CareerNotice>();
            For(run, 10 * 24, w => Symptoms320Tests.Collect(w, told));
            return (told.Count(n => n.Npc == run.Marina.Id.Value && n.Kind == "pregnancy-prenatal"), run.Marina.Reproduction!.Pregnancy!.PrenatalWeek);
        }

        var visits = Run(null);
        Assert.Equal(1, visits.Visits);
        Assert.InRange(visits.Week, 12, 13);
        Assert.Equal((0, 8), Run(Edit(p => p.Remove("prenatal"))));
    }

    /// <summary>A bexiga (#301) aperta no 1º trimestre: em três dias Marina vai mais vezes ao vaso grávida (semana 9) do que sem a gravidez.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void First_trimester_bladder_sends_her_to_the_toilet_more_often()
    {
        static int Trips(double? week)
        {
            var run = Couple(body: false, 18, 275);
            if (week is { } w) Pregnant(run, w, prenatalWeek: 8);
            var trips = new HashSet<long>();
            For(run, 3 * 24, _ => { if (run.Marina.BodyTask is { Action: ObjectUsage.Action, Use: "toilet" } t) trips.Add(t.StartedAtMs); });
            return trips.Count;
        }

        int pregnant = Trips(9), control = Trips(null);
        Assert.True(pregnant >= control + 2, $"grávida {pregnant} idas ao vaso em 3 dias, sem a gravidez {control}");
    }

    /// <summary>O corpo pela semana: no 1º trimestre o sono de vigília cai mais depressa (o cansaço); no 2º a energia volta (o ritmo de sempre); no 3º o passo fica mais lento e as costas doem à noite.</summary>
    [Fact]
    public void The_body_changes_by_week_tiredness_energy_back_pain_and_slower_steps()
    {
        double Awake(double week, out double walk, out double pain)
        {
            var run = Couple(body: false, 18, 275);
            Pregnant(run, week, prenatalWeek: 40);
            For(run, 3, _ => { });
            long ms = run.World.CurrentDate.TotalMilliseconds;
            walk = PregnancyBody.Factor(run.World, run.Marina, "walk", ms);
            pain = PregnancyBody.Peak(run.World, run.Marina, "pain", ms);
            return run.Marina.AwakeDecayRate("sleep", run.Marina.SleepNeed.DecayRatePerHour) / run.World.NeedsRules.SleepDecayPerHour;
        }

        double first = Awake(10, out var walk10, out var pain10), second = Awake(20, out var walk20, out var pain20), third = Awake(38, out var walk38, out var pain38);
        Assert.Equal((1.3, 1.0), (Math.Round(first, 2), Math.Round(second, 2)));
        Assert.True(third > 1.05, $"no fim da gravidez o sono também cai mais depressa ({third:F2})");
        Assert.Equal((1.0, 1.0), (walk10, walk20));
        Assert.Equal(0.82, Math.Round(walk38, 2), 2);
        Assert.Equal((0.0, 0.0), (pain10, pain20));
        Assert.True(pain38 > 20, $"as costas doem às 21 h na semana 38 ({pain38:F0})");
    }

    /// <summary>O cliente mostra a pose (dado <c>Pregnancy.pose</c>): na semana 38, às 20 h, parada em pé com a dor nas costas acima da linha, o corpo servido é o das mãos na lombar; sem a gravidez, nenhum.</summary>
    [Fact]
    public void Late_pregnancy_back_pain_is_served_as_the_backache_pose()
    {
        LivingWorld.Simulation.Objects.BodyView? Pose(bool pregnant)
        {
            var run = Couple(body: false, 17, 275);
            if (pregnant) Pregnant(run, 38, prenatalWeek: 40);
            For(run, 3, _ => { });
            run.Marina.SetBodyTask(null);
            run.Marina.SetCurrentActionAtMs(ActionType.Idle, run.World.CurrentDate.TotalMilliseconds);
            return Fainting.ViewOf(run.World, run.Marina);
        }

        Assert.Equal(("backache", "backache", "Dor nas costas"), Pose(true) is { } v ? (v.State, v.Pose, v.Label) : default);
        Assert.Null(Pose(false));
    }

    /// <summary>A casa reage: no fim da gravidez (semana 32) Marina fica poupada da louça e da roupa (só a roupa que vai faltar, com ele fora, ainda é dela), e Rafael as faz; sem o <c>partner</c> no
    /// dado, ela segue fazendo a parte dela.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Late_in_pregnancy_the_partner_takes_over_the_chores()
    {
        static (int Hers, int His) Chores(Action<JsonObject>? edit)
        {
            var run = Couple(body: false, 18, 275, root => { SandboxFixtures.RegionalWeather(root); edit?.Invoke(root); }); // #341: o tempo das regiões de 7,5 m, a agenda em que o limite foi medido (a roupa que vai faltar depende do frio da semana)
            Pregnant(run, 32, prenatalWeek: 40);
            var hers = new HashSet<long>();
            var his = new HashSet<long>();
            For(run, 10 * 24, _ =>
            {
                if (run.Marina.BodyTask is { Action: ObjectUsage.Action, Use: "dishes" or "laundry" or "handwash" } a) hers.Add(a.StartedAtMs);
                if (run.Rafael.BodyTask is { Action: ObjectUsage.Action, Use: "dishes" or "laundry" or "handwash" } b) his.Add(b.StartedAtMs);
            });
            return (hers.Count, his.Count);
        }

        var spared = Chores(null);
        var control = Chores(Edit(p => p.Remove("partner")));
        Assert.True(spared.Hers < control.Hers && spared.Hers <= 1, $"poupada fez {spared.Hers} afazeres (a roupa que ia faltar, com ele fora); sem o dado, {control.Hers}");
        Assert.True(spared.His > spared.Hers && spared.His >= 2, $"Rafael fez {spared.His} afazeres em 10 dias");
    }

    /// <summary>A casa reage: com Marina grávida (semana 20) e com fome, sem refeição pronta, Rafael em casa vai cozinhar para ela (o aviso no livro da casa); sem o <c>partner</c> no dado, não.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_partner_cooks_for_her_when_she_is_hungry()
    {
        static int Cooked(ulong seed, Action<JsonObject>? edit)
        {
            var run = Couple(body: false, 18, seed, root => { SandboxFixtures.WithoutHaulChoice(root); SandboxFixtures.WithoutFoodKinds505(root); SandboxFixtures.RegionalWeather(root); edit?.Invoke(root); }); // #341: e o tempo das regiões de 7,5 m; #505 (AD-365): a agenda em que o achado foi medido: com a comida por tipo a semana dela muda (tirando um campo por vez, só sem o bloco Spoilage.diet inteiro ele cozinha) e a fome com a casa sem refeição pronta não cai com ele em casa nestes 7 dias // #422: as duas pontas sem a busca do móvel (a ida dela à loja no dia 0 muda a refeição pronta da casa)
            Pregnant(run, 20, prenatalWeek: 20);
            var told = new List<CareerNotice>();
            For(run, 7 * 24, w => Symptoms320Tests.Collect(w, told));
            return told.Count(n => n.Npc == run.Rafael.Id.Value && n.Kind == "pregnancy-cooked");
        }

        // #614: a soma de quatro sementes, a 275 entre elas. Numa semente só o achado é raro (0 a 3 vezes na semana, na 275 era 1) e qualquer mudança de segundos na agenda o tirava; em 12 sementes a soma é a
        // mesma antes e depois da #614 (18 e 18), e sem o dado é sempre 0
        ulong[] seeds = [275, 4, 6, 7];
        int cooked = seeds.Sum(s => Cooked(s, null));
        Assert.True(cooked >= 3, $"Rafael cozinhou para ela {cooked} vezes em {seeds.Length} semanas");
        Assert.Equal(0, seeds.Sum(s => Cooked(s, Edit(p => p.Remove("partner")))));
    }

    /// <summary>Determinismo (rules/simulation-determinism.md): a mesma semente com a gravidez dá o mesmo mundo; outra semente, outro.</summary>
    [Fact]
    public void Pregnancy_body_is_deterministic()
    {
        static string Hash(ulong seed)
        {
            var run = Couple(body: false, 6, seed);
            Pregnant(run, 9);
            For(run, 30, _ => { });
            return WorldSnapshot.CanonicalHash(run.World);
        }

        Assert.Equal(Hash(275), Hash(275));
        Assert.NotEqual(Hash(275), Hash(11));
    }

    /// <summary>O dado errado é recusado na carga, com o caminho do campo (o sintoma que não existe).</summary>
    [Fact]
    public void Bad_pregnancy_data_is_rejected_with_the_field_path()
    {
        var root = SandboxFixtures.Parse();
        Edit(p => p["effects"]![0]!["peak"] = new JsonObject { ["hiccups"] = 50 })(root);
        var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("Pregnancy.effects[0].peak.hiccups", loaded.Error);
    }
}
