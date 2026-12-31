using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Round9Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#274 (épico #246): o 9º teste de jogo. Corpo livre sob aceleração de admin (1 h por tick), luz que acende sozinha, dinheiro do dia 1, humor com causa, dica de exaustão do dado
/// e as direções para ampliar a casa.</summary>
public class Playtest11Tests
{
    private static double Need(WorldState world, Npc npc, string id) => HomeLife.Value(world, npc, id, Now(world))!.Value;

    // --- 1. o corpo livre sob 1 h por tick ---

    [Fact]
    public void The_free_will_body_and_the_partner_take_care_of_themselves_through_two_weeks_of_admin_hour_ticks()
    {
        var (world, clock, service, marina, rafael) = Playing(startHour: 15);
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
        int tv = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Id == "tv");
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        Assert.True(ObjectUsage.Begin(world, ctx, marina, house.Id.Value, tv, "watch").IsSuccess); // o uso longo em curso do playtest

        double worstSleep = 100, worstHygiene = 100;
        int worstHealth = 100;
        for (int step = 0; step < 14 * 24; step++)
        {
            Assert.True(service.Advance(world, clock, "alan", 1, WorldMillis.HourTick).IsSuccess);
            foreach (var npc in new[] { marina, rafael })
            {
                worstSleep = Math.Min(worstSleep, npc.SleepAt(world.CurrentDate.TotalHours));
                worstHygiene = Math.Min(worstHygiene, Need(world, npc, "hygiene"));
                worstHealth = Math.Min(worstHealth, npc.Health);
            }
        }

        Assert.True(worstSleep > 3, $"o sono chegou a {worstSleep:F0}");
        Assert.True(worstHygiene > 3, $"a higiene chegou a {worstHygiene:F0}");
        Assert.True(worstHealth >= 90, $"a saúde chegou a {worstHealth}");
    }

    [Fact]
    public void The_hour_step_with_a_body_is_split_by_the_scenario_data_and_the_hour_stays_one_hour()
    {
        var (world, clock, service, _, _) = Playing();
        var time = world.Players.Time;
        var (step, per) = time.CapStep(WorldMillis.HourTick);
        Assert.True(step <= time.AcceleratedStepMs && per * step == WorldMillis.HourTick && per > 1);
        long start = world.CurrentDate.TotalMilliseconds;
        Assert.True(service.Advance(world, clock, "alan", 3, WorldMillis.HourTick).IsSuccess);
        Assert.Equal(3 * WorldMillis.PerHour, world.CurrentDate.TotalMilliseconds - start);
    }

    // --- 2. a luz que acende sozinha ---

    private static LivingWorld.Domain.Cities.Buildings.Building HouseOf(WorldState world, Npc npc) => world.FindBuilding(world.FindHousehold(npc.Household!.Value)!.Dwelling!.Value)!;

    /// <summary>#281: o cômodo onde está o sofá (sem relógio de rotina ela fica à toa e vai relaxar nele; a luz que se vê é a do cômodo onde ela de fato está).</summary>
    private static string Lounge(WorldState world, Npc npc)
    {
        var house = HouseOf(world, npc);
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
        return HomeFurniture.RoomOf(house, world.ObjectCatalog!, pieces.First(p => p.Id == "sofa").Spot!.Value)!;
    }

    private static void Stand(WorldState world, Npc npc, string room)
    {
        var house = HouseOf(world, npc);
        var cell = BuildingRooms.Of(house, world.ObjectCatalog).Floors[0].Rooms.First(r => r.Kind == room).Cells.First();
        if (npc.Interior is not null) npc.MoveWithinBuilding(cell); else npc.EnterBuilding(house.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), cell);
    }

    private static int[] LitIn(WorldState world, Npc npc, string room)
    {
        var house = HouseOf(world, npc);
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
        return LivingWorld.Api.Visual.Projection.InteriorProjector.LitPieces(world, house.Id)
            .Where(i => pieces[i].Spot is { } spot && HomeFurniture.RoomOf(house, world.ObjectCatalog, spot) == room).ToArray();
    }

    private static void RunMin(WorldState world, WorldClock clock, int minutes)
    {
        long until = world.CurrentDate.TotalMilliseconds + minutes * 60_000L;
        while (world.CurrentDate.TotalMilliseconds < until) clock.Tick(world, 15_000);
    }

    [Fact]
    public void An_awake_body_in_a_dark_room_gets_the_light_on_by_the_engine_and_it_goes_off_when_the_room_is_empty()
    {
        var (world, clock, _, marina, rafael) = Playing(startHour: 21);
        string lounge = Lounge(world, marina), away = lounge == "cozinha" ? "sala" : "cozinha";
        Stand(world, rafael, lounge == "quarto" ? "cozinha" : "quarto");
        Stand(world, marina, lounge);
        marina.SetControlledAction(ActionType.Socialize); // #281: sem relógio de rotina ela iria relaxar no sofá (uso sem posição no prédio); aqui a ordem a deixa de pé na sala, como antes
        Assert.Empty(LitIn(world, marina, lounge));
        RunMin(world, clock, 6);
        Assert.NotEmpty(LitIn(world, marina, lounge)); // sem tocar no interruptor: o motor acendeu

        Stand(world, marina, away);
        RunMin(world, clock, 6);
        Assert.Empty(LitIn(world, marina, lounge)); // o cômodo ficou sem ninguém
    }

    [Fact]
    public void The_light_stays_off_by_day_and_goes_off_when_everybody_in_the_room_sleeps()
    {
        var (day, dayClock, _, dayMarina, _) = Playing(startHour: 12);
        Stand(day, dayMarina, "sala");
        RunMin(day, dayClock, 10);
        Assert.Empty(LitIn(day, dayMarina, "sala"));

        var (world, clock, _, marina, rafael) = Playing(startHour: 21);
        string lounge = Lounge(world, marina);
        Stand(world, rafael, lounge == "quarto" ? "cozinha" : "quarto");
        Stand(world, marina, lounge);
        marina.SetControlledAction(ActionType.Socialize); // #281: ver o teste da luz acesa
        RunMin(world, clock, 6);
        Assert.NotEmpty(LitIn(world, marina, lounge));
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        marina.SetControlledAction(ActionType.Sleep);
        marina.SetCurrentActionAtMs(ActionType.Sleep, Now(world));
        RunMin(world, clock, 6);
        Assert.Empty(LitIn(world, marina, lounge));
        _ = ctx;
    }

    [Fact]
    public void The_players_choice_at_the_switch_is_respected_for_the_hold_time_from_the_data_and_then_the_engine_takes_over_again()
    {
        var (world, clock, service, marina, rafael) = Playing(startHour: 21);
        CriticalNeeds.SetFreeWill(world, marina, false); // parada na sala (#279: o livre-arbítrio a levaria a outro cômodo na tarde livre)
        Stand(world, rafael, "quarto");
        Stand(world, marina, "sala");
        RunMin(world, clock, 6);
        var lit = LitIn(world, marina, "sala");
        Assert.NotEmpty(lit);
        var house = HouseOf(world, marina);
        foreach (int piece in lit)
        {
            var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
            var off = HomeFurniture.Of(house, world.ObjectCatalog!)[piece].Id;
            Assert.True(ObjectUsage.Begin(world, ctx, marina, house.Id.Value, piece, "off").IsSuccess, off);
        }

        RunMin(world, clock, 1);
        Assert.Empty(LitIn(world, marina, "sala"));
        RunMin(world, clock, 30);
        Assert.Empty(LitIn(world, marina, "sala")); // dentro das 2 h do dado: o motor não acende de volta
        RunMin(world, clock, 100);
        Stand(world, marina, "sala"); // o corpo livre pode ter ido cuidar de si nas duas horas
        RunMin(world, clock, 6);
        Assert.NotEmpty(LitIn(world, marina, "sala")); // vencida a escolha, o cômodo escuro e ocupado volta a ter luz
        _ = service;
    }

    [Fact]
    public void A_cut_light_bill_keeps_the_room_dark_and_the_visitor_in_the_room_lights_it_too_when_the_bill_is_paid()
    {
        var (world, clock, _, marina, rafael) = Playing(startHour: 21, edit: root => SandboxFixtures.WithoutFaith(root)["NeedCritical"] = new System.Text.Json.Nodes.JsonObject { ["below"] = new System.Text.Json.Nodes.JsonObject { ["bladder"] = 14, ["hunger"] = 18, ["thirst"] = 18, ["sleep"] = 12 } }); // #305: sem a reza da noite, que tira a Marina do quarto; sem payBills: o corpo não paga sozinho
        Stand(world, rafael, "quarto");
        Stand(world, marina, "sala");
        var state = world.Careers!.Bills.Single(b => b.Bill == "luz" && b.Household == marina.Household!.Value.Value);
        state.Open = 6;
        state.DueMs = Now(world) - 1;
        state.Cut = true;
        RunMin(world, clock, 10);
        Assert.Empty(LitIn(world, marina, "sala")); // conta cortada: nem o motor liga

        state.Cut = false;
        state.Open = 0;
        Stand(world, marina, "quarto"); // quem está no quarto com a luz do quarto: o outro cômodo continua apagado
        RunMin(world, clock, 6);
        Assert.NotEmpty(LitIn(world, marina, "quarto"));
        Assert.Empty(LitIn(world, marina, "sala"));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(180, true)]
    public void The_dusk_margin_comes_from_the_data_not_from_the_code(int marginMin, bool lit)
    {
        var (world, clock, _, marina, rafael) = Playing(startHour: 16, edit: root => root["AutoLight"] = new System.Text.Json.Nodes.JsonObject { ["darkMarginMin"] = marginMin, ["checkEveryMin"] = 5, ["holdMin"] = 120 });
        CriticalNeeds.SetFreeWill(world, marina, false); // parada na sala: com o livre-arbítrio a tarde livre a levaria à louça ou à TV de outro cômodo (#279)
        Stand(world, rafael, "quarto");
        Stand(world, marina, "sala");
        RunMin(world, clock, 10);
        Assert.Equal(lit, LitIn(world, marina, "sala").Length > 0);
    }

    /// <summary>#540: a janela vista da rua é a luz da casa no motor: acesa com gente acordada na sala, e escura com a mesma gente acordada quando nenhuma lâmpada está ligada.</summary>
    [Fact]
    public void The_window_seen_from_the_street_is_the_lamp_of_the_house()
    {
        var (world, clock, _, marina, rafael) = Playing(startHour: 21);
        CriticalNeeds.SetFreeWill(world, marina, false);
        Stand(world, rafael, "quarto");
        Stand(world, marina, "sala");
        RunMin(world, clock, 10);
        var home = HomeLife.HomeOf(world, marina)!;
        bool Window() => LivingWorld.Api.Visual.Scope.LivingScopeProjector.Build(world, new LivingWorld.Api.Visual.Scope.VisualScope(LivingWorld.Api.Visual.Scope.VisualScopeKind.City, world.ActiveCities().First().Id.ToString()))
            .BuildingStates.Single(b => b.BuildingId == home.Id.Value).Lit;

        Assert.NotEmpty(LitIn(world, marina, "sala"));
        Assert.True(Window());
        foreach (var light in world.Lights!.On.ToList()) world.SetLight(light.Building, light.Piece, false);
        Assert.False(Window());
    }

    // --- 3. o dinheiro do dia 1 ---

    [Fact]
    public void The_first_significant_purchase_fits_the_wallet_of_day_one_without_making_the_whole_shop_trivial()
    {
        var (world, _, _, marina, rafael) = Playing(startHour: 7);
        var home = world.ObjectCatalog!.Home!;
        long tub = home.Item("bathtub")!.Price + home.Haul!.Delivery.Fee, annex = 6 * home.Build.Cell; // a banheira entregue e um anexo de 6 células (o banheiro ampliado)
        Assert.True(marina.Wallet.Amount >= tub + annex, $"{marina.Wallet.Amount} não paga a banheira e a ampliação ({tub + annex})");
        Assert.True(marina.Wallet.Amount < home.Item("bed-deluxe")!.Price + home.Item("stove-pro")!.Price, "a carteira do dia 1 não compra a loja inteira");
        Assert.Equal(marina.Wallet.Amount, rafael.Wallet.Amount); // o mesmo dado para os dois
    }

    [Fact]
    public void The_starting_wallet_is_scenario_data_and_defaults_to_the_old_fifty()
    {
        var (world, _, _, marina, _) = Playing(edit: root => root["InitialWalletPerNpc"] = 77);
        Assert.Equal(77, marina.Wallet.Amount);
        Assert.Equal(77, world.Npcs.Single(n => n.Name == "Seu Joaquim").Wallet.Amount);
    }

    // --- 4. a dica de exaustão e o humor com causa, do dado ---

    [Theory]
    [InlineData(43, "Você está cansada")] // #534: a Marina, no gênero dela (o dado escreve a forma)
    [InlineData(10, "Você está exausta")]
    public void The_sleep_hint_says_exhausted_only_below_the_critical_line_of_the_data(int sleep, string expected)
    {
        var (world, _, _, marina, _) = Playing();
        marina.SetSleep(sleep, world.CurrentDate.TotalHours);
        var goal = PlayerGoals.Of(world, marina).Single(g => g.Kind == "need.sleep");
        Assert.Equal(expected, goal.Reason);
        Assert.Equal(12, CriticalNeeds.RulesOf(world)!.Below["sleep"]); // a linha crítica é a do dado, a mesma da crítica do motor
    }

    [Fact]
    public void The_exhausted_word_moves_with_the_critical_line_in_the_data()
    {
        var (world, _, _, marina, _) = Playing(edit: root => root["NeedCritical"] = new System.Text.Json.Nodes.JsonObject
        {
            ["below"] = new System.Text.Json.Nodes.JsonObject { ["sleep"] = 50, ["bladder"] = 14, ["hunger"] = 18, ["thirst"] = 18 },
            ["goalTexts"] = new System.Text.Json.Nodes.JsonObject { ["sleep"] = new System.Text.Json.Nodes.JsonObject { ["mild"] = "pouco sono", ["critical"] = "sem sono" } },
        });
        marina.SetSleep(43, world.CurrentDate.TotalHours);
        Assert.Equal("sem sono", PlayerGoals.Of(world, marina).Single(g => g.Kind == "need.sleep").Reason);
    }

    [Fact]
    public void The_mood_always_has_a_cause_from_the_engine_even_with_no_moment_and_every_need_above_the_line()
    {
        var (world, _, _, marina, _) = Playing();
        long ms = Now(world);
        var view = MoodMechanic.ViewOf(world, marina, ms)!;
        Assert.Empty(view.Moments);
        Assert.False(string.IsNullOrEmpty(view.Reason)); // antes: nulo, a ficha dizia "Tenso" sem dizer por quê
        Assert.Contains("mais baixa", view.Reason);
        HomeLife.Add(world, marina, "hygiene", 56 - Need(world, marina, "hygiene"), ms);
        Assert.Contains("Higiene", MoodMechanic.ViewOf(world, marina, ms)!.Reason); // e é a mais baixa de verdade
    }

    // --- 5. as direções para ampliar, pelo motor ---

    [Fact]
    public void The_build_mode_view_says_which_sides_of_the_house_can_grow_and_why_the_others_cannot()
    {
        var (world, _, service, marina, _) = Playing();
        var view = HomeView.Of(world, marina)!;
        var sides = view.Build.Extend!;
        Assert.Equal(new[] { "n", "s", "l", "o" }, sides.Select(x => x.Side).ToArray());
        Assert.Contains(sides, x => x.Cells.Count > 0 && x.Why is null); // há para onde ampliar
        Assert.All(sides.Where(x => x.Cells.Count == 0), x => Assert.False(string.IsNullOrEmpty(x.Why))); // e o que não dá diz por quê ("a rua está aí")

        var house = HouseOf(world, marina);
        foreach (var side in sides.Where(x => x.Cells.Count > 0))
        {
            var cell = side.Cells[0];
            var check = HomeCommands.Check(world, marina, house.Id.Value, $"extend:{cell.X}:{cell.Y}");
            Assert.True(check.IsSuccess, $"{side.Label} {cell}: {check.Error}"); // o que o motor oferece, o motor aceita
        }

        Assert.Contains(sides, x => x.Why?.Contains("rua") == true); // o sul da casa do sandbox é rua
        _ = service;
    }

    [Fact]
    public void A_use_left_in_the_queue_with_nothing_running_does_not_lock_the_free_will_body_out_of_caring_for_itself()
    {
        var (world, clock, service, marina, _) = Playing(startHour: 10);
        var house = HouseOf(world, marina);
        int shower = HomeFurniture.Of(house, world.ObjectCatalog!).ToList().FindIndex(p => p.Id == "shower");
        marina.SetUseQueue([new QueuedUse(house.Id.Value, shower, "shower")]); // sobrou da interrupção: nada corre e a fila não anda
        Assert.Null(PlayerTasks.Of(world, marina));
        HomeLife.Add(world, marina, "bladder", -100, Now(world));
        bool toilet = false;
        for (int i = 0; i < 4 * 3600 * 4 && !toilet; i++)
        {
            clock.Tick(world, 250);
            toilet |= marina.BodyTask is { Use: "toilet" or "shower" };
        }

        Assert.True(toilet, "o corpo livre voltou a se cuidar: a fila presa não o tranca");
        Assert.True(marina.UseQueue is null or { Count: 0 } || marina.BodyTask is not null);
        _ = service;
    }

    [Fact]
    public void The_free_will_body_pays_the_overdue_bill_with_what_it_has_so_the_cut_water_never_closes_the_toilet_and_the_shower()
    {
        var (world, clock, _, marina, _) = Playing(startHour: 10);
        var state = world.Careers!.Bills.Single(b => b.Bill == "agua" && b.Household == marina.Household!.Value.Value);
        state.Open = 12;
        state.DueMs = Now(world) - 1;
        long wallet = marina.Wallet.Amount;
        RunMin(world, clock, 120);
        Assert.Equal(0, state.Open); // paga ao despertar do corpo, com a carteira dele
        Assert.False(state.Cut);
        Assert.True(marina.Wallet.Amount < wallet);
        Assert.Contains(world.Careers.Notices, n => n.Npc == marina.Id.Value && n.Kind == CriticalNeeds.AutoKind && n.Text.Contains("pagou a conta"));
    }
}
