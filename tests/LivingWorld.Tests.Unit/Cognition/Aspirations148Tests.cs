using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Cognition.Aspirations;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition.Aspirations;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Tests.Shared.Cities;
using LivingWorld.Tests.Shared.Cognition;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#148: a aspiração sai do estado da pessoa, organiza o dia abaixo do corpo, acaba com causa e fica na biografia.</summary>
public class Aspirations148Tests
{
    private const string Village = "vila-pequena";

    private sealed class Log : IWorldEventSink
    {
        public readonly List<WorldEvent> All = [];
        public void Record(WorldEvent evt) => All.Add(evt);
    }

    private static JsonObject Block(JsonObject root) => root[DefaultAspirations.Block]!.AsObject();

    private static JsonObject Type(JsonObject root, string id) =>
        Block(root)["Types"]!.AsArray().Select(t => t!.AsObject()).First(t => t["Id"]!.ToString() == id);

    /// <summary>Só o tipo pedido, querido por todo mundo.</summary>
    private static Action<JsonObject> EveryoneWants(string id, Action<JsonObject>? edit = null) => root =>
    {
        var only = Type(root, id).DeepClone().AsObject();
        only["Base"] = 10;
        edit?.Invoke(only);
        Block(root)["Types"] = new JsonArray(only);
    };

    private static string Hash(Action<JsonObject>? edit, int days, ulong seed = 5)
    {
        var (world, clock) = MenuWorlds.Load(Village, seed, edit);
        clock.Run(world, days * world.Calendar.HoursPerDay);
        return WorldSnapshot.CanonicalHash(world);
    }

    [Fact]
    public void Without_the_block_or_with_no_types_the_world_is_the_same_and_with_it_is_another()
    {
        string off = Hash(AspirationProbe.Without, 45);
        Assert.Equal(off, Hash(root => Block(root)["Types"] = new JsonArray(), 45));
        Assert.NotEqual(off, Hash(null, 45));
    }

    [Fact]
    public void The_same_seed_gives_the_same_aspirations_across_a_save()
    {
        var (a, clock) = MenuWorlds.Load(Village, 5);
        clock.Run(a, 40 * a.Calendar.HoursPerDay);
        Assert.Contains(a.AliveNpcIndex.Alive, n => n.Aspiration?.Id is not null);
        var b = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a));
        clock.Run(a, 40 * a.Calendar.HoursPerDay);
        MenuWorlds.Load(Village, 5).Clock.Run(b, 40 * b.Calendar.HoursPerDay);
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
    }

    [Theory]
    [InlineData("Goal", "\"Fly\"", "Goal")]
    [InlineData("Traits", "{\"Courage\": 1}", "Traits.Courage")]
    [InlineData("Lived", "{\"Famine\": 99}", "Lived.Famine")]
    [InlineData("Target", "0", "Target")]
    [InlineData("ExtraHours", "9", "ExtraHours")]
    [InlineData("GiveUpYears", "0", "GiveUpYears")]
    [InlineData("MarryLater", "2", "MarryLater")]
    [InlineData("Pushh", "1", "Pushh")]
    public void A_bad_field_is_refused_by_name(string field, string value, string named)
    {
        var root = JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor(Village))!.AsObject();
        Type(root, "master")[field] = JsonNode.Parse(value);
        var parsed = DefaultAspirations.Parse(root[DefaultAspirations.Block]);
        Assert.False(parsed.IsSuccess);
        Assert.StartsWith("Aspirations", parsed.Error);
        Assert.Contains(named, parsed.Error);
    }

    /// <summary>Quem quer o que nunca vai ter (o topo do ofício, com seis horas a mais por dia no posto) e está com a despensa vazia come: o corpo passa na frente.</summary>
    [Fact]
    public void An_unattainable_aspiration_never_beats_an_empty_pantry()
    {
        var (world, clock) = MenuWorlds.Load(Village, 3, EveryoneWants("master", t => { t["Target"] = 100; t["ExtraHours"] = 6; t["GiveUpYears"] = 100; }));
        int day = world.Calendar.HoursPerDay;
        clock.Run(world, 35 * day);
        var strivers = world.AliveNpcIndex.Alive.Where(n => n.Aspiration is { ExtraHours: 6 } && n.Employer is not null).Take(5).ToList();
        Assert.NotEmpty(strivers);
        foreach (var home in strivers.Select(n => world.FindHousehold(n.Household!.Value)!).Distinct())
            foreach (var (resource, amount) in home.Stock.ToList()) home.Withdraw(resource, amount);

        var ate = new HashSet<long>();
        int starved = 0;
        for (int h = 0; h < 6 * day; h++)
        {
            clock.Run(world, 1);
            foreach (var npc in strivers)
            {
                if (npc.CurrentAction is ActionType.Eat) ate.Add(npc.Id.Value);
                if (npc.HungerZeroSinceTick is { } since && world.CurrentDate.TotalHours - since > 2 * day) starved++;
            }
        }
        Assert.Equal(strivers.Count, ate.Count);
        Assert.Equal(0, starved);
    }

    /// <summary>As horas a mais existem no dia de verdade: quem quer dominar o ofício fica mais tempo no posto que os mesmos vizinhos sem a meta.</summary>
    [Fact]
    public void Who_wants_to_master_the_trade_stays_longer_at_work()
    {
        double Hours(Action<JsonObject> edit)
        {
            double worked = 0; // quatro vilas somadas: numa só, o acaso das semanas medidas pesa tanto quanto a meta
            int people = 0; // só quem quer dominar um ofício e tem posto: a obra da casa e a horta de quem não tem emprego não contam
            for (ulong seed = 3; seed <= 6; seed++)
            {
                var (world, clock) = MenuWorlds.Load(Village, seed, edit);
                clock.Run(world, 35 * world.Calendar.HoursPerDay);
                for (int h = 0; h < 14 * world.Calendar.HoursPerDay; h++)
                {
                    clock.Run(world, 1);
                    foreach (var n in world.AliveNpcIndex.Alive)
                    {
                        if (n.Employer is null || n.Aspiration?.Id != "master") continue;
                        people++;
                        if (n.CurrentAction == ActionType.Work) worked++;
                    }
                }
            }
            return worked * 24 / people;
        }

        double with = Hours(EveryoneWants("master", t => { t["Target"] = 100; t["ExtraHours"] = 2; }));
        double without = Hours(EveryoneWants("master", t => { t["Target"] = 100; t["ExtraHours"] = 0; }));
        Assert.True(with > without * 1.1, $"{with:0.00} horas de posto por dia contra {without:0.00}");
    }

    /// <summary>Quem quer viver noutro lugar larga o emprego e parte, e isso é ter conseguido; os mesmos vizinhos querendo outra coisa ficam no emprego que têm.</summary>
    [Fact]
    public void Who_wants_another_place_quits_the_job_and_goes()
    {
        (int Left, int Achieved) Leavers(string id)
        {
            var (world, loaded) = MenuWorlds.Load(Village, 5, EveryoneWants(id, t => { t["GiveUpYears"] = 100; t["Push"] = 10; t["MarryLater"] = 1; }));
            var log = new Log();
            var clock = new WorldClock(loaded.Systems, sink: log);
            clock.Run(world, 35 * world.Calendar.HoursPerDay);
            var employed = world.AliveNpcIndex.Alive.Where(n => n.Employer is not null).Select(n => n.Id.Value).ToHashSet();
            clock.Run(world, 360 * world.Calendar.HoursPerDay);
            var left = world.Npcs.Where(n => n.Emigrated && employed.Contains(n.Id.Value)).ToList();
            Assert.All(left, n => Assert.Null(n.Employer));
            return (left.Count, log.All.Count(e => e.Kind == WorldEventKind.AspirationEnded && e.Payload.Contains("|achieved|left|", StringComparison.Ordinal)));
        }

        var (went, got) = Leavers("leave-town");
        Assert.True(went > 0 && got >= went, $"{went} largaram o emprego, {got} conseguiram");
        Assert.Equal((0, 0), Leavers("savings"));
    }

    /// <summary>Quem quer outra coisa antes deixa o casamento para depois: com o adiamento inteiro ninguém começa a namorar; sem ele, os mesmos vizinhos começam.</summary>
    [Fact]
    public void Who_puts_the_trade_first_does_not_court_this_year()
    {
        int Courtships(double later)
        {
            var (world, clock) = MenuWorlds.Load(Village, 5, EveryoneWants("master", t => { t["Target"] = 100; t["GiveUpYears"] = 100; t["MarryLater"] = later; }));
            clock.Run(world, 35 * world.Calendar.HoursPerDay); // a primeira pesagem cai espalhada em 30 dias
            var single = world.AliveNpcIndex.Alive.Where(n => n.Aspiration?.Id is not null && n.CourtingWith is null && n.Spouse is null).Select(n => n.Id.Value).ToHashSet();
            Assert.NotEmpty(single);
            var began = new HashSet<long>();
            for (int d = 0; d < 360; d++)
            {
                clock.Run(world, world.Calendar.HoursPerDay);
                foreach (var npc in world.AliveNpcIndex.Alive) if (npc.CourtingWith is not null && single.Contains(npc.Id.Value)) began.Add(npc.Id.Value);
            }
            return began.Count;
        }

        Assert.True(Courtships(0) > 0);
        Assert.Equal(0, Courtships(1));
    }

    /// <summary>#192: o costume de esperar a idade e a vontade de casar depois não somam atraso: vale o maior dos dois, nunca o produto.</summary>
    [Theory]
    [InlineData(0.4, 1.0, 0.6)] // sem o costume (ou já em idade): só a aspiração
    [InlineData(0.4, 0.8, 0.6)] // o costume deixa 80%: ela tira só o que falta para 60%, e não 40% de 80%
    [InlineData(0.4, 0.3, 0.3)] // o costume já segura mais: ela não tira nada
    [InlineData(0.8, 0.5, 0.2)]
    [InlineData(0.4, 0.0, 0.0)]
    public void The_custom_of_marrying_late_and_the_wish_to_put_it_off_do_not_add_up(double later, double early, double left) =>
        Assert.Equal(left, early * (1 - Aspirations.MarryLaterOver(later, early)), 9);

    [Fact]
    public void The_end_is_remembered_with_pride_or_frustration_and_told_in_the_biography_with_its_cause()
    {
        // metas de um lado e do outro da falsificação: uma que todos alcançam (um salário no bolso) e uma que ninguém alcança a tempo
        foreach (var (target, outcome, memory) in new[] { (0.01, "achieved", LifeEventKind.AspirationAchieved), (900_000.0, "abandoned", LifeEventKind.AspirationAbandoned) })
        {
            var probe = AspirationProbe.Load(Village, 5, EveryoneWants("savings", t => { t["Target"] = target; t["GiveUpYears"] = 0.1; }));
            // quem já tem o dinheiro não o deseja: a meta fácil começa com o bolso vazio
            if (outcome == "achieved") foreach (var npc in probe.World.AliveNpcIndex.Alive) npc.TryDebitWallet(npc.Wallet);
            var before = probe.World.AliveNpcIndex.Alive.ToDictionary(n => n.Id.Value, n => n.Personality.Ambition);
            probe.Clock.Run(probe.World, 100 * probe.World.Calendar.HoursPerDay);

            var end = probe.Events.First(e => e.Kind == WorldEventKind.AspirationEnded);
            var f = end.Payload.Split('|');
            Assert.Equal(outcome, f[2]);
            Assert.False(string.IsNullOrEmpty(f[3]));
            var formed = probe.Events.Single(e => e.EventId == end.CauseEventId);
            Assert.Equal(WorldEventKind.AspirationFormed, formed.Kind);
            Assert.Equal(f[0], formed.Payload.Split('|')[0]);

            var who = new NpcId(long.Parse(f[0]));
            var person = probe.World.FindNpc(who)!;
            Assert.Contains(person.Psyche!.Memories, m => m.Kind == memory);
            Assert.Equal(outcome == "achieved", person.Personality.Ambition > before[who.Value]);
            Assert.Contains(NpcBiographyQuery.Timeline(probe.World, who).Value!, fact => fact.Kind == WorldEventKind.AspirationEnded && fact.Payload.Contains(f[3]));
        }
    }

    /// <summary>Enquanto alguém conduz o corpo, a vontade dele não decide nada: não apressa nem adia o casamento, não o faz partir nem abrir negócio, e não muda sozinha.
    /// Solto, volta a valer a mesma.</summary>
    [Theory]
    [InlineData("family", AspirationGoal.Family)]
    [InlineData("leave-town", AspirationGoal.Move)]
    [InlineData("own-shop", AspirationGoal.Workshop)]
    public void A_driven_body_does_not_act_on_what_it_wants(string id, AspirationGoal goal)
    {
        var probe = AspirationProbe.Load(Village, 5, EveryoneWants(id, t => { t["Push"] = 10; t["MarryLater"] = 1; t["GiveUpYears"] = 100; }));
        probe.Clock.Run(probe.World, 35 * probe.World.Calendar.HoursPerDay);
        var world = probe.World;
        // metade da vila conduzida, a outra metade serve de controle
        var wanting = world.AliveNpcIndex.Alive.Where(n => n.Aspiration?.Id == id && n.Spouse is null && n.CourtingWith is null).ToList();
        if (goal != AspirationGoal.Family) wanting = world.AliveNpcIndex.Alive.Where(n => n.Aspiration?.Id == id).ToList();
        Assert.True(wanting.Count >= 2, $"{wanting.Count} querem {id}");
        var driven = wanting.Where((_, i) => i % 2 == 0).ToList();
        foreach (var npc in driven)
        {
            Assert.True(Aspirations.Wants(world, npc, goal) && Aspirations.Push(world, npc, goal) == 11 && Aspirations.PutsOffMarriage(world, npc));
            Assert.True(npc.Incarnate("quem-conduz").IsSuccess);
            Assert.False(Aspirations.Wants(world, npc, goal) || Aspirations.PutsOffMarriage(world, npc));
            Assert.Equal(1, Aspirations.Push(world, npc, goal));
        }

        var ids = driven.Select(n => n.Id.Value).ToHashSet();
        var spouses = driven.ToDictionary(n => n.Id.Value, n => n.Spouse);
        // a oficina paga antes de alguém conduzir o corpo abre no nome dele quando a obra acaba
        var paid = (world.Ground?.Builds ?? []).Where(w => w.Kind == LivingWorld.Simulation.Cities.Works.BuildKind.Workshop).Select(w => w.Owner).ToHashSet();
        int from = probe.Events.Count;
        probe.Clock.Run(world, 90 * world.Calendar.HoursPerDay);

        Assert.DoesNotContain(probe.Events.Skip(from), e =>
            e.Kind is WorldEventKind.AspirationFormed or WorldEventKind.AspirationEnded or WorldEventKind.Emigrated or WorldEventKind.VentureFounded
            && long.Parse(e.Payload.Split('|')[e.Kind == WorldEventKind.VentureFounded ? 1 : 0]) is var who && ids.Contains(who)
            && !(e.Kind == WorldEventKind.VentureFounded && paid.Contains(who))); // no VentureFounded o primeiro campo é a oficina, e o dono é o segundo
        Assert.All(driven.Where(n => n.IsAlive), n =>
        {
            Assert.Equal(id, n.Aspiration?.Id);
            Assert.False(n.Spouse is { } now && now != spouses[n.Id.Value]);
        });

        var free = driven.First(n => n.IsAlive);
        free.ReleaseController();
        Assert.True(Aspirations.Wants(world, free, goal));
        Assert.Equal(11, Aspirations.Push(world, free, goal));
    }

    /// <summary>A hora a mais só vale quando feita: numa vila em que todos querem ficar mais, quem ficou recebe por isso na folha e quem o jogador conduz, ou não ficou, recebe o do ofício.
    /// Falha se a folha voltar a ler a vontade, e não o que a pessoa fez.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Only_the_extra_hours_that_were_worked_are_paid()
    {
        var (world, clock) = MenuWorlds.Load(Village, 3, EveryoneWants("master", t => { t["Target"] = 100; t["ExtraHours"] = 2; t["GiveUpYears"] = 100; }));
        int hpd = world.Calendar.HoursPerDay;
        clock.Run(world, 35 * hpd);
        while (world.CurrentDate.TotalHours % world.Calendar.HoursPerMonth != 2) clock.Run(world, 1); // logo depois da folha
        var hands = world.AliveNpcIndex.Alive.Where(n => n.Aspiration is { ExtraHours: 2 } && n.Employer is not null && world.EconomyRules.WageByProfession.ContainsKey(n.Profession.Id)).ToList();
        Assert.True(hands.Count >= 4, $"{hands.Count}");
        var driven = hands[0];
        Assert.True(driven.Incarnate("quem-conduz").IsSuccess);
        Assert.Equal(0, LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.ExtraOf(driven));
        clock.Run(world, 20 * hpd);
        double Factor(LivingWorld.Domain.Population.Npc n) => LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.PaidStay(world, n);
        var stayed = hands.Where(n => n.IsAlive && n != driven && n.Employer is not null && n.Aspiration?.Stay is { UnpaidMs: > 0 }).ToList();
        Assert.True(stayed.Count >= 2, $"{stayed.Count} ficaram");
        Assert.All(stayed, n => Assert.InRange(Factor(n), 1.0001, 1.5));
        Assert.Equal(1, Factor(driven));

        // a mesma pessoa, com a mesma vontade, que não ficou: o salário do ofício
        var one = stayed[0];
        var place = world.FindWorkplace(one.Employer!.Value)!;
        long Wage() => LivingWorld.Simulation.Economy.Labor.Payroll.Due(world, place).Single(d => d.Npc == one).Wage.Amount;
        long with = Wage();
        one.SetAspiration(one.Aspiration! with { Stay = null });
        Assert.True(with > Wage(), $"{with} com as horas, {Wage()} só com a vontade");

        while (world.CurrentDate.TotalHours % world.Calendar.HoursPerMonth != 2) clock.Run(world, 1);
        Assert.All(stayed.Where(n => n.IsAlive && n.Aspiration?.Stay is not null), n => Assert.True(n.Aspiration!.Stay!.UnpaidMs < 24 * 3_600_000L, "a folha não zerou a conta")); // pagas, não voltam
    }

    /// <summary>A marca que a vontade ganha ou perdida deixa é da vida, não de nascença: fica na deriva, com o teto dela, e os filhos herdam o que a pessoa trouxe ao nascer.</summary>
    [Fact]
    public void What_an_ambition_leaves_is_a_mark_of_life_and_not_of_birth()
    {
        var probe = AspirationProbe.Load(Village, 5, EveryoneWants("savings", t => { t["Target"] = 0.01; t["GiveUpYears"] = 0.1; }));
        foreach (var npc in probe.World.AliveNpcIndex.Alive) npc.TryDebitWallet(npc.Wallet);
        var born = probe.World.AliveNpcIndex.Alive.ToDictionary(n => n.Id.Value, n => n.Nature.Ambition);
        probe.Clock.Run(probe.World, 100 * probe.World.Calendar.HoursPerDay);
        var marked = probe.Events.Where(e => e.Kind == WorldEventKind.AspirationEnded && e.Payload.Contains("|achieved|", StringComparison.Ordinal))
            .Select(e => probe.World.FindNpc(new NpcId(long.Parse(e.Payload.Split('|')[0])))!).Where(n => n.IsAlive && born.ContainsKey(n.Id.Value)).Distinct().ToList();
        Assert.NotEmpty(marked);
        Assert.True(marked.Count(n => n.Personality.Ambition > n.Nature.Ambition) > marked.Count / 2); // outra marca da vida pode ter puxado para baixo
        Assert.All(marked, n => Assert.Equal(born[n.Id.Value], n.Nature.Ambition));
    }

    /// <summary>Ninguém pesa a vida fora do despertar que já teria: quem não desperta segue com a data da revisão vencida, sem estado novo.</summary>
    [Fact]
    public void Nobody_weighs_their_life_outside_their_own_waking()
    {
        var (world, clock) = MenuWorlds.Load(Village, 5);
        clock.Run(world, 35 * world.Calendar.HoursPerDay);
        for (int h = 0; h < 10 * world.Calendar.HoursPerDay; h++)
        {
            long next = world.CurrentDate.TotalHours + 1;
            var asleep = world.AliveNpcIndex.Alive.Where(n => world.PendingWakeTickOf(n.Id.Value) > next).Select(n => (Npc: n, n.Aspiration)).ToList();
            clock.Run(world, 1);
            foreach (var (npc, was) in asleep)
                if (world.PendingWakeTickOf(npc.Id.Value) > next && !ReferenceEquals(npc.Aspiration, was)) Assert.Fail($"{npc.Id.Value} pesou a vida sem despertar");
        }
    }
}
