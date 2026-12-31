using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Integration.Economy;

/// <summary>economy-depth sobre o cenário ao vivo (<c>scenarios/default.json</c> com 40 NPCs, onde as oficinas novas
/// têm gente): contratação de lenhador e pedreiro (C4), salário e rotina (C5), obra que gasta a receita do estoque da
/// cidade (C9) e escassez de madeira (C12).</summary>
public class EconomyDepthScenarioTests
{
    private static readonly ResourceType Wood = new(3);
    private static readonly ResourceType Stone = new(5);

    private sealed class RecordingSink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static (WorldState World, WorldClock Clock) Load(int seed, bool woodScarcity = false, int population = 40, IWorldEventSink? sink = null,
        bool cityBuildsOnly = false)
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(FindRepoRoot(), "scenarios", "default.json")))!.AsObject();
        node["Seed"] = seed;
        node["InitialPopulation"] = population;
        // AD-184: a casa da família é obra com material buscado na natureza sem madeira à venda; a escassez de madeira da serraria
        // mede a receita da fila da cidade (a madeira do estoque), um tick por dia como antes; a turma é medida em SiteWorkTests
        if (cityBuildsOnly) node["CityLayout"] = new JsonObject { ["Streets"] = new JsonObject { ["HouseIsWork"] = false, ["BuildNeedsCrew"] = false } };
        if (woodScarcity)
        {
            node["Workplaces"]!.AsArray()[1]!["Stock"] = new JsonObject();
            node["Recipes"]!["3"]!["Outputs"] = new JsonObject { ["3"] = 0 };
        }

        var loaded = ScenarioLoaderV2.LoadWorld(node.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        return (world, sink is null ? clock : new WorldClock(clock.Systems, sink: sink));
    }

    private static int HousesBuilt(WorldState world) => world.Buildings.Count(b => b.BuildingTypeId >= 10 && b.UnderWork is null); // AD-184: canteiro não é prédio

    [Fact]
    public void Sawmill_and_quarry_hire_workers()
    {
        var sink = new RecordingSink();
        var (world, clock) = Load(seed: 1, sink: sink);
        var sawmill = world.Workplaces.Single(w => w.LocationType.Id == 3);
        var quarry = world.Workplaces.Single(w => w.LocationType.Id == 4);

        clock.Run(world, 90 * 24);

        var hiredAt = sink.Events.Where(e => e.Kind == WorldEventKind.Hired).Select(e => e.Payload.Split('|')[1]).ToList();
        Assert.Contains(sawmill.Id.Value.ToString(), hiredAt);
        Assert.Contains(quarry.Id.Value.ToString(), hiredAt);
    }

    [Fact]
    public void Lumberjack_is_paid_and_works_in_the_declared_window()
    {
        var (world, _) = Load(seed: 1);
        var sawmill = world.Workplaces.Single(w => w.LocationType.Id == 3);
        var worker = world.Npcs.First(n => n.IsAlive && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult);
        worker.SwitchProfession(new LivingWorld.Domain.Population.ProfessionType(3));
        sawmill.Hire(worker.Id);
        worker.Hire(sawmill.Id);
        long before = worker.Wallet.Amount;

        new WagePaymentSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler));

        // o salário vale o da profissão × peso da criação (FamilyRules real no mundo carregado por JSON, AD-125)
        long wage = (long)Math.Round(world.FamilyRules.ApplyUpbringingWeight(95, worker.Upbringing));
        long tax = world.FindCity(sawmill.City) is null ? 0 : (long)Math.Floor(wage * world.EconomyRules.WageTaxRate); // a cidade retém a alíquota (AD-098)
        Assert.Equal(before + wage - tax, worker.Wallet.Amount);
        var lumberjack = new LivingWorld.Domain.Population.ProfessionType(3);
        // #282 (ADR-0065): a janela declarada é o turno da serraria no ritmo (Rhythm.Shifts, tipo 3), lido pela rotina da pessoa (CareerRoutine);
        // a tabela global de horas saiu do cenário. Num dia de trabalho da serraria (fora da folga do turno, na semana do calendário, AD-293).
        var shift = world.ActionCatalog.Rhythm!.Shifts.Single(s => s.LocationTypeId == 3);
        int hpd = world.Calendar.HoursPerDay;
        long day = world.CurrentDate.TotalHours / hpd + 1;
        while (shift.RestWeekdays.Contains(world.Calendar.WeekdayOf(day))) day++;
        Assert.Equal(ActionType.Work, LivingWorld.Simulation.Careers.CareerRoutine.At(world, worker, world.ActionCatalog, lumberjack, LifeStage.Adult, day * hpd + 9));
        Assert.NotEqual(ActionType.Work, LivingWorld.Simulation.Careers.CareerRoutine.At(world, worker, world.ActionCatalog, lumberjack, LifeStage.Adult, day * hpd + 20));
    }

    [Fact]
    public void House_build_consumes_exactly_the_recipe_from_city_stock()
    {
        // AD-184: só o sistema da fila roda (ninguém trabalha): a receita anda um tick por dia, sem a turma ligada por padrão
        var (world, _) = LoadWith(1, 40, root => root["CityLayout"] = new JsonObject { ["Streets"] = new JsonObject { ["BuildNeedsCrew"] = false } });
        var city = world.ActiveCities().Single();
        var recipe = world.CityCatalog.BuildingRecipes[10];
        Assert.Equal(20, recipe.Inputs[Wood]);
        Assert.Equal(10, recipe.Inputs[Stone]);
        city.DepositStock(Wood, 25);
        city.DepositStock(Stone, 10);

        Assert.True(ConstructionSystem.StartConstruction(world, city.Id, 10).IsSuccess);
        new WorldClock([new ConstructionSystem()]).Run(world, 24 * 90);

        Assert.Equal(25 - 20, city.Stock.GetValueOrDefault(Wood));
        Assert.Equal(0, city.Stock.GetValueOrDefault(Stone));
        Assert.Equal(1, HousesBuilt(world));
    }

    [Fact]
    public void Zero_wood_raises_price_and_completes_fewer_buildings()
    {
        int cheaper = 0, fewer = 0;
        for (int seed = 1; seed <= 20; seed++)
        {
            var (control, controlClock) = Load(seed, cityBuildsOnly: true);
            var (treated, treatedClock) = Load(seed, woodScarcity: true, cityBuildsOnly: true);
            controlClock.Run(control, 360 * 24);
            treatedClock.Run(treated, 360 * 24);

            var controlPrice = control.Workplaces.Single(w => w.LocationType.Id == 3).Prices[Wood];
            var treatedPrice = treated.Workplaces.Single(w => w.LocationType.Id == 3).Prices[Wood];
            if (treatedPrice > controlPrice) cheaper++;
            if (HousesBuilt(treated) < HousesBuilt(control)) fewer++;
        }

        Assert.True(cheaper >= 18, $"preco da madeira subiu so em {cheaper}/20 seeds");
        Assert.True(fewer >= 18, $"obras a menos so em {fewer}/20 seeds");
    }

    // --- labor-allocation sobre o cenario ao vivo ---

    private static (WorldState World, WorldClock Clock) LoadWith(int seed, int population, Action<JsonObject>? tweak = null)
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(FindRepoRoot(), "scenarios", "default.json")))!.AsObject();
        node["Seed"] = seed;
        node["InitialPopulation"] = population;
        tweak?.Invoke(node);
        var loaded = ScenarioLoaderV2.LoadWorld(node.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    private static int EmployeesAt(WorldState world, int locationType) =>
        world.Workplaces.Where(w => w.LocationType.Id == locationType).Sum(w => w.Employees.Count);

    [Fact]
    public void Sawmill_and_quarry_get_workers_within_90_days_with_the_default_twenty_npcs()
    {
        int staffed = 0;
        for (int seed = 1; seed <= 20; seed++)
        {
            var (world, clock) = LoadWith(seed, population: 20);
            bool sawmill = false, quarry = false;
            for (int day = 0; day < 90; day++)
            {
                clock.Run(world, 24);
                sawmill |= EmployeesAt(world, 3) >= 1;
                quarry |= EmployeesAt(world, 4) >= 1;
            }

            if (sawmill && quarry) staffed++;
        }

        Assert.True(staffed >= 18, $"serraria e pedreira com gente em so {staffed}/20 seeds");
    }

    /// <summary>Poço fraco: a água por trabalhador cai de 8 para 2. A água encarece e o trabalho na fazenda passa a valer
    /// mais que no controle, então a fatia da população que trabalha lá é maior (fatia, não contagem: com menos água morre
    /// gente, e uma população menor confundiria a comparação). Com o poço seco de vez (0) a vila inteira morre de sede em
    /// cem dias; o teste antigo passava porque os mortos continuavam na folha da fazenda e contavam como empregados
    /// (AD-128). O efeito real é mais fraco que o artefato: 16 de 20 seeds, limiar em 15 (acaso: 2%).
    /// AD-132: o poço fraco passou de 3 para 2 de água por trabalhador. Com habilidade por idade e uso, o lavrador do
    /// início sabe ~50–70 (não ~100 em um ano), a fazenda do controle já não enche o estoque de água e o preço mal se
    /// distingue com 3 (5/20 seeds); o ofício também prende quem sabe outra coisa. Com 2 o sinal volta a mover gente.
    /// #468: 55 pessoas nos dois braços (eram 40). No mapa em metros a ida ao trabalho leva minutos, não horas: o lavrador passa 7,6 h por dia no posto
    /// (eram 5,0) e tira 50% mais água, e com 40 pessoas o poço de 2 quase não falta (37 de 39 vivos; eram 22). Com 55 ele volta a ser fraco (38 de 54
    /// vivos, água a 4,2) e a fatia cresce em 20 de 20 seeds. A fazenda está cheia nos dois mapas: a fatia sobe porque ela se mantém com menos gente.</summary>
    [Fact]
    public void A_weak_well_raises_the_share_of_people_working_the_farm_above_the_control()
    {
        int more = 0;
        for (int seed = 1; seed <= 20; seed++)
        {
            // AD-135: sem rio nem fonte nos dois braços; com água de graça perto de casa ninguém compra água e o preço do poço
            // fraco deixa de mover gente (o que este teste mede é o sinal de preço chegando ao trabalho)
            // AD-150: sem furto nem justiça nos dois braços. Com a sede do poço fraco, o pobre furta água da banca da fazenda
            // (o que também mexe no estoque que forma o preço), é pego pelos colegas e açoitado ou banido: um segundo canal
            // que compete com o sinal de preço. Medido (20 seeds): com crime 10/20; sem furto e sem crime 18/20; só sem furto
            // 19/20; só sem violência, justiça e herança 17/20.
            static void Dry(JsonObject node)
            {
                node["NaturalWater"] = new JsonObject { ["Enabled"] = false };
                node["Theft"] = new JsonObject { ["Enabled"] = false };
                node["Crime"] = new JsonObject { ["Enabled"] = false };
            }
            var (control, controlClock) = LoadWith(seed, population: 55, Dry);
            var (dry, dryClock) = LoadWith(seed, population: 55, node =>
            {
                Dry(node);
                node["Recipes"]!["1"]!["Outputs"] = new JsonObject { ["1"] = 10, ["2"] = 2 }; // AD-132: era 3
            });
            double controlShare = 0, dryShare = 0;
            for (int day = 0; day < 300; day++)
            {
                controlClock.Run(control, 24);
                dryClock.Run(dry, 24);
                if (day < 100) continue;
                controlShare += (double)EmployeesAt(control, 1) / Math.Max(1, control.Npcs.Count(n => n.IsAlive));
                dryShare += (double)EmployeesAt(dry, 1) / Math.Max(1, dry.Npcs.Count(n => n.IsAlive));
            }

            if (dryShare > controlShare) more++;
        }

        Assert.True(more >= 15, $"fatia maior na fazenda so em {more}/20 seeds");
    }

    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln")))
            dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("LivingWorld.sln nao encontrado");
    }
}
