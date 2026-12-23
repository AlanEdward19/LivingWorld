using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Periods;

namespace LivingWorld.Simulation.Packs;

/// <summary>O cenário com os pacotes já dentro e o rótulo do que entrou.</summary>
public sealed record PackedScenario(string Json, IReadOnlyList<AppliedPack> Packs);

/// <summary>#106 (ADR-0070): soma os pacotes ao cenário antes de o mundo existir, na ordem do pedido. O resultado é um cenário comum: o motor não sabe
/// que houve pacote. Sem pacote, o texto volta igual, byte a byte. Qualquer erro recusa tudo, citando o pacote e o campo.</summary>
public static class WorldPackMerger
{
    public static Result<PackedScenario> Apply(string scenarioJson, IReadOnlyList<WorldPack> packs, PackBlockRegistry? registry = null)
    {
        if (packs.Count == 0) return Result<PackedScenario>.Ok(new PackedScenario(scenarioJson, []));
        registry ??= PackBlockRegistry.Default;
        if (Selection(packs) is { } wrong) return Result<PackedScenario>.Fail(wrong);

        JsonObject? root = null;
        // o cenário que já não valida sozinho falha com o erro dele, sem culpar pacote
        if (Guard(() =>
            {
                root = JsonNode.Parse(scenarioJson) as JsonObject ?? throw new JsonException("o cenário precisa ser um objeto");
                var extended = HomeLifeLoader.Extend(root); // os catálogos embutidos entram antes: a colisão com um item deles também aparece
                return extended.IsSuccess ? Check(root) : extended.Error;
            }) is { } broken) return Result<PackedScenario>.Fail(broken);

        var merge = new PackMerge(root!);
        foreach (var pack in packs)
        {
            var before = root!.DeepClone().AsObject();
            try { merge.Apply(pack, registry); }
            catch (PackMerge.Refused e) { return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, e.Message)); }
            foreach (var (key, _) in pack.Blocks)
            {
                var block = registry.Find(key)!;
                if (Guard(() => { var valid = block.Validate(root!); return valid.IsSuccess ? null : valid.Error; }) is { } error)
                    return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, merge.Locate(error, key, block.Shape)));
            }

            // o que só aparece com o cenário inteiro (ofício citado que não existe, por exemplo)
            if (Guard(() => Check(root!)) is { } whole) return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, $"o cenário com ele não valida: {whole}"));
            if (PackProbe.HasTooManyFields(pack.Blocks))
                return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, $"blocks: mais de {PackProbe.Budget.MaxFields} campos diferentes; divida em pacotes menores"));
            if (Unread(pack, before, registry) is { } unread)
                return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, $"blocks.{unread}"));
        }

        return Result<PackedScenario>.Ok(new PackedScenario(root!.ToJsonString(), [.. packs.Select(p => new AppliedPack(p.Id, p.Version, p.Name))]));
    }

    /// <summary>As respostas de <see cref="Unread(WorldPack, JsonObject, PackBlockRegistry)"/> já dadas: a prévia do mapa repete a mesma conta a cada passo do menu, e
    /// pedidos ao mesmo tempo esperam uma conta só.</summary>
    private static readonly ConcurrentDictionary<string, Lazy<string?>> Answers = new(StringComparer.Ordinal);

    private static string? Unread(WorldPack pack, JsonObject before, PackBlockRegistry registry)
    {
        string? First()
        {
            var budget = new PackProbe.Budget(pack.Blocks.ToJsonString().Length);
            return pack.Blocks.Select(b => Unread(pack, b.Key, b.Value!, before, registry, budget)).FirstOrDefault(f => f is not null);
        }

        if (registry != PackBlockRegistry.Default) return First();
        // semente, tamanho e pessoas mudam a cada prévia e não mudam que campos existem
        var rules = new JsonObject(before.Where(p => !ScenarioPackBlocks.NotForPacks.ContainsKey(p.Key)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{pack.Blocks.ToJsonString()}\n{string.Join('\n', pack.Replaces)}\n{rules.ToJsonString()}")));
        if (Answers.Count >= 256) Answers.Clear();
        return Answers.GetOrAdd(key, _ => new Lazy<string?>(First)).Value;
    }

    /// <summary>O erro do primeiro campo do bloco que o motor ignora. Cada tentativa refaz a mescla sobre o cenário de antes do pacote, com um valor trocado.</summary>
    private static string? Unread(WorldPack pack, string key, JsonNode value, JsonObject before, PackBlockRegistry registry, PackProbe.Budget budget)
    {
        var block = registry.Find(key)!;
        string? Read(JsonNode? tried)
        {
            string? portrait = null;
            var blocks = pack.Blocks.DeepClone().AsObject();
            blocks[key] = tried?.DeepClone();
            var scenario = before.DeepClone().AsObject();
            Guard(() =>
            {
                try { new PackMerge(scenario).Apply(pack with { Blocks = blocks }, registry); }
                catch (PackMerge.Refused) { return null; }
                if (block.Read(scenario) is { } read) portrait = PackProbe.Portrait(read);
                return null;
            });
            return portrait;
        }

        return Read(value) is null ? null : new PackProbe(Read, budget).FirstUnread(value, key);
    }

    private static string? Selection(IReadOnlyList<WorldPack> packs)
    {
        if (packs.Count > WorldPack.MaxPacksPerWorld) return $"pacotes: no máximo {WorldPack.MaxPacksPerWorld} por mundo";
        var before = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pack in packs)
        {
            foreach (var need in pack.Requires)
                if (!before.Contains(need)) return WorldPack.Error(pack.Id, $"requires: precisa do pacote '{need}' antes dele");
            if (!before.Add(pack.Id)) return WorldPack.Error(pack.Id, "escolhido duas vezes");
        }

        return null;
    }

    private static string? Check(JsonObject root)
    {
        var valid = PeriodDefinitionValidator.Validate(root.ToJsonString());
        return valid.IsSuccess ? null : valid.Error;
    }

    /// <summary>Alguns loaders do cenário lançam em vez de devolver erro (tipo trocado num campo): aqui vira a mesma recusa.</summary>
    private static string? Guard(Func<string?> check)
    {
        try { return check(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException or ArgumentException or NullReferenceException)
        {
            return e is NullReferenceException ? "falta um campo obrigatório" : e.Message;
        }
    }
}
