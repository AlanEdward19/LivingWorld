using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Objects;

/// <summary>#321: uma doença em curso no corpo de alguém: o perfil, quando pegou, quando o sintoma começa e quando sara (o fim do episódio de sintomas), por onde pegou (<c>Via</c>: <c>ambient</c>,
/// <c>home</c>, <c>talk</c>, <c>visit</c>, <c>work</c>, <c>shop</c>) e de quem (<c>Source</c>, nulo do ambiente), quem cuida (<c>Carer</c>, nulo sem ninguém), o remédio tomado, a consulta e o atestado.</summary>
public sealed class IllnessCase
{
    public long Npc { get; set; }
    public string Profile { get; set; } = "";
    public long InfectedMs { get; set; }
    public long OnsetMs { get; set; }
    public long EndMs { get; set; }
    public string Via { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Source { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Carer { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Told { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Doses { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LastDoseMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long DoctorMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long NoteUntilMs { get; set; }

    /// <summary>#305: quando um dom aliviou esta doença (uma vez por doença) e a última vez que a pessoa saiu atrás de quem o tem.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long EasedMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long SoughtMs { get; set; }
}

/// <summary>#321: a imunidade que a doença deixou (até <c>UntilMs</c>).</summary>
public sealed class IllnessImmunity
{
    public long Npc { get; set; }
    public string Profile { get; set; } = "";
    public long UntilMs { get; set; }
}

/// <summary>#321: uma ida de quem ninguém conduz por causa da doença: comprar o remédio na loja (<c>medicine</c>, <c>Place</c> é a loja) ou a consulta (<c>doctor</c>). O corpo sai de casa
/// (fora do mapa, como o turno), faz o que foi fazer em <c>AtMs</c> e volta em <c>BackMs</c>. <c>For</c>: o doente (o próprio, ou o cônjuge de quem cuida).</summary>
public sealed class IllnessErrand
{
    public long Npc { get; set; }
    public long For { get; set; }
    public string Kind { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Place { get; set; }
    public long AtMs { get; set; }
    public long BackMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Done { get; set; }
}

/// <summary>#321: as doenças do sandbox no mundo: casos em curso (por pessoa), imunidades, idas por causa da doença e a conta (quantos pegaram, por onde, remédios, consultas).
/// Nulo no mundo sem o bloco <c>Illness</c> ou enquanto ninguém adoeceu: fora do snapshot e do hash.</summary>
public sealed class IllnessLedger
{
    public List<IllnessCase> Cases { get; set; } = [];
    public List<IllnessImmunity> Immune { get; set; } = [];
    public List<IllnessErrand> Errands { get; set; } = [];

    /// <summary>A conta desde o começo: casos por perfil e via (<c>perfil|via</c>), doses tomadas, remédios comprados (unidades e moedas), consultas e moedas da consulta.</summary>
    public SortedDictionary<string, long> Tally { get; set; } = new(StringComparer.Ordinal);

    public IllnessCase? CaseOf(long npc)
    {
        for (int i = 0; i < Cases.Count; i++)
            if (Cases[i].Npc == npc) return Cases[i];
        return null;
    }

    public IllnessErrand? ErrandOf(long npc)
    {
        for (int i = 0; i < Errands.Count; i++)
            if (Errands[i].Npc == npc) return Errands[i];
        return null;
    }

    public bool IsImmune(long npc, string profile, long nowMs)
    {
        for (int i = 0; i < Immune.Count; i++)
            if (Immune[i].Npc == npc && Immune[i].Profile == profile && Immune[i].UntilMs > nowMs) return true;
        return false;
    }

    internal void Count(string key, long by = 1) => Tally[key] = Tally.GetValueOrDefault(key) + by;

    internal void AddCase(IllnessCase c)
    {
        int at = Cases.FindIndex(x => x.Npc > c.Npc);
        if (at < 0) Cases.Add(c);
        else Cases.Insert(at, c);
    }

    [JsonIgnore] public bool IsEmpty => Cases.Count == 0 && Immune.Count == 0 && Errands.Count == 0 && Tally.Count == 0;
}
