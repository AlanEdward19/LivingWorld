using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#316: um tipo de roupa (casa, trabalho, uniforme, sair, dormir, frio), tudo em dado (<c>Clothes.kinds</c>). <c>CleanHours</c>: horas vestida até a peça ficar suja (a sujeira é
/// preguiçosa: horas vestidas ÷ isto). <c>Keep</c>: quantas a pessoa tem ao começar e quer manter (abaixo disso compra). <c>Issued</c>: o empregador dá (o uniforme), não se compra.
/// <c>Color</c>: a cor que o cliente pinta (hex, sem #). <c>WarmthC</c>: quantos graus a peça vestida soma à sensação de frio do corpo (o agasalho). <c>Outer</c> (#359): a peça vai por cima
/// (o agasalho): não vai ao cesto a cada banho (só pela própria sujeira, <c>hamperAt</c>), a lavagem deixa de fora o último do dono com frio na porta ou no tempo do varal, e no frio a do cesto ainda se veste.
/// <c>Indoors</c> (#375): a peça não sai de casa (o pijama): na porta, quem a veste troca pela roupa do motivo da saída (a de sair, a do turno).
/// <c>RewearUpTo</c> (#384): sem uma limpa no guarda-roupa, a do cesto ainda se veste (a menos usada) enquanto a sujeira fica abaixo disso (o pijama de ontem, mais uma noite); a lavagem deixa de fora a
/// última do dono que ele veste antes de ela secar (o pijama da noite, na lavagem do fim da tarde). 0 desliga.</summary>
public sealed record ClothesKind(
    string Id, string Name, double CleanHours, int Keep,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Color = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Issued = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double WarmthC = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Outer = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Indoors = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double RewearUpTo = 0);

/// <summary>#316: o que a pessoa quer vestir agora (os "motivos" da troca), em dado. <c>Home</c> acordada em casa, <c>Sleep</c> deitada ou na hora de deitar, <c>Work</c> no turno e nos
/// <c>ShiftLeadMin</c> minutos antes de sair para ele (<c>Careers</c>: o código do cargo troca o tipo, o vigia de uniforme), <c>Cold</c> em casa quando a sensação passa abaixo de
/// <c>ColdBelowC</c> (o tempo do motor, se o mundo tem clima) e só o tira acima de <c>ColdBelowC + ColdMarginC</c>. <c>FreshAfter</c>: os usos depois dos quais se veste uma peça limpa (o banho). <c>Out</c>: a roupa de sair (a visita ao vizinho, a ida à loja).
/// <c>IndoorC</c>: os graus que a casa abriga do tempo de fora (o frio do corpo, <c>chill</c>, dentro de um prédio). <c>ShowerFirst</c> (#397): indo deitar com o banho de antes da cama devido, o pijama
/// espera o banho (uma troca só, depois dele).</summary>
public sealed record ClothesMoments(
    string Home, string Sleep, string Work, int ShiftLeadMin,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Careers = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Cold = null,
    double ColdBelowC = 14,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? FreshAfter = null,
    double ColdMarginC = 2,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Out = null,
    double IndoorC = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ShowerFirst = false);

/// <summary>#316: lavar roupa. <c>Loads</c>: o uso que lava (a máquina, o tanque) e quantas peças do cesto da casa cabem numa vez. A peça lavada vai ao varal e volta ao guarda-roupa
/// <c>DryHours</c> depois (vezes <c>RainFactor</c> se chove na hora). Cada lavagem gasta <c>WearPerWash</c> pontos da conservação (100 = nova). <c>OuterOnDress</c> (#359): vestir um destes tipos (o pijama,
/// indo deitar) com a própria peça de cima suja de vez no cesto põe a lavagem logo depois na fila, se seca antes de a pessoa precisar dela (lava à noite, seca enquanto dorme).
/// <c>NeedAheadHours</c> (#389): a peça de que alguém da casa precisa nas próximas horas e está no cesto (o único agasalho com frio previsto, a roupa do turno sem outra limpa) leva a lavar sem esperar o
/// cesto encher, se seca antes (a cláusula <c>needed</c> do plano do dia e a lavagem antes de deitar); 0 desliga.</summary>
public sealed record ClothesLaundry(IReadOnlyDictionary<string, int> Loads, double DryHours = 6, double RainFactor = 2, double WearPerWash = 6,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? OuterOnDress = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double NeedAheadHours = 0);

/// <summary>#316: comprar roupa na loja do bairro (o local do tipo <c>LocationType</c> com o recurso <c>Resource</c> no estoque): o preço do local (ou <c>Price</c>), pago da carteira para o caixa
/// da loja, um item do estoque sai (a moeda e o estoque só mudam de mão). Quem tem a idade <c>MinAgeYears</c> compra para si e para as crianças da casa; passa da reserva <c>Reserve</c> (com o plano do
/// dia, a reserva dele) e compra uma peça por dia. Dois jeitos (sem nenhum no dado, a compra é na hora, de casa): <c>Store</c>, a ida à loja a pé (a pessoa sai, fica <c>StayMin</c> na loja e volta);
/// <c>Online</c>, a encomenda de casa (o frete <c>Fee</c>; a peça chega <c>DeliveryHours</c> depois). Qual dos dois: o sorteio do dia (RNG do mundo) contra <c>Online.Chance</c>; sem tempo para a ida
/// (a loja fechada, o turno perto, a hora de deitar) a pessoa encomenda.</summary>
public sealed record ClothesShop(int LocationType, int Resource, long Price = 30, int MinAgeYears = 16, long Reserve = 40,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClothesStore? Store = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClothesOnline? Online = null);

/// <summary>#316: a ida à loja a pé: o tempo na loja (<c>StayMin</c>), a folga até o próximo compromisso (<c>SlackMin</c>) e a ida quando a rota não sai (<c>WalkMin</c>).</summary>
public sealed record ClothesStore(int StayMin = 20, int SlackMin = 30, int WalkMin = 10);

/// <summary>#316: a compra pela internet: <c>Chance</c> (0-1) de preferir encomendar a ir à loja, o frete <c>Fee</c> e a entrega <c>DeliveryHours</c> depois.</summary>
public sealed record ClothesOnline(double Chance = 0.4, long Fee = 5, double DeliveryHours = 24);

/// <summary>#316: o que a roupa vestida faz. Suja (sujeira ≥ 1) a <c>HygieneNeed</c> cai <c>DirtyHygieneFactor</c> vezes mais rápido; a conversa com quem está de roupa suja ou surrada (conservação abaixo de
/// <c>ShabbyBelow</c>) pesa no laço (<c>DirtyBond</c>/<c>ShabbyBond</c> por conversa) e a entrevista de emprego perde <c>DirtyInterview</c>/<c>ShabbyInterview</c> da chance. O frio do corpo (a medida <c>chill</c> do
/// humor e a noite ao relento) lê o <c>WarmthC</c> da peça vestida.</summary>
public sealed record ClothesEffects(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HygieneNeed = null,
    double DirtyHygieneFactor = 1, double DirtyBond = 0, double ShabbyBond = 0, double DirtyInterview = 0, double ShabbyInterview = 0, double ShabbyBelow = 25);

/// <summary>#316 (ADR-0058): o bloco <c>Clothes</c> do catálogo da casa. <c>DressUse</c>: o uso do guarda-roupa que troca de roupa. <c>HamperAt</c>: a fração de <c>CleanHours</c> a partir da qual a peça tirada
/// vai para o cesto (antes volta ao guarda-roupa para vestir de novo). <c>WornOutBelow</c>: a peça com menos conservação que isto se desfaz na lavagem. <c>StartCondition</c>: a faixa da conservação das peças de partida.
/// <c>Fallback</c>: o que vestir quando falta o tipo pedido. <c>AdultAgeYears</c>/<c>OutgrowYears</c>: a criança perde a roupa que comprou há tantos anos. <c>RetryMin</c>: de quanto em quanto tempo tenta de novo a troca
/// que não deu (o guarda-roupa ocupado). <c>OuterWashAt</c> (#359): a sujeira em que a peça de cima (o agasalho) está suja de vez: lava assim mesmo, e a casa lava por ela sem esperar o cesto encher
/// (a cláusula <c>outerDue</c> do plano do dia, a lavagem antes de deitar) quando seca antes de o dono precisar. <c>OuterWashAnywayAt</c>: imunda, lava mesmo sem a janela (a semana de chuva e frio).</summary>
public sealed record ClothesRules(
    IReadOnlyList<ClothesKind> Kinds, string DressUse, ClothesMoments Moments, ClothesLaundry Laundry, ClothesEffects Effects,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClothesShop? Shop = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, IReadOnlyList<string>>? Fallback = null,
    double HamperAt = 0.6, double WornOutBelow = 12, IReadOnlyList<double>? StartCondition = null, int AdultAgeYears = 16, int OutgrowYears = 1, int RetryMin = 5,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null,
    double OuterWashAt = 1, double OuterWashAnywayAt = 1.25,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClothesLayers? Layers = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OverUse = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FashionRules? Fashion = null)
{
    public ClothesKind? Find(string id)
    {
        for (int i = 0; i < Kinds.Count; i++)
            if (Kinds[i].Id == id) return Kinds[i];
        return null;
    }
}

/// <summary>#361: as camadas. Com o bloco, a peça de cima do frio (o tipo <c>moments.cold</c> com <c>outer</c>) vai POR CIMA da roupa do momento (a de casa, a do turno), não no lugar dela:
/// posta na porta quando faz frio lá fora (ou fará antes da volta), pendurada na porta ao entrar em casa quando dentro está ameno, molhada primeiro pela chuva. O calor das duas soma.
/// <c>LookAheadHours</c>: sem volta marcada (o passeio, a visita), quantas horas adiante a pessoa olha o tempo na porta. O uso que põe ou tira o agasalho é <c>overUse</c> do bloco <c>Clothes</c>
/// (o comando do jogador; sem camadas, não faz nada). Sem o bloco, uma peça por vez (#316/#359).</summary>
public sealed record ClothesLayers(double LookAheadHours = 0);

/// <summary>#316: onde a peça está: no guarda-roupa, vestida, no cesto de roupa suja ou no varal.</summary>
public enum GarmentPlace : byte { Closet = 0, Worn = 1, Hamper = 2, Drying = 3 }

/// <summary>#316: uma peça (um conjunto de roupa de um tipo). <c>WornMs</c>: o tempo vestida desde a última lavagem, sem a vez em curso (a vestida soma <c>now − WornSinceMs</c> do guarda-roupa: preguiçoso).
/// <c>Condition</c>: conservação, 100 nova, cai a cada lavagem. <c>ReadyMs</c>: no varal, quando seca. <c>BoughtMs</c>/<c>BoughtAgeYears</c>: quando e com que idade a pessoa a ganhou (0 = de partida).</summary>
public sealed record Garment(int Id, string Kind, double Condition, long WornMs, GarmentPlace Place,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long ReadyMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long BoughtMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int BoughtAgeYears = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<GarmentPart>? Parts = null); // #1534: as peças de que a roupa é feita

/// <summary>#316: a ida à loja de roupa em curso: a loja, a chegada (a compra), a volta e se o corpo já saiu de casa.</summary>
public sealed record ClothesTrip(long Store, long AtMs, long BackMs, bool Out);

/// <summary>#316: a peça encomendada pela internet: o tipo, para quem e quando chega.</summary>
public sealed record ClothesOrder(string Kind, long For, long ArriveMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<GarmentPart>? Parts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Condition = 0);

/// <summary>#316: o guarda-roupa da pessoa (canônico: a troca, a lavagem e a compra o leem). <c>WornSinceMs</c>: desde quando veste a peça <c>Worn</c> (-1 = nenhuma). <c>Fresh</c>: depois do banho quer uma peça limpa.
/// <c>NextId</c>: o id da próxima peça. <c>LastBuyDay</c>: o dia da última compra ou da ida à loja que voltou sem comprar (uma por dia). <c>Trip</c>: a ida à loja em curso; <c>Orders</c>: as encomendas que não chegaram. <c>Wet</c>: chegou em casa
/// com a roupa molhada da chuva (troca, e a peça tirada vai secar). <c>Over</c> (#361): a peça de cima vestida por cima (o agasalho), desde <c>OverSinceMs</c> (-1: pendurada fora do mapa, no trabalho, não suja). A sujeira nunca é escrita por tick: sai de <c>WornMs</c> e do relógio na leitura.</summary>
public sealed record WardrobeState(IReadOnlyList<Garment> Items, int Worn, long WornSinceMs, int NextId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Fresh = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long LastBuyDay = -1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClothesTrip? Trip = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ClothesOrder>? Orders = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Wet = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Over = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long OverSinceMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SparePart>? Spare = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Chosen = null) // #1534: as peças soltas e a roupa que o jogador escolheu vestir
{
    /// <summary>#361: a peça de cima vestida por cima da <c>Worn</c> (o agasalho), ou nula.</summary>
    [JsonIgnore]
    public Garment? OverGarment
    {
        get
        {
            if (Over is not { } id) return null;
            for (int i = 0; i < Items.Count; i++)
                if (Items[i].Id == id) return Items[i];
            return null;
        }
    }

    [JsonIgnore]
    public Garment? WornGarment
    {
        get
        {
            for (int i = 0; i < Items.Count; i++)
                if (Items[i].Id == Worn) return Items[i];
            return null;
        }
    }
}
