using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>#186: o que se faz no prédio para quem é de fora da casa. São verbos do motor, não tipos de estabelecimento: o que o
/// prédio "é" sai de quanto cada um rende (<see cref="OpenHouse.Dominant"/>).</summary>
public enum HouseAct : byte { Meal = 0, Goods = 1, Bed = 2 }

/// <summary>#186: a casa aberta a quem é de fora: quem a mantém, o que a obra preparou (lugares à mesa e camas), quanto cobra, quem mora
/// de aluguel nela e o que entrou e saiu. Nulo no prédio = ninguém de fora é atendido (fora do snapshot e do hash).</summary>
public sealed class OpenHouse
{
    public const int Acts = 3;

    /// <summary>A casa (domicílio) e quem atende.</summary>
    public long Household { get; set; }
    public long Keeper { get; set; }
    public int Seats { get; set; }
    public int Beds { get; set; }
    /// <summary>Preço da refeição e do aluguel da cama por mês.</summary>
    public long MealPrice { get; set; }
    public long BedRent { get; set; }
    public long SinceTick { get; set; }
    /// <summary>O evento que a abriu (a causa do que vem depois) e a falta que levou a isso.</summary>
    public long Cause { get; set; }
    public string Why { get; set; } = "";
    /// <summary>O nome na língua de quem mantém; muda quando muda o que mais rende.</summary>
    public string Name { get; set; } = "";
    public HouseAct NamedFor { get; set; }
    /// <summary>Domicílios que moram de aluguel aqui.</summary>
    public List<long> Guests { get; set; } = [];

    /// <summary>Moeda que entrou por verbo: neste mês, e a média corrida de um ano.</summary>
    public long[] Month { get; set; } = new long[Acts];
    public long[] Year { get; set; } = new long[Acts];
    /// <summary>Atendidos neste mês e desde a abertura; quem veio e não achou lugar ou comida neste mês.</summary>
    public int Served { get; set; }
    public long ServedTotal { get; set; }
    public int TurnedAway { get; set; }
    /// <summary>Comida vendida neste mês e no anterior: a despensa da casa conta com ela na próxima compra.</summary>
    public int Portions { get; set; }
    public int PortionsBefore { get; set; }
    /// <summary>Quantos chegaram à mesa na hora <see cref="SeatHour"/> (o que limita os lugares).</summary>
    public long SeatHour { get; set; } = -1;
    public int Seated { get; set; }
    public int IdleMonths { get; set; }
    /// <summary>A ampliação em curso ou pedida: não pede outra enquanto isso.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Growing { get; set; }

    /// <summary>O verbo que mais rendeu no último ano; sem nada ainda, o que a obra preparou mais.</summary>
    [JsonIgnore]
    public HouseAct Dominant
    {
        get
        {
            int best = -1;
            for (int i = 0; i < Acts; i++)
                if (Year[i] + Month[i] > 0 && (best < 0 || Year[i] + Month[i] > Year[best] + Month[best])) best = i;
            return best >= 0 ? (HouseAct)best : Beds > Seats ? HouseAct.Bed : HouseAct.Meal;
        }
    }

    public void Earn(HouseAct act, long coins) => Month[(int)act] += coins;

    /// <summary>Vira o mês: a média corrida perde um doze avos e ganha o mês.</summary>
    public void CloseMonth()
    {
        for (int i = 0; i < Acts; i++)
        {
            Year[i] = Year[i] * 11 / 12 + Month[i];
            Month[i] = 0;
        }
        IdleMonths = Served == 0 && Guests.Count == 0 ? IdleMonths + 1 : 0;
        PortionsBefore = Portions;
        Served = TurnedAway = Portions = 0;
    }
}
