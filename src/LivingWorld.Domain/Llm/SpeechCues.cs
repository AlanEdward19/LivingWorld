namespace LivingWorld.Domain.Llm;

/// <summary>#1373: o que o motor entende de uma fala em outro idioma, sem IA. As regras procuram palavras em português; daqui saem as que
/// correspondem às que a pessoa usou. Em português a fala passa como veio.</summary>
public static class SpeechCues
{
    private static readonly (string Said, string Means)[] English =
    [
        ("goodbye", "tchau"), ("bye", "tchau"), ("farewell", "adeus"), ("see you", "ate logo"), ("i have to go", "preciso ir"), ("i need to go", "preciso ir"),
        ("can i help", "posso ajudar"), ("do you need help", "precisa de ajuda"), ("need any help", "precisa de ajuda"), ("do you need anything", "precisa de ajuda"),
        ("want some help", "quer ajuda"), ("want help", "quer ajuda"),
        ("help", "ajuda"),
        ("news", "novidade"), ("what's new", "novidade"), ("what is new", "novidade"), ("what happened", "o que aconteceu"), ("what's going on", "o que aconteceu"),
        ("how was your day", "como foi seu dia"), ("how's your day", "como vai seu dia"), ("how is your day", "como vai seu dia"),
        ("what did you do today", "o que voce fez hoje"),
        ("good morning", "bom dia"), ("good afternoon", "boa tarde"), ("good evening", "boa noite"), ("good night", "boa noite"),
        ("hello", "ola"), ("hi", "oi"), ("hey", "oi"), ("greetings", "salve"),
        ("how are you", "como vai"), ("how are things", "como vai"), ("how's it going", "como vai"), ("how is it going", "como vai"), ("how have you been", "como vai"),
        ("hungry", "fome"), ("hunger", "fome"), ("eat", "comer"), ("food", "comida"), ("thirsty", "sede"), ("thirst", "sede"), ("drink", "beber"), ("water", "agua"),
        ("sleepy", "sono"), ("sleep", "dormir"), ("tired", "cansado"), ("rest", "descansar"), ("alone", "sozinho"), ("lonely", "solidao"), ("company", "companhia"),
        ("sad", "triste"), ("grief", "luto"), ("cry", "chorar"), ("crying", "chorar"), ("miss", "saudade"),
        ("afraid", "medo"), ("scared", "medo"), ("fear", "medo"), ("frightened", "medo"), ("angry", "raiva"), ("anger", "raiva"), ("mad", "raiva"), ("hate", "odio"),
        ("happy", "feliz"), ("glad", "contente"), ("joy", "alegria"), ("ashamed", "vergonha"), ("shame", "vergonha"), ("guilty", "culpa"), ("guilt", "culpa"),
        ("weak", "fraco"), ("married", "casado"), ("marriage", "casamento"), ("husband", "casado"), ("wife", "casado"), ("spouse", "casado"),
        ("family", "familia"), ("children", "familia"), ("kids", "familia"), ("parents", "familia"), ("mother", "familia"), ("father", "familia"),
        ("home", "casa"), ("house", "casa"), ("live", "casa"), ("resist", "resiste"), ("fight", "lutar"), ("fighting", "lutando"), ("exhausted", "exausto"),
        ("trapped", "preso"), ("prison", "prisao"), ("how long", "preso"), ("suffer", "sofre"), ("suffering", "sofre"), ("pain", "dor"), ("hurt", "dor"), ("hurts", "dor"),
    ];

    /// <summary>A fala como as regras a leem. Em outro idioma, a fala original continua na frente: os nomes ditos nela ainda valem.</summary>
    public static string Heard(string utterance, string? language)
    {
        if (language != SpeechLanguage.English) return utterance;
        string text = utterance.ToLowerInvariant().Replace('’', '\'');
        var heard = English.Where(cue => Says(text, cue.Said)).Select(cue => cue.Means).Distinct(StringComparer.Ordinal).ToList();
        return heard.Count == 0 ? utterance : utterance + " | " + string.Join(" | ", heard);
    }

    private static bool Says(string text, string cue)
    {
        for (int at = text.IndexOf(cue, StringComparison.Ordinal); at >= 0; at = text.IndexOf(cue, at + 1, StringComparison.Ordinal))
            if ((at == 0 || !char.IsLetter(text[at - 1])) && (at + cue.Length == text.Length || !char.IsLetter(text[at + cue.Length]))) return true;
        return false;
    }
}
