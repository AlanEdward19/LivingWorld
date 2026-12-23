using System.Text.Json;

namespace LivingWorld.Api.Creator;

/// <summary>#46: um modelo do criador (família, planta, poder ou tipo de prédio) guardado com um nome. <see cref="Block"/> é o texto do bloco do cenário,
/// como o criador o escreveu: guardado e devolvido sem mudar um byte, então usar o modelo dá o mesmo bloco de montar à mão.</summary>
public sealed record CreatorTemplate(Guid Id, string Kind, string Name, string Block, DateTimeOffset SavedAtUtc);

public enum TemplateOutcome { Saved, Duplicate, Full }

/// <summary>Os modelos salvos, um arquivo por modelo em <c>&lt;pasta dos mundos&gt;/templates</c> (como os mundos salvos, ADR-0035); sem pasta, só em memória.
/// Não são estado de mundo: nenhum mundo lê daqui, o criador copia o bloco para o cenário que envia.</summary>
public sealed class CreatorTemplateLibrary
{
    public const int MaxTemplates = 500;
    private readonly string? _directory;
    private readonly Dictionary<Guid, CreatorTemplate> _templates = [];
    private readonly object _gate = new();

    public CreatorTemplateLibrary(string? worldsDirectory)
    {
        if (worldsDirectory is null) return;
        _directory = Path.Combine(worldsDirectory, "templates");
        Directory.CreateDirectory(_directory);
        foreach (string file in Directory.EnumerateFiles(_directory, "*.json"))
        {
            if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var id)) continue;
            try
            {
                if (JsonSerializer.Deserialize<CreatorTemplate>(File.ReadAllText(file)) is { Kind: not null, Name: not null, Block: not null } known && known.Id == id)
                    _templates[id] = known;
            }
            catch (JsonException)
            {
                // arquivo estragado não derruba a API nem some do disco: só não entra na lista
            }
        }
    }

    public IReadOnlyList<CreatorTemplate> List(string? kind)
    {
        lock (_gate)
            return [.. _templates.Values.Where(t => kind is null || t.Kind == kind)
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Id)];
    }

    public (TemplateOutcome Outcome, CreatorTemplate? Template) Save(string kind, string name, string block)
    {
        lock (_gate)
        {
            if (_templates.Values.Any(t => t.Kind == kind && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))) return (TemplateOutcome.Duplicate, null);
            if (_templates.Count >= MaxTemplates) return (TemplateOutcome.Full, null);
            var template = new CreatorTemplate(Guid.NewGuid(), kind, name, block, DateTimeOffset.UtcNow);
            if (PathOf(template.Id) is { } path)
            {
                File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(template));
                File.Move(path + ".tmp", path, overwrite: true);
            }

            _templates[template.Id] = template;
            return (TemplateOutcome.Saved, template);
        }
    }

    public bool Delete(Guid id)
    {
        lock (_gate)
        {
            if (!_templates.ContainsKey(id)) return false;
            if (PathOf(id) is { } path) File.Delete(path);
            return _templates.Remove(id);
        }
    }

    private string? PathOf(Guid id) => _directory is null ? null : Path.Combine(_directory, $"{id:D}.json");
}
