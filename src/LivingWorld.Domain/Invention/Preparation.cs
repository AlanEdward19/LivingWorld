using System.Globalization;
using System.Text;

namespace LivingWorld.Domain.Invention;

/// <summary>Uma parte da mistura: a substância e quantas doses.</summary>
public readonly record struct Ingredient(short Substance, short Doses);

/// <summary>Um preparado (#177): mistura e dose, com quem o concebeu, quando, a partir de quê e para qual problema
/// (<see cref="ChemistryTarget.Id"/>). O id é o hash da mistura e do problema, no mesmo espaço dos designs.</summary>
public sealed record Preparation(int Id, int Target, IReadOnlyList<Ingredient> Ingredients, long InventorId, long Tick, int ParentId)
{
    /// <summary>Quando alguém confirmou, pelos casos que viu, o que era só suspeita; nulo = ninguém ainda.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? ConfirmedTick { get; init; }

    public static Preparation Create(int target, IReadOnlyList<Ingredient> ingredients, long inventor, long tick, int parent) =>
        new(IdOf(target, ingredients), target, ingredients, inventor, tick, parent);

    /// <summary>FNV-1a de 32 bits sobre o problema e as partes em ordem de substância; positivo.</summary>
    public static int IdOf(int target, IReadOnlyList<Ingredient> ingredients)
    {
        uint hash = 2166136261;
        void Mix(int value)
        {
            for (int b = 0; b < 4; b++) { hash ^= (byte)(value >> (8 * b)); hash *= 16777619; }
        }

        Mix(-1); // separa do espaço dos designs, que começam pela forma (0..3)
        Mix(target);
        foreach (var i in ingredients.OrderBy(i => i.Substance)) { Mix(i.Substance); Mix(i.Doses); }
        int id = (int)(hash & 0x7FFFFFFF);
        return id == 0 ? 1 : id;
    }

    /// <summary>Partes como inteiros separados por vírgula: a forma compacta do evento agendado e do que se tentou por último.</summary>
    public static string Encode(IReadOnlyList<Ingredient> ingredients)
    {
        var sb = new StringBuilder();
        foreach (var i in ingredients)
        {
            if (sb.Length > 0) sb.Append(',');
            sb.Append(CultureInfo.InvariantCulture, $"{i.Substance},{i.Doses}");
        }
        return sb.ToString();
    }

    public static IReadOnlyList<Ingredient>? Decode(string text)
    {
        var fields = text.Split(',');
        if (fields.Length < 2 || fields.Length % 2 != 0) return null;
        var parts = new List<Ingredient>(fields.Length / 2);
        for (int i = 0; i < fields.Length; i += 2)
        {
            if (!short.TryParse(fields[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out short s)
                || !short.TryParse(fields[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out short d)) return null;
            parts.Add(new Ingredient(s, d));
        }
        return parts;
    }
}

/// <summary>O que a sonda química mediu: efeito contra o problema (‰), toxicidade (‰) e minutos para colher e preparar uma vez.</summary>
public readonly record struct ChemicalEffect(FailureMode Failure, int EfficacyPm, int ToxicityPm, int Minutes)
{
    public bool Works => Failure == FailureMode.None;
}

/// <summary>Sonda química (ADR-0045: produto escalar), só inteiros. O efeito é a soma das doses por eixo contra os pesos do problema;
/// misturar perde um pouco; o teto é o do problema na época. O mesmo preparado serve muito a um problema e nada a outro.</summary>
public static class ChemistryEvaluator
{
    public static ChemicalEffect Evaluate(IReadOnlyList<Ingredient> ingredients, ChemistryTarget target, ChemistryRules rules,
        IReadOnlyList<SubstanceSpec>? belief = null)
    {
        var substances = belief ?? rules.Substances;
        if (ingredients.Count == 0 || ingredients.Count > rules.MaxIngredients) return new ChemicalEffect(FailureMode.Invalid, 0, 0, 0);
        long effect = 0, toxicity = 0, minutes = 0;
        foreach (var part in ingredients)
        {
            SubstanceSpec? s = null;
            foreach (var candidate in substances) if (candidate.Id == part.Substance) { s = candidate; break; }
            if (s is null || part.Doses < 1 || part.Doses > rules.MaxDoses) return new ChemicalEffect(FailureMode.Invalid, 0, 0, 0);
            for (int a = 0; a < target.WeightsPm.Count; a++) effect += (long)part.Doses * s.PotencyPm[a] * target.WeightsPm[a];
            toxicity += (long)part.Doses * s.ToxicityPm;
            minutes += (long)part.Doses * s.GatherMinutes;
        }

        effect = effect / 1000 * Math.Max(0, 1000 - rules.MixLossPm * (ingredients.Count - 1)) / 1000;
        int efficacy = (int)Math.Clamp(effect, 0, target.MaxEfficacyPm);
        int toxic = (int)Math.Clamp(toxicity, 0, int.MaxValue / 1000);
        var failure = toxic > rules.TolerablePm ? FailureMode.Poisons : efficacy < rules.MinEfficacyPm ? FailureMode.NoEffect : FailureMode.None;
        return new ChemicalEffect(failure, efficacy, toxic, (int)Math.Min(int.MaxValue, minutes));
    }

    /// <summary>Risco de morte (ppm) e saúde perdida (pontos) de um tratamento ou de um mês de uso.</summary>
    public static (int DeathPpm, int HealthLoss) Harm(int toxicityPm, ChemistryRules rules)
    {
        long over = Math.Max(0, toxicityPm - rules.SafeToxicityPm);
        return ((int)Math.Min(1_000_000, over * over / 1000 * rules.PoisonDeathPpm), (int)Math.Min(100, over * rules.HealthLossMilliPerPm / 1000));
    }
}
