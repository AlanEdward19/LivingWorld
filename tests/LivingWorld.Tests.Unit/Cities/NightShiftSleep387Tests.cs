using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#387 (AD-316): quem volta do turno da noite dorme logo depois de chegar. A noite perdida (acordado pelo vale do próprio relógio do corpo, já de pé havia horas) soma
/// <c>bed.missedNightPts</c> à linha da cama até a pessoa dormir de verdade. Mesma regra para NPC e o corpo do jogador no livre-arbítrio, por dado. Controles: sem o dado (0), o vigia
/// fica horas acordado de manhã (o comportamento de antes); quem trabalha de dia não deita de manhã.</summary>
public class NightShiftSleep387Tests
{
    private static readonly string[] DayWorkers = ["Helena", "Rafael", "Marina"];

    /// <summary>O controle: o mesmo plano do dia sem a pressão da noite perdida.</summary>
    private static void NoMissedNight(JsonObject root) => SandboxFixtures.WithoutMissedNight(root);

    private static double HourOfDay(long ms) => ms % (24L * WorldMillis.PerHour) / (double)WorldMillis.PerHour;

    /// <summary>Anda <paramref name="days"/> dias e mede, a cada volta do turno da noite (chega em casa de manhã depois de sair à noite), as horas até o vigia deitar; e quantas vezes
    /// quem trabalha de dia começa a dormir entre 08:00 e 13:00.</summary>
    private static (List<double> AwakeAfterShift, int DayWorkersMorningSleeps) Measure(Run run, Npc watchman, int days)
    {
        var world = run.World;
        var day = DayWorkers.Select(n => world.Npcs.Single(x => x.Name == n)).ToArray();
        var dayPrev = day.Select(n => n.CurrentAction).ToArray();
        bool home = CriticalNeeds.AtHomeNow(world, watchman);
        long leftAtNight = -1, arrived = -1;
        var gaps = new List<double>();
        int morning = 0;
        long stop = world.CurrentDate.TotalMilliseconds + days * 24L * WorldMillis.PerHour;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            long now = world.CurrentDate.TotalMilliseconds;
            bool h = CriticalNeeds.AtHomeNow(world, watchman);
            if (home && !h) leftAtNight = HourOfDay(now) >= 21 ? now : -1;
            if (!home && h && leftAtNight >= 0 && HourOfDay(now) is >= 5.5 and < 8) arrived = now;
            if (arrived >= 0 && watchman.CurrentAction == ActionType.Sleep)
            {
                gaps.Add((now - arrived) / (double)WorldMillis.PerHour);
                arrived = -1;
            }

            home = h;
            for (int i = 0; i < day.Length; i++)
            {
                if (day[i].CurrentAction == ActionType.Sleep && dayPrev[i] != ActionType.Sleep && HourOfDay(now) is >= 8 and < 13) morning++;
                dayPrev[i] = day[i].CurrentAction;
            }
        }

        return (gaps, morning);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void The_night_watchman_goes_to_bed_soon_after_coming_home_and_the_day_workers_do_not_sleep_in_the_morning(ulong seed)
    {
        // #399 (AD-318): com o carinho na hora de deitar (#369). Sem o ciclo de sono (`bed.napCycleMin`), a semente 11 deitava o Rafael 50 min às 08:00, antes do turno (a volta à cama depois do barulho)
        var run = Couple(body: false, 7, seed);
        var (gaps, morning) = Measure(run, run.World.Npcs.Single(n => n.Name == "Marcos"), 5);
        Assert.True(gaps.Count >= 3, $"voltas do turno medidas: {gaps.Count}");
        Assert.All(gaps, g => Assert.True(g <= 1.5, $"acordado {g:F2} h depois de chegar do turno da noite ({string.Join(", ", gaps.Select(x => x.ToString("F1")))})"));
        Assert.Equal(0, morning); // controle: quem trabalha de dia não deita de manhã

        // o controle (sem o dado, horas acordado) é por construção, abaixo: aqui a agenda de cada semente decide com que sono ele chega (na 280 a média do controle ia de 3,0 h na main a 2,2 h
        // com a roupa de #384/#389: uma das voltas já chegava exausta e deitava em 0,6 h sem o dado)
    }

    /// <summary>O achado, por construção: o vigia chega em casa da primeira volta do turno da noite e, nesse passo, as necessidades dele são postas no mesmo ponto (o sono a 55, o resto
    /// satisfeito): as horas até deitar dependem só da regra, não do sono com que a agenda da semente o trouxe. O sono fica abaixo da linha da cama com a noite perdida (line + missedNightPts = 56)
    /// sem contar o cônjuge: a 65 a medida dependia de a esposa estar dormindo nessa hora (+spousePts), o que a agenda da semente decide (#289 a deixou acordada às 06:10). O acordar do dia também é posto
    /// (16 h antes de chegar): se o cochilo antes do turno valia ou não como o acordar do dia era a agenda que decidia, e com 24 h de pé (`awakePts` cheio) o controle deitava em 2,4 h (#297/#427).</summary>
    private static double AwakeAfterArrival(Action<JsonObject> edit, ulong seed, bool player = false)
    {
        var run = Couple(body: false, 7, seed, edit);
        var world = run.World;
        var marcos = world.Npcs.Single(n => n.Name == "Marcos");
        if (player)
        {
            Assert.True(run.Service.Incarnate(world, marcos.Id, "alan", PossessionMode.Full).IsSuccess);
            CriticalNeeds.SetFreeWill(world, marcos, true);
        }

        bool home = CriticalNeeds.AtHomeNow(world, marcos);
        long leftAtNight = -1, stop = world.CurrentDate.TotalMilliseconds + 5 * 24L * WorldMillis.PerHour;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            long now = world.CurrentDate.TotalMilliseconds;
            bool h = CriticalNeeds.AtHomeNow(world, marcos);
            if (home && !h) leftAtNight = HourOfDay(now) >= 21 ? now : -1;
            home = h;
            if (h && leftAtNight >= 0 && HourOfDay(now) is >= 5.5 and < 8 && marcos.CurrentAction != ActionType.Sleep) break;
        }

        long arrived = world.CurrentDate.TotalMilliseconds;
        Assert.True(arrived < stop && home, "o vigia voltou do turno da noite");
        foreach (var id in new[] { "hunger", "thirst", "social" }) marcos.SetBuiltinNeedAtMs(id, 90, arrived);
        marcos.SetBuiltinNeedAtMs("sleep", 55, arrived);
        foreach (var id in new[] { "bladder", "hygiene", "fun" }) if (HomeLife.Value(world, marcos, id, arrived) is { } v) HomeLife.Add(world, marcos, id, 90 - v, arrived);
        var rhythm = world.Careers!.RhythmFor(marcos.Id.Value); // o acordar do dia (o livro) às 14 h da véspera, depois do sono da manhã de quem trabalha à noite: as horas de pé (`awakePts`) não vêm da agenda
        rhythm.Asleep = false;
        rhythm.PendingWokeMs = 0;
        rhythm.WokeMs = arrived - 16 * WorldMillis.PerHour;
        while (marcos.CurrentAction != ActionType.Sleep && world.CurrentDate.TotalMilliseconds < arrived + 10 * WorldMillis.PerHour) run.Host.Cycle(run.Service);
        return (world.CurrentDate.TotalMilliseconds - arrived) / (double)WorldMillis.PerHour;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Control_by_construction_without_the_data_the_watchman_home_from_the_night_shift_stays_up_for_hours()
    {
        // #410 (#380: soma de sementes, como Layers361): o controle das sementes do teste acima juntas, com o mesmo limite (3 h acordado, em média). O passatempo da manhã é da agenda de cada semente (a TV
        // cansa mais que o sofá): sem o dado o vigia fica 2,8 a 3,8 h de pé nas sementes 280/275/11/5/4/276 (na 280, 5,1 h antes da #410 e 2,9 h depois); com o dado, 0,2 a 0,4 h em todas
        ulong[] seeds = [280, 275, 11];
        // #1534: e sem a roupa em peças (com ela o controle dá 2,4 a 3,2 h nas seis sementes; sem ela, 2,5 a 4,4): o que se mede é a regra do sono
        var now = seeds.Select(s => AwakeAfterArrival(r => { SandboxFixtures.WithoutFashion(r); SandboxFixtures.WithoutTradesman(r); }, s)).ToList(); // #431: o elenco medido (o Paulo renumera as ids e a agenda de cada um)
        // #468: o par é no mesmo mapa, o bairro antigo (a diferença é só a regra); o limite vale também no bairro de hoje
        var with = seeds.Select(s => AwakeAfterArrival(r => { SandboxFixtures.WithoutFashion(r); SmallMaps.OldNeighborhood(r); SandboxFixtures.WithoutTradesman(r); }, s)).ToList();
        var before = seeds.Select(s => AwakeAfterArrival(r => { SandboxFixtures.WithoutFashion(r); SmallMaps.OldNeighborhood(r); SandboxFixtures.WithoutTradesman(r); NoMissedNight(r); }, s)).ToList();
        Assert.All(now.Concat(with), h => Assert.True(h <= 1.5, $"com o dado, acordado {h:F2} h depois de chegar (hoje {string.Join(", ", now.Select(x => x.ToString("F2")))}; bairro antigo {string.Join(", ", with.Select(x => x.ToString("F2")))})"));
        Assert.True(before.Average() >= 3, $"sem o dado o vigia ficava acordado {string.Join(", ", before.Select(x => x.ToString("F2")))} h (com o dado {string.Join(", ", with.Select(x => x.ToString("F2")))} h)");
    }

    /// <summary>#397, por construção: o corpo do jogador no livre-arbítrio, o vigia, chega do turno da noite com a higiene baixa (30, abaixo do banho de antes da cama) e a esposa entra no banho no mesmo passo. Conta as trocas de
    /// roupa até ele deitar e se tomou o banho antes.</summary>
    /// <summary>O controle de #397: a roupa sem <c>moments.showerFirst</c> (o pijama antes do banho, o comportamento de antes).</summary>
    private static void NoShowerFirst(JsonObject root)
    {
        var clothes = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "clothes.json")))!["Clothes"]!.DeepClone().AsObject();
        Assert.True(clothes["moments"]!.AsObject().Remove("showerFirst"));
        root["Clothes"] = clothes;
    }

    private static (int Dresses, bool Showered) DressesBeforeBed(Action<JsonObject> edit)
    {
        var run = Couple(body: false, 7, 275, edit);
        var world = run.World;
        var marcos = world.Npcs.Single(n => n.Name == "Marcos");
        Assert.True(run.Service.Incarnate(world, marcos.Id, "alan", PossessionMode.Full).IsSuccess);
        CriticalNeeds.SetFreeWill(world, marcos, true);
        bool home = CriticalNeeds.AtHomeNow(world, marcos);
        long leftAtNight = -1, stop = world.CurrentDate.TotalMilliseconds + 5 * 24L * WorldMillis.PerHour;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            long now = world.CurrentDate.TotalMilliseconds;
            bool h = CriticalNeeds.AtHomeNow(world, marcos);
            if (home && !h) leftAtNight = HourOfDay(now) >= 21 ? now : -1;
            home = h;
            if (h && leftAtNight >= 0 && HourOfDay(now) is >= 5.5 and < 8 && marcos.CurrentAction != ActionType.Sleep) break;
        }

        long arrived = world.CurrentDate.TotalMilliseconds;
        Assert.True(arrived < stop && home, "o vigia voltou do turno da noite");
        foreach (var id in new[] { "hunger", "thirst", "social" }) marcos.SetBuiltinNeedAtMs(id, 90, arrived);
        marcos.SetBuiltinNeedAtMs("sleep", 40, arrived); // chega cansado: já quer a cama (o pijama) ao chegar
        foreach (var id in new[] { "bladder", "fun" }) if (HomeLife.Value(world, marcos, id, arrived) is { } v) HomeLife.Add(world, marcos, id, 90 - v, arrived);
        if (HomeLife.Value(world, marcos, "hygiene", arrived) is { } hy) HomeLife.Add(world, marcos, "hygiene", 30 - hy, arrived);
        var house = HomeLife.HomeOf(world, marcos)!;
        var mate = world.Npcs.First(n => n.Id != marcos.Id && HomeLife.HomeOf(world, n)?.Id == house.Id && n.AgeYears(world.CurrentDate) >= 18);
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
        int shower = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Spot is not null && world.ObjectCatalog!.Find(pieces[i].Id)?.Uses is { } uses && uses.Any(u => u.Id == "shower"));
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        ObjectUsage.Stop(world, ctx, mate); // larga o que fazia
        Assert.True(ObjectUsage.Begin(world, ctx, mate, house.Id.Value, shower, "shower").IsSuccess); // a esposa entra no banho no mesmo passo
        int dresses = 0;
        bool showered = false;
        string? prev = marcos.BodyTask?.Use;
        while (marcos.CurrentAction != ActionType.Sleep && world.CurrentDate.TotalMilliseconds < arrived + 10 * WorldMillis.PerHour)
        {
            run.Host.Cycle(run.Service);
            string? use = marcos.BodyTask?.Use;
            if (use != prev && use == "dress") dresses++;
            if (use is "shower" or "bath") showered = true;
            prev = use;
        }

        return (dresses, showered);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Control_by_construction_without_the_data_who_goes_to_bed_due_a_shower_puts_the_pajama_on_twice()
    {
        // #1534: sem a roupa em peças; com ela, nesta manhã, a esposa elogia o vigia no meio da troca e ele recomeça (o pijama só entra uma vez, mas a conta é de trocas começadas)
        var now = DressesBeforeBed(r => SandboxFixtures.WithoutFashion(r));
        // #468: o achado é da casa antiga, onde o vigia já estava à cama quando o banho vagava: o par é nela, nos dois lados, e o limite vale também na de hoje
        var with = DressesBeforeBed(r => { SandboxFixtures.WithoutFashion(r); SmallMaps.OldNeighborhood(r); });
        var before = DressesBeforeBed(r => { SandboxFixtures.WithoutFashion(r); SmallMaps.OldNeighborhood(r); NoShowerFirst(r); });
        Assert.True(now.Showered && now.Dresses == 1, $"com o dado: banho {now.Showered}, trocas {now.Dresses}");
        Assert.True(with.Showered && with.Dresses == 1, $"com o dado, no bairro antigo: banho {with.Showered}, trocas {with.Dresses}");
        Assert.True(before.Showered && before.Dresses >= 2, $"sem o dado: banho {before.Showered}, trocas {before.Dresses} (com o dado {with.Dresses})");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_player_body_on_free_will_as_the_night_watchman_follows_the_same_rule()
    {
        // #443/#475 (AD-347): o corpo livre agora faz a compra devida pela mesma regra do NPC; na 275 ele vai ao mercado na manhã do dia 1 e, na volta do turno do dia 2, o banho de antes da
        // cama (25 min), a roupa e a refeição levam 1,58 h. A regra se mede por construção (a chegada no mesmo ponto, como o controle acima), com o mesmo limite; as voltas da agenda de 5 dias,
        // com o mesmo limite, ficam como controle a mais no mundo de antes da #443 (e, com ele, de antes da comida de fora, #349: a fila do banheiro da manhã muda)
        double built = AwakeAfterArrival(_ => { }, 275, player: true);
        Assert.True(built <= 1.5, $"o corpo livre do vigia deita logo depois de chegar do turno da noite: {built:F2} h");
        var run = Couple(body: false, 7, 275, root => { SmallMaps.OldNeighborhood(root); EatBeforeCare443Tests.Pre443(root); SandboxFixtures.WithoutMealsOut349(root); }); // #468: e no bairro daquele mundo
        var marcos = run.World.Npcs.Single(n => n.Name == "Marcos");
        Assert.True(run.Service.Incarnate(run.World, marcos.Id, "alan", PossessionMode.Full).IsSuccess);
        CriticalNeeds.SetFreeWill(run.World, marcos, true);
        var (gaps, _) = Measure(run, marcos, 5);
        Assert.True(gaps.Count >= 3, $"voltas do turno medidas: {gaps.Count}");
        Assert.All(gaps, g => Assert.True(g <= 1.5, $"acordado {g:F2} h depois de chegar do turno da noite"));
    }
}
