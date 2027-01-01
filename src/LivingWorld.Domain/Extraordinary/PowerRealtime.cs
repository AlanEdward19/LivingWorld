using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>ADR-0073: a reserva de energia que um poder dá ao portador. <see cref="Regen"/> são tokens <c>fonte:n</c> (energia por
/// hora: <c>base</c>, <c>rest</c>, <c>sun</c>, <c>food</c>, <c>training</c>). O domínio (0–100) cresce com o uso que gasta a reserva
/// (<see cref="MasteryPerUse"/>) e com a carga (<see cref="MasteryPerChargeSecond"/>) e aumenta a reserva até
/// <c>1 + </c><see cref="MasteryScale"/>. Abaixo de <see cref="WeakBelow"/>% da reserva, os efeitos do poder caem com ela até nada (0 = não
/// dependem dela); <see cref="Sun"/> é como o céu muda a fonte <c>sun</c> (#1156).</summary>
public sealed record PowerEnergyDescriptor(
    double Max,
    IReadOnlyList<string> Regen,
    double Start = 1,
    double ChargePerSecond = 0,
    double MasteryPerUse = 0,
    double MasteryPerChargeSecond = 0,
    double MasteryScale = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double WeakBelow = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerSunDescriptor? Sun = null);

/// <summary>#1361: o fôlego de quem corre por poder, para a corrida que não gasta a reserva de energia. Cai <see cref="SpendPerSecond"/> por segundo no teto da pessoa (longe dele,
/// muito menos) e volta sozinho: <see cref="StillPerSecond"/> parado, <see cref="WalkPerSecond"/> andando, nada em supervelocidade. Não há como carregá-lo.</summary>
public sealed record PowerBreathDescriptor(double Max, double SpendPerSecond, double StillPerSecond, double WalkPerSecond = 0);

/// <summary>ADR-0073: uma forma do portador. Enquanto ativa soma <see cref="Effects"/> aos do poder, dá os poderes de
/// <see cref="Powers"/>, muda o tamanho (<see cref="Scale"/>) e a reserva (<see cref="EnergyFactor"/>). A troca paga
/// <see cref="Costs"/>, gasta <see cref="DrainPerSecond"/>, dura <see cref="DurationMs"/> (0 = sem prazo) e recarrega em
/// <see cref="CooldownMs"/>. <see cref="Learn"/> (vazio = já sabe) e <see cref="Loss"/> são tokens de <c>PowerFormTokens</c>.
/// <see cref="EffectId"/> só aponta o efeito do bloco <c>Presentation</c>, que é de outro contrato. <see cref="Persona"/>
/// (#1369): a forma esconde quem a veste, e é assim que o chamam.</summary>
public sealed record PowerFormDescriptor(
    string Id,
    IReadOnlyList<string> Effects,
    IReadOnlyList<string> Powers,
    IReadOnlyList<string> Costs,
    IReadOnlyList<string> Learn,
    IReadOnlyList<string> Loss,
    double DrainPerSecond = 0,
    long DurationMs = 0,
    long CooldownMs = 0,
    double Scale = 1,
    double EnergyFactor = 1,
    string? EffectId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Persona = null);

/// <summary>ADR-0073: o tempo de um uso: preparo, duração visível e recarga, e o id do efeito que o cliente desenha. <c>Manner</c> (#1452, opcional): o jeito de usar
/// (<c>tap</c>, <c>hold</c> ou <c>charge</c>); omitido, sai do tipo do disparo e dos tempos.</summary>
public sealed record PowerCastDescriptor(string? EffectId, long WindupMs = 0, long DurationMs = 0, long CooldownMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Manner = null);

/// <summary>#1452: o poder que se segura agora: desde quando, até onde o tempo já foi cobrado e o último aviso de que ainda se segura. <c>KeepMs</c>: quanto silêncio vale
/// (nulo = o de sempre; maior com o tempo acelerado). <c>FirstCase</c>: o primeiro caso de crime que este uso poderia abrir.</summary>
public sealed record PowerHeld(string PowerId, long StartMs, long PaidMs, long LastMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? KeepMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? FirstCase = null);

/// <summary>ADR-0073: instante (ms de mundo) em que <see cref="Key"/> (<c>power:id</c> ou <c>form:id</c>) volta a valer.</summary>
public sealed record PowerTimer(string Key, long ReadyAtMs);

/// <summary>ADR-0073: o golpe que um uso dispara: quando sai do corpo, quando e onde bate (milésimos de célula e de metro). Enquanto o preparo corre é o
/// que se espera; solto o disparo, é o instante e o ponto em que o dano acontece.</summary>
public sealed record PowerStrike(long ReleaseMs, long HitMs, long X, long Y, long H);

/// <summary>ADR-0073: um uso visível em curso (o <c>casts[]</c> do contrato).</summary>
public sealed record PowerCast(
    long Id, string PowerId, string EffectId, long StartMs, long DurationMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? TargetNpcId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TargetX = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TargetY = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerStrike? Strike = null);

/// <summary>ADR-0073: o corpo fora do chão. <c>flight</c>: voa, com a altura indo de <c>FromCm</c> a <c>ToCm</c> entre os dois instantes e parada
/// depois. <c>leap</c> e <c>tether</c>: vai em arco de um ponto a outro (milésimos de célula) e pousa em <c>EndMs</c>; a amarra guarda
/// o prédio em que se prendeu. <c>climb</c> (#825): grudado por fora da parede de <c>AnchorBuilding</c>, ou de pé no telhado dele; indo ao telhado,
/// <c>ToX</c> e <c>ToY</c> são o ponto em que vai pisar.</summary>
public sealed record PowerAir(string PowerId, string Kind, long StartMs, long EndMs, int FromCm, int ToCm)
{
    public const string Flight = "flight", Leap = "leap", Tether = "tether", Climb = "climb";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ApexCm { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long FromX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long FromY { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long ToX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long ToY { get; init; }

    /// <summary>Subida e descida do voo (m/s).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double ClimbMps { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double EnergyPerSecond { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? AnchorBuilding { get; init; }

    /// <summary>O ponto da borda do prédio em que o fio prende: milésimos de célula e centímetros de altura.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long AnchorX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long AnchorY { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int AnchorCm { get; init; }

    /// <summary>O próximo instante marcado (pouso ou fim da energia); 0 = nenhum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long DueMs { get; init; }
}

/// <summary>ADR-0073: o estado em tempo real do portador, canônico e omitido do JSON enquanto nulo (poder sem energia, forma nem
/// tempo tem os bytes de antes). A energia é guardada em milésimos no instante <see cref="EnergyAtMs"/> e lida por conta até
/// agora: nada roda por tick. Só a conta da energia (o mesmo saldo, acertado noutro instante) e o que o
/// enfraquece (muda a cada passo de quem anda por perto) mudam no lugar; o resto troca o registro.</summary>
public sealed record PowerRuntime
{
    /// <summary>Nulo = nunca acertada: vale a reserva inicial do dado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? EnergyMilli { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long EnergyAtMs { get; set; }

    /// <summary>O saldo por hora que vale desde <see cref="EnergyAtMs"/>. Mudou a condição (dormiu, saiu ao sol, trocou de forma), a conta é
    /// acertada com este e o novo vale dali em diante.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double EnergyPerHour { get; set; }

    /// <summary>#1156: o sol guardado no corpo (<see cref="PowerSunStore"/>) no mesmo instante, em milésimos; nulo = o começo que o dado diz.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? SunMilli { get; set; }

    /// <summary>Quanto dele entra (ou, negativo, sai) por hora.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double SunPerHour { get; set; }

    /// <summary>A prática do corpo inteiro em milésimos de ponto (0 a 100 000): faz crescer a reserva e abre formas. O nível de cada poder está em <see cref="Paths"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int MasteryMilli { get; init; }

    /// <summary>#1444: o que a pessoa viveu com cada poder, em ordem de poder; o que falta aqui já vivia com ela.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<PowerPath>? Paths { get; init; }

    /// <summary>Instante em que começou a carregar energia parado; nulo = não carrega.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? ChargeFromMs { get; init; }

    /// <summary>#1369: desde quando segura o mundo em câmera lenta (<c>time.focus</c>); nulo = não segura.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? FocusFromMs { get; init; }

    /// <summary>#1361: o fôlego da corrida em milésimos, no instante <see cref="BreathAtMs"/>; nulo = cheio, nunca gasto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? BreathMilli { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BreathAtMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? FormId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long FormSinceMs { get; init; }

    /// <summary>Fim marcado da forma (prazo ou fim da energia); 0 = sem fim.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long FormUntilMs { get; init; }

    /// <summary>Formas aprendidas (além das que já se sabe), em ordem.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<string>? LearnedForms { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<PowerTimer>? Timers { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<PowerCast>? Casts { get; init; }

    /// <summary>#1452: o poder que ele segura; nulo = nenhum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PowerHeld? Held { get; init; }

    /// <summary>#1158: o esforço de cada poder que cansa; nulo = descansado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<PowerStrain>? Strain { get; init; }

    /// <summary>O tipo (material, lugar ou emissão) que o enfraquece agora: nenhum poder age enquanto está perto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? WeakenedBy { get; set; }

    /// <summary>#1155: as fraquezas com regra própria que agem agora, na ordem do dado, e quando a próxima muda; nulo = nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PowerWeakened>? Weakened
    {
        get => _weakened is { Count: > 0 } ? _weakened : null;
        init => _weakened = value is null ? null : [.. value];
    }
    private List<PowerWeakened>? _weakened;

    /// <summary>Troca o que o enfraquece no lugar: a lista vazia espera o próximo contato.</summary>
    public void Weaken(IReadOnlyList<PowerWeakened>? all)
    {
        if (ReferenceEquals(all, _weakened)) return;
        _weakened?.Clear();
        if (all is null) return;
        _weakened ??= new(all.Count);
        for (int i = 0; i < all.Count; i++) _weakened.Add(all[i]);
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long WeakDueMs { get; set; }

    /// <summary>O dia em que <see cref="Witnesses"/> viram o poder (cada um reage uma vez por dia).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long WitnessDay { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<long>? Witnesses { get; init; }

    /// <summary>Nulo = no chão.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PowerAir? Air { get; init; }
}
