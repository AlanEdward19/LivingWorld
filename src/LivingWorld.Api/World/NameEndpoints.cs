using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.World;

/// <summary><c>GET /names</c> (#61): como cada cultura chama o que nasceu no mundo, na ordem em que os nomes foram dados.</summary>
public static class NameEndpoints
{
    public static void MapNameEndpoints(this WebApplication app, WorldHost host)
    {
        app.MapGet("/names", (PresentationNameResolver names, SavedWorldLibrary library) =>
        {
            lock (library.Gate)
            {
                var world = host.Current;
                var shown = names.For(world);
                return Results.Ok(EmergentNames.All(world, shown).Select(n => new ThingName(
                    n.Given.Entity, EmergentNames.Describe(world, shown, n.Given.Entity), n.Given.Culture, n.Text, n.Source, n.Given.Tick,
                    n.Given.By, n.Given.By is { } by ? world.FindNpc(new NpcId(by))?.Name : null)).ToList());
            }
        });
    }
}

/// <param name="Entity">O id estrutural: <c>design:123</c>, <c>technology:mobility:3.1.4</c>, <c>trade:1061477</c>.</param>
/// <param name="What">A coisa em palavras; nulo quando se perdeu.</param>
/// <param name="Source"><c>composed</c> (feito pelo servidor) ou o provedor que propôs.</param>
public sealed record ThingName(string Entity, string? What, int Culture, string Text, string Source, long Tick, long? ByNpcId, string? ByName);
