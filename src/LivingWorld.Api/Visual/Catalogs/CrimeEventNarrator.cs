using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Api.Visual.Catalogs;

/// <summary>Crime, violência e justiça no cliente como acontecem (AD-150; o dono pediu "totalmente explícito"): autor, vítima,
/// motivo, bem, desfecho e punição, com o nome das pessoas. O observador é onisciente: o furto que ninguém viu aparece como
/// tal, e o julgamento diz se o condenado era mesmo o culpado. Nulo para os outros eventos (ficam com o rótulo genérico).</summary>
public static class CrimeEventNarrator
{
    public static string? Describe(WorldState world, WorldEvent evt)
    {
        var f = evt.Payload.Split('|');
        string At(int i) => i < f.Length ? f[i] : "";
        string Who(int i) => long.TryParse(At(i), out long id) && id >= 0
            ? world.FindNpc(new NpcId(id))?.Name ?? world.ColdArchive.Lookup(id)?.Name ?? $"#{id}" : "a cidade"; // AD-178: morto arquivado mantém o nome
        // #570 (AD-393): o sexo de cada pessoa citada, do vivo ou do arquivado; a forma feminina vem escrita aqui, não de troca de sufixo
        Sex? SexOf(int i) => long.TryParse(At(i), out long id) && id >= 0
            ? world.FindNpc(new NpcId(id))?.Sex ?? world.ColdArchive.Lookup(id)?.Sex : null;
        string G(int i, string male, string female) => SexOf(i) is { } sex ? Gendered.Pick(male, female, sex) : male;
        return evt.Kind switch
        {
            WorldEventKind.TheftCommitted => Theft(At, Who, G),
            WorldEventKind.Assault =>
                $"{Who(0)} agrediu {Who(1)} ({Motive(At(2), G)}): {(At(4) == "morto" ? "morreu" : $"{G(1, "ferido", "ferida")}, perdeu {At(3)} de saúde")}; {Seen(At(5))}",
            WorldEventKind.CrimeReported =>
                $"{Who(0)} denunciou {Who(1)} por {Crime(At(3))}{(At(6) == "tardia" ? ", depois de calar" : "")}{(At(4) == "0" ? $" (acusação falsa: não foi {G(1, "ele", "ela")})" : "")}",
            WorldEventKind.Verdict => Verdict(At, Who, G),
            WorldEventKind.Banished => (At(3) switch
            {
                "fuga" => $"{Who(0)} fugiu da vila antes do julgamento por {Crime(At(2))}",
                "abjurou" => $"{Who(0)} deixou o asilo e jurou não voltar à vila, acusação de {Crime(At(2))}", // #165
                "reincidente" => $"{Who(0)} tinha voltado às escondidas e foi {G(0, "banido", "banida")} de novo",
                _ => $"{Who(0)} foi {G(0, "banido", "banida")} da vila por {Crime(At(2))}",
            })
                + (At(4) is "" or "0" ? "" : $"; {At(4)} moedas confiscadas para o caixa da cidade"),
            // #165: a corte como gente
            WorldEventKind.OfficeTaken => At(2) == "juiz"
                ? $"{Who(0)} passou a presidir a corte ({At(3) switch { "riqueza" => "a maior riqueza", "idade" => "a mais idade", "heranca" => "por herança", _ => "o maior respeito" }})"
                : $"{Who(0)} entrou para a guarda da cidade",
            WorldEventKind.Arrested => $"{Who(0)} foi {G(0, "preso", "presa")} até a corte por {At(2)} ({At(3) switch { "flagrante" => $"{G(0, "pego", "pega")} no ato", "guarda" => "pela guarda", "vizinhos" => "pelos vizinhos", "reconhecido" => $"{G(0, "reconhecido", "reconhecida")} depois de voltar", _ => "deixou o asilo e se entregou" }})",
            WorldEventKind.Released when At(2) == "fuga" => $"{Who(0)} sumiu da cela depois de {At(4)} dias, e a corte {G(0, "o", "a")} procura",
            WorldEventKind.Released when At(2) == "fuga_asilo" => $"{Who(0)} sumiu do asilo depois de {At(4)} dias, e a corte {G(0, "o", "a")} procura",
            WorldEventKind.Released => $"{Who(0)} deixou a prisão depois de {At(4)} dias ({At(2) switch { "fianca" => $"a família pagou {At(3)} moedas de fiança", "sem_sustento" => "ninguém tinha como sustentar a prisão", "sem_caso" => "o caso acabou", "inocentado" => G(0, "inocentado", "inocentada"), _ => "cumpriu a pena" }})",
            WorldEventKind.Pardoned => $"{Who(1)} perdoou {Who(0)}: a pena de {Penalty(At(3))} virou {Penalty(At(4))}{(At(5) is "" or "0" ? "" : $"; a família pagou {At(5)} moedas")}",
            WorldEventKind.OutlawReturned => $"{Who(0)}, {G(0, "banido", "banida")} há {At(3)} dias, voltou às escondidas para a casa dos seus",
            WorldEventKind.AsylumTaken => $"{Who(0)}, {G(0, "acusado", "acusada")} de {At(2)}, buscou asilo",
            WorldEventKind.PrisonVisited => $"{Who(0)} visitou {Who(1)} na prisão{(At(2) is "" or "0" ? "" : " e levou comida")}", // #1022
            WorldEventKind.Executed => $"{Who(0)} foi {G(0, "enforcado", "enforcada")} por sentença",
            WorldEventKind.Homicide when At(1) == "fogo" => $"{Who(0)} morreu num incêndio posto por alguém",
            WorldEventKind.Homicide when At(1) == "volante" => $"{Who(0)} morreu na batida de um veículo", // #1433
            WorldEventKind.Homicide => $"{Who(0)} foi {G(0, "morto", "morta")} numa agressão",
            WorldEventKind.InheritanceDisputed => $"{Who(0)} e {Who(1)} brigaram pela herança de {Who(2)} ({At(3)} moedas)",
            WorldEventKind.TheftDiscovered => $"{Who(1)} soube que {Who(0)} {G(1, "o", "a")} furtou",
            WorldEventKind.DomesticViolence =>
                $"{Who(0)} agrediu em casa {Bond(At(2), G)} {Who(1)} ({Motive(At(3), G)}): {(At(5) == "morto" ? "morreu" : $"{G(1, "ferido", "ferida")}, perdeu {At(4)} de saúde")}",
            WorldEventKind.Kidnapped => $"{Who(0)} sequestrou {Who(1)} ({Motive(At(2), G)}){(At(4) is "" or "0" ? "" : $", pediu {At(4)} moedas de resgate")}; {Seen(At(5))}",
            WorldEventKind.KidnappingEnded => Freed(At, Who, G),
            // #164: a consequência na casa, sem detalhe de ato nenhum
            WorldEventKind.FledHome => $"{Who(0)} saiu de casa por causa da violência de {Who(1)} e {At(4) switch { "outra-vila" => "foi para outro povoado", "parente" => $"foi morar com {Who(5)}, da família", _ => $"foi morar com {Who(5)}" }}",
            WorldEventKind.UnwantedPregnancy => $"A gravidez de {Who(0)} apareceu; {At(2) switch { "marido-aceita" => "o marido ficou ao lado dela", "marido-rejeita" => "o marido se afastou dela", "marido" => "o marido ficou sabendo", "casamento" => $"a norma do lugar impôs o casamento com {Who(1)}", _ => "ela não tem marido" }}",
            WorldEventKind.UnwantedChild => At(2) switch
            {
                "aceita" => $"{Who(1)} decidiu criar {Who(0)}",
                "entregue" => $"{Who(1)} entregou {Who(0)} para outra casa criar",
                _ => $"{Who(0)} ficou com {Who(1)}: nenhuma casa pôde {G(0, "acolhê-lo", "acolhê-la")}",
            },
            // #1436: o fato e o que o causou; nada sobre como
            WorldEventKind.PregnancyEnded => $"{Who(0)} {At(3) switch { "seguiu" => "quis interromper a gestação, e ela seguiu", "morte" => "interrompeu a gestação e morreu", _ => "interrompeu a gestação" }} ({Reason(At(2))}){(At(4) is "" or "0" ? "" : "; a saúde dela piorou")}",
            WorldEventKind.NewbornRefused => $"{Who(1)} tirou a vida de {Who(0)}, {G(0, "recém-nascido", "recém-nascida")} ({Reason(At(2))}); {(At(3) == "0" ? "ninguém soube" : "alguém percebeu")}",
            // limite da fatia (AD-154): só o nome do crime, autor e vítima; nenhum detalhe do ato
            WorldEventKind.SexualAssault => At(2) == "crianca"
                ? $"{Who(0)} cometeu um crime grave contra a criança {Who(1)}" // só em registro de mundo antigo: o motor não gera mais
                : $"{Who(0)} estuprou {Who(1)}",
            _ => null,
        };
    }

    private static string Crime(string kind) => kind switch { "caca_proibida" => "caçar no que é do senhor", "infanticidio" => "infanticídio", _ => kind }; // #167

    /// <summary>#1436: por que não quis, ou não pôde, ter o filho.</summary>
    private static string Reason(string cause) => cause switch
    {
        "fome" => "a casa passava fome",
        "miseria" => "a casa não tinha com que viver",
        "filhos" => "já havia filhos demais para criar",
        "violencia" => "a gravidez veio de uma violência",
        "sozinha" => "estava sozinha",
        "rejeitada" => "o marido a rejeitou",
        "tristeza" => "a tristeza depois do parto",
        _ => "não se sabe por quê",
    };

    private static string Theft(Func<int, string> at, Func<int, string> who, Gender g)
    {
        string from = at(2) switch
        {
            "pessoa" => $"de {who(1)}",
            "casa" => $"da casa de {who(1)}",
            "banca" => $"da oficina de {who(1)}",
            "espolio" => "do que ficou no chão", // #164
            "artefato" => $"de {who(1)}",
            "peca" or "animal" => $"da casa de {who(1)}",
            "celeiro" => "do celeiro",
            _ => $"da caixa da oficina de {who(1)}",
        };
        string what = at(4) switch { "moeda" => $"{at(5)} moedas", "peca" => "uma peça", "animal" => "um animal de tração", "artefato" => "um objeto que dá poder", _ => $"{at(5)} de {at(4)}" };
        string noticed = at(11) == "1" ? "pessoa notou" : "pessoas notaram";
        string way = at(11) is "" or "0" ? "" : g(0, $"; {at(11)} {noticed} a passagem dele", $"; {at(11)} {noticed} a passagem dela"); // #164: a frase inteira em cada gênero, para a tradução
        return at(7) == "levou"
            ? $"{who(0)} furtou {what} {from} ({Motive(at(3), g)}, valor {at(6)}); {Seen(at(8))}{way}"
            : $"{who(0)} tentou furtar {from} ({Motive(at(3), g)}) e falhou; {Seen(at(8))}{way}";
    }

    private static string Verdict(Func<int, string> at, Func<int, string> who, Gender g)
    {
        string truth = at(7) == "1" ? "" : " — inocente de verdade";
        if (at(4) != "culpado")
            return $"{who(0)} foi {g(0, "julgado", "julgada")} por {Crime(at(3))} e {g(0, "inocentado", "inocentada")}{(at(7) == "1" ? $" — mas tinha sido {g(0, "ele", "ela")}" : "")}";
        string sentence = at(5) switch
        {
            "multa" => $"multa e restituição de {at(6)} moedas",
            "multa_castigo" => $"pagou {at(6)} moedas e foi ao pelourinho",
            "castigo" => "açoite no pelourinho (não tinha como pagar)",
            "banimento" => "banimento",
            "forca" => "forca",
            // #165: a pena proporcional
            "reposicao" => $"repor o que tirou (pagou {at(6)} moedas agora)",
            "trabalho" => $"pagou {at(6)} moedas e deve dias de trabalho",
            "cadeia" => $"cadeia, e pagou {at(6)} moedas",
            "acoite" => $"castigo no pelourinho, e pagou {at(6)} moedas",
            _ => at(5),
        };
        string relief = at(10) is "" or "0" ? "" : $"; a cidade mandou {at(10)} de comida para a casa";
        string judge = at(8) is "" or "-1" ? "" : $" ({(at(9) == "apelacao" ? "mantido na apelação; " : "")}julgou {who(8)})";
        return $"{who(0)} foi {g(0, "condenado", "condenada")} por {Crime(at(3))}: {sentence}{relief}{judge}{truth}";
    }

    private static string Penalty(string name) => name switch
    {
        "acoite" => "castigo no pelourinho",
        "reposicao" => "reposição",
        _ => name,
    };

    /// <summary>O laço de quem apanhou (pessoa 1) no gênero dela: "a filha", "a mãe", "outra moradora,"; "o cônjuge" serve aos dois.</summary>
    private static string Bond(string bond, Gender g) => bond switch
    {
        "conjuge" => "o cônjuge",
        "filho" => g(1, "o filho", "a filha"),
        "pai" => g(1, "o pai", "a mãe"),
        _ => g(1, "outro morador,", "outra moradora,"),
    };

    private static string Freed(Func<int, string> at, Func<int, string> who, Gender g) => at(2) switch
    {
        "resgate" => $"{who(0)} voltou para casa depois de {at(3)} dias: a família pagou {at(4)} moedas a {who(1)}{(at(7) is "" or "-1" ? "" : $", com {who(7)} fazendo a ponte")}",
        "casamento" => $"a família de {who(0)} aceitou o casamento com {who(1)} depois de {at(3)} dias, por {at(4)} moedas", // #164: só onde a norma permite
        "fuga" => $"{who(0)} fugiu do cativeiro de {who(1)} depois de {at(3)} dias",
        "achada" => $"{who(0)} foi {g(0, "achado", "achada")} pela família no cativeiro de {who(1)} depois de {at(3)} dias",
        "morte" => $"{who(0)} morreu no cativeiro de {who(1)}",
        "incendio" => $"{who(0)} saiu do cativeiro quando a casa de {who(1)} pegou fogo, depois de {at(3)} dias",
        "autor_saiu" => $"{who(0)} saiu do cativeiro: {who(1)} não está mais na vila",
        _ => $"{who(1)} soltou {who(0)} depois de {at(3)} dias",
    };

    /// <summary>O motivo de quem agiu (pessoa 0) no gênero dela ("por ter sido denunciada"); "pego em flagrante" é de quem apanhou (pessoa 1),
    /// o ladrão que a vítima pegou no ato.</summary>
    private static string Motive(string motive, Gender g) => motive switch
    {
        "temperamento" => "por temperamento",
        "bebida" => "depois de beber", // #164
        "desemprego" => "sem trabalho",
        "resgate" => "por resgate",
        "posse" => "para ficar com a pessoa",
        "a-forca" => "levou à força",
        "sequestro" => g(0, "por ter sido sequestrado", "por ter sido sequestrada"),
        "violencia_sexual" => g(0, "por ter sido estuprado", "por ter sido estuprada"),
        "fome" => "por fome",
        "miseria" => "por miséria",
        "oportunidade" => "por oportunidade",
        "ofensa" => "por ofensa",
        "ciume" => "por ciúme",
        "traicao" => "por traição",
        "heranca" => "por herança",
        "denuncia" => g(0, "por ter sido denunciado", "por ter sido denunciada"),
        "poder" => "com um poder",
        "volante" => "com o veículo que dirigia",
        "medo_de_poder" => "por medo do poder que viu",
        "vinganca" => "por vingança",
        "flagrante" => g(1, "pego em flagrante", "pega em flagrante"),
        "agressao" => "por ter apanhado antes",
        "dano" => "pelo estrago no que é seu",
        "furto" => g(0, "por ter sido furtado", "por ter sido furtada"),
        _ => motive,
    };

    private static string Seen(string seers) => seers switch { "0" or "" => "ninguém viu", "1" => "1 viu", _ => $"{seers} viram" };

    /// <summary>A forma da palavra no gênero da pessoa <c>person</c> do payload (masculina, feminina); sem a pessoa no mundo nem no arquivo, a masculina.</summary>
    private delegate string Gender(int person, string male, string female);
}
