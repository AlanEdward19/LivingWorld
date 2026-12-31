using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#96: o nome de tela dos ofícios e habilidades que o período não traz. Ordem: o que a LLM propôs e o motor aceitou; o que o autor do
/// mundo escreveu; o composto aqui a partir da prática ("Ferreiro-lavrador", "Artesanato e agricultura"), sempre igual para o mesmo mundo.
/// Nada daqui volta ao motor.</summary>
public static class TradeNames
{
    /// <summary>Os nomes juntados e de que estado saíram: mudou o período, o livro ou um rótulo, junta de novo.</summary>
    public sealed record Merged(PresentationNames Names, PresentationNames Period, TradeBook? Book, int Trades, object? Labels)
    {
        public bool IsFor(PresentationNames period, WorldState world) => ReferenceEquals(Period, period) && ReferenceEquals(Book, world.TradeBook)
            && Trades == (world.TradeBook?.Trades.Count ?? 0) && ReferenceEquals(Labels, world.NameLabels);
    }

    public static Merged Merge(PresentationNames period, WorldState world)
    {
        var trades = new Dictionary<int, string>(period.Professions);
        var female = new Dictionary<int, string>(period.ProfessionsFemale ?? new Dictionary<int, string>());
        var skills = new Dictionary<int, string>(period.Skills ?? new Dictionary<int, string>());
        foreach (var (key, label) in world.NameLabels ?? new Dictionary<string, NameLabel>())
        {
            if (IdIn(key, NameLabel.AuthoredKey("trade:")) is { } trade) { trades[trade] = label.Text; SetFemale(female, trade, label); }
            else if (IdIn(key, NameLabel.AuthoredKey("skill:")) is { } skill) skills[skill] = label.Text;
        }

        var authored = new PresentationNames(trades, period.BuildingTypes, period.LocationTypes, period.Resources, skills, female, period.Cultures);
        EmergentTrade[] born = [.. world.TradeBook?.Trades ?? []]; // cópia: há rota que lê fora da trava do laço
        foreach (var trade in born)
        {
            if (Label(world, trade) is { } label)
            {
                trades[trade.ProfessionId] = label.Text;
                SetFemale(female, trade.ProfessionId, label);
                skills[trade.SkillId] = $"Ofício de {Lower(label.Text)}"; // quem deu nome ao ofício deu à habilidade
                continue;
            }
            if (Composed(world, authored, trade) is not { } made) continue;
            trades[trade.ProfessionId] = Unique(made.Trade, trades);
            female[trade.ProfessionId] = Unique(made.Female, female);
            skills[trade.SkillId] = Unique(made.Skill, skills);
        }
        return new(authored, period, world.TradeBook, born.Length, world.NameLabels);
    }

    /// <summary>O texto aceito da primeira cultura que o tem, na ordem em que lhe deram nome.</summary>
    private static NameLabel? Label(WorldState world, EmergentTrade trade)
    {
        if (world.NameLabels is not { } labels) return null;
        string entity = TradeEmergenceSystem.EntityOf(trade);
        foreach (var name in (Denomination[])[.. world.Denominations?.Items ?? []])
            if (name.Entity == entity && labels.TryGetValue(name.LabelKey, out var label)) return label;
        return null;
    }

    /// <summary>O nome feito da prática; nulo quando o período não dá nome ao ofício de onde ele veio.</summary>
    private static (string Trade, string Female, string Skill)? Composed(WorldState world, PresentationNames names, EmergentTrade trade)
    {
        if (trade.Activity == TradeActivity.SiteWork) return ("Construtor", "Construtora", "Construção");
        if (trade.Activity == TradeActivity.Fishing) return ("Pescador", "Pescadora", "Pesca");
        if (trade.Activity == TradeActivity.Hunting) return ("Caçador", "Caçadora", "Caça");
        if (trade.FromProfessionId is not { } from || names.Profession(from) is not { } name) return null;
        var skillOf = world.TradesOf(ScenarioRunner.DefaultSkillsRules).SkillByProfession; // #208: quem trata possessão também dá nome
        int own = skillOf.TryGetValue(from, out var ownSkill) ? ownSkill.Id : -1;
        string male = name, female = names.Profession(from, LivingWorld.Domain.Population.Sex.Female)!;
        var parts = new List<string>();
        if (names.Skill(own) is { } ownName) parts.Add(ownName);
        foreach (int skill in trade.Skills)
        {
            if (skill == own) continue;
            int other = skillOf.Where(p => p.Value.Id == skill && world.TradeBook!.Find(p.Key) is null).Select(p => p.Key).DefaultIfEmpty(-1).Min();
            string? skillName = names.Skill(skill);
            if (names.Profession(other) is { } otherName)
            {
                male += "-" + Lower(otherName);
                female += "-" + Lower(names.Profession(other, LivingWorld.Domain.Population.Sex.Female)!);
            }
            else if (skillName is not null) (male, female) = ($"{male} de {Lower(skillName)}", $"{female} de {Lower(skillName)}");
            if (skillName is not null) parts.Add(parts.Count == 0 ? skillName : Lower(skillName));
        }
        return (male, female, parts.Count == trade.Skills.Count ? string.Join(" e ", parts) : $"Ofício de {Lower(male)}");
    }

    private static string Unique(string name, Dictionary<int, string> taken)
    {
        string text = name;
        for (int n = 2; taken.ContainsValue(text); n++) text = $"{name} ({n})";
        return text;
    }

    private static void SetFemale(Dictionary<int, string> female, int id, NameLabel label) => female[id] = label.Female ?? TradeText.FeminineName(label.Text);

    private static int? IdIn(string key, string prefix) =>
        key.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(key.AsSpan(prefix.Length), out int id) ? id : null;

    private static string Lower(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];
}
