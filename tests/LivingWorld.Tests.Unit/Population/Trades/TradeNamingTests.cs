using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Unit.Population.Trades;

/// <summary>#96: o nome de tela do que nasceu: composto pelas regras do servidor (#1458: nunca por uma LLM) ou escrito pelo autor, nunca lido pelo motor.</summary>
public class TradeNamingTests
{
    private sealed class Periods : IPeriodTemplateRepository
    {
        private static readonly PeriodTemplateRecord Medieval = new() { PeriodId = "medieval", PayloadJson = Named(), Source = "test" };

        private static string Named()
        {
            string? dir = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(dir!, "LivingWorld.sln"))) dir = Directory.GetParent(dir!)!.FullName;
            var json = JsonNode.Parse(File.ReadAllText(Path.Combine(dir!, "scenarios", "test-living-village.json")))!.AsObject();
            json["Dynamics"] = JsonNode.Parse("""
                {"ProfessionBiases":[{"ProfessionId":1,"Weight":1,"Name":"Lavrador"},{"ProfessionId":2,"Weight":1,"Name":"Artesão"}],
                 "SkillBiases":[{"SkillId":0,"Weight":1,"Name":"Agricultura"},{"SkillId":7,"Weight":1,"Name":"Artesanato"}]}
                """);
            return json.ToJsonString();
        }

        public Result<LivingWorld.Domain.Shared.Unit> Save(PeriodTemplateRecord template) => throw new NotSupportedException();
        public PeriodTemplateRecord? FindLatestVersion(string periodId) => periodId == "medieval" ? Medieval : null;
        public PeriodTemplateRecord? Find(string periodId, int version) => FindLatestVersion(periodId);
        public IReadOnlyList<PeriodTemplateRecord> ListLatestPerPeriod() => [Medieval];
    }

    private static PresentationNameResolver Names() =>
        new(new ServiceCollection().AddScoped<IPeriodTemplateRepository, Periods>().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());

    private static WorldState Born()
    {
        var world = TradeEmergenceTests.Village().World;
        world.AssignPeriod("medieval");
        TradeEmergenceTests.Months(world, 6);
        return world;
    }

    [Fact]
    public void A_born_trade_is_named_from_what_it_joins_in_both_genders()
    {
        var world = Born();
        var trade = world.TradeBook!.Trades.Single();
        var names = Names().For(world);
        Assert.Equal(("Artesão-lavrador", "Artesã-lavradora", "Artesanato e agricultura"),
            (names.Profession(trade.ProfessionId), names.Profession(trade.ProfessionId, Sex.Female), names.Skill(trade.SkillId)));
        Assert.Equal("Lavrador", names.Profession(1));
    }

    [Fact]
    public void A_world_without_own_trades_keeps_the_names_of_the_period()
    {
        var world = TradeEmergenceTests.Village().World;
        world.AssignPeriod("medieval");
        var names = Names();
        var (period, own) = (names.For("medieval"), names.For(world));
        Assert.Equal(period.Professions, own.Professions);
        var practice = Assert.Single(own.Skills!, s => period.Skill(s.Key) != s.Value); // #205: só o nome da prática de obra, que é da regra
        Assert.Equal((world.StreetRules.WorkSkillId, world.StreetRules.WorkSkillName), (practice.Key, practice.Value));
    }

    [Fact]
    public void The_catalog_of_the_open_world_shows_where_each_trade_came_from()
    {
        var world = Born();
        var trade = world.TradeBook!.Trades.Single();
        var catalog = WorldCatalogEndpoints.Of(world, Names().For(world));
        Assert.True(catalog.TradesCanEmerge);
        Assert.Equal(["period", "period", "period", "emergent"], catalog.Professions.Select(p => p.Origin));
        var born = catalog.Professions[^1];
        Assert.Equal((trade.ProfessionId, "Artesão-lavrador", trade.SkillId, 2, 4), (born.Id, born.Name, born.SkillId!.Value, born.LocationTypeId!.Value, born.Practitioners));
        Assert.Equal((trade.Founder, 2, 1), (born.Emergence!.FounderNpcId, born.Emergence.FromProfessionId!.Value, born.Emergence.Names.Count));
        Assert.Equal([0, 7], catalog.Skills.Single(s => s.Id == trade.SkillId).Parts);
    }

    [Fact]
    public void The_name_the_author_wrote_shows_even_though_the_period_does_not_have_it()
    {
        var json = AuthoredTradesTests.WithPotter((t, _) => t["NameFemale"] = "Oleira");
        var world = ScenarioLoaderV2.LoadWorld(json.ToJsonString()).Value.World;
        world.AssignPeriod("medieval");
        var names = Names().For(world);
        Assert.Equal(("Oleiro", "Oleira", "Olaria"), (names.Profession(9), names.Profession(9, Sex.Female), names.Skill(21)));
        Assert.Equal("authored", WorldCatalogEndpoints.Of(world, names).Professions.Single(p => p.Id == 9).Origin);
    }
}
