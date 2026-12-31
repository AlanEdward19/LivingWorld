using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#272 (rodada 10 do épico #246): vizinhos de verdade (famílias autoradas no período, com casa, rotina e emprego pelo motor) e visitas decididas pelo motor com a campainha, receber, mandar embora e ir visitar.
/// Nada está no código: o período traz as famílias; o catálogo social (<c>Social.rules.visits</c>) traz horários, chances, efeitos e frases.</summary>
public class Visits272Tests
{
    private const int Step = 500;

    private static (WorldState World, WorldClock Clock, PlayerService Service) Load(Action<JsonObject>? edit = null, ulong seed = 272, bool scenarioPlayers = false)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        edit?.Invoke(root);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        if (!scenarioPlayers) world.UsePlayers(null); // os testes de ritmo usam as regras do jogador do período (velocidades 1× a 300×)
        world.ClearOpeningPass(); // #290: o teste monta o estado depois de criar; a passada de abertura decidiria antes dele
        return (world, clock, new PlayerService(new AllEvents()));
    }

    private static Npc Who(WorldState world, string name) => world.Npcs.Single(n => n.Name == name);

    private static int Hour(WorldState world) => (int)(world.CurrentDate.TotalMilliseconds / 3_600_000 % 24);

    private static void Run(WorldState world, WorldClock clock, long ms, int step = Step)
    {
        long until = world.CurrentDate.TotalMilliseconds + ms;
        while (world.CurrentDate.TotalMilliseconds < until) clock.Tick(world, step);
    }

    private static void RunToHour(WorldState world, WorldClock clock, int hour)
    {
        while (Hour(world) != hour) clock.Tick(world, 1000);
    }

    private static void RunUntil(WorldState world, WorldClock clock, Func<bool> done, long maxMs, int step = Step)
    {
        long until = world.CurrentDate.TotalMilliseconds + maxMs;
        while (!done() && world.CurrentDate.TotalMilliseconds < until) clock.Tick(world, step);
    }

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static VisitState? Visit(WorldState world, Npc visitor) => Visits.Of(world, visitor.Id.Value);

    /// <summary>Deixa <paramref name="visitor"/> carente de companhia e espera o motor decidir a visita (a chance do dado, sorteada pelo RNG do mundo a cada sondagem).</summary>
    private static VisitState Wants(WorldState world, WorldClock clock, Npc visitor)
    {
        for (int i = 0; i < 6000 && Visit(world, visitor) is null; i++)
        {
            visitor.SetSocial(45, world.CurrentDate.TotalHours);
            Home(world, visitor);
            clock.Tick(world, Step);
            Visits.TryDecide(world, Ctx(world), visitor);
        }

        return Visit(world, visitor) ?? throw new InvalidOperationException($"a visita não saiu: hora {Hour(world)} humor {SocialInteractions.Mood(world, world.ObjectCatalog!.Social!, visitor, world.CurrentDate.TotalMilliseconds)} ação {visitor.CurrentAction} corpo {visitor.BodyTask?.Action} dentro {PlayerGround.InsideBuilding(world, visitor)} fino {world.FineTime}");
    }

    /// <summary>Arruma a cena: <paramref name="npc"/> à toa em casa (o passeio do tempo livre o levaria à praça).</summary>
    private static void Home(WorldState world, Npc npc)
    {
        var home = world.FindHousehold(npc.Household!.Value)!;
        if (HomeHaulTrip.IsAway(npc)) npc.SetBodyTask(null); // #422: a cena a põe em casa: a ida à loja buscar o móvel (que a teleportada nunca termina) acaba; o pedido volta a esperar
        if (npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Idle) npc.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        if (npc.CurrentLocation != home.Location) npc.MoveTo(home.Location, 0);
    }

    /// <summary>O jogador conduz <paramref name="body"/> e o relógio fica no passo fino.</summary>
    private static void Play(WorldState world, PlayerService service, Npc body)
    {
        Assert.True(service.SetTickDelta(world, "alan", Step).IsSuccess);
        Assert.True(service.Incarnate(world, body.Id, "alan", PossessionMode.Full).IsSuccess);
    }

    private static double Affection(WorldState world, Npc from, Npc to) =>
        world.Relationships.TryGetValue(new RelationshipKey(from.Id, to.Id), out var r) ? r.Affection : 0;

    // ---------------- vizinhos ----------------

    [Fact]
    public void The_neighbors_are_authored_families_with_their_own_house_job_and_a_door_close_to_the_couple()
    {
        var (world, _, _) = Load();
        var marina = Who(world, "Marina");
        foreach (var name in new[] { "Helena", "Marcos", "Dona Lúcia" })
        {
            var npc = Who(world, name);
            Assert.NotEqual(marina.Household, npc.Household);
            var home = world.FindHousehold(npc.Household!.Value)!;
            Assert.NotNull(home.Dwelling);
            var building = world.FindBuilding(home.Dwelling!.Value)!;
            Assert.Contains("bed", HomeFurniture.Of(building, world.ObjectCatalog!).Select(p => p.Id)); // a mesma mobília do catálogo, posta pelo motor
            var door = PlayerGround.DoorOf(building)!.Value;
            var mine = PlayerGround.DoorOf(world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!)!.Value;
            double meters = Math.Max(Math.Abs(door.Doorstep.X - mine.Doorstep.X), Math.Abs(door.Doorstep.Y - mine.Doorstep.Y)) * world.Players.CellM;
            Assert.True(meters <= world.ObjectCatalog!.Social!.Rules.Visits!.MaxDistanceM, $"{name} a {meters} m"); // vizinhos: dentro do alcance de visita
            Assert.Null(npc.ControllerId);
        }

        Assert.Equal("vigia", world.Careers!.JobOf(Who(world, "Marcos").Id.Value)!.Career);
        Assert.Equal("ensino", world.Careers.JobOf(Who(world, "Helena").Id.Value)!.Career);
        Assert.Null(world.Careers.JobOf(Who(world, "Dona Lúcia").Id.Value)); // aposentada: vive em casa
        Assert.Equal(Who(world, "Helena").Spouse, Who(world, "Marcos").Id);
    }

    /// <summary>#694 com #204: o cargo de carreira também é trabalho. Quem o tem não conta como folgado para uma visita de vários dias.</summary>
    [Fact]
    public void Who_has_a_career_job_is_not_free_for_a_trip_of_days()
    {
        var (world, _, _) = Load();
        var helena = Who(world, "Helena");
        Assert.Null(helena.Employer);
        Assert.True(world.HasWork(helena));
        long now = world.CurrentDate.TotalHours, week = 7 * world.Calendar.HoursPerDay;
        Assert.InRange(LivingWorld.Simulation.Cities.Visits.VisitChoice.HoursUntilWork(world, helena, now, week), 0, 4 * world.Calendar.HoursPerDay);
        Assert.Equal(week, LivingWorld.Simulation.Cities.Visits.VisitChoice.HoursUntilWork(world, Who(world, "Dona Lúcia"), now, week));
    }

    [Fact]
    public void The_neighbors_live_on_their_own_for_days_eat_sleep_work_and_get_paid()
    {
        var (world, clock, _) = Load();
        var marcos = Who(world, "Marcos");
        long wallet = marcos.Wallet.Amount;
        Run(world, clock, 3L * 24 * 3_600_000, 1000);
        foreach (var name in new[] { "Helena", "Marcos", "Dona Lúcia" })
        {
            var npc = Who(world, name);
            Assert.True(npc.IsAlive);
            Assert.True(npc.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) > 5, $"{name} passou fome");
            Assert.True(npc.SleepNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) > 5, $"{name} não dormiu");
        }

        Assert.True(world.Careers!.JobOf(marcos.Id.Value)!.Earned > 0); // o emprego é do motor: o salário veio do escritório (#298: a carteira também paga o mercado da casa)
        Assert.NotEqual(wallet, marcos.Wallet.Amount);
        Assert.True(world.Careers!.JobOf(marcos.Id.Value)!.Shifts >= 2);
    }

    // ---------------- visitas ----------------

    /// <summary>#297 (AD-327, <c>custom.afterMeal</c>): com a refeição da casa para começar, a visita fica para depois de comer. A Dona Lúcia saía às 19h15 com o jantar pronto e a fome em 47 e
    /// comia às 20h25 com 39 (Shortfall360, semente 5). Mesmo instante, mesma vontade: com o dado ela não sai na hora, guarda a intenção e vai depois de comer; sem ele, sai.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_the_house_meal_about_to_start_the_neighbor_eats_before_visiting(bool rule)
    {
        var (world, clock, _) = Load(root => // #431: o elenco medido (o Paulo renumera as ids e a agenda de cada um)
        {
            SandboxFixtures.WithoutTradesman(root);
            CustomVisit(root, custom =>
            {
                custom["darkFactor"] = 1; // o jantar chega ao anoitecer: o costume do escuro (#281, #297) sortearia a ida, e a medida aqui é a refeição
                if (!rule) custom.Remove("afterMeal");
            });
        });
        RunToHour(world, clock, 15);
        var lucia = Who(world, "Dona Lúcia");
        // #468: e com as mãos livres: na agenda de hoje, no primeiro instante com o jantar à mão, é ela quem o cozinha, e quem cozinha não decide visita. #297: e já de volta do passeio da tarde, que pode acabar depois de o jantar ficar pronto
        for (int i = 0; i < 40_000 && (!HomePlan.MealAtHand(world, lucia, world.CurrentDate.TotalMilliseconds) || Visit(world, lucia) is not null || lucia.BodyTask is { Auto: false } || LivingWorld.Simulation.Careers.CareerWork.IsAway(world, lucia)); i++)
        {
            if (Visit(world, lucia) is null) Home(world, lucia); // a visita da tarde, se houve, termina antes
            clock.Tick(world, Step);
        }

        Assert.True(HomePlan.MealAtHand(world, lucia, world.CurrentDate.TotalMilliseconds), $"o jantar não chegou: hora {Hour(world)}");
        Assert.Null(Visit(world, lucia)); // a cena: em casa, sem visita em curso
        Assert.False(LivingWorld.Simulation.Careers.CareerWork.IsAway(world, lucia), "ainda no passeio");
        lucia.SetSocial(45, world.CurrentDate.TotalHours);
        Home(world, lucia);
        bool went = Visits.TryDecide(world, Ctx(world), lucia, planned: true);
        Assert.Equal(!rule, went); // antes: saía com o jantar para começar
        if (!rule) return;
        var intent = world.Careers!.VisitIntents!.Single(i => i.Visitor == lucia.Id.Value);
        Assert.Equal(Visits.WhyMeal, intent.Why); // a visita não se perde: espera a refeição
        Assert.Equal(0, intent.Tries);
        RunUntil(world, clock, () => Visit(world, lucia) is not null, 6 * 3_600_000L);
        Assert.NotNull(Visit(world, lucia)); // depois de comer, vai
        Assert.False(HomePlan.MealAtHand(world, lucia, world.CurrentDate.TotalMilliseconds), "saiu antes de comer");
    }

    private static void CustomVisit(JsonObject root, Action<JsonObject> edit)
    {
        var social = (root["Social"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"])!.DeepClone();
        edit(social["rules"]!["visits"]!["custom"]!.AsObject());
        root["Social"] = social;
    }

    /// <summary>#277, #296: sem ninguém que receba, a vontade de visitar não se gasta nem vira desistência: quando um vizinho volta para casa, a pessoa vai.</summary>
    [Fact]
    public void With_nobody_to_open_the_door_the_wish_to_visit_waits_for_someone_to_come_home()
    {
        var (world, clock, _) = Load();
        RunToHour(world, clock, 15);
        var lucia = Who(world, "Dona Lúcia");
        RunUntil(world, clock, () => Visit(world, lucia) is null && !LivingWorld.Simulation.Careers.CareerWork.IsAway(world, lucia) && lucia.BodyTask is not { Auto: false } && !HomePlan.MealAtHand(world, lucia, world.CurrentDate.TotalMilliseconds), 2 * 3_600_000L);
        lucia.SetSocial(45, world.CurrentDate.TotalHours);
        Home(world, lucia);
        foreach (var npc in world.Npcs.Where(n => n.Household != lucia.Household))
        {
            npc.ExitBuilding();
            npc.SetFine(null);
            npc.MoveTo(new(0, 0), 0);
        }

        Assert.False(Visits.TryDecide(world, Ctx(world), lucia, planned: true));
        Assert.DoesNotContain(world.Careers?.VisitIntents ?? [], i => i.Visitor == lucia.Id.Value && i.GaveUpMs != 0);
        Assert.Equal(45, lucia.SocialNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds), 1);
        Home(world, Who(world, "Seu Joaquim"));
        Assert.True(Visits.TryDecide(world, Ctx(world), lucia, planned: true));
        Assert.Equal(Who(world, "Seu Joaquim").Id.Value, Visit(world, lucia)!.Host);
    }

    [Fact]
    public void A_lonely_neighbor_leaves_home_walks_cell_by_cell_to_the_door_and_rings()
    {
        var (world, clock, _) = Load();
        RunToHour(world, clock, 15); // #410 (AD-328): de tarde, entre as refeições (às 11 o almoço de quem visita é um uso da casa e ele come antes de sair, #297)
        var lucia = Who(world, "Dona Lúcia");
        var marina = Who(world, "Marina");
        var state = Wants(world, clock, lucia);
        Assert.Equal("walk", state.Stage);
        Assert.NotNull(lucia.BodyTask);
        var hops = new HashSet<(int, int)> { (lucia.CurrentLocation.X, lucia.CurrentLocation.Y) };
        RunUntil(world, clock, () => { hops.Add((lucia.CurrentLocation.X, lucia.CurrentLocation.Y)); return Visit(world, lucia) is not { Stage: "walk" }; }, 120_000, 250);
        var ringing = Visit(world, lucia)!;
        Assert.Equal("ring", ringing.Stage);
        var door = PlayerGround.DoorOf(world.FindBuilding(new LivingWorld.Domain.Shared.BuildingId(ringing.Building))!)!.Value;
        Assert.Equal(door.Doorstep, lucia.CurrentLocation); // chegou à soleira do vizinho
        Assert.Equal("Esperando à porta", PlayerTasks.Of(world, lucia)!.Label); // o motor diz o que ela faz, o texto é do dado
        Assert.NotEqual(marina.Household, lucia.Household);
        Assert.True(hops.Count >= 5, $"andou {hops.Count} células"); // célula a célula pela rua, não um salto
    }

    [Fact]
    public void The_player_hears_the_doorbell_receives_the_visitor_who_comes_in_chats_and_leaves_after_the_stay()
    {
        var (world, clock, service) = Load();
        RunToHour(world, clock, 15); // #297 (AD-327): de tarde, entre as refeições (às 11 a Dona Lúcia almoça antes de sair e chega com a Marina à mesa)
        var marina = Who(world, "Marina");
        var lucia = Who(world, "Dona Lúcia");
        Home(world, marina);
        Play(world, service, marina);
        double before = Affection(world, marina, lucia);
        Wants(world, clock, lucia);
        RunUntil(world, clock, () => Visit(world, lucia) is { Stage: "ring" }, 180_000);
        Assert.Equal("ring", Visit(world, lucia)!.Stage);

        var bell = world.Careers!.Notices.Last(n => n.Kind == Visits.DoorbellKind);
        Assert.Equal(marina.Id.Value, bell.Npc);
        Assert.Contains("Dona Lúcia", bell.Text);
        var offer = PlayerService.Reach(world, "alan")!.First();
        Assert.Equal("visit", offer.Kind); // o visitante à porta é a primeira oferta (o E principal atende)
        Assert.Equal(["receive", "send"], offer.Verbs);
        Assert.Equal(["Receber Dona Lúcia", "Mandar Dona Lúcia embora"], offer.Uses!.Select(u => u.Name));

        var answered = service.Interact(world, "alan", "visit", lucia.Id.Value, "receive");
        Assert.True(answered.IsSuccess, answered.Error);
        Assert.Equal("done", answered.Value!.Outcome);
        Assert.Equal("inside", Visit(world, lucia)!.Stage);
        Assert.Equal(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value.Value, PlayerGround.InsideBuilding(world, lucia)); // entrou na casa
        Assert.True(SocialInteractions.Active(lucia) && SocialInteractions.Active(marina), "recebida, ela bate papo com quem a recebeu"); // a conversa do dado (stayInteraction)
        Assert.NotEqual(PlayerGround.PoseOf(world, marina), PlayerGround.PoseOf(world, lucia)); // ao lado, não em cima de quem a recebeu
        Assert.True(Affection(world, marina, lucia) > before + 8); // primeira impressão + ser recebida: a relação nasce pelo dado
        Assert.True(Affection(world, lucia, marina) > 8);

        RunUntil(world, clock, () => Visit(world, lucia) is null, 4_000_000, 1000);
        Assert.Null(Visit(world, lucia));
        Assert.Null(lucia.Interior);
        Assert.Null(lucia.BodyTask);
        Assert.Equal(world.FindHousehold(lucia.Household!.Value)!.Location, lucia.CurrentLocation); // voltou para casa
        Assert.Contains(world.Careers.Notices, n => n.Kind == Visits.NoticeKind && n.Text.Contains("foi embora"));
    }

    [Fact]
    public void The_bell_takes_the_time_back_to_real_speed_so_the_visitor_does_not_give_up_before_the_player_sees_it()
    {
        var (world, clock, service) = Load(scenarioPlayers: true);
        RunToHour(world, clock, 15); // #410 (AD-328): de tarde, entre as refeições (às 11 o almoço de quem visita é um uso da casa e ele come antes de sair, #297)
        var marina = Who(world, "Marina");
        var lucia = Who(world, "Dona Lúcia");
        var host = new LivingWorld.Simulation.Hosting.SimulationHost(new LivingWorld.Simulation.Hosting.WorldHost(world, clock));
        Play(world, service, marina);
        Assert.True(service.SetSpeed(world, host, "alan", 300).IsSuccess);
        Assert.Equal(300, host.PlayerSpeed);
        Wants(world, clock, lucia);
        for (int i = 0; i < 4000 && Visit(world, lucia) is { Stage: "walk" }; i++) host.Cycle(service); // o hospedeiro roda os ciclos do jogador a 300×
        Assert.Equal("ring", Visit(world, lucia)!.Stage);
        Assert.Equal(1, host.PlayerSpeed); // a campainha tocou: o tempo desceu sozinho, antes dos 3 minutos de espera
        Assert.Contains(world.Careers!.Notices, n => n.Kind == Visits.DoorbellKind);
    }

    [Fact]
    public void The_player_can_send_the_visitor_away_and_the_visitor_walks_back_home_hurt()
    {
        var (world, clock, service) = Load();
        RunToHour(world, clock, 15); // #410 (AD-328): de tarde, entre as refeições (às 11 o almoço de quem visita é um uso da casa e ele come antes de sair, #297)
        var marina = Who(world, "Marina");
        var lucia = Who(world, "Dona Lúcia");
        Play(world, service, marina);
        Wants(world, clock, lucia);
        RunUntil(world, clock, () => Visit(world, lucia) is { Stage: "ring" }, 180_000);
        double theirs = Affection(world, lucia, marina);

        var sent = service.Interact(world, "alan", "visit", lucia.Id.Value, "send");
        Assert.True(sent.IsSuccess, sent.Error);
        Assert.Equal("refused", sent.Value!.Outcome);
        Assert.Equal("leave", Visit(world, lucia)!.Stage);
        Assert.Null(lucia.Interior);
        Assert.True(Affection(world, lucia, marina) < theirs + 8, "mandada embora não ganha a simpatia de ser recebida"); // o efeito é o dado de turnedAway
        RunUntil(world, clock, () => Visit(world, lucia) is null, 180_000);
        Assert.Equal(world.FindHousehold(lucia.Household!.Value)!.Location, lucia.CurrentLocation);
        Assert.Null(lucia.BodyTask);
    }

    [Fact]
    public void The_player_can_send_away_a_visitor_who_is_already_inside_after_the_stay_settled()
    {
        var (world, clock, service) = Load();
        RunToHour(world, clock, 15); // #410 (AD-328): de tarde, entre as refeições (às 11 o almoço de quem visita é um uso da casa e ele come antes de sair, #297)
        var marina = Who(world, "Marina");
        var lucia = Who(world, "Dona Lúcia");
        Home(world, marina);
        Play(world, service, marina);
        Wants(world, clock, lucia);
        RunUntil(world, clock, () => Visit(world, lucia) is { Stage: "ring" }, 180_000);
        Assert.True(service.Interact(world, "alan", "visit", lucia.Id.Value, "receive").IsSuccess);
        Assert.Equal(Visit(world, lucia)!.Building, PlayerGround.InsideBuilding(world, marina)); // a dona está em casa
        Run(world, clock, 10 * 60_000L, 1000); // a visita assenta: já não há campainha para atender
        Assert.Equal("inside", Visit(world, lucia)!.Stage);
        var offer = PlayerService.Reach(world, "alan")!.Single(o => o.Kind == "visit" && o.Id == lucia.Id.Value); // #281: sem janela de horas, outro vizinho acordado também pode estar de visita; a oferta é a da Dona Lúcia
        Assert.Equal(["dismiss"], offer.Verbs);
        Assert.Equal("Mandar Dona Lúcia embora", offer.Uses!.Single().Name); // a frase é do dado
        double before = Affection(world, lucia, marina);

        var sent = service.Interact(world, "alan", "visit", lucia.Id.Value, "dismiss");
        Assert.True(sent.IsSuccess, sent.Error);
        Assert.Equal("refused", sent.Value!.Outcome);
        Assert.Contains("fosse embora", sent.Value.Note);
        Assert.Equal("leave", Visit(world, lucia)!.Stage);
        Assert.Null(lucia.Interior);
        Assert.False(SocialInteractions.Active(lucia));
        Assert.True(Affection(world, lucia, marina) < before); // o efeito é o dado `dismissed`
        Assert.DoesNotContain(PlayerService.Reach(world, "alan")!, o => o.Kind == "visit" && o.Id == lucia.Id.Value);
        RunUntil(world, clock, () => Visit(world, lucia) is null, 180_000);
        Assert.Equal(world.FindHousehold(lucia.Household!.Value)!.Location, lucia.CurrentLocation);
        Assert.False(service.Interact(world, "alan", "visit", lucia.Id.Value, "dismiss").IsSuccess); // já foi
    }

    [Fact]
    public void A_visitor_beside_a_host_in_the_shower_stands_on_a_free_floor_cell_never_in_the_fixture_or_on_top_of_the_host()
    {
        var (world, _, _) = Load();
        var marina = Who(world, "Marina");
        var lucia = Who(world, "Dona Lúcia");
        var building = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var pieces = HomeFurniture.Of(building, world.ObjectCatalog!);
        var shower = pieces.First(p => p.Id == "shower" && p.Spot is not null).Spot!.Value;
        marina.EnterBuilding(building.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(shower.Floor), shower.Cell); // a dona toma banho
        lucia.EnterBuilding(building.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(shower.Floor), shower.Cell); // a visita chegou no mesmo lugar: o pior caso
        SocialInteractions.StandBeside(world, lucia, marina);
        var spot = lucia.Interior!.LocalCell;
        Assert.NotEqual(shower.Cell, spot); // não em cima de quem toma banho
        Assert.DoesNotContain(spot, HomeFurniture.CellsOf(pieces, world.ObjectCatalog!, shower.Floor)); // nem dentro de um móvel (o chuveiro, a banheira, a cama)
        Assert.True(Math.Max(Math.Abs(spot.X - shower.Cell.X), Math.Abs(spot.Y - shower.Cell.Y)) <= 2);
        Assert.Equal(building.Id, lucia.Interior.Building);
    }

    [Fact]
    public void When_the_player_does_not_answer_in_time_the_spouse_awake_at_home_answers_the_door_instead_of_the_visitor_giving_up()
    {
        var (world, clock, service) = Load();
        RunToHour(world, clock, 15); // #410 (AD-328): de tarde, entre as refeições (às 11 o almoço de quem visita é um uso da casa e ele come antes de sair, #297)
        var marina = Who(world, "Marina");
        var rafael = Who(world, "Rafael");
        var lucia = Who(world, "Dona Lúcia");
        world.Careers!.RemoveJob(rafael.Id.Value); // o marido está em casa, acordado
        Home(world, rafael);
        Play(world, service, marina);
        Wants(world, clock, lucia);
        RunUntil(world, clock, () => Visit(world, lucia) is { Stage: "ring" }, 180_000);
        Assert.Equal(marina.Id.Value, Visit(world, lucia)!.Asker); // a campainha toca para o jogador

        Run(world, clock, 4 * 60_000L); // o dado dá 3 minutos para o jogador atender
        Assert.Contains(world.Careers!.Notices, n => n.Kind == Visits.NoticeKind && n.Text.Contains("atendeu"));
        Assert.DoesNotContain(world.Careers!.Notices, n => n.Kind == Visits.NoticeKind && n.Text.Contains("esperou"));
        Assert.True(Visit(world, lucia) is null || Visit(world, lucia)!.Host == rafael.Id.Value, "o marido atendeu");
    }

    // ---------------- #280: quem está ocupado atende a porta (interruptibilidade em dado) ----------------

    private static void Use(WorldState world, Npc npc, string piece, string useId)
    {
        var house = world.FindBuilding(world.FindHousehold(npc.Household!.Value)!.Dwelling!.Value)!;
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
        int index = pieces.ToList().FindIndex(p => p.Id == piece);
        var begun = ObjectUsage.Begin(world, Ctx(world), npc, house.Id.Value, index, useId);
        Assert.True(begun.IsSuccess, begun.Error);
    }

    [Fact]
    public void Who_is_in_the_shower_does_not_answer_the_door_but_who_watches_tv_does_for_the_player_body_and_the_npc_alike()
    {
        var (world, clock, service) = Load();
        RunToHour(world, clock, 11);
        var marina = Who(world, "Marina");
        var rafael = Who(world, "Rafael");
        world.Careers!.RemoveJob(rafael.Id.Value);
        Home(world, rafael);
        Play(world, service, marina); // a esposa é o corpo do jogador: quem atende pelo motor é o marido
        ObjectUsage.Stop(world, Ctx(world), marina); // #316: com os minutos de trocar de roupa, às 11h ela já estava na TV que o teste dá ao marido; o jogador a tira de lá
        var home = world.FindHousehold(rafael.Household!.Value)!;
        Use(world, rafael, "shower", "shower");
        Assert.Null(Visits.Answerer(world, home)); // o NPC no banho não atende
        ObjectUsage.Stop(world, Ctx(world), rafael);
        Use(world, rafael, "tv", "watch");
        Assert.Equal(rafael.Id.Value, Visits.Answerer(world, home)?.Id.Value); // vendo TV levanta e atende
        ObjectUsage.Stop(world, Ctx(world), rafael);
        Home(world, marina);
        var rules = world.ObjectCatalog!.Social!.Rules.Visits!;
        Use(world, marina, "toilet", "toilet");
        Assert.Null(Visits.PlayerHost(world, home, rules)); // o corpo do jogador no vaso também não ouve a oferta
        ObjectUsage.Stop(world, Ctx(world), marina);
        Use(world, marina, "tv", "watch");
        Assert.Equal(marina.Id.Value, Visits.PlayerHost(world, home, rules)?.Id.Value);
    }

    [Fact]
    public void The_spouse_busy_with_a_piece_stops_it_to_answer_when_the_player_does_not_and_then_talks_with_the_visitor()
    {
        var (world, clock, service) = Load();
        RunToHour(world, clock, 15); // #410 (AD-328): de tarde, entre as refeições (às 11 o almoço de quem visita é um uso da casa e ele come antes de sair, #297)
        var marina = Who(world, "Marina");
        var rafael = Who(world, "Rafael");
        var lucia = Who(world, "Dona Lúcia");
        world.Careers!.RemoveJob(rafael.Id.Value);
        Home(world, rafael);
        Play(world, service, marina);
        Wants(world, clock, lucia);
        RunUntil(world, clock, () => Visit(world, lucia) is { Stage: "ring" }, 180_000);
        ObjectUsage.YieldAuto(world, Ctx(world), marina); // #295: a sessão de TV da Marina (por vontade) dura o programa; o jogador que a assumiu levanta para atender ou não: a TV fica para o Rafael
        Use(world, rafael, "tv", "watch"); // 30 minutos de TV: ainda está nela quando a espera do jogador acaba
        bool busyWhenTheTimeRanOut = false;
        for (int i = 0; i < 200 && Visit(world, lucia) is { Stage: "ring" }; i++)
        {
            busyWhenTheTimeRanOut = ObjectUsage.Active(rafael);
            Run(world, clock, 2_000L);
        }

        Assert.True(busyWhenTheTimeRanOut, "o marido estava na TV quando a campainha foi dada como sem resposta do jogador");
        RunUntil(world, clock, () => Visit(world, lucia) is { Stage: "inside" }, 120_000);
        Assert.Contains(world.Careers!.Notices, n => n.Kind == Visits.NoticeKind && n.Text.Contains("atendeu"));
        Assert.Equal(rafael.Id.Value, Visit(world, lucia)!.Host);
        Assert.False(ObjectUsage.Active(rafael), "largou a TV para receber");
        Assert.True(SocialInteractions.Active(lucia) && SocialInteractions.Active(rafael), "e conversa com a visita");
    }

    [Fact]
    public void A_doorbell_nobody_answers_times_out_and_the_visitor_gives_up()
    {
        var (world, clock, service) = Load();
        RunToHour(world, clock, 15); // #410 (AD-328): de tarde, entre as refeições (às 11 o almoço de quem visita é um uso da casa e ele come antes de sair, #297)
        var marina = Who(world, "Marina");
        var lucia = Who(world, "Dona Lúcia");
        Play(world, service, marina);
        Wants(world, clock, lucia);
        RunUntil(world, clock, () => Visit(world, lucia) is { Stage: "ring" }, 180_000);
        double before = Affection(world, lucia, marina);

        Run(world, clock, 4 * 60_000L); // o dado dá 3 minutos para o jogador atender
        Assert.NotEqual("ring", Visit(world, lucia)?.Stage);
        Assert.Contains(world.Careers!.Notices, n => n.Kind == Visits.NoticeKind && n.Text.Contains("esperou"));
        Assert.True(Affection(world, lucia, marina) <= before);
        RunUntil(world, clock, () => Visit(world, lucia) is null, 180_000);
        Assert.Equal(world.FindHousehold(lucia.Household!.Value)!.Location, lucia.CurrentLocation);
    }

    [Fact]
    public void An_npc_host_decides_by_the_welcome_terms_of_the_catalog()
    {
        // sem jogador: Marina (a de menor id acordada em casa) atende; a chance vem do dado, sorteada pelo RNG do mundo
        foreach (var (welcome, enters) in new[] { (1000, true), (-1000, false) })
        {
            var (world, clock, _) = Load(root => Social(root, s => s["rules"]!["visits"]!["welcome"]!["base"] = welcome));
            RunToHour(world, clock, 15); // #410 (AD-328): de tarde, entre as refeições (às 11 o almoço de quem visita é um uso da casa e ele come antes de sair, #297)
            var lucia = Who(world, "Dona Lúcia");
            var marina = Who(world, "Marina");
            Home(world, marina);
            Wants(world, clock, lucia);
            RunUntil(world, clock, () => Visit(world, lucia) is not { Stage: "walk" or "ring" }, 240_000);
            if (enters)
            {
                Assert.Equal("inside", Visit(world, lucia)!.Stage);
                Assert.Equal(Visit(world, lucia)!.Building, PlayerGround.InsideBuilding(world, lucia));
                Assert.True(Affection(world, world.FindNpc(new LivingWorld.Domain.Shared.NpcId(Visit(world, lucia)!.Host))!, lucia) > 8);
            }
            else
            {
                Assert.Equal("leave", Visit(world, lucia)?.Stage);
                Assert.Null(lucia.Interior);
                Assert.True(Affection(world, lucia, marina) < 0 + 8);
            }
        }
    }

    [Fact]
    public void Visitors_only_go_where_someone_is_home_the_dark_is_a_soft_custom_and_nobody_goes_without_the_need()
    {
        // #281: "não se visita de noite" deixou de ser janela de horas e virou costume do dado (custom.darkFactor: a chance cai no escuro, não zera).
        var (world, clock, _) = Load(root => Social(root, s => s["rules"]!["visits"]!["custom"]!["darkFactor"] = 0)); // costume absoluto: o mesmo "nunca de madrugada" de antes, agora por dado
        var lucia = Who(world, "Dona Lúcia");
        RunToHour(world, clock, 3);
        lucia.SetSocial(0, world.CurrentDate.TotalHours);
        for (int i = 0; i < 400; i++) { Assert.False(Visits.TryDecide(world, Ctx(world), lucia)); clock.Tick(world, Step); }
        RunToHour(world, clock, 12);
        lucia.SetSocial(100, world.CurrentDate.TotalHours); // sem vontade de companhia
        for (int i = 0; i < 400; i++) { Assert.False(Visits.TryDecide(world, Ctx(world), lucia)); clock.Tick(world, Step); }
    }

    [Fact]
    public void With_the_shipped_custom_the_dark_only_lowers_the_chance_to_visit_it_does_not_forbid()
    {
        // quantas visitas do mundo começam no escuro, em três dias, com as pessoas à vontade de companhia (a conta é do motor: cada sondagem sorteia pelo RNG do mundo)
        // #358: somadas em duas sementes (272 e 273): a chance baixa do costume dá 0 a 5 visitas por semente em três dias, e uma semente só podia cair em 0 por acaso (a 272 caiu de 2 para 0 quando
        // quem mora só passou a cozinhar uma porção por refeição; a 273 seguiu em 2; base 2+2 de 11+8 sem o costume, agora 0+2 de 9+9)
        // #638 (AD-412): somadas em quatro (272–275): com quem chega ao posto entrando no canteiro na chegada a 272 foi de 2 para 4 e as duas empataram com o "sem costume" (12 a 12) por acaso
        // #380: a comparação soma treze (272–284); com quatro a margem era de 5 visitas (24 contra 29). Medido: 68 contra 100, e só na 272, na 274 e na 281 o "sem costume" tem menos.
        ulong[] first = [272, 273, 274, 275], all = [.. Enumerable.Range(272, 13).Select(s => (ulong)s)];
        List<double> DarkStarts(ulong[] seeds, Action<JsonObject>? edit) => [.. seeds.SelectMany(seed => NightStartsOf(seed, edit))];
        List<double> NightStartsOf(ulong seed, Action<JsonObject>? edit) // as horas depois do pôr do sol (negativo: antes do nascer, na madrugada) em que cada visita começou no escuro
        {
            var (world, clock, _) = Load(root => // #295: o costume do escuro sem a sessão da TV no meio (quem está no programa à noite não chega à procura de companhia: isso é da TV, não do costume)
            {
                SandboxFixtures.WithoutPastimeSessions(root);
                if (edit is not null) Social(root, s => edit(s["rules"]!["visits"]!.AsObject()));
            }, seed);
            var seen = new HashSet<(long, long)>();
            var since = new List<double>();
            for (long end = world.CurrentDate.TotalMilliseconds + 3L * 24 * 3_600_000; world.CurrentDate.TotalMilliseconds < end;)
            {
                clock.Tick(world, 1000);
                long now = world.CurrentDate.TotalMilliseconds;
                foreach (var n in world.Npcs)
                    if (n.IsAlive && Visits.Of(world, n.Id.Value) is { } v && HomeTending.IsDarkAt(world, v.StartedMs) && seen.Add((v.Visitor, v.StartedMs)))
                    {
                        double hour = v.StartedMs / 3_600_000.0 % 24, sunset = 12 + world.Weather!.DaylightMinutes / 120.0;
                        since.Add(hour >= 12 ? hour - sunset : hour - 12); // de madrugada, negativo (fora de qualquer começo de noite)
                    }

                foreach (var n in world.Npcs) if (n.IsAlive && HomeTending.IsDarkAt(world, now)) n.SetSocial(0, world.CurrentDate.TotalHours);
            }

            return since;
        }

        // #297 (AD-327): o costume absoluto do escuro é o darkFactor 0 sem o que leva a decisão para o começo da noite por projeto: o começo da noite perto de casa para quem está só (duskHours) e a
        // visita decidida de dia que espera a refeição (afterMeal). Com eles ligados e o darkFactor 0, na 272 o Rafael sai 10 min depois do pôr do sol para a visita que decidiu antes do jantar, e o
        // Seu Joaquim, só em casa, toca no vizinho perto 11 min depois do pôr do sol: o começo da noite, não a noite. Isso também se afere abaixo: nenhuma visita começa depois desse começo.
        var starts = DarkStarts(all, null);
        int shipped = starts.Count, none = DarkStarts(all, v => v["custom"]!["darkFactor"] = 1).Count;
        int absolute = DarkStarts(first, v => { v["custom"]!["darkFactor"] = 0; v["custom"]!["duskHours"] = 0; v["custom"]!["afterMeal"] = false; }).Count;
        var dusk = DarkStarts(first, v => v["custom"]!["darkFactor"] = 0);
        double duskHours = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!["rules"]!["visits"]!["custom"]!["duskHours"]!.GetValue<double>();
        Assert.Equal(0, absolute); // o costume absoluto fecha a noite
        Assert.All(dusk, h => Assert.InRange(h, 0, duskHours)); // com o darkFactor 0 e o resto do dado, só o começo da noite, nunca a madrugada nem a noite funda
        Assert.True(shipped > 0 && shipped < none, $"o costume tira visitas da noite sem proibir (com {shipped}, sem {none}): ao menos uma e menos que sem o costume");
        var again = DarkStarts(first, null);
        Assert.Equal(starts.Take(again.Count), again); // determinismo
    }

    [Fact]
    public void The_player_visits_a_neighbor_the_door_offers_the_bell_not_the_entrance_and_the_host_decides()
    {
        var (world, clock, service) = Load(root => Social(root, s => s["rules"]!["visits"]!["welcome"]!["base"] = 1000));
        RunToHour(world, clock, 11);
        var marina = Who(world, "Marina");
        var lucia = Who(world, "Dona Lúcia");
        Play(world, service, marina);
        Home(world, lucia);
        var house = world.FindBuilding(world.FindHousehold(lucia.Household!.Value)!.Dwelling!.Value)!;
        var door = PlayerGround.DoorOf(house)!.Value;
        PlayerGroundTeleport(marina, door.Doorstep);
        var offers = PlayerService.Reach(world, "alan")!;
        var at = offers.Single(o => o.Kind == "door" && o.Id == house.Id.Value);
        Assert.Equal(["ring"], at.Verbs); // não entra sem ser recebido
        Assert.Equal("Tocar a campainha", at.Uses!.Single().Name);
        Assert.False(service.Interact(world, "alan", "door", house.Id.Value, "enter").IsSuccess);

        double before = Affection(world, lucia, marina);
        var rang = service.Interact(world, "alan", "door", house.Id.Value, "ring");
        Assert.True(rang.IsSuccess, rang.Error);
        RunUntil(world, clock, () => PlayerGround.InsideBuilding(world, marina) == house.Id.Value, 30_000, 250);
        Assert.Equal(house.Id.Value, PlayerGround.InsideBuilding(world, marina)); // recebida: o corpo entra
        Assert.True(Affection(world, lucia, marina) > before + 8);
        Assert.Contains("conheceram", rang.Value!.Note); // primeira vez: conhecer-se
    }

    [Fact]
    public void A_host_that_refuses_keeps_the_player_outside_and_nobody_home_means_nobody_answers()
    {
        var (world, clock, service) = Load(root => Social(root, s => s["rules"]!["visits"]!["welcome"]!["base"] = -1000));
        RunToHour(world, clock, 11);
        var marina = Who(world, "Marina");
        var lucia = Who(world, "Dona Lúcia");
        Play(world, service, marina);
        Home(world, lucia);
        var house = world.FindBuilding(world.FindHousehold(lucia.Household!.Value)!.Dwelling!.Value)!;
        PlayerGroundTeleport(marina, PlayerGround.DoorOf(house)!.Value.Doorstep);
        var refused = service.Interact(world, "alan", "door", house.Id.Value, "ring");
        Assert.True(refused.IsSuccess, refused.Error);
        Assert.Equal("refused", refused.Value!.Outcome);
        Assert.Contains("não recebe agora", refused.Value.Note);
        Assert.NotEqual(house.Id.Value, PlayerGround.InsideBuilding(world, marina)); // segue na rua

        var helena = world.FindBuilding(world.FindHousehold(Who(world, "Helena").Household!.Value)!.Dwelling!.Value)!; // às 11h Helena está no trabalho; Marcos é do plantão da noite (#281) e dormiria em casa: aqui ele está fora (na casa do casal)
        var marcos = Who(world, "Marcos");
        ObjectUsage.Stop(world, Ctx(world), marcos); // #363: fora de casa por construção; antes a passada das 11h o tirava do prédio no meio do uso da casa, e agora ele segue no lugar do uso
        if (marcos.Interior is not null) marcos.ExitBuilding();
        marcos.MoveTo(world.FindHousehold(marina.Household!.Value)!.Location, 0);
        PlayerGroundTeleport(marina, PlayerGround.DoorOf(helena)!.Value.Doorstep);
        var empty = service.Interact(world, "alan", "door", helena.Id.Value, "ring");
        Assert.True(empty.IsSuccess, empty.Error);
        Assert.Equal("refused", empty.Value!.Outcome);
        Assert.Contains("Ninguém atendeu", empty.Value.Note);
    }

    // ---------------- dado, determinismo e disco ----------------

    [Fact]
    public void Without_the_visits_block_nobody_visits_and_a_bad_block_names_the_field()
    {
        var (world, clock, _) = Load(root => Social(root, s => s["rules"]!.AsObject().Remove("visits")));
        Assert.Null(world.ObjectCatalog!.Social!.Rules.Visits);
        RunToHour(world, clock, 11);
        Wants(world, clock, Who(world, "Dona Lúcia"), tries: 600);
        Assert.Null(world.Careers?.Visits);

        var bad = ScenarioLoaderV2.LoadWorld(Edited(root => Social(root, s => s["rules"]!["visits"]!["stayInteraction"] = "nao-existe")));
        Assert.False(bad.IsSuccess);
        Assert.Contains("Social.rules.visits.stayInteraction", bad.Error);
        var badTerm = ScenarioLoaderV2.LoadWorld(Edited(root => Social(root, s => s["rules"]!["visits"]!["want"]!["terms"]!.AsArray().Add(JsonNode.Parse("""{"of":"mine.nada","weight":1}""")))));
        Assert.False(badTerm.IsSuccess);
        Assert.Contains("Social.rules.visits.want", badTerm.Error);
        var badUse = ScenarioLoaderV2.LoadWorld(Edited(root => Social(root, s => s["rules"]!["visits"]!["cannotAnswer"]!.AsArray().Add("banho-que-nao-existe")))); // #280: o id do uso é conferido contra os objetos do catálogo
        Assert.False(badUse.IsSuccess);
        Assert.Contains("cannotAnswer", badUse.Error);
    }

    [Fact]
    public void The_same_seed_replays_the_same_visits_and_a_visit_in_progress_survives_the_snapshot()
    {
        string Day(ulong seed)
        {
            var (world, clock, _) = Load(seed: seed);
            Run(world, clock, 30L * 3_600_000, 1000);
            return WorldSnapshot.CanonicalHash(world);
        }

        Assert.Equal(Day(77), Day(77));

        var (w, c, _) = Load();
        RunToHour(w, c, 15); // #410 (AD-328): de tarde, entre as refeições
        var lucia = Who(w, "Dona Lúcia");
        Wants(w, c, lucia);
        Run(w, c, 6_000);
        var json = WorldSnapshot.Serialize(w);
        var restored = WorldSnapshot.Deserialize(json);
        Assert.Equal(WorldSnapshot.CanonicalHash(w), WorldSnapshot.CanonicalHash(restored));
        Assert.Equal(Visit(w, lucia)!.Stage, Visits.Of(restored, lucia.Id.Value)!.Stage);
    }

    private static void Social(JsonObject root, Action<JsonObject> edit)
    {
        var social = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.AsObject();
        edit(social);
        root["Social"] = social.DeepClone();
    }

    private static string Edited(Action<JsonObject> edit)
    {
        var root = SandboxFixtures.Parse();
        edit(root);
        return root.ToJsonString();
    }

    private static void PlayerGroundTeleport(Npc body, LivingWorld.Domain.Geography.CellCoord cell)
    {
        if (body.Interior is not null) body.ExitBuilding();
        body.MoveTo(cell, 0);
        body.SetFine(new FinePose(cell.X * FinePose.PerCell + 500, cell.Y * FinePose.PerCell + 500, 0, 0, 0));
    }

    private static VisitState Wants(WorldState world, WorldClock clock, Npc visitor, int tries) => Wants2(world, clock, visitor, tries);

    private static VisitState Wants2(WorldState world, WorldClock clock, Npc visitor, int tries)
    {
        for (int i = 0; i < tries; i++)
        {
            visitor.SetSocial(0, world.CurrentDate.TotalHours);
            clock.Tick(world, Step);
            Visits.TryDecide(world, Ctx(world), visitor);
        }

        return null!;
    }
}
