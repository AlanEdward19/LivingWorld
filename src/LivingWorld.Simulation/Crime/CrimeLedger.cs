namespace LivingWorld.Simulation.Crime;

public enum CrimeKind : byte
{
    Theft = 1,
    Assault = 2,
    Homicide = 3,
    DomesticAssault = 4,
    Kidnapping = 5,
    SexualAssault = 6,

    /// <summary>ADR-0073: dano ao prédio de outra casa ou da cidade.</summary>
    Damage = 7,

    /// <summary>#1166: a fuga da cadeia ou do asilo, quando o caso que o prendeu já não está nos autos. Só na ficha do fora da lei.</summary>
    Escape = 8,

    /// <summary>#167: caçar onde a caça é do senhor. Sem vítima; vai à corte como o furto pequeno, e a multa é da cidade.</summary>
    Poaching = 9,

    /// <summary>#210: fogo posto na casa de alguém.</summary>
    Arson = 10,

    /// <summary>#1566: cobrar para calar um segredo. Vai à corte como o furto: devolve o que tomou e paga a multa.</summary>
    Extortion = 11,

    /// <summary>#1436: o recém-nascido que não foi deixado viver, onde o costume o trata como crime.</summary>
    Infanticide = 12,

    /// <summary>#1436: a gestação interrompida, onde o costume a trata como crime.</summary>
    EndedPregnancy = 13,
}

/// <summary>Um cativeiro em curso (AD-154): quem está preso, por quem, por quê, desde quando, onde (a casa do sequestrador
/// na hora do sequestro), o resgate pedido e o caso aberto (-1 = ninguém viu ainda).</summary>
public sealed class Captivity
{
    public long Victim { get; set; }
    public long Offender { get; set; }
    public string Motive { get; set; } = "";
    public long StartTick { get; set; }
    public int HoldX { get; set; }
    public int HoldY { get; set; }
    public long Ransom { get; set; }
    public long CaseId { get; set; } = -1;

    /// <summary>#164: as casas que a família já revirou nesta volta da busca, em ordem. Nulo = nenhuma.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<long>? Searched { get; set; }

    /// <summary>#164: quem leva a conversa do resgate entre a família e o sequestrador. Nulo = ninguém.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? Broker { get; set; }

    /// <summary>#201: as crianças que ficaram sem adulto em casa e com quem estão até a vítima voltar. Nulo = nenhuma.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<Ward>? Wards { get; set; }
}

/// <summary>#164: uma ida a pé do crime em curso: o ladrão a caminho do alvo que escolheu, o parente de casa em casa atrás de quem foi levado,
/// quem saiu para beber. A pessoa anda no mapa (a perna da viagem) e fica fora da rotina até o evento da chegada.</summary>
public sealed class Errand
{
    public long Npc { get; set; }
    public ErrandKind Kind { get; set; }
    public long DepartMs { get; set; }

    /// <summary>Quando chega (ou, já no lugar, quando acaba o que foi fazer).</summary>
    public long UntilMs { get; set; }
    public int ToX { get; set; }
    public int ToY { get; set; }

    /// <summary>Já chegou e está no lugar (a busca na casa, a mesa da taverna).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool There { get; set; }

    /// <summary>O alvo: casa, oficina, espólio ou peça (<see cref="TargetKind"/>); na busca e na bebida, a casa e o local.</summary>
    public long TargetId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte TargetKind { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte Motive { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ResourceId { get; set; }

    /// <summary>Quem viu o ladrão passar, em ordem de id. Nulo = ninguém.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<long>? SeenBy { get; set; }

    /// <summary>Busca: por quem, e o instante em que este dia de busca acaba.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long Captive { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long BudgetEndMs { get; set; }
}

public enum ErrandKind : byte
{
    Theft = 1,
    Search = 2,
    Drink = 3,
}

/// <summary>#164: quem sabe de um espólio no chão (viu ou ouviu falar), em ordem de quando soube.</summary>
public sealed class LeavingTalk
{
    public long LeavingId { get; set; }
    public List<long> Knowers { get; set; } = [];
}

/// <summary>#164: a marca (0..100) que a violência da casa deixou em quem cresceu nela: não decai, e pesa na propensão do adulto.</summary>
public sealed class UpbringingMark
{
    public long Npc { get; set; }
    public int Mark { get; set; }
}

/// <summary>#164: uma gravidez que veio de violência e a criança dela (0 = ainda não nasceu), até a mãe decidir.</summary>
public sealed class UnwantedConception
{
    public long Mother { get; set; }
    public long Father { get; set; }
    public long Tick { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long Child { get; set; }

    /// <summary>O marido não aceitou a gravidez.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Shunned { get; set; }
}

/// <summary>#164: um estado de alguém até um instante (hora do mundo): agrediu há pouco, está embriagado.</summary>
public sealed class TimedMark
{
    public long Npc { get; set; }
    public long UntilTick { get; set; }
}

/// <summary>Mágoa de <see cref="Holder"/> contra <see cref="Target"/> (AD-150): inimizade duradoura com motivo, intensidade
/// (0..100) no tick <see cref="Tick"/>, que decai sozinha (meia-vida do cenário; lida na hora, sem passo por dia).</summary>
public sealed class Grudge
{
    public long Holder { get; set; }
    public long Target { get; set; }
    public string Motive { get; set; } = "";
    public int Intensity { get; set; }
    public long Tick { get; set; }
}

/// <summary>Quem sabe de um caso pelo boato e o que acredita: quem fez (pode ser outro, a memória e a conversa distorcem) e
/// quanto foi levado (o boato aumenta).</summary>
public sealed class CaseKnower
{
    public long Npc { get; set; }
    public long Accused { get; set; }
    public long Value { get; set; }
}

/// <summary>Um crime conhecido (AD-150): o que foi, quem fez de verdade (<see cref="Offender"/>, verdade do motor) e quem é
/// acusado (<see cref="Accused"/>, -1 = ninguém sabe: impunidade), vítima, valor, testemunhas que confirmam, flagrante, quem
/// denunciou e se já foi julgado. <see cref="Knowers"/> é o boato, em ordem de chegada.</summary>
public sealed class CrimeCase
{
    public long Id { get; set; }
    public CrimeKind Kind { get; set; }
    public long Offender { get; set; }
    public long Victim { get; set; }
    public long Tick { get; set; }
    public Guid City { get; set; }
    public long Value { get; set; }
    public string Good { get; set; } = "";
    public string Motive { get; set; } = "";

    /// <summary>AD-183: por que o acusado foi apontado sem testemunha (<c>fama-da-linhagem</c>: a fama da linhagem pesou na
    /// suspeita). Nulo = testemunha ou a própria fama; fora do snapshot quando nulo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Why { get; set; }

    /// <summary>#210: os mortos do incêndio criminoso (o caso passa a ser de homicídio); nulo e fora do snapshot nos outros.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<long>? Dead { get; set; }

    public long Accused { get; set; } = -1;
    public int Witnesses { get; set; }
    public bool Caught { get; set; }
    public long ReportedBy { get; set; } = -1;
    public bool Closed { get; set; }

    /// <summary>#165: a vítima calou neste tick e o caso espera (denúncia tardia); com que medo (0..100) e quantos já sabiam. Nulo = não calou.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? SilentTick { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SilentFear { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SilentKnowers { get; set; }

    /// <summary>#165: o acusado que o jogador conduz avisou que apela. Nulo = ninguém pediu (a chance de sempre).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Appeal { get; set; }

    /// <summary>#1020: quem julga não veio à corte uma vez; a seguinte julga de qualquer jeito. Nulo = nunca aconteceu.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Postponed { get; set; }

    public List<CaseKnower> Knowers { get; set; } = [];
}

/// <summary>Ficha de alguém (AD-150): má fama (0..100 no tick <see cref="InfamyTick"/>, decai), a parte violenta dela e
/// condenações. Só existe para quem já foi apontado em algum caso.</summary>
public sealed class CriminalRecord
{
    public long Npc { get; set; }
    public int Infamy { get; set; }
    public int ViolentInfamy { get; set; }
    public long InfamyTick { get; set; }
    public int Convictions { get; set; }
}

/// <summary>Medo da punição numa cidade (0..1 no tick <see cref="Tick"/>), que decai: o exemplo da última punição.</summary>
public sealed class CityDeterrence
{
    public Guid City { get; set; }
    public double Level { get; set; }
    public long Tick { get; set; }
}

/// <summary>Tudo o que o crime guarda no mundo (canônico): mágoas (ordem de holder e alvo), casos abertos (ordem de id),
/// fichas (ordem de pessoa) e o medo por cidade (ordem de cidade). Nulo no mundo sem violência nem justiça.</summary>
public sealed class CrimeLedger
{
    public List<Grudge> Grudges { get; init; } = [];
    public List<CrimeCase> Cases { get; init; } = [];
    public List<CriminalRecord> Records { get; init; } = [];
    public List<CityDeterrence> Deterrence { get; init; } = [];
    public long NextCaseId { get; set; } = 1;

    /// <summary>Cativeiros em curso (AD-154), em ordem de vítima. Nulo quando não há nenhum: fora do snapshot e do hash.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<Captivity>? Captives { get; set; }

    /// <summary>#165: juiz e guardas de cada cidade, presos, fianças, dívidas de pena e foras da lei. Nulo enquanto nada disso existe.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CourtLedger? Court { get; set; }

    /// <summary>#164: idas a pé em curso (em ordem de pessoa), espólios de que se fala, marcas da infância (em ordem de pessoa), gravidezes de
    /// violência, quem acabou de agredir e quem está embriagado. Cada lista é nula enquanto está vazia: fora do snapshot e do hash.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<Errand>? Errands { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<LeavingTalk>? LeavingTalks { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<UpbringingMark>? Upbringing { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<UnwantedConception>? Unwanted { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<TimedMark>? Aggressors { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<TimedMark>? Drunk { get; set; }

    public Errand? ErrandOf(long npc)
    {
        if (Errands is null) return null;
        foreach (var e in Errands) if (e.Npc == npc) return e;
        return null;
    }

    public void PutErrand(Errand errand)
    {
        Errands ??= [];
        int i = 0;
        while (i < Errands.Count && Errands[i].Npc < errand.Npc) i++;
        if (i < Errands.Count && Errands[i].Npc == errand.Npc) Errands[i] = errand;
        else Errands.Insert(i, errand);
    }

    public void EndErrand(Errand errand)
    {
        if (Errands is null) return;
        Errands.Remove(errand);
        if (Errands.Count == 0) Errands = null;
    }

    /// <summary>A marca da infância de alguém (0..100; 0 = nenhuma).</summary>
    public int MarkOf(long npc)
    {
        if (Upbringing is null) return 0;
        int lo = 0, hi = Upbringing.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Upbringing[mid].Npc == npc) return Upbringing[mid].Mark;
            if (Upbringing[mid].Npc < npc) lo = mid + 1; else hi = mid - 1;
        }
        return 0;
    }

    public void AddMark(long npc, int amount)
    {
        if (amount <= 0) return;
        Upbringing ??= [];
        int i = 0;
        while (i < Upbringing.Count && Upbringing[i].Npc < npc) i++;
        if (i == Upbringing.Count || Upbringing[i].Npc != npc) Upbringing.Insert(i, new UpbringingMark { Npc = npc });
        Upbringing[i].Mark = Math.Min(100, Upbringing[i].Mark + amount);
    }

    /// <summary>O estado vale agora para esta pessoa.</summary>
    public static bool Active(List<TimedMark>? marks, long npc, long now)
    {
        if (marks is null) return false;
        foreach (var m in marks) if (m.Npc == npc) return m.UntilTick > now;
        return false;
    }

    /// <summary>Marca (ou renova) o estado, em ordem de pessoa.</summary>
    public static List<TimedMark> Until(List<TimedMark>? marks, long npc, long until)
    {
        marks ??= [];
        int i = 0;
        while (i < marks.Count && marks[i].Npc < npc) i++;
        if (i < marks.Count && marks[i].Npc == npc) marks[i].UntilTick = Math.Max(marks[i].UntilTick, until);
        else marks.Insert(i, new TimedMark { Npc = npc, UntilTick = until });
        return marks;
    }

    /// <summary>Tira os estados vencidos; nulo se nada sobrou.</summary>
    public static List<TimedMark>? Live(List<TimedMark>? marks, long now)
    {
        marks?.RemoveAll(m => m.UntilTick <= now);
        return marks is { Count: > 0 } ? marks : null;
    }

    /// <summary>Preso por alguém: no cativeiro de um sequestro ou sob a guarda da corte (cadeia, asilo, esconderijo).</summary>
    public bool Holds(long npc) => CaptivityOf(npc) is not null || Court?.CustodyOf(npc) is not null;

    /// <summary>Há alguém preso, seja por quem for.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AnyHeld => Captives is not null || Court is { Custody.Count: > 0 };

    public Captivity? CaptivityOf(long victim)
    {
        if (Captives is null) return null;
        foreach (var c in Captives) if (c.Victim == victim) return c;
        return null;
    }

    /// <summary>A guarda de <paramref name="child"/> enquanto quem cuidava dela está preso ou em cativeiro; nulo = nenhuma.</summary>
    public Ward? WardOf(long child)
    {
        if (Court?.Wards?.Find(w => w.Child == child) is { } ward) return ward;
        if (Captives is null) return null;
        foreach (var c in Captives) if (c.Wards?.Find(w => w.Child == child) is { } held) return held;
        return null;
    }

    public void AddCaptivity(Captivity captivity)
    {
        Captives ??= [];
        int i = 0;
        while (i < Captives.Count && Captives[i].Victim < captivity.Victim) i++;
        Captives.Insert(i, captivity);
    }

    public void RemoveCaptivity(Captivity captivity)
    {
        if (Captives is null) return;
        Captives.Remove(captivity);
        if (Captives.Count == 0) Captives = null;
    }

    public CriminalRecord? RecordOf(long npc)
    {
        int lo = 0, hi = Records.Count - 1; // à mão: a busca da lista pede um registro de molde, alocado a cada pergunta
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            long at = Records[mid].Npc;
            if (at == npc) return Records[mid];
            if (at < npc) lo = mid + 1;
            else hi = mid - 1;
        }
        return null;
    }

    public CriminalRecord EnsureRecord(long npc)
    {
        var probe = new CriminalRecord { Npc = npc };
        int i = Records.BinarySearch(probe, RecordOrder.Instance);
        if (i >= 0) return Records[i];
        Records.Insert(~i, probe);
        return probe;
    }

    public Grudge? GrudgeOf(long holder, long target)
    {
        int i = Grudges.BinarySearch(new Grudge { Holder = holder, Target = target }, GrudgeOrder.Instance);
        return i >= 0 ? Grudges[i] : null;
    }

    public void InsertGrudge(Grudge grudge)
    {
        int i = Grudges.BinarySearch(grudge, GrudgeOrder.Instance);
        if (i >= 0) Grudges[i] = grudge;
        else Grudges.Insert(~i, grudge);
    }

    public CityDeterrence EnsureDeterrence(Guid city)
    {
        foreach (var d in Deterrence) if (d.City == city) return d;
        var fresh = new CityDeterrence { City = city };
        Deterrence.Add(fresh);
        Deterrence.Sort((a, b) => a.City.CompareTo(b.City));
        return fresh;
    }

    private sealed class RecordOrder : IComparer<CriminalRecord>
    {
        public static readonly RecordOrder Instance = new();
        public int Compare(CriminalRecord? a, CriminalRecord? b) => a!.Npc.CompareTo(b!.Npc);
    }

    private sealed class GrudgeOrder : IComparer<Grudge>
    {
        public static readonly GrudgeOrder Instance = new();
        public int Compare(Grudge? a, Grudge? b)
        {
            int c = a!.Holder.CompareTo(b!.Holder);
            return c != 0 ? c : a.Target.CompareTo(b.Target);
        }
    }
}
