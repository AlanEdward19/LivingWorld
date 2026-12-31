using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1366: lê o bloco <c>Phone</c>. A aceitação e os efeitos de uma mensagem são os mesmos da conversa (<c>Social</c>), lidos pelo mesmo código.</summary>
public static partial class SocialLoader
{
    internal static Result<PhoneCatalog?> ParsePhone(JsonNode? node, NeedCatalog? needs, SocialCatalog? social)
    {
        static Result<PhoneCatalog?> No(string why) => Result<PhoneCatalog?>.Fail(why);
        if (node is null) return Result<PhoneCatalog?>.Ok(null);
        if (node is not JsonObject o) return No("Phone: precisa ser um objeto");
        if (social is null) return No("Phone: precisa do bloco Social (a resposta usa as relações)");
        bool Known(string id) => NeedIds.IsBuiltin(id) || needs?.Find(id) is not null;
        if (o["name"]?.ToString() is not { Length: > 0 } name) return No("Phone.name: o nome do aparelho");
        if (!Whole(o["minAgeYears"], 5, 120, out int age)) return No("Phone.minAgeYears: de 5 a 120");
        if (!Whole(o["keepMessages"], 10, 1000, out int keep)) return No("Phone.keepMessages: de 10 a 1000");
        if (!Whole(o["maxTransfer"], 1, int.MaxValue, out int transfer)) return No("Phone.maxTransfer: 1 ou mais");
        if (o["messages"] is not JsonArray { Count: > 0 } list) return No("Phone.messages: ao menos uma mensagem");
        var messages = new List<PhoneMessage>();
        var categories = social.Categories.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"Phone.messages[{i}]";
            if (list[i] is not JsonObject m || m["id"]?.ToString() is not { Length: > 0 } id || id.Contains(':') || m["label"]?.ToString() is not { Length: > 0 } label || m["text"]?.ToString() is not { Length: > 0 } text)
                return No($"{at}: {{id (sem dois-pontos), label, text}}");
            if (messages.Exists(x => x.Id == id)) return No($"{at}.id: '{id}' repetido");
            var accept = ParseAccept(m["accept"], at, categories, Known);
            if (!accept.IsSuccess) return No(accept.Error!);
            var effects = ParseEffects(m["effects"], $"{at}.effects", Known);
            if (!effects.IsSuccess) return No(effects.Error!);
            var refused = ParseEffects(m["refused"], $"{at}.refused", Known);
            if (!refused.IsSuccess) return No(refused.Error!);
            if (Lines(m["yes"]) is not { Count: > 0 } yes || Lines(m["no"]) is not { Count: > 0 } no) return No($"{at}: yes e no são listas de respostas");
            if (!Whole(m["cooldownMin"], 0, 100_000, out int cooldown)) return No($"{at}.cooldownMin: de 0 a 100000");
            int affection = 0;
            if (m["affectionMin"] is { } min && !Whole(min, 0, 100, out affection)) return No($"{at}.affectionMin: de 0 a 100");
            bool visit = false;
            if (m["visit"] is { } comes && (comes is not JsonValue v || !v.TryGetValue(out visit))) return No($"{at}.visit: true ou false");
            messages.Add(new PhoneMessage(id, label, text, accept.Value!, effects.Value!, refused.Value!, yes, no, cooldown, affection, visit));
        }

        PhoneHabit? habit = null;
        if (o["habit"] is JsonObject h)
        {
            if (h["need"]?.ToString() is not { Length: > 0 } need || !Known(need)) return No("Phone.habit.need: necessidade desconhecida");
            if (!Whole(h["below"], 1, 100, out int below) || !Whole(h["hour"], 0, 23, out int hour) || !Whole(h["quietHours"], 1, 10_000, out int quiet)) return No("Phone.habit: {need, below, hour, message, quietHours}");
            if (h["message"]?.ToString() is not { } said || !messages.Exists(x => x.Id == said)) return No("Phone.habit.message: não está em Phone.messages");
            habit = new PhoneHabit(need, below, hour, said, quiet);
        }

        return Result<PhoneCatalog?>.Ok(new PhoneCatalog(name, age, keep, transfer, messages, habit));
    }

    private static bool Whole(JsonNode? node, int min, int max, out int value)
    {
        value = 0;
        return node is JsonValue v && v.TryGetValue(out value) && value >= min && value <= max;
    }

    private static List<string>? Lines(JsonNode? node) =>
        node is JsonArray list && list.All(x => x?.ToString() is { Length: > 0 }) ? list.Select(x => x!.ToString()).ToList() : null;
}
