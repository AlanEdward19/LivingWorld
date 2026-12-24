using System.Net;
using LivingWorld.Api.World;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Simulation;

/// <summary>#1246: o cliente lê o status o tempo todo, sem a trava do mundo; quem nasce ou chega naquele instante não derruba a leitura.</summary>
public class StatusWhilePeopleArrive1246Tests
{
    [Fact]
    public async Task Status_never_fails_while_people_enter_and_leave_the_world()
    {
        using var factory = new LivingWorldApiFactory();
        var client = factory.CreateAdminClient();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/simulation/pause", null)).StatusCode);
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        object gate = factory.Services.GetRequiredService<SavedWorldLibrary>().Gate;
        var person = world.Npcs[^1];
        using var stop = new CancellationTokenSource();
        var arriving = Task.Factory.StartNew(() =>
        {
            while (!stop.IsCancellationRequested)
                lock (gate)
                {
                    world.RemoveNpc(person.Id);
                    world.AddNpc(person);
                }
        }, TaskCreationOptions.LongRunning);
        var answers = new List<HttpStatusCode>();
        try
        {
            for (int i = 0; i < 400; i++) answers.Add((await client.GetAsync("/simulation/status")).StatusCode);
        }
        finally
        {
            stop.Cancel();
            await arriving;
        }
        Assert.All(answers, code => Assert.Equal(HttpStatusCode.OK, code));
    }
}
