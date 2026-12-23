using System.Net;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#695: quem pula um ano pelo botão ainda pode voltar a qualquer mês dele. Mundo próprio: o ano a mais não pesa nas outras rotas.</summary>
public class AdvanceYearInstantsTests(LivingWorldApiFactory factory) : IClassFixture<LivingWorldApiFactory>
{
    [Fact]
    public async Task Advancing_a_year_keeps_an_instant_of_every_month()
    {
        var admin = factory.CreateAdminClient();
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        if (world.Multiverse is null) world.UseMultiverse(new MultiverseRules());
        await admin.PostAsync("/simulation/pause", null);
        long from = world.CurrentDate.TotalMilliseconds;

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/simulation/advance-year", null)).StatusCode);

        Assert.Equal(from + world.Calendar.HoursPerYear * WorldMillis.PerHour, world.CurrentDate.TotalMilliseconds);
        var line = JsonNode.Parse(await admin.GetStringAsync("/multiverse/timeline"))!;
        int kept = line["instants"]!.AsArray().Count(i => i!["atMs"]!.GetValue<long>() > from);
        Assert.True(kept >= world.Calendar.MonthsPerYear, $"{kept} instantes no ano");
    }
}
