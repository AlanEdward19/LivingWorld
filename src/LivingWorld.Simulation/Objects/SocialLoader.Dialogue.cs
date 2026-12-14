using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

// Parte de SocialLoader: o bloco Social.dialogue (#455, AD-342), as falas que o jogador escolhe na conversa. O código não conhece nenhuma fala: id, texto,
// condição (de uma lista fechada) e a interação que ela dispara são do dado; a interação e os estados citados têm de existir no catálogo.
public static partial class SocialLoader
{
    private const int MaxDialogueLines = 9; // as teclas 1 a 9

    private static Result<DialogueRules?> ParseDialogue(JsonNode? node, IReadOnlyList<SocialInteractionDef> interactions, IReadOnlyList<RelationStateDef> states)
    {
        const string at = "Social.dialogue";
        if (node is null) return Result<DialogueRules?>.Ok(null);
        if (node is not JsonObject o || o["lines"] is not JsonArray list || list.Count == 0) return DialogueFail($"{at}: {{max, lines: [{{id, say, ...}}], texts}}");
        int max = (int)Opt(o["max"], MaxDialogueLines);
        if (max is < 2 or > MaxDialogueLines) return DialogueFail($"{at}.max: de 2 a {MaxDialogueLines} (as teclas da conversa)");
        var lines = new List<DialogueLineDef>();
        for (int i = 0; i < list.Count; i++)
        {
            var where = $"{at}.lines[{i}]";
            if (list[i] is not JsonObject l || !Text(l["id"], out var id) || id.Length == 0 || !Text(l["say"], out var say) || say.Length is 0 or > 120)
                return DialogueFail($"{where}: {{id, say (1 a 120 caracteres)}}");
            if (lines.Any(x => x.Id == id)) return DialogueFail($"{where}.id: '{id}' duplicado");
            string? interaction = Text(l["interaction"], out var it) ? it : null;
            if (interaction is not null && !interactions.Any(x => x.Id == interaction)) return DialogueFail($"{where}.interaction: '{interaction}' não está em Social.interactions");
            string? topic = Text(l["topic"], out var tp) ? tp : null;
            if (topic is not null && !DialogueTopics.All.Contains(topic)) return DialogueFail($"{where}.topic: use {string.Join("|", DialogueTopics.All)}");
            List<string>? only = null;
            if (l["states"] is JsonArray st)
            {
                only = [];
                foreach (var s in st)
                {
                    if (!Text(s, out var sid) || !states.Any(x => x.Id == sid)) return DialogueFail($"{where}.states: '{s}' não está em Social.states");
                    only.Add(sid);
                }
            }

            int? from = l["fromHour"] is null ? null : (int)Opt(l["fromHour"], 0), to = l["toHour"] is null ? null : (int)Opt(l["toHour"], 0);
            if ((from is null) != (to is null) || from is < 0 or > 47 || to is < 0 or > 47) return DialogueFail($"{where}: fromHour e toHour juntos (horas do dia)");
            lines.Add(new DialogueLineDef(id, say, interaction, topic, only, from, to, Flag(l["end"])));
        }

        if (lines.Count(l => l.End) != 1) return DialogueFail($"{at}.lines: exatamente uma fala com \"end\": true (a despedida)");
        var texts = new Dictionary<string, string>();
        if (o["texts"] is JsonObject t)
            foreach (var (key, value) in t)
            {
                if (!Text(value, out var said)) return DialogueFail($"{at}.texts.{key}: texto");
                texts[key] = said;
            }

        return Result<DialogueRules?>.Ok(new DialogueRules(max, lines, texts));
    }

    private static Result<DialogueRules?> DialogueFail(string error) => Result<DialogueRules?>.Fail(error);
}
