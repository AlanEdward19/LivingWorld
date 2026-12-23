using System.Globalization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Hosting;

/// <summary>Uma entidade que existe ou existiu no mundo. <see cref="Id"/> é o identificador estrutural, nunca um nome.
/// <see cref="Label"/> só existe em quem tem nome próprio (pessoa e cidade); nome dado por cultura é da #61.
/// <see cref="BornAtTick"/> é nulo quando o mundo não guarda o nascimento daquele tipo.</summary>
public sealed record AdminEntity(string Kind, string Id, string? Label, long? BornAtTick);

public sealed record AdminEntityPage(int Total, IReadOnlyList<AdminEntity> Items);

/// <summary>Um tipo que o console sabe achar, e onde o mundo guarda os que nasceram.</summary>
public sealed record AdminEntityKind(string Id, Func<WorldState, IEnumerable<AdminEntity>> Born);

/// <summary>Índice de entidades do console (#62 fatia A). Lê as coleções em que cada entidade entra ao nascer, e nunca as regras
/// ou os catálogos do cenário: o que só existe porque emergiu é achável, e o que está escrito no cenário mas não nasceu não é.
/// Tipo novo (cultura #115, organização #116, governo #117) acrescenta uma linha em <see cref="Registry"/>. Só lê.</summary>
public static class AdminEntityIndex
{
    public const int DefaultTake = 200;
    public const int MaxTake = 1000;

    public static readonly IReadOnlyList<AdminEntityKind> Registry =
    [
        new("city", w => w.Cities.Select(c => new AdminEntity("city", c.Id.Value.ToString(), NullIfEmpty(c.Name), c.FoundedAtTick))),
        new("npc", People),
        new("technology", w => w.Technologies.Select(t => new AdminEntity("technology", $"{t.Culture.Id}:{t.Vector.Key}", null, t.DiscoveredAtTick))),
        new("design", w => (w.Invention?.Designs ?? []).Select(d => new AdminEntity("design", Text(d.Id), null, d.Tick))),
        new("power", w => w.ExtraordinaryCarriers.SelectMany(c => c.PowerIds).Distinct(StringComparer.Ordinal).Select(id => new AdminEntity("power", id, null, null))),
        new("disease", Diseases),
        new("book", w => w.Books.Select(b => new AdminEntity("book", Text(b.Id.Value), null, null))),
    ];

    /// <summary>Entidades cujo id ou nome contém <paramref name="q"/>, na ordem do registro e do nascimento. Sem
    /// <paramref name="kind"/>, procura em todos os tipos; sem os dois, falha.</summary>
    public static Result<AdminEntityPage> Find(WorldState world, string? kind, string? q, int? take)
    {
        string wanted = kind?.Trim() ?? "", term = q?.Trim() ?? "";
        if (wanted.Length == 0 && term.Length == 0) return Result<AdminEntityPage>.Fail("q ou kind: informe ao menos um");
        if (take is < 1 or > MaxTake) return Result<AdminEntityPage>.Fail($"take: entre 1 e {MaxTake}");

        var kinds = wanted.Length == 0 ? Registry : Registry.Where(k => k.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        if (kinds.Count == 0) return Result<AdminEntityPage>.Fail($"kind: desconhecido (use {string.Join(", ", Registry.Select(k => k.Id))})");

        int total = 0, limit = take ?? DefaultTake;
        var items = new List<AdminEntity>();
        foreach (var entity in kinds.SelectMany(k => k.Born(world)))
        {
            if (!Matches(entity, term)) continue;
            total++;
            if (items.Count < limit) items.Add(entity);
        }
        return Result<AdminEntityPage>.Ok(new AdminEntityPage(total, items));
    }

    private static bool Matches(AdminEntity entity, string term) =>
        entity.Id.Contains(term, StringComparison.OrdinalIgnoreCase) || entity.Label?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Vivos, mortos e quem já foi para o arquivo frio: morrer não tira ninguém do índice.</summary>
    private static IEnumerable<AdminEntity> People(WorldState world) =>
        world.Npcs.Select(n => new AdminEntity("npc", Text(n.Id.Value), n.Name, n.BirthDate.TotalHours))
            .Concat(world.ColdArchive.AllNpcSummaries.Values.OrderBy(s => s.Id.Value)
                .Select(s => new AdminEntity("npc", Text(s.Id.Value), s.Name, s.BirthDate.TotalHours)));

    /// <summary>Doenças que alguém teve: infecção em curso ou defesa que ficou. O número é a identidade; o nome mora no cenário.</summary>
    private static IEnumerable<AdminEntity> Diseases(WorldState world) =>
        world.Infections.Select(i => i.Disease).Concat(world.Immunities.Select(i => i.Disease)).Distinct().Order()
            .Select(id => new AdminEntity("disease", Text(id), null, null));

    private static string? NullIfEmpty(string name) => name.Length == 0 ? null : name;
    private static string Text(long id) => id.ToString(CultureInfo.InvariantCulture);
}
