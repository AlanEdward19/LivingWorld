using System.Text.Json.Nodes;
using LivingWorld.Api.World;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Authoring;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Api.Admin;

/// <summary>Doença pelo console de admin (#166): soltar uma no mundo, ou ver o "e se" numa cópia. O corpo é um item de
/// <c>Disease.Introductions</c> do cenário; o "e se" aceita também <c>days</c>. Mesmo token e mesma auditoria do resto do console.</summary>
public static class AdminDiseaseEndpoints
{
    private const int DefaultDays = 60;

    public static void MapAdminDiseaseEndpoints(this WebApplication app)
    {
        app.MapPost("/admin/diseases", (
            HttpContext http, IConfiguration config, JsonObject body, WorldHost host, SimulationHost simulation, SavedWorldLibrary library,
            WorldAuthoringService commands, AdminAuditStore audit) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (simulation.AdminPause is not null)
                return Results.Json(new { error = "o mundo está em pausa de admin" }, statusCode: StatusCodes.Status409Conflict);
            lock (library.Gate)
            {
                var request = DiseaseScenarioJson.LoadIntroduction(body);
                var result = request.IsSuccess
                    ? commands.IntroduceDisease(host.Current, request.Value!) : Result<DiseaseIntroduced>.Fail(request.Error!);
                audit.Append(BranchId.Root, host.Current.CurrentDate.TotalHours, access.Actor, "disease.introduce", "world",
                    result.IsSuccess ? $"disease={result.Value!.DiseaseId};cases={result.Value.NpcIds.Count}" : $"rejected: {result.Error}");
                return result.IsSuccess ? Results.Ok(result.Value) : Results.BadRequest(new { error = result.Error });
            }
        });

        app.MapPost("/admin/diseases/what-if", (
            HttpContext http, IConfiguration config, JsonObject body, WorldHost host, SavedWorldLibrary library, AdminAuditStore audit) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
            int days = DefaultDays;
            if (body["days"] is { } given && !(given is JsonValue value && value.TryGetValue(out days)))
                return Results.BadRequest(new { error = "days: número inteiro" });
            body.Remove("days");
            var request = DiseaseScenarioJson.LoadIntroduction(body);
            if (!request.IsSuccess) return Results.BadRequest(new { error = request.Error });

            string snapshot;
            lock (library.Gate) // só o retrato segura o mundo; as duas cópias correm fora
            {
                snapshot = WorldSnapshot.Serialize(host.Current);
                audit.Append(BranchId.Root, host.Current.CurrentDate.TotalHours, access.Actor, "disease.what-if", "copy", $"days={days}");
            }

            var result = DiseaseWhatIf.Run(snapshot, request.Value!, days);
            return result.IsSuccess ? Results.Ok(result.Value) : Results.BadRequest(new { error = result.Error });
        });
    }
}
