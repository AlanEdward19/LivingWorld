using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.World;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.NpcDirectory;

/// <summary>#225: além do nome, o que distingue duas pessoas de nome parecido na lista (ofício e idade) e onde ela está agora
/// (<see cref="NpcDirectoryEndpoints.Home"/>, <see cref="NpcDirectoryEndpoints.Work"/>, <see cref="NpcDirectoryEndpoints.Elsewhere"/>
/// ou <see cref="NpcDirectoryEndpoints.Street"/>). Campos aditivos e opcionais; o cliente antigo os ignora.</summary>
public sealed record NpcDirectoryItem(NpcId Id, string Name, CityId CityId, ActionType? Action, CellCoord Location,
    int? ProfessionId = null, string? Profession = null, int? AgeYears = null, string? Place = null);

public sealed record NpcDirectoryPage(IReadOnlyList<NpcDirectoryItem> Items, int Total);

/// <summary>Lista paginada de NPCs vivos para o cliente: filtro por cidade, por nome e (#225) por ofício, ação e lugar; ordem estável
/// (nome, depois id). Só leitura; o detalhe de um NPC continua em <c>GET /npcs/{id}</c>.</summary>
public static class NpcDirectoryEndpoints
{
    public const int MaxTake = 200;
    public const string Home = "home";
    public const string Work = "work";
    public const string Elsewhere = "elsewhere";
    public const string Street = "street";

    public static void MapNpcDirectoryEndpoints(this WebApplication app, WorldHost host) =>
        app.MapGet("/npcs", (Guid? cityId, string? q, int? skip, int? take, int? professionId, int? action, string? place,
            PresentationNameResolver names) =>
        {
            int skipValue = skip ?? 0;
            int takeValue = take ?? 50;
            if (skipValue < 0 || takeValue < 1 || takeValue > MaxTake)
                return Results.BadRequest($"skip deve ser >= 0 e take entre 1 e {MaxTake}");
            if (place is not null && place is not (Home or Work or Elsewhere or Street))
                return Results.BadRequest("place: home, work, elsewhere ou street");

            var world = host.Current;
            var matches = world.Npcs
                .Where(n => n.IsAlive)
                .Where(n => cityId is null || n.City == new CityId(cityId.Value))
                .Where(n => string.IsNullOrEmpty(q) || n.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                .Where(n => professionId is null || (LivingWorld.Simulation.Population.Trades.TradeWork.Practises(world, n, professionId.Value) && !IsChild(world, n)))
                .Where(n => action is null || (n.CurrentAction is { } a && (int)a == action.Value))
                .Where(n => place is null || PlaceOf(world, n) == place)
                .OrderBy(n => n.Name, StringComparer.Ordinal)
                .ThenBy(n => n.Id.Value)
                .ToArray();

            var period = names.For(world);
            var items = matches.Skip(skipValue).Take(takeValue)
                .Select(n => new NpcDirectoryItem(n.Id, n.Name, n.City, n.CurrentAction, n.CurrentLocation,
                    n.Profession == ProfessionType.None ? null : n.Profession.Id, // #532: quem não tem ofício (a criança) não leva id de ofício
                    IsChild(world, n) ? null : period.Profession(n.Profession.Id, n.Sex), n.AgeYears(world.CurrentDate), PlaceOf(world, n)))
                .ToArray();
            return Results.Ok(new NpcDirectoryPage(items, matches.Length));
        })
        .WithStillWorld()
        .Produces<NpcDirectoryPage>(StatusCodes.Status200OK)
        .Produces<string>(StatusCodes.Status400BadRequest);

    /// <summary>#225: a criança ainda não exerce o ofício que o motor já lhe guarda: a lista não a chama de "Lavrador" aos 5 anos.</summary>
    private static bool IsChild(WorldState world, Npc npc) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Child;

    /// <summary>#225: onde a pessoa está, pelo prédio em que o motor a põe: a casa da família, o prédio do emprego, outro prédio
    /// (visita, compra) ou a rua.</summary>
    public static string PlaceOf(WorldState world, Npc npc)
    {
        if (PlayerGround.InsideBuilding(world, npc) is not { } inside) return Street;
        if (npc.Household is { } h && world.FindHousehold(h)?.Dwelling is { } dwelling && dwelling.Value == inside) return Home;
        if (npc.Employer is { } e && world.FindWorkplace(e)?.Building is { } building && building.Value == inside) return Work;
        return Elsewhere;
    }
}
