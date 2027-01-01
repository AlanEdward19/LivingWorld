using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Multiverse;

/// <summary>O que o guardião é (#1174).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuardianForm>))]
public enum GuardianForm { Organization, Team, Entity, Deity, Loner }

/// <summary>Os degraus da resposta, do mais leve ao mais grave.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuardianStep>))]
public enum GuardianStep { Observe, Warn, Follow, Intercept, Charge, Capture, Undo, Erase }

/// <summary>O que ele quer, e por isso até que degrau vai: convencer (cobrar), manter a ordem (capturar), consertar (desfazer), limpar (apagar).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuardianGoal>))]
public enum GuardianGoal { Persuade, Order, Mend, Cleanse }

/// <summary>Por onde se escapa dele: a conversa, a assinatura escondida (#1172) ou a demora.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuardianWeakness>))]
public enum GuardianWeakness { Talk, Veil, Slow }

/// <summary>O que responde quem foi alcançado: devolver o que trouxe, consertar (não mexer mais), servir ao lado dos agentes, ir embora ou recusar.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuardianAnswer>))]
public enum GuardianAnswer { Return, Mend, Serve, Leave, Refuse }

/// <summary>A faixa em que um traço é sorteado.</summary>
public sealed record GuardianSpan(double Min, double Max)
{
    internal string? Validate(string at, double from, double to) =>
        !(Min >= from && Min <= to) ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{at}.Min: de {from} a {to}")
        : !(Max >= Min && Max <= to) ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{at}.Max: de Min a {to}") : null;
}

/// <summary>Um guardião possível; o jogo sorteia um e, dele, os traços.</summary>
public sealed record GuardianModel
{
    public required string Id { get; init; }
    public GuardianForm Form { get; init; }
    public double Weight { get; init; } = 1;
    public IReadOnlyList<string> Names { get; init; } = [];
    public IReadOnlyList<GuardianGoal> Goals { get; init; } = [GuardianGoal.Order];

    /// <summary>De 0 (paciente) a 1 (implacável): encurta os prazos.</summary>
    public GuardianSpan Strictness { get; init; } = new(0.3, 0.7);

    /// <summary>Quanto o sinal parece maior para ele (como <see cref="AlterationPerceiver.Strength"/>).</summary>
    public GuardianSpan Sense { get; init; } = new(1, 1.5);

    /// <summary>Quantos agentes tem para um caso.</summary>
    public GuardianSpan Agents { get; init; } = new(1, 3);

    /// <summary>Os agentes leem a assinatura de quem não é daqui; podem achar o estranho errado.</summary>
    public bool ReadsSignature { get; init; }

    /// <summary>O que ele não faz.</summary>
    public IReadOnlyList<GuardianStep> Never { get; init; } = [];
    public IReadOnlyList<GuardianWeakness> Weaknesses { get; init; } = [GuardianWeakness.Talk];

    /// <summary>Os acordos que aceita; vazio = nenhum.</summary>
    public IReadOnlyList<GuardianAnswer> Deals { get; init; } = [GuardianAnswer.Return, GuardianAnswer.Mend, GuardianAnswer.Serve, GuardianAnswer.Leave];

    /// <summary>O que o agente diz ao avisar; de quem nunca avisa (<see cref="Never"/> com o aviso), o que a pessoa pressente.</summary>
    public string Says { get; init; } = "";

    public string? Validate(string at)
    {
        if (string.IsNullOrWhiteSpace(Id)) return $"{at}.Id: texto";
        if (!Enum.IsDefined(Form)) return $"{at}.Form: forma desconhecida";
        if (!(Weight is > 0 and <= 1000)) return $"{at}.Weight: maior que 0, até 1000";
        if (Names is not { Count: > 0 } || Names.Any(string.IsNullOrWhiteSpace)) return $"{at}.Names: ao menos um nome";
        if (Goals is not { Count: > 0 } || !Goals.All(Enum.IsDefined)) return $"{at}.Goals: ao menos um objetivo conhecido";
        if (Strictness is null || Sense is null || Agents is null) return $"{at}: Strictness, Sense e Agents são faixas";
        if ((Strictness.Validate($"{at}.Strictness", 0, 1) ?? Sense.Validate($"{at}.Sense", 0.1, 100) ?? Agents.Validate($"{at}.Agents", 1, 12)) is { } span) return span;
        if (Never is null || !Never.All(Enum.IsDefined) || Never.Contains(GuardianStep.Observe)) return $"{at}.Never: degraus conhecidos, e observar não se tira";
        if (Weaknesses is not { Count: > 0 } || !Weaknesses.All(Enum.IsDefined)) return $"{at}.Weaknesses: ao menos uma fraqueza conhecida";
        if (Deals is null || !Deals.All(Enum.IsDefined) || Deals.Contains(GuardianAnswer.Refuse)) return $"{at}.Deals: acordos conhecidos, e recusar não é um";
        return Says is null ? $"{at}.Says: texto" : null;
    }
}

/// <summary>#1174: quem zela pela história (bloco <c>Multiverse.Guardian</c>). Nulo = ninguém. Precisa do rastro da #1173. Os números são escolha do modelo.</summary>
public sealed record GuardianRules
{
    public static GuardianRules Default { get; } = new();

    /// <summary>Dias só olhando de longe antes de mandar alguém.</summary>
    public int ObserveDays { get; init; } = 3;

    /// <summary>Dias de calma, depois de um degrau, que bastam para ele ir embora.</summary>
    public int PatienceDays { get; init; } = 20;

    /// <summary>Dias sem ver a pessoa até perder o rastro dela.</summary>
    public int LoseDays { get; init; } = 30;

    /// <summary>Dias que duram o conserto e o serviço.</summary>
    public int DealDays { get; init; } = 30;

    /// <summary>Quanto do sinal some por dia de conserto; de serviço, o dobro.</summary>
    public double EasePerDay { get; init; } = 0.02;

    /// <summary>A chance de o agente segurar quem alcançou.</summary>
    public double CatchChance { get; init; } = 0.6;

    /// <summary>Quanto tempo o segura, em minutos.</summary>
    public int HoldMinutes { get; init; } = 60;

    /// <summary>A chance de alguém comum convencer um agente a esperar; <see cref="WeakTalkChance"/>, se a fraqueza é a conversa.</summary>
    public double TalkChance { get; init; } = 0.05;
    public double WeakTalkChance { get; init; } = 0.4;

    /// <summary>A parte do dinheiro que ele cobra.</summary>
    public double ChargeShare { get; init; } = 0.5;

    /// <summary>Até quantas células do último lugar conhecido o agente procura.</summary>
    public int SearchCells { get; init; } = 40;

    public IReadOnlyList<GuardianModel> Models { get; init; } =
    [
        new() { Id = "organizacao", Form = GuardianForm.Organization, Names = ["A Repartição do Tempo", "O Arquivo das Linhas"], Goals = [GuardianGoal.Order, GuardianGoal.Mend],
            Strictness = new(0.4, 0.8), Agents = new(3, 6), Never = [GuardianStep.Erase], Weaknesses = [GuardianWeakness.Slow, GuardianWeakness.Veil],
            Says = "Temos o seu nome num registro. Pare de mexer no que já aconteceu." },
        new() { Id = "equipe", Form = GuardianForm.Team, Names = ["A Ronda", "Os Remendeiros"], Goals = [GuardianGoal.Mend], Agents = new(2, 4), ReadsSignature = true,
            Weaknesses = [GuardianWeakness.Talk, GuardianWeakness.Veil], Says = "A gente conserta o que os outros quebram. Ajude, ou pelo menos não atrapalhe." },
        new() { Id = "entidade", Form = GuardianForm.Entity, Names = ["O Silêncio", "A Borracha"], Goals = [GuardianGoal.Cleanse], Strictness = new(0.7, 1), Sense = new(0.8, 1.2), Agents = new(1, 1),
            ReadsSignature = true, Never = [GuardianStep.Warn, GuardianStep.Follow, GuardianStep.Charge], Weaknesses = [GuardianWeakness.Veil], Deals = [GuardianAnswer.Leave],
            Says = "Alguém está olhando. Não é daqui, e sabe o que mudou." },
        new() { Id = "deus", Form = GuardianForm.Deity, Weight = 0.7, Names = ["Quem Fia os Dias", "A Senhora do Que Foi"], Goals = [GuardianGoal.Order, GuardianGoal.Cleanse], Strictness = new(0.1, 0.6),
            Sense = new(1.5, 2.5), Agents = new(1, 2), Weaknesses = [GuardianWeakness.Slow, GuardianWeakness.Talk], Deals = [GuardianAnswer.Mend, GuardianAnswer.Serve, GuardianAnswer.Leave],
            Says = "Fui mandado. O que você puxa aqui se solta em outro lugar." },
        new() { Id = "solitario", Form = GuardianForm.Loner, Names = ["O Último Viajante", "Quem Já Errou"], Goals = [GuardianGoal.Persuade], Strictness = new(0, 0.4), Agents = new(1, 1),
            Never = [GuardianStep.Capture, GuardianStep.Undo, GuardianStep.Erase], Says = "Eu fiz o que você está fazendo. Perdi a minha casa. Escute, por favor." },
    ];

    public string? Validate()
    {
        const string at = "Multiverse.Guardian";
        foreach (var (name, value, from) in new[] { ("ObserveDays", ObserveDays, 0), ("PatienceDays", PatienceDays, 1), ("LoseDays", LoseDays, 1), ("DealDays", DealDays, 1) })
            if (value < from || value > 3600) return $"{at}.{name}: de {from} a 3600";
        foreach (var (name, value) in new[] { ("EasePerDay", EasePerDay), ("CatchChance", CatchChance), ("TalkChance", TalkChance), ("WeakTalkChance", WeakTalkChance), ("ChargeShare", ChargeShare) })
            if (!(value is >= 0 and <= 1)) return $"{at}.{name}: de 0 a 1";
        if (HoldMinutes is < 1 or > 1440) return $"{at}.HoldMinutes: de 1 a 1440";
        if (SearchCells is < 1 or > 1000) return $"{at}.SearchCells: de 1 a 1000";
        if (Models is not { Count: > 0 and <= 64 }) return $"{at}.Models: de 1 a 64 modelos";
        for (int i = 0; i < Models.Count; i++)
        {
            if (Models[i] is not { } model) return $"{at}.Models[{i}]: objeto";
            if (model.Validate($"{at}.Models[{i}]") is { } error) return error;
            if (Models.Take(i).Any(m => m.Id == model.Id)) return $"{at}.Models[{i}].Id: repetido";
        }
        return null;
    }
}
