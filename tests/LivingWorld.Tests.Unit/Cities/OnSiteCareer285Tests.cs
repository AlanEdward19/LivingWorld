using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#285: o comerciante e o marceneiro do sandbox têm cargo no catálogo (<c>careers.json</c>, <c>onSite</c>) em vez da faixa de rotina fixa do cenário. O corpo não some do mapa:
/// vai a pé ao posto no horário do cargo, trabalha nele (a receita do local produz), e o fim do horário paga as horas no posto, como a carreira de quem sai do mapa.</summary>
public class OnSiteCareer285Tests
{
    private static (WorldState World, WorldClock Clock) Load(Action<JsonObject>? edit = null)
    {
        var root = SandboxFixtures.WithoutNeighbors(SandboxFixtures.Parse());
        root["Seed"] = 285;
        edit?.Invoke(root);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        return result.Value;
    }

    private static Npc Named(WorldState world, string name) => world.Npcs.Single(n => n.Name == name);

    private static long Coins(WorldState world) =>
        world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.ActiveCities().Sum(c => c.Treasury.Amount);

    /// <summary>Roda hora a hora até o primeiro turno de <paramref name="name"/> acabar (no máximo 3 dias); devolve se o corpo saiu do mapa e se foi visto trabalhando no posto.</summary>
    private static (bool Vanished, bool SeenAtPost) FirstShift(WorldState world, WorldClock clock, string name)
    {
        var npc = Named(world, name);
        var job = world.Careers!.JobOf(npc.Id.Value)!;
        var post = world.Workplaces.Single(w => w.Id.Value == job.Employer).Location;
        bool vanished = false, seen = false;
        for (int h = 0; h < 72 && job.Shifts == 0; h++)
        {
            clock.Tick(world);
            vanished |= CareerWork.IsAway(world, npc);
            seen |= npc.CurrentLocation == post && npc.CurrentAction == ActionType.Work;
        }

        return (vanished, seen);
    }

    [Fact]
    public void The_scenario_hires_the_shopkeeper_and_the_carpenter_in_on_site_careers_and_keeps_them_on_the_team_of_the_building()
    {
        var (world, _) = Load();

        var joaquim = Named(world, "Seu Joaquim");
        var tomas = Named(world, "Seu Tomás");
        Assert.Equal("comercio", world.Careers!.JobOf(joaquim.Id.Value)!.Career);
        Assert.Equal("marcenaria", world.Careers.JobOf(tomas.Id.Value)!.Career);
        Assert.NotNull(CareerWork.OnSiteOf(world, joaquim));
        Assert.Equal(world.Workplaces[0].Id, joaquim.Employer); // continua na equipe do mercado (a produção conta com ele)
        Assert.Equal(world.Workplaces[3].Id, tomas.Employer);
        Assert.Equal(["agua", "combustivel", "iptu", "luz"], world.Careers.Bills.Where(b => b.Household == joaquim.Household!.Value.Value).Select(b => b.Bill).Order(StringComparer.Ordinal)); // com o cargo, a casa dele tem as contas de toda casa
        var open = CareerWork.Vacancies(world, Named(world, "Marina")).Select(v => v.Career.Id).ToList();
        Assert.DoesNotContain("comercio", open); // o posto do comerciante é dele: ocupado, não é vaga
        Assert.DoesNotContain("marcenaria", open);
        Assert.Contains("caixa", open); // a segunda vaga do mercado segue aberta para o caixa da tarde
        Assert.Contains("vendas", open);
    }

    [Fact]
    public void The_shopkeeper_walks_to_the_market_works_there_on_the_map_and_is_paid_for_the_hours_at_the_post_by_the_market()
    {
        var (world, clock) = Load();
        long coins = Coins(world);
        var joaquim = Named(world, "Seu Joaquim");

        var (vanished, seen) = FirstShift(world, clock, "Seu Joaquim");

        var job = world.Careers!.JobOf(joaquim.Id.Value)!;
        Assert.False(vanished); // o posto é no bairro: o corpo nunca sai do mapa
        Assert.True(seen, "o comerciante não foi visto trabalhando no mercado");
        Assert.Equal(1, job.Shifts);
        Assert.InRange(job.Earned, 1, 6 * 8); // até 8 horas a 6 por hora (dado), menos o imposto da folha
        Assert.Contains(world.Careers.Notices, n => n.Kind == "paid" && n.Npc == joaquim.Id.Value);
        Assert.DoesNotContain(world.Careers.Notices, n => n.Kind == "departed" && n.Npc == joaquim.Id.Value);
        Assert.Equal(coins, Coins(world)); // o salário sai do caixa do mercado: a moeda só muda de mão
    }

    [Fact]
    public void The_carpenter_works_the_hours_of_his_career_at_the_furniture_store()
    {
        var (world, clock) = Load();
        var tomas = Named(world, "Seu Tomás");

        var (vanished, seen) = FirstShift(world, clock, "Seu Tomás");

        Assert.False(vanished);
        Assert.True(seen, "o marceneiro não foi visto trabalhando na loja");
        Assert.Equal(1, world.Careers!.JobOf(tomas.Id.Value)!.Shifts);
    }

    [Fact]
    public void Control_without_the_on_site_flag_the_same_career_takes_the_shopkeeper_off_the_map()
    {
        var (world, clock) = Load(root =>
        {
            var careers = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "careers.json")))!["Careers"]!.AsObject();
            careers["careers"]!.AsArray().Single(c => c!["id"]!.ToString() == "comercio")!["onSite"] = false;
            root["Careers"] = careers.DeepClone();
        });

        var (vanished, _) = FirstShift(world, clock, "Seu Joaquim");

        Assert.True(vanished); // sem o flag, o turno é o do Sims (fora do mapa): é o flag do dado que mantém o comerciante no posto
    }
}
