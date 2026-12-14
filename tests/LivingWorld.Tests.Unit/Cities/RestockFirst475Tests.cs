using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#475: a compra da casa só nascia no despertar sem nada a fazer (ou com a casa já sem comida e nenhum crítico): no mundo de hora em hora sempre havia um cuidado (o banho, a TV) e, com a
/// fome antes do cuidado (#443) gastando a despensa antes, a ida caía com o mercado fechado. Com <c>groceries.firstBelowDays</c> (o dado: 1 dia) a compra devida entra na decisão antes do cuidado que
/// pode esperar, para o parceiro e para o corpo do jogador livre; com a casa sem o que comer, só o vital do dado (a bexiga, a sede) vem antes dela: a fome é o que ela atende, e a higiene e o tédio esperam.</summary>
public class RestockFirst475Tests
{
    private static TickContext Ctx(Run run) => new(run.World, run.World.Rng, run.World.Scheduler, new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents());

    private static void Set(WorldState world, Npc npc, string id, double value)
    {
        long ms = world.CurrentDate.TotalMilliseconds;
        HomeLife.Add(world, npc, id, value - (HomeLife.Value(world, npc, id, ms) ?? 0), ms);
    }

    /// <summary>O casal às 14 h, os dois à toa em casa, sem uso nem fila, com <paramref name="raw"/> unidades cruas (a casa come 6 por dia), dinheiro na carteira, o mercado aberto e um cuidado a
    /// fazer (a higiene 25 e a diversão 40, abaixo da procura); a fome em <paramref name="hunger"/>.</summary>
    private static Run Home(bool body, Action<Npc, WorldState>? needs = null, long raw = 3, double hunger = 70, Action<JsonObject>? edit = null)
    {
        var run = Couple(body, 14, 275, edit);
        while (run.World.Food is null) run.Host.Cycle(run.Service);
        var world = run.World;
        long now = world.CurrentDate.TotalMilliseconds;
        var household = world.FindHousehold(run.Marina.Household!.Value)!;
        foreach (var r in new[] { 1, 3, 4 }) household.Withdraw(new ResourceType(r), household.Stock.GetValueOrDefault(new ResourceType(r)));
        household.Deposit(new ResourceType(1), raw);
        world.FoodChanged();
        foreach (var npc in new[] { run.Marina, run.Rafael })
        {
            ObjectUsage.Stop(world, Ctx(run), npc);
            npc.SetUseQueue(null);
            npc.SetCurrentActionAtMs(ActionType.Idle, now);
            npc.CreditWallet(new Money(300));
            Assert.True(CriticalNeeds.AtHomeNow(world, npc) && !CareerWork.IsAway(world, npc));
            Set(world, npc, "hunger", hunger);
            Set(world, npc, "thirst", 100);
            Set(world, npc, "bladder", 95);
            Set(world, npc, "hygiene", 25);
            Set(world, npc, "fun", 40);
            Set(world, npc, "sleep", 90);
            needs?.Invoke(npc, world);
            LivingWorld.Simulation.Players.PlayerCommands.WakeNow(world, npc);
        }

        Assert.True(CareerWork.PlaceIsOpen(world, CareerWork.CatalogOf(world)!, Groceries.RulesOf(world)!.Groceries!.LocationType, now + 3_600_000), "o mercado aberto na chegada");
        return run;
    }

    private static bool OnTrip(Run run) => run.World.Food?.Of(run.Marina.Household!.Value.Value)?.Trip is not null;

    /// <summary>Meio dia de comida em casa (abaixo da linha do dado, 1 dia, e acima da de "sem comida", 1/4): numa hora do motor, com o dado, alguém da casa sai para o mercado antes do banho e da TV;
    /// sem o dado, os dois começam o cuidado e ninguém vai (a ida esperava um despertar sem nada a fazer).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_half_a_day_of_food_the_due_run_comes_before_the_care_that_can_wait(bool data)
    {
        var run = Home(body: false, edit: data ? null : EatBeforeCare443Tests.NoFirstShop);
        run.Host.Cycle(run.Service);
        if (data) Assert.True(OnTrip(run), "a compra devida vem antes do cuidado que pode esperar");
        else
        {
            Assert.False(OnTrip(run)); // o controle: o defeito (o cuidado na frente, a ida para depois)
            Assert.True(run.Marina.BodyTask is not null || run.Rafael.BodyTask is not null);
        }
    }

    /// <summary>O corpo do jogador deixado ao livre-arbítrio decide a compra pelo mesmo caminho (e sem o dado, como antes, não sai sozinho).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_free_player_body_shops_by_the_same_rule(bool data)
    {
        var run = Home(body: true, edit: data ? null : EatBeforeCare443Tests.NoFirstShop);
        Assert.True(CriticalNeeds.FreeBody(run.World, run.Marina));
        bool went = Groceries.ShopsFirst(run.World, Ctx(run), run.Marina, run.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(data, went);
        Assert.Equal(data, CareerWork.IsAway(run.World, run.Marina));
    }

    /// <summary>A casa sem nada (nem o arroz e feijão), a fome a 5 e a higiene a 5 (crítica): com o dado a higiene e a fome não seguram a compra (a fome é o que ela atende); a bexiga a 5 ainda vem antes
    /// (o vital do dado, <c>sleepFirst</c>). Sem o dado, qualquer crítico segura, como antes (o casal da semente 281 à toa das 18 h às 22 h, fome a 0, com o mercado aberto).</summary>
    [Fact]
    public void With_nothing_to_eat_only_the_vital_critical_comes_before_the_shop()
    {
        var run = Home(body: false, (npc, world) => { Set(world, npc, "hygiene", 5); }, raw: 0, hunger: 5);
        var (world, marina) = (run.World, run.Marina);
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.True(ObjectUsage.HasCriticalNeed(world, marina, now)); // a higiene a 5 é crítica
        Assert.False(ObjectUsage.HasCriticalNeed(world, marina, now, Groceries.CriticalFirst(world, marina, now)));
        Set(world, marina, "bladder", 5);
        Assert.True(ObjectUsage.HasCriticalNeed(world, marina, now, Groceries.CriticalFirst(world, marina, now)));

        var control = Home(body: false, (npc, w) => { Set(w, npc, "hygiene", 5); }, raw: 0, hunger: 5, edit: EatBeforeCare443Tests.NoFirstShop);
        Assert.Null(Groceries.CriticalFirst(control.World, control.Marina, control.World.CurrentDate.TotalMilliseconds));
    }

    /// <summary>Com a casa sem nada e a higiene crítica, numa hora do motor alguém sai para o mercado (sem o dado, ninguém: o banho vem antes).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Filthy_and_hungry_with_an_empty_pantry_someone_goes_to_the_market(bool data)
    {
        var run = Home(body: false, (npc, world) => { Set(world, npc, "hygiene", 5); }, raw: 0, hunger: 20, edit: data ? null : EatBeforeCare443Tests.NoFirstShop);
        run.Host.Cycle(run.Service);
        Assert.Equal(data, OnTrip(run));
    }

    /// <summary>O dado é validado: de 0 até a linha da compra grande.</summary>
    [Fact]
    public void First_below_days_stays_under_the_big_run_line()
    {
        var root = SandboxFixtures.Parse();
        var shopping = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"]!.DeepClone().AsObject();
        shopping["groceries"]!["firstBelowDays"] = 5;
        root["Shopping"] = shopping;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("firstBelowDays", loaded.Error);
    }
}
