using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: o que está queimando. <see cref="Woods"/> é um quadro de mata de <see cref="Fires.WoodsBlock"/> células de lado.</summary>
public enum FireTarget : byte { Building = 1, Crop = 2, Woods = 3 }

/// <summary>#210: quem apaga um foco: quando chega (ms de mundo).</summary>
public sealed class FireHand
{
    public long Npc { get; set; }
    public long ArrivesMs { get; set; }

    /// <summary>#748: veio do quartel, de turno: traz a mangueira, não o balde.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Brigade { get; set; }
}

/// <summary>#210: um foco aceso, estado canônico do mundo. Milésimos: <see cref="HeatPm"/> o fogo agora, <see cref="BurntPm"/> o que já queimou.</summary>
public sealed class ActiveFire
{
    public long Id { get; set; }
    public FireTarget Kind { get; set; }
    /// <summary>O prédio ou a lavoura; 0 na mata (o quadro é o de <see cref="X"/>, <see cref="Y"/>).</summary>
    public long Target { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public string Cause { get; set; } = "";
    /// <summary>O foco de onde veio (0 = começou aqui) e o primeiro da série.</summary>
    public long Parent { get; set; }
    public long Outbreak { get; set; }
    public long StartMs { get; set; }
    public long EventId { get; set; }
    public int HeatPm { get; set; }
    public int BurntPm { get; set; }
    /// <summary>Quando alguém viu e gritou (0 = ninguém viu).</summary>
    public long NoticedMs { get; set; }
    public int Dead { get; set; }
    /// <summary>#745: as peças e os objetos da casa que este foco levou, e quanto valiam na loja.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int GoodsLost { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long GoodsValue { get; set; }
    /// <summary>Quem pôs o fogo (mão ou poder; 0 = ninguém) e o caso da justiça que ele abriu: passam para os focos que nascem deste.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Author { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Case { get; set; }
    public List<FireHand> Crew { get; set; } = [];
    /// <summary>#746: quem um jogador conduz e ajudou neste foco (jogou água, tirou alguém), ainda que já tenha largado o balde: a casa agradece no fim.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<long>? Helped { get; set; }
}

/// <summary>#210: onde um foco já acabou enquanto outros ainda ardem: queimado ou encharcado e vigiado, não reacende por fagulha. O livro se
/// esvazia quando o último foco apaga.</summary>
public sealed class FireScar
{
    public FireTarget Kind { get; set; }
    public long Target { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
}

/// <summary>#210: prédio que o fogo estragou e ainda não foi consertado, em milésimos.</summary>
public sealed class FireDamage
{
    public long Building { get; set; }
    public int Pm { get; set; }
}

/// <summary>#210: a família que o fogo tirou de casa e espera a volta: o dono do imóvel se a casa não era dela e as
/// contas da casa, paradas desde <see cref="SinceMs"/>.</summary>
public sealed class FireDisplaced
{
    public long Household { get; set; }
    public long Building { get; set; }
    /// <summary>#1338: de quem é a casa: a pessoa (qualquer id, o 0 inclusive), <see cref="LivingWorld.Simulation.Economy.Tenure.HomeTitle.Commune"/>, ou nulo se é da própria família.</summary>
    public long? Landlord { get; set; }
    /// <summary>O aluguel era conta do livro das carreiras: volta a correr com a casa de pé. O do registro das posses (#171) se refaz sozinho.</summary>
    public bool Leased { get; set; }
    /// <summary>#1366: o contrato por anúncio (aluguel e prédio), que volta inteiro. Nulo sem um.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public LivingWorld.Simulation.Careers.Tenancy? Lease { get; set; }
    /// <summary>#754: o dono não vai consertar: a casa segue dele e, se um dia reabrir, a família que ainda estiver de favor volta; até lá ela procura outra.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Released { get; set; }
    public long SinceMs { get; set; }
    public List<LivingWorld.Simulation.Careers.BillState> Bills { get; set; } = [];
}

/// <summary>#210: o livro dos incêndios do mundo. Existe só com o bloco <c>Fire</c> no cenário (omitido do snapshot e do hash sem ele).
/// Focos e estragos em ordem de id.</summary>
public sealed class FireLedger
{
    public long NextId { get; set; } = 1;
    public List<ActiveFire> Active { get; set; } = [];
    public List<FireScar> Scars { get; set; } = [];
    /// <summary>Quem já apagou fogo até a exaustão: não é chamado a nenhum outro enquanto houver foco aceso.</summary>
    public List<long> Spent { get; set; } = [];
    /// <summary>#1338: os presos da corte que alguém soltou por causa do fogo; quando o último foco apaga, eles voltam para a cela.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<long>? Opened { get; set; }
    public List<FireDamage> Damage { get; set; } = [];
    public List<FireDisplaced> Displaced { get; set; } = [];

    /// <summary>Quantos focos já houve e quantos prédios se perderam (relatório e leitura).</summary>
    public long Total { get; set; }
    public long Ruined { get; set; }

    /// <summary>#1369: o frio apagou o último foco e o passo marcado dele ainda vem: o foco novo o espera, sem marcar outro.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool StepDue { get; set; }

    [JsonIgnore] public bool Burning => Active.Count > 0;

    public ActiveFire? OfBuilding(long building)
    {
        foreach (var fire in Active)
            if (fire.Kind == FireTarget.Building && fire.Target == building) return fire;
        return null;
    }

    public int DamageOf(long building)
    {
        foreach (var d in Damage)
            if (d.Building == building) return d.Pm;
        return 0;
    }

    internal void SetDamage(long building, int pm)
    {
        int at = Damage.FindIndex(d => d.Building >= building);
        bool known = at >= 0 && Damage[at].Building == building;
        if (pm <= 0) { if (known) Damage.RemoveAt(at); return; }
        if (known) Damage[at].Pm = Math.Min(1000, pm);
        else Damage.Insert(at < 0 ? Damage.Count : at, new FireDamage { Building = building, Pm = Math.Min(1000, pm) });
    }
}
