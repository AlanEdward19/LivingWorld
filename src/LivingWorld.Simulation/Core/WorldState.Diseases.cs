using System.Text.Json.Serialization;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — as doenças que nasceram no mundo (#166): mutação, salto de bicho ou intervenção. As do cenário continuam em
// DiseaseRules; quem procura uma doença pelo id usa FindDisease, que olha as duas listas.
public sealed partial class WorldState
{
    private DiseaseLedger? _diseases;

    /// <summary>Livro das doenças do mundo. Nulo enquanto nenhuma nasceu: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DiseaseLedger? Diseases => _diseases;

    public void RestoreDiseases(DiseaseLedger? ledger)
    {
        _diseases = ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(Diseases));
    }

    /// <summary>As regras que valem agora: as do cenário ou, num mundo sem doença onde alguém soltou uma, a convivência da vila.</summary>
    internal DiseaseRules DiseaseRulesNow =>
        DiseaseRules.Enabled ? DiseaseRules : _diseases is null ? DiseaseRules : DiseasePresets.OnlyIntroduced;

    /// <summary>Perfil da doença pelo id: do cenário ou nascida no mundo e ainda viva.</summary>
    public DiseaseProfile? FindDisease(int id) => DiseaseRules.Find(id) ?? FindStrain(id)?.Profile;

    public DiseaseStrain? FindStrain(int id)
    {
        if (_diseases is null) return null;
        foreach (var strain in _diseases.Living)
            if (strain.Id == id) return strain;
        return null;
    }

    /// <summary>Nome da doença, viva ou extinta, para história e relatório; sem nome, o id.</summary>
    public string DiseaseName(int id)
    {
        string? name = FindDisease(id)?.Name;
        if (string.IsNullOrEmpty(name) && _diseases is not null)
            foreach (var gone in _diseases.Extinct)
                if (gone.Id == id) name = gone.Name;
        if (string.IsNullOrEmpty(name) && _diseases?.Forgotten is not null) name = DiseaseNameInHistory(id);
        return string.IsNullOrEmpty(name) ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : name;
    }

    // a extinta que saiu do livro: o nome ficou no fato de quando o povo a reconheceu
    private string? DiseaseNameInHistory(int id)
    {
        foreach (var (known, name) in DiseasesInHistory())
            if (known == id) return name;
        return null;
    }

    /// <summary>A crônica já conta uma doença com esse nome, mesmo que o livro a tenha esquecido.</summary>
    internal bool IsDiseaseNameInHistory(string name)
    {
        if (_diseases?.Forgotten is null) return false; // nada saiu do livro: ele basta
        foreach (var known in DiseasesInHistory())
            if (known.Name == name) return true;
        return false;
    }

    private IEnumerable<(int Id, string Name)> DiseasesInHistory()
    {
        foreach (var fact in Facts)
            if (fact.Kind is WorldEventKind.DiseaseEmerged or WorldEventKind.DiseaseExtinct && fact.Payload.Split('|') is [var disease, var name, ..]
                && int.TryParse(disease, System.Globalization.CultureInfo.InvariantCulture, out int known)) yield return (known, name);
    }

    /// <summary>Família e posição de reconhecimento da doença, viva ou extinta; a do cenário é a raiz da própria família.</summary>
    internal (int Root, double Antigen) DiseaseFamily(int id)
    {
        if (_diseases is not null)
        {
            foreach (var strain in _diseases.Living)
                if (strain.Id == id) return (strain.RootId, strain.Antigen);
            foreach (var gone in _diseases.Extinct)
                if (gone.Id == id) return (gone.RootId, gone.Antigen);
        }

        return (id, 0);
    }

    /// <summary>O id da próxima doença que nascer (depois dos ids do cenário).</summary>
    internal int NextDiseaseId
    {
        get
        {
            if (_diseases is not null) return _diseases.NextId;
            int max = 0;
            foreach (var profile in DiseaseRules.Diseases) max = Math.Max(max, profile.Id);
            return max + 1;
        }
    }

    internal void AddStrain(DiseaseStrain strain)
    {
        var book = _diseases ?? new DiseaseLedger(strain.Id, 0, [], []);
        RestoreDiseases(book with { NextId = Math.Max(book.NextId, strain.Id + 1), Living = [.. book.Living, strain] });
    }

    internal void ReplaceStrain(DiseaseStrain strain)
    {
        if (_diseases is null) return;
        var living = _diseases.Living.ToArray();
        for (int i = 0; i < living.Length; i++)
            if (living[i].Id == strain.Id) living[i] = strain;
        RestoreDiseases(_diseases with { Living = living });
    }

    internal int NextDiseaseIntervention()
    {
        var book = _diseases ?? new DiseaseLedger(NextDiseaseId, 0, [], []);
        RestoreDiseases(book with { Interventions = book.Interventions + 1 });
        return book.Interventions;
    }

    /// <summary>A casa de quem está de quarentena por medo da doença (#166).</summary>
    public bool IsHouseClosed(HouseholdId? household)
    {
        if (household is not { } id || _infections.Count == 0) return false;
        RefreshSickIndex();
        return _closedHouses.Length > 0 && Array.BinarySearch(_closedHouses, id.Value) >= 0;
    }
}
