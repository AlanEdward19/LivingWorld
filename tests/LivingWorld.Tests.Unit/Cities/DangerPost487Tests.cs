using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#487: quem trabalha perto de alguém em perigo (saúde no limite, caído no posto) não vai e volta do posto até ser demitido.</summary>
public class DangerPost487Tests(ITestOutputHelper output)
{
    private const long Hour = WorldMillis.PerHour;
    private const long DayMs = 24L * Hour;

    internal sealed record Worker(string Name, int Fired, int Absences, int Returns, int MaxReturnsPerDay, double OffPostHours);

    internal sealed record Sixty(List<Worker> Workers, double EndangeredDay, double DiedDay, int MinHealth, int Checked, int Called);

    /// <summary>Anda o sandbox (o casal com a Marina empregada) por <paramref name="days"/> dias e mede, de quem tem cargo no local: demissões, faltas, as voltas ao posto dentro do turno (sair e voltar),
    /// o pior dia em voltas e as horas longe do posto (fora do local do empregador, fora do chamado) dentro do turno depois da primeira chegada; e, do Seu Tomás, quando entrou em perigo, quando morreu e a pior saúde.</summary>
    internal static Sixty Measure(ulong seed, int days, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var world = run.World;
        var workers = world.AliveNpcIndex.Alive.Where(n => CareerWork.OnSiteOf(world, n) is not null).OrderBy(n => n.Id.Value).ToList();
        var tomas = world.Npcs.Single(n => n.Name == "Seu Tomás");
        var fired = new Dictionary<long, int>();
        var absences = new Dictionary<long, int>();
        var lastAbs = new Dictionary<long, int>();
        var returns = new Dictionary<long, int>();
        var perDay = new Dictionary<(long, long), int>();
        var off = new Dictionary<long, double>();
        var wasOn = new Dictionary<long, bool>();
        var arrivedDay = new Dictionary<long, long>();
        var hadJob = workers.ToDictionary(n => n.Id.Value, _ => true);
        long last = world.CurrentDate.TotalMilliseconds;
        double endangered = -1, died = -1;
        int minHealth = 100, checkedBy = 0, called = 0;
        long lastHelped = 0, lastCall = 0;
        Live(run, days, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            long dt = now - last;
            last = now;
            if (tomas.IsAlive) minHealth = Math.Min(minHealth, tomas.Health);
            if (endangered < 0 && tomas.IsAlive && tomas.Health <= AliveNpcIndex.EndangeredHealth) endangered = now / (double)DayMs;
            if (died < 0 && !tomas.IsAlive) died = now / (double)DayMs;
            if (tomas.Symptoms is { } sy)
            {
                if (sy.HelpedMs > 0 && sy.HelpedMs != lastHelped) checkedBy++;
                if (sy.CallMs > 0 && sy.CallMs != lastCall) called++;
                lastHelped = sy.HelpedMs;
                lastCall = sy.CallMs;
            }

            foreach (var n in workers)
            {
                long id = n.Id.Value;
                var job = w.Careers?.JobOf(id);
                if (job is null)
                {
                    if (hadJob[id]) { fired[id] = fired.GetValueOrDefault(id) + 1; hadJob[id] = false; }
                    continue;
                }

                if (job.Absences > lastAbs.GetValueOrDefault(id)) absences[id] = absences.GetValueOrDefault(id) + 1;
                lastAbs[id] = job.Absences;
                if (!n.IsAlive || !CareerWork.OnShiftAt(w, n, now)) { wasOn[id] = false; continue; }
                var employer = w.FindWorkplace(new WorkplaceId(job.Employer));
                bool on = employer is not null && n.CurrentLocation == employer.Location || HomeRepair.OnCall(w, n); // no posto (trabalhando ou acudindo ao lado) ou no chamado do ofício
                long day = now / DayMs;
                bool arrived = arrivedDay.GetValueOrDefault(id, -1) == day;
                if (!arrived && on) arrivedDay[id] = day; // a primeira chegada do dia
                else if (arrived && on && !wasOn.GetValueOrDefault(id))
                {
                    returns[id] = returns.GetValueOrDefault(id) + 1; // saiu do posto e voltou dentro do turno
                    perDay[(id, day)] = perDay.GetValueOrDefault((id, day)) + 1;
                }

                if (!on && arrived) off[id] = off.GetValueOrDefault(id) + dt / (double)Hour;
                wasOn[id] = on;
            }
        });
        var list = workers.Select(n => new Worker(n.Name, fired.GetValueOrDefault(n.Id.Value), absences.GetValueOrDefault(n.Id.Value), returns.GetValueOrDefault(n.Id.Value),
            perDay.Where(kv => kv.Key.Item1 == n.Id.Value).Select(kv => kv.Value).DefaultIfEmpty(0).Max(), off.GetValueOrDefault(n.Id.Value))).ToList();
        return new Sixty(list, endangered, died, minHealth, checkedBy, called);
    }

    private static string Show(Sixty s) => string.Create(CultureInfo.InvariantCulture,
        $"Tomás perigo d{s.EndangeredDay:F1} morte d{s.DiedDay:F1} saúde mín {s.MinHealth} visto {s.Checked} ligação {s.Called} | ")
        + string.Join("; ", s.Workers.Select(w => string.Create(CultureInfo.InvariantCulture, $"{w.Name}: dem {w.Fired} faltas {w.Absences} voltas {w.Returns} (máx/dia {w.MaxReturnsPerDay}) fora {w.OffPostHours:F1} h")));

    /// <summary>A medida da issue (sem asserção): 60 dias × 8 sementes. Só roda com <c>LW_487_MEASURE=1</c> (saída em <c>LW_487_OUT</c>).</summary>
    [Fact]
    [Trait("Category", "Perf")]
    public void Measure_sixty_days_eight_seeds()
    {
        if (Environment.GetEnvironmentVariable("LW_487_MEASURE") != "1") return;
        var lines = new List<string>();
        foreach (ulong seed in (Environment.GetEnvironmentVariable("LW_487_SEEDS") ?? "275,11,280,42,7,5,99,123").Split(',').Select(ulong.Parse))
            lines.Add($"semente {seed}: {Show(Measure(seed, 60))}");
        var text = string.Join('\n', lines) + '\n';
        if (Environment.GetEnvironmentVariable("LW_487_OUT") is { Length: > 0 } path) File.WriteAllText(path, text);
        output.WriteLine(text);
    }

    /// <summary>O controle: o sandbox sem o socorro no dado (<c>Symptoms.help</c>, #320): quem vê alguém em perigo foge dele, como antes.</summary>
    internal static void WithoutHelp(JsonObject root)
    {
        var block = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Symptoms"]!.DeepClone().AsObject();
        block.Remove("help");
        root["Symptoms"] = block;
    }

    private sealed record Shop(int MaxTripsPerDay, int Trips, bool Employed, int Bad, int Absences, int Checked, bool Called);

    /// <summary>O Seu Tomás no limite (saúde 1, segurada a cada passo) por <paramref name="days"/> dias, trabalhando na loja; mede as idas do Paulo do posto para casa dentro do turno (a pior por dia e
    /// o total), se ele segue empregado, os turnos ruins e as faltas, e quantas vezes alguém veio ver o Seu Tomás e se ligou para o posto de saúde.</summary>
    private static Shop Endangered(ulong seed, int days, Action<JsonObject>? edit = null, bool everyoneFlees = false)
    {
        var run = Couple(body: false, 7, seed, edit);
        var world = run.World;
        if (everyoneFlees) world.NeedsRules = world.NeedsRules with { DyingInSight = LivingWorld.Domain.Behavior.DyingInSightRules.Legacy }; // a fuga de antes da #1214
        var paulo = world.Npcs.Single(n => n.Name == "Paulo");
        var tomas = world.Npcs.Single(n => n.Name == "Seu Tomás");
        var home = world.FindHousehold(paulo.Household!.Value)!;
        var post = world.FindWorkplace(new WorkplaceId(world.Careers!.JobOf(paulo.Id.Value)!.Employer))!.Location;
        var trips = new Dictionary<long, int>();
        bool atPost = false, called = false;
        long helped = 0;
        int checks = 0;
        Live(run, days, w =>
        {
            if (tomas.IsAlive && tomas.Health > AliveNpcIndex.EndangeredHealth) tomas.SetHealth(AliveNpcIndex.EndangeredHealth);
            if (tomas.Symptoms is { HelpedMs: > 0 } sy && sy.HelpedMs != helped) { checks++; helped = sy.HelpedMs; }
            called |= tomas.Symptoms is { CallMs: > 0 } || w.Careers!.Notices.Any(n => n.Kind == "help-called" && n.Npc == tomas.Id.Value);
            long now = w.CurrentDate.TotalMilliseconds;
            if (!CareerWork.OnShiftAt(w, paulo, now)) { atPost = false; return; }
            if (paulo.CurrentLocation == post) atPost = true;
            else if (atPost && home.Location == paulo.CurrentLocation)
            {
                trips[now / DayMs] = trips.GetValueOrDefault(now / DayMs) + 1; // do posto para casa dentro do turno
                atPost = false;
            }
        });
        var job = world.Careers!.JobOf(paulo.Id.Value);
        return new Shop(trips.Values.DefaultIfEmpty(0).Max(), trips.Values.Sum(), job is not null, job?.Bad ?? -1, job?.Absences ?? -1, checks, called);
    }

    [Fact]
    public void A_colleague_in_danger_at_the_post_for_three_days_is_aided_not_fled_and_the_worker_keeps_his_job()
    {
        var with = Endangered(275, 3);
        var control = Endangered(275, 3, WithoutHelp, everyoneFlees: true);
        var alone = Endangered(275, 3, WithoutHelp);
        output.WriteLine($"com o socorro: {with} | sem: {alone} | sem, com a fuga de antes: {control}");
        Assert.True(control.MaxTripsPerDay > 3, $"o controle reproduz o vaivém casa ↔ posto ({control})");
        Assert.True(with.MaxTripsPerDay <= 1, $"no máximo uma ida para casa por dia dentro do turno ({with})");
        Assert.True(with.Employed && with.Absences == 0 && with.Bad == 0, $"segue empregado, sem falta nem turno ruim ({with})");
        Assert.True(with.Checked >= 3 && with.Called, $"quem está na loja vem ver o Seu Tomás e liga para o posto de saúde ({with})");
        Assert.True(alone.MaxTripsPerDay <= 1 && alone.Employed, $"#1214: sem o socorro no dado o colega também não foge do posto ({alone})");
        Assert.Equal(0, control.Checked); // sem o socorro no dado ninguém vem ver
    }
}
