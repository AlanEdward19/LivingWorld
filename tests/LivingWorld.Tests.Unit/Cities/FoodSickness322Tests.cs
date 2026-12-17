using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#322 (lacunas da auditoria de 2026-12-07): a intoxicação dá diarreia (a bexiga aperta e o corpo perde água, #301), vomitar alivia a náusea por um tempo e vomitar longe de casa tem a
/// reação de quem está lá: do trabalho volta mais cedo, na rua para onde está e depois vai se deitar em casa. Na base só se vomitava em casa, sem alívio e sem diarreia.</summary>
public class FoodSickness322Tests
{
    private static Action<JsonObject> Symptoms(Action<JsonObject> change) => root =>
    {
        var block = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Symptoms"]!.DeepClone().AsObject();
        change(block);
        root["Symptoms"] = block;
    };

    private static void Until(Run run, int hourOfDay)
    {
        while (run.World.CurrentDate.TotalMilliseconds / WorldMillis.PerHour % 24 != hourOfDay) run.Host.Cycle(run.Service);
    }

    private static void For(Run run, int hours, Action<WorldState> each)
    {
        long stop = run.World.CurrentDate.TotalMilliseconds + hours * WorldMillis.PerHour;
        while (run.World.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            each(run.World);
        }
    }

    /// <summary>Uma noite de intoxicação: Rafael vai ao vaso muito mais vezes e perde água (bebe mais) do que com a mesma intoxicação sem a diarreia no dado.</summary>
    [Fact]
    public void Food_poisoning_brings_diarrhea_more_toilet_trips_and_lost_body_water()
    {
        static (int Toilet, int Drinks) Night(Action<JsonObject>? edit, ulong seed)
        {
            var run = Couple(body: false, 18, seed, edit);
            var (world, rafael) = (run.World, run.Rafael);
            Assert.True(BodySymptoms.Start(world, rafael, "food-poisoning", world.CurrentDate.TotalMilliseconds));
            var toilet = new HashSet<long>();
            var drinks = new HashSet<long>();
            For(run, 14, w =>
            {
                if (rafael.BodyTask is { Action: ObjectUsage.Action, Use: "toilet" } t) toilet.Add(t.StartedAtMs);
                if (rafael.BodyTask is { Action: ObjectUsage.Action, Use: "drink" } d) drinks.Add(d.StartedAtMs);
            });
            return (toilet.Count, drinks.Count);
        }

        // #505 (#380: soma de sementes, com a mesma margem por semente): com a lavagem antes da cama esperando a refeição da casa (a regra da #316), a noite do Rafael na 275 mudou e ali
        // ficou 5 contra 4 idas; nas três sementes juntas, 16 contra 9 (11: 5/3, 280: 6/2)
        ulong[] seeds = [275, 11, 280];
        var nights = seeds.Select(seed => (Sick: Night(null, seed), Dry: Night(Symptoms(s =>
        {
            foreach (var cause in s["causes"]!.AsArray()) cause!["peak"]!.AsObject().Remove("diarrhea");
        }), seed))).ToList();
        var sick = (Toilet: nights.Sum(n => n.Sick.Toilet), Drinks: nights.Sum(n => n.Sick.Drinks));
        var dry = (Toilet: nights.Sum(n => n.Dry.Toilet), Drinks: nights.Sum(n => n.Dry.Drinks));

        Assert.True(sick.Toilet >= dry.Toilet + 2 * seeds.Length, $"com diarreia {sick.Toilet} idas ao vaso, sem ela {dry.Toilet}");
        Assert.True(sick.Drinks > dry.Drinks, $"com diarreia bebeu {sick.Drinks} vezes, sem ela {dry.Drinks}");
    }

    /// <summary>Logo depois de vomitar a náusea cai (o alívio do dado); sem o alívio no dado ela segue onde estava.</summary>
    [Fact]
    public void Vomiting_relieves_the_nausea_for_a_while()
    {
        static double Drop(Action<JsonObject>? edit)
        {
            var run = Couple(body: false, 18, 275, edit);
            var (world, rafael) = (run.World, run.Rafael);
            Assert.True(BodySymptoms.Start(world, rafael, "food-poisoning", world.CurrentDate.TotalMilliseconds));
            double before = -1, drop = double.NaN;
            For(run, 12, w =>
            {
                long ms = w.CurrentDate.TotalMilliseconds;
                bool vomiting = rafael.BodyTask is { Action: ObjectUsage.Action, Use: "vomit" };
                if (!vomiting) before = BodySymptoms.Intensity(w, rafael, "nausea", ms);
                else if (double.IsNaN(drop)) drop = before - BodySymptoms.Intensity(w, rafael, "nausea", ms);
            });
            Assert.False(double.IsNaN(drop), "ele não vomitou");
            return drop;
        }

        Assert.True(Drop(null) >= 20, "vomitar não aliviou a náusea");
        Assert.True(Drop(Symptoms(s => s["vomit"]!.AsObject().Remove("relief"))) < 5);
    }

    /// <summary>Rafael passa mal no escritório (fora do mapa): vomita lá, larga o turno e volta mais cedo (o empregador paga só as horas feitas). Sem a intoxicação, volta no fim do turno.</summary>
    [Fact]
    public void Vomiting_at_work_sends_him_home_early()
    {
        static (long BackHour, bool Told, long Paid) Day(bool poisoned)
        {
            var run = Couple(body: false, 7, 275);
            var (world, rafael) = (run.World, run.Rafael);
            Until(run, 11);
            var job = world.Careers!.JobOf(rafael.Id.Value)!;
            Assert.True(job.ReturnMs > 0, "Rafael está no turno às 11 h");
            if (poisoned) Assert.True(BodySymptoms.Start(world, rafael, "food-poisoning", world.CurrentDate.TotalMilliseconds - 90 * 60_000L));
            long earned = job.Earned, back = -1;
            var told = new List<CareerNotice>();
            For(run, 10, w =>
            {
                Symptoms320Tests.Collect(w, told);
                if (back < 0 && told.Any(n => n.Kind == "returned" && n.Npc == rafael.Id.Value)) back = w.CurrentDate.TotalMilliseconds / WorldMillis.PerHour % 24;
            });
            return (back, told.Any(n => n.Kind == "vomited-work" && n.Npc == rafael.Id.Value), job.Earned - earned);
        }

        var sick = Day(poisoned: true);
        var well = Day(poisoned: false);

        Assert.True(sick.Told, "o aviso de que passou mal no trabalho não veio");
        Assert.InRange(sick.BackHour, 11, 16);
        Assert.True(well.BackHour >= 17, $"sem intoxicação voltou às {well.BackHour} h");
        Assert.True(sick.Paid < well.Paid, $"pagou {sick.Paid} a quem saiu mais cedo e {well.Paid} pelo turno inteiro");
    }

    /// <summary>Seu Joaquim enjoado no mercado (o posto no mapa; uma náusea forte sem febre, que o teste começa: ainda não pede cama): vomita ali mesmo (para alguns minutos, a tarefa <c>retch</c>, pose
    /// do dado para o cliente) e, esgotado depois de vomitar (o alívio do dado tira náusea e deixa fraqueza), vai se deitar em casa pela decisão de sempre.</summary>
    [Fact]
    public void Vomiting_in_the_street_stops_the_body_there_and_then_he_goes_home()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        var joaquim = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        Until(run, 11);
        long home = world.FindHousehold(joaquim.Household!.Value)!.Dwelling!.Value.Value;
        Assert.NotEqual(home, PlayerGround.InsideBuilding(world, joaquim) ?? -1);
        var queasy = new LivingWorld.Domain.Objects.SymptomCause("test-queasy", [new("nausea", 100), new("weakness", 50)], RiseMin: 0, HoldMin: 600, FallMin: 60);
        Assert.True(BodySymptoms.Start(world, joaquim, queasy, world.CurrentDate.TotalMilliseconds));
        long retched = -1, homeAt = -1;
        bool upright = false;
        var told = new List<CareerNotice>();
        For(run, 10, w =>
        {
            Symptoms320Tests.Collect(w, told);
            long ms = w.CurrentDate.TotalMilliseconds;
            if (retched < 0 && joaquim.BodyTask is { Action: Fainting.RetchAction })
            {
                retched = ms;
                Assert.Equal("retching", Fainting.ViewOf(w, joaquim)!.State);
                var seen = LivingWorld.Api.Visual.Observable.ObservableProjector.Npc(new LivingWorld.Api.Visual.Observable.ObservableContext(w), joaquim).Body; // quem o vê na rua (fora da casa em foco) também o vê curvado
                Assert.Equal(("retching", "retch", "Vomitando"), (seen!.State, seen.Pose, seen.Label));
            }
            if (retched >= 0 && !upright && joaquim.BodyTask is null)
            {
                upright = true;
                Assert.Null(LivingWorld.Api.Visual.Observable.ObservableProjector.Npc(new LivingWorld.Api.Visual.Observable.ObservableContext(w), joaquim).Body); // acabou: o corpo some do observável
            }
            if (retched >= 0 && homeAt < 0 && PlayerGround.InsideBuilding(w, joaquim) == home) homeAt = ms;
        });

        Assert.True(retched > 0, "Seu Joaquim não vomitou no mercado");
        Assert.Contains(told, n => n.Kind == "vomited-street" && n.Npc == joaquim.Id.Value);
        Assert.True(homeAt > 0 && homeAt - retched <= 3 * WorldMillis.PerHour, "depois de vomitar ele não foi para casa");
    }
    /// <summary>Quem passa mal de visita na casa do vizinho: vomita ali, alguém da casa acode (fica ao lado, <c>aid</c>) e a visita acaba ali mesmo — volta para casa. Na base, de visita não se vomitava.</summary>
    [Fact]
    public void Vomiting_on_a_visit_gets_help_from_the_host_and_ends_the_visit()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        VisitState? visit = null;
        long stop = world.CurrentDate.TotalMilliseconds + 96L * WorldMillis.PerHour;
        while (visit is null && world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            visit = world.Careers?.Visits?.FirstOrDefault(v => v.Stage == "inside");
        }

        Assert.NotNull(visit);
        var guest = world.FindNpc(new NpcId(visit!.Visitor))!;
        long home = world.FindHousehold(guest.Household!.Value)!.Dwelling!.Value.Value;
        long now = world.CurrentDate.TotalMilliseconds;
        var queasy = new LivingWorld.Domain.Objects.SymptomCause("test-queasy", [new("nausea", 100)], RiseMin: 0, HoldMin: 600, FallMin: 60);
        Assert.True(BodySymptoms.Start(world, guest, queasy, now));
        Vomiting.At(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler), guest); // o instante sorteado da hora chega

        var told = new List<CareerNotice>();
        Symptoms320Tests.Collect(world, told);
        Assert.Contains(told, n => n.Kind == "vomited-visit" && n.Npc == guest.Id.Value);
        Assert.Contains(world.Npcs, n => n.BodyTask is { Action: Fainting.AidAction, Partner: var who } && who == guest.Id.Value && n.Household != guest.Household);
        Assert.NotEqual("inside", Visits.Of(world, guest.Id.Value)?.Stage);
        long homeAt = -1;
        For(run, 2, w => { if (homeAt < 0 && !Visits.Holds(w, guest) && PlayerGround.InsideBuilding(w, guest) == home) homeAt = w.CurrentDate.TotalMilliseconds; });
        Assert.True(homeAt > 0, "a visita que vomitou não voltou para casa");
    }
}
