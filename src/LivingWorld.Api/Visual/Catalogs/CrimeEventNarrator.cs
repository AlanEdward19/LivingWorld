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
                $"{Who(0)} denunciou {Who(1)} por {At(3)}{(At(4) == "0" ? $" (acusação falsa: não foi {G(1, "ele", "ela")})" : "")}",
            WorldEventKind.Verdict => Verdict(At, Who, G),
            WorldEventKind.Banished => (At(3) == "fuga"
                ? $"{Who(0)} fugiu da vila antes do julgamento por {At(2)}"
                : $"{Who(0)} foi {G(0, "banido", "banida")} da vila por {At(2)}")
                + (At(4) is "" or "0" ? "" : $"; {At(4)} moedas confiscadas para o caixa da cidade"),
            WorldEventKind.Executed => $"{Who(0)} foi {G(0, "enforcado", "enforcada")} por sentença",
            WorldEventKind.Homicide when At(1) == "fogo" => $"{Who(0)} morreu num incêndio posto por alguém",
            WorldEventKind.Homicide => $"{Who(0)} foi {G(0, "morto", "morta")} numa agressão",
            WorldEventKind.InheritanceDisputed => $"{Who(0)} e {Who(1)} brigaram pela herança de {Who(2)} ({At(3)} moedas)",
            WorldEventKind.TheftDiscovered => $"{Who(1)} soube que {Who(0)} {G(1, "o", "a")} furtou",
            WorldEventKind.DomesticViolence =>
                $"{Who(0)} agrediu em casa {Bond(At(2), G)} {Who(1)} ({Motive(At(3), G)}): {(At(5) == "morto" ? "morreu" : $"{G(1, "ferido", "ferida")}, perdeu {At(4)} de saúde")}",
            WorldEventKind.Kidnapped => $"{Who(0)} sequestrou {Who(1)} ({Motive(At(2), G)}){(At(4) is "" or "0" ? "" : $", pediu {At(4)} moedas de resgate")}; {Seen(At(5))}",
            WorldEventKind.KidnappingEnded => Freed(At, Who, G),
            // limite da fatia (AD-154): só o nome do crime, autor e vítima; nenhum detalhe do ato
            WorldEventKind.SexualAssault => At(2) == "crianca"
                ? $"{Who(0)} cometeu estupro de vulnerável contra a criança {Who(1)}"
                : $"{Who(0)} estuprou {Who(1)}",
            _ => null,
        };
    }

    private static string Theft(Func<int, string> at, Func<int, string> who, Gender g)
    {
        string from = at(2) switch
        {
            "pessoa" => $"de {who(1)}",
            "casa" => $"da casa de {who(1)}",
            "banca" => $"da oficina de {who(1)}",
            "artefato" => $"de {who(1)}",
            _ => $"da caixa da oficina de {who(1)}",
        };
        string what = at(4) == "moeda" ? $"{at(5)} moedas" : at(4) == "artefato" ? "um objeto que dá poder" : $"{at(5)} de {at(4)}";
        return at(7) == "levou"
            ? $"{who(0)} furtou {what} {from} ({Motive(at(3), g)}, valor {at(6)}); {Seen(at(8))}"
            : $"{who(0)} tentou furtar {from} ({Motive(at(3), g)}) e falhou; {Seen(at(8))}";
    }

    private static string Verdict(Func<int, string> at, Func<int, string> who, Gender g)
    {
        string truth = at(7) == "1" ? "" : " — inocente de verdade";
        if (at(4) != "culpado")
            return $"{who(0)} foi {g(0, "julgado", "julgada")} por {at(3)} e {g(0, "inocentado", "inocentada")}{(at(7) == "1" ? $" — mas tinha sido {g(0, "ele", "ela")}" : "")}";
        string sentence = at(5) switch
        {
            "multa" => $"multa e restituição de {at(6)} moedas",
            "multa_castigo" => $"pagou {at(6)} moedas e foi ao pelourinho",
            "castigo" => "açoite no pelourinho (não tinha como pagar)",
            "banimento" => "banimento",
            "forca" => "forca",
            _ => at(5),
        };
        return $"{who(0)} foi {g(0, "condenado", "condenada")} por {at(3)}: {sentence}{truth}";
    }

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
        "resgate" => $"{who(0)} voltou para casa depois de {at(3)} dias: a família pagou {at(4)} moedas a {who(1)}",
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
        "desemprego" => "sem trabalho",
        "resgate" => "por resgate",
        "posse" => "para ficar com a pessoa",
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
