using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#320: as causas que o motor começa sozinho (calor, esforço, susto) e o "chama ajuda", lidos do bloco <c>Symptoms</c> com o caminho do campo em cada erro. Cada bloco ausente = nulo (nada roda).</summary>
public static partial class SymptomLoader
{
    private static Result<(HeatRules?, EffortRules?, FrightRules?, HelpRules?)> ParseTriggers(JsonObject o, List<SymptomCause> causes)
    {
        string? Episode(JsonNode? node, string at, out string? error)
        {
            error = null;
            if (!Text(node, out var id) || causes.FirstOrDefault(c => c.Id == id) is not { Need: null }) { error = $"{at}: causa de episódio (sem need) de causes"; return null; }
            return id;
        }

        HeatRules? heat = null;
        if (o["heat"] is { } heatNode)
        {
            string at = $"{Root}.heat";
            if (heatNode is not JsonObject h) return TFail($"{at}: precisa ser um objeto");
            var cause = Episode(h["cause"], $"{at}.cause", out var e);
            if (e is not null) return TFail(e);
            if (!Number(h["restAboveC"], out var rest) || rest is < 20 or > 60) return TFail($"{at}.restAboveC: °C de 20 a 60");
            if (!Number(h["exertAboveC"], out var exert) || exert is < 15 or > 60 || exert > rest) return TFail($"{at}.exertAboveC: °C de 15 a 60, até restAboveC");
            if (!Number(h["spanC"], out var span) || span is <= 0 or > 30) return TFail($"{at}.spanC: °C de 0 a 30");
            if (!Number(h["perHour"], out var perHour) || perHour is < 0 or > 1) return TFail($"{at}.perHour: chance por hora de 0 a 1");
            double indoor = 0, thirst = 0;
            if (h["indoorDropC"] is { } ind && (!Number(ind, out indoor) || indoor is < 0 or > 15)) return TFail($"{at}.indoorDropC: °C de 0 a 15");
            if (h["thirstBelow"] is { } tb && (!Number(tb, out thirst) || thirst is < 0 or > 100)) return TFail($"{at}.thirstBelow: nível de 0 a 100");
            heat = new HeatRules(cause!, rest, exert, span, perHour, indoor, thirst);
        }

        EffortRules? effort = null;
        if (o["effort"] is { } effortNode)
        {
            string at = $"{Root}.effort";
            if (effortNode is not JsonObject f) return TFail($"{at}: precisa ser um objeto");
            var cause = Episode(f["cause"], $"{at}.cause", out var e);
            if (e is not null) return TFail(e);
            if (f["afterHours"] is not JsonObject ao || ao.Count == 0) return TFail($"{at}.afterHours: {{ação: horas}}");
            var after = new SortedDictionary<string, double>(StringComparer.Ordinal);
            foreach (var (action, v) in ao)
            {
                if (!Enum.TryParse<ActionType>(action, out _) || !Number(v, out var hours) || hours is <= 0 or > 48) return TFail($"{at}.afterHours.{action}: ação do motor (Work, Travel...) com horas de 0 a 48");
                after[action] = hours;
            }

            effort = new EffortRules(cause!, after);
        }

        FrightRules? fright = null;
        if (o["fright"] is { } frightNode)
        {
            string at = $"{Root}.fright";
            if (frightNode is not JsonObject f) return TFail($"{at}: precisa ser um objeto");
            var cause = Episode(f["cause"], $"{at}.cause", out var e);
            if (e is not null) return TFail(e);
            if (!Number(f["chance"], out var chance) || chance is < 0 or > 1) return TFail($"{at}.chance: de 0 a 1");
            if (!Number(f["noiseDb"], out var db) || db is < 0 or > 200) return TFail($"{at}.noiseDb: dB de 0 a 200");
            double weight = 0;
            if (f["stabilityWeight"] is { } sw && (!Number(sw, out weight) || weight is < 0 or > 1)) return TFail($"{at}.stabilityWeight: de 0 a 1");
            fright = new FrightRules(cause!, chance, db, weight);
        }

        HelpRules? help = null;
        if (o["help"] is { } helpNode)
        {
            string at = $"{Root}.help";
            if (helpNode is not JsonObject h) return TFail($"{at}: precisa ser um objeto");
            if (!Number(h["unwellAbove"], out var unwell) || unwell is <= 0 or > 100) return TFail($"{at}.unwellAbove: intensidade de 1 a 100");
            if (!Number(h["checkMin"], out var check) || check is < 1 or > 120) return TFail($"{at}.checkMin: minutos de 1 a 120");
            if (!Number(h["everyH"], out var every) || every is < 1 or > 48) return TFail($"{at}.everyH: horas de 1 a 48");
            if (!Number(h["callAbove"], out var call) || call < unwell || call > 100) return TFail($"{at}.callAbove: intensidade de unwellAbove a 100");
            var texts = Words(h["texts"], $"{at}.texts", ["checked", "called", "closed"], out var e);
            if (e is not null) return TFail(e);
            help = new HelpRules(unwell, (int)check, (int)every, call, texts);
        }

        return Result<(HeatRules?, EffortRules?, FrightRules?, HelpRules?)>.Ok((heat, effort, fright, help));
    }

    private static Result<(HeatRules?, EffortRules?, FrightRules?, HelpRules?)> TFail(string error) => Result<(HeatRules?, EffortRules?, FrightRules?, HelpRules?)>.Fail(error);
}
