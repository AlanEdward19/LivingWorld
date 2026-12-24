using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Organizations;

namespace LivingWorld.Api.World;

/// <summary><c>GET /organizations?ended=</c> e <c>GET /organizations/{id}</c> (#116): membros, líder, linha de líderes e caixa (200), ou
/// 404 quando a organização não existe ou o mundo não tem o bloco de organizações. Só leitura, sob o mesmo lock do laço
/// de tick: a virada do mês mexe nas listas que elas percorrem.</summary>
public static class OrganizationEndpoints
{
    public static void MapOrganizationEndpoints(this WebApplication app, WorldHost host)
    {
        app.MapGet("/organizations", (bool? ended, SavedWorldLibrary library) =>
        {
            lock (library.Gate)
            {
                var result = OrganizationQuery.All(host.Current, ended ?? false);
                return result.IsSuccess ? Results.Ok(result.Value) : Results.NotFound();
            }
        });
        app.MapGet("/organizations/{id:long}", (long id, SavedWorldLibrary library) =>
        {
            lock (library.Gate)
            {
                var result = OrganizationQuery.Of(host.Current, id);
                return result.IsSuccess ? Results.Ok(result.Value) : Results.NotFound();
            }
        });
    }
}
