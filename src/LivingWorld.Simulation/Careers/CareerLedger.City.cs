using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Careers;

/// <summary>#1366: uma moradia para alugar (o bloco <c>Rentals</c> do cenário): o prédio, o nome no anúncio, o aluguel por período da conta de aluguel e o dono (-1 = a cidade).
/// O prédio tem tantas vagas quantas famílias cabem nele; cheio, o anúncio some até alguém sair.</summary>
public sealed class Rental
{
    public long Building { get; set; }
    public string Name { get; set; } = "";
    public long Rent { get; set; }
    public long Landlord { get; set; } = -1;
}

/// <summary>#1366: uma mensagem ou transferência do celular em que alguém conduzido por jogador tomou parte (entre os outros fica só o efeito, sem registro).
/// <see cref="Reply"/> nula = ainda sem resposta.</summary>
public sealed class PhoneNote
{
    public long Id { get; set; }
    public long From { get; set; }
    public long To { get; set; }
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
    public long SentMs { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Amount { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reply { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long ReplyMs { get; set; }
}

/// <summary>#1426: o aperto do imposto de uma cidade (0 a 1000 milésimos do teto do dado).</summary>
public sealed class CityTax
{
    public Guid City { get; set; }
    public int Pm { get; set; }

    /// <summary>O aperto da última notícia: a próxima sai quando ele muda um quarto do teto, sai de zero ou volta a zero.</summary>
    public int ToldPm { get; set; }

    /// <summary>A bolsa não pagou os serviços públicos por inteiro, e a cidade já avisou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ServicesCut { get; set; }
}

/// <summary>#1426: o quadro de um local numa carreira do bairro: as pessoas com que ele abriu.</summary>
public sealed class StaffPost
{
    public long Employer { get; set; }
    public string Career { get; set; } = "";
    public int People { get; set; }
}

public sealed partial class CareerLedger
{
    /// <summary>#1426: o aperto de cada cidade com a prefeitura que se ajusta, em ordem de cidade. Nulo enquanto nenhuma apertou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CityTax>? CityTaxes { get; set; }

    /// <summary>#1426: o quadro de cada local, na ordem da abertura (<c>openingStaffIsPost</c>). Nulo sem o dado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<StaffPost>? Posts { get; set; }

    /// <summary>Quantas pessoas da carreira cabem no local: as da abertura, ou 1.</summary>
    public int PostsAt(long employer, string career)
    {
        if (Posts is { } list)
            foreach (var post in list)
                if (post.Employer == employer && post.Career == career) return post.People;
        return 1;
    }

    /// <summary>O quadro inteiro do local: a soma das carreiras da abertura; 1 sem registro.</summary>
    public int StaffOf(long employer)
    {
        int people = 0;
        if (Posts is { } list)
            foreach (var post in list)
                if (post.Employer == employer) people += post.People;
        return Math.Max(1, people);
    }

    /// <summary>#1366: as moradias para alugar, em ordem de prédio. Nulo sem nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Rental>? Rentals { get; set; }

    /// <summary>#1366: as mensagens do celular de quem algum jogador conduz, da mais antiga à mais nova. Nulo até a primeira.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<PhoneNote>? Phone { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long NextPhone { get; set; }

    /// <summary>O prédio está anunciado para alugar? Então ninguém o ocupa como casa vazia: entra quem aluga.</summary>
    public bool Lets(long building)
    {
        if (Rentals is not { } list) return false;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Building == building) return true;
        return false;
    }
}
