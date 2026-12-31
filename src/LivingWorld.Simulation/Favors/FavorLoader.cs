using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerRealtimeLoader;

namespace LivingWorld.Simulation.Favors;

/// <summary>#1444: lê <c>scenarios/catalog/favors.json</c>, o mesmo em todo mundo. Estrito: o erro cita o campo.</summary>
internal static class FavorLoader
{
    private const string Root = "Favors";
    private static readonly Lazy<FavorRules> Read = new(() => Parse(HomeLifeLoader.Embedded("favors")?[Root] ?? throw new InvalidOperationException("catálogo favors ausente")));

    internal static FavorRules Default => Read.Value;

    internal static FavorRules Parse(JsonNode node)
    {
        var block = Object(node, Root, "AskHour", "MinCare", "MaxAsked", "QuietDays", "PromiseDays", "RetryDays", "ExcuseDays", "KeepFoodDays", "KeepCoinDays", "WillFloor", "WillCap", "RewardPull", "Weary", "FightShare", "HaggleCap", "DoChance", "DoDuty", "SightCells", "LieShare", "LieSeen", "RewardShare", "HaggleFactor", "BrokenGrudge", "BrokenInfamy", "Kinds");
        double care = Number(block, Root, "MinCare", 0, 0, 100);
        if (block["Kinds"] is not JsonArray { Count: > 0 } list) throw new FieldError($"{Root}.Kinds: deve ser uma lista não vazia");
        var kinds = new List<FavorKindRule>();
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"{Root}.Kinds[{i}]";
            var one = Object(list[i], at, "Id", "Name", "Text", "Act", "Days", "Line", "Relief", "MinCare", "CanClaim", "Pays", "Low");
            string id = Need(one, at, "Id");
            if (!FavorKinds.All.Contains(id, StringComparer.Ordinal) || kinds.Exists(k => k.Id == id)) throw new FieldError($"{at}.Id: use uma vez cada um de {string.Join(", ", FavorKinds.All)}");
            kinds.Add(new FavorKindRule(id, Need(one, at, "Name"), Need(one, at, "Text"), one["Act"]?.GetValue<string>() ?? "", (int)Number(one, at, "Days", 1, 1, 365),
                Number(one, at, "Line", 0, 0, 1000), Number(one, at, "Relief", 0, 0, 365), Number(one, at, "MinCare", care, 0, 100), one["CanClaim"]?.GetValue<bool>() ?? false, one["Pays"]?.GetValue<bool>() ?? false, (int)Number(one, at, "Low", 0, 0, 100)));
        }
        return new FavorRules(kinds, (int)Number(block, Root, "AskHour", 9, 0, 23), (int)Number(block, Root, "MaxAsked", 1, 1, 100), (int)Number(block, Root, "QuietDays", 0, 0, 3650),
            (int)Number(block, Root, "PromiseDays", 1, 1, 365), Number(block, Root, "LieShare", 0, 0, 1), Number(block, Root, "LieSeen", 0, 0, 1), Number(block, Root, "RewardShare", 0, 0, 1),
            Number(block, Root, "HaggleFactor", 1, 1, 100), (int)Number(block, Root, "BrokenGrudge", 0, 0, 100), (int)Number(block, Root, "BrokenInfamy", 0, 0, 100))
        {
            RetryDays = (int)Number(block, Root, "RetryDays", 0, 0, 3650),
            ExcuseDays = (int)Number(block, Root, "ExcuseDays", 0, 0, 365),
            KeepFoodDays = (int)Number(block, Root, "KeepFoodDays", 0, 0, 3650),
            KeepCoinDays = (int)Number(block, Root, "KeepCoinDays", 0, 0, 3650),
            WillFloor = Number(block, Root, "WillFloor", 0, 0, 1),
            WillCap = Number(block, Root, "WillCap", 1, 0, 1),
            RewardPull = Number(block, Root, "RewardPull", 0, 0, 1),
            Weary = Number(block, Root, "Weary", 0, 0, 1),
            FightShare = Number(block, Root, "FightShare", 0, 0, 1),
            HaggleCap = Number(block, Root, "HaggleCap", 0, 0, 1),
            DoChance = Number(block, Root, "DoChance", 1, 0, 1),
            DoDuty = Number(block, Root, "DoDuty", 0, 0, 1),
            SightCells = (int)Number(block, Root, "SightCells", 0, 0, 1000),
        };
    }

    private static string Need(JsonObject block, string at, string field) => Text(block, at, field) ?? throw new FieldError($"{at}.{field}: campo obrigatório ausente");
}
