using LivingWorld.Api.Visual.Observable;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Invention;

namespace LivingWorld.Api.World;

/// <summary><c>GET /designs</c> e <c>GET /designs/{id}</c> (AD-141): o que foi inventado, em partes, materiais e desempenho medido,
/// para o cliente desenhar e animar sem modelo por invenção (200), ou 404.</summary>
public static class DesignEndpoints
{
    public static void MapDesignEndpoints(this WebApplication app, WorldHost host)
    {
        app.MapGet("/designs", () => Results.Ok(DesignQuery.All(host.Current)));
        app.MapGet("/designs/{id:int}", (int id, PresentationNameResolver names, SavedWorldLibrary library) =>
        {
            lock (library.Gate) // os nomes crescem no laço de tick
            {
                var result = DesignQuery.Of(host.Current, id);
                return result.IsSuccess ? Results.Ok(Named(host.Current, names, result.Value!)) : Results.NotFound();
            }
        });
        // AD-143: o fato (e os relatos que nasceram dele) aponta para o design, vivo ou lápide
        app.MapGet("/designs/by-fact/{factId:long}", (long factId, PresentationNameResolver names, SavedWorldLibrary library) =>
        {
            lock (library.Gate)
            {
                var result = DesignQuery.OfFact(host.Current, new LivingWorld.Domain.Shared.FactId(factId));
                return result.IsSuccess ? Results.Ok(Named(host.Current, names, result.Value!)) : Results.NotFound();
            }
        });
    }

    /// <summary>#61: o nome que quem descobriu deu à peça (o texto é daqui; o motor só sabe que ela tem nome).</summary>
    private static DesignView Named(WorldState world, PresentationNameResolver names, DesignView view) =>
        view with { Name = EmergentNames.OfDesign(world, names.For(world), view.Id) };
}
