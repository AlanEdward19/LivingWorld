using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Behavior;

/// <summary>Como a pessoa cuida de si e de quem depende dela no dia a dia: a refeição que dura uma refeição (#1390, #1392), a ceia antes da hora de deitar
/// (#999), quem dorme e acorda por alguém da casa à beira da morte (#1292), a comida pouca que fica para a criança com fome (#1358), o adolescente que mora
/// só e compra para si (#1229), o sono de cada idade da infância (#978), o idoso sem teto que procura casa (#1068) e quem morreu no meio da decisão, que não decide mais nada (#1232). Bloco
/// <c>SelfCare</c> do cenário; ausente = <see cref="Default"/>. Nulo no mundo (o salvo de antes) = nada disto, byte a byte.</summary>
public sealed record SelfCareRules
{
    /// <summary>Quanto dura comer, em minutos (no passo de hora, a hora cheia). 0 = as horas do catálogo de ações. Desligada por padrão: a refeição curta
    /// deixa os dias de cada um parecidos demais (<c>docs/domain/self-care.md</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int MealMinutes { get; init; }

    /// <summary>Quanto dura beber sem comer, em minutos: quem se senta sem apetite só bebe. 0 = o mesmo que comer.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int DrinkMinutes { get; init; }

    /// <summary>Quem está à toa em casa e deitaria com fome ou sede ceia até tantas horas antes da cama. 0 = só na hora de deitar (o padrão, pelo mesmo motivo da refeição curta).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SupperLeadHours { get; init; }

    /// <summary>A falta (100 − nível) de comida ou de água da criança ou do doente de cama que acorda um adulto da casa. 0 = ninguém acorda.</summary>
    public int WakesForDependentDeficit { get; init; } = 90;

    /// <summary>Com pouca comida em casa, deixa a dele para a criança com fome quem tem a média do afeto por ela e da responsabilidade nesta linha ou acima.
    /// 0 = todos deixam; acima de 100 = ninguém.</summary>
    public int LeavesFoodForChildFrom { get; init; } = 30;

    /// <summary>Quem está de barriga vazia (fome em zero) há mais que tantas horas come mesmo assim: não morre para dar de comer.</summary>
    public int OwnHungerFirstHours { get; init; } = 72;

    /// <summary>A partir desta idade quem mora sem ninguém que saiba comprar compra para si. 0 = só quem o desenvolvimento libera.</summary>
    public int BuysAloneFromAgeYears { get; init; } = 10;

    /// <summary>O idoso sem adulto na casa também procura uma casa vazia.</summary>
    public bool EldersSeekHouse { get; init; } = true;

    /// <summary>Quem morreu no meio da própria decisão não escolhe nem começa mais nada.</summary>
    public bool DeathEndsTheDecision { get; init; } = true;

    /// <summary>A solidão não tira da cama nem da rotina quem ainda não tem o marco de conversar: a companhia do bebê é quem está em casa com ele.</summary>
    public bool TooYoungToSeekCompany { get; init; } = true;

    /// <summary>O sono por idade dentro da infância, em ordem; quem não cabe em nenhuma faixa dorme as horas da fase da vida (<c>Rhythm.Stages</c>).</summary>
    public IReadOnlyList<SleepBand> ChildSleep { get; init; } = [new(1, 13, 12), new(4, 12, 11), new(12, 10, 9), new(16, 9, 8)];

    /// <summary>O que a ficha diz de quem segue a rotina (#1198): <c>work</c>, <c>sleep</c>, <c>sick</c>, <c>meal</c>, <c>drink</c>, <c>rest</c>. Chave ausente = nada dito.</summary>
    public IReadOnlyDictionary<string, string> Texts { get; init; } = new SortedDictionary<string, string>(StringComparer.Ordinal)
    {
        ["drink"] = "Só tem sede: parou para beber",
        ["meal"] = "Está comendo: a fome passa ao terminar",
        ["rest"] = "Está descansando",
        ["sick"] = "Está doente e ficou de cama",
        ["sleep"] = "Dorme para recuperar o sono",
        ["work"] = "É a hora do trabalho",
    };

    /// <summary>A faixa de sono desta idade, ou nulo.</summary>
    public SleepBand? SleepAt(int ageYears)
    {
        for (int i = 0; i < ChildSleep.Count; i++) if (ageYears < ChildSleep[i].UntilAgeYears) return ChildSleep[i];
        return null;
    }

    private string? SleepProblem()
    {
        for (int i = 0; i < ChildSleep.Count; i++)
        {
            var b = ChildSleep[i];
            if (b.UntilAgeYears < 1 || i > 0 && b.UntilAgeYears <= ChildSleep[i - 1].UntilAgeYears) return $"SelfCare.ChildSleep[{i}].UntilAgeYears: 1 ou mais, em ordem crescente";
            if (b.Hours is < 4 or > 16) return $"SelfCare.ChildSleep[{i}].Hours: de 4 a 16";
            if (b.MinHours < 4 || b.MinHours > b.Hours) return $"SelfCare.ChildSleep[{i}].MinHours: de 4 às horas da faixa";
        }

        return null;
    }

    public static SelfCareRules Default { get; } = new();

    /// <summary>O campo fora da faixa, ou nulo.</summary>
    public string? Problem() =>
        MealMinutes is < 0 or > 240 ? "SelfCare.MealMinutes: de 0 a 240"
        : DrinkMinutes is < 0 or > 240 || MealMinutes > 0 && DrinkMinutes > MealMinutes ? "SelfCare.DrinkMinutes: de 0 a 240, sem passar dos minutos da refeição"
        : SupperLeadHours is < 0 or > 6 ? "SelfCare.SupperLeadHours: de 0 a 6"
        : WakesForDependentDeficit is < 0 or > 100 ? "SelfCare.WakesForDependentDeficit: de 0 a 100"
        : LeavesFoodForChildFrom is < 0 or > 101 ? "SelfCare.LeavesFoodForChildFrom: de 0 a 101"
        : OwnHungerFirstHours < 0 ? "SelfCare.OwnHungerFirstHours: 0 ou mais"
        : BuysAloneFromAgeYears is < 0 or > 30 ? "SelfCare.BuysAloneFromAgeYears: de 0 a 30"
        : Texts is null ? "SelfCare.Texts: um texto por chave"
        : ChildSleep is null ? "SelfCare.ChildSleep: lista de faixas"
        : SleepProblem();
}

/// <summary>#978: até completar <c>UntilAgeYears</c> anos dorme <c>Hours</c> horas por noite; a noite clara do verão não a deixa com menos de <c>MinHours</c>.</summary>
public sealed record SleepBand(int UntilAgeYears, double Hours, double MinHours);
