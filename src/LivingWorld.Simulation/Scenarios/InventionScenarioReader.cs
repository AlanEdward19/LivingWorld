using System.Text.Json.Nodes;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Lê o bloco <c>Invention</c> do cenário, o mesmo para o arquivo e para o pacote (#106). AD-141: ligada por padrão, com as regras do
/// cenário de código (AD-149); <c>{"Enabled": false}</c> desliga (valor nulo). #176: <c>Cargo</c> liga a carga como coisa física (tampa,
/// material, peixe); ausente = como antes. #179: <c>Haul</c> pede
/// <c>Cargo</c> e liga piso, tração animal, frete e desgaste. #178: <c>Air</c> liga ir pelo ar.</summary>
internal static class InventionScenarioReader
{
    private static readonly string[] Known = ["Enabled", "Cargo", "Haul", "Air"];

    public static Result<InventionRules?> Read(JsonNode? node)
    {
        var rules = ScenarioRunner.DefaultInventionRules;
        var cargo = CargoRulesReader.Read(node?["Cargo"]);
        if (!cargo.IsSuccess) return Result<InventionRules?>.Fail(cargo.Error!);
        var haul = HaulRulesReader.Read(node?["Haul"], cargo.Value is not null);
        if (!haul.IsSuccess) return Result<InventionRules?>.Fail(haul.Error!);
        if (cargo.Value is { } on) rules = on.ApplyTo(rules) with { Haul = haul.Value };
        var air = AirRulesReader.Read(node?["Air"], ScenarioRunner.DefaultInventionRules);
        if (!air.IsSuccess) return Result<InventionRules?>.Fail(air.Error!);
        if (air.Value is { } aloft) rules = rules with { Air = aloft };
        return Result<InventionRules?>.Ok(node?["Enabled"]?.GetValue<bool>() == false ? null : rules);
    }

    /// <summary>A mesma leitura para um pacote, que ainda recusa chave que ninguém lê.</summary>
    public static Result<object?> ReadStrict(JsonNode? node)
    {
        if (node is not JsonObject block) return Result<object?>.Fail("Invention: precisa ser um objeto");
        if (block.FirstOrDefault(p => !Known.Contains(p.Key)).Key is { } other) return Result<object?>.Fail($"Invention.{other}: campo desconhecido (aceita {string.Join(", ", Known)})");
        if (block.ContainsKey("Enabled") && !(block["Enabled"] is JsonValue v && v.TryGetValue(out bool _))) return Result<object?>.Fail("Invention.Enabled: true ou false");
        var read = Read(block);
        return read.IsSuccess ? Result<object?>.Ok(null) : Result<object?>.Fail(read.Error!);
    }
}
