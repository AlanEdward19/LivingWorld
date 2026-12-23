using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#495 e #493 (AD-355): o vai e volta do Seu Tomás entre a casa e o largo e a Helena em pé na rua a 2 células de casa. Três assimetrias da decisão de folga perto de casa: a necessidade que
/// a casa não atende (a água cortada) chamava para casa; a opção do mercado só existia com alguém em casa (a visão do tick do <see cref="MarketIndex"/>); e o lugar recém-achado vazio seguia no sorteio
/// do bloco. A Helena recolhida (luto) "ficava onde estava", e onde estava era a rua.</summary>
public class IdleSquare495Tests
{
    private static long Now(Run run) => run.World.CurrentDate.TotalMilliseconds;

    [Theory]
    [InlineData(100)]
    [InlineData(0)] // a saúde a 0 do achado: em perigo, a regra é a mesma
    public void With_the_water_cut_the_unwashed_body_does_not_call_him_home_from_the_square(int health)
    {
        bool CallsHome(bool cut)
        {
            var run = Couple(body: false, 13, 99);
            var tomas = run.World.Npcs.Single(n => n.Name == "Seu Tomás");
            tomas.SetHealth(health);
            if (cut) run.World.Careers!.Bills.Single(b => b.Bill == "agua" && b.Household == tomas.Household!.Value.Value).Cut = true;
            tomas.MoveTo(run.World.FindCity(tomas.City)!.Location, run.World.CurrentDate.TotalHours);
            HomeLife.Add(run.World, tomas, "hygiene", -100, Now(run));
            return BehaviorDecisionSystem.CareCallsHome(run.World, tomas, Now(run));
        }

        Assert.True(CallsHome(cut: false)); // controle: com água, a higiene no zero o leva para o banho em casa
        Assert.False(CallsHome(cut: true)); // o achado (semente 99, dia 55): a água cortada, o banho e o vaso parados; ia para casa e voltava ao largo a cada 10 min
    }

    /// <summary>A mesma regra no corpo livre do jogador (#272): fora de casa com a bexiga crítica, volta para o vaso de casa; com a água cortada (o vaso parado), a bexiga não o chama para casa.</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(false)]
    [InlineData(true)]
    public void With_the_water_cut_the_free_body_is_not_called_home_by_the_bladder(bool cut)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 271;
        root["StartHour"] = 10;
        var (world, clock) = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var service = new PlayerService(new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", 250).IsSuccess);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
        var workplace = world.FindBuilding(world.FindWorkplace(new WorkplaceId(world.Careers!.JobOf(rafael.Id.Value)!.Employer))!.Building!.Value)!;
        Assert.True(service.Go(world, "alan", null, null, null, workplace.Id.Value, "Longe").IsSuccess);
        for (int i = 0; i < 40 * 60 * 4 && PlayerTasks.Of(world, marina) is not null; i++) clock.Tick(world, 250);
        if (cut) world.Careers.Bills.Single(b => b.Bill == "agua" && b.Household == marina.Household!.Value.Value).Cut = true;
        long now = world.CurrentDate.TotalMilliseconds;
        HomeLife.Add(world, marina, "thirst", 100, now); // a sede da procura (88) também chama para casa (a água de beber não é cortada): fora da medida
        HomeLife.Add(world, marina, "bladder", 10 - HomeLife.Value(world, marina, "bladder", now)!.Value, now);

        bool calledHome = false;
        for (int i = 0; i < 20 * 60 * 4 && !calledHome; i++)
        {
            clock.Tick(world, 250);
            calledHome = world.Careers.Notices.Any(n => n.Npc == marina.Id.Value && n.Kind == CriticalNeeds.AutoKind && n.Text.Contains("precisa cuidar de si"));
        }

        Assert.Equal(!cut, calledHome); // com água, a bexiga a leva ao vaso de casa (#272); com a água cortada, ia para casa e o vaso parado não a atendia
    }

    /// <summary>Montado, sementes 1–10 às 6, 9, 12 e 15 h: a casa vazia (quem estava nela vai para longe) e o Seu Tomás no largo; depois o mesmo Seu Tomás em casa. A folga dos dois
    /// lugares é a mesma (ou ficar onde está). Antes, o mercado perto de casa só entrava na conta com alguém nela (a visão do tick do índice): o mesmo sorteio do bloco dava o largo de casa e a casa do largo.</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(100)]
    [InlineData(0)] // a saúde a 0 do achado
    public void The_free_time_choice_is_the_same_at_home_and_on_the_square_with_nobody_at_home(int health)
    {
        var differ = new List<string>();
        foreach (ulong seed in Enumerable.Range(1, 10).Select(x => (ulong)x)) // vários sorteios de bloco (a pessoa e o bloco de 6 h são a chave)
            for (int hour = 6; hour <= 15; hour += 3)
            {
                var run = Couple(body: false, hour, seed);
                var world = run.World;
                var tomas = world.Npcs.Single(n => n.Name == "Seu Tomás");
                tomas.SetHealth(health);
                long nowMs = world.CurrentDate.TotalMilliseconds;
                foreach (var builtin in new[] { "hunger", "thirst" }) tomas.SetBuiltinNeedAtMs(builtin, 100, nowMs);
                foreach (var need in tomas.ExtraNeeds!.Keys.ToList()) tomas.SetExtraNeed(need, new LazyNeed(100, nowMs, tomas.ExtraNeeds[need].DecayRatePerHour)); // #508: tudo em dia: a casa não o chamaria de volta (o teste compara o sorteio da folga)
                tomas.SetWardrobe(null); // #961: nem o casaco: com o frio à frente (semente 7, 15 h) a casa também o chamaria
                var square = world.FindCity(tomas.City)!.Location;
                var home = world.FindHousehold(tomas.Household!.Value)!.Location;
                long at = world.CurrentDate.TotalHours;
                foreach (var n in world.Npcs) if (n.IsAlive && n.CurrentLocation == home && n != tomas) n.MoveTo(new CellCoord(1, 1), at); // longe dele (no largo seriam companhia)
                tomas.MoveTo(square, at);
                Assert.DoesNotContain(world.Npcs, n => n.IsAlive && n.CurrentLocation == home); // a pré-condição: ninguém em casa

                var there = BehaviorDecisionSystem.OutingDestinationOf(world, tomas, ActionType.Idle, MarketIndex.BuildForTick(world));
                tomas.MoveTo(home, at);
                Assert.False(LivingWorld.Simulation.Objects.SocialOuting.CalledBackSoon(world, tomas, nowMs), $"{seed}/{hour} h: a casa o chamaria de volta"); // a pré-condição (#508)
                var fromHome = BehaviorDecisionSystem.OutingDestinationOf(world, tomas, ActionType.Idle, MarketIndex.BuildForTick(world));
                if (there is not null && there != fromHome) differ.Add($"{seed}/{hour} h: no largo {there}, em casa {fromHome}");
            }

        Assert.True(differ.Count == 0, string.Join("; ", differ)); // o achado (semente 11, dia 9, 06:05): no largo, a casa; em casa, o largo. Sem a regra, 8 dos 40 diferem (2/12, 3/12, 3/15, 5/6, 6/12, 6/15, 9/6, 9/9)
    }

    [Fact]
    public void The_place_she_just_found_empty_is_not_sought_again_in_the_next_hours()
    {
        var run = Couple(body: false, 13, 99);
        var tomas = run.World.Npcs.Single(n => n.Name == "Seu Tomás");
        var square = run.World.FindCity(tomas.City)!.Location;
        long now = Now(run), hour = WorldMillis.PerHour;
        (run.World.Careers!.OutingsSeen ??= []).Add(new OutingSeen { Npc = tomas.Id.Value, X = square.X, Y = square.Y, AloneSinceMs = now - hour, GaveUpMs = now - hour / 2 });

        Assert.Equal(0, SocialOuting.Belief(run.World, tomas, square, now)); // antes 0.15: o sorteio do bloco ainda caía no largo vazio a cada volta para casa
        Assert.Equal(0.15, SocialOuting.Belief(run.World, tomas, square, now + 24 * hour), 3); // amanhã a essa hora, a lembrança de sempre (emptyFactor)
    }

    /// <summary>Montado: a Helena de luto (recolhida) fora de casa, no largo, na hora da folga: a folga dela é a volta para casa; em casa, fica. Antes, "fica onde está" era a rua (até 105 min a 2 células de casa).
    /// A mesma regra para quem está em perigo (saúde 0).</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(0)]
    public void Withdrawn_by_grief_away_from_home_her_free_time_is_the_way_home(int health)
    {
        var run = Couple(body: false, 13, 99);
        var world = run.World;
        var helena = world.Npcs.Single(n => n.Name == "Helena");
        helena.SetHealth(health);
        LivingWorld.Simulation.Cognition.PsycheMechanic.Feel(world, helena, world.CurrentDate.TotalHours, new LivingWorld.Domain.Cognition.LifeEventImpact(80, Grief: 1.0));
        Assert.True(LivingWorld.Simulation.Cognition.PsycheMechanic.SocialWithdrawal(world, helena, world.CurrentDate.TotalHours) > 0); // a pré-condição: recolhida
        var home = world.FindHousehold(helena.Household!.Value)!.Location;
        helena.MoveTo(world.FindCity(helena.City)!.Location, world.CurrentDate.TotalHours);
        Assert.Equal(home, BehaviorDecisionSystem.OutingDestinationOf(world, helena, ActionType.Idle, MarketIndex.BuildForTick(world))); // antes: null (fica no largo, na rua)
        helena.MoveTo(home, world.CurrentDate.TotalHours);
        Assert.Null(BehaviorDecisionSystem.OutingDestinationOf(world, helena, ActionType.Idle, MarketIndex.BuildForTick(world))); // em casa, fica
    }

    /// <summary>A maior espera seguida (min) da Helena sozinha na rua (acordada, fora do turno, das idas e das saídas fora do mapa, fora de prédio e de casa, sem ninguém ao alcance).</summary>
    internal static long LongestAloneMin(ulong seed, int days) => Measure(seed, days).HelenaMaxMin;

    [Fact]
    [Trait("Speed", "Slow")]
    public void Helena_withdrawn_does_not_stand_alone_in_the_street_by_her_door()
    {
        // antes 105 na 99 (dia 32, 13,17, recolhida pelo luto); com a #499 (o Seu Tomás dispensado da loja sem caixa) a 99 não chega mais lá e a 11 chega a 150 (dia 46, 13,17): as duas.
        // A desistência no largo é aos 20 min
        long longest = Math.Max(LongestAloneMin(99, 40), LongestAloneMin(11, 50));
        Assert.True(longest <= 30, $"maior espera sozinha na rua: {longest} min");
    }

    internal sealed record Sixty(int SquareTrips, int SquareWorstDay, long WorstDay, long HelenaMaxMin, long HelenaSumMin, string HelenaWorstAt);

    /// <summary>Sandbox de <paramref name="days"/> dias: as idas e voltas ao largo do Seu Tomás (total, pior dia) e a Helena parada sozinha na rua (maior espera e soma, em min).</summary>
    internal static Sixty Measure(ulong seed, int days, Action<System.Text.Json.Nodes.JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var tomas = run.World.Npcs.Single(n => n.Name == "Seu Tomás");
        var helena = run.World.Npcs.Single(n => n.Name == "Helena");
        var square = run.World.FindCity(tomas.City)!.Location;
        var perDay = new Dictionary<long, int>();
        var prev = tomas.CurrentLocation;
        long last = Now(run), since = -1, longest = 0, sum = 0;
        string worstAt = "";
        Live(run, days, world =>
        {
            var at = tomas.CurrentLocation;
            long now = world.CurrentDate.TotalMilliseconds;
            if (at != prev && (at == square || prev == square))
            {
                long day = now / WorldMillis.PerHour / 24;
                perDay[day] = perDay.GetValueOrDefault(day) + 1;
            }
            prev = at;
            var home = world.FindHousehold(helena.Household!.Value)!;
            bool alone = helena.IsAlive && helena.CurrentAction is not (ActionType.Sleep or ActionType.Work or ActionType.Travel) && !CareerWork.IsAway(world, helena)
                && PlayerGround.InsideBuilding(world, helena) is null && helena.CurrentLocation != home.Location && !SocialInteractions.AnyoneInReach(world, helena);
            // #349: a amostra é de 5 em 5 min; quem viu alguém passar entre duas delas recomeçou a espera (o olhar do motor, <c>AloneSinceMs</c>) e só vale com alguém perto de fato (o Seu Joaquim chegando ao posto)
            if (alone && since >= 0 && world.Careers?.OutingsSeen?.Find(s => s.Npc == helena.Id.Value && s.X == helena.CurrentLocation.X && s.Y == helena.CurrentLocation.Y) is { } seen && seen.AloneSinceMs > since
                && world.Npcs.Any(n => n != helena && n.IsAlive && !CareerWork.IsAway(world, n) && Math.Max(Math.Abs(n.CurrentLocation.X - helena.CurrentLocation.X), Math.Abs(n.CurrentLocation.Y - helena.CurrentLocation.Y)) <= 3))
            {
                longest = Math.Max(longest, last - since);
                sum += last - since;
                since = last;
            }
            else if (alone && since < 0) since = last;
            else if (!alone && since >= 0)
            {
                long span = last - since;
                sum += span;
                if (span > longest)
                {
                    longest = span;
                    long mm = since / 60_000 % (24 * 60);
                    worstAt = string.Create(CultureInfo.InvariantCulture, $"d{since / WorldMillis.PerHour / 24} {mm / 60:00}:{mm % 60:00} {helena.CurrentLocation.X},{helena.CurrentLocation.Y}");
                }
                since = -1;
            }
            last = now;
        });
        var worst = perDay.Count == 0 ? default : perDay.MaxBy(kv => kv.Value);
        return new Sixty(perDay.Values.Sum(), worst.Value, worst.Key, longest / 60_000, sum / 60_000, worstAt);
    }

    /// <summary>A medida da issue (sem asserção): 60 dias × 8 sementes. Só roda com <c>LW_495_MEASURE=1</c> (saída em <c>LW_495_OUT</c>).</summary>
    [Fact]
    [Trait("Category", "Perf")]
    public void Measure_sixty_days_eight_seeds()
    {
        if (Environment.GetEnvironmentVariable("LW_495_MEASURE") != "1") return;
        var lines = new List<string>();
        foreach (ulong seed in (Environment.GetEnvironmentVariable("LW_495_SEEDS") ?? "7,11,99,275,5,42,123,280").Split(',').Select(ulong.Parse))
        {
            var m = Measure(seed, 60);
            lines.Add($"semente {seed}: Tomás largo {m.SquareTrips} / pior dia {m.SquareWorstDay} (d{m.WorstDay}) | Helena na rua máx {m.HelenaMaxMin} min ({m.HelenaWorstAt}) soma {m.HelenaSumMin} min");
        }
        File.WriteAllText(Environment.GetEnvironmentVariable("LW_495_OUT") ?? "measure495.txt", string.Join('\n', lines) + '\n');
    }

    /// <summary>A vila de código (100 pessoas), 10 dias, sementes 1–6: vivos, mortos, fome e companhia média dos vivos no fim, as horas de fome crítica (abaixo de 20) e as horas de adulto acordado fora de casa
    /// e do turno sem ninguém ao alcance. Só roda com <c>LW_495_VILLAGE=1</c>.</summary>
    [Fact]
    [Trait("Category", "Perf")]
    public void Measure_code_village()
    {
        if (Environment.GetEnvironmentVariable("LW_495_VILLAGE") != "1") return;
        var lines = new List<string>();
        foreach (ulong seed in new ulong[] { 1, 2, 3, 4, 5, 6 })
        {
            var (world, clock) = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(seed);
            double hungry = 0, alone = 0;
            for (int h = 0; h < 10 * world.Calendar.HoursPerDay; h++)
            {
                clock.Run(world, 1);
                long th = world.CurrentDate.TotalHours;
                foreach (var npc in world.AliveNpcIndex.Alive)
                {
                    if (npc.HungerAt(th) < 20) hungry++;
                    if (npc.AgeYears(world.CurrentDate) >= 16 && npc.CurrentAction is not (ActionType.Sleep or ActionType.Work or ActionType.Travel)
                        && npc.Household is { } hh && world.FindHousehold(hh) is { IsHomeless: false } home && npc.CurrentLocation != home.Location && !SocialInteractions.AnyoneInReach(world, npc)) alone++;
                }
            }
            var alive = world.AliveNpcIndex.Alive;
            long t = world.CurrentDate.TotalHours;
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"semente {seed}: vivos {alive.Count} mortos {world.Npcs.Count(n => !n.IsAlive)} fome média {alive.Average(n => n.HungerAt(t)):F1} social médio {alive.Average(n => n.SocialAt(t)):F1} horas de fome crítica {hungry} sozinho fora de casa {alone} h"));
        }
        File.WriteAllText(Environment.GetEnvironmentVariable("LW_495_OUT") ?? "village495.txt", string.Join('\n', lines) + '\n');
    }
}
