using System.Net;
using System.Text.Json.Nodes;
using LivingWorld.Api.Players;
using LivingWorld.Api.World;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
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

    /// <summary>#870: quem é conduzido abriu uma passagem: o ano para na primeira virada de dia, e o registro do jogador guarda só os ticks que correram.</summary>
    [Fact]
    public async Task Advancing_a_year_stops_when_the_player_is_leaving_and_logs_only_what_ran()
    {
        using var other = new LivingWorldApiFactory();
        var admin = other.CreateAdminClient();
        var host = other.Services.GetRequiredService<WorldHost>();
        var gateway = other.Services.GetRequiredService<PlayerCommandGateway>();
        await admin.PostAsync("/simulation/pause", null);
        var world = host.Current;
        world.UseMultiverse(new MultiverseRules { Travel = new TravelRules { BaseDifficulty = 0, PerDecade = 0, FactWeight = 0, DriftDays = 0, Injury = 0 } });
        for (int i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/simulation/step", null)).StatusCode);
        var me = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is > 20 and < 45);
        me.MarkPlayerCharacter("eu");
        Assert.True(gateway.Embody("eu", me.Id, PossessionMode.Common));
        var library = other.Services.GetRequiredService<SavedWorldLibrary>();
        library.Save(world);
        var records = other.Services.GetRequiredService<PlayerService>().Log;
        int before = records.Records.Count;
        long from = world.CurrentDate.TotalHours;
        world.TouchMultiverse().Request(new CrossingRequest(me.Id, world.CurrentDate.TotalMilliseconds, "teste", ToMs: from * WorldMillis.PerHour));

        var answer = await admin.PostAsync("/simulation/advance-year", null);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var body = JsonNode.Parse(await answer.Content.ReadAsStringAsync())!;
        Assert.True(body["leaving"]!.GetValue<bool>());
        long ran = body["hours"]!.GetValue<long>();
        Assert.Equal(world.Calendar.HoursPerDay - from % world.Calendar.HoursPerDay, ran);
        Assert.Equal(from + ran, world.CurrentDate.TotalHours);
        Assert.Equal([ran], records.Records.Skip(before).Where(r => r.Kind == PlayerCommandKind.Advance).Select(r => r.Ticks!.Value));
        for (int i = 0; i < 300 && ReferenceEquals(world, host.Current); i++) await Task.Delay(100);
        Assert.NotSame(world, host.Current); // e quem joga já está do outro lado
    }
}
