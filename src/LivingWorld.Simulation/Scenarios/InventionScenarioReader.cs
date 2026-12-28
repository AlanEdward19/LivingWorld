using System.Text.Json.Nodes;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Lê o bloco <c>Invention</c> do cenário, o mesmo para o arquivo e para o pacote (#106). AD-141: ligada por padrão, com as regras do
/// cenário de código (AD-149); <c>{"Enabled": false}</c> desliga (valor nulo). #176: <c>Cargo</c> liga a carga como coisa física (tampa,
/// material, peixe); #179: <c>Haul</c> pede <c>Cargo</c> e liga piso, tração animal, frete e desgaste; #178: <c>Air</c> liga ir pelo ar; #177: <c>Chemistry</c> declara a
/// química da natureza, contra as doenças do cenário; #187: <c>Signals</c> liga a informação à distância; ausentes = como antes.</summary>
internal static class InventionScenarioReader
{
    private static readonly string[] Known = ["Enabled", "Cargo", "Haul", "Air", "Chemistry", "Signals"];

    public static Result<InventionRules?> Read(JsonNode? node, DiseaseRules diseases)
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
        var chemistry = ChemistryScenarioBlock.ReadBlock(node?["Chemistry"], diseases);
        if (!chemistry.IsSuccess) return Result<InventionRules?>.Fail(chemistry.Error!);
        rules = rules with { Chemistry = chemistry.Value };
        var signals = SignalScenarioBlock.ReadBlock(node?["Signals"]);
        if (!signals.IsSuccess) return Result<InventionRules?>.Fail(signals.Error!);
        rules = rules with { Signals = signals.Value };
        return Result<InventionRules?>.Ok(node?["Enabled"]?.GetValue<bool>() == false ? null : rules);
    }

    /// <summary>A mesma leitura para um pacote, que ainda recusa chave que ninguém lê.</summary>
    public static Result<object?> ReadStrict(JsonNode? node, DiseaseRules diseases)
    {
        if (node is not JsonObject block) return Result<object?>.Fail("Invention: precisa ser um objeto");
        if (block.FirstOrDefault(p => !Known.Contains(p.Key)).Key is { } other) return Result<object?>.Fail($"Invention.{other}: campo desconhecido (aceita {string.Join(", ", Known)})");
        if (block.ContainsKey("Enabled") && !(block["Enabled"] is JsonValue v && v.TryGetValue(out bool _))) return Result<object?>.Fail("Invention.Enabled: true ou false");
        var read = Read(block, diseases);
        return read.IsSuccess ? Result<object?>.Ok(null) : Result<object?>.Fail(read.Error!);
    }
}
