using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Packs;

namespace LivingWorld.Api.Packs;

/// <summary>Um pacote que o servidor encontrou: ou serve (<see cref="Pack"/>), ou diz por que não (<see cref="Error"/>).</summary>
public sealed record PackEntry(string Id, bool BuiltIn, WorldPack? Pack, string? Error);

/// <summary>#812: um pacote que o período já traz ligado.</summary>
public sealed record PeriodPack(string Id, string Name);

/// <summary>Os pacotes à mão (#106, ADR-0070): os que vêm no jogo (<c>scenarios/packs/*/pack.json</c>, embutidos como os períodos) e os da pasta do
/// jogador (uma subpasta por pacote). A pasta é lida a cada pedido, então um pacote novo aparece sem reiniciar. O pedido escolhe por id nesta
/// lista: nenhum caminho vem de fora. A pasta é entrada não confiável: sem link (nada fora dela é lido), com limite de tamanho e de quantidade, e
/// arquivo ruim não derruba a lista: entra com o erro.</summary>
public sealed class PackLibrary(string? userDirectory)
{
    private const string ResourcePrefix = "pack/";
    private const string FolderMark = "pasta:"; // ":" não cabe num id de pacote
    public const int MaxFolders = 100;

    /// <summary>Onde fica, com a pilha, o que vira recusa para o jogador mas pode ser defeito do motor.</summary>
    public ILogger? Log { get; set; }

    private void Report(string doing, Exception error) => Log?.LogWarning(error, "Pacote recusado por exceção: {Doing}", doing);

    private static readonly Lazy<IReadOnlyList<PackEntry>> BuiltIn = new(() =>
    {
        var assembly = typeof(PackLibrary).Assembly;
        return Shipped(assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)).Select(name =>
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            return (name[ResourcePrefix.Length..], reader.ReadToEnd());
        }));
    });

    /// <summary>Os pacotes do jogo em ordem de id. Pelo nome do recurso a ordem mudaria com a máquina que compilou: <c>a</c> e <c>a2</c> trocam de lugar com <c>\</c> e <c>/</c>.</summary>
    public static IReadOnlyList<PackEntry> Shipped(IEnumerable<(string Path, string Json)> files) =>
        [.. files.Select(f => Read(f.Path.Split('/', '\\')[0], f.Json, builtIn: true)).OrderBy(e => e.Id, StringComparer.Ordinal)];

    /// <summary>Os do jogo primeiro, depois os da pasta em ordem de nome. O id do jogo não pode ser tomado por um da pasta.</summary>
    public IReadOnlyList<PackEntry> All()
    {
        var entries = new List<PackEntry>(BuiltIn.Value);
        if (userDirectory is null || !Directory.Exists(userDirectory)) return entries;
        List<DirectoryInfo> folders;
        try
        {
            folders = [.. new DirectoryInfo(userDirectory).EnumerateDirectories().OrderBy(d => d.Name, StringComparer.Ordinal)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [.. entries, new PackEntry(FolderMark + "packs", false, null, "não consegui ler a pasta de pacotes")];
        }

        if (folders.Count > MaxFolders)
            entries.Add(new PackEntry(FolderMark + "packs", false, null, $"a pasta de pacotes tem {folders.Count} subpastas; só as {MaxFolders} primeiras são lidas"));
        foreach (var folder in folders.Take(MaxFolders))
        {
            string name = folder.Name;
            if (ReadFile(folder, name) is not { } entry) continue;
            entries.Add(entries.FirstOrDefault(e => e.Id == entry.Id) is { } taken
                ? Broken(name, $"id: '{entry.Id}' já é de outro pacote{(taken.BuiltIn ? " (o do jogo); troque o id da sua cópia" : "")}")
                : entry);
        }
        return entries;
    }

    /// <summary>Os pacotes do pedido, na ordem do pedido. O primeiro que falta ou não serve recusa o pedido inteiro.</summary>
    public Result<IReadOnlyList<WorldPack>> Resolve(IReadOnlyList<string>? ids)
    {
        if (ids is not { Count: > 0 }) return Result<IReadOnlyList<WorldPack>>.Ok([]);
        var known = All();
        var chosen = new List<WorldPack>(ids.Count);
        foreach (var id in ids)
        {
            var entry = known.FirstOrDefault(e => e.Id == id) ?? known.FirstOrDefault(e => e.Id == FolderMark + id); // o que está quebrado diz por quê
            if (entry is null)
                return Result<IReadOnlyList<WorldPack>>.Fail(WorldPack.Error(id, "não encontrado neste servidor (veja GET /packs)"));
            if (entry.Pack is null) return Result<IReadOnlyList<WorldPack>>.Fail(entry.Error!);
            chosen.Add(entry.Pack);
        }
        return Result<IReadOnlyList<WorldPack>>.Ok(chosen);
    }

    /// <summary>Roda <paramref name="load"/> (criar o mundo, desenhar a planta) sobre o cenário já com os pacotes. O que o motor recusar ou lançar com um pacote no meio vira a recusa
    /// do pedido, com o nome do pacote; sem pacote, tudo segue como sempre foi.</summary>
    public Result<T> Guard<T>(PackedScenario scenario, Func<Result<T>> load)
    {
        if (scenario.Packs.Count == 0) return load();
        string? error;
        try
        {
            var loaded = load();
            if (loaded.IsSuccess) return loaded;
            error = loaded.Error;
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
        {
            Report($"mundo com os pacotes {string.Join(", ", scenario.Packs.Select(p => p.Id))}", e);
            error = e.Message;
        }

        return Result<T>.Fail(WorldPack.Error(string.Join(", ", scenario.Packs.Select(p => p.Id)), $"o mundo não abre com ele: {error}"));
    }

    /// <summary>O cenário do pedido com os pacotes dele. <paramref name="packIds"/> nulo: os que o próprio cenário pede em <c>Packs</c> (#812); lista, mesmo vazia: a escolha do
    /// jogador vale no lugar. Sem pacote nem o campo, o texto do pedido sem tocar.</summary>
    public Result<PackedScenario> Apply(string scenarioJson, IReadOnlyList<string>? packIds, CancellationToken cancel = default)
    {
        var asked = PeriodPacks.Split(scenarioJson);
        if (!asked.IsSuccess) return Result<PackedScenario>.Fail(asked.Error!);
        var packs = Resolve(packIds ?? asked.Value.Ids);
        return packs.IsSuccess ? WorldPackMerger.Apply(asked.Value.Json, packs.Value!, cancel: cancel, report: Report) : Result<PackedScenario>.Fail(packs.Error!);
    }

    /// <summary>O pacote vem no jogo, e não da pasta do jogador?</summary>
    internal bool IsBuiltIn(WorldPack pack) => BuiltIn.Value.Any(e => ReferenceEquals(e.Pack, pack));

    /// <summary>#812: o período como o mundo dele abre: com os pacotes que ele pede. É por aqui que o catálogo e os nomes das telas o leem.</summary>
    public Result<string> Open(string payloadJson)
    {
        var packed = Apply(payloadJson, null);
        return packed.IsSuccess ? Result<string>.Ok(packed.Value!.Json) : Result<string>.Fail(packed.Error!);
    }

    /// <summary>O que o cartão mostra: os pacotes que o período pede, com o nome da tela (o id, se o pacote falta), e o período somado a eles. Nulo se ele não pede nenhum.
    /// A soma não é conferida aqui (o título do jogo espera a lista de períodos); quem confere é a prévia e a criação. Se não se somam, vai o período sem eles.
    /// <paramref name="known"/>: a estante já lida, para a lista de períodos não reler a pasta a cada um.</summary>
    public (IReadOnlyList<PeriodPack> Packs, string Json)? CardOf(string payloadJson, Lazy<IReadOnlyList<PackEntry>>? known = null)
    {
        if (PeriodPacks.Split(payloadJson) is not { IsSuccess: true, Value: { Ids: { Count: > 0 } ids } split }) return null;
        var found = (known?.Value ?? All()).Where(e => e.Pack is not null).DistinctBy(e => e.Id).ToDictionary(e => e.Id, e => e.Pack!);
        string? sum = ids.All(found.ContainsKey) ? WorldPackMerger.Sum(split.Json, [.. ids.Select(id => found[id])]) : null;
        return ([.. ids.Select(id => new PeriodPack(id, found.GetValueOrDefault(id)?.Name ?? id))], sum ?? payloadJson);
    }

    /// <summary>Nulo: a subpasta não tem <c>pack.json</c>. Um link é recusado sem ser seguido, e a leitura para no limite mesmo que o arquivo cresça no meio.</summary>
    private static PackEntry? ReadFile(DirectoryInfo folder, string name)
    {
        try
        {
            var file = new FileInfo(Path.Combine(folder.FullName, "pack.json"));
            if (folder.LinkTarget is not null || file.LinkTarget is not null) return Broken(name, "é um link; copie a pasta do pacote para cá");
            if (!file.Exists) return null;
            using var stream = file.OpenRead();
            var bytes = new byte[WorldPack.MaxBytes + 1];
            int read = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            if (read > WorldPack.MaxBytes) return Broken(name, $"arquivo acima do limite de {WorldPack.MaxBytes / 1024} KiB");
            using var text = new StreamReader(new MemoryStream(bytes, 0, read));
            return Read(name, text.ReadToEnd(), builtIn: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Broken(name, "não consegui ler o arquivo");
        }
    }

    /// <summary>O aviso de uma pasta que não serve. O id dele não é o de pacote nenhum: a pasta pode ter o nome de um que vale (a cópia do exemplo do jogo).</summary>
    private static PackEntry Broken(string folder, string error) => new(FolderMark + folder, false, null, WorldPack.Error(folder, error));

    private static PackEntry Read(string folder, string json, bool builtIn)
    {
        var parsed = WorldPack.Parse(json, label: folder);
        return parsed.IsSuccess ? new PackEntry(parsed.Value!.Id, builtIn, parsed.Value, null) : new PackEntry(FolderMark + folder, builtIn, null, parsed.Error);
    }
}
