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

/// <summary>#1444: o domínio do poder como a tela o mostra. Todo número sai do motor: <c>Gains</c> é o que o nível já dá, <c>Training</c> é como subir a partir daqui
/// (com quem ele sabe que ensina), <c>SlipPercent</c> é a chance de o próximo uso escapar. <c>Levels</c> e <c>At</c>: os nomes de todos os níveis, em ordem, e a posição do de agora. <c>Knew</c>: chegou sabendo, sem ter vivido os marcos.</summary>
public sealed record PowerMasteryView(
    string Level, string Name, string Text, double Points, double Fraction, bool Knew, double SlipPercent, IReadOnlyList<string> Gains,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerNextLevelView? Next, IReadOnlyList<PowerMarkView> Marks, IReadOnlyList<string> Training,
    IReadOnlyList<string> Levels, int At)
{
    private const int Shown = 3;

    /// <summary>O domínio de quem o jogador conduz; nulo sem poder.</summary>
    public static PowerMasteryView? For(WorldState world, Npc npc) => world.CarrierOf(npc.Id) is { IsManifested: true } carrier ? Of(world, npc, carrier) : null;

    internal static PowerMasteryView? Of(WorldState world, Npc npc, ExtraordinaryCarrierState carrier)
    {
        var powers = PowerEffects.Powers(world, carrier).ToList();
        if (powers.Count == 0) return null;
        bool counts = world.Extraordinary.Mastery is not null;
        var rules = PowerMastery.Shown(world);
        var runtime = PowerEnergy.Settled(world, carrier);
        double points = runtime.MasteryMilli / 1000.0;
        // o mundo de antes não conta marcos nem muda nada pelo nível: só o nome, pelos pontos
        int at = counts ? PowerMastery.LevelOf(rules, runtime) : Math.Max(0, rules.Levels.Count(l => points >= l.From) - 1);
        var level = rules.Levels[at];
        var energy = PowerEnergy.DescriptorOf(world, carrier);
        bool waits = powers.Any(p => p.Cast is { CooldownMs: > 0 } && p.Mode != "Passive");

        PowerNextLevelView? next = null;
        if (at + 1 < rules.Levels.Count)
        {
            var to = rules.Levels[at + 1];
            next = new PowerNextLevelView(to.Id, to.Name, Math.Round(Math.Max(0, to.From - points), 1), counts ? Math.Max(0, to.Marks - PowerMastery.MarksOf(rules, runtime.Path)) : 0,
                [.. Changes(to, counts, waits), .. Reserve(energy, points, to.From)]);
        }

        var gains = Changes(level, counts, waits).ToList();
        if (energy is { MasteryScale: > 0 } && points > 0) gains.Add($"A sua reserva cheia vai a {Number(PowerEnergy.MaxMilli(world, carrier) / 1000.0)} de energia");
        foreach (var (_, form) in PowerForms.All(world, carrier))
            if (runtime.LearnedForms?.Contains(form.Id, StringComparer.Ordinal) == true) gains.Add($"Aprendeu a forma {form.Name ?? form.Id}");

        double slip = powers.Select(p => PowerMastery.SlipChance(world, carrier, p)).DefaultIfEmpty(0).Max();
        return new PowerMasteryView(level.Id, level.Name, level.Text, Math.Round(points, 1), next is null ? 1 : Math.Clamp((points - level.From) / (rules.Levels[at + 1].From - level.From), 0, 1),
            runtime.Path is null or { New: false }, Math.Round(slip * 100, 1), gains, next,
            counts ? [.. rules.Marks.Select(m => (Rule: m, Count: runtime.Path?.Of(m.Id) ?? 0))
                .Where(m => m.Rule.Id != PowerMarks.Scare || m.Count > 0 || slip > 0) // quem já não perde o controle não tem mais como viver esse marco
                .Select(m => new PowerMarkView(m.Rule.Id, m.Rule.Name, m.Rule.How, Math.Min(m.Count, m.Rule.Times), m.Rule.Times, m.Count >= m.Rule.Times))] : [],
            Ways(world, npc, carrier, powers, energy, points), [.. rules.Levels.Select(l => l.Name)], at);
    }

    private static IEnumerable<string> Changes(PowerMasteryLevel level, bool counts, bool waits)
    {
        if (!counts) yield break;
        if (level.CostPercent < 100) yield return $"Cada uso gasta {Number(100 - level.CostPercent)}% menos energia";
        if (level.CooldownPercent < 100 && waits) yield return $"O poder volta {Number(100 - level.CooldownPercent)}% mais cedo";
    }

    private static IEnumerable<string> Reserve(PowerEnergyDescriptor? energy, double points, double at)
    {
        if (energy is { MasteryScale: > 0 } && at > points) yield return $"A reserva cresce até {Number(energy.Max * (1 + energy.MasteryScale * at / 100))} de energia";
    }

    /// <summary>Como se sobe daqui: o que ensina, com quanto; a próxima forma; quem ele sabe que ensina; e se há gente olhando.</summary>
    private static List<string> Ways(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, List<PowerDescriptor> powers, PowerEnergyDescriptor? energy, double points)
    {
        // #220: o motor recusa o uso a quem ainda é pequeno; a tela não manda treinar o que será recusado
        if (PlayerBody.Refusal(world, npc, LivingWorld.Domain.Behavior.ActionType.UsePower) is not null) return ["Ainda é cedo para treinar: o corpo precisa crescer primeiro."];
        var ways = new List<string>();
        double factor = world.Extraordinary.Mastery?.RealFactor ?? 1;
        foreach (var power in powers.Where(PowerMastery.Teaches))
        {
            double each = PowerCasts.PerUse(world, power, carrier);
            if (each <= 0 || ways.Count >= Shown) continue;
            int spends = PowerMastery.Costs(world, carrier, power.Costs).Sum(c => EnergyCostMechanic.Spend.TryParse(c, out var spent) ? spent.Amount : 0);
            ways.Add($"Usar {power.Name ?? Catalog.PowerCatalog.NameOf(power.Id)}: +{Number(each)} por uso{(factor > 1 ? $", +{Number(each * factor)} para se defender ou acudir alguém" : "")} (gasta {spends} de energia)");
        }
        if (energy is { ChargePerSecond: > 0, MasteryPerChargeSecond: > 0 }) ways.Add($"Carregar a energia parado: +{Number(energy.MasteryPerChargeSecond * 60)} por minuto");
        if (ways.Count == 0) return ["Este poder age sozinho: por enquanto não há treino que o mude."];

        var form = PowerForms.All(world, carrier).Where(f => !PowerForms.Knows(carrier, f.Form))
            .SelectMany(f => f.Form.Learn.Select(l => (f.Form, Rule: PowerFormTokens.Learn(l)))).Where(l => l.Rule is { IsSuccess: true, Value.Kind: PowerLearnKind.Training } && l.Rule.Value.Level > points)
            .OrderBy(l => l.Rule.Value.Level).ThenBy(l => l.Form.Id, StringComparer.Ordinal).FirstOrDefault();
        if (form.Form is { } coming) ways.Add($"Com {form.Rule.Value.Level} pontos você aprende a forma {coming.Name ?? coming.Id}");
        foreach (var teacher in PowerLessons.Known(world, npc).Take(Shown)) ways.Add($"{PossessorLore.NameFor(world, npc, teacher)} sabe mais do que você: chegue perto e peça que ensine");
        if (powers.Exists(p => PowerMastery.Teaches(p) && p.Manifestations.Count > 0)) ways.Add(PowerWitness.AnyoneSees(world, npc) ? "Há gente olhando agora: quem vê, lembra" : "Ninguém está olhando agora");
        return ways;
    }

    private static string Number(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');
}
