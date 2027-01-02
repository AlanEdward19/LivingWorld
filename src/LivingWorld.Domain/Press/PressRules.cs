using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Press;

/// <summary>As cores de uma página, em hexadecimal: fundo, letra e nome do jornal.</summary>
public sealed record PressPage(string Back, string Ink, string Name)
{
    internal bool Readable() => Light(Back) is { } back && Light(Ink) is { } ink && Light(Name) is { } name && Contrast(back, ink) >= 7 && Contrast(back, name) >= 4.5;

    private static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    private static double? Light(string hex)
    {
        if (hex is not { Length: 6 } || !int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)) return null;
        static double Part(int c) => c / 255.0 is var v && v <= 0.04045 ? v / 12.92 : DeterministicMath.Exp(2.4 * DeterministicMath.Log((v + 0.055) / 1.055));
        return 0.2126 * Part(rgb >> 16) + 0.7152 * Part((rgb >> 8) & 255) + 0.0722 * Part(rgb & 255);
    }
}

/// <summary>#1566: a cara de um jornal na tela. Só o cliente a usa; ausente = a página comum do meio.</summary>
public sealed record PressLook(PressPage Paper, PressPage Screen)
{
    public const string Thin = "thin", Thick = "thick", Double = "double";

    public bool Serif { get; init; }
    public bool Heavy { get; init; }

    /// <summary>O filete debaixo do nome.</summary>
    public string Rule { get; init; } = Thin;
    public string Motto { get; init; } = "";
    public string MottoEn { get; init; } = "";

    internal string? Problem() => !Paper.Readable() || !Screen.Readable() ? "cores em hexadecimal, com contraste de 7 na letra e de 4,5 no nome"
        : Rule is not (Thin or Thick or Double) ? "Rule é thin, thick ou double"
        : Motto == "" != (MottoEn == "") ? "o lema vem nas duas línguas" : null;
}

/// <summary>#1566: um jornal do cenário: onde sai, quem o faz, por onde se lê e a quantos chega.</summary>
public sealed record PressOutlet(string Id, string Name)
{
    public const string Newspaper = "newspaper", Crier = "crier", FolkStyle = "folk", Somber = "somber";
    public const string Paper = "paper", Tv = "tv", Computer = "computer", Phone = "phone", CrierChannel = "crier", Board = "board";

    /// <summary>De que jeito ele fala: os assuntos, os pesos e os modelos de texto do catálogo <c>press.json</c>.</summary>
    public string Style { get; init; } = Newspaper;

    /// <summary>A cidade dele; nulo = a da redação, ou a primeira do mundo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? City { get; init; }

    /// <summary>A carreira de quem trabalha nele. Nula com <see cref="Voice"/>: um morador o faz.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Career { get; init; }
    public bool Voice { get; init; }

    /// <summary>Quanto a cidade paga ao morador por edição.</summary>
    public int VoicePay { get; init; } = 2;

    public IReadOnlyList<string> Channels { get; init; } = [Paper];
    public int Hour { get; init; } = 6;

    /// <summary>Quantas matérias cabem, e quantas cada pessoa da redação dá conta de fazer por edição.</summary>
    public int Slots { get; init; } = 5;
    public double PerStaff { get; init; } = 1;
    public int Price { get; init; }

    /// <summary>A chance de um adulto da cidade ler a edição do dia, e a de quem mora noutra cidade.</summary>
    public double Readers { get; init; } = 0.5;
    public double AwayReaders { get; init; }

    /// <summary>De 0 (sério) a 1 (sensacionalista): o que pesa mais na capa.</summary>
    public double Sensation { get; init; } = 0.4;

    /// <summary>Só o povo escondido o faz e o lê; o que sai nele não chega a quem é de fora.</summary>
    public bool Folk { get; init; }

    /// <summary>Quanto paga, no máximo, por uma informação.</summary>
    public int TipPay { get; init; } = 20;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PressLook? Look { get; init; }
}

/// <summary>#1566: o que faz alguém falar, calar ou entregar. Cada peso multiplica um traço ou um sentimento de 0 a 1.</summary>
public sealed record PressVoices
{
    public double Bond { get; init; } = 2;
    public double Honest { get; init; } = 1;
    public double Grudge { get; init; } = 2.5;
    public double Envy { get; init; } = 0.8;
    public double Fear { get; init; } = 0.6;
    public double Need { get; init; } = 2.5;
    public double Show { get; init; } = 1;

    /// <summary>Quanto segura a língua o escândalo de um nome publicado há pouco na cidade (some em cerca de um ano).</summary>
    public double Scandal { get; init; } = 1;

    /// <summary>O que o repórter faz com um segredo: o quanto a ganância pesa e o que puxa para publicar.</summary>
    public double Greed { get; init; } = 6;
    public double Publish { get; init; } = 1.5;
}

/// <summary>#1566: a imprensa do mundo (bloco opcional <c>Press</c>; ausente = nada roda e o hash não muda).</summary>
public sealed record PressRules
{
    public bool Enabled { get; init; } = true;
    public IReadOnlyList<PressOutlet> Outlets { get; init; } = [];

    /// <summary>Quantas edições cada jornal guarda e por quantos dias uma pista ainda é notícia.</summary>
    public int Keep { get; init; } = 45;
    public int LeadDays { get; init; } = 4;

    /// <summary>A partir de que peso sai sem esperar o repórter ir lá, e de que peso quem lê guarda e sente.</summary>
    public int Urgent { get; init; } = 45;
    public int Memorable { get; init; } = 35;

    /// <summary>Até quantas células o repórter vai a pé.</summary>
    public int WalkCells { get; init; } = 400;

    /// <summary>Quantos dias bons de apuração, sem uma segunda fonte, levam ao nome de um mascarado o repórter que já tem um fio.</summary>
    public int ProbeDays { get; init; } = 120;

    /// <summary>Quantas vezes por ano, em média, um repórter que sabe de um segredo volta a cobrar de quem já pagou.</summary>
    public int BlackmailAgainDays { get; init; } = 30;
    public int AnswerDays { get; init; } = 2;

    public PressVoices Voices { get; init; } = new();

    /// <summary>Peso por assunto, por cima do catálogo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<string, int>? Weights { get; init; }

    public string? Problem()
    {
        if (Keep is < 1 or > 400) return "Press.Keep: de 1 a 400";
        if (LeadDays is < 1 or > 30) return "Press.LeadDays: de 1 a 30";
        if (WalkCells < 0 || AnswerDays < 1 || BlackmailAgainDays < 1 || ProbeDays < 1) return "Press: WalkCells não pode ser negativo; AnswerDays e BlackmailAgainDays começam em 1";
        if (Outlets.Select(o => o.Id).Distinct(StringComparer.Ordinal).Count() != Outlets.Count) return "Press.Outlets: Id repetido";
        foreach (var o in Outlets)
        {
            string at = $"Press.Outlets/{o.Id}";
            if (string.IsNullOrWhiteSpace(o.Id) || o.Id.Contains('|') || string.IsNullOrWhiteSpace(o.Name)) return $"{at}: precisa de Id e Name";
            if (o.Style is not (PressOutlet.Newspaper or PressOutlet.Somber or PressOutlet.Crier or PressOutlet.FolkStyle)) return $"{at}.Style: newspaper, somber, crier ou folk";
            if (o.Look?.Problem() is { } ugly) return $"{at}.Look: {ugly}";
            if (o.Career is null == !o.Voice) return $"{at}: Career (quem trabalha nele) ou Voice (um morador), um dos dois";
            if (o.Hour is < 1 or > 21) return $"{at}.Hour: de 1 a 21";
            if (o.Slots is < 1 or > 12 || o.PerStaff <= 0 || o.Price < 0 || o.VoicePay < 0 || o.TipPay < 0) return $"{at}: Slots de 1 a 12, PerStaff maior que zero, preços sem sinal";
            if (o.Readers is < 0 or > 1 || o.AwayReaders is < 0 or > 1 || o.Sensation is < 0 or > 1) return $"{at}: Readers, AwayReaders e Sensation vão de 0 a 1";
            if (o.Channels.Count == 0 || o.Channels.Any(c => c is not (PressOutlet.Paper or PressOutlet.Tv or PressOutlet.Computer or PressOutlet.Phone or PressOutlet.CrierChannel or PressOutlet.Board)))
                return $"{at}.Channels: paper, tv, computer, phone, crier ou board";
        }
        return null;
    }
}
