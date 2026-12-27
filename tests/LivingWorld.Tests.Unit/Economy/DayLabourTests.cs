using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Labor.Daily;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Economy;

/// <summary>#172: quem perde o emprego vende o dia, procura fora e sente o tempo parado. Pares da mesma seed, com e sem a regra.</summary>
public sealed class DayLabourTests
{
    private const int Day = 24, Month = 30 * Day, Year = 12 * Month;
    private const int Seeds = 20, Needed = 18, Dismissed = 10;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static (WorldState World, WorldClock Clock, Sink Sink) Create(DayLabourRules? rules, ulong seed = 5, int people = 40, bool serves = false)
    {
        // #168: quem paga o dia aqui é o caixa cheio da fazenda, e quem o vende é gente sem poupança; com a moeda do começo repartida, a fazenda
        // tem só a reserva da folha e a casa espera meses antes de procurar. A regra do dia é a mesma: cada teste dá o caixa que precisa
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: people, economyRules: ScenarioRunner.DefaultEconomyRules with { DayLabour = rules, InitialCoin = null },
            familyRules: serves ? ScenarioRunner.LateMarriageFamilyRules : null); // #192: servir em casa alheia vem do costume declarado
        var sink = new Sink();
        return (world, new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink), sink);
    }

    private static long Coin(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount)
        + world.Cities.Sum(c => c.Treasury.Amount) + (world.Ground?.Builds.Sum(b => b.Escrow) ?? 0);

    /// <summary>A vila cheia: <paramref name="count"/> empregados perdem o lugar e cada oficina fica com as vagas que já ocupa. Devolve o
    /// mundo com as vagas cortadas (pelo snapshot) e quem saiu.</summary>
    private static (WorldState World, List<NpcId> Gone) DismissFromAFullVillage(WorldState world, int count)
    {
        var gone = new List<NpcId>();
        foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.Employer is not null && !world.Workplaces.Any(w => w.Owner == n.Id)
            && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult).OrderBy(n => n.Id.Value).Take(count).ToList())
        {
            world.FindWorkplace(npc.Employer!.Value)!.Fire(npc.Id);
            npc.Fire();
            gone.Add(npc.Id);
        }
        var node = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        foreach (var shop in node["Workplaces"]!.AsArray()) shop!["MaxVacancies"] = Math.Max(1, shop["Employees"]!.AsArray().Count);
        return (WorldSnapshot.Deserialize(node.ToJsonString()), gone);
    }

    /// <summary>Trabalha de verdade: emprego, obra ou trato por dia (sem nada disso a ação "trabalhar" é ficar parado).</summary>
    private static bool Working(WorldState world, Npc npc) => npc.Employer is not null || SiteWork.WorkOf(world, npc) is not null || DayWork.JobOf(world, npc) is not null;

    /// <summary>As mesmas 20 sementes e o mesmo limite de 18 em 20 para quem ainda trabalha no 12º mês e para os dias trabalhados. Quem trabalhou ao
    /// menos um dia no ano é julgado pela média pareada, com intervalo de 95%: uma obra de rua curta dá um dia a quase todos nos dois lados, e a
    /// contagem de vitórias empata (sementes 3 e 12: 10 a 10). Em 60 sementes a regra vence em 55 nessa conta e em 59 no 12º mês.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void In_a_full_village_the_dismissed_work_again_within_a_year_and_without_the_rule_they_do_not()
    {
        var arms = ParallelSeeds.Map(1, Seeds, seed =>
        {
            (int Back, int Still, int Days, int Jobs, bool Coin) Run(DayLabourRules? rules)
            {
                var (world, clock, sink) = Create(rules, seed);
                clock.Run(world, 6 * Month);
                long coin = Coin(world);
                bool same = true;
                (world, var gone) = DismissFromAFullVillage(world, Dismissed);
                var hours = gone.ToDictionary(n => n, _ => 0);
                var lastMonth = gone.ToDictionary(n => n, _ => 0);
                for (int h = 0; h < Year; h++)
                {
                    clock.Run(world, 1);
                    foreach (var id in gone)
                        if (world.FindNpc(id) is { IsAlive: true, CurrentAction: ActionType.Work } npc && Working(world, npc))
                        {
                            hours[id]++;
                            if (h >= Year - Month) lastMonth[id]++;
                        }
                    if (h % Day == 0) same &= Coin(world) == coin;
                }
                return (hours.Count(p => p.Value >= 8), lastMonth.Count(p => p.Value >= 8), hours.Values.Sum() / 8, sink.Events.Count(e => e.Kind == WorldEventKind.DayJobTaken), same);
            }
            return (On: Run(DayLabourRules.Default), Off: Run(null));
        });
        string text = string.Join(" ", arms.Select(a => $"{a.On.Back}/{a.Off.Back};{a.On.Still}/{a.Off.Still}({a.On.Days}/{a.Off.Days})"));
        Assert.All(arms, a => Assert.True(a.On.Coin && a.Off.Coin, "moeda"));
        Assert.True(arms.Count(a => a.On.Still > a.Off.Still) >= Needed, text);
        var more = arms.Select(a => (double)(a.On.Back - a.Off.Back)).ToList();
        double mean = more.Average(), half = 2.093 * Math.Sqrt(more.Sum(d => (d - mean) * (d - mean)) / (more.Count - 1) / more.Count); // t de 19 graus
        Assert.True(mean - half >= 1, $"{mean:F2} ± {half:F2} a mais: {text}");
        Assert.True(arms.Count(a => a.On.Days > a.Off.Days) >= Needed, text);
        Assert.All(arms, a => Assert.Equal(0, a.Off.Jobs));
    }

    // ---------------------------------------------------------------- peças

    private static TickContext Ctx(WorldState world, Sink sink) => new(world, world.Rng, world.Scheduler, sink);
    private static DayLabourSystem System() => new(ScenarioRunner.DefaultSkillsRules);
    private static Npc Alive(WorldState world, NpcId id) => world.FindNpc(id)!;

    /// <summary>Um mundo cheio com <paramref name="count"/> sem trabalho e uma casa rica, em que todo crescido trabalha, que os chama.</summary>
    private static (WorldState World, Household Rich, List<Npc> Free) RichHouse(int count = 6, ulong seed = 5)
    {
        var (world, clock, _) = Create(DayLabourRules.Default, seed);
        clock.Run(world, 5 * Day);
        (world, var gone) = DismissFromAFullVillage(world, count);
        var free = gone.Select(id => Alive(world, id)).ToList();
        var rich = world.Households.First(h => !h.IsEmpty && !h.IsHomeless && h.Members.All(m => Alive(world, m).Employer is not null)
            && WaterFetch.SourceFor(world, h.Location) is { } source && source.Cell != h.Location);
        // a folga vem de quem já tem: a moeda muda de mão, não nasce
        var from = world.Workplaces.OrderByDescending(w => w.Treasury.Amount).First();
        Assert.True(from.TryDebitTreasury(new Money(20_000)).IsSuccess);
        Alive(world, rich.Members[0]).CreditWallet(new Money(20_000));
        // o pote no fim: há água por buscar
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        rich.Withdraw(water, rich.Stock.GetValueOrDefault(water) - rich.Members.Count);
        return (world, rich, free);
    }

    private static void RunUntil(WorldState world, Sink sink, Func<bool> done, int days)
    {
        var clock = ScenarioRunner.Create(5, initialPopulation: 2).Clock;
        var run = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink);
        for (int h = 0; h < days * Day && !done(); h++) run.Run(world, 1);
    }

    [Fact]
    public void A_house_with_nobody_free_calls_help_who_walks_to_the_well_and_is_paid_from_the_house()
    {
        var (world, rich, _) = RichHouse();
        long coin = Coin(world);
        var sink = new Sink();
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        DayJob? job = null;
        bool delivered = false;
        long before = 0;
        RunUntil(world, sink, () =>
        {
            job ??= world.DayLabour?.Jobs.FirstOrDefault(j => j.Kind == DayJobKind.Service && j.Payer == rich.Id.Value);
            bool walking = job is not null && world.Invention?.WaterTrips?.Any(t => t.NpcId == job.Npc && t.HouseholdId == rich.Id.Value && t.Returning) == true;
            if (!walking && before > 0) delivered |= rich.Stock.GetValueOrDefault(water) >= before;
            before = walking ? rich.Stock.GetValueOrDefault(water) + 1 : 0;
            return delivered && job!.Paid > 0;
        }, days: 21);
        Assert.NotNull(job);
        Assert.True(delivered, "a água não chegou à casa");
        Assert.True(job!.Paid > 0 && job.Hours > 0);
        Assert.Equal(coin, Coin(world));
    }

    [Fact]
    public void With_help_at_home_the_breadwinner_who_cares_for_the_sick_goes_to_work()
    {
        var (world, rich, free) = RichHouse();
        var patient = Alive(world, rich.Members[^1]);
        var carer = Alive(world, rich.Members[0]);
        long now = world.CurrentDate.TotalHours;
        world.AddInfection(new Infection(patient.Id, 1, now + 100 * Day) { Symptomatic = true, Bedridden = true, Caregiver = carer.Id });
        long careDay = Enumerable.Range(0, 60).Select(d => now + d * Day).First(t => SickBehavior.IsCareDay(world, carer.Id, t));
        Assert.Equal(ActionType.Idle, SickBehavior.Constrain(world, carer, ActionType.Work, careDay));
        world.DayLabourBook.Add(new DayJob { Npc = free[0].Id.Value, Kind = DayJobKind.Service, Payer = rich.Id.Value, UntilTick = now + 7 * Day });
        Assert.Equal(ActionType.Work, SickBehavior.Constrain(world, carer, ActionType.Work, careDay));
    }

    [Fact]
    public void The_house_calls_the_one_it_knows_first()
    {
        var (world, rich, free) = RichHouse();
        var friend = free[^1];
        var bond = world.GetOrCreateRelationship(new RelationshipKey(rich.Members[0], friend.Id), world.CurrentDate.TotalHours);
        for (int i = 0; i < 20; i++) bond.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        foreach (var npc in free.SkipLast(1)) Assert.True(Acquaintance.OfHouse(world, rich, npc) < Acquaintance.OfHouse(world, rich, friend));
        var sink = new Sink();
        for (int d = 0; d < 7 && world.DayLabour?.Jobs.Any(j => j.Payer == rich.Id.Value) != true; d++)
        {
            System().Tick(world, Ctx(world, sink));
            new WorldClock([]).Run(world, Day);
        }
        Assert.Equal(friend.Id.Value, world.DayLabour!.Jobs.First(j => j.Payer == rich.Id.Value).Npc);
    }

    [Fact]
    public void A_house_with_someone_a_player_conducts_neither_calls_nor_pays()
    {
        var (world, rich, _) = RichHouse();
        var player = Alive(world, rich.Members[0]);
        Assert.True(player.Incarnate("jogador").IsSuccess);
        long wallet = player.Wallet.Amount;
        var sink = new Sink();
        for (int d = 0; d < 7; d++)
        {
            System().Tick(world, Ctx(world, sink));
            Assert.DoesNotContain(world.DayLabour?.Jobs ?? [], j => j.Payer == rich.Id.Value && j.Kind == DayJobKind.Service);
            new WorldClock([]).Run(world, Day);
        }
        Assert.Equal(wallet, player.Wallet.Amount);
        player.ReleaseController(); // solto o corpo, a casa volta a chamar: era só ele que a segurava
        for (int d = 0; d < 7 && world.DayLabour?.Jobs.Any(j => j.Payer == rich.Id.Value) != true; d++)
        {
            System().Tick(world, Ctx(world, sink));
            new WorldClock([]).Run(world, Day);
        }
        Assert.Contains(world.DayLabour!.Jobs, j => j.Payer == rich.Id.Value && j.Kind == DayJobKind.Service);
    }

    [Fact]
    public void The_wallet_of_who_a_player_conducts_never_pays_a_day_job()
    {
        var (world, rich, free) = RichHouse();
        var job = new DayJob { Npc = free[0].Id.Value, Kind = DayJobKind.Service, Payer = rich.Id.Value, UntilTick = world.CurrentDate.TotalHours + 7 * Day };
        world.DayLabourBook.Add(job);
        var player = Alive(world, rich.Members[0]);
        Assert.True(player.Incarnate("jogador").IsSuccess);
        foreach (var other in rich.Members.Skip(1).Select(id => Alive(world, id)))
            if (other.Wallet.Amount > 0) { long all = other.Wallet.Amount; Assert.True(other.TryDebitWallet(new Money(all)).IsSuccess); player.CreditWallet(new Money(all)); }
        long wallet = player.Wallet.Amount, earned = free[0].Wallet.Amount, coin = Coin(world);
        var sink = new Sink();
        DayWork.PayHours(world, Ctx(world, sink), free[0], job, 8);
        Assert.Equal(wallet, player.Wallet.Amount);
        Assert.Equal(earned, free[0].Wallet.Amount);
        Assert.Equal(coin, Coin(world));
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.DayJobEnded && e.Payload.Contains("sem-pagamento", StringComparison.Ordinal));
    }

    /// <summary>A ida que atravessa a virada do mês (a poda) e o fim do trato (a varredura do dia) acaba com a água no pote da casa.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Water_on_the_way_to_the_served_house_arrives_even_if_the_job_ends_meanwhile(bool hired)
    {
        var (world, rich, free) = RichHouse();
        long now = world.CurrentDate.TotalHours;
        var servant = free[0];
        Assert.NotEqual(rich.Id, servant.Household);
        world.DayLabourBook.Add(new DayJob { Npc = servant.Id.Value, Kind = DayJobKind.Service, Payer = rich.Id.Value, UntilTick = now + 1 });
        var source = WaterFetch.SourceFor(world, rich.Location)!.Value.Cell;
        world.Invention!.PutWaterTrip(new LivingWorld.Simulation.Economy.Supply.WaterTrip(servant.Id.Value, rich.Id.Value, source.X, source.Y, now, Returning: true));
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        world.Invention!.Carry(servant.Id.Value, water.Id, 5 - world.Invention.CarriedQuantity(servant.Id.Value, water.Id));
        long pot = rich.Stock.GetValueOrDefault(water);
        new WorldClock([]).Run(world, Day);
        if (hired) servant.Hire(world.Workplaces.First(w => !w.Closed).Id);

        var sink = new Sink();
        WaterFetch.Prune(world);
        System().Tick(world, Ctx(world, sink));
        Assert.Contains(world.Invention.WaterTrips!, t => t.NpcId == servant.Id.Value);
        Assert.True(WaterFetch.HeadingHome(world, servant));
        Assert.Equal(rich.Location, WaterFetch.ErrandDestination(world, servant));

        servant.MoveTo(rich.Location, world.CurrentDate.TotalHours);
        WaterFetch.OnArrived(world, Ctx(world, sink), servant, rich.Location);
        Assert.Equal(pot + 5, rich.Stock.GetValueOrDefault(water));
        Assert.Equal(0, world.Invention.CarriedQuantity(servant.Id.Value, water.Id));
        System().Tick(world, Ctx(world, sink)); // entregue, o trato vencido acaba
        Assert.DoesNotContain(world.DayLabour?.Jobs ?? [], j => j.Npc == servant.Id.Value && j.Payer == rich.Id.Value && j.UntilTick == now + 1);
    }

    [Fact]
    public void Asking_if_the_servant_would_fetch_water_does_not_start_the_trip()
    {
        var (world, rich, free) = RichHouse();
        var servant = free[0];
        long now = world.CurrentDate.TotalHours;
        world.DayLabourBook.Add(new DayJob { Npc = servant.Id.Value, Kind = DayJobKind.Service, Payer = rich.Id.Value, UntilTick = now + Day });
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        rich.Withdraw(water, rich.Stock.GetValueOrDefault(water));
        servant.MoveTo(rich.Location, now);
        string before = WorldSnapshot.CanonicalHash(world);

        Assert.True(WaterFetch.StartFor(world, servant, rich, now, ask: true));
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
        Assert.DoesNotContain(world.Invention!.WaterTrips ?? [], t => t.NpcId == servant.Id.Value);

        Assert.True(WaterFetch.StartFor(world, servant, rich, now));
        Assert.Contains(world.Invention!.WaterTrips!, t => t.NpcId == servant.Id.Value);
    }

    [Fact]
    public void Who_carries_nothing_has_the_overdue_job_ended_on_the_day()
    {
        var (world, rich, free) = RichHouse();
        var job = new DayJob { Npc = free[0].Id.Value, Kind = DayJobKind.Service, Payer = rich.Id.Value, UntilTick = world.CurrentDate.TotalHours };
        world.DayLabourBook.Add(job);
        System().Tick(world, Ctx(world, new Sink()));
        Assert.DoesNotContain(job, world.DayLabour!.Jobs);
    }

    [Fact]
    public void A_ripe_field_with_few_hands_calls_reapers_by_the_day_until_the_reaping_ends()
    {
        var (world, _, free) = RichHouse();
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        var field = world.FindCropAt(farm.Location)!;
        field.Ripen(world.CurrentDate.TotalHours, 1_000_000);
        var sink = new Sink();
        System().Tick(world, Ctx(world, sink));
        var reapers = world.DayLabour!.Jobs.Where(j => j.Kind == DayJobKind.Harvest).ToList();
        Assert.NotEmpty(reapers);
        var one = Alive(world, new NpcId(reapers[0].Npc));
        Assert.Equal(farm.Location, DayWork.PlaceOf(world, reapers[0]));
        one.MoveTo(farm.Location, world.CurrentDate.TotalHours);
        one.SetCurrentAction(ActionType.Work, world.CurrentDate.TotalHours);
        Assert.Contains(one, DayWork.WithReapers(world, farm, []));
        long farmCoin = farm.Treasury.Amount, wallet = one.Wallet.Amount;
        DayWork.PayHours(world, Ctx(world, sink), one, reapers[0], 8);
        Assert.Equal(DayWork.DayPay(world), one.Wallet.Amount - wallet);
        Assert.Equal(DayWork.DayPay(world), farmCoin - farm.Treasury.Amount);
        field.LayFallow();
        System().Tick(world, Ctx(world, sink));
        Assert.DoesNotContain(world.DayLabour?.Jobs ?? [], j => j.Kind == DayJobKind.Harvest);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.DayJobEnded && e.Payload.Contains("fim-da-ceifa", StringComparison.Ordinal));
        Assert.Equal(6, free.Count);
    }

    /// <summary>#165 e #151: quem está preso, quem largou o trabalho pesado porque o corpo não dá e quem ficou para cuidar de um velho da casa
    /// e quem serve em casa alheia (#192) não pegam trabalho por dia, e o trato que tinham acaba dizendo por quê. Sem nada disso, a mesma pessoa é chamada.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("preso")]
    [InlineData("corpo")]
    [InlineData("cuidado")]
    [InlineData("servico")]
    public void Who_is_held_or_left_work_for_the_body_or_for_care_takes_no_day_job(string? why)
    {
        var (world, _, free) = RichHouse();
        long now = world.CurrentDate.TotalHours;
        Assert.NotNull(HouseholdCare.Rules(world));
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        world.FindCropAt(farm.Location)!.Ripen(now, 1_000_000);
        var one = free[0];
        world.DayLabourBook.Add(new DayJob { Npc = one.Id.Value, Kind = DayJobKind.Harvest, Payer = farm.Id.Value, UntilTick = now + Month });
        if (why == "preso") CourtCustody.Put(world, one, CustodyKind.Sentence, 1, one.CurrentLocation, now + Month, now);
        if (why == "corpo") world.HouseholdCareBook.EnsureElder(one.Id.Value, now);
        if (why == "cuidado") world.HouseholdCareBook.EnsureElder(free[1].Id.Value, now).Caregiver = one.Id.Value;
        if (why is "corpo" or "cuidado") HouseholdCare.Changed(world);
        if (why == "servico") one.SetService(new ServiceState(one.Household!.Value.Value, now, now + Year, now));
        var sink = new Sink();
        System().Tick(world, Ctx(world, sink));
        Assert.Contains(world.DayLabour!.Jobs, j => j.Kind == DayJobKind.Harvest && j.Npc != one.Id.Value); // os outros são chamados
        Assert.Equal(why is null, world.DayLabour.JobOf(one.Id.Value) is not null);
        Assert.DoesNotContain(world.DayLabour.Idle, s => s.Npc == one.Id.Value);
        if (why is null) return;
        var end = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.DayJobEnded);
        Assert.Equal(why, end.Payload.Split('|')[3]);
        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.DayJobTaken && e.Payload.StartsWith($"{one.Id.Value}|", StringComparison.Ordinal));
    }

    /// <summary>#208: quem está num ritual (trata, chamou ou é tratado) não é chamado por dia; acabado o ritual, sim.</summary>
    [Fact]
    public void Who_is_in_a_rite_is_not_called_until_it_ends()
    {
        var (world, _, free) = RichHouse();
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        world.FindCropAt(farm.Location)!.Ripen(world.CurrentDate.TotalHours, 1_000_000);
        long ms = world.CurrentDate.TotalMilliseconds;
        foreach (var npc in free) npc.SetBodyTask(new BodyTask(LivingWorld.Simulation.Players.PossessionTreatment.Action, ms, ms + 3 * WorldMillis.PerHour));
        System().Tick(world, Ctx(world, new Sink()));
        Assert.DoesNotContain(world.DayLabour?.Jobs ?? [], j => free.Any(n => n.Id.Value == j.Npc));
        foreach (var npc in free) npc.SetBodyTask(null);
        System().Tick(world, Ctx(world, new Sink()));
        Assert.Contains(world.DayLabour!.Jobs, j => free.Any(n => n.Id.Value == j.Npc));
    }

    /// <summary>#1258: a mãe presa não pega trabalho por dia, com o bebê na cela ou não; a mulher da casa que dá o peito ao bebê dela também não.
    /// Com a mãe em casa, ou com o bebê na cela, a outra segue livre para trabalhar.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void Who_nurses_the_baby_of_a_jailed_mother_takes_no_day_job_away_from_the_baby(bool jailed, bool milk)
    {
        var (world, _, free) = RichHouse(8);
        long now = world.CurrentDate.TotalHours;
        var women = free.Where(n => n.Sex == Sex.Female).Take(2).ToList();
        var (nurse, mother) = (women[0], women[1]);
        long birth = now - 200 * Day; // já passou o resguardo
        foreach (var woman in women)
        {
            woman.SetReproduction(new ReproductiveState(Parity: 1, LastBirthTick: birth, InfecundUntilTick: now + 200 * Day));
            if (milk || woman == nurse) woman.MarkLactation(now); // sem leite, o bebê não vai com a mãe para a cela
        }
        var home = world.FindHousehold(nurse.Household!.Value)!;
        world.FindHousehold(mother.Household!.Value)!.RemoveMember(mother.Id);
        home.AddMember(mother.Id);
        mother.JoinHousehold(home.Id);
        var baby = new Npc(world.NextNpcIdAndAdvance(), "Lia", Sex.Female, world.CurrentDate.AddHours(-200 * Day), mother.Culture, home.Location, mother.Id, null,
            household: null, health: 100, personality: mother.Personality, profession: mother.Profession, currentLocation: home.Location, city: mother.City);
        baby.SetGestationAtBirth(268);
        world.AddNpc(baby);
        home.AddMember(baby.Id);
        baby.JoinHousehold(home.Id);
        baby.MarkNursed(now);
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        world.FindCropAt(farm.Location)!.Ripen(now, 1_000_000);
        foreach (var woman in women)
            world.DayLabourBook.Add(new DayJob { Npc = woman.Id.Value, Kind = DayJobKind.Harvest, Payer = farm.Id.Value, UntilTick = now + Month });
        if (jailed) CourtCustody.Put(world, mother, CustodyKind.Sentence, 1, farm.Location, now + Month, now);
        bool nurses = jailed && !milk;
        Assert.Equal(nurses, Lactation.FindCaregiver(world, baby, now)?.Id == nurse.Id);

        var sink = new Sink();
        System().Tick(world, Ctx(world, sink));

        Assert.Equal(!nurses, world.DayLabour!.JobOf(nurse.Id.Value) is not null);
        Assert.Equal(!jailed, world.DayLabour.JobOf(mother.Id.Value) is not null);
        var ended = sink.Events.Where(e => e.Kind == WorldEventKind.DayJobEnded).ToDictionary(e => long.Parse(e.Payload.Split('|')[0]), e => e.Payload.Split('|')[3]);
        Assert.Equal(nurses ? "cuidado" : null, ended.GetValueOrDefault(nurse.Id.Value));
        Assert.Equal(jailed ? "preso" : null, ended.GetValueOrDefault(mother.Id.Value));
        Assert.DoesNotContain(world.DayLabour.Idle, i => i.Npc == nurse.Id.Value || i.Npc == mother.Id.Value);
    }

    /// <summary><paramref name="served"/> (#192): o criado, mesmo com emprego, não prende a casa do patrão nem vai com ela: volta para a sua.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)] // #903: a oficina de dono sem caixa para três meses da folha não o tomaria: ninguém se muda por ela
    public void Idle_for_months_weighs_on_the_mind_and_sends_the_household_to_a_vacancy_in_another_city(bool conducted, bool poor, bool served)
    {
        var rules = DayLabourRules.Default with { HouseComfort = 1_000 }; // ninguém chama por dia: só o tempo parado
        var (world, clock, sink) = Create(rules, serves: served);
        clock.Run(world, 5 * Day);
        (world, var gone) = DismissFromAFullVillage(world, 6);
        var node = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        node["CityRules"]!["Enabled"] = true; // um mundo de mais de uma cidade
        world = WorldSnapshot.Deserialize(node.ToJsonString());
        var home = world.Cities.First();
        var away = new City(world.NextCityId(), new CellCoord(home.Location.X + 3, home.Location.Y), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(away);
        var here = world.Workplaces.First(w => w.LocationType.Id == 1);
        var shop = new Workplace(new WorkplaceId(900), here.LocationType, away.Location, 20, [], new Dictionary<ResourceType, long>(), Money.Zero, here.Prices, away.Id);
        long coin = poor ? 2 * world.EconomyRules.WageByProfession.Values.Min() : 100_000;
        Assert.True(here.TryDebitTreasury(new Money(coin)).IsSuccess);
        shop.CreditTreasury(new Money(coin));
        if (poor) shop.AssignOwner(world.Npcs.First(n => n.IsAlive && n.Employer is not null).Id);
        world.AddWorkplace(shop);
        var system = System();
        var free = gone.Select(id => Alive(world, id)).ToList();
        if (conducted) // em cada casa um jogador conduz alguém: nenhuma se muda sem ordem
            foreach (var house in world.Households.Where(h => !h.IsEmpty))
                Assert.True(world.FindNpc(house.Members.FirstOrDefault(m => Alive(world, m).Household == house.Id && !gone.Contains(m), house.Members[0]))!.Incarnate($"jogador-{house.Id.Value}").IsSuccess);
        var servants = new List<(Npc Servant, HouseholdId Host)>();
        if (served)
            foreach (var seeker in free.DistinctBy(n => n.Household))
                if (world.Npcs.FirstOrDefault(n => n.IsAlive && n.Employer is not null && n.Service is null && n.Spouse is null && world.FindHousehold(n.Household!.Value)!.Members.Count > 1
                    && free.All(f => f.Household != n.Household)) is { } young)
                {
                    ServiceSystem.Begin(world, Ctx(world, sink), young, world.FindHousehold(seeker.Household!.Value)!, seeker);
                    servants.Add((young, seeker.Household.Value));
                }
        Assert.Equal(served, servants.Count > 0);
        foreach (var house in free.Select(n => world.FindHousehold(n.Household!.Value)!).Distinct()) // #201: em cada uma, uma pequena que anda no colo
        {
            var parent = free.First(n => n.Household == house.Id);
            var small = new Npc(world.NextNpcIdAndAdvance(), "Lia", Sex.Female, world.CurrentDate.AddYears(-1), parent.Culture, house.Location, null, null, household: null,
                health: 100, personality: parent.Personality, profession: parent.Profession, currentLocation: house.Location, city: parent.City);
            world.AddNpc(small);
            house.AddMember(small.Id);
            small.JoinHousehold(house.Id);
            parent.MoveTo(house.Location, world.CurrentDate.TotalHours);
        }
        int remembered = free.Sum(n => n.Psyche?.Memories.Count(m => m.Kind == LivingWorld.Domain.Cognition.LifeEventKind.Fired) ?? 0);
        for (int d = 0; d < 100; d++)
        {
            system.Tick(world, Ctx(world, sink));
            new WorldClock([]).Run(world, Day);
        }
        var moved = sink.Events.Where(e => e.Kind == WorldEventKind.MovedForWork).ToList();
        if (conducted || poor)
        {
            Assert.Empty(moved);
            Assert.All(world.Households, h => Assert.Null(h.PendingRelocationCity));
            return;
        }
        Assert.NotEmpty(moved);
        Assert.All(moved, e => Assert.Equal(away.Id.Value.ToString(), e.Payload.Split('|')[1]));
        var first = Alive(world, new NpcId(long.Parse(moved[0].Payload.Split('|')[0], global::System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(away.Id, world.FindHousehold(first.Household!.Value)!.PendingRelocationCity);
        Assert.NotNull(world.FindNpc(world.FindHousehold(first.Household!.Value)!.Members.First(m => world.FindNpc(m)!.Name == "Lia"))!.CarriedBy); // #201: já sai nos braços de alguém
        var left = servants.Where(s => world.FindHousehold(s.Host)?.PendingRelocationCity is not null).ToList();
        Assert.Equal(served, left.Count > 0);
        Assert.All(left, s => Assert.Equal((true, false), (s.Servant.Service is null, s.Servant.Household == s.Host)));
        Assert.True(free.Sum(n => n.Psyche?.Memories.Count(m => m.Kind == LivingWorld.Domain.Cognition.LifeEventKind.Fired && m.Tick >= world.CurrentDate.TotalHours - 40 * Day) ?? 0) > 0
            || free.Sum(n => n.Psyche?.Memories.Count(m => m.Kind == LivingWorld.Domain.Cognition.LifeEventKind.Fired) ?? 0) > remembered);
    }

    /// <summary>#170: de duas vagas iguais noutra cidade, a busca leva à que paga mais hoje, não à de menor id.</summary>
    [Fact]
    public void Of_two_vacancies_away_the_one_that_pays_more_today_is_chosen()
    {
        var (world, clock, sink) = Create(DayLabourRules.Default with { HouseComfort = 1_000 });
        clock.Run(world, 5 * Day);
        (world, _) = DismissFromAFullVillage(world, 6);
        var node = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        node["CityRules"]!["Enabled"] = true;
        world = WorldSnapshot.Deserialize(node.ToJsonString());
        var home = world.Cities.First();
        var away = new City(world.NextCityId(), new CellCoord(home.Location.X + 3, home.Location.Y), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(away);
        var here = world.Workplaces.First(w => w.LocationType.Id == 1);
        foreach (long id in new[] { 900L, 901L })
        {
            var shop = new Workplace(new WorkplaceId(id), here.LocationType, away.Location, 20, [], new Dictionary<ResourceType, long>(), Money.Zero, here.Prices, away.Id);
            Assert.True(here.TryDebitTreasury(new Money(20_000)).IsSuccess);
            shop.CreditTreasury(new Money(20_000));
            shop.SetWagePm(id == 901 ? 1_200 : 1_000);
            world.AddWorkplace(shop);
        }
        var system = System();
        for (int d = 0; d < 100; d++)
        {
            system.Tick(world, Ctx(world, sink));
            new WorldClock([]).Run(world, Day);
        }
        var moved = sink.Events.Where(e => e.Kind == WorldEventKind.MovedForWork).ToList();
        Assert.NotEmpty(moved);
        Assert.All(moved, e => Assert.Equal("901", e.Payload.Split('|')[2]));
    }

    /// <summary>#96: quem vive da pesca ou da obra não está parado; quem tem um ofício nascido no lugar da vaga se muda por ela sem perdê-lo.</summary>
    [Theory]
    [InlineData("vive", 0)]
    [InlineData("largou", 1)]
    [InlineData("nascido", 1)]
    public void Who_lives_from_a_born_trade_is_not_idle_and_keeps_the_trade_when_moving(string how, int moves)
    {
        var (world, clock, sink) = Create(DayLabourRules.Default with { HouseComfort = 1_000 });
        clock.Run(world, 5 * Day);
        (world, var gone) = DismissFromAFullVillage(world, 6);
        var node = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        node["CityRules"]!["Enabled"] = true;
        world = WorldSnapshot.Deserialize(node.ToJsonString());
        var home = world.Cities.First();
        var away = new City(world.NextCityId(), new CellCoord(home.Location.X + 3, home.Location.Y), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(away);
        var here = world.Workplaces.First(w => w.LocationType.Id == 1);
        var shop = new Workplace(new WorkplaceId(900), here.LocationType, away.Location, 20, [], new Dictionary<ResourceType, long>(), Money.Zero, here.Prices, away.Id);
        Assert.True(here.TryDebitTreasury(new Money(100_000)).IsSuccess);
        shop.CreditTreasury(new Money(100_000));
        world.AddWorkplace(shop);

        world.UseTrades(null, new());
        int from = world.EconomyCatalog.LocationTypeByProfession.Where(p => p.Value == shop.LocationType.Id).Min(p => p.Key);
        bool born = how == "nascido";
        var trade = new LivingWorld.Domain.Population.Trades.EmergentTrade
        {
            Key = "k",
            ProfessionId = 1_000_001,
            SkillId = 1_000_002,
            Activity = born ? null : LivingWorld.Domain.Population.Trades.TradeActivity.Fishing,
            LocationTypeId = born ? shop.LocationType.Id : null,
            Wage = born ? world.EconomyRules.WageByProfession[from] : null
        };
        world.TradesToWrite().Trades.Add(trade);
        world.AddTrade(trade, new(trade.ProfessionId, trade.SkillId), new(trade.SkillId));
        var people = gone.Select(id => Alive(world, id)).ToList();
        foreach (var npc in people)
        {
            npc.ChangeTrade(new ProfessionType(from), 0);
            npc.ChangeTrade(new ProfessionType(trade.ProfessionId), 0);
            if (how == "vive") world.TradesToWrite().Practice(npc.Id.Value, LivingWorld.Domain.Population.Trades.EmergentTrade.ActivityKey(trade.Activity!)).Months = 12;
        }

        var system = System();
        for (int d = 0; d < 70; d++)
        {
            system.Tick(world, Ctx(world, sink));
            new WorldClock([]).Run(world, Day);
        }
        var moved = sink.Events.Where(e => e.Kind == WorldEventKind.MovedForWork)
            .Select(e => Alive(world, new NpcId(long.Parse(e.Payload.Split('|')[0], global::System.Globalization.CultureInfo.InvariantCulture)))).Where(people.Contains).ToList();
        Assert.Equal(moves > 0, moved.Count > 0);
        Assert.Equal(moves > 0, people.Any(n => world.DayLabour?.Idle.Any(s => s.Npc == n.Id.Value) == true));
        Assert.All(moved, n => Assert.Equal(born ? trade.ProfessionId : from, n.Profession.Id));
    }

    [Fact]
    public void A_saved_world_with_day_jobs_goes_on_the_same()
    {
        var (world, _, _) = RichHouse();
        var sink = new Sink();
        RunUntil(world, sink, () => world.DayLabour?.Jobs.Count > 0, 14);
        Assert.NotEmpty(world.DayLabour!.Jobs);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        RunUntil(world, sink, () => false, 5);
        RunUntil(copy, new Sink(), () => false, 5);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
    }

    [Fact]
    public void Without_the_rule_nothing_new_is_written()
    {
        var (world, clock, _) = Create(null);
        clock.Run(world, Month);
        Assert.Null(world.DayLabour);
        var node = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        Assert.False(node.ContainsKey("DayLabour"));
        Assert.False(node["EconomyRules"]!.AsObject().ContainsKey("DayLabour"));
    }

    [Fact]
    public void A_rule_out_of_its_domain_is_named()
    {
        Assert.Null(DayLabourRules.Default.Invalid());
        Assert.Equal("ContractDays", (DayLabourRules.Default with { ContractDays = 0 }).Invalid());
        Assert.Equal("PayShare", (DayLabourRules.Default with { PayShare = 0 }).Invalid());
        Assert.Equal("AcquaintedEase", (DayLabourRules.Default with { AcquaintedEase = 2 }).Invalid());
    }

    /// <summary>#172: um mundo gravado antes da regra (sem os campos novos no JSON) abre com o mesmo hash e segue andando.</summary>
    [Fact]
    public void A_world_saved_before_the_rule_opens_with_the_same_hash()
    {
        var (world, clock, _) = Create(DayLabourRules.Default);
        clock.Run(world, 35 * 24);
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        Assert.True(Strip(saved, inRules: false) > 0); // a vila de hoje tem a regra
        string old = WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved.ToJsonString()));
        var reopened = JsonNode.Parse(WorldSnapshot.Serialize(WorldSnapshot.Deserialize(saved.ToJsonString())))!;
        // o que entra no hash; os contadores voláteis (ResourceConsumed) já recomeçavam ao abrir
        foreach (var property in WorldSnapshot.ReflectedProperties.Where(p => p.IsDefined(typeof(CanonicalAttribute), false)))
            Assert.Equal("", FirstDifference(saved[property.Name], reopened[property.Name], property.Name));
        var going = WorldSnapshot.Deserialize(reopened.ToJsonString());
        Assert.Equal(old, WorldSnapshot.CanonicalHash(going));
        clock.Run(going, 24);
    }

    /// <summary>Onde os dois JSON diferem primeiro (vazio = iguais).</summary>
    private static string FirstDifference(JsonNode? a, JsonNode? b, string path)
    {
        if (JsonNode.DeepEquals(a, b)) return "";
        if (a is JsonObject x && b is JsonObject y)
            foreach (string key in x.Select(p => p.Key).Union(y.Select(p => p.Key)))
                if (FirstDifference(x[key], y[key], $"{path}.{key}") is { Length: > 0 } inner) return inner;
        if (a is JsonArray m && b is JsonArray n && m.Count == n.Count)
            for (int i = 0; i < m.Count; i++) if (FirstDifference(m[i], n[i], $"{path}[{i}]") is { Length: > 0 } inner) return inner;
        return $"{path}: {a?.ToJsonString()} / {b?.ToJsonString()}";
    }

    private static readonly string[] NewFields = ["DayLabour"];

    /// <summary>Tira do JSON os campos que a regra trouxe; <c>StreetRules</c> e o ritmo da agenda têm um <c>DayLabour</c> próprio, de antes.</summary>
    private static int Strip(JsonNode? node, bool inRules)
    {
        int removed = 0;
        if (node is JsonObject o)
        {
            if (!inRules) foreach (string name in NewFields) if (o.Remove(name)) removed++;
            foreach (var (key, child) in o.ToList()) removed += Strip(child, key is "StreetRules" or "ActionCatalog" || inRules);
        }
        else if (node is JsonArray a) foreach (var child in a) removed += Strip(child, inRules);
        return removed;
    }
}
