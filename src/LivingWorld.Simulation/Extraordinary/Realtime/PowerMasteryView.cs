using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1444: um marco como o jogador o lê: quantas vezes já viveu e quantas são precisas.</summary>
public sealed record PowerMarkView(string Id, string Name, string How, int Count, int Times, bool Done);

/// <summary>#1444: o nível seguinte: quantos pontos e quantos marcos faltam e o que ele muda.</summary>
public sealed record PowerNextLevelView(string Id, string Name, double PointsLeft, int MarksLeft, IReadOnlyList<string> Gains);

/// <summary>#1444: o que a tela mostra de quem tem poder: cada poder que se treina com o seu nível, o que é do corpo inteiro (reserva, formas) e os poderes que agem sozinhos.</summary>
public sealed record PowerStoryView(IReadOnlyList<PowerMasteryView> Powers, IReadOnlyList<string> Body, IReadOnlyList<string> Alone);

/// <summary>#1444: o domínio de um poder como a tela o mostra. Todo número sai do motor: <c>Gains</c> é o que o nível já dá, <c>Training</c> é como subir a partir daqui
/// (com quem ele sabe que ensina), <c>SlipPercent</c> é a chance de o próximo uso escapar. <c>Levels</c> e <c>At</c>: os nomes de todos os níveis, em ordem, e a posição do de agora. <c>Knew</c>: chegou sabendo, sem ter vivido os marcos.</summary>
public sealed record PowerMasteryView(
    string Id, string Power, string Level, string Name, string Text, double Points, double Fraction, bool Knew, double SlipPercent, IReadOnlyList<string> Gains,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerNextLevelView? Next, IReadOnlyList<PowerMarkView> Marks, IReadOnlyList<string> Training,
    IReadOnlyList<string> Levels, int At)
{
    private const int Shown = 3;

    /// <summary>Os poderes de quem o jogador conduz; nulo sem poder.</summary>
    public static PowerStoryView? For(WorldState world, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return null;
        var powers = PowerEffects.Powers(world, carrier).ToList();
        if (powers.Count == 0) return null;
        var runtime = PowerEnergy.Settled(world, carrier);
        var teachers = PowerLessons.Known(world, npc);
        return new PowerStoryView([.. powers.Where(PowerMastery.Teaches).Select(p => Of(world, npc, carrier, runtime, p, teachers))], Body(world, carrier, runtime),
            [.. powers.Where(p => !PowerMastery.Teaches(p)).Select(PowerLessons.NameOf)]);
    }

    private static PowerMasteryView Of(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerRuntime runtime, PowerDescriptor power, List<(Npc Teacher, List<PowerDescriptor> Powers)> teachers)
    {
        bool counts = world.Extraordinary.Mastery is not null;
        var rules = PowerMastery.Shown(world);
        var path = PowerMastery.PathOf(runtime, power.Id);
        // o mundo de antes não conta marcos nem muda nada pelo nível: só o nome, pela prática do corpo
        double points = (counts ? path?.Milli ?? 0 : runtime.MasteryMilli) / 1000.0;
        int at = counts ? PowerMastery.LevelOf(rules, path) : Math.Max(0, rules.Levels.Count(l => points >= l.From) - 1);
        var level = rules.Levels[at];
        bool waits = power.Cast is { CooldownMs: > 0 };

        PowerNextLevelView? next = null;
        if (at + 1 < rules.Levels.Count)
        {
            var to = rules.Levels[at + 1];
            next = new PowerNextLevelView(to.Id, to.Name, Math.Round(Math.Max(0, to.From - points), 1), counts ? Math.Max(0, to.Marks - PowerMastery.MarksOf(rules, path)) : 0,
                [.. Changes(to, counts, waits)]);
        }

        var gains = Changes(level, counts, waits).ToList();

        double slip = PowerMastery.SlipChance(world, carrier, power);
        return new PowerMasteryView(power.Id, PowerLessons.NameOf(power), level.Id, level.Name, counts ? level.Text : "", Math.Round(points, 1), next is null ? 1 : Math.Clamp((points - level.From) / (rules.Levels[at + 1].From - level.From), 0, 1),
            counts && path is not { New: true }, Math.Round(slip * 100, 1), gains, next,
            counts ? [.. rules.Marks.Select(m => (Rule: m, Count: path?.Of(m.Id) ?? 0))
                .Where(m => m.Rule.Id != PowerMarks.Scare || m.Count > 0 || slip > 0) // quem já não perde o controle não tem mais como viver esse marco
                .Select(m => new PowerMarkView(m.Rule.Id, m.Rule.Name, m.Rule.How, Math.Min(m.Count, m.Rule.Times), m.Rule.Times, m.Count >= m.Rule.Times))] : [],
            Ways(world, npc, carrier, power, teachers), [.. rules.Levels.Select(l => l.Name)], at);
    }

    private static IEnumerable<string> Changes(PowerMasteryLevel level, bool counts, bool waits)
    {
        if (!counts) yield break;
        if (level.CostPercent < 100) yield return $"Usar gasta {Number(100 - level.CostPercent)}% menos energia";
        if (level.CooldownPercent < 100 && waits) yield return $"O poder volta {Number(100 - level.CooldownPercent)}% mais cedo";
    }

    /// <summary>O que é do corpo inteiro, qualquer que seja o poder treinado: a reserva, a carga parada e as formas.</summary>
    private static List<string> Body(WorldState world, ExtraordinaryCarrierState carrier, PowerRuntime runtime)
    {
        var lines = new List<string>();
        var energy = PowerEnergy.DescriptorOf(world, carrier);
        double points = runtime.MasteryMilli / 1000.0;
        if (energy is { MasteryScale: > 0 })
            lines.Add($"Reserva cheia: {Number(PowerEnergy.MaxMilli(world, carrier) / 1000.0)} de energia. Treinar qualquer poder a faz crescer, até {Number(energy.Max * (1 + energy.MasteryScale))}");
        if (energy is { ChargePerSecond: > 0, MasteryPerChargeSecond: > 0 }) lines.Add("Carregar a energia parado também a faz crescer");
        foreach (var (_, form) in PowerForms.All(world, carrier))
            if (runtime.LearnedForms?.Contains(form.Id, StringComparer.Ordinal) == true) lines.Add($"Aprendeu a forma {form.Name ?? form.Id}");
        var coming = PowerForms.All(world, carrier).Where(f => !PowerForms.Knows(carrier, f.Form))
            .SelectMany(f => f.Form.Learn.Select(l => (f.Form, Rule: PowerFormTokens.Learn(l)))).Where(l => l.Rule is { IsSuccess: true, Value.Kind: PowerLearnKind.Training } && l.Rule.Value.Level > points)
            .OrderBy(l => l.Rule.Value.Level).ThenBy(l => l.Form.Id, StringComparer.Ordinal).FirstOrDefault();
        if (coming.Form is { } form2) lines.Add($"Com mais {Number(coming.Rule.Value.Level - points)} pontos de treino, em qualquer poder, você aprende a forma {form2.Name ?? form2.Id}");
        return lines;
    }

    /// <summary>Como se sobe daqui neste poder: quanto ensina cada uso, quem ele sabe que ensina e se há gente olhando.</summary>
    private static List<string> Ways(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerDescriptor power, List<(Npc Teacher, List<PowerDescriptor> Powers)> teachers)
    {
        // #220: o motor recusa o uso a quem ainda é pequeno; a tela não manda treinar o que será recusado
        if (PlayerBody.Refusal(world, npc, LivingWorld.Domain.Behavior.ActionType.UsePower) is not null) return ["Ainda é cedo para treinar: o corpo precisa crescer primeiro."];
        var ways = new List<string>();
        double factor = world.Extraordinary.Mastery?.RealFactor ?? 1, each = PowerCasts.PerUse(world, power, carrier);
        int spends = PowerMastery.Costs(world, carrier, power.Id, power.Costs).Sum(c => EnergyCostMechanic.Spend.TryParse(c, out var spent) ? spent.Amount : 0);
        if (each > 0) ways.Add($"Usar {PowerLessons.NameOf(power)}: +{Number(each)} por uso{(factor > 1 ? $", +{Number(each * factor)} para se defender ou acudir alguém" : "")}{(spends > 0 ? $" (gasta {spends} de energia)" : "")}");
        foreach (var (teacher, _) in teachers.Where(t => t.Powers.Exists(p => p.Id == power.Id)).Take(Shown)) ways.Add($"{PossessorLore.NameFor(world, npc, teacher)} sabe mais do que você: chegue perto e peça que ensine");
        if (power.Manifestations.Count > 0) ways.Add(PowerWitness.AnyoneSees(world, npc) ? "Há gente olhando agora: quem vê, lembra" : "Ninguém está olhando agora");
        return ways;
    }

    private static string Number(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');
}
