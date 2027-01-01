using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#1366: o celular como dado do cenário (bloco <c>Phone</c>, catálogo <c>phone</c>): quem pode ter, as mensagens que se mandam e o que cada uma faz, e quando quem ninguém conduz
/// escreve a alguém. O motor só conhece os mecanismos (mandar, responder, transferir, pagar, procurar vaga e casa). Nulo no <see cref="ObjectCatalog"/> = mundo sem celular.</summary>
public sealed record PhoneCatalog(string Name, int MinAgeYears, int KeepMessages, long MaxTransfer, IReadOnlyList<PhoneMessage> Messages,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PhoneHabit? Habit = null)
{
    public PhoneMessage? Find(string id)
    {
        for (int i = 0; i < Messages.Count; i++)
            if (Messages[i].Id == id) return Messages[i];
        return null;
    }
}

/// <summary>Uma mensagem pronta: o texto (<c>{target}</c>, <c>{actor}</c>), quanto ela depende de quem lê (<c>Accept</c>, os mesmos termos da conversa), as respostas de quem gostou e de quem
/// não quis, o efeito de cada caso e o tempo até valer de novo com a mesma pessoa. <c>Visit</c>: quem aceita sai para a casa de quem convidou.</summary>
public sealed record PhoneMessage(string Id, string Label, string Text, SocialAccept Accept, SocialEffects Effects, SocialEffects Refused, IReadOnlyList<string> Yes, IReadOnlyList<string> No,
    int CooldownMin, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double AffectionMin = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Visit = false);

/// <summary>Quem ninguém conduz: uma vez por dia, na hora <c>Hour</c>, quem tem a necessidade <c>Need</c> abaixo de <c>Below</c> manda <c>Message</c> à pessoa de quem mais gosta e com quem não fala
/// há <c>QuietHours</c>.</summary>
public sealed record PhoneHabit(string Need, double Below, int Hour, string Message, int QuietHours);
