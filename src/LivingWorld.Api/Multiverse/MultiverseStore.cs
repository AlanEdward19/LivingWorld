using System.Text.Json;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Simulation.Multiverse;

namespace LivingWorld.Api.Multiverse;

/// <summary>Os registros de universos em disco, um <c>{raiz}.multiverse.json</c> ao lado dos saves (só memória sem pasta). É metadado
/// de hospedagem: perder o arquivo não perde mundo nenhum, e o serviço refaz as fichas a partir dos saves (um arquivo ilegível é posto de lado,
/// com <c>.corrupt</c> no nome, e conta como perdido).</summary>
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
        {
            try
            {
                if (JsonSerializer.Deserialize<MultiverseRegistry>(File.ReadAllText(file)) is not { } registry) continue;
                foreach (var line in registry.Universes) registry.Rename(line.Id, LineNames.Modern(line.Name));
                _byRoot[registry.RootId] = registry;
            }
            catch (JsonException) { File.Move(file, file + ".corrupt", overwrite: true); }
        }
    }

    public MultiverseRegistry? Of(Guid universeId) => _byRoot.Values.FirstOrDefault(r => r.Find(universeId) is not null);

    public MultiverseRegistry Create(Guid rootId, long nextFork, long nextEvent) =>
        _byRoot[rootId] = new MultiverseRegistry(rootId, rootId, nextFork: nextFork, nextEvent: nextEvent);

    public void Save(MultiverseRegistry registry)
    {
        if (_directory is null) return;
        string path = Path.Combine(_directory, $"{registry.RootId:D}{Suffix}");
        File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(registry));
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
