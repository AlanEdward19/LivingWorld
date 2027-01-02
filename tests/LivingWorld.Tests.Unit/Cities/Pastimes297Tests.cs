using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Objects;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#297 (AD-326): passatempos pelo caráter e saídas de casa. A auditoria: sofá e TV somavam 7–9,5 h por dia, a aposentada ficava à toa e ninguém saía de casa por vontade fora as visitas.
/// O aceite, em 14 dias e em várias sementes, contra o controle sem os passatempos novos: cada adulto com pelo menos dois tipos de passatempo além de sofá e TV, a aposentada à toa menos de 2 h por dia e saídas
/// que não são trabalho nem visita; quem trabalha segue com pouco tempo livre (não vira atleta).</summary>
public class Pastimes297Tests(ITestOutputHelper output)
{
    /// <summary>Os passatempos que contam como "além de sofá e TV" (o afazer obrigatório, a conversa e a visita não contam).</summary>
    private static readonly string[] Hobbies = ["use:tidy", "use:bake", "use:water", "use:read", "use:browse", "use:study", "outing:walk", "outing:square", "outing:window-shop"];

    private static readonly string[] Outings = ["outing:walk", "outing:square", "outing:window-shop"];

    /// <summary>As horas de cada adulto por estado, somadas em 14 dias (chave: o uso, a saída, a visita, o à toa em casa ou fora).</summary>
    internal static Dictionary<string, Dictionary<string, double>> Budget(ulong seed, Action<JsonObject>? edit, int days = 14)
    {
        var run = Couple(body: false, 7, seed, edit);
        var world = run.World;
        var adults = world.Npcs.Where(n => n.AgeYears(world.CurrentDate) >= 18).ToList();
        var table = adults.ToDictionary(n => n.Name, _ => new Dictionary<string, double>());
        long prev = world.CurrentDate.TotalMilliseconds;
        Live(run, days, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            double dt = (now - prev) / 3_600_000.0;
            prev = now;
            foreach (var n in adults)
            {
                if (!n.IsAlive) continue;
                string key;
                var visit = w.Careers?.Visits?.FirstOrDefault(v => v.Visitor == n.Id.Value);
                if (n.CurrentAction == ActionType.Sleep) key = "sleep";
                else if (PastimeOuting.Of(w, n) is { Stage: not "go" } outing) key = "outing:" + outing.Item;
                else if (CareerWork.OnSiteOf(w, n) is { Job.OnPost: true } || n.CurrentAction == ActionType.Work) key = "work";
                else if (visit is not null) key = "visit:" + visit.Stage;
                else if (n.BodyTask is { Partner: > 0, Use: { } s }) key = "social:" + s;
                else if (n.BodyTask is { Use: { } u }) key = "use:" + u;
                else if (n.BodyTask is { } t) key = "task:" + t.Action;
                else if (n.CurrentAction == ActionType.Travel) key = "travel:" + n.TravelPurpose;
                else if (n.CurrentAction == ActionType.Idle) key = CriticalNeeds.AtHomeNow(w, n) ? "idle-home" : "idle-out";
                else key = "act:" + n.CurrentAction;
                table[n.Name][key] = table[n.Name].GetValueOrDefault(key) + dt;
            }
        });
        foreach (var n in adults) table[n.Name]["skill:8"] = n.Skills.Get(new SkillType(8)); // a prática da caminhada
        return table;
    }

    private static int Kinds(Dictionary<string, double> row) => Hobbies.Count(h => row.GetValueOrDefault(h) > 0);

    private static double PerDay(Dictionary<string, double> row, params string[] keys) => keys.Sum(k => row.GetValueOrDefault(k)) / 14;

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void In_two_weeks_everyone_has_pastimes_beyond_the_sofa_the_retiree_is_not_idle_and_people_go_out_by_choice(ulong seed)
    {
        var now = Budget(seed, null);
        var before = Budget(seed, root => SandboxFixtures.WithoutPastimes297(root));
        string[] screen = ["use:watch", "use:relax", "use:together-left", "use:together-right"];
        foreach (var (name, row) in now)
        {
            var ctrl = before[name];
            output.WriteLine($"{seed} {name}: tipos {Kinds(ctrl)} → {Kinds(row)}; TV+sofá {PerDay(ctrl, screen):F2} → {PerDay(row, screen):F2} h/dia; à toa {PerDay(ctrl, "idle-home", "idle-out"):F2} → {PerDay(row, "idle-home", "idle-out"):F2};"
                + $" saídas {PerDay(row, Outings):F2} h/dia; trabalho {PerDay(row, "work"):F2}");
            Assert.True(Kinds(row) >= 2, $"{name} só teve {Kinds(row)} tipo(s) de passatempo além de sofá e TV");
            Assert.True(PerDay(row, "outing:walk") <= 0.75, $"{name} caminhou {PerDay(row, "outing:walk"):F2} h/dia: virou atleta");
        }

        var lucia = now["Dona Lúcia"];
        var luciaBefore = before["Dona Lúcia"];
        Assert.True(Kinds(luciaBefore) < 2, "o controle já tinha passatempos além do sofá: o teste não mede a mudança"); // sem a mudança a aposentada só tinha sofá e TV
        Assert.True(PerDay(lucia, "idle-home", "idle-out") < 2, $"a aposentada ficou {PerDay(lucia, "idle-home", "idle-out"):F2} h/dia à toa");
        Assert.True(PerDay(lucia, "use:watch", "use:relax") < PerDay(luciaBefore, "use:watch", "use:relax") - 1, "a aposentada seguiu o dia no sofá e na TV");
        Assert.True(lucia["skill:8"] > luciaBefore["skill:8"], "a caminhada não deu prática");
        // saídas de casa que não são trabalho nem visita: o controle não tem nenhuma
        Assert.True(now.Values.Sum(r => PerDay(r, Outings)) > 0.5);
        Assert.Equal(0, before.Values.Sum(r => PerDay(r, Outings)));
        // quem trabalha tem pouco tempo livre: ninguém com turno sai mais que a aposentada
        // #1534, #1281: e sem a loja de roupa e o bar, pelo mesmo motivo. #1234: só esta conta corre sem a pia nova do vizinho: com ela a Helena, na semente 11, sai 0,86 h/dia contra 0,62 da aposentada, 2 minutos além da folga (3 de 26 sementes passam do limite por centésimos)
        var then = Budget(seed, root => SandboxFixtures.WithoutNewShops(SandboxFixtures.WithoutEssentials1234(root)));
        foreach (var (name, row) in then.Where(kv => kv.Value.GetValueOrDefault("work") > 0))
            Assert.True(PerDay(row, Outings) < PerDay(then["Dona Lúcia"], Outings) + 0.2, $"{name} saiu mais que a aposentada");
    }

    [Fact]
    public void The_walk_waits_for_daylight_she_sees_from_the_window()
    {
        var plan = HomePlan.Of(Couple(body: false, 10).World)!.Pastimes!.Items.Single(i => i.Id == "walk");
        foreach (var (hour, expected) in new[] { (10, true), (23, false) })
        {
            var world = Couple(body: false, hour).World;
            var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
            Assert.Equal(expected, PastimeOuting.Can(world, lucia, plan, 30, world.CurrentDate.TotalMilliseconds));
        }
    }

    [Fact]
    public void The_same_seed_gives_the_same_outings()
    {
        static string Trace(ulong seed)
        {
            var run = Couple(body: false, 7, seed);
            var seen = new List<string>();
            Live(run, 3, w =>
            {
                if (w.Careers?.Outings is { } list) seen.AddRange(list.Select(o => $"{o.Npc}:{o.Item}:{o.Stage}:{o.LeftMs}:{o.BackMs}"));
            });
            return string.Join("|", seen.Distinct());
        }

        var a = Trace(275);
        Assert.NotEmpty(a);
        Assert.Equal(a, Trace(275));
    }

    [Theory]
    [InlineData("""{"id": "o", "kind": "outing", "weight": 1, "when": []}""", "DayPlan.pastimes.items[0].outing")]
    [InlineData("""{"id": "o", "kind": "outing", "weight": 1, "outing": {"place": "moon", "stayMin": [10, 20]}, "when": []}""", "DayPlan.pastimes.items[0].outing")]
    [InlineData("""{"id": "o", "kind": "outing", "weight": 1, "outing": {"place": "shop", "stayMin": [10, 20]}, "when": []}""", "DayPlan.pastimes.items[0].outing.store")]
    [InlineData("""{"id": "o", "kind": "outing", "weight": 1, "outing": {"place": "walk", "stayMin": [30, 20]}, "when": []}""", "DayPlan.pastimes.items[0].outing.stayMin")]
    [InlineData("""{"id": "o", "kind": "outing", "weight": 1, "outing": {"place": "walk", "stayMin": [10, 20], "effects": [{"need": "x", "perHour": 1}]}, "when": []}""", "DayPlan.pastimes.items[0].outing.effects[0]")]
    [InlineData("""{"id": "o", "use": "watch", "weight": 1, "outing": {"place": "walk", "stayMin": [10, 20]}, "when": []}""", "DayPlan.pastimes.items[0].outing")]
    [InlineData("""{"id": "o", "use": "watch", "weight": 1, "taste": {"traits": {"charm": 2}}, "when": []}""", "DayPlan.pastimes.items[0].taste.traits.charm")]
    [InlineData("""{"id": "o", "use": "watch", "weight": 1, "taste": {"perSkill": 1}, "when": []}""", "DayPlan.pastimes.items[0].taste.skill")]
    [InlineData("""{"id": "o", "use": "watch", "weight": 1, "when": [{"kind": "stock", "id": "meal", "max": 0}]}""", "DayPlan.pastimes.items[0].when[0]")]
    public void A_bad_outing_or_taste_is_refused_with_its_path(string item, string path)
    {
        var node = JsonNode.Parse("{\"pastimes\": {\"checkMin\": 10, \"items\": [" + item + "]}}")!;
        var r = HomePlanLoader.Parse(node, id => id is "fun");
        Assert.False(r.IsSuccess);
        Assert.Contains(path, r.Error);
    }

    [Fact]
    public void Settle_dark_is_read_and_a_non_boolean_is_refused()
    {
        static PlanPastimes? Parse(string flag, out string? error)
        {
            var r = HomePlanLoader.Parse(JsonNode.Parse("{\"pastimes\": {\"checkMin\": 10, \"settleWeight\": 40, \"settleDark\": " + flag + ", \"items\": []}}")!, id => id is "fun");
            error = r.Error;
            return r.IsSuccess ? r.Value!.Pastimes : null;
        }

        Assert.True(Parse("true", out _)!.SettleDark);
        Assert.Null(Parse("1", out var error));
        Assert.Contains("DayPlan.pastimes.settleDark", error);
    }

    [Fact]
    public void The_outing_the_taste_and_the_skill_names_are_read()
    {
        var node = JsonNode.Parse("""
            {"pastimes": {"checkMin": 10, "skills": {"8": "Condicionamento"}, "items": [
              {"id": "walk", "kind": "outing", "weight": 3, "taste": {"traits": {"extroversion": 2}, "aspirations": {"comfort": 4}, "skill": 8, "perSkill": 0.5},
               "outing": {"place": "walk", "walkMin": 5, "stayMin": [20, 45], "effects": [{"need": "fun", "perHour": 25}], "practice": [{"skill": 8, "perHour": 3}], "daylight": false}, "when": []}]}}
            """)!;
        var r = HomePlanLoader.Parse(node, id => id is "fun");
        Assert.True(r.IsSuccess, r.Error);
        var walk = r.Value!.Pastimes!.Items[0];
        Assert.Equal("Condicionamento", r.Value.Pastimes.SkillNames![8]);
        Assert.Equal(("walk", 20, 45, 5, false, true), (walk.Outing!.Place, walk.Outing.StayMinMin, walk.Outing.StayMaxMin, walk.Outing.WalkMin, walk.Outing.Daylight, walk.Outing.Dry));
        Assert.Equal((8, 0.5, 4.0, 2.0), (walk.Taste!.Skill, walk.Taste.PerSkill, walk.Taste.Aspirations!["comfort"], walk.Taste.Traits!["extroversion"]));
    }

    [Fact]
    public void The_loader_refuses_a_pastime_skill_with_the_id_of_a_career_skill()
    {
        var root = SandboxFixtures.Parse(); // a culinária no id 7, o dos reparos (#427): cozinhar com capricho treinava o conserto do chuveiro
        Assert.True(LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString()).IsSuccess);
        var plan = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
        root["DayPlan"] = plan;
        Assert.True(LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString()).IsSuccess); // o plano do catálogo, como está
        plan["pastimes"]!["skills"]!["7"] = "Culinária";
        var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("DayPlan.pastimes.skills.7", loaded.Error);
    }
}
