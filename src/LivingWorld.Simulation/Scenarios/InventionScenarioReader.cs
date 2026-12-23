using System.Text.Json.Nodes;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Lê o bloco <c>Invention</c> do cenário, o mesmo para o arquivo e para o pacote (#106). AD-141: ligada por padrão, com as regras do
/// cenário de código (AD-149); <c>{"Enabled": false}</c> desliga (valor nulo). #176: <c>Cargo</c> liga a carga como coisa física (tampa,
/// material, peixe); ausente = como antes. #183: os outros campos entram por cima do padrão (<see cref="RuleBlock"/>).</summary>
internal static class InventionScenarioReader
{
    public static Result<InventionRules?> Read(JsonNode? node, bool strict = false)
    {
        if (node is not (null or JsonObject)) return Result<InventionRules?>.Fail("Invention: precisa ser um objeto");
        var block = node?.DeepClone().AsObject() ?? [];
        block.Remove("Cargo"); // tem leitor próprio, abaixo
        var declared = RuleBlock.Over(block, "Invention", ScenarioRunner.DefaultInventionRules, strict);
        if (!declared.IsSuccess) return Result<InventionRules?>.Fail(declared.Error!);
        var rules = declared.Value!;
        var cargo = CargoRulesReader.Read(node?["Cargo"]);
        if (!cargo.IsSuccess) return Result<InventionRules?>.Fail(cargo.Error!);
        if (cargo.Value is { } on) rules = on.ApplyTo(rules);
        return Result<InventionRules?>.Ok(rules.Enabled ? rules : null);
    }

    /// <summary>A mesma leitura para um pacote, que ainda recusa chave que ninguém lê.</summary>
    public static Result<object?> ReadStrict(JsonNode? node)
    {
        if (node is not JsonObject block) return Result<object?>.Fail("Invention: precisa ser um objeto");
        var read = Read(block, strict: true);
        return read.IsSuccess ? Result<object?>.Ok(null) : Result<object?>.Fail(read.Error!);
    }
}
