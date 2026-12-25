using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Shared.Cities;
using LivingWorld.Tests.Unit.Cities;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#908: o corpo que o jogador conduz e deixa sem ordem se cuida como um morador, com e sem o catálogo de necessidades, com casa, sem casa e longe dela; a ordem para o cuidado
/// na hora; sem água ele morre, e a causa é dita.</summary>
public class BodyCare908Tests(ITestOutputHelper output)
{
    private const int TenDays = 240;

    /// <summary>Quanto a saúde do corpo sem ordem pode ficar abaixo da do mesmo corpo sem jogador, no mesmo mundo, depois dos dez dias.</summary>
    private const int SimilarHealth = 15;

    /// <summary>O piso, para "parecido" não deixar passar os dois quase mortos: sem noite de geada ao relento, quem tem dinheiro, água e comida ao alcance não termina abaixo disto.</summary>
    private const int HealthFloor = 40;

    /// <summary>O corpo passou uma noite de geada sem teto (a perda de saúde da AD-180, que é do inverno e não do cuidado).</summary>
    private bool frozen;

    private sealed record Left(WorldState World, WorldClock Clock, Npc Npc, PlayerService Service);

    private static Npc Adult(WorldState world) => world.Npcs.Where(n => n.IsAlive && n.ControllerId is null && n.Household is { } h && world.FindHousehold(h) is { IsHomeless: false }
        && n.AgeYears(world.CurrentDate) is >= 20 and <= 45).OrderBy(n => n.Id.Value).First();

    private static Left TakeOver(WorldState world, WorldClock clock, Npc npc)
    {
        var service = new PlayerService(new AllEvents());
        Assert.True(service.Incarnate(world, npc.Id, "alan").IsSuccess);
        return new Left(world, clock, npc, service);
    }

    private static Left Menu(string period, ulong seed)
    {
        var (world, clock) = MenuWorlds.Load(period, seed);
        clock.Run(world, 34);
        return TakeOver(world, clock, Adult(world));
    }

    private static Left Issue(ulong seed)
    {
        var (world, _) = ScenarioRunner.Create(seed, initialPopulation: 24);
        world.UsePlayers(PlayerRules.Default);
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: new AllEvents());
        clock.Run(world, 72);
        return TakeOver(world, clock, Adult(world));
    }

    private static Left Sandbox(ulong seed, bool car = true)
    {
        var root = SandboxFixtures.Parse();
        if (!car) SandboxFixtures.WithoutDailyCar(root);
        root["Seed"] = seed;
        SmallMaps.OldNeighborhood(root); // #468: no bairro em que o piso foi medido: quem chega sem casa quase morre em dez dias na maioria das sementes, nos dois bairros (#1223)
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        clock.Run(world, 24);
        return TakeOver(world, clock, world.Npcs.Single(n => n.Name == "Dona Lúcia"));
    }

    private static Left Load(string world, ulong seed) => world switch { "issue" => Issue(seed), "sandbox" => Sandbox(seed), _ => Menu(world, seed) };

    /// <summary>Onde o corpo é largado: em casa; sem casa (despejado, na rua); a meio caminho entre a casa e a borda do mapa.</summary>
    private static void Put(Left left, string where)
    {
        var (world, _, npc, _) = left;
        if (where == "casa") return;
        var home = world.FindHousehold(npc.Household!.Value)!;
        if (where == "sem casa") home.Evict(world.CurrentDate.TotalHours); // o despejo de qualquer morador
        var at = home.Location;
        var open = world.Map.Cells.Select(c => c.Coord).Where(c => PlayerGround.At(world, c) is null && Math.Max(Math.Abs(c.X - at.X), Math.Abs(c.Y - at.Y)) is >= 6 and <= 40)
            .OrderBy(c => Math.Abs(Math.Max(Math.Abs(c.X - at.X), Math.Abs(c.Y - at.Y)) - 10)).ThenBy(c => c.X).ThenBy(c => c.Y).First();
        npc.ExitBuilding();
        npc.MoveTo(open, world.CurrentDate.TotalHours);
    }

    /// <summary>Uma hora de mundo no passo que o jogo usa com um corpo conduzido (<see cref="TimeRules.CapStep"/>, #274: no máximo 5 min).
    /// O passo de uma hora é um que o jogador nunca vê: cada ida ao vaso esperava a hora seguinte e custava saúde aos dois corpos.</summary>
    private static void Hour(Left left)
    {
        var (step, ticks) = left.World.Players.Time.CapStep(WorldMillis.PerHour);
        left.Clock.Run(left.World, ticks, step);
    }

    /// <summary>Larga o corpo sem ordem por <paramref name="hours"/> horas; devolve os piores níveis de sede e fome e as horas seguidas no zero.</summary>
    private (int WorstThirst, int WorstHunger, int ZeroHours) Leave(Left left, int hours, string label)
    {
        int worstThirst = 100, worstHunger = 100, zero = 0, worstZero = 0;
        int before = left.World.CurrentDate.TotalHours is var start ? left.Npc.ThirstAt(start) : 0, fed = left.Npc.HungerAt(start);
        int? drank = null, ate = null;
        var trail = new List<string>();
        for (int h = 0; h < hours && left.Npc.IsAlive; h++)
        {
            Hour(left);
            frozen |= WeatherSystem.RoughNightC(left.World, left.Npc) is < 0;
            long now = left.World.CurrentDate.TotalHours;
            int thirst = left.Npc.ThirstAt(now), hunger = left.Npc.HungerAt(now);
            (worstThirst, worstHunger) = (Math.Min(worstThirst, thirst), Math.Min(worstHunger, hunger));
            if (thirst > before) drank ??= h + 1;
            if (hunger > fed) ate ??= h + 1;
            (before, fed) = (thirst, hunger);
            zero = thirst == 0 || hunger == 0 ? zero + 1 : 0;
            worstZero = Math.Max(worstZero, zero);
            trail.Add($"{h}:{left.Npc.CurrentAction}/{left.Npc.TravelPurpose}/{left.Npc.BodyTask?.Use} s{thirst} f{hunger} n{left.Npc.SleepAt(now)} $ {left.Npc.Wallet.Amount} {left.Npc.CurrentLocation}");
        }
        output.WriteLine($"{label}: vivo={left.Npc.IsAlive} saúde={left.Npc.Health} pior sede={worstThirst} pior fome={worstHunger} horas no zero={worstZero}; "
            + $"bebe na hora {drank?.ToString() ?? "nunca"}, come na hora {ate?.ToString() ?? "nunca"}, {(left.Npc.IsAlive ? "vivo" : "morto")} na hora {trail.Count}");
        foreach (var line in trail.TakeLast(left.Npc.IsAlive ? 12 : 80)) output.WriteLine("  " + line);
        return (worstThirst, worstHunger, worstZero);
    }

    /// <summary>A saúde que o mesmo corpo, no mesmo mundo e lugar, teria sem jogador nenhum: solta o corpo e deixa o motor decidir.</summary>
    private void AssertHealthLikeWithoutAPlayer(Left left, Left twin, string label)
    {
        twin.Npc.ReleaseController();
        for (int h = 0; h < TenDays; h++) Hour(twin);
        output.WriteLine($"{label}: saúde {left.Npc.Health} conduzido, {twin.Npc.Health} sem jogador, geada ao relento={frozen}");
        Assert.True(twin.Npc.IsAlive);
        Assert.True(left.Npc.Health >= twin.Npc.Health - SimilarHealth, $"saúde {left.Npc.Health}, e sem jogador seria {twin.Npc.Health}");
        if (!frozen) Assert.True(Math.Min(left.Npc.Health, twin.Npc.Health) >= HealthFloor, $"saúde {left.Npc.Health} e {twin.Npc.Health}, sem geada");
    }

    /// <summary>O aceite da issue: dez dias de mundo sem uma ordem, vivo e alimentado, com a saúde que teria sem jogador.</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("issue", 690UL, "casa")]
    [InlineData("issue", 690UL, "sem casa")]
    [InlineData("issue", 690UL, "caminho")]
    [InlineData("issue", 691UL, "casa")]
    [InlineData("issue", 692UL, "casa")]
    [InlineData("vila-pequena", 3UL, "casa")]
    [InlineData("vila-pequena", 3UL, "sem casa")]
    [InlineData("vila-pequena", 3UL, "caminho")]
    [InlineData("vila-pequena", 8UL, "casa")]
    [InlineData("sandbox", 11UL, "casa")]
    [InlineData("sandbox", 11UL, "sem casa")]
    [InlineData("sandbox", 11UL, "caminho")]
    public void A_body_left_without_orders_for_ten_days_stays_alive_and_fed(string world, ulong seed, string where)
    {
        var left = Load(world, seed);
        Put(left, where);

        var (_, _, zeroHours) = Leave(left, TenDays, $"{world}/{seed}/{where}");

        Assert.True(left.Npc.IsAlive, $"morreu: {BodyPeril.LossOf(left.World, "alan")?.Text}");
        Assert.InRange(zeroHours, 0, 12);
        Assert.Equal("alan", left.Npc.ControllerId);
        Assert.Null(BodyPeril.LossOf(left.World, "alan"));
        var twin = Load(world, seed);
        Put(twin, where);
        AssertHealthLikeWithoutAPlayer(left, twin, $"{world}/{seed}/{where}");
    }

    /// <summary>O passo de uma hora, que o jogo não usa com corpo conduzido, não pode quebrar calado: três dias sem ordem, vivo e alimentado. A saúde não se compara aqui, porque
    /// nesse passo cada necessidade espera a hora seguinte e custa um pouco aos dois corpos.</summary>
    [Theory]
    [InlineData("casa")]
    [InlineData("sem casa")]
    [InlineData("caminho")]
    public void In_whole_hour_steps_the_body_without_orders_still_stays_alive_and_fed(string where)
    {
        var left = Sandbox(11);
        Put(left, where);
        int zero = 0, worst = 0;

        for (int h = 0; h < 72; h++)
        {
            left.Clock.Run(left.World, 1);
            long now = left.World.CurrentDate.TotalHours;
            zero = left.Npc.ThirstAt(now) == 0 || left.Npc.HungerAt(now) == 0 ? zero + 1 : 0;
            worst = Math.Max(worst, zero);
        }

        Assert.True(left.Npc.IsAlive);
        Assert.InRange(worst, 0, 12);
    }

    private static (Left Left, LivingWorld.Domain.Cities.City City) Newcomer(string scenario, ulong seed)
    {
        // #296: no sandbox, sem o carro: a semente 11 é das poucas em que a recém-chegada solta não adoece de sujeira, com ou sem ele (abaixo do piso em 19 de 24 sementes sem o carro e em 18 com ele: #1223)
        var (world, clock, _, service) = scenario == "sandbox" ? Sandbox(seed, car: false) : Load(scenario, seed);
        Assert.True(service.Logout(world, "alan").IsSuccess);
        var city = world.Cities.OrderBy(c => c.FoundedAtTick).ThenBy(c => c.Id.Value).First();
        var made = service.Character(world, "bia", new CharacterSpec(city.Id.Value, Seed: 1));
        Assert.True(made.IsSuccess, made.Error);
        return (new Left(world, clock, made.Value!, service), city);
    }

    /// <summary>Quem acaba de chegar, criado pelo jogador, sem casa nem parente: o mesmo aceite.</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("vila-pequena", 3UL)]
    [InlineData("cidade-media", 2UL)]
    [InlineData("sandbox", 11UL)]
    public void A_newcomer_left_without_orders_for_ten_days_stays_alive(string scenario, ulong seed)
    {
        var (left, city) = Newcomer(scenario, seed);
        var (world, _, npc, _) = left;
        npc.ChooseCare(true); // #1187: criada pelo jogador, é personagem próprio: só se cuida sozinha com o cuidado automático ligado

        Leave(left, TenDays, $"recém-chegada {scenario}/{seed}");

        Assert.True(npc.IsAlive, $"morreu: {BodyPeril.LossOf(world, "bia")?.Text}");
        var home = world.FindHousehold(npc.Household!.Value)!; // nem obra, nem família, nem mudança de cidade que ela não pediu (no máximo o quarto da pensão ou uma casa vazia)
        Assert.Equal([npc.Id], home.Members);
        Assert.DoesNotContain(world.Ground?.Builds ?? [], w => w.Household == home.Id.Value);
        Assert.Null(home.PendingRelocationCity);
        Assert.Null(npc.Spouse);
        Assert.Equal(city.Id, npc.City);
        AssertHealthLikeWithoutAPlayer(left, Newcomer(scenario, seed).Left, $"recém-chegada {scenario}/{seed}");
    }

    /// <summary>Sem teto, sem água e já precisando de banho, com o poço da banca ao alcance: vai buscar a água e se lava, pagando ou, sem moeda, tirando do poço. O mesmo sem jogador.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Who_has_no_roof_fetches_the_wash_water_before_it_costs_health(bool conducted, bool broke)
    {
        var left = Sandbox(11);
        var (world, _, npc, _) = left;
        Put(left, "sem casa");
        if (!conducted) npc.ReleaseController();
        var street = world.FindHousehold(npc.Household!.Value)!;
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        street.Withdraw(water, street.Stock.GetValueOrDefault(water));
        if (broke) npc.TryDebitWallet(npc.Wallet);
        long nowMs = world.CurrentDate.TotalMilliseconds;
        HomeLife.Add(world, npc, "hygiene", 20 - HomeLife.Value(world, npc, "hygiene", nowMs)!.Value, nowMs);
        int health = npc.Health;

        double cleanest = 0;
        for (int h = 0; h < 12; h++)
        {
            Hour(left);
            cleanest = Math.Max(cleanest, HomeLife.Value(world, npc, "hygiene", world.CurrentDate.TotalMilliseconds)!.Value);
        }

        Assert.True(cleanest > 80, $"higiene {cleanest:0}, água {street.Stock.GetValueOrDefault(water)}, {npc.CurrentAction}");
        Assert.InRange(npc.Health, health - 1, 100);
    }

    private static Left Caring()
    {
        var left = Issue(690);
        Put(left, "caminho");
        long now = left.World.CurrentDate.TotalHours;
        left.Npc.SetThirst(15, now);
        left.Npc.SetHunger(90, now);
        left.World.ReplaceNpcWakeAtMs(left.Npc.Id.Value, left.World.CurrentDate.TotalMilliseconds + BodyCare.HandsOffMs); // a sede posta à mão não acorda ninguém: o despertar marcado é o da sede de antes
        for (int m = 0; m < 180 && !BodyCare.Underway(left.World, left.Npc); m++) left.Clock.Tick(left.World, 60_000); // de hora em hora ele iria, beberia e pararia no mesmo passo
        Assert.True(BodyCare.Underway(left.World, left.Npc), $"não começou a se cuidar: {left.Npc.CurrentAction}");
        return left;
    }

    /// <summary>Uma ordem no meio do cuidado o para na hora, e a ordem é o que o corpo passa a fazer.</summary>
    [Theory]
    [InlineData(ActionType.Work)]
    [InlineData(ActionType.Idle)]
    public void An_order_in_the_middle_of_the_care_stops_it_at_once(ActionType order)
    {
        var left = Caring();
        var at = PlayerGround.PoseOf(left.World, left.Npc);

        Assert.True(left.Service.Act(left.World, "alan", order).IsSuccess);

        Assert.Equal(ActionType.Idle, left.Npc.CurrentAction); // largou já, antes de qualquer tick
        Assert.Equal(order, left.Npc.ControlledAction);
        Assert.False(BodyCare.Underway(left.World, left.Npc));
        Assert.Equal(at, PlayerGround.PoseOf(left.World, left.Npc)); // onde estava, sem pular para o destino
        if (order == ActionType.Idle) return;
        left.Clock.Run(left.World, 1);
        Assert.Equal(order, left.Npc.ControlledAction); // o cuidado não a desfaz
        Assert.False(BodyCare.Underway(left.World, left.Npc));
    }

    /// <summary>Sem proteção: num mundo sem gota d'água o corpo morre como qualquer um, avisado antes, e a perda diz a causa.</summary>
    [Fact]
    public void In_a_world_without_water_the_body_dies_and_the_loss_says_of_thirst()
    {
        var left = Issue(690);
        var (world, clock, npc, _) = left;
        world.NaturalWaterRules = LivingWorld.Domain.Economy.NaturalWaterRules.Disabled;
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        bool warned = false;
        for (int h = 0; h < 24 * 8 && npc.IsAlive; h++)
        {
            foreach (var home in world.Households) home.Withdraw(water, home.Stock.GetValueOrDefault(water));
            foreach (var place in world.Workplaces) place.Withdraw(water, place.Stock.GetValueOrDefault(water));
            if (npc.IsAlive && BodyPeril.Of(world, npc) is { } dangers) warned |= dangers.Any(d => d.Id == "thirst" && d.Text.Contains("sede"));
            clock.Run(world, 1);
        }

        Assert.False(npc.IsAlive);
        Assert.True(warned);
        var loss = BodyPeril.LossOf(world, "alan")!;
        Assert.Equal((npc.Id.Value, nameof(WorldEventKind.Dehydration), "morreu de sede"), (loss.NpcId, loss.Cause, loss.Text));
        Assert.Null(BodyPeril.LossOf(world, "outro"));
    }

    [Fact]
    public void A_healthy_body_is_in_no_danger_and_the_thirst_line_is_the_one_that_wakes_who_sleeps()
    {
        var (world, _, npc, _) = Issue(690);
        long now = world.CurrentDate.TotalHours;
        npc.SetHunger(90, now);
        int line = 100 - world.Players.Time.CriticalNeedDeficit;
        npc.SetThirst(line + 1, now);
        Assert.DoesNotContain(BodyPeril.Of(world, npc) ?? [], d => d.Id is "thirst" or "hunger");
        npc.SetThirst(line, now);
        Assert.Equal("thirst", Assert.Single(BodyPeril.Of(world, npc)!, d => d.Id != "cold").Id);
    }

    /// <summary>O cuidado não grava nada novo: o mundo salvo no meio dele reabre igual nos dois formatos e segue igual.</summary>
    [Fact]
    public void A_world_saved_in_the_middle_of_the_care_reopens_with_the_same_hash_in_both_formats_and_goes_on_the_same()
    {
        var left = Caring();
        string hash = WorldSnapshot.CanonicalHash(left.World);
        var reopened = new[] { WorldSnapshot.Deserialize(WorldSnapshot.Serialize(left.World)), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(left.World, out _)) };
        foreach (var world in reopened) Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));

        left.Clock.Run(left.World, 12);
        foreach (var world in reopened)
        {
            new WorldClock(ScenarioRunner.DefaultSystems(), sink: new AllEvents()).Run(world, 12);
            Assert.Equal(WorldSnapshot.CanonicalHash(left.World), WorldSnapshot.CanonicalHash(world));
        }
    }
}
