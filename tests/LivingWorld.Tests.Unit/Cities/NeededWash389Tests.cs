using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#389 (AD-312): a peça de que a pessoa precisa nas próximas <c>needAheadHours</c> e está no cesto (o único agasalho com frio previsto, a roupa do turno sem outra limpa) leva a casa a lavar sem
/// esperar o cesto encher, se seca antes (a cláusula <c>needed</c> do plano do dia e a lavagem antes de deitar), e entra na máquina antes do resto. O custo é o da lavagem de sempre (o uso da máquina).
/// Controles: sem o dado, espera o cesto; com roupa sobrando (outro agasalho, outra roupa do turno limpa), não lava antes.</summary>
public class NeededWash389Tests
{
    private static JsonObject Clothes() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "clothes.json")))!["Clothes"]!.DeepClone().AsObject();

    /// <summary>O controle: o mesmo dado sem <c>needAheadHours</c>.</summary>
    internal static void NoNeed(JsonObject root)
    {
        var clothes = Clothes();
        Assert.True(clothes["laundry"]!.AsObject().Remove("needAheadHours"));
        root["Clothes"] = clothes;
    }

    private static long Now(Run run) => run.World.CurrentDate.TotalMilliseconds;

    /// <summary>Às 22 h, a cama aprendida às 22 h (o hábito circular: -120 min): o agasalho do Rafael no cesto, pouco sujo (abaixo de <c>outerWashAt</c>); <paramref name="spare"/> põe outro limpo no armário.</summary>
    private static Run Evening(Action<JsonObject>? edit = null, bool spare = false)
    {
        var run = Couple(body: false, 22, 275, edit);
        var world = run.World;
        foreach (var who in new[] { run.Rafael, run.Marina })
        {
            var pr = world.Careers!.RhythmFor(who.Id.Value);
            pr.BedMin = -120;
            pr.BedKnown = true;
            var own = who.Wardrobe!; // a roupa do turno e o agasalho limpos no armário: só o agasalho do Rafael em jogo
            who.SetWardrobe(own with { Items = own.Items.Select(g => g.Kind is "work" or "uniform" or "cold" && g.Place != GarmentPlace.Worn ? g with { Place = GarmentPlace.Closet, WornMs = 0, ReadyMs = 0 } : g).ToList() });
        }

        var rules = Wardrobe.Rules(world)!;
        var state = run.Rafael.Wardrobe!;
        var coat = state.Items.Single(g => g.Kind == "cold");
        long wornMs = (long)(0.7 * rules.Find("cold")!.CleanHours * WorldMillis.PerHour);
        var items = state.Items.Select(g => g.Id == coat.Id ? g with { Place = GarmentPlace.Hamper, WornMs = wornMs, ReadyMs = 0 } : g).ToList();
        if (spare) items.Add(coat with { Id = state.NextId, Place = GarmentPlace.Closet, WornMs = 0, ReadyMs = 0 });
        run.Rafael.SetWardrobe(state with { Items = items, Over = state.Over == coat.Id ? null : state.Over, OverSinceMs = 0, NextId = state.NextId + (spare ? 1 : 0) });
        return run;
    }

    [Fact]
    public void The_only_coat_in_the_hamper_with_cold_ahead_is_needed_and_a_spare_one_or_no_data_is_not()
    {
        var run = Evening();
        Assert.True(Wardrobe.ColdUntil(run.World, run.Rafael, run.Rafael, Wardrobe.Rules(run.World)!, Now(run), Now(run) + 24 * WorldMillis.PerHour), "o teste precisa de frio previsto");
        Assert.Equal(1, Wardrobe.Needed(run.World, run.Marina, Now(run))); // a casa vê: quem lava pode ser o outro
        Assert.Equal(0, Wardrobe.Needed(Evening(spare: true).World, Evening(spare: true).Marina, Now(run))); // controle: com outro agasalho limpo, não lava antes
        var none = Evening(NoNeed);
        Assert.Equal(0, Wardrobe.Needed(none.World, none.Marina, Now(none))); // controle: sem o dado
        Assert.Contains(HomePlan.Of(run.World)!.Pastimes!.Items, i => i.Kind == "laundry" && i.When.Any(c => c.Kind == "needed")); // a cláusula do plano do dia
    }

    [Fact]
    public void The_needed_coat_goes_into_a_full_load_first_and_without_the_data_waits_its_turn()
    {
        GarmentPlace AfterFullLoad(Action<JsonObject>? edit)
        {
            var run = Evening(edit);
            var (first, owner) = run.Marina.Id.Value < run.Rafael.Id.Value ? (run.Marina, run.Rafael) : (run.Rafael, run.Marina);
            Assert.Same(run.Rafael, owner);
            var mine = first.Wardrobe!;
            var filler = Enumerable.Range(0, 20).Select(i => new Garment(mine.NextId + i, "home", 100, 3_600_000, GarmentPlace.Hamper)).ToList();
            first.SetWardrobe(mine with { Items = [.. mine.Items, .. filler], NextId = mine.NextId + filler.Count }); // o cesto de quem vem antes cheio: mais que uma máquina
            Wardrobe.OnUseDone(run.World, new TickContext(run.World, run.World.Rng, run.World.Scheduler), first, "laundry", Now(run));
            return owner.Wardrobe!.Items.Single(g => g.Kind == "cold").Place;
        }

        Assert.Equal(GarmentPlace.Drying, AfterFullLoad(null)); // é por ele que a lavagem começou
        Assert.Equal(GarmentPlace.Hamper, AfterFullLoad(NoNeed)); // controle: a ordem do cesto, ele fica
    }

    [Fact]
    public void The_shift_clothes_all_in_the_hamper_are_needed_and_one_clean_piece_is_enough()
    {
        int Needed(bool oneClean)
        {
            var run = Evening();
            var rules = Wardrobe.Rules(run.World)!;
            var state = run.Rafael.Wardrobe!;
            var coat = state.Items.Single(g => g.Kind == "cold");
            string kind = state.Items.Any(g => g.Kind == "uniform") ? "uniform" : "work";
            var work = state.Items.Where(g => g.Kind == kind).Select(g => g.Id).ToList();
            Assert.NotEmpty(work);
            long dirty = (long)(0.8 * rules.Find(kind)!.CleanHours * WorldMillis.PerHour);
            run.Rafael.SetWardrobe(state with
            {
                Items = state.Items.Select(g => g.Id == coat.Id ? g with { Place = GarmentPlace.Closet, WornMs = 0 }
                : work.Contains(g.Id) ? g with { Place = oneClean && g.Id == work[0] ? GarmentPlace.Closet : GarmentPlace.Hamper, WornMs = oneClean && g.Id == work[0] ? 0 : dirty, ReadyMs = 0 } : g).ToList()
            });
            return Wardrobe.Needed(run.World, run.Marina, Now(run));
        }

        Assert.Equal(1, Needed(oneClean: false)); // o turno de amanhã sem roupa limpa: lava hoje à noite, seca antes de se vestir
        Assert.Equal(0, Needed(oneClean: true)); // controle: uma limpa basta
    }

    /// <summary>Às 22 h, toda a roupa do turno do Rafael no cesto (o agasalho limpo): ele veste o pijama; a lavagem entrou na frente da fila dele?</summary>
    private static bool ShiftWashBeforeBed(Action<JsonObject>? edit)
    {
        var run = Evening(edit);
        var rules = Wardrobe.Rules(run.World)!;
        var state = run.Rafael.Wardrobe!;
        string kind = state.Items.Any(g => g.Kind == "uniform") ? "uniform" : "work";
        long dirty = (long)(0.8 * rules.Find(kind)!.CleanHours * WorldMillis.PerHour);
        run.Rafael.SetWardrobe(state with
        {
            Items = state.Items.Select(g => g.Kind == "cold" ? g with { Place = GarmentPlace.Closet, WornMs = 0 } : g.Kind == kind ? g with { Place = GarmentPlace.Hamper, WornMs = dirty, ReadyMs = 0 } : g).ToList()
        });
        Assert.Equal(1, Wardrobe.Needed(run.World, run.Rafael, Now(run)));
        Wardrobe.OnUseDone(run.World, new TickContext(run.World, run.World.Rng, run.World.Scheduler), run.Rafael, rules.DressUse, Now(run));
        return run.Rafael.UseQueue?.FirstOrDefault() is { Use: "laundry" or "handwash" };
    }

    /// <summary>A secagem do dado em <paramref name="hours"/> horas.</summary>
    private static Action<JsonObject> DryHours(double hours) => root =>
    {
        var clothes = Clothes();
        clothes["laundry"]!["dryHours"] = hours;
        root["Clothes"] = clothes;
    };

    [Fact]
    public void At_bedtime_the_shift_clothes_that_still_dry_if_washed_in_the_morning_wait_and_the_ones_that_do_not_are_washed_now()
    {
        // #396: a hora da cama não é de lavar o que pode esperar a manhã (a roupa seca em 1 h: lavada ao acordar, fica pronta antes do turno)
        Assert.False(ShiftWashBeforeBed(DryHours(1)));
        Assert.True(ShiftWashBeforeBed(root => { DryHours(1)(root); SleepFirst396Tests.NoSleepFirst(root); })); // controle: sem sleepFirst, lava à noite
        Assert.True(ShiftWashBeforeBed(null)); // a secagem do dado (6 h): lavada de manhã não fica pronta para o turno, lava antes de deitar (#389)
    }

    /// <summary>Às 22 h o Rafael veste o pijama (o fim do uso de trocar de roupa): a lavagem entrou na frente da fila dele?</summary>
    private static bool WashesBeforeBed(Action<JsonObject>? edit, bool spare)
    {
        var run = Evening(edit, spare);
        Wardrobe.OnUseDone(run.World, new TickContext(run.World, run.World.Rng, run.World.Scheduler), run.Rafael, Wardrobe.Rules(run.World)!.DressUse, Now(run));
        Assert.Equal(Wardrobe.Rules(run.World)!.Moments.Sleep, run.Rafael.Wardrobe!.WornGarment?.Kind);
        return run.Rafael.UseQueue?.FirstOrDefault() is { Use: "laundry" or "handwash" };
    }

    [Fact]
    public void With_a_spare_coat_the_data_does_not_wash_before_bed_and_with_the_only_one_in_the_hamper_it_does()
    {
        // #396: o controle por construção (a soma de lavagens de 8 sementes oscilava com o mundo): o mesmo casal, a mesma noite, o mesmo agasalho no cesto; só muda o agasalho limpo de reserva
        Assert.True(WashesBeforeBed(null, spare: false)); // o achado: o único agasalho no cesto, frio amanhã: lava antes de deitar, seca enquanto ele dorme
        Assert.False(WashesBeforeBed(NoNeed, spare: false)); // controle: sem o dado, espera o cesto encher
        Assert.False(WashesBeforeBed(null, spare: true)); // roupa sobrando: o dado não lava antes
        Assert.False(WashesBeforeBed(NoNeed, spare: true));
    }

    internal sealed record Hamper(int Days, int Loads, string Who);

    /// <summary>14 dias: os dias (por pessoa) em que o único agasalho estava no cesto quando ela precisou dele (saiu dele, sujo, ou estava fora de casa no frio com ele no cesto); as lavagens da casa (os usos da máquina e
    /// do tanque).</summary>
    internal static Hamper Measure(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var rules = Wardrobe.Rules(run.World)!;
        var days = new SortedSet<string>();
        var prev = new Dictionary<long, GarmentPlace>();
        var loads = new HashSet<(long, long)>();
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.Wardrobe is not { } wr) continue;
                if (n.BodyTask is { Use: "laundry" or "handwash", Doing: true } task) loads.Add((n.Id.Value, task.StartedAtMs));
                var coats = wr.Items.Where(g => g.Kind == rules.Moments.Cold).ToList();
                if (coats.Count != 1) { prev.Remove(n.Id.Value); continue; }
                var place = coats[0].Place;
                bool fromHamper = prev.TryGetValue(n.Id.Value, out var was) && was == GarmentPlace.Hamper && place == GarmentPlace.Worn;
                prev[n.Id.Value] = place;
                bool outCold = place == GarmentPlace.Hamper && n.CurrentAction != ActionType.Sleep && !(HomeLife.HomeOf(w, n) is { } home && PlayerGround.InsideBuilding(w, n) == home.Id.Value)
                    && Wardrobe.ApparentAt(w, n.CurrentLocation) is { } feel && feel < rules.Moments.ColdBelowC;
                // #397: do 2º dia em diante: no dia 0 o agasalho já começa no cesto (o estado de partida do cenário, nos dois braços: 2 dias por semente de quem mora só), antes de qualquer noite em que a regra pudesse lavar
                if ((fromHamper || outCold) && now / 86_400_000 >= 1) days.Add($"{n.Name}:d{now / 86_400_000}");
            }
        });
        return new Hamper(days.Count, loads.Count, string.Join(",", days.GroupBy(d => d.Split(':')[0]).Select(g => $"{g.Key}={g.Count()}")));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_fourteen_days_the_only_coat_rarely_waits_in_the_hamper_and_spare_clothes_do_not_wash_earlier()
    {
        var seeds = new[] { 275UL, 11UL, 280UL, 277UL, 279UL, 5UL, 99UL, 123UL };
        var runs = seeds.Select(seed => (Seed: seed, Now: Measure(seed), Before: Measure(seed, NoNeed))).ToList();
        string table = string.Join("; ", runs.Select(r => $"semente {r.Seed}: {r.Now} | sem needAheadHours {r.Before}"));
        int now = runs.Sum(r => r.Now.Days), before = runs.Sum(r => r.Before.Days);
        Assert.True(before > 60 && now < before / 2, table); // 43 contra 127 nas oito sementes
        Assert.True(runs.Sum(r => r.Now.Loads) < runs.Sum(r => r.Before.Loads) * 1.25, table); // o custo: algumas lavagens a mais, não o dobro
        // controle de roupa sobrando: por construção, em With_a_spare_coat_the_data_does_not_wash_before_bed_and_with_the_only_one_in_the_hamper_it_does
    }
}
