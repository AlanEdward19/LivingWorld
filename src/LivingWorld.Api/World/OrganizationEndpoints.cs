using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Organizations;

namespace LivingWorld.Api.World;

/// <summary><c>GET /organizations?ended=</c> e <c>GET /organizations/{id}</c> (#116): membros, líder, linha de líderes e caixa (200), ou
/// 404 quando a organização não existe ou o mundo não tem o bloco de organizações.</summary>
public static class OrganizationEndpoints
{
    public static void MapOrganizationEndpoints(this WebApplication app, WorldHost host)
    {
        app.MapGet("/organizations", (bool? ended) =>
        {
            var result = OrganizationQuery.All(host.Current, ended ?? false);
            return result.IsSuccess ? Results.Ok(result.Value) : Results.NotFound();
        });
        app.MapGet("/organizations/{id:long}", (long id) =>
        {
            var result = OrganizationQuery.Of(host.Current, id);
            return result.IsSuccess ? Results.Ok(result.Value) : Results.NotFound();
        });
    }
}
