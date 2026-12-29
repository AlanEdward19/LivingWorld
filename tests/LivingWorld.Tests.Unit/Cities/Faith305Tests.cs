using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Inheritance;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#305: a fé e o dom no sandbox, só por dado (<c>scenarios/catalog/faith.json</c>). A fé de cada um nasce do caráter e muda o que ele faz (reza, vai à roda de domingo, chama para rezar, procura quem benze);
/// o dom de benzer é raro, herdado, tem custo no corpo e encurta uma doença de verdade. Antes desta issue nada disso existia no sandbox: o controle (<see cref="SandboxFixtures.WithoutFaith"/>) mede o mundo de antes.</summary>
public class Faith305Tests
{
    private const long HourMs = WorldMillis.PerHour, DayMs = 24 * HourMs;

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static Npc Who(WorldState world, string name) => world.Npcs.Single(n => n.Name == name);

    private static double Faith(WorldState world, Npc npc) => FaithMechanic.LevelOf(world, npc, Now(world))!.Value;

    private static long Tally(WorldState world, string key) => world.Faith?.Tally.GetValueOrDefault(key) ?? 0;

    private static bool AtService(WorldState world, Npc npc) => world.Careers?.Outings?.Any(o => o.Npc == npc.Id.Value && o.Item == "service") == true;

    /// <summary>#208, #305: uma conta só de crença: a fé de cada um pesa no quanto ele crê em possessão, e sem o bloco <c>Faith</c> a crença é a de antes.</summary>
    [Fact]
    public void The_faith_of_each_one_weighs_in_the_belief_in_possession()
    {
        static double Belief(int faith)
        {
            var run = Couple(body: false, edit: r => r["Faith"] = Block(f => { f["base"] = faith; f["jitter"] = 0; f["perYear"] = 0; f["traits"] = new JsonObject(); }));
            return LivingWorld.Simulation.Players.PossessionWitness.Belief(run.World, run.Marina);
        }

        var before = Couple(body: false, edit: r => SandboxFixtures.WithoutFaith(r));
        double plain = LivingWorld.Simulation.Players.PossessionWitness.Belief(before.World, before.Marina);
        Assert.Equal(before.World.Extraordinary.Enabled ? 1 : 0.5, plain);
        double none = Belief(0), some = Belief(40);
        Assert.True(none < some && none < 1, $"{none} {some}");
    }

    /// <summary>#691: quem troca de universo leva a fé que viveu e sai do livro de onde partiu; em trânsito não envelhece, e volta com ela. Onde não há o bloco <c>Faith</c> ela se perde, sem erro.</summary>
    [Fact]
    public void The_lived_faith_goes_with_who_changes_universe()
    {
        var other = Couple(body: false, seed: 11);
        var (home, away, bare) = (Couple(body: false).World, other.World, Couple(body: false, edit: r => SandboxFixtures.WithoutFaith(r)).World);
        foreach (var world in new[] { home, away, bare }) world.UseMultiverse(new());
        var paulo = Who(home, "Paulo");
        double Lived(WorldState w, Npc n) => w.Faith?.Of(n.Id.Value)?.Points ?? 0;
        for (int i = 0; i < 2; i++) FaithMechanic.Practiced(home, paulo, "relief", Now(home));
        double lived = Lived(home, paulo), level = Faith(home, paulo);
        Assert.True(lived > 5);

        var gone = Crossing.Leave(home, Ctx(home), paulo, away.Seed);
        Assert.Null(home.Faith!.Of(paulo.Id.Value));
        Live(other, 2, _ => { });
        var there = Crossing.Arrive(away, Ctx(away), JsonSerializer.Deserialize<TravelerCapsule>(JsonSerializer.Serialize(gone, WorldSnapshot.SnapshotJsonOptions), WorldSnapshot.SnapshotJsonOptions)!);
        Assert.Equal((lived, Now(away)), (Lived(away, there), away.Faith!.Of(there.Id.Value)!.AtMs));
        Crossing.Settle(home, gone.CrossingId);

        var back = Crossing.Arrive(home, Ctx(home), Crossing.Leave(away, Ctx(away), there, home.Seed));
        Assert.Equal(paulo.Id, back.Id);
        Assert.Null(away.Faith!.Of(there.Id.Value));
        Assert.Equal(level, Faith(home, back), 6);

        Crossing.Leave(home, Ctx(home), back, away.Seed); // a travessia caiu no meio: ele volta a si com a fé que tinha
        back = Crossing.Undo(home, Ctx(home), home.Multiverse!.Absent.Single(a => a.Home == paulo.Id));
        Assert.Equal(level, Faith(home, back), 6);

        var lost = Crossing.Arrive(bare, Ctx(bare), Crossing.Leave(home, Ctx(home), back, bare.Seed));
        Assert.True(lost.IsAlive);
        Assert.Null(bare.Faith);
    }

    /// <summary>#691: quem chegou com fé a um mundo em que ninguém praticou, e depois saiu ou morreu, não deixa um livro vazio: o hash gravado é o do mundo reaberto, nos dois formatos do banco.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_book_of_faith_emptied_by_who_left_or_died_reopens_with_the_same_hash(bool dies)
    {
        var (home, away) = (Couple(body: false).World, Couple(body: false, seed: 11).World);
        foreach (var world in new[] { home, away }) world.UseMultiverse(new());
        var paulo = Who(home, "Paulo");
        FaithMechanic.Practiced(home, paulo, "relief", Now(home));
        Assert.Null(away.Faith);
        var there = Crossing.Arrive(away, Ctx(away), Crossing.Leave(home, Ctx(home), paulo, away.Seed));
        Assert.NotNull(away.Faith!.Of(there.Id.Value));
        Reopens();
        if (dies) LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(away, Ctx(away), there, LivingWorld.Domain.History.WorldEventKind.Death, "teste");
        else Crossing.Leave(away, Ctx(away), there, home.Seed);
        Reopens();
        Assert.Null(away.Faith);

        void Reopens()
        {
            string hash = WorldSnapshot.CanonicalHash(away);
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(away, out _))));
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(away))));
        }
    }

    // ---------------- 30 dias: decisões, não rótulo ----------------

    /// <summary>O aceite: em 30 dias quem crê reza e vai à roda; quem crê pouco nunca; e no mundo sem o bloco ninguém faz nada disso.</summary>
    [Theory]
    [InlineData(275)]
    [InlineData(11)]
    [InlineData(280)]
    public void In_thirty_days_who_believes_prays_and_who_does_not_never_does(int seed)
    {
        var run = Couple(body: false, seed: (ulong)seed);
        var world = run.World;
        var prayed = new Dictionary<long, double>(); // a menor fé com que cada um foi visto rezando ou na roda
        Live(run, 30, w =>
        {
            foreach (var npc in w.Npcs)
                if (npc.BodyTask is { Use: "pray", Auto: true } || AtService(w, npc))
                    prayed[npc.Id.Value] = Math.Min(prayed.GetValueOrDefault(npc.Id.Value, 100), Faith(w, npc));
        });
        Assert.True(Tally(world, "pray") >= 20, $"rezaram {Tally(world, "pray")} vezes");
        Assert.True(Tally(world, "service") >= 2, $"foram à roda {Tally(world, "service")} vezes");
        Assert.True(Tally(world, "pray-together") >= 2, $"rezaram juntos {Tally(world, "pray-together")} vezes");
        Assert.True(prayed.Count >= 3, "só um ou dois rezaram");
        Assert.All(prayed.Values, level => Assert.True(level >= 40, $"rezou com fé {level:0}")); // a linha do dado é 45; a volta ao caráter durante a ida cabe na folga
        Assert.All(world.Npcs, npc => Assert.True(npc.IsAlive));

        var control = Couple(body: false, seed: (ulong)seed, edit: r => SandboxFixtures.WithoutFaith(r));
        Live(control, 30, w => Assert.DoesNotContain(w.Npcs, n => n.BodyTask is { Use: "pray" } || AtService(w, n)));
        Assert.Null(control.World.Faith);
        Assert.Null(FaithMechanic.LevelOf(control.World, control.Marina, Now(control.World)));
        Assert.Empty(control.World.ExtraordinaryCarriers);
    }

    /// <summary>A reza não tira a gente da feira de sábado: em 96 sementes declaradas antes de rodar, as horas com freguês do sandbox entregue são as do mundo sem a fé (na medida, em outras 192: 2,92 sem e 2,96 com, ± 0,08).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Faith_does_not_empty_the_saturday_fair()
    {
        const int seeds = 96;
        int[] with = new int[seeds], without = new int[seeds];
        Parallel.For(0, 2 * seeds, i =>
        {
            var run = Couple(body: false, seed: (ulong)(401 + i / 2), edit: i % 2 == 0 ? null : r => SandboxFixtures.WithoutFaith(r));
            var hours = new HashSet<long>();
            Live(run, 6, w =>
            {
                if (Now(w) / DayMs != 5) return;
                foreach (var npc in w.Npcs)
                    if (npc.IsAlive && FairGround.StallOf(w, npc) is not null && PastimeOuting.Of(w, npc) is not { Place: FairSellers.Selling }) hours.Add(Now(w) / HourMs);
            });
            (i % 2 == 0 ? with : without)[i / 2] = hours.Count;
        });
        string table = $"horas com freguês: {without.Average():F2} sem a fé, {with.Average():F2} com ela";
        Assert.True(with.Average() >= 2.5, table);
        Assert.True(with.Average() >= without.Average() - 0.3, table); // três erros padrão da diferença
    }

    /// <summary>O aceite: o dom entra numa decisão causal. A mesma doença, no mesmo dia, em Dona Lúcia (devota), em seis sementes: na maioria ela é aliviada (saiu para a casa de quem tem o dom, ou quem o tem a viu e ofereceu) e sara antes do que sararia; quem a benzeu
    /// pagou com o corpo e descansa. Sem fé, a mesma pessoa, com a mesma vizinha, nunca vai.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_devout_who_falls_ill_seeks_the_healer_and_gets_better_sooner()
    {
        static (long Sought, long Eased, long End) Case(ulong seed, Action<JsonObject>? edit)
        {
            var run = Couple(body: false, seed: seed, edit: edit);
            var lucia = Who(run.World, "Dona Lúcia");
            (long Sought, long Eased, long End) seen = default;
            Live(run, 1);
            Assert.True(Illness.Introduce(run.World, lucia, "cold", Now(run.World) - 24 * HourMs)); // já com sintomas
            Live(run, 6, w => { if (Illness.CaseOf(w, lucia) is { } c) seen = (c.SoughtMs, c.EasedMs, c.EndMs); });
            return seen;
        }

        var seeds = new ulong[] { 275, 11, 280, 5, 7, 99 };
        var devout = seeds.Select(s => Case(s, null)).ToList();
        var skeptic = seeds.Select(s => Case(s, r => r["Faith"] = Block(f => { f["base"] = 0; f["jitter"] = 0; f["perYear"] = 0; f["traits"] = new JsonObject(); f["practices"] = new JsonObject(); }))).ToList();
        string table = string.Join("; ", seeds.Select((s, k) => $"{s}: foi {devout[k].Sought > 0}, aliviada {devout[k].Eased > 0}, {(skeptic[k].End - devout[k].End) / (double)HourMs:0.0} h antes"));
        Assert.All(skeptic, c => Assert.Equal((0L, 0L), (c.Sought, c.Eased)));
        var relieved = Enumerable.Range(0, seeds.Length).Where(k => devout[k].Eased > 0).ToList(); // foi procurar, ou quem tem o dom a viu doente e ofereceu
        Assert.True(relieved.Count >= 3, $"foi aliviada: {table}");
        Assert.True(relieved.Count(k => devout[k].Sought > 0 && devout[k].Eased - devout[k].Sought is >= 0 and < 3 * HourMs) >= 2, $"foi procurar e foi aliviada na visita: {table}");
        Assert.All(relieved, k => Assert.True(devout[k].End < skeptic[k].End, table));
    }

    /// <summary>#289 com #305: a ida pela bênção segue o costume de toda visita: quem levantou há meia hora não sai de casa; na mesma hora, de pé há cinco, sai.</summary>
    [Fact]
    public void Who_just_woke_does_not_leave_to_ask_for_the_blessing()
    {
        var run = Couple(body: false, startHour: 9);
        var world = run.World;
        var lucia = Who(world, "Dona Lúcia");
        var marina = Who(world, "Marina");
        world.Careers!.RemoveJob(marina.Id.Value);
        bool Leaves(double awakeHours)
        {
            foreach (var (npc, hours) in new[] { (marina, 5.0), (lucia, awakeHours) })
            {
                var rhythm = world.CareersLedger().RhythmFor(npc.Id.Value);
                (rhythm.Asleep, rhythm.WokeMs) = (false, Now(world) - (long)(hours * HourMs));
            }

            return Visits.SeekOut(world, Ctx(world), lucia, marina, "ask-blessing", 60, Now(world));
        }

        bool left = false;
        for (long stop = Now(world) + 6 * HourMs; !left && Now(world) < stop; run.Host.Cycle(run.Service))
        {
            Assert.False(Leaves(0.5), "saiu de casa meia hora depois de acordar");
            left = Leaves(5);
        }

        Assert.True(left, "de pé há cinco horas, sai");
        Assert.Equal("ask-blessing", Visits.Of(world, lucia.Id.Value)?.Purpose);
    }

    private static JsonObject Block(Action<JsonObject> edit)
    {
        var block = Catalog()["Faith"]!.DeepClone().AsObject();
        edit(block);
        return block;
    }

    private static JsonObject Catalog() => JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "faith.json")))!.AsObject();

    /// <summary>A mesma semente, o mesmo mundo.</summary>
    [Fact]
    public void The_same_seed_gives_the_same_faith_and_the_same_world()
    {
        var hashes = Enumerable.Range(0, 2).Select(_ => { var run = Couple(body: false, seed: 4); Live(run, 11); return WorldSnapshot.CanonicalHash(run.World); }).ToList();
        Assert.Equal(hashes[0], hashes[1]);
    }

    // ---------------- a fé de cada um ----------------

    [Fact]
    public void Faith_comes_from_character_and_life_and_drifts_back()
    {
        var world = Couple(body: false).World;
        var levels = world.Npcs.Select(n => Faith(world, n)).ToList();
        Assert.True(levels.Max() - levels.Min() > 20, "ninguém é igual");
        Assert.Equal("Fervorosa", FaithMechanic.LabelOf(world, Who(world, "Dona Lúcia"), Now(world))); // no gênero dela

        var rafael = Who(world, "Rafael");
        double before = Faith(world, rafael);
        FaithMechanic.Practiced(world, rafael, "relief", Now(world));
        Assert.Equal(before + 12, Faith(world, rafael), 6);
        Assert.Equal(before + 7, FaithMechanic.LevelOf(world, rafael, Now(world) + 5 * DayMs)!.Value, 6); // um ponto por dia de volta
        Assert.Equal(before, FaithMechanic.LevelOf(world, rafael, Now(world) + 60 * DayMs)!.Value, 6);
        FaithMechanic.Practiced(world, rafael, "coffee", Now(world)); // o que não é prática não mexe
        Assert.Equal(before + 12, Faith(world, rafael), 6);
        FaithMechanic.Practiced(world, rafael, "relief", Now(world)); // de novo no mesmo dia rende menos: sobravam 3 de 15
        Assert.Equal(before + 12 + 12 * 0.2, Faith(world, rafael), 6);
    }

    /// <summary>Um ano de vida: quem reza todo dia não vira devoto por isso. A população segue espalhada pelas faixas, cada um perto do que o caráter pede; no controle, sem o rendimento que diminui, a maioria acaba fervorosa.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void After_a_year_faith_is_still_spread_among_the_people()
    {
        static (int Fervent, int Bands, double Range, double Moved) Year(ulong seed, bool limited)
        {
            var run = Couple(body: false, seed: seed, edit: r => r["Faith"] = Block(f => { if (!limited) f.Remove("shiftMax"); }));
            var start = run.World.Npcs.ToDictionary(n => n.Id, n => Faith(run.World, n));
            Live(run, 365);
            var alive = run.World.Npcs.Where(n => n.IsAlive).ToList();
            var levels = alive.Select(n => Faith(run.World, n)).ToList();
            int Band(double level) => FaithMechanic.RulesOf(run.World)!.Levels.Count(b => level >= b.From);
            int top = FaithMechanic.RulesOf(run.World)!.Levels.Count;
            return (levels.Count(l => Band(l) == top), levels.Select(Band).Distinct().Count(), levels.Max() - levels.Min(), alive.Where(n => start.ContainsKey(n.Id)).Average(n => Faith(run.World, n) - start[n.Id]));
        }

        var seeds = new ulong[] { 275, 11, 280 };
        var years = new (int Fervent, int Bands, double Range, double Moved)[seeds.Length * 2];
        Parallel.For(0, years.Length, i => years[i] = Year(seeds[i / 2], limited: i % 2 == 0));
        var kept = years.Where((_, i) => i % 2 == 0).ToList();
        var without = years.Where((_, i) => i % 2 == 1).ToList();
        string table = $"com: {string.Join("; ", kept)} | sem: {string.Join("; ", without)}";
        Assert.All(kept, y => Assert.True(y.Bands >= 3 && y.Range >= 30, table));
        Assert.True(kept.Average(y => y.Moved) < 7, table);
        Assert.True(kept.Sum(y => y.Fervent) * 2 <= without.Sum(y => y.Fervent), table);
        Assert.True(without.Average(y => y.Moved) > 15, table);
    }

    // ---------------- o jogador, pela mesma regra ----------------

    /// <summary>Marina (o corpo do jogador) benze Rafael: o menu só oferece quando ele está doente, o dom encurta a doença, cobra o corpo dela e descansa; pelo painel de poderes vale a mesma regra.</summary>
    [Fact]
    public void The_player_blesses_the_sick_pays_with_the_body_and_the_gift_rests()
    {
        var (world, clock, _, _, marina, rafael) = Couple(body: true);
        SocialOption Bless() => SocialInteractions.OptionsFor(world, marina, rafael)!.Single(o => o.Id == "bless");
        Assert.Equal((false, "Rafael não está doente"), (Bless().Available, Bless().Reason));
        Beside(rafael, marina, 0);
        double rested = HomeLife.Value(world, marina, "sleep", Now(world))!.Value;
        var idle = PowerCommands.Use(world, Ctx(world), marina, "benzer", rafael.Id, null);
        Assert.False(idle.Value is { Applied: true }, "em quem está são o dom não faz nada");
        Assert.Contains("não tem doença", idle.Error ?? idle.Value!.Reason);
        Assert.Equal(rested, HomeLife.Value(world, marina, "sleep", Now(world))!.Value, 6); // e não cobra nem recarrega
        Assert.Equal(0, Assert.Single(FaithMechanic.ViewOf(world, marina, Now(world))!.Gifts!).ReadyInMs);
        Assert.DoesNotContain(SocialInteractions.OptionsFor(world, rafael, Who(world, "Paulo"))!, o => o.Id is "bless" or "ask-blessing"); // nenhum dos dois tem o dom

        Assert.True(Illness.Introduce(world, rafael, "cold", Now(world) - 12 * HourMs));
        long end = Illness.CaseOf(world, rafael)!.EndMs;
        foreach (var npc in new[] { marina, rafael }) npc.SetCurrentActionAtMs(ActionType.Idle, Now(world));
        Assert.True(Bless().Available, Bless().Reason);
        double sleep = HomeLife.Value(world, marina, "sleep", Now(world))!.Value;
        var start = SocialInteractions.Start(world, Ctx(world), marina, rafael, "bless");
        Assert.True(start.IsSuccess && start.Value!.Accepted, start.Error ?? start.Value!.Note);
        for (int i = 0; i < 3600 && Illness.CaseOf(world, rafael) is { EasedMs: 0 }; i++) clock.Tick(world, 500);

        var eased = Illness.CaseOf(world, rafael)!;
        Assert.True(eased.EasedMs > 0, "o dom aliviou");
        Assert.True(eased.EndMs < end - 6 * HourMs, $"a doença acaba antes: {(end - eased.EndMs) / (double)HourMs:0.0} h");
        Assert.True(sleep - HomeLife.Value(world, marina, "sleep", Now(world))!.Value > 15, "o corpo de quem benze paga");
        Assert.True(Tally(world, "relief") == 1 && Tally(world, "bless") >= 1);
        Assert.Equal((false, "Rafael já recebeu a bênção por esta doença"), (Bless().Available, Bless().Reason));

        var paulo = Who(world, "Paulo");
        Assert.True(Illness.Introduce(world, paulo, "cold", Now(world) - HourMs));
        Beside(paulo, marina, 0);
        Assert.Equal("o dom de Marina ainda se recupera", SocialInteractions.OptionsFor(world, marina, paulo)!.Single(o => o.Id == "bless").Reason);
        var gift = Assert.Single(FaithMechanic.ViewOf(world, marina, Now(world))!.Gifts!);
        Assert.True(gift is { Name: "Benzer", ReadyInMs: > 11 * HourMs and <= 12 * HourMs });
        Assert.Null(FaithMechanic.ViewOf(world, rafael, Now(world))!.Gifts);
    }

    /// <summary>O corpo conduzido só benze por ordem do jogador; com o livre-arbítrio ligado, ou sem ninguém o conduzindo (o controle), o motor o faz benzer como a qualquer um. O mesmo pedido, nas três situações.</summary>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    public void The_conducted_body_only_blesses_by_order_unless_free_will_is_on(bool conducted, bool freeWill, bool blesses)
    {
        var (world, clock, _, _, marina, rafael) = Couple(body: conducted, startHour: 10);
        Assert.Equal(conducted, marina.ControllerId is not null);
        if (conducted) CriticalNeeds.SetFreeWill(world, marina, freeWill);
        Assert.True(Illness.Introduce(world, rafael, "cold", Now(world) - 36 * HourMs));
        for (int i = 0; i < 5; i++) FaithMechanic.Practiced(world, rafael, "relief", Now(world));
        foreach (var npc in new[] { marina, rafael }) npc.SetCurrentActionAtMs(ActionType.Idle, Now(world));
        Beside(rafael, marina, 0);
        Assert.Equal(blesses, SocialGifts.TryInitiate(world, Ctx(world), rafael, SocialInteractions.CatalogOf(world)!, Now(world)));
        for (int i = 0; i < 3600 && Illness.CaseOf(world, rafael) is { EasedMs: 0 } && SocialInteractions.Active(rafael); i++) clock.Tick(world, 500);
        Assert.Equal(blesses, Illness.CaseOf(world, rafael)!.EasedMs > 0);
    }

    /// <summary>O pedido encontra quem benze com a bênção anterior vencida e ainda não assentada: assentá-la gasta o dom no meio da procura. O segundo ouve que o dom descansa, e a procura segue.</summary>
    [Fact]
    public void Asking_who_has_just_finished_blessing_another_settles_that_one_first()
    {
        int settled = 0;
        for (int hours = 24; hours < 36; hours++) // o sorteio da vontade é por doença
        {
            var (world, _, _, _, marina, rafael) = Couple(body: false, startHour: 10);
            var paulo = Who(world, "Paulo");
            foreach (var sick in new[] { paulo, rafael }) Assert.True(Illness.Introduce(world, sick, "cold", Now(world) - hours * HourMs));
            for (int i = 0; i < 5; i++) FaithMechanic.Practiced(world, rafael, "relief", Now(world));
            foreach (var npc in new[] { marina, paulo, rafael }) npc.SetCurrentActionAtMs(ActionType.Idle, Now(world));
            Beside(paulo, marina, 0);
            if (SocialInteractions.Start(world, Ctx(world), marina, paulo, "bless") is not { IsSuccess: true, Value.Accepted: true }) continue;
            foreach (var npc in new[] { marina, paulo }) // o prazo chega agora, e o evento dela ainda não correu
            {
                npc.SetBodyTask(npc.BodyTask! with { UntilMs = Now(world) });
                npc.Step(Now(world), 0, Now(world));
            }

            Assert.True(marina.BodyTask!.Doing);
            Beside(rafael, marina, 0);
            Assert.False(SocialGifts.TryInitiate(world, Ctx(world), rafael, SocialInteractions.CatalogOf(world)!, Now(world)));
            if (Illness.CaseOf(world, paulo)!.EasedMs == 0) continue; // o Rafael não quis pedir desta vez
            settled++;
            Assert.Equal(0, Illness.CaseOf(world, rafael)!.EasedMs);
        }

        Assert.True(settled > 0, "nenhum pedido chegou a assentar a bênção anterior");
    }

    /// <summary>Quem vai doente pedir a bênção vai embora com ela: não faz sala na casa dos outros, e a conversa de visita nem começa.</summary>
    [Fact]
    public void Who_went_sick_for_the_blessing_leaves_as_soon_as_it_is_given()
    {
        int seen = 0;
        foreach (ulong seed in new ulong[] { 275, 11, 280, 5, 7, 99 })
        {
            var run = Couple(body: false, seed: seed);
            var lucia = Who(run.World, "Dona Lúcia");
            Live(run, 1);
            Assert.True(Illness.Introduce(run.World, lucia, "cold", Now(run.World) - 24 * HourMs));
            long stop = Now(run.World) + 4 * DayMs;
            while (Now(run.World) < stop && Illness.CaseOf(run.World, lucia) is { SoughtMs: 0 }) run.Host.Cycle(run.Service);
            run.Host.SetAccelerated(false);
            run.Host.SetManualDelta(30_000);
            stop = Math.Min(stop, Now(run.World) + 3 * HourMs);
            bool inside = false;
            while (Now(run.World) < stop)
            {
                run.Host.Cycle(run.Service);
                bool now = run.World.Careers?.Visits?.Any(v => v.Visitor == lucia.Id.Value && v is { Purpose: not null, Stage: "inside" }) == true;
                if (now) Assert.True(lucia.BodyTask is null or { Use: "ask-blessing" }, $"fazia sala: {lucia.BodyTask?.Use}");
                if (inside && !now) break;
                inside = now;
            }

            if (!inside || Illness.CaseOf(run.World, lucia) is not { EasedMs: > 0 } c) continue; // nesta semente ela não foi, ou não houve bênção na visita
            seen++;
            Assert.InRange(Now(run.World) - c.EasedMs, 0, 2 * 60_000);
        }

        Assert.True(seen >= 2, $"só {seen} visitas com bênção");
    }

    /// <summary>O poder que veio de fora do cenário (um objeto, #305) não reescreve os genes de quem o segura: só quem o cenário dotou os tem explicados.</summary>
    [Fact]
    public void A_power_got_later_does_not_rewrite_the_genes()
    {
        var world = Couple(body: false).World;
        var (marina, rafael) = (Who(world, "Marina"), Who(world, "Rafael"));
        var locus = Assert.Single(PowerGenome.Layout(world.Extraordinary));
        Assert.Equal(1, PowerGenome.Dose(locus, PowerGenome.Of(world, marina))); // a dotada pelo cenário
        LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.Hold(world, rafael, ["benzer"], world.CurrentDate.TotalHours);
        Assert.Contains("benzer", world.CarrierOf(rafael.Id)!.PowerIds);
        Assert.Equal(0, PowerGenome.Dose(locus, PowerGenome.Of(world, rafael)));
    }

    /// <summary>Quem morre sai do livro da fé; a conta das práticas do mundo fica.</summary>
    [Fact]
    public void The_dead_leave_the_faith_ledger()
    {
        var world = Couple(body: false).World;
        var (paulo, rafael) = (Who(world, "Paulo"), Who(world, "Rafael"));
        foreach (var npc in new[] { paulo, rafael }) FaithMechanic.Practiced(world, npc, "pray", Now(world));
        string before = WorldSnapshot.CanonicalHash(world);
        LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Ctx(world), paulo, LivingWorld.Domain.History.WorldEventKind.Death);
        Assert.Equal([rafael.Id.Value], world.Faith!.Shifts.Select(s => s.Npc));
        Assert.Equal(2, Tally(world, "pray"));
        Assert.NotEqual(before, WorldSnapshot.CanonicalHash(world));
    }

    /// <summary>#1187, #1299: o personagem próprio não faz nada sem ordem, e benzer é dele: nem com o cuidado e o livre-arbítrio ligados o motor gasta o dom da Marina, venha dela ou do pedido do doente. Os mesmos dias com ela sem jogador (o controle) têm bênção.</summary>
    [Fact]
    public void The_own_character_never_blesses_without_an_order_even_with_care_and_free_will()
    {
        static int Blessings(bool own)
        {
            int asked = 0;
            for (int hours = 24; hours < 36; hours++) // o sorteio da vontade é por doença
                foreach (bool offers in new[] { true, false })
                {
                    var (world, _, _, _, marina, rafael) = Couple(body: own, startHour: 10);
                    if (own)
                    {
                        marina.MarkPlayerCharacter("alan");
                        marina.ChooseCare(true);
                        CriticalNeeds.SetFreeWill(world, marina, true);
                        Assert.True(BodyCare.IsOwn(marina));
                    }

                    Assert.True(Illness.Introduce(world, rafael, "cold", Now(world) - hours * HourMs));
                    foreach (var npc in new[] { marina, rafael })
                    {
                        FaithMechanic.Practiced(world, npc, "relief", Now(world));
                        npc.SetCurrentActionAtMs(ActionType.Idle, Now(world));
                    }

                    Beside(rafael, marina, 0);
                    if (SocialGifts.TryInitiate(world, Ctx(world), offers ? marina : rafael, SocialInteractions.CatalogOf(world)!, Now(world))) asked++;
                }

            return asked;
        }

        Assert.True(Blessings(own: false) > 0);
        Assert.Equal(0, Blessings(own: true));
    }

    /// <summary>#1187: o Rafael é o personagem próprio de quem joga, está gripado e crê, com quem benze em casa. Esperando a ordem, ninguém o benze nem o chama para rezar, e ele não sai, não dirige o
    /// carro da casa nem paga nada sozinho; com o cuidado ligado (o controle) a Marina o benze.</summary>
    [Fact]
    public void The_own_character_waiting_for_an_order_is_not_blessed_nor_called_to_pray_nor_taken_anywhere()
    {
        Run Own(bool cares)
        {
            var run = Couple(body: false);
            Assert.True(run.Service.Incarnate(run.World, run.Rafael.Id, "alan").IsSuccess);
            run.Rafael.MarkPlayerCharacter("alan");
            run.Rafael.ChooseCare(cares);
            Assert.Equal(!cares, BodyCare.Waits(run.World, run.Rafael));
            FaithMechanic.Practiced(run.World, run.Rafael, "relief", Now(run.World));
            FaithMechanic.Practiced(run.World, run.Marina, "relief", Now(run.World));
            return run;
        }

        bool Blessed(bool cares, int hours)
        {
            var run = Own(cares);
            Assert.True(Illness.Introduce(run.World, run.Rafael, "cold", Now(run.World) - hours * HourMs));
            Beside(run.Rafael, run.Marina, 0);
            foreach (var npc in new[] { run.Marina, run.Rafael }) npc.SetCurrentActionAtMs(ActionType.Idle, Now(run.World));
            return SocialGifts.TryInitiate(run.World, Ctx(run.World), run.Marina, SocialInteractions.CatalogOf(run.World)!, Now(run.World));
        }

        int willing = Enumerable.Range(24, 12).First(h => Blessed(cares: true, h)); // o sorteio da vontade é por doença: a primeira em que ela quer
        Assert.False(Blessed(cares: false, willing));

        var (world, clock, _, _, _, rafael) = Own(cares: false);
        Assert.True(Illness.Introduce(world, rafael, "cold", Now(world) - 24 * HourMs));
        rafael.SetCurrentActionAtMs(ActionType.Idle, Now(world));
        var prayers = SocialInteractions.CatalogOf(world)!.Interactions.Where(i => i.Gift is not null || i.Initiative is { FaithMin: > 0 }).Select(i => i.Id).ToHashSet();
        Assert.NotEmpty(prayers);
        for (int i = 0; i < 7 * 24 * 12; i++)
        {
            LivingWorld.Tests.Unit.Players.OwnCare1187Tests.KeepAlive(world, rafael);
            clock.Tick(world, 5 * 60_000);
            Assert.False(rafael.BodyTask is { Use: { } use } && prayers.Contains(use), $"{world.CurrentDate}: {rafael.BodyTask?.Use}");
            Assert.False(DailyCar.Drives(world, rafael), $"{world.CurrentDate}: saiu com o carro");
            Assert.True(PastimeOuting.Of(world, rafael) is null && !CareerWork.IsAway(world, rafael), $"{world.CurrentDate}: saiu");
        }

        Assert.Equal(0, Illness.CaseOf(world, rafael)?.SoughtMs ?? 0);
    }

    // ---------------- raro e herdado ----------------

    /// <summary>O dom de Marina está nos genes dela, passa a perto de metade dos filhos, e a gente de fora da família quase nunca nasce com ele.</summary>
    [Fact]
    public void The_gift_is_rare_and_runs_in_the_family()
    {
        var world = Couple(body: false).World;
        var layout = PowerGenome.Layout(world.Extraordinary);
        var locus = Assert.Single(layout);
        ulong mother = PowerGenome.Of(world, Who(world, "Marina")), father = PowerGenome.Of(world, Who(world, "Rafael"));
        Assert.Equal((1, 0), (PowerGenome.Dose(locus, mother), PowerGenome.Dose(locus, father)));
        int born = 0, stranger = 0;
        for (int i = 0; i < 1000; i++)
        {
            born += PowerGenome.Dose(locus, PowerGenome.Inherit(layout, mother, father, Sex.Female, world.Rng.OneShot($"filho-{i}"))) > 0 ? 1 : 0;
            stranger += PowerGenome.Dose(locus, PowerGenome.Inherit(layout, father, father, Sex.Female, world.Rng.OneShot($"outro-{i}"))) > 0 ? 1 : 0;
        }

        Assert.InRange(born, 440, 560);
        Assert.InRange(stranger, 0, 20);
    }

    // ---------------- mundo salvo ----------------

    /// <summary>Mundo salvo antes desta issue: sem o livro da fé, sem o que a visita procura e sem o alívio na doença, abre e segue igual ao que se salva hoje sem ninguém ter praticado.</summary>
    [Fact]
    public void A_world_saved_without_the_new_fields_reopens_the_same()
    {
        var run = Couple(body: false, seed: 275);
        var world = run.World;
        Assert.True(Illness.Introduce(world, run.Rafael, "cold", Now(world) - HourMs));
        string today = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("\"Faith\":{\"Shifts\"", today); // sem prática, nem o livro existe
        Assert.DoesNotMatch("\"(EasedMs|SoughtMs|Purpose)\":", today);

        run = Couple(body: false, seed: 275);
        world = run.World;
        bool visiting = false;
        for (int day = 0; day < 14 && !visiting; day++)
            Live(run, 1, w => visiting |= w.Faith is not null && w.Illness?.Cases.Any(c => c.SoughtMs > 0) == true);
        Assert.True(visiting);
        string saved = WorldSnapshot.Serialize(world);
        var same = WorldSnapshot.Deserialize(saved);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(same)); // o que é novo volta inteiro
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(Database(world))); // também do formato do banco
        Assert.Equal(Faith(world, Who(world, "Dona Lúcia")), Faith(same, Who(same, "Dona Lúcia")), 9);

        Assert.Equal(15, FaithMechanic.RulesOf(same)!.ShiftMax);
        var before = WorldSnapshot.Deserialize(Regex.Replace(saved, ",\"ShiftMax\":[0-9.]+", "")); // salvo antes do limite: a regra é a de então, e nada se perde ao reabrir
        Assert.Null(FaithMechanic.RulesOf(before)!.ShiftMax);
        Assert.DoesNotContain("\"ShiftMax\"", WorldSnapshot.Serialize(before));
        double lived = Faith(before, Who(before, "Paulo"));
        for (int i = 0; i < 2; i++) FaithMechanic.Practiced(before, Who(before, "Paulo"), "relief", Now(before));
        Assert.Equal(Math.Min(100, lived + 24), Faith(before, Who(before, "Paulo")), 6);

        var node = JsonNode.Parse(saved)!.AsObject();
        node.Remove("Faith");
        string old = Regex.Replace(node.ToJsonString(), "\"(EasedMs|SoughtMs)\":\\d+,?|,\"Purpose\":\"[^\"]*\"", "");
        var reopened = WorldSnapshot.Deserialize(Regex.Replace(old, ",}", "}"));
        Assert.Null(reopened.Faith);
        world.RestoreFaith(null);
        foreach (var c in world.Illness!.Cases) (c.EasedMs, c.SoughtMs) = (0, 0);
        foreach (var v in world.Careers?.Visits ?? []) v.Purpose = null;
        world.IllnessChanged();
        world.CareersChanged();
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(Database(reopened)));

        static WorldState Database(WorldState w) => LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(w, out _));
    }

    /// <summary>O gosto (<c>taste.faith</c>) pesa na escolha: sem ele as mesmas pessoas rezam bem menos, e quem mais crê é quem mais perde.</summary>
    [Theory]
    [InlineData(275)]
    [InlineData(11)]
    public void Faith_weighs_in_what_one_does_with_free_time(int seed)
    {
        long Prayers(bool taste)
        {
            var run = Couple(body: false, seed: (ulong)seed, edit: r =>
            {
                r["DayPlan"] = Plan(taste);
            });
            Live(run, 14);
            return Tally(run.World, "pray");
        }

        long with = Prayers(true), without = Prayers(false);
        Assert.True(with >= without * 1.25, $"com o gosto {with}, sem ele {without}");

        static JsonNode Plan(bool taste)
        {
            var root = JsonNode.Parse(Packs.PackFixtures.Sandbox)!.AsObject();
            Assert.True(HomeLifeLoader.Extend(root).IsSuccess);
            var plan = root["DayPlan"]!.DeepClone();
            foreach (var item in plan["pastimes"]!["items"]!.AsArray())
                if (!taste && item!["taste"] is JsonObject liking) liking.Remove("faith");
            return plan;
        }
    }

    [Fact]
    public void A_wrong_taste_for_faith_is_named() => Refused("taste.faith", root =>
    {
        Assert.True(HomeLifeLoader.Extend(root).IsSuccess);
        root["DayPlan"]!["pastimes"]!["items"]!.AsArray().Single(i => i!["id"]!.ToString() == "pray")!["taste"]!["faith"] = 101;
    });

    // ---------------- o dado, validado na borda ----------------

    [Theory]
    [InlineData("Faith.base", "base", "101")]
    [InlineData("Faith.jitter", "jitter", "-1")]
    [InlineData("Faith.perYear", "perYear", "9")]
    [InlineData("Faith.fromAge", "fromAge", "1.5")]
    [InlineData("Faith.driftPerDay", "driftPerDay", "-2")]
    [InlineData("Faith.shiftMax", "shiftMax", "0")]
    [InlineData("Faith.shiftMax", "shiftMax", "101")]
    [InlineData("Faith.traits.devotion", "traits", "{\"devotion\": 4}")]
    [InlineData("Faith.practices.juggle", "practices", "{\"juggle\": 4}")]
    [InlineData("Faith.levels", "levels", "[]")]
    [InlineData("Faith.levels[0].from", "levels", "[{\"from\": 10, \"label\": \"x\"}]")]
    [InlineData("Faith.levels[1].from", "levels", "[{\"from\": 0, \"label\": \"x\"}, {\"from\": 0, \"label\": \"y\"}]")]
    [InlineData("Faith.levels[0].label", "levels", "[{\"from\": 0, \"label\": \"\"}]")]
    public void A_wrong_faith_field_is_named(string path, string field, string value) =>
        Refused(path, root => root["Faith"] = Block(f => f[field] = JsonNode.Parse(value)));

    [Theory]
    [InlineData("gift.power", "power", "\"voar\"")]
    [InlineData("gift.by", "by", "\"nobody\"")]
    [InlineData("gift.will", "will", "null")]
    [InlineData("gift.feltAbove", "feltAbove", "200")]
    [InlineData("gift.visitM", "visitM", "-3")]
    [InlineData("gift.texts.notSick", "texts", "{}")]
    public void A_wrong_gift_field_is_named(string path, string field, string value) => Refused(path, root =>
    {
        var social = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.DeepClone().AsObject();
        social["categories"]!.AsArray().Add(Catalog()["Social"]!["categories"]![0]!.DeepClone());
        foreach (var item in Catalog()["Social"]!["interactions"]!.AsArray()) social["interactions"]!.AsArray().Add(item!.DeepClone());
        social["interactions"]!.AsArray().Single(i => i!["id"]!.ToString() == "ask-blessing")!["gift"]![field] = JsonNode.Parse(value);
        root["Social"] = social;
    });

    private static void Refused(string path, Action<JsonObject> edit)
    {
        var root = SandboxFixtures.Parse();
        edit(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(path, loaded.Error);
    }

    /// <summary>O bloco <c>Extraordinary</c> do cenário manda: desligado nele, o catálogo não liga o dom, e as famílias que o citam ainda carregam; e um poder próprio convive com o do catálogo.</summary>
    [Fact]
    public void The_scenario_block_wins_over_the_catalog()
    {
        var off = Couple(body: false, edit: r => r["Extraordinary"] = new JsonObject { ["Enabled"] = false, ["Prevalence"] = 0, ["Descriptors"] = new JsonArray() }).World;
        Assert.False(off.Extraordinary.Enabled);
        Assert.Contains(off.Extraordinary.Descriptors, d => d.Id == "benzer");
        var marina = Who(off, "Marina");
        Assert.DoesNotContain(SocialInteractions.OptionsFor(off, marina, Who(off, "Rafael"))!, o => o.Id == "bless");
    }
}
