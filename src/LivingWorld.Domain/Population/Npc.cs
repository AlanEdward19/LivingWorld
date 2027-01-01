using System.Text.Json.Serialization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Ontogeny;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population;

/// <summary>O indivíduo simulado: identidade, saúde, localização, necessidades,
/// personalidade e profissão. Mutável (mesmo padrão de <c>WorldState</c>): idade nunca é campo
/// que um sistema incrementa, é derivada de <see cref="AgeYears"/>. Reconstrutível por
/// inteiro a partir de um único construtor público — <c>System.Text.Json</c> usa esse
/// construtor no round-trip do snapshot, então todo campo mutável precisa estar nele.</summary>
public sealed class Npc
{
    [JsonIgnore]
    public Action<NpcId>? CanonicalMutationNotifier { get; set; }
    private void TouchCanonical() => CanonicalMutationNotifier?.Invoke(Id);

    /// <summary>Avisa o índice espacial de NPCs vivos (derivado) da posição anterior sempre que
    /// <see cref="MoveTo"/> muda <see cref="CurrentLocation"/>. Mesmo molde de
    /// <see cref="CanonicalMutationNotifier"/>: um mundo dono por instância de NPC.</summary>
    [JsonIgnore]
    public Action<Npc, CellCoord>? LocationObserver { get; set; }

    /// <summary>#281 (17d): avisa o índice dos vivos (derivado) do prédio em que a pessoa estava quando ela entra, troca de prédio ou sai (quem pergunta "quem está dentro deste prédio?" sem varrer o mundo).
    /// #496: também quando ela muda de célula ou de andar dentro do mesmo prédio (o anterior é o próprio prédio): o índice guarda a extensão de quem está dentro de cada prédio.</summary>
    [JsonIgnore]
    public Action<Npc, BuildingId?>? InteriorObserver { get; set; }

    /// <summary>#921: avisa quem acompanha os vivos por cidade (índice dos vivos, ligado só pela projeção) quando o NPC muda de cidade, com a cidade de antes.</summary>
    [JsonIgnore]
    public Action<Npc, CityId>? CityObserver { get; set; }

    /// <summary>#956: avisa o índice dos vivos (derivado) quando alguém passa a conduzir este corpo ou o solta, e (#1246) quando o corpo conduzido morre: quem precisa dos corpos conduzidos não varre os vivos.</summary>
    [JsonIgnore]
    public Action<Npc>? ControllerObserver { get; set; }

    /// <summary>#1228: avisa com a casa de antes quando a pessoa troca de casa ou fica sem ela: o que tinha pousado lá sai com ela ou fica para trás.</summary>
    [JsonIgnore]
    public Action<Npc, HouseholdId?>? HouseholdObserver { get; set; }

    /// <summary>AD-197l: avisa quem acompanha os viajantes (índice dos vivos, só no passo fino) quando o NPC começa ou deixa de viajar.</summary>
    [JsonIgnore]
    public Action<Npc>? TravelObserver { get; set; }

    /// <summary>#496: avisa o índice dos vivos (derivado) da ação anterior quando a ação muda (único caminho: <see cref="SetCurrentAction"/>): ele conta, por célula e por
    /// prédio, quem está acordado, fora do turno e parado, sem varrer quem está lá.</summary>
    [JsonIgnore]
    public Action<Npc, ActionType?>? ActionObserver { get; set; }

    /// <summary>Notifica <c>(npc, saúdeAnterior)</c> quando <see cref="SetHealth"/> muda a saúde — único
    /// caminho de mutação, o que permite ao índice de vivos contar quem está em perigo sem varrer o mundo.</summary>
    [JsonIgnore]
    public Action<Npc, int>? HealthObserver { get; set; }

    /// <summary>#144 (só apresentação, fora do snapshot e do hash): com quem foi a última conversa e em que hora, para os dois aparecerem
    /// voltados um para o outro e o rastro dizer com quem.</summary>
    [JsonIgnore]
    public (NpcId With, long Tick)? LastTalk { get; set; }

    public NpcId Id { get; }

    /// <summary>Nome completo "próprio família" (AD-178). Mundo antigo pode trazer o rótulo legado <c>npc-…</c>, sem espaço.</summary>
    public string Name { get; private set; }

    /// <summary>Nome de família: a última palavra do <see cref="Name"/>; nulo no nome legado de uma palavra só (AD-178).
    /// Derivado do nome, então não pesa no snapshot.</summary>
    [JsonIgnore]
    public string? FamilyName => Name.LastIndexOf(' ') is var cut and > 0 ? Name[(cut + 1)..] : null;

    /// <summary>Nome próprio: tudo antes do nome de família (o nome inteiro, se não houver família).</summary>
    [JsonIgnore]
    public string GivenName => Name.LastIndexOf(' ') is var cut and > 0 ? Name[..cut] : Name;

    /// <summary>Troca de nome por costume (o cônjuge que adota o nome de família da outra linhagem, AD-178).</summary>
    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name não pode ser vazio", nameof(name));
        if (name == Name) return;
        Name = name;
        TouchCanonical();
    }
    public Sex Sex { get; }
    /// <summary>#63 (AD-366): anda para frente só na volta do personagem próprio que ficou fora do mundo (<see cref="ReturnToWorld"/>): a
    /// idade biológica não conta o tempo fora.</summary>
    public WorldDate BirthDate { get; private set; }
    public CultureId Culture { get; private set; }

    /// <summary>#115: a pessoa passa a se reconhecer noutra cultura (a cisão da cidade em que vive). O idioma não muda.</summary>
    public void AdoptCulture(CultureId culture)
    {
        if (Culture == culture) return;
        Culture = culture;
        TouchCanonical();
    }

    /// <summary>#115: os próprios valores, um por eixo de cultura (unidade de <c>CultureModel</c>). Nulo = mundo sem o bloco de
    /// cultura ou quem ainda não passou por uma virada de ano: omitido do snapshot. Só <c>CultureSystem</c> grava.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int[]? CultureValues { get; private set; }

    public void SetCultureValues(int[] values)
    {
        CultureValues = values;
        TouchCanonical();
    }
    public CellCoord BirthLocation { get; }
    public NpcId? MotherId { get; private set; }
    public NpcId? FatherId { get; private set; }

    /// <summary>#220 (AD-369): registra os pais de quem não tinha nenhum no registro (o fundador cujos pais o criador de personagem
    /// registra já falecidos). Só preenche o vazio: quem já tem pai ou mãe registrados não troca de genealogia.</summary>
    public void RecordParents(NpcId? motherId, NpcId? fatherId)
    {
        if (MotherId is not null || FatherId is not null)
            throw new InvalidOperationException($"NPC {Id} já tem pais registrados");
        MotherId = motherId;
        FatherId = fatherId;
        TouchCanonical();
    }

    /// <summary>#220 (AD-369): registra o pai ou a mãe que faltava (o sogro ou a sogra que o criador traz); o outro fica como está.</summary>
    public void RecordParent(Sex sex, NpcId parentId)
    {
        if ((sex == Sex.Female ? MotherId : FatherId) is not null)
            throw new InvalidOperationException($"NPC {Id} já tem {(sex == Sex.Female ? "mãe" : "pai")} registrado");
        if (sex == Sex.Female) MotherId = parentId;
        else FatherId = parentId;
        TouchCanonical();
    }

    public HouseholdId? Household { get; private set; }
    public int Health { get; private set; }
    public WorldDate? PregnantUntil { get; private set; }
    public WorldDate? DeathDate { get; private set; }

    // Necessidades lazy — canônicas no snapshot.
    public LazyNeed HungerNeed { get; private set { field = value; _bodyHoldsBefore = 0; } }
    public LazyNeed ThirstNeed { get; private set { field = value; _bodyHoldsBefore = 0; } }
    public LazyNeed SleepNeed { get; private set { field = value; _bodyHoldsBefore = 0; } }
    public LazyNeed SocialNeed { get; private set; }
    public Personality Personality { get; private set; }
    public ProfessionType Profession { get; private set; }
    public CellCoord CurrentLocation { get; private set; }
    public ActionType? CurrentAction { get; private set; }
    public long ActionStartedAtTick { get; private set; }

    /// <summary>AD-197c: milissegundo da hora em que a ação começou (0 = na hora cheia, o de sempre; só o passo fino com jogador
    /// começa ação dentro da hora). Omitido do snapshot quando 0: o mundo que anda de hora em hora tem os bytes de antes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ActionPhaseMs { get; private set; }

    /// <summary>AD-197h: a perna da viagem em curso no passo fino: para onde vai e quando chega (ms), gravada quando o viajante decide.
    /// A pose no caminho sai dela, sem refazer destino e caminho a cada tick. Fora do JSON de hora em hora.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long TravelLegEndMs { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CellCoord? TravelLegTo { get; private set; }

    public void SetTravelLeg(CellCoord to, long endMs)
    {
        if (TravelLegTo == to && TravelLegEndMs == endMs) return;
        TravelLegTo = to;
        TravelLegEndMs = endMs;
        TouchCanonical();
    }

    /// <summary>#772: o posto (célula do mundo) guardado na saída para o trabalho, no passo fino: a viagem acaba nele e a lotação já o conta.
    /// Vale até a chegada, que o ocupa, ou até a pessoa mudar de ação. Fora do JSON quando é nulo (de hora em hora, sempre).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CellCoord? TravelStand { get; private set; }

    public void SetTravelStand(CellCoord? stand)
    {
        if (TravelStand == stand) return;
        TravelStand = stand;
        TouchCanonical();
    }

    /// <summary>#614: a célula de onde o corpo partiu na viagem em curso, quando não é a do lugar em que estava (<see cref="CurrentLocation"/>): o canteiro da roça, a bancada, a
    /// cama, ou o ponto da rua em que mudou de destino. Vale só enquanto viaja, no passo fino. Fora do JSON quando nula: o mundo de hora em hora tem os bytes de antes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CellCoord? TravelFrom { get; private set; }

    /// <summary>#614: de onde a viagem em curso conta (o tempo, a pose e a rota desenhada).</summary>
    [JsonIgnore]
    public CellCoord TravelOrigin => TravelFrom ?? CurrentLocation;

    public void SetTravelFrom(CellCoord? cell)
    {
        if (cell == CurrentLocation) cell = null;
        if (TravelFrom == cell) return;
        TravelFrom = cell;
        TouchCanonical();
    }

    /// <summary>#353: o tempo de caminho que o passo de hora cheia ainda não cobrou (ms, entre −½ h e ½ h). De hora em hora a viagem
    /// ocupa as horas inteiras mais perto do caminho real somado a esta sobra; a diferença fica para a próxima ida. Assim a ida de
    /// segundos não ocupa a hora, e o tempo de caminho do mundo é o real. Omitido do snapshot quando 0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int TravelCarryMs { get; private set; }

    public void SetTravelCarryMs(int carryMs)
    {
        if (TravelCarryMs == carryMs) return;
        TravelCarryMs = carryMs;
        TouchCanonical();
    }

    /// <summary>#201: quem leva esta criança pequena agora (id), e as pequenas que esta pessoa leva. Nulos: ninguém leva ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? CarriedBy { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Family.ArmsLoad? Arms { get; private set; }

    public void SetCarriedBy(long? carrier)
    {
        if (CarriedBy == carrier) return;
        CarriedBy = carrier;
        TouchCanonical();
    }

    public void SetArms(Family.ArmsLoad? arms)
    {
        if (Arms == arms) return;
        Arms = arms;
        TouchCanonical();
    }

    /// <summary>Instante (ms) em que a ação em curso começou.</summary>
    [JsonIgnore]
    public long ActionStartedAtMs => ActionStartedAtTick * LivingWorld.Domain.Shared.WorldMillis.PerHour + ActionPhaseMs;

    /// <summary>Intent de plano persistente — granularidade de
    /// <see cref="ActionType"/> + target opcional; sobrevive além da ação imediata.</summary>
    public ActionType? CurrentIntent { get; private set; }

    /// <summary>Por que o NPC está viajando — a ação (Work, Sleep, Buy) que o refino de localização trocou por
    /// <see cref="ActionType.Travel"/>. Sem o motivo, o destino seguia uma ordem fixa (cama, trabalho,
    /// mercado) e quem saía para comprar comida no trabalho era levado para casa, e de casa ao trabalho,
    /// sem nunca chegar ao mercado. Nulo quando não viaja.</summary>
    public ActionType? TravelPurpose { get; private set; }

    public void SetTravelPurpose(ActionType? purpose)
    {
        if (TravelPurpose == purpose) return;
        TravelPurpose = purpose;
        TouchCanonical();
    }
    public long IntentStartedTick { get; private set; }
    public string? IntentTarget { get; private set; }
    public IntentStatus? IntentStatus { get; private set; }

    /// <summary>Volátil: PowerOpportunity vencedor quando
    /// <see cref="CurrentAction"/> é <see cref="ActionType.UsePower"/>. Fora do estado do NPC e do hash; o mundo salvo o leva à parte (#771).</summary>
    [JsonIgnore]
    public PendingPowerInvocation? PendingPowerInvocation { get; set; }

    public long? HungerZeroSinceTick { get; private set; }

    /// <summary>Tick da última troca de emprego (nulo = nunca trocou; o tick 0 é um tick de verdade, a passada de abertura já contrata nele): base da carência entre trocas. Nulo some do snapshot.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? LastJobChangeTick { get; private set; }

    public void MarkJobChange(long tick)
    {
        LastJobChangeTick = tick;
        TouchCanonical();
    }

    /// <summary>#449 (AD-348): o ofício que a pessoa largou na última troca por trabalho que vale mais (AD-128) ou por abrir a
    /// própria oficina; nulo = nunca trocou de ofício adulto (o ofício da juventude não é troca). Nulo some do snapshot: save antigo
    /// carrega vazio.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProfessionType? PreviousProfession { get; private set; }

    /// <summary>#449: tick em que a pessoa passou ao ofício atual (nulo junto com <see cref="PreviousProfession"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ProfessionSinceTick { get; private set; }

    /// <summary>#449 (AD-348): troca de ofício de um adulto (o emprego que vale mais, a oficina própria): guarda o ofício que deixou e
    /// quando. Como <see cref="SwitchProfession"/>, nunca toca as habilidades (a antiga fica e explica "Artesanato 90" no lavrador).
    /// Sem ofício antes (<see cref="ProfessionType.None"/>) não há "ex-" a guardar; o mesmo ofício não é troca.</summary>
    public void ChangeTrade(ProfessionType newProfession, long tick)
    {
        if (newProfession == Profession) return;
        if (Profession != ProfessionType.None)
        {
            PreviousProfession = Profession;
            ProfessionSinceTick = tick;
        }
        Profession = newProfession;
        TouchCanonical();
    }
    /// <summary>Quem conduz a escolha de ação deste NPC (um jogador, Fase 25); nulo = só o motor. Nunca um tipo de NPC
    /// à parte: o controlador troca apenas a escolha, a resolução segue a mesma. Omitido do hash enquanto nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ControllerId { get; private set; }

    /// <summary>Ação que o controlador pediu; vale no lugar da escolha autônoma até ser trocada ou limpa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ActionType? ControlledAction { get; private set; }

    /// <summary>Tick em que o jogador saiu e o NPC passou a ser dado como desaparecido (o NPC segue vivo e simulado).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? DisappearedAtTick { get; private set; }

    /// <summary>AD-196: o poder que o controlador escolheu com <see cref="ActionType.UsePower"/>; a invocação sai da mesma lista de
    /// oportunidades do motor (mesmo descritor, custo e confiabilidade). Omitido enquanto nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ControlledPowerId { get; private set; }

    /// <summary>AD-196: tick da declaração de morte presumida de quem segue vivo e desaparecido (o cenário deixa voltar). Herança,
    /// viuvez e luto já correram; voltar não os desfaz. Omitido enquanto nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? PresumedDeadAtTick { get; private set; }

    /// <summary>#63 (AD-366): o jogador que criou esta pessoa (personagem próprio, não possuído). Ao sair, ela sai do mundo
    /// (<see cref="AwaySinceMs"/>); a pessoa possuída retoma a própria vida. Omitido enquanto nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlayerCharacterOf { get; private set; }

    /// <summary>#1187: o jogador escolheu se o personagem próprio se cuida sozinho sem ordem. Nulo (omitido) = vale o padrão do mundo
    /// (<c>Players.OwnCharacterCare</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CareChoice { get; private set; }

    public void ChooseCare(bool on)
    {
        CareChoice = on;
        TouchCanonical();
    }

    /// <summary>#63 (AD-366): desde quando (ms) o personagem próprio está fora do mundo: nenhum sistema o vê (<see cref="IsAlive"/> é
    /// falso), ele não envelhece e as necessidades não andam; volta no mesmo lugar. Omitido enquanto nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? AwaySinceMs { get; private set; }

    /// <summary>#63 (AD-366): fora do mundo (personagem próprio cujo jogador saiu). Não é morte: <see cref="DeathDate"/> segue nulo.</summary>
    [JsonIgnore]
    public bool IsAway => AwaySinceMs is not null;

    /// <summary>#63: marca a pessoa como personagem próprio de <paramref name="playerId"/> (criada por ele). Nulo: deixa de ser (#690: o
    /// jogador chegou em outro corpo da mesma pessoa).</summary>
    public void MarkPlayerCharacter(string? playerId)
    {
        PlayerCharacterOf = playerId;
        TouchCanonical();
    }

    /// <summary>#63 (AD-366): o personagem próprio sai do mundo em <paramref name="nowMs"/>: solta o controlador (como o sumiço) e fica
    /// fora de toda simulação até <see cref="ReturnToWorld"/>.</summary>
    public void LeaveWorld(long nowMs, long tick)
    {
        Disappear(tick);
        AwaySinceMs = nowMs;
        LivingWorld.Domain.Population.Family.Household.TouchResidents();
        TouchCanonical();
    }

    /// <summary>#63 (AD-366): volta ao mundo em <paramref name="nowMs"/>, no mesmo lugar. O relógio do corpo não andou fora: a data de
    /// nascimento, as necessidades e a gravidez andam o tempo que ele passou fora, então idade, fome, sede, sono, companhia e
    /// semanas de gestação são as da saída. Devolve quanto tempo ficou fora (ms).</summary>
    public long ReturnToWorld(long nowMs)
    {
        if (AwaySinceMs is not { } since) return 0;
        long away = Math.Max(0, nowMs - since);
        AwaySinceMs = null;
        LivingWorld.Domain.Population.Family.Household.TouchResidents();
        if (away > 0)
        {
            BirthDate = BirthDate.AddMilliseconds(away);
            HungerNeed = Frozen(HungerNeed, since, nowMs);
            ThirstNeed = Frozen(ThirstNeed, since, nowMs);
            SleepNeed = Frozen(SleepNeed, since, nowMs);
            SocialNeed = Frozen(SocialNeed, since, nowMs);
            if (ExtraNeeds is { } extra)
                foreach (var key in extra.Keys.ToList()) extra[key] = Frozen(extra[key], since, nowMs);
            if (InnerNeeds is { } inner) (inner.SettledMs, inner.MoodMs) = (inner.SettledMs + away, inner.MoodMs + away); // #147: o tempo fora não gasta nem enche, nem pesa
            if (PregnantUntil is { } due) PregnantUntil = due.AddMilliseconds(away);
            long hours = away / LivingWorld.Domain.Shared.WorldMillis.PerHour;
            if (hours > 0 && Reproduction?.Pregnancy is { } pregnancy)
                Reproduction = Reproduction with { Pregnancy = pregnancy with { ConceivedTick = pregnancy.ConceivedTick + hours, EndTick = pregnancy.EndTick + hours } };
            if (HungerZeroSinceTick is { } zero) HungerZeroSinceTick = zero + hours;
            StepReadyAtMs = 0;
            JumpUntilMs = 0;
        }
        TouchCanonical();
        return away;
    }

    /// <summary>A necessidade com o valor que tinha em <paramref name="since"/>, ancorada em <paramref name="nowMs"/>, na mesma taxa.</summary>
    private static LazyNeed Frozen(LazyNeed need, long since, long nowMs) =>
        new(need.ValueAtMs(since), nowMs, need.DecayRatePerHour);

    /// <summary>AD-197e: modo da posse pelo controlador; nulo = comum (o de antes). Omitido enquanto nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PossessionMode? ControlMode { get; private set; }

    /// <summary>AD-197e: a pessoa presa durante a posse plena; nulo fora dela. Omitido enquanto nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaptiveMind? Captive { get; private set; }

    /// <summary>AD-197f: a disputa de vontade da posse comum (e o cansaço que fica depois dela); nulo = nunca disputou. Omitido
    /// enquanto nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WillContest? Will { get; private set; }

    public void SetWill(WillContest? will)
    {
        Will = will;
        TouchCanonical();
    }

    /// <summary>AD-197f: a vontade expulsou o controlador: o corpo volta à pessoa, que não some (ela está ali).</summary>
    public void ReleaseController()
    {
        ControllerId = null;
        ControllerObserver?.Invoke(this);
        ControlledAction = null;
        ControlledPowerId = null;
        ControlMode = null;
        Captive = null;
        WarnedNeeds = null;
        TouchCanonical();
    }

    /// <summary>AD-197e: posse plena começa (a pessoa fica presa) ou volta a comum.</summary>
    public void SetPossession(PossessionMode mode, long tick)
    {
        ControlMode = mode == PossessionMode.Full ? PossessionMode.Full : null;
        Captive = mode == PossessionMode.Full ? new CaptiveMind(tick) : null;
        TouchCanonical();
    }

    /// <summary>AD-197e: o corpo fez algo que a pessoa presa não faria; o sofrimento soma até 100.</summary>
    public void RecordCaptiveObjection(long target, int hurt, long tick)
    {
        if (Captive is not { } mind) return;
        Captive = mind with
        {
            Objections = mind.Objections + 1,
            Distress = Math.Clamp(mind.Distress + hurt, 0, 100),
            LastObjectionTarget = target,
            LastObjectionTick = tick,
        };
        TouchCanonical();
    }

    /// <summary>Progresso de desenvolvimento por eixo (Fase 21). Nulo = desenvolvimento completo: sistema inerte;
    /// <c>null</c> explícito no snapshot (não omitido): o delta binário só carrega campos presentes, e quem completa o
    /// desenvolvimento passa de objeto a nulo. Só <c>MilestoneProgressSystem</c> e o nascimento gravam.</summary>
    public DevelopmentState? Development { get; private set; }

    /// <summary>Idioma em que a pessoa foi criada (cultura de quem a criou), gravado quando o desenvolvimento se completa; nulo = o da
    /// própria <see cref="Culture"/>. Lido pelo cortejo (afinidade cultural).</summary>
    public CultureId? NativeLanguage { get; private set; }

    /// <summary>Genes de aparência (#46 fatia 2). Nulo = mundo sem <c>AppearanceRules</c>: omitido do snapshot, hash igual ao de antes.
    /// Gravado só na geração (ou autoria) e imutável depois.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Appearance? Appearance { get; private set; }

    /// <summary>Histórico reprodutivo e gravidez em curso (AD-130). Nulo = nunca concebeu: omitido do snapshot.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReproductiveState? Reproduction { get; private set; }

    /// <summary>Duração da gestação de que nasceu, em dias desde a concepção (AD-130); nulo na população inicial. Lido pela
    /// mortalidade do 1º ano (prematuridade).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? GestationAtBirthDays { get; private set; }

    /// <summary>#220 (AD-369): o bebê de colo montado no criador de personagem conta como nascido no mundo, a termo, para mamar
    /// pela regra de qualquer lactente (a mãe registrada passa a ter o parto). Só antes de entrar no mundo.</summary>
    public void RecordGestation(int days)
    {
        GestationAtBirthDays = days;
        TouchCanonical();
    }

    /// <summary>Horas somadas à idade biológica na mortalidade (transferência de anos de vida por poder); 0 = nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long LifespanOffsetHours { get; private set; }

    public void SetReproduction(ReproductiveState? state)
    {
        if (Reproduction == state) return;
        Reproduction = state;
        TouchCanonical();
    }

    /// <summary>Tick da puberdade (menarca nela, gonadarca nele; AD-139). Nulo = ainda não chegou, ou snapshot anterior (a
    /// leitura cai na idade individual sem atraso). Gravado uma vez pelo crescimento mensal.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? PubertyTick { get; private set; }

    /// <summary>Alelos de doença genética (AD-139): 2 bits por locus (0, 1 ou 2 cópias). 0 = nenhum alelo, ou fundador cujo
    /// genótipo é sorteio fixo da semente (lido por <c>Genome.Of</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public uint Genome { get; private set; }

    public void SetPuberty(long tick)
    {
        if (PubertyTick == tick) return;
        PubertyTick = tick;
        TouchCanonical();
    }

    public void SetGenome(uint genome)
    {
        if (Genome == genome) return;
        Genome = genome;
        TouchCanonical();
    }

    /// <summary>Alelos de poder (AD-156): 2 bits por locus, guardados só por quem nasceu no mundo. 0 = nenhum alelo, ou fundador
    /// cujo genótipo é sorteio fixo da semente (lido por <c>PowerGenome.Of</c>). Ausente do snapshot quando 0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ulong PowerGenome { get; private set; }

    /// <summary>#163: a ação de sempre de cada parte do dia (<see cref="LivingWorld.Domain.Cognition.Habit"/>). Ausente do snapshot quando 0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ulong Habits { get; private set; }

    /// <summary>#150: o quanto a idade e a vida já mudaram cada traço (<see cref="Population.TraitDrift"/>). <see cref="Personality"/> é sempre a de agora;
    /// a de nascimento, que os filhos herdam, é <see cref="Nature"/>. Ausente do snapshot quando 0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ulong TraitDrift { get; private set; }

    [JsonIgnore]
    public Personality Nature => Population.TraitDrift.NatureOf(Personality, TraitDrift);

    /// <summary>A personalidade mudou com a idade ou com a vida. Só <c>PersonalityMechanic</c> chama.</summary>
    public void DriftPersonality(Personality now, ulong drift)
    {
        if (now == Personality && drift == TraitDrift) return;
        if (now != Personality) Personality = now;
        TraitDrift = drift;
        TouchCanonical();
    }

    public void SetHabits(ulong habits)
    {
        if (Habits == habits) return;
        Habits = habits;
        TouchCanonical();
    }

    public void SetPowerGenome(ulong genome)
    {
        if (PowerGenome == genome) return;
        PowerGenome = genome;
        TouchCanonical();
    }

    /// <summary>#61: 32 loci que contam de que povo ela vem (2 bits cada), guardados só por quem nasceu no mundo; do fundador, lidos da semente por
    /// <c>LineageGenes.Of</c>. 0 é valor de verdade: em quem nasceu (<see cref="GestationAtBirthDays"/> presente), genes todos do alelo 0; no fundador, "leia da
    /// semente". Por isso o 0 fica fora do snapshot e volta igual, sem precisar de nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ulong LineageGenome { get; private set; }

    /// <summary>#61: a linhagem que se separou a que ela pertence. 0 é valor de verdade, a linhagem de todos, de onde as outras saíram: não quer dizer "sem
    /// linhagem". Fica fora do snapshot e volta igual, sem precisar de nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Lineage { get; private set; }

    public void SetLineage(ulong genome, int lineage)
    {
        if (LineageGenome == genome && Lineage == lineage) return;
        LineageGenome = genome;
        Lineage = lineage;
        TouchCanonical();
    }

    /// <summary>#161: o gêmeo do mesmo óvulo (mesmo sexo e mesmo genótipo). Ausente do snapshot de quem não tem.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? IdenticalTwin { get; private set; }

    public void SetIdenticalTwin(NpcId twin)
    {
        if (IdenticalTwin == twin.Value) return;
        IdenticalTwin = twin.Value;
        TouchCanonical();
    }

    /// <summary>Troca a taxa de decaimento da sede (custo basal de poder manifesto, AD-156) a partir de <paramref name="tick"/>.</summary>
    public void SetThirstDecayRate(double ratePerHour, long tick)
    {
        if (SleepRestRate > 0 && SleepThirstFactor is > 0 and < 1) ratePerHour *= SleepThirstFactor; // #279 (P1-b): a taxa pedida é a de vigília; dormindo, vale com o fator do sono (ao acordar divide por ele e volta a ela)
        if (ThirstNeed.DecayRatePerHour == ratePerHour) return;
        ThirstNeed = ThirstNeed.WithDecayRate(ratePerHour, tick);
        TouchCanonical();
    }

    public void SetGestationAtBirth(int days)
    {
        GestationAtBirthDays = days;
        TouchCanonical();
    }

    public void ShiftLifespanOffset(long hours)
    {
        if (hours == 0) return;
        LifespanOffsetHours += hours;
        TouchCanonical();
    }

    /// <summary>Quem criou a pessoa, acumulado durante a infância (AD-132); nulo fora dela, com <c>null</c> explícito no
    /// snapshot como <see cref="Development"/> (o delta binário só carrega campos presentes e a criança que vira adulta passa
    /// de objeto a nulo). Snapshot antigo, sem o campo, abre com nulo. Só <c>SkillTeachingSystem</c> grava.</summary>
    public RearingRecord? Rearing { get; private set; }

    public void SetRearing(RearingRecord? record)
    {
        if (ReferenceEquals(Rearing, record)) return;
        Rearing = record;
        TouchCanonical();
    }

    /// <summary>Fim da infância (AD-132): a personalidade adulta passa a incluir o ambiente de quem criou e o registro da
    /// criação se encerra. Única mudança de personalidade de um sistema ordinário, uma vez na vida.</summary>
    public void ConcludeRearing(Personality adult)
    {
        Personality = adult;
        Rearing = null;
        TouchCanonical();
    }

    /// <summary>Marca de um grande acontecimento na personalidade (AD-138): luto por filho ou cônjuge e traição baixam um pouco a
    /// estabilidade emocional para sempre; casar a sobe. Só <c>PsycheMechanic</c> chama, no instante do evento.</summary>
    public void ImprintPersonality(Personality changed)
    {
        if (changed == Personality) return;
        Personality = changed;
        TouchCanonical();
    }

    public void SetNativeLanguage(CultureId? culture)
    {
        if (NativeLanguage == culture) return;
        NativeLanguage = culture;
        TouchCanonical();
    }

    public void SetDevelopment(DevelopmentState? state)
    {
        if (Equals(Development, state)) return;
        Development = state;
        TouchCanonical();
    }

    public Result<Unit> Incarnate(string controllerId)
    {
        if (!IsAlive) return Result<Unit>.Fail("Npc: morto");
        if (ControllerId is not null) return Result<Unit>.Fail("Npc: já tem controlador");
        ControllerId = controllerId;
        ControllerObserver?.Invoke(this);
        DisappearedAtTick = null; // quem volta a ser conduzido deixou de estar desaparecido
        TouchCanonical();
        return Result<Unit>.Ok(Unit.Value);
    }

    public void SetControlledAction(ActionType? action, string? powerId = null)
    {
        ControlledAction = action;
        ControlledPowerId = action == ActionType.UsePower ? powerId : null;
        TouchCanonical();
    }

    /// <summary>O jogador saiu: solta o controlador e marca o desaparecimento. Não congela nem remove o NPC.</summary>
    public void Disappear(long tick)
    {
        ControllerId = null;
        ControllerObserver?.Invoke(this);
        ControlledAction = null;
        ControlledPowerId = null;
        ControlMode = null;
        Captive = null;
        WarnedNeeds = null;
        DisappearedAtTick = tick;
        TouchCanonical();
    }

    /// <summary>Alguém o reencontrou: deixa de estar desaparecido.</summary>
    public void Reappear()
    {
        DisappearedAtTick = null;
        TouchCanonical();
    }

    /// <summary>AD-196: declarado morto sem morrer (o cenário deixa o declarado voltar); segue desaparecido.</summary>
    public void MarkPresumedDead(long tick)
    {
        PresumedDeadAtTick = tick;
        TouchCanonical();
    }

    public bool IsGhost { get; private set; }

    /// <summary>Nulo enquanto <see cref="Household"/> existir. <see cref="LeaveHousehold"/>
    /// grava o timestamp quando o household deixa de existir; <see cref="JoinHousehold"/> limpa.</summary>
    public WorldDate? HomelessSince { get; private set; }

    // Saldo pessoal e vínculo empregatício.
    public Money Wallet { get; private set; }
    public WorkplaceId? Employer { get; private set; }

    // Habilidade, gene de taxa (imutável após nascimento; Personality só tem a
    // exceção explícita de autoria) e vínculo de tutoria mestre->aprendiz.
    public SkillSet Skills { get; private set; }
    public RateGene RateGene { get; }
    public NpcId? Mentor { get; private set; }

    // Genética/ambiente (imutáveis após nascimento, herdados por HeredityService),
    // cônjuge e cortejo em andamento.
    public double Vitality { get; }
    public double Upbringing { get; private set; }

    /// <summary>Só a criação adotiva (Fase 21d) a muda depois do nascimento; fora dela o valor é o herdado.</summary>
    public void SetUpbringing(double value)
    {
        value = Math.Clamp(value, 0.0, 100.0);
        if (value == Upbringing) return;
        Upbringing = value;
        TouchCanonical();
    }
    public NpcId? Spouse { get; private set; }
    public NpcId? CourtingWith { get; private set; }

    // Corpo causal (AD-134): altura, peso e músculo mudam com a idade, a comida e o trabalho (GrowthSystem, mensal).
    /// <summary>Altura em metros na idade atual.</summary>
    public double Height { get; private set; }
    /// <summary>Peso em kg na idade atual.</summary>
    public double Weight { get; private set; }
    /// <summary>Massa muscular em kg — sobe com trabalho braçal, cai sem ele, com a idade e na fome.</summary>
    public double MuscleMass { get; private set; }

    /// <summary>Valor genético aditivo da estatura, em desvios-padrão do sexo (AD-134): herdado com segregação; 0 = médio.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double StatureGene { get; private set; }

    /// <summary>Estatura adulta que o corpo ainda pode alcançar (m), já descontado o nanismo da desnutrição na infância; 0 =
    /// snapshot anterior ao AD-134 (o crescimento a deriva da altura atual).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double AdultHeight { get; private set; }

    /// <summary>Desnutrição acumulada em [0,1] (média móvel diária, 0 = bem nutrido). Lida pela mortalidade, pelo peso, pelo
    /// nanismo e pela saúde.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Undernutrition { get; private set; }

    /// <summary>Último tick em que mamou (lactente). Nulo = nunca mamou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? LastNursedTick { get; private set; }

    /// <summary>Último tick em que deu de mamar (lactante). Nulo = nunca.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? LastLactationTick { get; private set; }

    /// <summary>Dias com trabalho braçal no mês corrente; o crescimento mensal lê e zera.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int PhysicalWorkDays { get; private set; }

    public void SetBody(double height, double weight, double muscleMass)
    {
        if (Height == height && Weight == weight && MuscleMass == muscleMass) return;
        Height = height;
        Weight = weight;
        MuscleMass = muscleMass;
        TouchCanonical();
    }

    public void SetStature(double statureGene, double adultHeight)
    {
        StatureGene = statureGene;
        AdultHeight = adultHeight;
        TouchCanonical();
    }

    public void SetAdultHeight(double adultHeight)
    {
        if (AdultHeight == adultHeight) return;
        AdultHeight = adultHeight;
        TouchCanonical();
    }

    public void SetUndernutrition(double value)
    {
        value = Math.Clamp(value, 0.0, 1.0);
        if (Undernutrition == value) return;
        Undernutrition = value;
        TouchCanonical();
    }

    public void MarkNursed(long tick)
    {
        LastNursedTick = tick;
        TouchCanonical();
    }

    public void MarkLactation(long tick)
    {
        LastLactationTick = tick;
        TouchCanonical();
    }

    public void AddPhysicalWorkDay()
    {
        PhysicalWorkDays++;
        TouchCanonical();
    }

    public void ResetPhysicalWorkDays()
    {
        if (PhysicalWorkDays == 0) return;
        PhysicalWorkDays = 0;
        TouchCanonical();
    }

    /// <summary>Troca a taxa de decaimento da fome (lactação gasta mais comida) a partir de <paramref name="tick"/>.</summary>
    public void SetHungerDecayRate(double ratePerHour, long tick)
    {
        if (SleepRestRate > 0 && SleepHungerFactor is > 0 and < 1) ratePerHour *= SleepHungerFactor; // #279 (P1-b): idem a sede
        if (HungerNeed.DecayRatePerHour == ratePerHour) return;
        HungerNeed = HungerNeed.WithDecayRate(ratePerHour, tick);
        TouchCanonical();
    }

    /// <summary>Cidade onde o NPC vive — nunca "sem cidade"
    /// (todo NPC vivo tem exatamente uma). Mutável só por <see cref="JoinCity"/>.</summary>
    public CityId City { get; private set; }

    // SPEC_DEVIATION: design.md não declara este campo, mas a elegibilidade de
    // desmaterialização por ociosidade (CityRules.MaterializationIdleTicksBeforeEligible) exige
    // saber há quanto tempo o NPC está materializado — sem isso não há "ocioso" mensurável.
    // Null para todo NPC que nunca passou pelo pool agregado (seed inicial/nascimento): esses
    // nunca expiram por ociosidade (mesmo espírito de HomelessSince nulo = "nunca ficou sem
    // teto"). Só MaterializationSystem grava.

    /// <summary>Tick em que este NPC foi materializado a partir do <see
    /// cref="AggregatePopulationPool"/> da cidade.</summary>
    public long? MaterializedAtTick { get; private set; }

    /// <summary>AD-197t: tick em que chegou de fora como recém-chegado (migrante que o jogador montou no criador de personagem);
    /// nulo = nasceu ou foi povoado aqui. Omitido do snapshot quando nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ArrivedAtTick { get; private set; }

    public void MarkArrived(long tick)
    {
        ArrivedAtTick = tick;
        TouchCanonical();
    }

    /// <summary>Ocupação de interior — <c>null</c> quando o NPC está em
    /// escopo World/City. Nunca substitui <see cref="CurrentLocation"/>/<see cref="City"/>: a
    /// localização global continua a mesma independente de estar dentro de um prédio.</summary>
    public InteriorOccupancy? Interior { get; private set; }

    /// <summary>Derivado de <see cref="DeathDate"/> — <see cref="JsonIgnoreAttribute"/> pelo
    /// mesmo motivo de <see cref="Household.IsEmpty"/>: computado, e um bool solto no snapshot
    /// quebraria o mutador genérico de teste.</summary>
    [JsonIgnore]
    public bool IsAlive => DeathDate is null && AwaySinceMs is null; // #63: quem está fora do mundo não é simulado

    [JsonConstructor]
    public Npc(
        NpcId id, string name, Sex sex, WorldDate birthDate, CultureId culture, CellCoord birthLocation,
        NpcId? motherId, NpcId? fatherId, HouseholdId? household, int health,
        Personality personality, ProfessionType profession, CellCoord currentLocation,
        LazyNeed hungerNeed, LazyNeed thirstNeed, LazyNeed sleepNeed, LazyNeed socialNeed,
        ActionType? currentAction = null, long actionStartedAtTick = 0,
        long? hungerZeroSinceTick = null, WorldDate? homelessSince = null,
        WorldDate? pregnantUntil = null, WorldDate? deathDate = null,
        Money wallet = default, WorkplaceId? employer = null,
        SkillSet? skills = null, RateGene? rateGene = null, NpcId? mentor = null,
        double vitality = 50.0, double upbringing = 50.0, NpcId? spouse = null, NpcId? courtingWith = null,
        CityId city = default, long? materializedAtTick = null, InteriorOccupancy? interior = null,
        int carriedResourceId = 0, long carriedQuantity = 0, long carryCapacity = DefaultCarryCapacity,
        bool isGhost = false,
        double height = 1.70, double weight = 68.0, double muscleMass = 28.0,
        ActionType? currentIntent = null, long intentStartedTick = 0,
        string? intentTarget = null, IntentStatus? intentStatus = null, ActionType? travelPurpose = null,
        long? lastJobChangeTick = null, ProfessionType? previousProfession = null, long? professionSinceTick = null,
        string? controllerId = null, ActionType? controlledAction = null, long? disappearedAtTick = null,
        DevelopmentState? development = null, CultureId? nativeLanguage = null, Appearance? appearance = null,
        ReproductiveState? reproduction = null, int? gestationAtBirthDays = null, long lifespanOffsetHours = 0,
        RearingRecord? rearing = null,
        double statureGene = 0, double adultHeight = 0, double undernutrition = 0, long? lastNursedTick = null,
        long? lastLactationTick = null, int physicalWorkDays = 0,
        VocationState? vocation = null, UnionState? union = null,
        LivingWorld.Domain.Cognition.PsycheState? psyche = null,
        LivingWorld.Domain.Cognition.BrainState? brain = null,
        long? pubertyTick = null, uint genome = 0, bool emigrated = false, long inheritance = 0, ulong powerGenome = 0, ulong lineageGenome = 0, int lineage = 0,
        string? controlledPowerId = null, long? presumedDeadAtTick = null,
        PossessionMode? controlMode = null, CaptiveMind? captive = null, WillContest? will = null, int actionPhaseMs = 0,
        long travelLegEndMs = 0, CellCoord? travelLegTo = null, int travelCarryMs = 0, CellCoord? travelFrom = null, long? carriedBy = null, Family.ArmsLoad? arms = null, long? arrivedAtTick = null,
        long stepReadyAtMs = 0, FinePose? fine = null, long jumpUntilMs = 0, CombatState? combat = null, BodyTask? bodyTask = null,
        SortedDictionary<string, LazyNeed>? extraNeeds = null, IReadOnlyList<LivingWorld.Domain.Objects.QueuedUse>? useQueue = null,
        LivingWorld.Domain.Objects.MoodState? moods = null, double sleepRecoverPerHour = 0, double sleepRestRate = 0, double sleepHungerFactor = 0, double sleepThirstFactor = 0,
        LivingWorld.Domain.Objects.SymptomState? symptoms = null, LivingWorld.Domain.Objects.WardrobeState? wardrobe = null,
        string? playerCharacterOf = null, long? awaySinceMs = null, IReadOnlyList<NeedWarning>? warnedNeeds = null, int[]? cultureValues = null,
        IReadOnlyList<BodyHarm>? harms = null, long? identicalTwin = null, ServiceState? service = null, SocialFather? socialFather = null,
        EngagementState? engagement = null, bool? careChoice = null, CellCoord? travelStand = null, ulong habits = 0, ulong traitDrift = 0,
        LivingWorld.Domain.Behavior.Needs.NeedLevels? innerNeeds = null, LivingWorld.Domain.Cognition.Aspirations.AspirationState? aspiration = null,
        LivingWorld.Domain.Behavior.Invitation? invitation = null, PaidNight? paidNight = null, TalkState? talk = null)
    {
        Talk = talk;
        PaidNight = paidNight;
        Engagement = engagement;
        Service = service;
        SocialFather = socialFather;
        TravelStand = travelStand;
        Habits = habits;
        TraitDrift = traitDrift;
        InnerNeeds = innerNeeds;
        Aspiration = aspiration;
        CultureValues = cultureValues;
        IdenticalTwin = identicalTwin;
        CareChoice = careChoice;
        Invitation = invitation;
        PlayerCharacterOf = playerCharacterOf;
        AwaySinceMs = awaySinceMs;
        WarnedNeeds = warnedNeeds;
        Harms = harms;
        Symptoms = symptoms;
        Wardrobe = wardrobe;
        SleepRecoverPerHour = sleepRecoverPerHour;
        SleepRestRate = sleepRestRate;
        SleepHungerFactor = sleepHungerFactor;
        SleepThirstFactor = sleepThirstFactor;
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Name não pode ser vazio", nameof(name));
        if (health is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(health), health, "Health deve estar em [0,100]");
        if (deathDate is { } d && d < birthDate)
            throw new ArgumentOutOfRangeException(nameof(deathDate), deathDate, "DeathDate não pode ser anterior a BirthDate");

        Id = id;
        Name = name;
        Sex = sex;
        BirthDate = birthDate;
        Culture = culture;
        BirthLocation = birthLocation;
        MotherId = motherId;
        FatherId = fatherId;
        Household = household;
        Health = health;
        Personality = personality;
        Profession = profession;
        HungerNeed = hungerNeed;
        ThirstNeed = thirstNeed;
        SleepNeed = sleepNeed;
        SocialNeed = socialNeed;
        CurrentLocation = currentLocation;
        CurrentAction = currentAction;
        ActionStartedAtTick = actionStartedAtTick;
        ActionPhaseMs = actionPhaseMs;
        TravelLegEndMs = travelLegEndMs;
        TravelLegTo = travelLegTo;
        TravelCarryMs = travelCarryMs;
        TravelFrom = travelFrom;
        CarriedBy = carriedBy;
        Arms = arms;
        StepReadyAtMs = stepReadyAtMs;
        Fine = fine;
        JumpUntilMs = jumpUntilMs;
        Combat = combat;
        BodyTask = bodyTask;
        ExtraNeeds = extraNeeds;
        UseQueue = useQueue;
        Moods = moods;
        TravelPurpose = travelPurpose;
        CurrentIntent = currentIntent;
        IntentStartedTick = intentStartedTick;
        IntentTarget = intentTarget;
        IntentStatus = intentStatus;
        HungerZeroSinceTick = hungerZeroSinceTick;
        LastJobChangeTick = lastJobChangeTick;
        PreviousProfession = previousProfession;
        ProfessionSinceTick = professionSinceTick;
        ControllerId = controllerId;
        ControlledAction = controlledAction;
        DisappearedAtTick = disappearedAtTick;
        ControlledPowerId = controlledPowerId;
        PresumedDeadAtTick = presumedDeadAtTick;
        ControlMode = controlMode;
        Captive = captive;
        Will = will;
        Development = development;
        NativeLanguage = nativeLanguage;
        Appearance = appearance;
        Reproduction = reproduction;
        GestationAtBirthDays = gestationAtBirthDays;
        LifespanOffsetHours = lifespanOffsetHours;
        Rearing = rearing;
        Vocation = vocation;
        Union = union;
        Psyche = psyche;
        Brain = brain;
        PubertyTick = pubertyTick;
        Genome = genome;
        PowerGenome = powerGenome;
        LineageGenome = lineageGenome;
        Lineage = lineage;
        Emigrated = emigrated;
        Inheritance = Math.Max(0, inheritance);
        IsGhost = isGhost;
        HomelessSince = homelessSince;
        PregnantUntil = pregnantUntil;
        DeathDate = deathDate;
        Wallet = wallet;
        Employer = employer;
        Skills = skills ?? SkillSet.Empty;
        RateGene = rateGene ?? new RateGene(1.0);
        Mentor = mentor;
        Vitality = Math.Clamp(vitality, 0.0, 100.0);
        Upbringing = Math.Clamp(upbringing, 0.0, 100.0);
        Spouse = spouse;
        CourtingWith = courtingWith;
        City = city;
        MaterializedAtTick = materializedAtTick;
        ArrivedAtTick = arrivedAtTick;
        Interior = interior;
        CarriedResourceId = carriedResourceId;
        CarriedQuantity = carriedQuantity;
        CarryCapacity = carryCapacity > 0 ? carryCapacity : DefaultCarryCapacity;
        Height = height;
        Weight = weight;
        MuscleMass = muscleMass;
        StatureGene = statureGene;
        AdultHeight = adultHeight;
        Undernutrition = Math.Clamp(undernutrition, 0.0, 1.0);
        LastNursedTick = lastNursedTick;
        LastLactationTick = lastLactationTick;
        PhysicalWorkDays = physicalWorkDays;
    }

    public Npc(
        NpcId id, string name, Sex sex, WorldDate birthDate, CultureId culture, CellCoord birthLocation,
        NpcId? motherId, NpcId? fatherId, HouseholdId? household, int health,
        Personality personality, ProfessionType profession, CellCoord currentLocation,
        int hunger = 100, int thirst = 100, int sleep = 100, int social = 100,
        ActionType? currentAction = null, long actionStartedAtTick = 0,
        long? hungerZeroSinceTick = null, WorldDate? homelessSince = null,
        WorldDate? pregnantUntil = null, WorldDate? deathDate = null,
        Money wallet = default, WorkplaceId? employer = null,
        SkillSet? skills = null, RateGene? rateGene = null, NpcId? mentor = null,
        double vitality = 50.0, double upbringing = 50.0, NpcId? spouse = null, NpcId? courtingWith = null,
        CityId city = default, long? materializedAtTick = null, InteriorOccupancy? interior = null,
        int carriedResourceId = 0, long carriedQuantity = 0, long carryCapacity = DefaultCarryCapacity,
        bool isGhost = false,
        double height = 1.70, double weight = 68.0, double muscleMass = 28.0,
        ActionType? currentIntent = null, long intentStartedTick = 0,
        string? intentTarget = null, IntentStatus? intentStatus = null, Appearance? appearance = null)
        : this(
            id, name, sex, birthDate, culture, birthLocation, motherId, fatherId, household, health,
            personality, profession, currentLocation,
            LazyNeed.Initial(hunger, 0, 0), LazyNeed.Initial(thirst, 0, 0), LazyNeed.Initial(sleep, 0, 0), LazyNeed.Initial(social, 0, 0),
            currentAction, actionStartedAtTick, hungerZeroSinceTick, homelessSince, pregnantUntil, deathDate,
            wallet, employer, skills, rateGene, mentor, vitality, upbringing, spouse, courtingWith, city, materializedAtTick, interior,
            carriedResourceId, carriedQuantity, carryCapacity, isGhost, height, weight, muscleMass,
            currentIntent, intentStartedTick, intentTarget, intentStatus, appearance: appearance)
    {
    }

    /// <summary>Atualiza <see cref="MuscleMass"/> (trabalho pesado / clamp do chamador via
    /// <see cref="BodyRules"/>). Touch canônico — entra no hash do snapshot.</summary>
    public void SetMuscleMass(double value)
    {
        MuscleMass = value;
        TouchCanonical();
    }

    /// <summary>Recurso carregado em trânsito. Zero significa as mãos
    /// vazias — água/comida só entram no estoque alvo depois da entrega.</summary>
    public int CarriedResourceId { get; private set; }
    public long CarriedQuantity { get; private set; }

    /// <summary>Teto base de carga. Poder <c>attribute.strength</c> multiplica na simulação, sem gravar o produto no NPC.</summary>
    public const long DefaultCarryCapacity = 10;
    public long CarryCapacity { get; private set; }

    public bool IsCarrying => CarriedQuantity > 0;

    public Result<Unit> PickUp(ResourceType resource, long quantity) =>
        PickUp(resource, quantity, CarryCapacity);

    public Result<Unit> PickUp(ResourceType resource, long quantity, long capacity)
    {
        if (quantity <= 0) return Result<Unit>.Fail("CarriedQuantity: deve ser > 0");
        if (IsCarrying) return Result<Unit>.Fail("carry: NPC já transporta um recurso");
        if (quantity > capacity) return Result<Unit>.Fail("carry: excede capacidade");
        CarriedResourceId = resource.Id;
        CarriedQuantity = quantity;
        TouchCanonical();
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>#243: junta <paramref name="quantity"/> ao que já leva nas mãos, se for o mesmo recurso e couber em <paramref name="capacity"/>
    /// (mãos vazias: pega como <see cref="PickUp(ResourceType, long, long)"/>). O corte entrega a madeira unidade a unidade.</summary>
    public Result<Unit> AddCarried(ResourceType resource, long quantity, long capacity)
    {
        if (!IsCarrying) return PickUp(resource, quantity, capacity);
        if (CarriedResourceId != resource.Id) return Result<Unit>.Fail("carry: NPC já transporta outro recurso");
        if (quantity <= 0 || CarriedQuantity + quantity > capacity) return Result<Unit>.Fail("carry: excede capacidade");
        CarriedQuantity += quantity;
        TouchCanonical();
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>AD-195: larga o que leva nas mãos (no lote da obra, no chão) e diz o que era; mãos vazias = (0, 0).</summary>
    public (int ResourceId, long Quantity) TakeCarried()
    {
        if (!IsCarrying) return (0, 0);
        var taken = (CarriedResourceId, CarriedQuantity);
        CarriedResourceId = 0;
        CarriedQuantity = 0;
        TouchCanonical();
        return taken;
    }

    public Result<Unit> GiveCarriedTo(Household household)
    {
        if (!IsCarrying) return Result<Unit>.Fail("carry: nada em trânsito");
        household.Deposit(new ResourceType(CarriedResourceId), CarriedQuantity);
        CarriedResourceId = 0;
        CarriedQuantity = 0;
        TouchCanonical();
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>Idade derivada de <paramref name="now"/> — nunca incrementada por sistema
    /// nenhum (idade responde ao relógio). Congela na morte.</summary>
    public int AgeYears(WorldDate now)
    {
        var end = DeathDate ?? now;
        long hours = end.TotalHours - BirthDate.TotalHours;
        return (int)(hours / BirthDate.Calendar.HoursPerYear);
    }

    public void Die(WorldDate deathDate)
    {
        if (!IsAlive)
            throw new InvalidOperationException($"NPC {Id} já está morto");
        if (deathDate < BirthDate)
            throw new ArgumentOutOfRangeException(nameof(deathDate), deathDate, "DeathDate não pode ser anterior a BirthDate");
        DeathDate = deathDate;
        if (ControllerId is not null) ControllerObserver?.Invoke(this);
        Memo = null; // o que a simulação guardava do dia de quem vivia
        LivingWorld.Domain.Population.Family.Household.TouchResidents();
        TouchCanonical();
    }

    /// <summary>#217: volta da morte com <paramref name="health"/> de saúde. O relógio do corpo não andou enquanto esteve morto (a data de
    /// nascimento anda o tempo morto, como em <see cref="ReturnToWorld"/>), e o corpo refeito não traz a fome, a sede, o cansaço nem a
    /// desnutrição que o mataram abaixo dessa saúde. A gravidez não volta. Só o motor chama.</summary>
    public void Revive(WorldDate now, int health)
    {
        if (DeathDate is not { } died || Emigrated) throw new InvalidOperationException($"NPC {Id} não está morto");
        DeathDate = null;
        IsGhost = false;
        long since = died.TotalMilliseconds, nowMs = now.TotalMilliseconds;
        BirthDate = BirthDate.AddMilliseconds(Math.Max(0, nowMs - since));
        LazyNeed Remade(LazyNeed need) => new(Math.Max(health, need.ValueAtMs(since)), nowMs, need.DecayRatePerHour);
        HungerNeed = Remade(HungerNeed);
        ThirstNeed = Remade(ThirstNeed);
        SleepNeed = Remade(SleepNeed);
        SocialNeed = Remade(SocialNeed);
        if (ExtraNeeds is { } extra)
            foreach (var key in extra.Keys.ToList()) extra[key] = Remade(extra[key]);
        HungerZeroSinceTick = null;
        Undernutrition = Math.Min(Undernutrition, (100 - health) / 100.0);
        PregnantUntil = null;
        if (Reproduction?.Pregnancy is not null) Reproduction = Reproduction with { Pregnancy = null };
        StepReadyAtMs = 0;
        JumpUntilMs = 0;
        if (HealthCeiling() < health) // #1158: a saúde máxima perdida encolhe até caber; cada dano segue sarando no ritmo dele
        {
            long lost = Harms!.Where(h => h.Kind == BodyHarm.Health).Sum(h => h.LostMilli), fits = (100 - health) * 1000L;
            SetHarms([.. Harms!.Select(h => h.Kind == BodyHarm.Health ? h with { LostMilli = h.LostMilli * fits / lost } : h).Where(h => h.LostMilli > 0)]);
        }
        SetHealth(health);
    }

    /// <summary>#217: o corpo não envelheceu <paramref name="hours"/> horas: a data de nascimento anda com ele, e tudo que lê a idade
    /// (fase da vida, fisiologia, risco de morte) vê a mesma idade.</summary>
    public void HoldAge(long hours)
    {
        if (hours <= 0) return;
        BirthDate = BirthDate.AddMilliseconds(hours * WorldMillis.PerHour);
        TouchCanonical();
    }

    /// <summary>Saiu do mundo simulado como emigrante (AD-145): <see cref="DeathDate"/> marca o dia da partida e a pessoa deixa de
    /// ser simulada como qualquer ausente, mas não morreu. Omitido do snapshot enquanto falso.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Emigrated { get; private set; }

    /// <summary>Moeda recebida de herança que ainda não foi posta num negócio (AD-152): diz de onde veio o capital de quem abre a
    /// própria oficina. Só conta: a moeda mesma está na <see cref="Wallet"/>. Omitido do snapshot enquanto zero.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Inheritance { get; private set; }

    public void NoteInheritance(long amount)
    {
        if (amount <= 0) return;
        Inheritance += amount;
        TouchCanonical();
    }

    /// <summary>A parte herdada que foi para um negócio; nunca abaixo de zero.</summary>
    public void SpendInheritance(long amount)
    {
        if (amount <= 0 || Inheritance == 0) return;
        Inheritance = Math.Max(0, Inheritance - amount);
        TouchCanonical();
    }

    /// <summary>Partida para fora do mundo simulado (AD-145). Só <c>EmigrationSystem</c> chama.</summary>
    public void LeaveWorld(WorldDate date)
    {
        Die(date);
        Emigrated = true;
        TouchCanonical();
    }

    /// <summary>#165: o banido volta ao mundo (escondido na casa dos seus): deixa de contar como ausente, com fome, sede e sono de quem andou.
    /// Só vale para quem saiu vivo (<see cref="Emigrated"/>); quem morreu não volta. Devolve se voltou.</summary>
    public bool ReturnFromExile(CellCoord at, int needs, long tick)
    {
        if (DeathDate is null || !Emigrated) return false;
        ReleaseController(); // um mundo gravado antes de o banimento soltar quem conduzia
        DeathDate = null;
        Emigrated = false;
        Employer = null;
        CourtingWith = null;
        SetHunger(needs, tick);
        SetThirst(needs, tick);
        SetSleep(needs, tick);
        MoveTo(at, tick);
        TouchCanonical();
        return true;
    }

    /// <summary>#217: o fantasma partiu; a pessoa segue morta.</summary>
    public void DepartAsGhost()
    {
        IsGhost = false;
        TouchCanonical();
    }

    public void BecomeGhost()
    {
        IsGhost = true;
        TouchCanonical();
    }

    public void JoinHousehold(HouseholdId household)
    {
        var before = Household;
        Household = household;
        HomelessSince = null;
        TouchCanonical();
        if (before != household) HouseholdObserver?.Invoke(this, before);
    }

    /// <summary>Limpa a referência quando o household deixa de existir (dissolvido) — nunca
    /// deixa <see cref="Household"/> apontando para um id removido do mundo (sweep referencial).
    /// Enquanto o household ainda existir, a referência do NPC morto permanece: é
    /// residência histórica válida, não ponteiro solto. Marca <see cref="HomelessSince"/>
    /// no momento exato em que a referência é limpa.</summary>
    public void LeaveHousehold(WorldDate now)
    {
        var before = Household;
        Household = null;
        HomelessSince = now;
        TouchCanonical();
        if (before is not null) HouseholdObserver?.Invoke(this, before);
    }

    /// <summary>#270: quanto o sono sobe por hora enquanto a pessoa dorme (0 = o jeito antigo: o sono sobe de uma vez ao fim da ação). Vem do cenário (<c>SleepRecoverPerHour</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double SleepRecoverPerHour { get; private set; }

    /// <summary>#279 (P2.6): o metabolismo do sono: enquanto dorme, a fome e a sede caem neste fator da taxa de sempre (0 = sem mudança; o cenário diz, <c>SleepHungerFactor</c>/<c>SleepThirstFactor</c>). Ao acordar a taxa volta (divide pelo mesmo fator).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double SleepHungerFactor { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double SleepThirstFactor { get; private set; }

    /// <summary>#279 (P1-b): a taxa de queda de <paramref name="need"/> (<c>hunger</c>/<c>thirst</c>) de vigília: a de agora, sem o fator do sono se a pessoa dorme. Quem projeta o que cai fora de casa (turno, antecipação) usa esta, não a de agora.</summary>
    public double AwakeDecayRate(string need, double currentRate) => SleepRestRate > 0 ? need switch
    {
        "hunger" when SleepHungerFactor is > 0 and < 1 => currentRate / SleepHungerFactor,
        "thirst" when SleepThirstFactor is > 0 and < 1 => currentRate / SleepThirstFactor,
        "sleep" => SleepRestRate,
        _ => currentRate,
    } : currentRate;

    /// <summary>#270: a taxa de queda do sono guardada enquanto ele sobe (dormindo); volta quando a pessoa acorda. 0 fora do sono.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double SleepRestRate { get; private set; }

    /// <summary>#273: o quanto a cama da casa acelera o sono desta noite (1 = a cama de sempre). Quem começa o sono diz o fator logo antes de trocar a ação; vale uma vez só (a taxa fica guardada no próprio <see cref="SleepNeed"/>).</summary>
    private double _sleepFactor = 1;

    public void PrepareSleep(double factor) => _sleepFactor = factor > 0 ? factor : 1;

    /// <summary>#270: a ação mudou de/para Sleep: a taxa do sono vira negativa (sobe aos poucos) enquanto dorme e volta à queda de sempre ao acordar. O valor de agora é preservado.</summary>
    private void SwitchSleepRate(bool sleeping, long ms)
    {
        if (sleeping && SleepNeed.DecayRatePerHour > 0)
        {
            SleepRestRate = SleepNeed.DecayRatePerHour;
            SleepNeed = SleepNeed.WithDecayRateAtMs(-SleepRecoverPerHour * _sleepFactor, ms);
            _sleepFactor = 1;
            if (SleepHungerFactor is > 0 and < 1) HungerNeed = HungerNeed.WithDecayRateAtMs(HungerNeed.DecayRatePerHour * SleepHungerFactor, ms);
            if (SleepThirstFactor is > 0 and < 1) ThirstNeed = ThirstNeed.WithDecayRateAtMs(ThirstNeed.DecayRatePerHour * SleepThirstFactor, ms);
        }
        else if (!sleeping && SleepNeed.DecayRatePerHour < 0)
        {
            SleepNeed = SleepNeed.WithDecayRateAtMs(SleepRestRate, ms);
            SleepRestRate = 0;
            if (SleepHungerFactor is > 0 and < 1) HungerNeed = HungerNeed.WithDecayRateAtMs(HungerNeed.DecayRatePerHour / SleepHungerFactor, ms);
            if (SleepThirstFactor is > 0 and < 1) ThirstNeed = ThirstNeed.WithDecayRateAtMs(ThirstNeed.DecayRatePerHour / SleepThirstFactor, ms);
        }
    }

    public void ConfigureNeedDecay(NeedsRules rules, long tick)
    {
        SleepRecoverPerHour = rules.SleepRecoverPerHour;
        SleepRestRate = 0;
        SleepHungerFactor = rules.SleepHungerFactor;
        SleepThirstFactor = rules.SleepThirstFactor;
        HungerNeed = HungerNeed.WithDecayRate(rules.HungerDecayPerHour, tick);
        ThirstNeed = ThirstNeed.WithDecayRate(rules.ThirstDecayPerHour, tick);
        SleepNeed = SleepNeed.WithDecayRate(rules.SleepDecayPerHour, tick);
        SocialNeed = SocialNeed.WithDecayRate(rules.SocialDecayPerHour, tick);
        TouchCanonical();
    }

    /// <summary>#323: a taxa de queda de vigília da fome ou do sono (<c>hunger</c>/<c>sleep</c>) passa a <paramref name="awakeRate"/>: a gravidez cansa e abre o apetite. Dormindo, a do sono fica guardada
    /// para o acordar e a da fome entra já com o fator do sono. O valor de agora é preservado; outra necessidade não muda.</summary>
    public void SetAwakeDecayRate(string need, double awakeRate, long ms)
    {
        bool asleep = SleepRestRate > 0;
        switch (need)
        {
            case "sleep" when asleep: SleepRestRate = awakeRate; break;
            case "sleep": SleepNeed = SleepNeed.WithDecayRateAtMs(awakeRate, ms); break;
            case "hunger": HungerNeed = HungerNeed.WithDecayRateAtMs(asleep && SleepHungerFactor is > 0 and < 1 ? awakeRate * SleepHungerFactor : awakeRate, ms); break;
            default: return;
        }

        TouchCanonical();
    }

    public int HungerAt(long tick) => NeedAsInt(HungerNeed, tick);
    public int ThirstAt(long tick) => NeedAsInt(ThirstNeed, tick);
    public int SleepAt(long tick) => NeedAsInt(SleepNeed, tick);
    public int SocialAt(long tick) => NeedAsInt(SocialNeed, tick);

    /// <summary>Valor materializado no tick da última escrita (compat de testes legados).</summary>
    [JsonIgnore] public int Hunger => NeedAsInt(HungerNeed, HungerNeed.TickOfLastEvent);
    [JsonIgnore] public int Thirst => NeedAsInt(ThirstNeed, ThirstNeed.TickOfLastEvent);
    [JsonIgnore] public int Sleep => NeedAsInt(SleepNeed, SleepNeed.TickOfLastEvent);
    [JsonIgnore] public int Social => NeedAsInt(SocialNeed, SocialNeed.TickOfLastEvent);

    private static int NeedAsInt(LazyNeed need, long tick) =>
        (int)Math.Round(need.ValueAt(tick), MidpointRounding.AwayFromZero);

    /// <summary>#1158: os danos que ficaram no corpo; nulo = nenhum. Omitido enquanto nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<BodyHarm>? Harms { get; private set; }

    /// <summary>Quanto resta da saúde máxima ou de um sentido (0 a 100).</summary>
    public int Left(string kind)
    {
        long lost = 0;
        for (int i = 0; Harms is not null && i < Harms.Count; i++)
            if (Harms[i].Kind == kind) lost += Harms[i].LostMilli;
        return (int)Math.Clamp(100 - lost / 1000, 0, 100);
    }

    /// <summary>A saúde que o corpo ainda pode ter.</summary>
    public int HealthCeiling() => Left(BodyHarm.Health);

    /// <summary>Troca os danos que ficaram; a saúde cai para o que ainda cabe.</summary>
    public void SetHarms(IReadOnlyList<BodyHarm>? harms)
    {
        Harms = harms is { Count: > 0 } ? harms : null;
        if (Health > HealthCeiling()) SetHealth(HealthCeiling());
        else TouchCanonical();
    }

    public void SetHealth(int health)
    {
        int previous = Health;
        Health = Math.Clamp(health, 0, Harms is null ? 100 : HealthCeiling());
        if (previous != Health)
            HealthObserver?.Invoke(this, previous);
        TouchCanonical();
    }

    public void SetHunger(int hunger, long tick = 0)
    {
        HungerNeed = HungerNeed.WithValue(hunger, tick);
        TouchCanonical();
    }

    public void SetThirst(int thirst, long tick = 0)
    {
        ThirstNeed = ThirstNeed.WithValue(thirst, tick);
        TouchCanonical();
    }

    public void SetSleep(int sleep, long tick = 0)
    {
        SleepNeed = SleepNeed.WithValue(sleep, tick);
        TouchCanonical();
    }

    /// <summary>AD-197j: instante (ms) em que o corpo conduzido pelo jogador termina o passo em curso e pode dar o próximo. Omitido
    /// enquanto 0 (quem nunca foi conduzido passo a passo).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long StepReadyAtMs { get; private set; }

    /// <summary>AD-197j: o passo dado agora termina em <paramref name="readyAtMs"/> e gasta <paramref name="sleepCost"/> do sono
    /// (energia) além do desgaste de sempre.</summary>
    public void Step(long readyAtMs, double sleepCost, long nowMs)
    {
        StepReadyAtMs = readyAtMs;
        if (sleepCost > 0) SleepNeed = SleepNeed.WithValueAtMs(Math.Max(0, SleepNeed.ValueAtMs(nowMs) - sleepCost), nowMs);
        TouchCanonical();
    }

    /// <summary>AD-197u: instante (ms) em que o corpo conduzido pelo jogador volta ao chão depois de um pulo; antes dele não pula de
    /// novo. Omitido enquanto 0 (quem nunca pulou).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long JumpUntilMs { get; private set; }

    /// <summary>AD-197u: o corpo pulou: fica no ar até <paramref name="untilMs"/> e gasta <paramref name="sleepCost"/> do sono.</summary>
    public void Jump(long untilMs, double sleepCost, long nowMs)
    {
        JumpUntilMs = untilMs;
        if (sleepCost > 0) SleepNeed = SleepNeed.WithValueAtMs(Math.Max(0, SleepNeed.ValueAtMs(nowMs) - sleepCost), nowMs);
        TouchCanonical();
    }

    /// <summary>#241: a tarefa em curso que ocupa o corpo do jogador (cortar madeira...). Nula enquanto nunca houve; vencida (agora ≥
    /// <c>UntilMs</c>) vale como livre.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BodyTask? BodyTask { get; private set; }

    /// <summary>#1450: a conversa em curso (ou como a última acabou). Nula enquanto nunca houve.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TalkState? Talk { get; private set; }

    public void SetTalk(TalkState? talk)
    {
        if (Talk == talk) return;
        Talk = talk;
        TouchCanonical();
    }

    public void SetBodyTask(BodyTask? task)
    {
        BodyTask = task;
        TouchCanonical();
    }

    /// <summary>#255: as necessidades do catálogo do cenário (higiene, diversão, bexiga...), por id, no mesmo molde preguiçoso das de sempre
    /// (<see cref="LazyNeed"/>: nada escrito por tick). Nulo enquanto o cenário não declara nenhuma (fora do snapshot e do hash).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SortedDictionary<string, LazyNeed>? ExtraNeeds { get; private set; }

    public void SetExtraNeed(string id, LazyNeed need)
    {
        (ExtraNeeds ??= new SortedDictionary<string, LazyNeed>(StringComparer.Ordinal))[id] = need;
        TouchCanonical();
    }

    /// <summary>#147 (custo): o que a simulação já calculou desta pessoa e segue valendo; derivado, fora do snapshot e do hash.</summary>
    [JsonIgnore]
    public object? Memo { get; set; }

    /// <summary>#147: os níveis das necessidades de dentro (segurança, pertencer, estima...) do catálogo do cenário (<c>NeedCatalog</c>), acertados quando a
    /// pessoa desperta. Nulo sem catálogo ou antes da idade (fora do snapshot e do hash).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Behavior.Needs.NeedLevels? InnerNeeds { get; private set; }

    public void SetInnerNeeds(LivingWorld.Domain.Behavior.Needs.NeedLevels? levels)
    {
        InnerNeeds = levels;
        TouchCanonical();
    }

    /// <summary>#147: os níveis foram reescritos no lugar (o acerto não aloca): avisa quem guarda o hash.</summary>
    public void InnerNeedsSettled() => TouchCanonical();

    /// <summary>#148: o que ela persegue e quando torna a pesar a vida. Nulo enquanto nunca pesou (fora do snapshot e do hash).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Cognition.Aspirations.AspirationState? Aspiration { get; private set; }

    public void SetAspiration(LivingWorld.Domain.Cognition.Aspirations.AspirationState state)
    {
        Aspiration = state;
        TouchCanonical();
    }

    /// <summary>#262: momentos vivos, desejos ativos e pontos de satisfação (catálogo de humor do cenário). Nulo enquanto nada aconteceu (fora do snapshot e do hash).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Objects.MoodState? Moods { get; private set; }

    public void SetMoods(LivingWorld.Domain.Objects.MoodState? state)
    {
        Moods = state;
        TouchCanonical();
    }

    /// <summary>#320: os episódios de sintoma em curso e os desmaios recentes (catálogo <c>Symptoms</c> do cenário). Nulo enquanto nada aconteceu (fora do snapshot e do hash).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Objects.SymptomState? Symptoms { get; private set; }

    public void SetSymptoms(LivingWorld.Domain.Objects.SymptomState? state)
    {
        Symptoms = state is { IsEmpty: false } ? state : null;
        TouchCanonical();
    }

    /// <summary>#316: o guarda-roupa da pessoa (as peças, onde cada uma está, a que ela veste) pelo catálogo <c>Clothes</c> do cenário. Nulo sem o catálogo (fora do snapshot e do hash).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Objects.WardrobeState? Wardrobe { get; private set; }

    public void SetWardrobe(LivingWorld.Domain.Objects.WardrobeState? state)
    {
        Wardrobe = state;
        TouchCanonical();
    }

    /// <summary>#255: a fila de ações do corpo conduzido (até <see cref="MaxUseQueue"/>): a próxima começa quando a atual termina.</summary>
    public const int MaxUseQueue = 4;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<LivingWorld.Domain.Objects.QueuedUse>? UseQueue { get; private set; }

    public void SetUseQueue(IReadOnlyList<LivingWorld.Domain.Objects.QueuedUse>? queue)
    {
        UseQueue = queue is { Count: > 0 } ? queue : null;
        TouchCanonical();
    }

    /// <summary>#255: ajusta uma das quatro necessidades de sempre pelo id (<c>hunger</c>, <c>thirst</c>, <c>sleep</c>, <c>social</c>) no instante <paramref name="ms"/>.</summary>
    public bool SetBuiltinNeedAtMs(string id, double value, long ms)
    {
        switch (id)
        {
            case "hunger": HungerNeed = HungerNeed.WithValueAtMs(value, ms); break;
            case "thirst": ThirstNeed = ThirstNeed.WithValueAtMs(value, ms); break;
            case "sleep": SleepNeed = SleepNeed.WithValueAtMs(value, ms); break;
            case "social": SocialNeed = SocialNeed.WithValueAtMs(value, ms); break;
            default: return false;
        }
        TouchCanonical();
        return true;
    }

    /// <summary>#255: o valor de uma das de sempre pelo id, no instante <paramref name="ms"/>; nulo se o id não é uma delas.</summary>
    public double? BuiltinNeedAtMs(string id, long ms) => id switch
    {
        "hunger" => HungerNeed.ValueAtMs(ms),
        "thirst" => ThirstNeed.ValueAtMs(ms),
        "sleep" => SleepNeed.ValueAtMs(ms),
        "social" => SocialNeed.ValueAtMs(ms),
        _ => null,
    };

    /// <summary>#958: as necessidades críticas de que o jogador já foi avisado neste cruzamento da linha (ordem do id), com o corpo sem se cuidar sozinho. Só do corpo conduzido; nulo = nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<NeedWarning>? WarnedNeeds { get; private set; }

    public void WarnNeed(string need, bool harms)
    {
        WarnedNeeds = [.. (WarnedNeeds ?? []).Where(w => w.Need != need).Append(new NeedWarning(need, harms)).OrderBy(w => w.Need, StringComparer.Ordinal)];
        TouchCanonical();
    }

    public void ForgetNeedWarning(string need)
    {
        if (WarnedNeeds is not { } warned || !warned.Any(w => w.Need == need)) return;
        WarnedNeeds = warned.Count == 1 ? null : [.. warned.Where(w => w.Need != need)];
        TouchCanonical();
    }

    /// <summary>#234: o estado de combate (recarga do golpe, guarda, reação e revide pendente). Nulo enquanto a pessoa nunca lutou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CombatState? Combat { get; private set; }

    public void SetCombat(CombatState? state)
    {
        Combat = state;
        TouchCanonical();
    }

    /// <summary>AD-197k: a posição fina do corpo conduzido pelo jogador dentro da grade (milésimos de célula, absolutos), o rumo em que
    /// anda (milésimos, −1000..1000) e o instante dela. A célula, a parede, a porta e a ocupação seguem vindo da grade
    /// (<see cref="CurrentLocation"/>). Omitida enquanto nula (quem nunca andou solto).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FinePose? Fine { get; private set; }

    public void SetFine(FinePose? pose)
    {
        Fine = pose;
        TouchCanonical();
    }

    public void SetSocial(int social, long tick = 0)
    {
        SocialNeed = SocialNeed.WithValue(social, tick);
        TouchCanonical();
    }

    /// <summary>Atualiza o local corrente do NPC. <paramref name="tick"/> é aceito para
    /// manter a assinatura pedida pelo design — nenhum sistema atual consome esse valor
    /// ainda (deslocamento com custo vem depois).</summary>
    public void MoveTo(CellCoord destination, long tick)
    {
        var previous = CurrentLocation;
        CurrentLocation = destination;
        TravelFrom = null;
        if (previous != destination)
            LocationObserver?.Invoke(this, previous);
        TouchCanonical();
    }

    public void SetCurrentAction(ActionType action, long tick) => SetCurrentActionCore(action, tick, LivingWorld.Domain.Shared.WorldMillis.FromHours(tick));

    private void SetCurrentActionCore(ActionType action, long tick, long atMs)
    {
        bool wasTravelling = CurrentAction == ActionType.Travel;
        if (SleepRecoverPerHour > 0 && (action == ActionType.Sleep) != (CurrentAction == ActionType.Sleep)) SwitchSleepRate(action == ActionType.Sleep, atMs);
        var previousAction = CurrentAction;
        CurrentAction = action;
        if (TravelObserver is not null && wasTravelling != (action == ActionType.Travel)) TravelObserver(this);
        if (previousAction != action) ActionObserver?.Invoke(this, previousAction);
        ActionStartedAtTick = tick;
        ActionPhaseMs = 0;
        TravelLegEndMs = 0;
        TravelLegTo = null;
        TravelStand = null; // #772: quem muda de rumo devolve o posto guardado
        TravelFrom = null;
        if (action != ActionType.Travel)
            TravelPurpose = null;
        if (action != ActionType.UsePower)
            PendingPowerInvocation = null;
        TouchCanonical();
    }

    /// <summary>AD-197c: a ação começa no instante <paramref name="atMs"/> (dentro da hora, no passo fino).</summary>
    public void SetCurrentActionAtMs(ActionType action, long atMs)
    {
        long hour = LivingWorld.Domain.Shared.WorldMillis.ToHourFloor(atMs);
        SetCurrentActionCore(action, hour, atMs);
        ActionPhaseMs = (int)(atMs - hour * LivingWorld.Domain.Shared.WorldMillis.PerHour);
    }

    /// <summary>Inicia ou substitui o intent de plano — status sempre Active.</summary>
    public void SetIntent(ActionType intent, long tick, string? target = null)
    {
        CurrentIntent = intent;
        IntentStartedTick = tick;
        IntentTarget = target;
        IntentStatus = global::LivingWorld.Domain.Behavior.IntentStatus.Active;
        TouchCanonical();
    }

    /// <summary>Active → Completed (objetivo atingido).</summary>
    public void CompleteIntent()
    {
        if (IntentStatus != global::LivingWorld.Domain.Behavior.IntentStatus.Active) return;
        IntentStatus = global::LivingWorld.Domain.Behavior.IntentStatus.Completed;
        TouchCanonical();
    }

    /// <summary>Active → Invalidated (todas as alternativas do plano falharam).</summary>
    public void InvalidateIntent()
    {
        if (IntentStatus != global::LivingWorld.Domain.Behavior.IntentStatus.Active) return;
        IntentStatus = global::LivingWorld.Domain.Behavior.IntentStatus.Invalidated;
        TouchCanonical();
    }

    /// <summary>Limpa o intent persistente (após reconsideração completa).</summary>
    public void ClearIntent()
    {
        CurrentIntent = null;
        IntentStartedTick = 0;
        IntentTarget = null;
        IntentStatus = null;
        TouchCanonical();
    }

    /// <summary>Intervenção explícita de autoria. A personalidade continua mudando somente como
    /// conjunto completo e já validado; sistemas ordinários nunca chamam este método.</summary>
    public void RewritePersonality(Personality personality)
    {
        Personality = personality;
        TouchCanonical();
    }

    // #147 (custo): antes desta hora nem fome, nem sede, nem sono chegam a zero, e não há fome zerada por encerrar. Derivado das três: qualquer escrita nelas o zera
    private long _bodyHoldsBefore;

    /// <summary>Na hora <paramref name="tick"/> a fome, a sede e o sono estão com certeza acima de zero (e não há fome zerada aberta): quem confere a falta de
    /// cada um, de hora em hora, não refaz as três contas. Falso não quer dizer que algo zerou, só que é preciso olhar.</summary>
    public bool BodyHolds(long tick)
    {
        if (tick < _bodyHoldsBefore) return true;
        if (HungerZeroSinceTick is not null) return false;
        _bodyHoldsBefore = Math.Min(HungerNeed.PositiveBefore, Math.Min(ThirstNeed.PositiveBefore, SleepNeed.PositiveBefore));
        return tick < _bodyHoldsBefore;
    }

    public void MarkHungerZeroSince(long tick)
    {
        HungerZeroSinceTick = tick;
        TouchCanonical();
    }

    public void ClearHungerZeroSince()
    {
        HungerZeroSinceTick = null;
        TouchCanonical();
    }

    /// <summary>Objetivo ativo e inspecionável — necessidade zerada dispara sempre
    /// (independente do limiar configurado); necessidade cujo déficit (100 − valor)
    /// supera <see cref="NeedsRules.UrgencyThreshold"/> também é urgente.</summary>
    public bool HasUrgentNeed(NeedsRules rules, long tick = 0) =>
        IsUrgent(HungerAt(tick), rules) || IsUrgent(ThirstAt(tick), rules)
        || IsUrgent(SleepAt(tick), rules) || IsUrgent(SocialAt(tick), rules);

    private static bool IsUrgent(int need, NeedsRules rules) => need == 0 || 100 - need > rules.UrgencyThreshold;

    public void BecomePregnant(WorldDate dueDate)
    {
        PregnantUntil = dueDate;
        TouchCanonical();
    }

    public void ClearPregnancy()
    {
        PregnantUntil = null;
        TouchCanonical();
    }

    public void CreditWallet(Money amount)
    {
        Wallet += amount;
        TouchCanonical();
    }

    /// <summary>Delega a <see cref="Money.TryDebit"/> — nunca deixa <see cref="Wallet"/>
    /// negativo (mesma garantia usada por <see cref="Workplace.TryDebitTreasury"/>).</summary>
    public Result<Money> TryDebitWallet(Money amount)
    {
        var result = Wallet.TryDebit(amount);
        if (result.IsSuccess)
        {
            Wallet = result.Value;
            TouchCanonical();
        }
        return result;
    }

    /// <summary>Vínculo empregatício — espelha <see cref="JoinHousehold"/>.</summary>
    public void Hire(WorkplaceId workplace)
    {
        Employer = workplace;
        TouchCanonical();
    }

    /// <summary>Desliga o vínculo — espelha <see cref="LeaveHousehold"/>.</summary>
    public void Fire()
    {
        Employer = null;
        TouchCanonical();
    }

    /// <summary>Troca de profissão — muda apenas <see cref="Profession"/>; nunca
    /// toca <see cref="Skills"/>. Estagnação da habilidade antiga é ausência de ganho (ela só
    /// para de subir por prática porque deixa de ser a profissão corrente), não um reset nem um
    /// campo novo de "profissão antiga" (Tech Decision do design).</summary>
    public void SwitchProfession(ProfessionType newProfession)
    {
        Profession = newProfession;
        TouchCanonical();
    }

    /// <summary>Aplica ganho de habilidade — delega o clamp de teto a <see
    /// cref="SkillSet.WithGain"/>; único ponto que reatribui <see cref="Skills"/> fora do
    /// construtor (mesmo padrão de mutador dedicado de <see cref="SetHunger"/> etc).</summary>
    public void GainSkill(SkillType type, double delta, double cap)
    {
        Skills = Skills.WithGain(type, delta, cap);
        TouchCanonical();
    }

    /// <summary>Vários ganhos (ou perdas) de habilidade numa única troca de <see cref="Skills"/>; vazio não muda nada.</summary>
    public void GainSkills(IReadOnlyList<(SkillType Type, double Delta)> deltas, double cap)
    {
        if (deltas.Count == 0) return;
        Skills = Skills.WithGains(deltas, cap);
        TouchCanonical();
    }

    /// <summary>Vínculo de tutoria mestre->aprendiz — espelha <see cref="JoinHousehold"/>.</summary>
    public void AssignMentor(NpcId mentor)
    {
        Mentor = mentor;
        TouchCanonical();
    }

    /// <summary>Encerra o vínculo de tutoria — espelha <see cref="LeaveHousehold"/> (Edge Case:
    /// mestre morto no meio da tutoria, sem ponteiro solto).</summary>
    public void ClearMentor()
    {
        Mentor = null;
        TouchCanonical();
    }

    /// <summary>Casamento — seta só o próprio lado do vínculo; quem chama
    /// (<c>MarriageSystem.Marry</c>) é responsável por chamar duas vezes, uma para cada cônjuge.
    /// Nunca há mutador de "divorciar": viuvez é lida (<see cref="Spouse"/> aponta a
    /// alguém com <c>IsAlive == false</c>), nunca limpa automaticamente — mesmo espírito de
    /// <see cref="MotherId"/>/<see cref="FatherId"/> (referência histórica válida).</summary>
    public void Marry(NpcId spouse)
    {
        Spouse = spouse;
        LivingWorld.Domain.Population.Family.Household.TouchResidents();
        TouchCanonical();
    }

    /// <summary>Início de cortejo — espelha <see cref="AssignMentor"/>.</summary>
    public void StartCourtship(NpcId partner)
    {
        CourtingWith = partner;
        TouchCanonical();
    }

    /// <summary>Fim de cortejo, com ou sem sucesso — espelha <see cref="ClearMentor"/>.</summary>
    public void EndCourtship()
    {
        CourtingWith = null;
        TouchCanonical();
    }

    // SPEC_DEVIATION: design.md fala em JoinCity/LeaveCity espelhando JoinHousehold/LeaveHousehold.
    // Household mantém uma lista de membros (RemoveMember tem o que limpar); City não guarda
    // nenhuma lista de NPCs — a população é sempre derivada filtrando WorldState.Npcs por City
    // (CityPopulationQuery). Não há estado de "saída" para limpar, então um único mutador
    // basta: MigrationSystem chama JoinCity(destino) no mesmo tick em que decide migrar,
    // nunca deixando o NPC num tick intermediário sem cidade (CityId nunca é nulo).

    /// <summary>Muda a cidade do NPC — espelha <see cref="JoinHousehold"/>.</summary>
    public void JoinCity(CityId city)
    {
        var before = City;
        City = city;
        if (before != city) CityObserver?.Invoke(this, before);
        TouchCanonical();
    }

    /// <summary>Registra o tick de materialização — só
    /// <c>MaterializationSystem</c> chama, na criação a partir do pool agregado.</summary>
    public void MarkMaterialized(long tick)
    {
        MaterializedAtTick = tick;
        TouchCanonical();
    }

    /// <summary>Entra num prédio — nunca toca <see cref="CurrentLocation"/>/<see
    /// cref="City"/> (localização global preservada). Chamável de fora ou de dentro de outro
    /// prédio (troca direta, sem passar por <see cref="ExitBuilding"/> — mesmo espírito de <see
    /// cref="JoinCity"/>, nunca um tick intermediário "sem escopo").</summary>
    public void EnterBuilding(BuildingId building, FloorLevel floor, CellCoord localCell) => EnterBuilding(Inside(building, floor, localCell));

    /// <summary>#1338 (custo): o lugar já pronto, que quem trabalha em turma divide (o posto muda de pessoa a cada dia).</summary>
    public void EnterBuilding(InteriorOccupancy place)
    {
        var before = Interior?.Building;
        Interior = place;
        InteriorObserver?.Invoke(this, before); // #496: no mesmo prédio, o anterior é ele (mudou de célula)
        TouchCanonical();
    }

    // #147 (custo): os dois últimos lugares de dentro (quase sempre a cama e o posto). O registro é imutável: quem volta ao mesmo lugar usa o mesmo, em vez de criar outro igual a cada entrada.
    private InteriorOccupancy? _lastInside, _insideBefore;

    private InteriorOccupancy Inside(BuildingId building, FloorLevel floor, CellCoord cell)
    {
        if (_lastInside is { } last && last.Building == building && last.Floor == floor && last.LocalCell == cell) return last;
        var found = _insideBefore is { } before && before.Building == building && before.Floor == floor && before.LocalCell == cell ? before : new InteriorOccupancy(building, floor, cell);
        (_insideBefore, _lastInside) = (_lastInside, found);
        return found;
    }

    /// <summary>Move dentro do mesmo prédio, mesmo andar — exige estar dentro
    /// de um prédio (exclusividade de escopo: não existe "mover" sem "estar dentro").</summary>
    public void MoveWithinBuilding(CellCoord localCell)
    {
        if (Interior is not { } current)
            throw new InvalidOperationException($"NPC {Id} não está dentro de um prédio");
        Interior = Inside(current.Building, current.Floor, localCell);
        InteriorObserver?.Invoke(this, current.Building); // #496: mesmo prédio, outra célula
        TouchCanonical();
    }

    /// <summary>Troca de andar dentro do mesmo prédio — exige estar dentro de
    /// um prédio; navegação em si é <see cref="FloorNavigator"/> (reversível), aqui só grava o
    /// resultado.</summary>
    public void ChangeFloor(FloorLevel floor, CellCoord localCell)
    {
        if (Interior is not { } current)
            throw new InvalidOperationException($"NPC {Id} não está dentro de um prédio");
        Interior = Inside(current.Building, floor, localCell);
        InteriorObserver?.Invoke(this, current.Building); // #496: mesmo prédio, outro andar
        TouchCanonical();
    }

    /// <summary>Sai do prédio, volta a escopo World/City — <see
    /// cref="CurrentLocation"/>/<see cref="City"/> continuam intocados: nunca dependeram do
    /// interior pra existir.</summary>
    public void ExitBuilding()
    {
        var before = Interior?.Building;
        Interior = null;
        if (before is not null) InteriorObserver?.Invoke(this, before);
        TouchCanonical();
    }

    /// <summary>Vocação (AD-136): gosto próprio por ofício e como o ofício foi escolhido. Nulo até a primeira amostra de
    /// criação (ou da manutenção, para quem já era adulto): omitido do snapshot, snapshot antigo abre com nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VocationState? Vocation { get; private set; }

    /// <summary>Estado conjugal (AD-136): mágoa com o cônjuge, caso em curso e o fim da última união. Nulo = nunca casou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UnionState? Union { get; private set; }

    /// <summary>Serve na casa de outra família antes de casar (#192). Nulo = mora na própria casa ou na dos pais: omitido do
    /// snapshot, snapshot antigo abre com nulo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ServiceState? Service { get; private set; }

    /// <summary>Quem o cria sem ser o pai de sangue (#173). Nulo = ninguém: omitido do snapshot.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SocialFather? SocialFather { get; private set; }

    /// <summary>A espera pelo casamento com quem um jogador conduz, e como acabou (#1186). Nulo = nunca esperou: omitido do snapshot.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EngagementState? Engagement { get; private set; }

    /// <summary>A cama de fora que já pagou e até quando a noite dela vai (#186): quem levanta no meio volta a ela sem pagar de novo.
    /// Nulo = nenhuma: omitido do snapshot.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PaidNight? PaidNight { get; private set; }

    public void SetPaidNight(PaidNight? night)
    {
        if (PaidNight == night) return;
        PaidNight = night;
        TouchCanonical();
    }

    public void SetEngagement(EngagementState? state)
    {
        if (ReferenceEquals(Engagement, state)) return;
        Engagement = state;
        TouchCanonical();
    }

    public void SetSocialFather(SocialFather? father)
    {
        SocialFather = father;
        TouchCanonical();
    }

    public void SetService(ServiceState? state)
    {
        if (ReferenceEquals(Service, state)) return;
        Service = state;
        TouchCanonical();
    }

    public void SetVocation(VocationState? state)
    {
        if (ReferenceEquals(Vocation, state)) return;
        Vocation = state;
        TouchCanonical();
    }

    /// <summary>Vida interior (AD-138): lembranças da própria vida e emoções com duração. Nulo = nada vivido ainda: omitido do
    /// snapshot, snapshot antigo abre com nulo. Só o motor grava (<c>PsycheMechanic</c>); a LLM nunca.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Cognition.PsycheState? Psyche { get; private set; }

    /// <summary>#149: o costume a que foi chamada (casamento, velório, batizado). Nulo sem convite (fora do snapshot e do hash).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Behavior.Invitation? Invitation { get; private set; }

    public void Invite(LivingWorld.Domain.Behavior.Invitation? invitation)
    {
        Invitation = invitation;
        TouchCanonical();
    }

    public void SetPsyche(LivingWorld.Domain.Cognition.PsycheState? state)
    {
        if (ReferenceEquals(Psyche, state)) return;
        Psyche = state;
        TouchCanonical();
    }

    /// <summary>Ganhos sinápticos herdados e aprendidos (ADR-0046, AD-142). Nulo = cérebro desligado ou ainda não usado:
    /// omitido do snapshot, snapshot antigo abre com nulo. Só o motor grava (<c>BrainMechanic</c>); a LLM nunca.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Cognition.BrainState? Brain { get; private set; }

    public void SetBrain(LivingWorld.Domain.Cognition.BrainState? state)
    {
        Brain = state;
        TouchCanonical();
    }

    /// <summary>O cérebro foi mutado no lugar (ganho aprendido, participação guardada): o hash do NPC precisa ser refeito.</summary>
    public void TouchBrain() => TouchCanonical();

    public void SetUnion(UnionState? state)
    {
        if (ReferenceEquals(Union, state)) return;
        Union = state;
        TouchCanonical();
    }

    /// <summary>Fim da união em vida (AD-136): o vínculo de cônjuge se desfaz deste lado. A viuvez continua sem mutador (o
    /// cônjuge morto segue em <see cref="Spouse"/>); quem chama desfaz os dois lados.</summary>
    public void EndMarriage()
    {
        if (Spouse is null) return;
        Spouse = null;
        LivingWorld.Domain.Population.Family.Household.TouchResidents();
        TouchCanonical();
    }
}
