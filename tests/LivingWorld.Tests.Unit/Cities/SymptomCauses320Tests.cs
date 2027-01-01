using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#320 (lacunas da auditoria de 2026-12-07): calor, esforço e susto como causas de sintoma em dado, e o "chama ajuda" (quem está perto acode quem está muito mal ou desmaiou, o vizinho em
/// visita também, e liga para o posto quando é grave). Na base nenhuma dessas causas existia e só o morador acordado e sem visita acudia o desmaio.</summary>
public class SymptomCauses320Tests
{
    private static JsonObject CatalogSymptoms() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Symptoms"]!.DeepClone().AsObject();

    /// <summary>O bloco do catálogo com uma mudança (o controle tira uma causa; o teste do susto o torna certo).</summary>
    private static Action<JsonObject> Symptoms(Action<JsonObject> change) => root =>
    {
        var block = CatalogSymptoms();
        change(block);
        root["Symptoms"] = block;
    };

    private static int Episodes(Run run, string cause, int days, Action<WorldState>? each = null)
    {
        var seen = new HashSet<(long, long)>();
        Live(run, days, w =>
        {
            each?.Invoke(w);
            foreach (var n in w.Npcs)
                if (n.Symptoms is { } s)
                    foreach (var e in s.Episodes)
                        if (e.Cause == cause) seen.Add((n.Id.Value, e.StartMs));
        });
        return seen.Count;
    }

    /// <summary>Um verão de 33 °C de média: dentro de casa sem ventilação e no esforço a exaustão pelo calor aparece (fraqueza, tontura, coração acelerado) e pesa no corpo; no tempo do sandbox
    /// (até ~23 °C) ela nunca aparece.</summary>
    [Fact]
    public void A_hot_summer_brings_heat_exhaustion_and_the_mild_weather_does_not()
    {
        static void Hot(JsonObject root)
        {
            var weather = root["Climate"]!["Weather"]!.AsObject();
            weather["MeanTempC"] = new JsonArray([.. Enumerable.Range(0, 12).Select(_ => (JsonNode?)JsonValue.Create(33.0))]);
            weather["DiurnalRangeC"] = new JsonArray([.. Enumerable.Range(0, 12).Select(_ => (JsonNode?)JsonValue.Create(10.0))]);
        }

        double weakest = 0;
        var hot = Couple(body: false, 7, 275, Hot);
        int inHeat = Episodes(hot, "heat", 3, w =>
        {
            foreach (var n in w.Npcs)
                if (n.Symptoms?.Episodes.Any(e => e.Cause == "heat") == true) weakest = Math.Max(weakest, BodySymptoms.Intensity(w, n, "weakness", w.CurrentDate.TotalMilliseconds));
        });
        int mild = Episodes(Couple(body: false, 7, 275), "heat", 3);

        Assert.True(inHeat >= 2, $"no verão de 33 °C só {inHeat} episódios de calor em 3 dias");
        Assert.True(weakest >= 25, $"o calor não pesou no corpo (fraqueza {weakest:F0})");
        Assert.Equal(0, mild);
    }

    /// <summary>Marina num turno de 6 h sem nenhuma pausa: depois de 5 h de trabalho sem parar o corpo dói e enfraquece (o episódio <c>exertion</c>), e ela rende menos. Com as pausas do cargo
    /// (o recreio, o almoço), o mesmo turno não cansa assim.</summary>
    [Fact]
    public void Working_hours_without_a_break_hurts_and_the_breaks_of_the_job_do_not()
    {
        static void NoBreaks(JsonObject root)
        {
            var careers = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "careers.json")))!["Careers"]!["careers"]!.AsArray();
            var ensino = careers.First(c => c!["id"]!.ToString() == "ensino")!.DeepClone();
            foreach (var level in ensino["levels"]!.AsArray()) level!.AsObject().Remove("breaks");
            root["Careers"] = new JsonObject { ["careers"] = new JsonArray(ensino) };
        }

        var tired = Couple(body: false, 6, 275, NoBreaks);
        int without = Episodes(tired, "exertion", 1);
        int with = Episodes(Couple(body: false, 6, 275), "exertion", 1);

        Assert.True(without >= 1, "seis horas de aula sem pausa não cansaram o corpo");
        Assert.Contains(tired.World.Careers!.Notices, n => n.Kind == "returned" && n.Npc == tired.Marina.Id.Value);
        Assert.Equal(0, with);
    }

    /// <summary>Quem está em casa e vê Rafael desmaiar leva um susto (coração acelerado, tontura); sem o bloco do susto no dado, nada.</summary>
    [Fact]
    public void Seeing_someone_faint_frightens_whoever_is_there()
    {
        static bool Frightened(Action<JsonObject> edit)
        {
            var run = Couple(body: false, 18, 275, edit);
            var (world, rafael, marina) = (run.World, run.Rafael, run.Marina);
            BodySymptoms.Start(world, rafael, new SymptomCause("test-dizzy", [new SymptomPeak("dizziness", 90)], RiseMin: 0, HoldMin: 600), world.CurrentDate.TotalMilliseconds);
            bool fell = false, scared = false;
            Live(run, 1, w =>
            {
                fell |= Fainting.Down(rafael);
                scared |= marina.Symptoms?.Episodes.Any(e => e.Cause == "fright") == true && BodySymptoms.Intensity(w, marina, "palpitation", w.CurrentDate.TotalMilliseconds) > 0;
            });
            Assert.True(fell);
            return scared;
        }

        Assert.True(Frightened(Symptoms(s => { s["fright"]!["chance"] = 1.0; s["fright"]!["stabilityWeight"] = 0.0; })));
        Assert.False(Frightened(Symptoms(s => s.Remove("fright"))));
    }

    /// <summary>Rafael dormindo: um estrondo ao lado da cama o acorda assustado; um barulho mais baixo que também o acorde não assusta (a linha <c>noiseDb</c>).</summary>
    [Fact]
    public void A_loud_bang_that_wakes_him_frightens_him_and_a_softer_noise_does_not()
    {
        static (bool Woke, bool Scared) Bang(double db)
        {
            var run = Couple(body: false, 23, 275, Symptoms(s => { s["fright"]!["chance"] = 1.0; s["fright"]!["stabilityWeight"] = 0.0; }));
            var (world, rafael) = (run.World, run.Rafael);
            long stop = world.CurrentDate.TotalMilliseconds + 3 * WorldMillis.PerHour;
            while (world.CurrentDate.TotalMilliseconds < stop) run.Host.Cycle(run.Service);
            Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Sleep, rafael.CurrentAction);
            var inside = rafael.Interior!;
            var home = world.FindBuilding(inside.Building)!;
            var nz = Rhythm.Rules(world)!.Noise!;
            Noise.Emit(world, new TickContext(world, world.Rng, world.Scheduler), home, inside.Floor.Value, inside.LocalCell.X, inside.LocalCell.Y, db, -1, world.CurrentDate.TotalMilliseconds, nz);
            return (rafael.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep, rafael.Symptoms?.Episodes.Any(e => e.Cause == "fright") == true);
        }

        Assert.Equal((true, true), Bang(95));
        Assert.False(Bang(56).Scared); // acordar ou não com ele é do sono; o susto, não

    }

    /// <summary>Rafael com intoxicação alimentar em casa (náusea 85): Marina, em casa e bem, vai ver como ele está (fica ao lado, <c>aid</c>) sem que ele precise desmaiar. Sem o bloco <c>help</c>, ninguém vem.</summary>
    [Fact]
    public void Someone_very_unwell_gets_a_visit_from_whoever_is_home()
    {
        static bool Checked(Action<JsonObject>? edit)
        {
            var run = Couple(body: false, 18, 275, edit);
            var (world, rafael, marina) = (run.World, run.Rafael, run.Marina);
            Assert.True(BodySymptoms.Start(world, rafael, "food-poisoning", world.CurrentDate.TotalMilliseconds - 2 * WorldMillis.PerHour));
            bool came = false;
            var told = new List<CareerNotice>();
            long stop = world.CurrentDate.TotalMilliseconds + 6 * WorldMillis.PerHour;
            while (world.CurrentDate.TotalMilliseconds < stop)
            {
                run.Host.Cycle(run.Service);
                Symptoms320Tests.Collect(world, told);
                came |= marina.BodyTask is { Action: Fainting.AidAction, Partner: var who } && who == rafael.Id.Value && !Fainting.Down(rafael);
            }

            return came && told.Any(n => n.Kind == "help-checked" && n.Npc == rafael.Id.Value);
        }

        Assert.True(Checked(null), "Marina não foi ver Rafael passando mal");
        Assert.False(Checked(Symptoms(s => s.Remove("help"))));
    }

    /// <summary>O mesmo vale para o corpo do jogador: Marina conduzida com intoxicação, Rafael vem ver como ela está.</summary>
    [Fact]
    public void The_players_body_is_helped_by_the_same_rule()
    {
        var run = Couple(body: true, 18, 275);
        var (world, rafael, marina) = (run.World, run.Rafael, run.Marina);
        Assert.True(BodySymptoms.Start(world, marina, "food-poisoning", world.CurrentDate.TotalMilliseconds - 2 * WorldMillis.PerHour));
        bool came = false;
        long stop = world.CurrentDate.TotalMilliseconds + 6 * WorldMillis.PerHour;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            came |= rafael.BodyTask is { Action: Fainting.AidAction, Partner: var who } && who == marina.Id.Value;
        }

        Assert.True(came, "Rafael não foi ver Marina (o corpo do jogador) passando mal");
    }

    /// <summary>Quem desmaia em casa com o vizinho de visita: o vizinho acode (na base a visita não acudia), liga para o posto e o doente vai à consulta (sem doença: examinado e orientado).
    /// #336: o teste esperava o desmaio sorteado de Rafael (a noite de intoxicação, semente 275) cair justo na visita de Marcos; a conversa entre quem está na mesma casa mudou a manhã do mundo
    /// e a visita veio em outra hora. O que se mede é quem acode, não o encontro: na primeira visita em que o morador está em casa, ele fica tonto (o episódio do dado) e o instante sorteado chega.</summary>
    [Fact]
    public void The_visiting_neighbour_helps_the_fainted_body_and_calls_the_health_post()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        VisitState? visit = null;
        long stop = world.CurrentDate.TotalMilliseconds + 96L * WorldMillis.PerHour;
        while (visit is null && world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            if (world.CurrentDate.TotalHours % world.Calendar.HoursPerDay is < 7 or >= 17) continue; // a consulta desta ligação pede o posto ainda aberto (7h às 19h, com a ida e a consulta)
            visit = world.Careers?.Visits?.FirstOrDefault(v => v.Stage == "inside" && world.FindNpc(new NpcId(v.Host)) is { } h && LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, h) == v.Building);
        }

        Assert.NotNull(visit);
        var resident = world.FindNpc(new NpcId(visit!.Host))!; // quem recebeu é quem passa mal
        long now = world.CurrentDate.TotalMilliseconds;
        var dizzy = new SymptomCause("test-dizzy", [new("dizziness", 100), new("weakness", 100)], RiseMin: 0, HoldMin: 600, FallMin: 60);
        Assert.True(BodySymptoms.Start(world, resident, dizzy, now));
        Fainting.At(world, new TickContext(world, world.Rng, world.Scheduler), resident); // o instante sorteado da hora chega
        var told = new List<CareerNotice>();
        var helpers = new HashSet<long>();
        bool atDoctor = false;
        void Watch(WorldState w)
        {
            Symptoms320Tests.Collect(w, told);
            foreach (var n in w.Npcs)
                if (n.BodyTask is { Action: Fainting.AidAction, Partner: var who } && who == resident.Id.Value && Fainting.Down(resident)) helpers.Add(n.Id.Value);
            atDoctor |= w.Illness?.ErrandOf(resident.Id.Value) is { Kind: Illness.ErrandDoctor };
        }

        Watch(world);
        Live(run, 1, Watch);

        Assert.Contains(told, n => n.Kind == "fainted" && n.Npc == resident.Id.Value);
        Assert.Contains(helpers, id => world.FindNpc(new NpcId(id))!.Household != resident.Household); // a visita acudiu
        Assert.Contains(told, n => n.Kind == "help-called" && n.Npc == resident.Id.Value);
        Assert.True(atDoctor, "a ligação ao posto não levou o morador à consulta");
    }

    [Theory]
    [InlineData("""{"cause": "nao-existe", "restAboveC": 35, "exertAboveC": 30, "spanC": 6, "perHour": 0.3}""", "heat", "Symptoms.heat.cause")]
    [InlineData("""{"cause": "heat", "restAboveC": 30, "exertAboveC": 35, "spanC": 6, "perHour": 0.3}""", "heat", "Symptoms.heat.exertAboveC")]
    [InlineData("""{"cause": "exertion", "afterHours": {"Voar": 3}}""", "effort", "Symptoms.effort.afterHours.Voar")]
    [InlineData("""{"cause": "fright", "chance": 2, "noiseDb": 60}""", "fright", "Symptoms.fright.chance")]
    [InlineData("""{"unwellAbove": 70, "checkMin": 10, "everyH": 4, "callAbove": 50}""", "help", "Symptoms.help.callAbove")]
    public void A_bad_trigger_block_is_refused_with_its_path(string json, string key, string field)
    {
        var block = CatalogSymptoms();
        block[key] = JsonNode.Parse(json);
        var r = SymptomLoader.Parse(block, id => id is "thirst" or "hunger" or "sleep" or "bladder");
        Assert.False(r.IsSuccess);
        Assert.Contains(field, r.Error);
    }
}
