using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Objects;

/// <summary>#322: um lote de comida fresca da despensa: o recurso, as unidades, o desgaste (fração da validade vivida) assentado em <c>AtMs</c> e o custo por unidade
/// (milésimos de moeda: o desperdício vira dinheiro na conta da casa). O desgaste de agora é calculado na leitura (preguiçoso), pelo lugar de guarda da casa.</summary>
public sealed class FoodLot
{
    public long Seq { get; set; }
    public int Resource { get; set; }
    public long Units { get; set; }
    public double Wear { get; set; }
    public long AtMs { get; set; }
    public long UnitCostMilli { get; set; }

    /// <summary>#298: onde o lote foi guardado: nulo = o lugar da casa (a geladeira, ou o ambiente sem ela), <c>freezer</c> (congelado: a validade longa enquanto o freezer gela) ou <c>room</c> (não coube na
    /// geladeira: fica fora).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Place { get; set; }

    /// <summary>#420: o tipo de comida do lote (<c>Spoilage.items[].kinds</c>: a carne, o peixe, a fruta); nulo sem tipos no dado. A refeição do fogão herda o do que foi cozido.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Kind { get; set; }
}

/// <summary>#298: a ida ao mercado de alguém da casa: quem foi, a loja, a chegada e a volta, se é a compra grande da semana, se só traz o perecível (a ida rápida) e o que traz na volta
/// (as unidades e o que custaram; guardadas na despensa, na geladeira e no freezer ao chegar em casa). <c>Units</c>: a lista pedida pelo jogador (0 = a lista da casa).</summary>
public sealed class GroceryTrip
{
    public long Npc { get; set; }
    public long Store { get; set; }
    public long AtMs { get; set; }
    public long BackMs { get; set; }
    public bool Big { get; set; }
    public bool FreshOnly { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Units { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Carried { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long CarriedCoins { get; set; }

    /// <summary>#360: o básico barato que a sacola traz no aperto (unidades e o que custou, com o fiado dentro) e quanto disso foi para a caderneta da venda.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Basic { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BasicCoins { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long OnTab { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Done { get; set; }

    /// <summary>A entrega do mercado (pedida de casa por quem não pode ir): ninguém sai; <c>BackMs</c> é a chegada.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Delivery { get; set; }

    /// <summary>#420: o tipo de comida que a ida traz além da lista (o desejo da gestante): quantas unidades quer, quantas trouxe e o que custaram. <c>KindOnly</c>: a ida é só por ele.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Kind { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long KindUnits { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long KindCarried { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long KindCoins { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool KindOnly { get; set; }

    /// <summary>#505: o aperto do dinheiro no balcão (0 a 1, <c>Spoilage.thrift</c>): a cesta da sacola pesou o preço nessa medida (guardada na volta pela mesma cesta).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Tight { get; set; }

    /// <summary>#349: a ida é à feira (<see cref="LivingWorld.Domain.Objects.FairRun"/>), ou é para comer fora (<c>Meal</c>: o motivo, <c>empty</c>, <c>time</c>, <c>tired</c> ou <c>order</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Fair { get; set; }

    /// <summary>#788: a barraca da feira em que a pessoa vai parar (a mais vazia na hora dela, <see cref="FairGround.Pick"/>); nulo fora da feira e na ida gravada antes: vale a conta pelo id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Stall { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Meal { get; set; }

    /// <summary>#349: para quem é a refeição trazida, quando o dinheiro não deu para todos os que ficaram com fome.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<long>? For { get; set; }
}

/// <summary>#349: uma refeição trazida de fora guardada para <c>Npc</c> até <c>UntilMs</c>.</summary>
public sealed record MealHeld(long Npc, long UntilMs);

/// <summary>#430 (AD-351): a ida de um morador à loja buscar a peça de reposição antes do conserto: quem foi, a peça quebrada (<c>Object</c>), a loja, a chegada e a volta, e se o balcão já
/// passou (<c>Done</c>). A peça comprada fica na peça quebrada (<c>BrokenStorage.PartCoins</c>); na volta o conserto começa em casa.</summary>
public sealed class PartTrip
{
    public long Npc { get; set; }
    public string Object { get; set; } = "";
    public long Store { get; set; }
    public long AtMs { get; set; }
    public long BackMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Done { get; set; }
}

/// <summary>#360 (AD-306): o que alguém deve pela comida do aperto: o fiado na caderneta da venda (<c>Tab</c>; <c>Store</c>, o local) ou o empréstimo de um parente ou de quem tem laço
/// (<c>Lender</c>, a pessoa). <c>Owed</c>: o que falta pagar; <c>Lent</c>: o total que já entrou na conta; <c>SinceMs</c>: quando a conta abriu (a carência conta daí); <c>Late</c>: a
/// carência já passou e quem emprestou já perdeu a confiança (uma vez). Paga-se quando a renda chega (<see cref="Shortfall.OnIncome"/>).</summary>
public sealed class FoodDebt
{
    public long Borrower { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Tab { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Lender { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Store { get; set; }
    public long Owed { get; set; }
    public long Lent { get; set; }
    public long SinceMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Late { get; set; }
}

/// <summary>#360: o pedido de ajuda feito ao corpo de um jogador, esperando a resposta (emprestar ou recusar) até <c>UntilMs</c> (<c>ask.answerHours</c>); sem resposta, conta como recusa. <c>Need</c>: o que
/// quem pediu precisa; <c>Amount</c>: o que pediu a ele (a mesma conta do NPC: até <c>share</c> da sobra dele); <c>Tried</c>: quem já recusou antes dele (o pedido segue para os seguintes).</summary>
public sealed class FoodLoanRequest
{
    public long Borrower { get; set; }
    public long Lender { get; set; }
    public long Need { get; set; }
    public long Amount { get; set; }
    public long AtMs { get; set; }
    public long UntilMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<long>? Tried { get; set; }
}

/// <summary>#298: uma peça de guarda quebrada (a geladeira, o freezer): o objeto, até quando (o técnico vem) e quanto o conserto custa. #424: também o móvel que quebrou pelo uso
/// (<c>Piece</c>: o índice dele na mobília da casa; nulo na peça de guarda, que quebra pelo sorteio do dia). #427: quem vai consertar (<c>By</c>: o morador que sabe ou, com <c>Pro</c>, o ofício
/// chamado, desde <c>CalledMs</c>), as moedas da peça nova que o morador já comprou (<c>PartCoins</c>, fora do custo que falta) e se um morador já tentou e não conseguiu (<c>SelfFailed</c>: a casa chama quem é do ofício).</summary>
public sealed class BrokenStorage
{
    public string Object { get; set; } = "";
    public long UntilMs { get; set; }
    public long Cost { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Piece { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? By { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Pro { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long CalledMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long PartCoins { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SelfFailed { get; set; }
}

/// <summary>#424: o desgaste de um móvel da casa pelo uso: o prédio, o índice da peça na mobília (<see cref="HomeFurniture"/>), o objeto e as horas de vida já gastas (a idade com que a peça de
/// partida veio mais o uso desde então; a comprada começa em 0). O registro nasce no primeiro uso; a peça nunca usada tem só a idade de partida (função pura do prédio e da peça).</summary>
public sealed class PieceWear
{
    public long Building { get; set; }
    public int Piece { get; set; }
    public string Object { get; set; } = "";
    public double Hours { get; set; }
}

/// <summary>#322: a comida que estraga de uma casa: o lugar de guarda de agora (<c>room</c>, <c>fridge</c>...), os lotes frescos (o resto do estoque são mantimentos secos, que
/// duram) e a conta da comida desde <c>SinceMs</c>: comprado (unidades e moeda), comido, jogado fora (unidades e valor) e quantas vezes alguém passou mal. <c>Pending*</c>: o
/// que o fogão em uso gastou (o desgaste pior e o custo), para a refeição que sai dele herdar.</summary>
public sealed class HouseFood
{
    public long Household { get; set; }
    public string Storage { get; set; } = LivingWorld.Domain.Objects.SpoilageRules.Room;
    public long SinceMs { get; set; }
    public List<FoodLot> Lots { get; set; } = [];
    public long Bought { get; set; }
    public long BoughtCoins { get; set; }
    public long Eaten { get; set; }
    public long EatenMilli { get; set; }
    public long Wasted { get; set; }
    public long WastedMilli { get; set; }
    public long Sick { get; set; }

    /// <summary>#298: o freezer da casa está gelando (a peça no lugar, inteira e com luz). O lote congelado só dura o tempo longo com ele.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Freezer { get; set; }

    /// <summary>#298: o quanto da próxima unidade comida sai do fresco (o prato mistura o fresco e o mantimento na fração do dado).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double FreshDue { get; set; }

    /// <summary>#298: a ida ao mercado em curso (nula: ninguém foi).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public GroceryTrip? Trip { get; set; }

    /// <summary>#430: a ida de alguém da casa à loja buscar a peça do conserto (nula: ninguém foi).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PartTrip? PartTrip { get; set; }

    /// <summary>#360: quando alguém da casa pediu ajuda por último (o pedido não se repete antes de <c>ask.everyHours</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long AskedMs { get; set; }

    /// <summary>#298: quando foi a última compra grande (0: nunca) e quantas idas grandes e rápidas a casa fez.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LastBigMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BigRuns { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long TopUps { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Deliveries { get; set; }

    /// <summary>#382: quando voltou a última ida ao mercado (a grande, a rápida ou a entrega; 0: nunca). A rápida só pelo fresco espera <c>topUp.minGapDays</c> desde ela.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LastRunMs { get; set; }

    /// <summary>#349: o dia (+1) da última ida à feira (uma por dia de feira), quantas idas à feira, as refeições que a casa comeu fora (quantas, o que custaram e quando foi a última saída) e o almoço do turno:
    /// as marmitas levadas, os almoços comprados (o custo entra em <c>MealsOutCoins</c>) e as pausas sem comer.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long FairDay { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long FairRuns { get; set; }

    /// <summary>#1122: quantas vezes seguidas alguém da casa chegou à feira e não havia ninguém vendendo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int FairEmpty { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long MealsOut { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long MealsOutCoins { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LastMealOutMs { get; set; }

    /// <summary>#349: as refeições trazidas de fora guardadas para quem tinha mais fome (nula: nenhuma).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<MealHeld>? Held { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Lunchboxes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LunchesBought { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LunchesMissed { get; set; }

    /// <summary>#298: as peças de guarda quebradas esperando o conserto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<BrokenStorage>? Broken { get; set; }

    /// <summary>#424: o desgaste dos móveis da casa já usados (ordenados por prédio e peça). Nulo enquanto nenhum móvel que gasta foi usado: fora do snapshot e do hash.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<PieceWear>? Wear { get; set; }

    /// <summary>#420: o dia (+1) da última ida pelo desejo da gestante (uma por dia: o mercado sem o tipo não manda voltar) e quantas idas e desejos atendidos a casa já teve.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long CravingTripDay { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long CravingRuns { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long CravingsMet { get; set; }

    /// <summary>#420: o tipo do que o fogão em uso está cozinhando (a refeição que sair dele é dele).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PendingKind { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? PendingBy { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double PendingWear { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long PendingCostMilli { get; set; }
}

/// <summary>#505 (AD-365): a dieta de uma pessoa: a qualidade (a média móvel diária do que comeu, 0 a 1), o que comeu no dia em curso (<c>Day</c> = dia + 1; a soma do valor na dieta e as
/// unidades), a reserva da saciedade (pontos de fome que voltam aos poucos: a carne segura a fome) e a saciedade do prato em curso (<c>Sate</c>, do uso <c>SateUse</c>: o doce enche menos).</summary>
public sealed class DietState
{
    public long Npc { get; set; }
    public double Quality { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Day { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double DaySum { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double DayUnits { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Bank { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Sate { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SateUse { get; set; }
}

/// <summary>#322: a comida que estraga no mundo, por casa (ordenadas por id). Nulo no mundo sem o bloco <c>Spoilage</c>: fora do snapshot e do hash.</summary>
public sealed class FoodLedger
{
    public long NextSeq { get; set; }
    public List<HouseFood> Houses { get; set; } = [];

    /// <summary>#360 (AD-306): o fiado e os empréstimos do aperto em aberto, na ordem em que abriram. Nulo enquanto ninguém deve: fora do snapshot e do hash.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<FoodDebt>? Debts { get; set; }

    /// <summary>#360: os pedidos de ajuda ao corpo de um jogador esperando a resposta. Nulo sem nenhum: fora do snapshot e do hash.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<FoodLoanRequest>? Requests { get; set; }

    /// <summary>#505 (AD-365): a dieta de quem já comeu com o dado da nutrição (ordenadas por pessoa). Nulo sem ele: fora do snapshot e do hash.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<DietState>? Diets { get; set; }

    /// <summary>#505: a dieta da pessoa, ou nula.</summary>
    public DietState? DietOf(long npc)
    {
        if (Diets is not { } diets) return null;
        int lo = 0, hi = diets.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long id = diets[mid].Npc;
            if (id == npc) return diets[mid];
            if (id < npc) lo = mid + 1;
            else hi = mid - 1;
        }

        return null;
    }

    internal DietState AddDiet(long npc, double quality)
    {
        var diet = new DietState { Npc = npc, Quality = quality };
        Diets ??= [];
        int at = Diets.FindIndex(d => d.Npc > npc);
        if (at < 0) Diets.Add(diet);
        else Diets.Insert(at, diet);
        return diet;
    }

    /// <summary>#298: quantas casas têm alguém no mercado agora (a leitura rápida de quem está fora do mapa).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Out { get; set; }

    /// <summary>#430: quantas casas têm alguém na loja buscando a peça do conserto agora (a leitura rápida de quem está fora do mapa).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int PartsOut { get; set; }

    /// <summary>#298: a ida ao mercado de <paramref name="npc"/> (da casa <paramref name="household"/>), ou nula.</summary>
    public GroceryTrip? TripOf(long household, long npc) => Out > 0 && Of(household)?.Trip is { Delivery: false } t && t.Npc == npc ? t : null;

    public HouseFood? Of(long household)
    {
        int lo = 0, hi = Houses.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long id = Houses[mid].Household;
            if (id == household) return Houses[mid];
            if (id < household) lo = mid + 1;
            else hi = mid - 1;
        }

        return null;
    }

    internal HouseFood Add(long household, long nowMs, string storage)
    {
        var house = new HouseFood { Household = household, SinceMs = nowMs, Storage = storage };
        int at = Houses.FindIndex(h => h.Household > household);
        if (at < 0) Houses.Add(house);
        else Houses.Insert(at, house);
        return house;
    }
}
