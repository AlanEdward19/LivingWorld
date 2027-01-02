using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#263: carreiras e contas da casa como dado do cenário (catálogo <c>careers</c>). O motor só conhece os mecanismos (turno, desempenho, promoção,
/// pagamento, conta que vence); nome do cargo, nível, salário, horário, dias, o que pesa no desempenho e o valor de cada conta são do dado.
/// Nulo no <see cref="ObjectCatalog"/> = cenário sem carreira (fora do snapshot e do hash).</summary>
public sealed record CareerCatalog(CareerRules Rules, IReadOnlyList<CareerDef> Careers, IReadOnlyList<BillDef> Bills, PlainShift? Plain = null, IReadOnlyList<PlaceHours>? Places = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PensionDef? Pension = null)
{
    /// <summary>#694: os cargos que vendem serviço para fora do mapa (<c>Careers.outsideSales</c>); nulo = nenhum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OutsideSale>? OutsideSales { get; init; }

    /// <summary>#694: os serviços que a bolsa da cidade paga por pessoa atendida (<c>Careers.publicServices</c>); nulo = nenhum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PublicServiceDef>? PublicServices { get; init; }

    /// <summary>#1426: a prefeitura que ajusta imposto e contrato pela reserva (<c>Careers.cityBudget</c>); nulo = alíquota fixa, como antes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CityBudgetDef? CityBudget { get; init; }

    /// <summary>#281: o horário de atendimento do tipo de lugar (empregador ou loja); nulo = sempre aberto. Cada lugar tem o seu: o escritório, a escola, a padaria, a loja que só abre à noite.</summary>
    public PlaceHours? PlaceOf(int locationType) => Places?.FirstOrDefault(p => p.LocationType == locationType);

    public CareerDef? Find(string id)
    {
        for (int i = 0; i < Careers.Count; i++) // por índice, sem alocar: a rotina de cada despertar passa por aqui (#409)
            if (Careers[i].Id == id) return Careers[i];
        return null;
    }

    /// <summary>#273: o nome da habilidade <paramref name="skillId"/> como o cenário a declara (<c>skillName</c> da carreira que a usa); nulo se nenhuma carreira a nomeia.</summary>
    public string? SkillNameOf(int skillId) => Careers.FirstOrDefault(c => c.SkillId == skillId && !string.IsNullOrEmpty(c.SkillName))?.SkillName;

    public BillDef? FindBill(string id) => Bills.FirstOrDefault(b => b.Id == id);
}

/// <summary>#281: o horário de atendimento de um tipo de lugar (<c>Careers.places</c>): abre em <c>OpenHour</c> e fecha em <c>CloseHour</c> (a hora do dia do mundo; <c>CloseHour</c> menor que <c>OpenHour</c> vira a meia-noite: o lugar que só abre à noite) nos <c>Days</c> da semana do cenário
/// (nulo = todos). Substitui o horário único de todo empregador e de toda loja: candidatar-se e o despacho do pedido da loja (<c>HomeFreight.NextDeparture</c>) respeitam o do lugar; fazer o pedido em si não espera a loja abrir, o que espera é a saída dele.</summary>
public sealed record PlaceHours(int LocationType, string Name, int OpenHour, int CloseHour, IReadOnlyList<int>? Days = null)
{
    /// <summary>#1281: o lugar só atende com alguém dele no turno (o bar sem ninguém no balcão não serve). Sem o dado, atende sempre no horário.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Staffed { get; init; }

    /// <summary>#1534: sem nenhum empregado na folha, quem é dono do lugar fica no balcão no horário dele (só com <see cref="Staffed"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool OwnerServes { get; init; }
}

/// <summary>#279: o turno de quem trabalha sem carreira (o comerciante do mercado, o marceneiro: <c>Work</c> da rotina do motor, sem <see cref="CareerJob"/>) também tem vida enquanto dura: os <c>AwayEffects</c> correm hora a hora e as
/// <c>Breaks</c> (banheiro, almoço) caem na hora delas, contadas da chegada ao posto, como no cargo de carreira; a antecipação antes de sair usa os mesmos números. Dado em <c>Careers.plainShift</c>: vale para TODO emprego, não só carreira.</summary>
public sealed record PlainShift(IReadOnlyList<UseEffect> AwayEffects, IReadOnlyList<ShiftBreak> Breaks);

/// <summary>Regras gerais (#271: <c>AlarmLeadHours</c>, o despertador: quem tem turno e dorme acorda essas horas antes da hora de sair, que já conta a ida real, para comer, lavar-se e sair a tempo; 0 = sem despertador. Playtest 7: <c>FreeWillGoes</c>, o corpo conduzido com o livre-arbítrio ligado e sem ordem sai sozinho para o turno, como o parceiro; o carro do Sims): dias da semana, aviso antes do turno, tolerância para sair atrasado, faltas seguidas até a demissão, a hora do dia em que as contas
/// são emitidas e vencem, quantos avisos o livro guarda e o intervalo de validade de uma busca de emprego (horas) e os nomes dos dias da semana do cenário (<c>DayNames</c>, só para ler). #268: <c>ApplyAtEmployer</c>: candidatar-se pede estar no empregador (a menos de <c>ApplyReachM</c> metros da porta; o corpo vai até lá sozinho) e só dentro do horário de atendimento do lugar (#281: <see cref="PlaceHours"/>, um por tipo de empregador, não mais um só para todos; fora dele a candidatura vira uma entrevista marcada para a próxima abertura). <c>StopKinds</c> (#267): os tipos de aviso que pedem tempo normal (hora do trabalho, conta vencendo, alguém chegando); o cliente desce a velocidade ao vê-los. #270: <c>HoldKinds</c>: os tipos de aviso que ficam mais tempo na tela (o desfecho de uma entrevista, a falta ao turno).</summary>
public sealed record CareerRules(
    int WeekDays = 7, int NoticeLeadHours = 1, int GraceHours = 1, int AbsencesToFire = 3, int BillHour = 8, int NoticeKeep = 40, int SearchValidHours = 24,
    double IdleSearchPerDay = 0.15, IReadOnlyList<string>? DayNames = null, IReadOnlyList<string>? StopKinds = null,
    bool ApplyAtEmployer = false, double ApplyReachM = 6, IReadOnlyList<string>? HoldKinds = null, bool FreeWillGoes = false, int AlarmLeadHours = 0,
    IReadOnlyDictionary<string, double>? AwayMood = null, double AwayMoodMin = 0.2, double AwayMoodMax = 2.0, double PickCommuteWeight = 1.0, int MinWorkAgeYears = 0, int MaxWorkAgeYears = 200)
{
    /// <summary>#284: a rede de segurança da entrevista marcada de uma viagem do motor: se o evento da chegada se perdeu (mundo recarregado no meio), a entrevista roda mesmo assim estas horas depois da hora dela. Valor próprio (antes reaproveitava
    /// <c>GraceHours</c>, a tolerância de atraso no turno). Dado <c>Careers.rules.interviewLateHours</c>.</summary>
    public int InterviewLateHours { get; init; } = 1;

    /// <summary>#263: a folga de quem vai a pé ao trabalho (sem carro): sai de casa no começo do turno menos a caminhada real menos estes minutos, no minuto, e não na hora cheia (a ida de 5 min
    /// não tira a pessoa de casa uma hora antes). No mundo de hora em hora a saída cai na hora cheia de antes. Dado <c>Careers.rules.commuteMarginMin</c>; 0 = chega no minuto do começo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int CommuteMarginMin { get; init; }

    /// <summary>#423: o empregador sem caixa não segue empregando sem pagar: depois de tantos turnos seguidos pagos a menos (caixa curto), dispensa quem trabalha (aviso <c>laid-off</c>), que volta a procurar
    /// vaga como qualquer desempregado; o primeiro turno curto já avisa. Mesma regra para jogador e NPC. Dado <c>Careers.rules.unpaidShiftsToLeave</c>; 0 = sem a regra (segue pagando o que há).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int UnpaidShiftsToLeave { get; init; }

    /// <summary>#694: a folga de caixa do empregador, em dias da folha inteira dele. Só abre vaga quem guarda essa folga já contando o novato, e com menos da metade dela dispensa o mais novo de casa, um por vez
    /// (o último assalariado sai quando o caixa não paga a semana seguinte dele): a loja encolhe antes de gastar na folha a moeda da reposição. Dado <c>Careers.rules.cashReserveDays</c>; 0 = sem a regra (a vaga pede só três turnos do novato).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int CashReserveDays { get; init; }

    /// <summary>#1426: a equipe com que cada local abre (<c>CareerStart</c>) é o quadro dele: por local e por carreira do bairro (<c>onSite</c>), saiu uma pessoa, a vaga reabre até o número da abertura (com o caixa que segura a folha).
    /// Carreira que não estava na abertura = 1, o posto único de sempre (#285). Sem isto a redação que abre com doze pessoas só contrata de novo quando sai a última. Dado <c>Careers.rules.openingStaffIsPost</c>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool OpeningStaffIsPost { get; init; }
}

/// <summary>#277 (<c>AwayMood</c>, em <see cref="CareerRules"/> e <see cref="CareerDef"/>): o que o turno dá por hora a uma necessidade (<c>AwayEffects</c>) vale mais para quem está de bom humor e menos para quem está de mau: o fator é
/// 1 + peso × (nota do humor − 50) / 50 (0,2 a 2). A carreira vence a regra geral por necessidade. Assim a diversão do turno depende do ofício (os efeitos e as pausas do cargo), do humor e das pausas, tudo em dado.</summary>
/// <summary>Uma carreira: o <c>EmployerType</c> é o tipo de local (<c>LocationType</c>) dos empregadores que contratam nela, o corpo sai por <c>CommuteMin</c> minutos
/// de ida e de volta (fora do mapa, como no Sims), a habilidade (<c>SkillId</c>) entra no desempenho e cresce com o trabalho (<see cref="CareerPerformance"/>).
/// #285: <c>OnSite</c> (dado): o empregador é um prédio do bairro e o corpo trabalha nele (vai a pé, fica no posto com a ação de trabalho e a receita do local produz),
/// em vez de sumir do mapa; o horário do cargo vira a rotina de trabalho da pessoa. #427: <c>Calls</c> (dado, só no local): o ofício atende chamados de conserto das peças cuja habilidade é a dele
/// (<c>Repair.items[].skill</c>): no horário, vai a pé até a casa, conserta e recebe a mão de obra. #1367: <c>Posts</c> (dado): quantas pessoas deste cargo um empregador emprega (0: quantas couberem no lugar), para a manhã e a tarde não disputarem a mesma vaga.</summary>
public sealed record CareerDef(
    string Id, string Name, int EmployerType, int CommuteMin, IReadOnlyList<CareerLevel> Levels, CareerPerformance Performance, CareerSearch Search,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? SkillId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SkillName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? AwayMood = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool OnSite = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Calls = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CareerWorkshop? Workshop = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OutsideCalls? OutsideCalls = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Posts = 0);

/// <summary>#498: a oficina do cargo no local (<c>careers[].workshop</c>, exige <c>onSite</c>). As horas no posto fazem as peças que o empregador vende e que têm <c>craft</c> no catálogo de comprar
/// (<c>Home.items[]</c>): cada peça leva as horas e o material do dado (o material sai do estoque do empregador ao começar). Primeiro as encomendas de fora (<see cref="Orders"/>), a mais antiga
/// primeiro; sem elas, a prateleira: a peça com estoque abaixo de <c>Keep</c>. Sem material nem encomenda, a hora passa sem peça (o salário é o mesmo).</summary>
public sealed record CareerWorkshop(int Keep, WorkshopOrders? Orders = null);

/// <summary>#498: a freguesia de fora do mapa (outros bairros, a cidade): na hora <c>Hour</c> de cada dia em que o empregador abre, chegam encomendas pelo sorteio semeado do mundo (média
/// <c>PerDay</c>), de uma peça de <c>Items</c> (id do objeto → peso). A oficina faz; pronta, a peça sai do mapa e a economia de fora (o tesouro da cidade, para onde vai o que o fornecedor recebe)
/// paga o preço do catálogo ao caixa do empregador. Com <c>Backlog</c> encomendas abertas, a próxima não entra (o freguês procura outro); sem caixa na economia de fora, também não.</summary>
public sealed record WorkshopOrders(double PerDay, int Hour, int Backlog, IReadOnlyDictionary<string, double> Items);

/// <summary>#491: os chamados de fora do mapa do ofício que atende chamados (<c>careers[].outsideCalls</c>, exige <c>calls</c>): no turno, no posto e sem chamado do bairro, a cada hora o sorteio
/// semeado (média <c>PerDay</c> por turno) traz um chamado de outro bairro. O corpo sai do mapa por <c>MinHours</c>–<c>MaxHours</c> (ida, conserto e volta; o tempo conta como posto), leva uma peça
/// (<c>PartResource</c>) do estoque do empregador, que a economia de fora paga ao caixa dele (<c>PartCoins</c>), e na volta recebe a mão de obra (<c>LaborPerHour</c> × horas) da economia de fora.
/// Sem a peça no estoque ou sem tempo antes do fim do turno, não sai.</summary>
public sealed record OutsideCalls(double PerDay, double MinHours, double MaxHours, double LaborPerHour, int PartResource, long PartCoins);

/// <summary>Um nível da carreira: cargo, salário por hora trabalhada, o horário (<c>StartHour</c> e <c>Hours</c>), os dias da semana, a habilidade mínima para entrar nele,
/// o desempenho que promove (<c>PromoteAt</c> por <c>PromoteAfter</c> turnos seguidos) ou rebaixa (<c>DemoteBelow</c> por <c>DemoteAfter</c>) e o que o turno dá ao corpo
/// por hora (refeição do trabalho, café).</summary>
public sealed record CareerLevel(
    string Id, string Title, long WagePerHour, int StartHour, int Hours, IReadOnlyList<int> Days, double MinSkill, double PromoteAt, int PromoteAfter,
    double DemoteBelow, int DemoteAfter, IReadOnlyList<UseEffect> AwayEffects,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ShiftBreak>? Breaks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TitleFemale = null)
{
    /// <summary>#534: o cargo no gênero da pessoa, pelo dado ("Coordenadora", "Professora"); sem <c>TitleFemale</c>, o mesmo.</summary>
    public string TitleFor(LivingWorld.Domain.Population.Sex sex) => Gendered.Pick(Title, TitleFemale, sex);
}

/// <summary>#270: uma pausa do turno em dado (almoço, banheiro): <c>AfterHours</c> horas depois de chegar ao posto, o corpo ausente ganha <c>Gains</c> (pontos, não por hora). Os <c>AwayEffects</c> correm
/// hora a hora durante o turno (não de uma vez na volta), então a fome e a bexiga de quem trabalha nunca afundam oito horas sem alívio.</summary>
public sealed record ShiftBreak(string Name, double AfterHours, IReadOnlyList<ShiftGain> Gains);

/// <summary>O que uma pausa dá: <c>Amount</c> pontos à necessidade <c>Need</c>.</summary>
public sealed record ShiftGain(string Need, double Amount);

/// <summary>O que pesa no desempenho do turno (0–100): o nível de cada necessidade ao sair (pesos por id, de sempre ou do catálogo), a habilidade
/// (<c>Skill</c>, fração do peso), o <c>Practice</c> de habilidade que cada hora de trabalho rende e, #263, o humor (<c>Mood</c>: peso da nota do humor, 0–100, na mesma média; quem sai triste rende menos).</summary>
public sealed record CareerPerformance(IReadOnlyDictionary<string, double> Needs, double Skill, double Practice,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] double Mood = 0);

/// <summary>Procurar emprego: a chance de ser contratado é <c>BaseChance + PerSkill × habilidade</c> (0–1), sorteada pelo RNG semeado do mundo.</summary>
public sealed record CareerSearch(double BaseChance, double PerSkill);

/// <summary>Uma conta da casa: <c>Fixed</c> a cada <c>EveryDays</c> dias (IPTU, aluguel) mais o uso medido (<c>MeterUses</c>: ids de uso ou de <c>toggle</c> do catálogo
/// de objetos; <c>PerHour</c> por hora de uso, de qualquer morador). Vence em <c>DueDays</c>; atrasada, cobra <c>LateFeeRate</c> (fração) uma vez e, depois de <c>CutAfterDays</c>,
/// corta o serviço (<c>Blocks</c>: os usos que deixam de funcionar) até pagar. O pagamento vai ao tesouro da cidade (moeda só muda de mão).</summary>
public sealed record BillDef(
    string Id, string Name, long Fixed, int EveryDays, int DueDays, IReadOnlyList<string> MeterUses, double PerHour, double LateFeeRate, int CutAfterDays,
    IReadOnlyList<string> Blocks, int FirstIssueDay = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AllHouses = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool TenantsOnly = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int EvictWarnDays = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int EvictAfterDays = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EvictTo = null)
{
    // #298: AllHouses = a conta que toda casa habitada tem (a luz), com ou sem emprego.
    // #263: TenantsOnly = o aluguel: só a casa que não é dela (o livro de inquilinos) recebe a conta, e o valor vai à carteira do locador (moeda conservada).
    // EvictWarnDays = dias de atraso depois do vencimento em que chega o aviso de despejo (0 = nunca).
    // #355: EvictAfterDays = dias de atraso (depois do vencimento, maior que EvictWarnDays) em que o locador retoma a casa (0 = nunca); EvictTo = para onde a casa despejada vai:
    // "kin" (a casa de um parente vivo com moradia; sem nenhum, a rua) ou "street" (sem teto: dorme onde estiver até achar vaga, como no despejo da hospedagem).

    /// <summary>#1426: a conta do que a casa gasta com a folga (<see cref="BillSurplus"/>); nulo = conta comum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BillSurplus? Surplus { get; init; }
}

/// <summary>#1426: o que a casa gasta com a folga (lazer, conserto, assinatura): a cada conta, a fração <c>Share</c> do que passa de <c>KeepPerPerson</c> moedas por morador. Casa sem folga não gasta. O dinheiro vai para
/// os negócios de <c>PayTo</c> (os da cidade da casa; sem nenhum, os de fora dela), menos <c>SalesTax</c>, o imposto da compra, que é da cidade; em troca, cada morador ganha <c>Gains</c>. Com parte dos negócios fechada, a casa gasta só
/// a parte dos abertos; com todos fechados, não gasta nem ganha nada.</summary>
public sealed record BillSurplus(long KeepPerPerson, double Share, IReadOnlyList<BillPayee> PayTo, IReadOnlyList<ShiftGain> Gains, double SalesTax = 0);

/// <summary>#1426: o peso <c>Share</c> com que a conta se reparte entre os locais do tipo <c>LocationType</c> com alguém empregado.</summary>
/// <param name="Also">Outros tipos de local que fazem o mesmo papel (o jornal da outra cidade): a casa escolhe o da cidade dela.</param>
public sealed record BillPayee(int LocationType, double Share, IReadOnlyList<int>? Also = null);

/// <summary>#1426: a prefeitura que se ajusta: a cada <c>EveryDays</c> dias olha a bolsa contra a reserva (<c>ReserveDays</c> dias do próprio gasto) e anda com o aperto até <c>StepPm</c> milésimos na direção do que falta. O
/// aperto cobra, no ano, até <c>CompanyPerYear</c> do caixa das empresas acima de <c>CompanyKeepDays</c> dias de folha e de <c>CompanyKeep</c> moedas e, na conta <c>HouseBill</c>, até <c>HousePerYear</c> da poupança
/// da casa acima de <c>HouseKeepPerPerson</c> por morador; e corta até <c>ContractCut</c> das notas de fora (<see cref="OutsideSale"/>). Com a reserva cheia, nada disso.</summary>
public sealed record CityBudgetDef(int EveryDays, int FirstDay, int ReserveDays, int StepPm, int CompanyKeepDays, long CompanyKeep, double CompanyPerYear, string? HouseBill, long HouseKeepPerPerson,
    double HousePerYear, double ContractCut);

/// <summary>#298 (#328): a aposentadoria (<c>Careers.pension</c>): quem tem <c>MinAgeYears</c> ou mais recebe <c>Amount</c> do tesouro da cidade a cada <c>EveryDays</c> dias (no dia
/// <c>FirstDay</c> e de <c>EveryDays</c> em <c>EveryDays</c>, na hora das contas). A moeda só muda de mão: o tesouro que recebe as contas e o imposto paga; sem tesouro, paga o que tem.</summary>
public sealed record PensionDef(string Name, int MinAgeYears, long Amount, int EveryDays, int FirstDay = 1);

/// <summary>#694 (ADR-0090): o cargo <c>Career</c> vende para fora do mapa as horas cumpridas: a nota de cada turno é o salário dele vezes <c>Markup</c>, e nenhuma leva mais que <c>FundsShare</c> do que a
/// economia de fora tem no dia (ela tem outros a pagar).</summary>
public sealed record OutsideSale(string Career, double Markup, double FundsShare);

/// <summary>#694 (ADR-0090): o serviço público do tipo de local <c>EmployerType</c>: a cada <c>EveryDays</c> dias a cidade paga <c>PerPerson</c> por morador de <c>MinAgeYears</c> a <c>MaxAgeYears</c> anos.
/// #1426: <c>Consults</c>: é também onde o doente da cidade se consulta: com alguém de plantão, a taxa é do local e não da cidade (<see cref="IllnessDoctor"/>). <c>KeepDays</c>: o repasse se divide entre os locais do tipo pelo quadro de
/// cada um (o quartel maior recebe mais), e o local com o caixa abaixo de <c>KeepDays</c> dias da própria folha recebe ao menos a folha do período, e o que tem mais que isso, no máximo a folha; 0 = por pessoa e em partes iguais, só.</summary>
public sealed record PublicServiceDef(int EmployerType, long PerPerson, int EveryDays, int FirstDay, int MinAgeYears, int MaxAgeYears,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Consults = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int KeepDays = 0);
