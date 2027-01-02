using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Organizations;

/// <summary>Membro: quando entrou e o papel (<see cref="Leader"/> ou <see cref="Member"/>).</summary>
public sealed record OrganizationMember(long Npc, long JoinedAtTick, string Role)
{
    public const string Leader = "leader";
    public const string Member = "member";
}

/// <summary>Um líder da linha: de quando a quando (aberto = é o atual).</summary>
public sealed record OrganizationLeader(long Npc, long FromTick,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? UntilTick = null);

/// <summary>Uma organização do mundo (#116). Continua sem o fundador; acabada, fica como lápide (<see cref="EndedAtTick"/>), sem membros
/// nem moeda, salvo a reserva do que ainda avaliza (<see cref="Heirs"/>). O tesouro nunca fica negativo.</summary>
public sealed class Organization
{
    /// <summary>Reputação de quem não tem nome na cidade, ou é visto como qualquer um dela.</summary>
    public const double NeutralReputation = 50;

    private readonly List<OrganizationMember> _members;
    private readonly List<OrganizationLeader> _leaders;

    public long Id { get; }
    public string Type { get; }
    /// <summary>A cidade-sede; segue a cidade que absorveu a dela numa fusão.</summary>
    public CityId City { get; private set; }

    public void MoveSeat(CityId city) => City = city;

    /// <summary>O ofício dos membros, quando o tipo pede um só.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Profession { get; }

    public long FoundedAtTick { get; }
    public IReadOnlyList<long> Founders { get; }

    /// <summary>Em ordem de entrada (empate: id).</summary>
    public IReadOnlyList<OrganizationMember> Members => _members;
    public IReadOnlyList<OrganizationLeader> Leaders => _leaders;
    public Money Treasury { get; private set; }

    /// <summary>O nome na cidade (0 a 100), refeito todo mês: <see cref="NeutralReputation"/> + quantos pontos os de fora confiam mais (ou
    /// menos) nos membros do que nos outros moradores.</summary>
    public double Reputation { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? EndedAtTick { get; private set; }

    /// <summary>#786: numa lápide com reserva, os membros do fim, que dividem o que sobrar quando a última dívida avalizada fechar. Nulo
    /// (fora do snapshot) quando não há reserva.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<long>? Heirs { get; private set; }

    /// <summary>#1504: o que devem à família que empresta (<see cref="SharkLoanRules"/>), em ordem de quem deve; nulo (fora do snapshot) enquanto ninguém deve.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<SharkDebt>? Debts { get; set; }

    public void SetHeirs(IReadOnlyList<long>? heirs) => Heirs = heirs;

    [JsonConstructor]
    public Organization(long id, string type, CityId city, int? profession, long foundedAtTick, IReadOnlyList<long> founders,
        IReadOnlyList<OrganizationMember>? members = null, IReadOnlyList<OrganizationLeader>? leaders = null, Money treasury = default,
        double reputation = NeutralReputation, long? endedAtTick = null, IReadOnlyList<long>? heirs = null)
    {
        (Id, Type, City, Profession, FoundedAtTick) = (id, type, city, profession, foundedAtTick);
        Founders = founders;
        _members = members is null ? [] : [.. members];
        _leaders = leaders is null ? [] : [.. leaders];
        (Treasury, Reputation, EndedAtTick, Heirs) = (treasury, reputation, endedAtTick, heirs);
    }

    [JsonIgnore] public bool IsActive => EndedAtTick is null;

    /// <summary>Quem lidera agora; nulo entre a saída de um líder e a sucessão, e na lápide.</summary>
    [JsonIgnore] public long? CurrentLeader => _leaders.Count > 0 && _leaders[^1].UntilTick is null ? _leaders[^1].Npc : null;

    public bool Has(long npc)
    {
        foreach (var m in _members) if (m.Npc == npc) return true;
        return false;
    }

    public void Add(long npc, long tick)
    {
        if (Has(npc)) return;
        _members.Add(new OrganizationMember(npc, tick, OrganizationMember.Member));
    }

    /// <summary>Recebe um membro de outra organização com a antiguidade que ele tinha lá.</summary>
    public void Receive(OrganizationMember member)
    {
        if (Has(member.Npc)) return;
        int at = _members.FindIndex(m => (m.JoinedAtTick, m.Npc).CompareTo((member.JoinedAtTick, member.Npc)) > 0);
        _members.Insert(at < 0 ? _members.Count : at, member with { Role = OrganizationMember.Member });
    }

    public bool Remove(long npc, long tick)
    {
        if (_members.RemoveAll(m => m.Npc == npc) == 0) return false;
        if (CurrentLeader == npc) _leaders[^1] = _leaders[^1] with { UntilTick = tick };
        return true;
    }

    public void Lead(long npc, long tick)
    {
        if (CurrentLeader is not null) _leaders[^1] = _leaders[^1] with { UntilTick = tick };
        _leaders.Add(new OrganizationLeader(npc, tick));
        for (int i = 0; i < _members.Count; i++)
        {
            string role = _members[i].Npc == npc ? OrganizationMember.Leader : OrganizationMember.Member;
            if (_members[i].Role != role) _members[i] = _members[i] with { Role = role };
        }
    }

    public void Credit(Money amount) => Treasury = new Money(Treasury.Amount + amount.Amount);

    /// <summary>Falso, sem mudar nada, quando a caixa não cobre.</summary>
    public bool TryDebit(Money amount)
    {
        if (amount.Amount > Treasury.Amount) return false;
        Treasury = new Money(Treasury.Amount - amount.Amount);
        return true;
    }

    public void SetReputation(double value) => Reputation = Math.Clamp(value, 0, 100);

    public void End(long tick)
    {
        foreach (var m in _members.ToList()) Remove(m.Npc, tick);
        EndedAtTick = tick;
    }
}
