using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Packs;

namespace LivingWorld.Api.Packs;

/// <summary>Um pacote que o servidor encontrou: ou serve (<see cref="Pack"/>), ou diz por que não (<see cref="Error"/>).</summary>
public sealed record PackEntry(string Id, bool BuiltIn, WorldPack? Pack, string? Error);

/// <summary>Os pacotes à mão (#106, ADR-0070): os que vêm no jogo (<c>scenarios/packs/*/pack.json</c>, embutidos como os períodos) e os da pasta do
/// jogador (uma subpasta por pacote). A pasta é lida a cada pedido, então um pacote novo aparece sem reiniciar. O pedido escolhe por id nesta
/// lista: nenhum caminho vem de fora. Arquivo ruim não derruba a lista: entra com o erro.</summary>
public sealed class PackLibrary(string? userDirectory)
{
    private const string ResourcePrefix = "pack/";
    private const int MaxFolders = 500;

    private static readonly Lazy<IReadOnlyList<PackEntry>> BuiltIn = new(() =>
    {
        var assembly = typeof(PackLibrary).Assembly;
        return assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(name =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
                return Read(name[ResourcePrefix.Length..].Split('/', '\\')[0], reader.ReadToEnd(), builtIn: true);
            })
            .ToList();
    });

    /// <summary>Os do jogo primeiro, depois os da pasta em ordem de nome. O id do jogo não pode ser tomado por um da pasta.</summary>
    public IReadOnlyList<PackEntry> All()
    {
        var entries = new List<PackEntry>(BuiltIn.Value);
        if (userDirectory is null || !Directory.Exists(userDirectory)) return entries;
        foreach (var folder in Directory.EnumerateDirectories(userDirectory).Order(StringComparer.Ordinal).Take(MaxFolders))
        {
            string file = Path.Combine(folder, "pack.json"), name = Path.GetFileName(folder);
            if (!File.Exists(file)) continue;
            var entry = ReadFile(file, name);
            entries.Add(entries.Any(e => e.Id == entry.Id)
                ? new PackEntry(name, false, null, $"pacote '{name}': id: '{entry.Id}' já é de outro pacote")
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
            if (known.FirstOrDefault(e => e.Id == id) is not { } entry)
                return Result<IReadOnlyList<WorldPack>>.Fail($"pacote '{id}': não encontrado neste servidor (veja GET /packs)");
            if (entry.Pack is null) return Result<IReadOnlyList<WorldPack>>.Fail(entry.Error!);
            chosen.Add(entry.Pack);
        }
        return Result<IReadOnlyList<WorldPack>>.Ok(chosen);
    }

    /// <summary>O cenário do pedido com os pacotes dele. Sem pacote, o texto do pedido sem tocar.</summary>
    public Result<PackedScenario> Apply(string scenarioJson, IReadOnlyList<string>? packIds)
    {
        var packs = Resolve(packIds);
        return packs.IsSuccess ? WorldPackMerger.Apply(scenarioJson, packs.Value!) : Result<PackedScenario>.Fail(packs.Error!);
    }

    private static PackEntry ReadFile(string file, string folder)
    {
        try
        {
            if (new FileInfo(file).Length > WorldPack.MaxBytes)
                return new PackEntry(folder, false, null, $"pacote '{folder}': arquivo acima do limite de {WorldPack.MaxBytes / 1024} KiB");
            return Read(folder, File.ReadAllText(file), builtIn: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new PackEntry(folder, false, null, $"pacote '{folder}': não consegui ler o arquivo");
        }
    }

    private static PackEntry Read(string folder, string json, bool builtIn)
    {
        var parsed = WorldPack.Parse(json, label: folder);
        return parsed.IsSuccess ? new PackEntry(parsed.Value!.Id, builtIn, parsed.Value, null) : new PackEntry(folder, builtIn, null, parsed.Error);
    }
}
