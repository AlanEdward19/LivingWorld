using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Cities.Wells;

/// <summary>O que dá a água: o poço cavado (balde e corda) ou o chafariz (bica com a água da nascente, por cano).</summary>
public enum WellKind : byte { Well = 0, Fountain = 1 }

/// <summary>Quem pode tirar água, pela decisão do dono: qualquer um, quem paga o cântaro, ou só a casa.</summary>
public enum WellAccess : byte { Free = 0, Paid = 1, Private = 2 }

/// <summary>#194: um poço ou chafariz pronto, canônico no <see cref="Streets.GroundLedger"/>. O do quintal é do lote
/// (<see cref="Building"/>): quem mora na casa é o dono, também quando ela troca de família. O da cidade tem <see cref="Building"/> -1 e
/// é o tesouro que o mantém.</summary>
public sealed class Well
{
    public long Id { get; set; }
    public Guid City { get; set; }
    public WellKind Kind { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    /// <summary>A casa em cujo quintal ele está; -1 = da cidade.</summary>
    public long Building { get; set; } = -1;
    public int DepthM { get; set; }
    /// <summary>Horas da obra que o ergueu (a base do custo do conserto).</summary>
    public long Hours { get; set; }
    /// <summary>Unidades de água nele agora.</summary>
    public long Level { get; set; }
    /// <summary>Estado da escora, da borda e do cano, em milésimos: a vazão cai com ele; em zero, o poço some.</summary>
    public int Condition { get; set; } = 1000;
    /// <summary>Resto do desgaste do ano ainda não cobrado (em milésimos × dias).</summary>
    public int DecayRest { get; set; }
    public WellAccess Access { get; set; }
    /// <summary>Moedas por cântaro de quem não é da casa (só com <see cref="WellAccess.Paid"/>).</summary>
    public long Price { get; set; }
    /// <summary>Sem água para um cântaro: ninguém vai a ele até voltar a encher.</summary>
    public bool Dry { get; set; }
    /// <summary>O evento desta seca já saiu.</summary>
    public bool DriedLogged { get; set; }
    public long BuiltTick { get; set; }
    /// <summary>Evento da obra pronta (causa dos eventos dele).</summary>
    public long EventId { get; set; }
    /// <summary>Unidades tiradas e moedas recebidas desde o começo.</summary>
    public long Drawn { get; set; }
    public long Income { get; set; }

    [JsonIgnore]
    public bool IsPublic => Building < 0;

    [JsonIgnore]
    public LivingWorld.Domain.Geography.CellCoord Cell => new(X, Y);
}

/// <summary>#194: a obra de água que ficou no meio, canônica no <see cref="Streets.GroundLedger"/>: quem encomendou lembra que ninguém veio e
/// espera, e a cova aberta poupa as horas dela a quem a retomar, a mesma casa ou a família que morar lá depois.</summary>
public sealed class WellTry
{
    public Guid City { get; set; }
    /// <summary>A casa do quintal; -1 = da cidade.</summary>
    public long Building { get; set; } = -1;
    public bool Repair { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    /// <summary>Horas de poço já cavadas nesta célula.</summary>
    public long HoursDone { get; set; }
    /// <summary>Vezes seguidas que ninguém veio.</summary>
    public int Fails { get; set; }
    /// <summary>Antes deste tick ninguém é chamado de novo.</summary>
    public long RetryTick { get; set; }
}
