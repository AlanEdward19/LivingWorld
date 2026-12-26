using System.Text.Json.Serialization;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cultures;

/// <summary>Uma cultura do mundo. <see cref="Parent"/>, <see cref="OriginCity"/> e <see cref="FoundedAtTick"/> nulos: existe desde o começo.</summary>
public sealed record CultureView(int Id, int? Parent, string? OriginCity, long? FoundedAtTick, IReadOnlyDictionary<string, double> Reference);

/// <summary>O perfil de uma cidade: a cultura da maioria, os valores (pontos de cada eixo), a distância à referência da cultura dela e
/// a cada outra cidade (pontos, 0 a 100).</summary>
public sealed record CityCultureView(string CityId, string CityName, int Culture, IReadOnlyDictionary<string, double> Values,
    double DistanceToCulture, int YearsApart, IReadOnlyList<CityDistanceView> Neighbours);

public sealed record CityDistanceView(string CityId, double Distance);

/// <summary>O que uma ideologia prega num eixo (pontos dele) e a norma da época, para saber se é mais ou menos.</summary>
public sealed record IdeologyValueView(string Axis, double Value, double Norm);

/// <summary>Uma ideologia (#61): de quem e de onde veio, o que prega, quantos a seguem agora e quantos já a seguiram. <see cref="EndedAtTick"/>
/// preenchido: ninguém mais a segue.</summary>
public sealed record IdeologyView(int Id, long FounderId, string? Founder, string CityId, long FoundedAtTick, long? EndedAtTick,
    IReadOnlyList<IdeologyValueView> Preaches, int Followers, int Ever);

/// <summary><see cref="Ideologies"/> nulo: o mundo não as tem ligadas.</summary>
public sealed record CulturesView(IReadOnlyList<CultureView> Cultures, IReadOnlyList<CityCultureView> Cities,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IdeologyView>? Ideologies = null);

/// <summary>Leitura das culturas do mundo (#115): só olha.</summary>
public static class CultureQuery
{
    public const string Disabled = "CultureValues: o mundo não tem o bloco de cultura";

    public static Result<CulturesView> Of(WorldState world)
    {
        if (world.CultureModel is not { } model || world.Cultures is not { } ledger) return Result<CulturesView>.Fail(Disabled);
        IReadOnlyDictionary<string, double> Named(int[] values)
        {
            var named = new SortedDictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < values.Length; i++) named[model.Rules.Axes[i].Id] = Math.Round(model.ToAxisValue(i, values[i]), 2);
            return named;
        }
        var cities = world.ActiveCities().Where(c => c.Culture is { Values: not null, Dominant: not null }).OrderBy(c => c.Id.Value).ToList();
        return Result<CulturesView>.Ok(new CulturesView(
            [.. ledger.Cultures.Select(c => new CultureView(c.Id, c.Parent, c.City?.ToString(), c.FoundedAtTick, Named(c.Reference)))],
            [.. cities.Select(c => new CityCultureView(c.Id.ToString(), c.Name, c.Culture.Dominant!.Value, Named(c.Culture.Values!),
                Points(CultureModel.Distance(c.Culture.Values!, ledger.Find(c.Culture.Dominant.Value)!.Reference)), c.Culture.YearsApart,
                [.. cities.Where(o => o.Id != c.Id).Select(o => new CityDistanceView(o.Id.ToString(), Points(CultureMechanic.CityDistance(c, o))))]))],
            model.Rules.Ideologies is { Enabled: true } ? [.. (ledger.Ideologies ?? []).Select(i => IdeologyOf(world, i)!)] : null));
    }

    /// <summary>Uma ideologia nos nomes e nas faixas dos eixos do cenário; nulo sem o bloco de cultura.</summary>
    public static IdeologyView? IdeologyOf(WorldState world, Ideology i) => world.CultureModel is not { } model ? null
        : new(i.Id, i.Founder, world.FindNpc(new NpcId(i.Founder))?.Name, i.City.ToString(), i.FoundedAtTick, i.EndedAtTick,
            [.. i.Axes.Select((axis, at) => new IdeologyValueView(model.Rules.Axes[axis].Id, Math.Round(model.ToAxisValue(axis, i.Values[at]), 2),
                Math.Round(model.ToAxisValue(axis, model.Norm[axis]), 2)))], i.Followers.Count, i.Ever);

    internal static double Points(double distance) => Math.Round(distance * 100, 2);
}
