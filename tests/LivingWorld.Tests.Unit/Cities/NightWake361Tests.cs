using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Objects;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#361: quem acorda de madrugada antes da hora dele (no escuro, vai dormitar ou voltar à cama) não começa o dia: sem café da manhã e sem trocar de roupa; só o lanche ou o copo d'água, e só se a fome ou a sede
/// apertam (a linha do dado, <c>DayPlan.wake.night</c>). Controle: sem o bloco, a madrugada vira café da manhã (a refeição das 03:55, o "café" das 05:10 de pijama e de volta à cama).</summary>
public class NightWake361Tests(ITestOutputHelper output)
{
    /// <summary>O controle: o plano do dia sem o bloco <c>wake.night</c>.</summary>
    internal static void NoNight(JsonObject root)
    {
        var plan = root["DayPlan"]?.DeepClone() ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
        plan["wake"]!.AsObject().Remove("night");
        root["DayPlan"] = plan;
    }

    /// <summary>Madrugada pela conta do livro, sem ler a regra: de pé em casa, no escuro, já deitou esta noite e o acordar esperado depois desse deitar (ou a saída do turno menos o preparo) ainda não chegou.</summary>
    private static bool BeforeOwnWake(LivingWorld.Simulation.Core.WorldState w, Npc n, long now)
    {
        if (n.CurrentAction == ActionType.Sleep || !CriticalNeeds.AtHomeNow(w, n) || !HomeTending.IsDarkAt(w, now)) return false;
        if (w.Careers?.RhythmOf(n.Id.Value) is not { SleptMs: > 0 } pr || pr.SleptMs > now) return false;
        long wake = Rhythm.WakeTargetMs(w, n, pr.SleptMs);
        if (wake != Rhythm.WakeTargetMs(w, n, now)) return false;
        if (HomePlan.NextCommitment(w, n, now) is { } shift) wake = Math.Min(wake, shift.Leave - 60 * 60_000L);
        return wake > now;
    }

    internal sealed record Night(int FullMeals, int Snacks, int SnacksAboveLine, int Breakfasts, int Together, int Meals);

    /// <summary>14 dias do casal: as refeições (o uso que come com mais de 5 min) e os lanches começados na madrugada (<see cref="BeforeOwnWake"/>), os lanches com a fome acima da linha da madrugada, os cafés da manhã
    /// cumpridos antes da hora e as refeições dos dois em casa que começaram juntas (≤30 min, como o <c>Playtest17Tests</c>).</summary>
    internal static Night Measure(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var catalog = run.World.ObjectCatalog!;
        var seen = new HashSet<(long, long)>();
        var meals = new HashSet<(string, long)>();
        int full = 0, snacks = 0, above = 0, breakfasts = 0, together = 0, counted = 0;
        long awayM = long.MinValue, awayR = long.MinValue;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (!CriticalNeeds.AtHomeNow(w, run.Marina)) awayM = now;
            if (!CriticalNeeds.AtHomeNow(w, run.Rafael)) awayR = now;
            foreach (var n in new[] { run.Marina, run.Rafael })
            {
                if (n.BodyTask is not { Action: ObjectUsage.Action, Doing: true, Use: { } use } t || !seen.Add((n.Id.Value, t.StartedAtMs))) continue;
                var def = catalog.Objects.SelectMany(o => o.Uses ?? []).FirstOrDefault(u => u.Id == use);
                if (def is null || !def.Effects.Any(e => e.Need == "hunger" && e.PerHour > 0) || !BeforeOwnWake(w, n, t.StartedAtMs)) continue;
                if (def.DurationMin > 5) full++;
                else { snacks++; if ((HomeLife.Value(w, n, "hunger", now) ?? 100) >= 35 + 5) above++; } // o lanche sobe a fome enquanto come: a folga de 5 pontos é o que ele já comeu na olhada
            }

            long day = now / (24L * 3_600_000);
            foreach (var h in new[] { "breakfast", "lunch", "dinner" })
            {
                if (meals.Contains((h, day))) continue;
                var a = w.Careers!.HabitDoneOf(run.Marina.Id.Value, h);
                var b = w.Careers.HabitDoneOf(run.Rafael.Id.Value, h);
                if (a is not { } x || b is not { } y || x.Day != day || y.Day != day) continue;
                meals.Add((h, day));
                if (h == "breakfast") foreach (var at in new[] { x.AtMs, y.AtMs }) if (at % (24L * 3_600_000) < 5 * 3_600_000L) breakfasts++;
                if (Math.Max(awayM, awayR) >= Math.Min(x.AtMs, y.AtMs) - 90 * 60_000L) continue;
                counted++;
                if (Math.Abs(x.AtMs - y.AtMs) <= 30 * 60_000L) together++;
            }
        });
        return new Night(full, snacks, above, breakfasts, together, counted);
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Who_wakes_before_the_own_hour_in_the_dark_has_no_breakfast_only_a_snack_when_hunger_presses()
    {
        int controlFull = 0;
        foreach (ulong seed in new ulong[] { 275, 11, 280 })
        {
            // #369 (AD-315): sem o carinho na hora de deitar, que muda o despertar de cada semente (com ele, o controle não mostra a refeição da madrugada); a medida é a madrugada
            // #289 (AD-320): e no dado de antes de #289 nos dois braços: o que acordava antes da hora na madrugada era a campainha da visita das 05:30, que o costume novo tirou (no mundo de
            // hoje a regra também vale, abaixo)
            // #1234: e sem a pia nova do vizinho: com ela o Rafael, na semente 11, levanta de madrugada e completa a fome (43 de 80, `bedtime.topUp`) antes de voltar à cama. É a ceia de sempre, que esta conta não
            // distingue do lanche da madrugada, e já acontecia antes da #1234 em outra semente (a 15)
            var today = Measure(seed, r => { BedCuddle369Tests.WithoutBedtime(r); SandboxFixtures.WithoutEssentials1234(r); });
            Assert.Equal(0, today.FullMeals);
            Assert.Equal(0, today.SnacksAboveLine);
            var rule = Measure(seed, r => { BedCuddle369Tests.WithoutBedtime(r); SmallRealisms289Tests.Before(r); });
            var control = Measure(seed, r => { BedCuddle369Tests.WithoutBedtime(r); SmallRealisms289Tests.Before(r); NoNight(r); });
            output.WriteLine($"{seed}: hoje {today} | regra {rule} | controle {control}");
            controlFull += control.FullMeals;
            Assert.Equal(0, rule.FullMeals); // na madrugada, antes da hora dela, ninguém faz a refeição
            Assert.Equal(0, rule.SnacksAboveLine); // o lanche da madrugada só com a fome abaixo da linha do dado
            Assert.True(rule.Together * 100 >= rule.Meals * 85, $"as refeições juntas: {rule.Together} de {rule.Meals} com a regra, {control.Together} de {control.Meals} sem"); // a régua do Playtest17: 85% começam juntas
        }

        output.WriteLine($"controle por agenda: {controlFull} refeições de madrugada"); // o controle é por construção, abaixo: a agenda de cada semente decide se alguém acorda com fome de madrugada
    }

    /// <summary>O achado, por construção: a Marina dorme às 3 h, no escuro e antes da hora dela; acorda (parada) com a fome a 30, abaixo da linha da madrugada, e o casal segue a vida
    /// meia hora: o primeiro uso que come que ela começa (a duração dele em minutos; 0 se nenhum). Não depende de a agenda da semente trazer a fome de madrugada.</summary>
    private static int FirstNightEat(Action<JsonObject> edit)
    {
        var run = Couple(body: false, 7, 275, r => { BedCuddle369Tests.WithoutBedtime(r); edit(r); });
        var world = run.World;
        var marina = run.Marina;
        long Hour() => world.CurrentDate.TotalMilliseconds / 3_600_000L % world.Calendar.HoursPerDay;
        for (int i = 0; i < 4000 && !(marina.CurrentAction == ActionType.Sleep && Hour() == 3); i++) run.Host.Cycle(run.Service);
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.Equal(ActionType.Sleep, marina.CurrentAction);
        marina.SetCurrentActionAtMs(ActionType.Idle, now);
        marina.SetBuiltinNeedAtMs("hunger", 30, now);
        Assert.True(BeforeOwnWake(world, marina, now), "a madrugada dela");
        var catalog = world.ObjectCatalog!;
        for (long end = now + 30 * 60_000L; world.CurrentDate.TotalMilliseconds < end;)
        {
            run.Host.Cycle(run.Service);
            if (marina.BodyTask is { Action: ObjectUsage.Action, Use: { } use } && catalog.Objects.SelectMany(o => o.Uses ?? []).FirstOrDefault(u => u.Id == use) is { } def
                && def.Effects.Any(e => e.Need == "hunger" && e.PerHour > 0)) return def.DurationMin;
        }

        return 0;
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Control_by_construction_without_the_night_block_who_wakes_hungry_before_the_own_hour_has_a_full_meal()
    {
        int rule = FirstNightEat(_ => { }), control = FirstNightEat(NoNight);
        Assert.InRange(rule, 1, 5); // com o bloco, o lanche
        Assert.True(control > 5, $"sem o bloco, a madrugada vira refeição: {control} min (com o bloco {rule} min)");
    }

    /// <summary>O controle da TV a dois: o convite sem <c>joins</c> (quem descansa no sofá numa sessão própria não é chamado).</summary>
    private static void NoSofaJoin(JsonObject root)
    {
        var social = root["Social"]?.DeepClone() ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.DeepClone();
        foreach (var i in social["interactions"]!.AsArray().Where(i => i!["id"]!.ToString() == "tv-together")) i!["joint"]!.AsObject().Remove("joins");
        root["Social"] = social;
    }

    /// <summary>As sessões de TV a dois (o uso conjunto começado) e as horas em que os dois estão em casa e acordados, um vendo TV sozinho e o outro descansando sozinho no sofá (amostras de 10 min).</summary>
    private static (int Together, int SideBySide) Sofa(ulong seed, Action<JsonObject>? edit)
    {
        var run = Couple(body: false, 7, seed, edit);
        var seen = new HashSet<(long, long)>();
        int together = 0, side = 0;
        long last = -1;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (run.Marina.BodyTask is { Use: "together-left" or "together-right", Doing: true } t && seen.Add((run.Marina.Id.Value, t.StartedAtMs))) together++;
            if (now / 600_000 == last) return;
            last = now / 600_000;
            string? a = run.Marina.BodyTask?.Use, b = run.Rafael.BodyTask?.Use;
            if (a == "watch" && b == "relax" || a == "relax" && b == "watch") side++;
        });
        return (together, side);
    }

    /// <summary>#361 (a causa seguinte do FurnitureUses300 na semente 275): quem liga a TV chama o cônjuge que descansa sozinho no sofá (o lazer por vontade que a TV a dois junta, <c>joins</c>); antes, a sessão própria dele o
    /// segurava e o casal passava a manhã da folga lado a lado, cada um no seu. Controle: sem o <c>joins</c>, a TV a dois quase não acontece e o lado a lado dura mais.</summary>
    /// <remarks>#380: no dado inteiro de hoje, com a companhia de quem mora só (#357) nos dois braços: a visita da noite mexe na agenda do casal, e por isso o lado a lado soma cinco sementes. Medido em 16:
    /// a TV a dois é mais com o convite em todas (11 a 33 contra 0 a 6) e o lado a lado é menos em 15 (na 11, 181 contra 177). Nestas cinco: 1049 contra 1202 (menos 13%).</remarks>
    [Trait("Speed", "Slow")]
    [Fact]
    public void Who_turns_on_the_tv_calls_the_spouse_resting_alone_on_the_sofa()
    {
        int side = 0, sideBefore = 0;
        foreach (var seed in new[] { 275UL, 11UL, 277UL, 279UL, 280UL })
        {
            var with = Sofa(seed, root => SandboxFixtures.WithoutFashion(root)); // #1534/#1281: com as lojas e o bar o casal também sai à noite. Em 24 sementes a regra vale em 23 com eles (13 sessões contra 3, em média)
            var without = Sofa(seed, root => { SandboxFixtures.WithoutFashion(root); NoSofaJoin(root); });
            output.WriteLine($"semente {seed}: com joins {with}, sem {without}");
            Assert.True(with.Together > without.Together, $"TV a dois: {with.Together} com o convite ao sofá, {without.Together} sem (semente {seed})");
            side += with.SideBySide;
            sideBefore += without.SideBySide;
        }

        Assert.True(side < sideBefore, $"lado a lado, cada um no seu: {side} com, {sideBefore} sem");
    }
}
