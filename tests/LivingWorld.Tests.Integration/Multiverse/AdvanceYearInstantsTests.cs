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
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/simulation/step", null)).StatusCode); // o ano pode começar em qualquer hora
        long from = world.CurrentDate.TotalMilliseconds, month = world.Calendar.HoursPerMonth * WorldMillis.PerHour;
        Assert.NotEqual(0, from % month);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/simulation/advance-year", null)).StatusCode);

        Assert.Equal(from + world.Calendar.HoursPerYear * WorldMillis.PerHour, world.CurrentDate.TotalMilliseconds);
        var line = JsonNode.Parse(await admin.GetStringAsync("/multiverse/timeline"))!;
        long now = world.CurrentDate.TotalMilliseconds;
        var kept = line["instants"]!.AsArray().Select(i => i!["atMs"]!.GetValue<long>()).Where(at => at > from && at < now).ToList();
        Assert.Equal(Enumerable.Range(1, world.Calendar.MonthsPerYear).Select(m => (from / month + m) * month), kept); // toda virada, e só virada

        // o ano seguinte não apaga nenhuma nem deixa resto fora da grade
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/simulation/advance-year", null)).StatusCode);
        var later = JsonNode.Parse(await admin.GetStringAsync("/multiverse/timeline"))!["instants"]!.AsArray().Select(i => i!["atMs"]!.GetValue<long>())
            .Where(at => at > from && at < world.CurrentDate.TotalMilliseconds).ToList();
        Assert.Equal(Enumerable.Range(1, 2 * world.Calendar.MonthsPerYear).Select(m => (from / month + m) * month), later);
    }
}
