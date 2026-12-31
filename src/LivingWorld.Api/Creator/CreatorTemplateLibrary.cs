using System.Text.Json;
using System.Text.Json.Serialization;

namespace LivingWorld.Api.Creator;

/// <summary>#46: um modelo do criador (família, planta, poder ou tipo de prédio) guardado com um nome. <see cref="Block"/> é o texto do bloco do cenário,
/// como o criador o escreveu: guardado e devolvido sem mudar um byte, então usar o modelo dá o mesmo bloco de montar à mão. <see cref="Error"/>: por que o
/// arquivo não serve (aparece na lista com o aviso, só para apagar); <see cref="Kind"/> vazio = nem o tipo deu para ler, e ele aparece em todas as listas.</summary>
public sealed record CreatorTemplate(
    Guid Id, string Kind, string Name, string Block, DateTimeOffset SavedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error = null);

public enum TemplateOutcome { Saved, Duplicate, Full, Failed, Missing }

/// <summary>Os modelos salvos, um arquivo por modelo em <c>&lt;pasta dos mundos&gt;/templates</c> (como os mundos salvos, ADR-0035); sem pasta, só em memória.
/// Não são estado de mundo: nenhum mundo lê daqui, o criador copia o bloco para o cenário que envia.</summary>
public sealed class CreatorTemplateLibrary
{
    public const int MaxTemplates = 500;

    /// <summary>O maior arquivo que se lê: o maior bloco com toda letra escapada (<c>\uXXXX</c>) e folga para o resto.</summary>
    public const long MaxFileLength = CreatorBlocks.MaxBlockLength * 6L + 4096;
    private readonly string? _directory;
    private readonly Dictionary<Guid, CreatorTemplate> _templates = [];
    private readonly object _gate = new();

    public CreatorTemplateLibrary(string? worldsDirectory)
    {
        if (worldsDirectory is null) return;
        _directory = Path.Combine(worldsDirectory, "templates");
        try
        {
            Directory.CreateDirectory(_directory);
            foreach (string file in Directory.EnumerateFiles(_directory, "*.json"))
                if (Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var id)) _templates[id] = Read(file, id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // sem a pasta, a API sobe do mesmo jeito: a lista fica com o que deu para ler, e guardar diz que não conseguiu
        }
    }

    /// <summary>Um arquivo da pasta, conferido como ao guardar. O estragado não some nem derruba a API: volta com o motivo, para a pessoa apagar.</summary>
    private static CreatorTemplate Read(string file, Guid id)
    {
        CreatorTemplate Broken(string why, string kind = "", string? name = null) =>
            new(id, kind, string.IsNullOrWhiteSpace(name) ? $"Modelo estragado {id.ToString()[..8]}" : name, "", default, why);
        try
        {
            if (new FileInfo(file).Length > MaxFileLength) return Broken("o arquivo é grande demais para ser um modelo");
            if (JsonSerializer.Deserialize<CreatorTemplate>(File.ReadAllText(file)) is not { Kind: not null, Name: not null, Block: not null } known || known.Id != id)
                return Broken("o arquivo não é um modelo");
            if (!CreatorBlocks.Kinds.Contains(known.Kind)) return Broken("o arquivo não diz de que tipo é o modelo", name: known.Name);
            return CreatorBlocks.ErrorOf(known.Kind, known.Block) is { } error ? Broken(error, known.Kind, known.Name) : known with { Error = null };
        }
        catch (JsonException) { return Broken("o arquivo está estragado"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Broken("não deu para ler o arquivo"); }
    }

    public IReadOnlyList<CreatorTemplate> List(string? kind)
    {
        lock (_gate)
            return [.. _templates.Values.Where(t => kind is null || t.Kind == kind || t.Kind.Length == 0)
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
                try
                {
                    File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(template));
                    File.Move(path + ".tmp", path, overwrite: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (TemplateOutcome.Failed, null); }
            }

            _templates[template.Id] = template;
            return (TemplateOutcome.Saved, template);
        }
    }

    public TemplateOutcome Delete(Guid id)
    {
        lock (_gate)
        {
            if (!_templates.ContainsKey(id)) return TemplateOutcome.Missing;
            try { if (PathOf(id) is { } path) File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return TemplateOutcome.Failed; }
            _templates.Remove(id);
            return TemplateOutcome.Saved;
        }
    }

    private string? PathOf(Guid id) => _directory is null ? null : Path.Combine(_directory, $"{id:D}.json");
}
