using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#908 com #958: o corpo sem ordem que se cuida sozinho (<see cref="BodyCare"/>) fica onde está numa luta ou numa forma que acaba, com ou sem o catálogo de necessidades, e só sai para o que o
/// está matando.</summary>
public class BodyCareWhileHeldTests(ITestOutputHelper output)
{
    private const string Shape = "longa";

    /// <summary>Gasta a reserva em mais de cinco dias: mais do que se vive sem beber.</summary>
    private const string Energy = "\"Energy\": { \"Max\": 100, \"Start\": 0.5, \"ChargePerSecond\": 1 }, \"Forms\": [ { \"Id\": \"" + Shape + "\", \"DrainPerSecond\": 0.0001 } ]";

    private static long Ms(WorldState world) => world.CurrentDate.TotalMilliseconds;

    /// <summary>Uma vila sem o catálogo, com o corpo conduzido em chão aberto, sem necessidade nenhuma e sem ordem há mais de dez minutos.</summary>
    private static PowerArena Village()
    {
        var a = PowerArena.Of(3, PowerArena.Power("brasa", extra: Energy), "brasa");
        Assert.Null(a.Hero.ExtraNeeds);
        Fill(a.World, a.Hero);
        for (int m = 0; m < 12; m++) a.Clock.Tick(a.World, 60_000);
        Fill(a.World, a.Hero);
        Assert.False(BodyCare.Underway(a.World, a.Hero));
        return a;
    }

    private static void Fill(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalHours;
        npc.SetHunger(95, now);
        npc.SetThirst(95, now);
        npc.SetSleep(95, now);
    }

    /// <summary>Segura o corpo: um golpe que ele leva, sem a reação dele (quem revida ou foge está ocupado com isso), ou a forma longa.</summary>
    private static void Hold(PowerArena a, bool fight)
    {
        if (!fight) Assert.True(PowerForms.Switch(a.World, a.Ctx, a.Hero, Shape).IsSuccess);
        else
        {
            PowerCombat.Hit(a.World, a.Ctx, a.Other, a.Hero, "fogo", 1, Ms(a.World));
            a.Hero.SetCombat(a.Hero.Combat! with { Reaction = CombatReaction.None, ReactionUntilMs = 0, RetaliateAtMs = 0 });
        }
        Assert.True(PlayerStance.Holds(a.World, a.Hero));
    }

    /// <summary>Passa o tempo com o corpo acordado a cada passo, até <paramref name="until"/>.</summary>
    private static bool Awake(PowerArena a, int steps, int stepMs, Func<bool> until)
    {
        for (int i = 0; i < steps; i++)
        {
            if (until()) return true;
            PlayerCommands.WakeNow(a.World, a.Hero);
            a.Clock.Tick(a.World, stepMs);
        }
        return until();
    }

    /// <summary>A sede urgente que ainda não mata (25) espera o fim da luta e da forma; acabadas, o corpo vai beber.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_the_catalog_the_body_stays_in_the_fight_and_in_the_form_and_goes_when_they_end(bool fight)
    {
        var a = Village();
        a.Hero.SetThirst(25, a.World.CurrentDate.TotalHours);
        Hold(a, fight);

        Assert.False(Awake(a, fight ? 50 : 60, fight ? 1000 : 60_000, () => BodyCare.Underway(a.World, a.Hero)), $"largou para {a.Hero.CurrentAction}");
        Assert.True(PlayerStance.Holds(a.World, a.Hero));

        if (!fight) Assert.True(PowerCommands.Form(a.World, a.Ctx, a.Hero, null).IsSuccess);
        Assert.True(Awake(a, 60, 60_000, () => BodyCare.Underway(a.World, a.Hero)), $"não foi: {a.Hero.CurrentAction}");
        Assert.False(PlayerStance.Holds(a.World, a.Hero));
    }

    /// <summary>O cuidado que já começou para no golpe e na troca de forma, na hora.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_care_under_way_stops_at_the_blow_and_at_the_form(bool fight)
    {
        var a = Village();
        a.Hero.SetThirst(25, a.World.CurrentDate.TotalHours);
        Assert.True(Awake(a, 60, 60_000, () => BodyCare.Underway(a.World, a.Hero)), $"não foi: {a.Hero.CurrentAction}");

        Hold(a, fight);

        Assert.Equal(ActionType.Idle, a.Hero.CurrentAction);
        Assert.False(BodyCare.Underway(a.World, a.Hero));
    }

    /// <summary>A sede que mata (10) vence a luta e a forma. Atendida, o corpo volta a ficar: a fome urgente que não mata não o tira da forma.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_the_catalog_the_thirst_that_kills_wins(bool fight)
    {
        var a = Village();
        var (world, npc) = (a.World, a.Hero);
        npc.SetThirst(10, world.CurrentDate.TotalHours);
        Hold(a, fight);

        Assert.True(Awake(a, 50, 1000, () => BodyCare.Underway(world, npc)), $"não foi: {npc.CurrentAction}");
        Assert.True(PlayerStance.Holds(world, npc));
        if (fight) return;

        Assert.True(Awake(a, 12 * 60, 60_000, () => npc.ThirstAt(world.CurrentDate.TotalHours) > 30 && !BodyCare.Underway(world, npc)),
            $"sede {npc.ThirstAt(world.CurrentDate.TotalHours)}, {npc.CurrentAction}");
        Assert.Equal(Shape, a.State.Runtime!.FormId);
        npc.SetHunger(25, world.CurrentDate.TotalHours);
        Assert.False(Awake(a, 60, 60_000, () => BodyCare.Underway(world, npc)), $"largou para {npc.CurrentAction}");
    }

    /// <summary>Sem o catálogo a reserva cheia também encerra a carga, na hora, mesmo depois de outro despertar no meio.</summary>
    [Fact]
    public void Without_the_catalog_a_full_reserve_ends_the_charge()
    {
        var a = Village();
        Assert.True(PowerCommands.Charge(a.World, a.Ctx, a.Hero, true).IsSuccess);
        long full = PowerCommands.FullAtMs(a.World, a.Hero)!.Value;
        PlayerCommands.WakeNow(a.World, a.Hero);
        a.Clock.Tick(a.World, 1000);
        Assert.InRange(a.World.PendingWakeMsOf(a.Hero.Id.Value)!.Value, Ms(a.World), full);

        while (Ms(a.World) + 1000 < full)
        {
            Assert.NotNull(a.State.Runtime!.ChargeFromMs);
            a.Clock.Tick(a.World, 1000);
        }
        for (int i = 0; i < 3; i++) a.Clock.Tick(a.World, 1000);

        Assert.Null(a.State.Runtime!.ChargeFromMs);
        Assert.False(PlayerStance.Holds(a.World, a.Hero));
    }

    /// <summary>A fome que mata (10) também vence a forma na vila sem o catálogo: o corpo vai comer ou comprar.</summary>
    [Fact]
    public void Without_the_catalog_the_hunger_that_kills_wins_the_form()
    {
        var a = Village();
        a.Hero.SetHunger(10, a.World.CurrentDate.TotalHours);
        Hold(a, fight: false);

        Assert.True(Awake(a, 50, 1000, () => BodyCare.Underway(a.World, a.Hero)), $"não foi: {a.Hero.CurrentAction}");
        Assert.Equal(Shape, a.State.Runtime!.FormId);
    }

    /// <summary>No sandbox, o catálogo cuida de quem tem casa; quem não tem e está numa forma longa bebe pelo caminho de quem não tem casa, em vez de morrer de sede. A forma segue.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void With_the_catalog_who_has_no_home_drinks_during_a_long_form_and_lives()
    {
        var (world, clock, ctx, npc) = Sandbox();
        world.FindHousehold(npc.Household!.Value)!.Evict(world.CurrentDate.TotalHours);
        npc.ExitBuilding();
        Assert.True(PowerForms.Switch(world, ctx, npc, Shape).IsSuccess);

        int zero = 0, worst = 0;
        bool drank = false;
        for (int h = 0, before = 100; h < 60 && npc.IsAlive; h++)
        {
            var (step, ticks) = world.Players.Time.CapStep(WorldMillis.PerHour);
            clock.Run(world, ticks, step);
            long now = world.CurrentDate.TotalHours;
            int thirst = npc.ThirstAt(now);
            (drank, before) = (drank || thirst > before, thirst);
            zero = thirst == 0 || npc.HungerAt(now) == 0 ? zero + 1 : 0;
            worst = Math.Max(worst, zero);
        }

        Assert.True(npc.IsAlive, $"morreu: {BodyPeril.LossOf(world, "alan")?.Text}");
        Assert.True(drank);
        Assert.InRange(worst, 0, 12);
        Assert.Equal(Shape, world.CarrierOf(npc.Id)!.Runtime!.FormId);
    }

    /// <summary>Quem tem casa, dinheiro e a despensa vazia, numa forma que passa de cinco dias: a fome urgente que não mata não o tira de lá, a que mata o leva a comprar (ou a comer fora), e ele vive. A
    /// forma segue. Antes ficava em casa com a fome a 0 até a forma acabar.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void With_the_catalog_who_has_a_home_and_an_empty_pantry_goes_for_food_during_a_long_form_and_lives()
    {
        var (world, clock, ctx, npc) = Sandbox();
        var household = world.FindHousehold(npc.Household!.Value)!;
        foreach (var (resource, units) in household.Stock.Where(s => s.Key.Id is 1 or 3 or 4).ToList()) household.Withdraw(resource, units); // a comida fresca, a refeição, o arroz e feijão
        world.Food!.Of(household.Id.Value)!.Lots.Clear();
        world.FoodChanged();
        npc.CreditWallet(new Money(200));
        npc.SetHunger(40, world.CurrentDate.TotalHours);
        Assert.True(CriticalNeeds.AtHomeNow(world, npc) && CriticalNeeds.FreeWillOn(world, npc));
        Assert.True(PowerForms.Switch(world, ctx, npc, Shape).IsSuccess);

        int zero = 0, worst = 0, meals = 0;
        double? leftAt = null;
        for (int h = 0, before = 40; h < 96 && npc.IsAlive; h++)
        {
            var (step, ticks) = world.Players.Time.CapStep(WorldMillis.PerHour);
            for (int t = 0; t < ticks; t++)
            {
                double had = HomeLife.Value(world, npc, "hunger", Ms(world))!.Value;
                clock.Run(world, 1, step);
                if (leftAt is null && CareerWork.IsAway(world, npc)) leftAt = had;
            }
            int hunger = npc.HungerAt(world.CurrentDate.TotalHours);
            if (hunger > before) meals++;
            before = hunger;
            zero = hunger == 0 ? zero + 1 : 0;
            worst = Math.Max(worst, zero);
            output.WriteLine($"{world.CurrentDate.Hour}h {npc.CurrentAction}/{npc.BodyTask?.Use} fora={CareerWork.IsAway(world, npc)} fome {hunger} sono {npc.SleepAt(world.CurrentDate.TotalHours)}");
        }

        string seen = $"saiu com a fome em {leftAt}, {meals} horas em que a fome subiu, {worst} h seguidas a zero";
        Assert.True(npc.IsAlive, $"morreu: {BodyPeril.LossOf(world, "alan")?.Text}; {seen}");
        Assert.True(leftAt <= 100 - world.Players.Time.CriticalNeedDeficit + 1, seen); // a linha que mata, com a folga de um passo de cinco minutos
        Assert.True(meals > 0, seen);
        Assert.True(worst <= 12, seen);
        Assert.Equal(Shape, world.CarrierOf(npc.Id)!.Runtime!.FormId);
    }

    /// <summary>Dormindo na forma, já descansada o bastante, com a sede no que mata: levanta e bebe em casa, em vez de dormir até o fim. Exausta, segue dormindo.</summary>
    [Theory]
    [InlineData(60, true)]
    [InlineData(5, false)]
    [Trait("Speed", "Slow")]
    public void Asleep_in_a_form_the_body_rises_for_the_thirst_that_kills_unless_exhausted(int sleep, bool rises)
    {
        var (world, clock, ctx, npc) = Sandbox();
        Assert.True(PowerForms.Switch(world, ctx, npc, Shape).IsSuccess);
        long now = world.CurrentDate.TotalHours;
        npc.SetHunger(90, now);
        npc.SetControlledAction(ActionType.Sleep);
        npc.SetCurrentActionAtMs(ActionType.Sleep, Ms(world));
        npc.SetSleep(sleep, now);
        npc.SetThirst(5, now);

        CriticalNeeds.OnWake(world, ctx, npc, Ms(world));

        bool drinks = npc.BodyTask is { Action: ObjectUsage.Action, Use: { } use } task
            && ObjectUsage.Resolve(world, task.Building, task.Piece, use).Value!.Use.Effects.Any(e => e.Need == "thirst" && e.PerHour > 0);
        Assert.Equal(rises, drinks);
        Assert.Equal(rises ? ActionType.Idle : ActionType.Sleep, npc.ControlledAction);
        Assert.Equal(Shape, world.CarrierOf(npc.Id)!.Runtime!.FormId);
    }

    /// <summary>O sandbox com a Dona Lúcia (aposentada, mora só) conduzida, em casa, à toa, com o poder da forma longa.</summary>
    private static (WorldState World, WorldClock Clock, TickContext Ctx, Npc Npc) Sandbox()
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 11;
        SmallMaps.OldNeighborhood(root); // #468: no bairro em que a pia cabe na casa da Dona Lúcia (numa planta em cada cinco não cabe)
        root["Extraordinary"] = JsonNode.Parse($$"""{ "Enabled": true, "Descriptors": [ {{PowerArena.Power("brasa", extra: Energy)}} ] }""");
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        clock.Run(world, 24);
        var npc = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        for (int h = 0; h < 24 && (CareerWork.IsAway(world, npc) || !CriticalNeeds.AtHomeNow(world, npc) || npc.CurrentAction == ActionType.Sleep); h++) clock.Run(world, 1);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, npc.Id, "brasa").IsSuccess);
        Assert.True(new PlayerService(new AllEvents()).Incarnate(world, npc.Id, "alan").IsSuccess);
        ObjectUsage.Stop(world, ctx, npc);
        npc.SetUseQueue(null);
        npc.SetCurrentActionAtMs(ActionType.Idle, Ms(world));
        return (world, clock, ctx, npc);
    }
}
