using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: o que se percebeu de quem fez.</summary>
public enum PressLevel : byte { None = 0, Blur = 1, Suit = 2, Face = 3, Name = 4 }

/// <summary>Quem viu, e quanto.</summary>
public sealed record PressSeer(long Npc, PressLevel Level);

/// <summary>#1566: um acontecimento que pode virar matéria. O que aconteceu de verdade fica aqui; o que se publica sai do que disseram.</summary>
public sealed class PressLead
{
    public long Id { get; set; }
    public string Topic { get; set; } = "";
    public long Ms { get; set; }
    public Guid City { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public long Actor { get; set; } = -1;
    public long Victim { get; set; } = -1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Child { get; set; }

    /// <summary>O nome de quem sofreu não sai, por ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Nameless { get; set; }

    /// <summary>Mostrou um poder.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Power { get; set; }

    /// <summary>Estava mascarado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Masked { get; set; }

    /// <summary>A polícia, o hospital ou a cidade contam: não precisa de testemunha.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Official { get; set; }

    /// <summary>Quantos viram sem nome no mundo (os passageiros do avião), e como.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Crowd { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Dead { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Count { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Thing { get; set; }
    public List<PressSeer> Seers { get; set; } = [];
    public List<PressKnown> Known { get; set; } = [];
}

/// <summary>A pista na mesa de um jornal: quem foi atrás e o que lhe contaram.</summary>
public sealed class PressKnown
{
    public const int Heard = 0, Sent = 1, Reported = 2, Printed = 3;

    public string Outlet { get; set; } = "";
    public int Stage { get; set; }
    public long Reporter { get; set; } = -1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public PressLevel Level { get; set; }

    /// <summary>Esteve no lugar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool There { get; set; }

    /// <summary>Alguém aumentou a história, mentiu, não quis falar, ou disse saber quem é.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Wild { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Doubt { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Hushed { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Claimed { get; set; }

    /// <summary>Quem um jogador conduz procurou o jornal.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Tipped { get; set; }

    /// <summary>Quem sofreu quis falar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Spoke { get; set; }
}

/// <summary>#1566: uma matéria publicada, com tudo de que o texto precisa: o motor não guarda a frase.</summary>
public sealed class PressArticle
{
    public long Id { get; set; }
    public string Topic { get; set; } = "";
    public long Ms { get; set; }
    public Guid City { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public PressLevel Level { get; set; }

    /// <summary>Quem fez: só o motor lê (é a verdade, mesmo quando o texto diz «um vulto»).</summary>
    public long Actor { get; set; } = -1;
    public long Victim { get; set; } = -1;

    /// <summary>O nome publicado: o da máscara ou o da pessoa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Who { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Persona { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Whom { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Woman { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool WhomWoman { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Age { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Child { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool First { get; set; }

    /// <summary>Quantas pessoas com poderes já tinham estreado neste jornal antes desta.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Earlier { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Dead { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Count { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Thing { get; set; }
    public int Seers { get; set; }
    public int Score { get; set; }
    public long Reporter { get; set; } = -1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Byline { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool There { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Wild { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Doubt { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Hushed { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Claimed { get; set; }

    /// <summary>De qual dos modelos do assunto ela saiu; nunca o mesmo da última.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Way { get; set; }

    /// <summary>Onde foi: diante ou perto de que tipo de estabelecimento, na praça, ou numa rua sem nome (<see cref="PressPlaces"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Spot { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int SpotOf { get; set; }

    /// <summary>Este jornal contou outro caso assim, na mesma cidade, há poucas semanas.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Recent { get; set; }

    /// <summary>A matéria de que esta é continuação: quando saiu e o que se sabia.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Before { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BeforeMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public PressLevel BeforeLevel { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? BeforeTopic { get; set; }

    /// <summary>O fato que quem leu guarda; -1 = nada que se guarde.</summary>
    public long Fact { get; set; } = -1;
}

public sealed class PressEdition
{
    public int No { get; set; }
    public long Ms { get; set; }
    public List<PressArticle> Articles { get; set; } = [];
    public int Readers { get; set; }
}

/// <summary>O que um jornal já contou de uma pessoa.</summary>
public sealed class PressStory
{
    public long Actor { get; set; }
    public PressLevel Level { get; set; }
    public long Article { get; set; }
    public long Ms { get; set; }
    public PressLevel LastLevel { get; set; }
    public string Topic { get; set; } = "";
    public int Count { get; set; }

    /// <summary>De 0 a 100: o quanto os leitores já a conhecem.</summary>
    public int Fame { get; set; }

    /// <summary>O repórter que a acompanha.</summary>
    public long Reporter { get; set; } = -1;
}

/// <summary>A mesa de um jornal.</summary>
public sealed class PressDesk
{
    public string Outlet { get; set; } = "";
    public Guid City { get; set; }
    public int No { get; set; }
    public long Voice { get; set; } = -1;

    /// <summary>Quantas pessoas com poderes já estrearam nele: a décima estreia é menos novidade.</summary>
    public int Debuts { get; set; }
    public List<PressStory> Stories { get; set; } = [];
    public List<PressEdition> Editions { get; set; } = [];

    public PressStory? StoryOf(long actor)
    {
        if (actor >= 0) foreach (var story in Stories) if (story.Actor == actor) return story;
        return null;
    }
}

/// <summary>#1566: o que um repórter faz com um segredo que descobriu.</summary>
public sealed class PressDeal
{
    public const string Decide = "decide", Publish = "publish", Guard = "guard", Blackmail = "blackmail", Sale = "sale";

    public long Id { get; set; }
    public string Outlet { get; set; } = "";
    public long Reporter { get; set; }
    public long Actor { get; set; }
    public string Kind { get; set; } = Decide;
    public long Amount { get; set; }

    /// <summary>Até quando se responde; 0 = nada pendente.</summary>
    public long DueMs { get; set; }
    public int Paid { get; set; }

    /// <summary>Tudo o que já se pagou para calar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Sum { get; set; }
    public long Buyer { get; set; } = -1;
}

/// <summary>#1566: o que um jornal já apurou sobre quem é um mascarado. Só conta quem viu por si e sabe o nome; o resto é tempo de trabalho.</summary>
public sealed class PressProbe
{
    public string Outlet { get; set; } = "";
    public long Actor { get; set; }

    /// <summary>Quem disse o nome, tendo visto.</summary>
    public List<long> Sources { get; set; } = [];

    /// <summary>A quem já se perguntou: a resposta de cada um é uma só.</summary>
    public List<long> Asked { get; set; } = [];

    /// <summary>Os dias de apuração que renderam.</summary>
    public int Days { get; set; }
}

public sealed record PressBought(long Npc, string Outlet, int No);

/// <summary>#1566: a imprensa do mundo. Mutável: quem muda chama <c>WorldState.PressChanged</c>.</summary>
public sealed class PressLedger
{
    public const int MaxLeads = 200, MaxStories = 150, MaxDeals = 60;

    public long NextId { get; set; } = 1;
    public List<PressLead> Leads { get; set; } = [];
    public List<PressDesk> Desks { get; set; } = [];
    public List<PressDeal> Deals { get; set; } = [];

    /// <summary>Quando um nome secreto saiu pela última vez, por cidade a que a notícia chegou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SortedDictionary<string, long>? Scandals { get; set; }

    public List<PressProbe> Probes { get; set; } = [];

    /// <summary>Quando um assunto da pauta de rotina (o tempo, as vagas, as contas) saiu pela última vez, por cidade: o dia.</summary>
    public SortedDictionary<string, long> Agenda { get; set; } = new(StringComparer.Ordinal);

    public PressProbe? ProbeOf(string outlet, long actor)
    {
        foreach (var probe in Probes) if (probe.Actor == actor && probe.Outlet == outlet) return probe;
        return null;
    }

    /// <summary>As edições que o jogador já leu.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<PressBought>? Bought { get; set; }

    public PressDesk? DeskOf(string outlet)
    {
        foreach (var desk in Desks) if (desk.Outlet == outlet) return desk;
        return null;
    }

    /// <summary>Algum jornal já disse quem é: o segredo acabou.</summary>
    public bool Exposed(long actor)
    {
        foreach (var desk in Desks) if (desk.StoryOf(actor) is { LastLevel: PressLevel.Name }) return true;
        return false;
    }

    public PressLead? LeadOf(long id)
    {
        foreach (var lead in Leads) if (lead.Id == id) return lead;
        return null;
    }
}
