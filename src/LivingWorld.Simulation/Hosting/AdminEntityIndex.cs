using System.Globalization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Hosting;

/// <summary>Uma entidade que nasceu no mundo. <see cref="Id"/> é o identificador estrutural, nunca um nome.
/// <see cref="Label"/> só existe em quem tem nome próprio (pessoa e cidade); nome dado por cultura é da #61.
/// <see cref="BornAtTick"/> é nulo quando o mundo não guarda o nascimento daquele tipo.</summary>
public sealed record AdminEntity(string Kind, string Id, string? Label, long? BornAtTick);

/// <summary><see cref="Total"/> conta tudo o que a busca acha, não só este pedaço. <see cref="Next"/>: o que mandar em <c>after</c> para
/// continuar; nulo no último.</summary>
public sealed record AdminEntityPage(int Total, IReadOnlyList<AdminEntity> Items, string? Next);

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
        // o vetor é a identidade da técnica: quando o motor a registra de novo na mesma cultura, vale a primeira descoberta
        new("technique", w => w.Technologies.DistinctBy(t => (t.Culture, t.Vector)).Select(t => new AdminEntity("technique", $"{t.Culture.Id}:{t.Vector.Key}", null, t.DiscoveredAtTick))),
        new("design", w => (w.Invention?.Designs ?? []).Select(d => new AdminEntity("design", Text(d.Id), null, d.Tick))),
        new("power", w => w.ExtraordinaryCarriers.SelectMany(c => c.PowerIds).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(id => new AdminEntity("power", id, null, null))),
        new("disease", Diseases),
        new("book", w => w.Books.Select(b => new AdminEntity("book", Text(b.Id.Value), null, null))),
    ];

    /// <summary>Entidades cujo id ou nome contém <paramref name="q"/>, na ordem do registro e do nascimento. Sem
    /// <paramref name="kind"/>, procura em todos os tipos; sem os dois, falha.</summary>
    public static Result<AdminEntityPage> Find(WorldState world, string? kind, string? q, int? take, string? after = null)
    {
        string wanted = kind?.Trim() ?? "", term = q?.Trim() ?? "";
        if (wanted.Length == 0 && term.Length == 0) return Result<AdminEntityPage>.Fail("q ou kind: informe ao menos um");
        if (take is < 1 or > MaxTake) return Result<AdminEntityPage>.Fail($"take: entre 1 e {MaxTake}");

        var kinds = wanted.Length == 0 ? Registry : Registry.Where(k => k.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        if (kinds.Count == 0) return Result<AdminEntityPage>.Fail($"kind: desconhecido (use {string.Join(", ", Registry.Select(k => k.Id))})");

        int total = 0, limit = take ?? DefaultTake;
        bool reached = string.IsNullOrEmpty(after), more = false;
        string? last = reached ? null : AdminCursor.ItemOf(world, after!);
        var items = new List<AdminEntity>();
        foreach (var entity in kinds.SelectMany(k => k.Born(world)))
        {
            if (!Matches(entity, term)) continue;
            total++;
            if (!reached) reached = Item(entity) == last;
            else if (items.Count < limit) items.Add(entity);
            else more = true;
        }
        return reached
            ? Result<AdminEntityPage>.Ok(new AdminEntityPage(total, items, more ? AdminCursor.Of(world, Item(items[^1])) : null))
            : Result<AdminEntityPage>.Fail("after: não é deste mundo ou não está mais nesta busca; comece de novo sem ele");
    }

    /// <summary>A última entidade que o admin recebeu. A ordem de quem já existia não muda, então tudo o que havia no começo da busca vem uma
    /// vez. Quem nasce durante ela pode cair antes deste ponto e só vir na próxima; o <c>total</c> já o conta.</summary>
    private static string Item(AdminEntity entity) => $"{entity.Kind}:{entity.Id}";

    private static bool Matches(AdminEntity entity, string term) =>
        entity.Id.Contains(term, StringComparison.OrdinalIgnoreCase) || entity.Label?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Vivos, mortos e quem já foi para o arquivo frio, juntos na ordem do id: morrer não tira ninguém do índice, e ir para o arquivo
    /// não muda ninguém de lugar entre uma página e outra.</summary>
    private static IEnumerable<AdminEntity> People(WorldState world) =>
        world.Npcs.Select(n => (Id: n.Id.Value, n.Name, Born: n.BirthDate.TotalHours))
            .Concat(world.ColdArchive.AllNpcSummaries.Values.Select(s => (Id: s.Id.Value, s.Name, Born: s.BirthDate.TotalHours)))
            .OrderBy(p => p.Id).Select(p => new AdminEntity("npc", Text(p.Id), p.Name, p.Born));

    /// <summary>Doenças que alguém tem ou de que ainda guarda defesa, e as que nasceram no mundo e ainda circulam (#166); a que sumiu do mundo
    /// sai da lista. O número é a identidade. A que nasceu aqui traz a data, e o nome quando o povo já a reconheceu; o nome das do cenário mora lá.</summary>
    private static IEnumerable<AdminEntity> Diseases(WorldState world)
    {
        var born = new Dictionary<int, (string? Name, long Tick)>();
        foreach (var gone in world.Diseases?.Extinct ?? []) born[gone.Id] = (gone.Recognized ? gone.Name : null, gone.BornTick);
        foreach (var strain in world.Diseases?.Living ?? []) born[strain.Id] = (strain.Recognized ? strain.Profile.Name : null, strain.BornTick);
        return world.Infections.Select(i => i.Disease).Concat(world.Immunities.Select(i => i.Disease))
            .Concat((world.Diseases?.Living ?? []).Select(s => s.Id)).Distinct().Order()
            .Select(id => born.TryGetValue(id, out var b) ? new AdminEntity("disease", Text(id), b.Name, b.Tick) : new AdminEntity("disease", Text(id), null, null));
    }

    private static string? NullIfEmpty(string name) => name.Length == 0 ? null : name;
    private static string Text(long id) => id.ToString(CultureInfo.InvariantCulture);
}
