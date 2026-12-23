using System.Text.Json;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Simulation.Multiverse;

namespace LivingWorld.Api.Multiverse;

/// <summary>Os registros de universos em disco, um <c>{raiz}.multiverse.json</c> ao lado dos saves (só memória sem pasta). É metadado
/// de hospedagem: perder o arquivo não perde mundo nenhum, e o serviço refaz as fichas a partir dos saves.</summary>
public sealed class MultiverseStore
{
    private const string Suffix = ".multiverse.json";
    private readonly string? _directory;
    private readonly Dictionary<Guid, MultiverseRegistry> _byRoot = [];

    public MultiverseStore(string? directory)
    {
        _directory = directory;
        if (directory is null || !Directory.Exists(directory)) return;
        foreach (string file in Directory.EnumerateFiles(directory, "*" + Suffix))
            if (JsonSerializer.Deserialize<MultiverseRegistry>(File.ReadAllText(file)) is { } registry) _byRoot[registry.RootId] = registry;
    }

    public MultiverseRegistry? Of(Guid universeId) => _byRoot.Values.FirstOrDefault(r => r.Find(universeId) is not null);

    public MultiverseRegistry Create(Guid rootId) => _byRoot[rootId] = new MultiverseRegistry(rootId, rootId);

    public void Save(MultiverseRegistry registry)
    {
        if (_directory is null) return;
        string path = Path.Combine(_directory, $"{registry.RootId:D}{Suffix}");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(registry));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>Um mundo apagado pelo menu some do registro; apagada a raiz, some o registro inteiro.</summary>
    public void Drop(MultiverseRegistry registry)
    {
        _byRoot.Remove(registry.RootId);
        if (_directory is not null) File.Delete(Path.Combine(_directory, $"{registry.RootId:D}{Suffix}"));
    }

    public static string KindOf(UniverseRecord record) => record.Kind == UniverseKind.Branch ? "branch" : "foreign";
}
