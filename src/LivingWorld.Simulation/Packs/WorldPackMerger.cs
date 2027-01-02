using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography.Map;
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
    public static Result<PackedScenario> Apply(string scenarioJson, IReadOnlyList<WorldPack> packs, PackBlockRegistry? registry = null, CancellationToken cancel = default,
        Action<string, Exception>? report = null) =>
        Apply(scenarioJson, packs, registry, trustScenario: true, cancel, report);

    /// <summary><paramref name="trustScenario"/> falso prova também os campos que o cenário já escreve, em vez de os aceitar por isso, e sem teto: é como os testes conferem os do jogo.
    /// <paramref name="report"/> recebe a exceção de um loader (com o que ele fazia): para o jogador é uma recusa, para quem mantém o jogo pode ser defeito nosso.</summary>
    internal static Result<PackedScenario> Apply(string scenarioJson, IReadOnlyList<WorldPack> packs, PackBlockRegistry? registry, bool trustScenario, CancellationToken cancel,
        Action<string, Exception>? report = null)
    {
        if (packs.Count == 0) return Result<PackedScenario>.Ok(new PackedScenario(scenarioJson, []));
        registry ??= PackBlockRegistry.Default;
        if (Selection(packs) is { } wrong) return Result<PackedScenario>.Fail(wrong);

        JsonObject? root = null;
        WorldMap? ground = null;
        // o cenário que já não valida sozinho falha com o erro dele, sem culpar pacote
        if (Guard(() =>
            {
                root = JsonNode.Parse(scenarioJson) as JsonObject ?? throw new JsonException("o cenário precisa ser um objeto");
                var extended = HomeLifeLoader.Extend(root); // os catálogos embutidos entram antes: a colisão com um item deles também aparece
                return extended.IsSuccess ? Check(root, ref ground) : extended.Error;
            }, "cenário sem pacote", report) is { } broken) return Result<PackedScenario>.Fail(WorldPack.Line(broken));

        var merge = new PackMerge(root!);
        var budget = new PackProbe.Budget(trustScenario ? PackProbe.Budget.MaxWork : long.MaxValue); // um só para o pedido inteiro
        foreach (var pack in packs)
        {
            var before = root!.DeepClone().AsObject();
            try { merge.Apply(pack, registry); }
            catch (PackMerge.Refused e) { return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, e.Message)); }
            var mapless = root!.DeepClone().AsObject(); // o que a conferência dos blocos lê (IPackBlock.ReadsMap); o cenário inteiro é conferido uma vez por pacote, abaixo
            foreach (var drawn in Map) mapless.Remove(drawn);
            WithoutDrawings(mapless, before, pack);
            long whole = root.ToJsonString().Length, length = mapless.ToJsonString().Length;
            if (!budget.Spend(whole)) return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, PackProbe.Budget.Over));
            foreach (var (key, _) in pack.Blocks)
            {
                cancel.ThrowIfCancellationRequested();
                var block = registry.Find(key)!;
                if (!budget.Spend(block.ReadsMap ? whole : length)) return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, PackProbe.Budget.Over)); // cada validador relê o cenário somado
                if (Guard(() => { var valid = block.Validate(block.ReadsMap ? root : mapless); return valid.IsSuccess ? null : valid.Error; }, $"bloco {key} do pacote {pack.Id}", report) is { } error)
                    return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, merge.Locate(error, key, block.Shape)));
            }

            // o que só aparece com o cenário inteiro (ofício citado que não existe, por exemplo)
            if (GroundIds.Any(pack.Blocks.ContainsKey)) ground = null;
            if (Guard(() => Check(root!, ref ground), $"cenário com o pacote {pack.Id}", report) is { } invalid) return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, $"o cenário com ele não valida: {invalid}"));
            if (PackProbe.HasTooManyFields(pack.Blocks))
                return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, $"blocks: mais de {PackProbe.Budget.MaxFields} campos diferentes; divida em pacotes menores"));
            string? Fields(PackProbe.Budget left) =>
                pack.Blocks.Select(b => Unread(pack, b.Key, b.Value!, before, registry.Find(b.Key)!.ReadsMap ? root : mapless, registry, left, trustScenario, cancel, report)).FirstOrDefault(f => f is not null);
            bool shared = trustScenario && registry == PackBlockRegistry.Default;
            if ((shared ? Unread(pack, Fields, before, budget, cancel) : Fields(budget)) is { } unread)
                return Result<PackedScenario>.Fail(WorldPack.Error(pack.Id, unread == PackProbe.Budget.Over ? unread : $"blocks.{unread}"));
        }

        return Result<PackedScenario>.Ok(new PackedScenario(root!.ToJsonString(), [.. packs.Select(p => new AppliedPack(p.Id, p.Version, p.Name))]));
    }

    /// <summary>O mapa desenhado: o chão, os prédios e as famílias postos à mão (#1369). Só valem com a cidade inteira, que a conferência do cenário somado já lê.</summary>
    private static readonly string[] Map = ["Cells", "Buildings", "AuthoredHouseholds"];
    private static readonly string[] GroundIds = ["TerrainIds", "BiomeIds", "ResourceIds", "CostWeights"]; // o que um pacote escreve e o leitor do mapa lê
    private static readonly string[] Shown = ["films", "fields", "highways", "stones", "plots", "houseStyles", "districts"];

    /// <summary>#812: só a soma, sem conferir nada: é o que o cartão do menu mostra de um período com pacotes. Nulo se algo não se soma. O mundo sai sempre de <see cref="Apply(string, IReadOnlyList{WorldPack}, PackBlockRegistry?, CancellationToken, Action{string, Exception}?)"/>.</summary>
    internal static string? Sum(string scenarioJson, IReadOnlyList<WorldPack> packs)
    {
        try
        {
            if (Selection(packs) is not null || JsonNode.Parse(scenarioJson) is not JsonObject root || !HomeLifeLoader.Extend(root).IsSuccess) return null;
            var merge = new PackMerge(root);
            foreach (var pack in packs) merge.Apply(pack, PackBlockRegistry.Default);
            return root.ToJsonString();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>A conferência de um pacote já feita: o erro (ou nulo), o que ela gastou e o que tinha para gastar.</summary>
    internal sealed record Answer(string? Error, long Spent, long Given);

    /// <summary>As conferências já feitas: a prévia do mapa repete a mesma a cada passo do menu, e pedidos ao mesmo tempo esperam uma só. A resposta é sempre a que a conta
    /// refeita daria: o gasto guardado também sai do que o pedido tem.</summary>
    private static readonly ConcurrentDictionary<string, Lazy<Answer>> Answers = new(StringComparer.Ordinal);

    private static readonly string[] Seeded = ["CareerStart", "Owners"]; // #1504: quem começa em que emprego e de quem é o lugar: nenhum pacote os escreve, e o cenário inteiro já os confere

    /// <summary>#1504: das listas por tipo de prédio (mobília, planta), só as que este pacote traz: numa cidade grande as outras são a maior parte da conta, e já foram conferidas.</summary>
    private static void Keep(JsonNode? now, JsonNode? before, JsonNode? brought)
    {
        if (now is not JsonObject all || before is not JsonObject old) return;
        foreach (var (kind, _) in old)
            if (brought?[kind] is null) all.Remove(kind);
    }

    /// <summary>#1369: a conferência campo a campo não relê o que já estava desenhado no cenário: as partes de <c>shape</c> dos móveis (fica só a primeira de cada um), as plantações, as rodovias e os filmes. Tudo isso é conferido uma vez, no cenário somado; o que o pacote traz fica como veio.</summary>
    private static void WithoutDrawings(JsonObject scenario, JsonObject before, WorldPack pack)
    {
        var brought = pack.Blocks[Presentation.PresentationLoader.Block];
        foreach (var read in new[] { scenario, before }) // #1504: o que este pacote não desenha sai também de onde ele escreve
            if (read[Presentation.PresentationLoader.Block] is JsonObject shown)
                foreach (var drawn in Shown)
                    if (brought?[drawn] is null) shown.Remove(drawn);
        if (scenario["Settlements"] is JsonArray towns) foreach (var town in towns.OfType<JsonObject>()) town.Remove("Streets"); // #1504: quem lê a rua lê o mapa inteiro
        foreach (var seeded in Seeded) scenario.Remove(seeded);
        if (!pack.Blocks.ContainsKey("FurnishingSwaps")) // quem troca móvel precisa dos que já estavam na casa
        {
            Keep(scenario["Furnishings"], before["Furnishings"], pack.Blocks["Furnishings"]);
            Keep(scenario["Rooms"]?["plans"], before["Rooms"]?["plans"], pack.Blocks["Rooms"]?["plans"]);
        }
        if (before["Objects"] is not JsonArray known || scenario["Objects"] is not JsonArray objects) return;
        var ids = known.OfType<JsonObject>().Select(o => o["id"]?.ToString()).ToHashSet(StringComparer.Ordinal);
        foreach (var item in objects.OfType<JsonObject>()) // o que não é ficha de móvel quem recusa é o leitor
            if (item["shape"] is JsonArray { Count: > 1 } shape && ids.Contains(item["id"]?.ToString()))
                for (int i = shape.Count - 1; i > 0; i--) shape.RemoveAt(i);
    }

    /// <param name="kept">Onde guardar; sem dizer, a guarda de todos, que se esvazia ao encher. Quem confere o que fica guardado traz a sua.</param>
    internal static string? Unread(WorldPack pack, Func<PackProbe.Budget, string?> check, JsonObject before, PackProbe.Budget budget, CancellationToken cancel,
        ConcurrentDictionary<string, Lazy<Answer>>? kept = null)
    {
        kept ??= Answers;
        // semente, tamanho e pessoas mudam a cada prévia e não mudam que campos existem
        var rules = new JsonObject(before.Where(p => !ScenarioPackBlocks.NotForPacks.ContainsKey(p.Key)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{pack.Blocks.ToJsonString()}\n{string.Join('\n', pack.Replaces)}\n{rules.ToJsonString()}")));
        while (true)
        {
            if (kept.Count >= 256 && !kept.ContainsKey(key)) kept.Clear(); // a pergunta já guardada não esvazia a guarda
            var waiting = kept.GetOrAdd(key, _ => new(() =>
            {
                var own = new PackProbe.Budget(budget.Left);
                var error = check(own);
                return new Answer(error, budget.Left - own.Left, budget.Left);
            }));
            try
            {
                var answer = waiting.Value;
                if (answer.Error != PackProbe.Budget.Over || answer.Given >= budget.Left) return budget.Spend(answer.Spent) ? answer.Error : PackProbe.Budget.Over;
                kept.TryRemove(KeyValuePair.Create(key, waiting)); // parou no teto com menos do que este pedido tem: refaz
            }
            catch (Exception e)
            {
                kept.TryRemove(KeyValuePair.Create(key, waiting)); // o Lazy guardaria a exceção para todo pedido seguinte
                if (e is not OperationCanceledException) throw;
                cancel.ThrowIfCancellationRequested(); // quem fazia a conta desistiu: quem só esperava refaz
            }
        }
    }

    /// <summary>O erro do primeiro campo do bloco que o motor ignora. Cada tentativa refaz a mescla deste bloco sobre o que o cenário tinha dele antes do pacote.</summary>
    private static string? Unread(WorldPack pack, string key, JsonNode value, JsonObject before, JsonObject merged, PackBlockRegistry registry, PackProbe.Budget budget,
        bool trustScenario, CancellationToken cancel, Action<string, Exception>? report)
    {
        var block = registry.Find(key)!;
        var old = pack.Replaces.Contains(key) ? null : before[key]; // trocado por inteiro, o de antes não entra na conta
        // #1504: primeiro só com o que o pacote cita do bloco; quem passa assim passou. Só o que não passar é conferido com tudo.
        if (block.ReadsItself && old is not null && Cited(old, value) is { } light && Probe(light, null, out bool read) is var found && (found == PackProbe.Budget.Over || (read && found is null))) return found;
        return Probe(old, report, out _);

        string? Probe(JsonNode? old, Action<string, Exception>? report, out bool accepted)
        {
            bool any = false;
            long own = value.ToJsonString().Length + (old?.ToJsonString().Length ?? 0);
            var tries = new JsonObject();
            var only = pack with { Blocks = tries, Replaces = [.. pack.Replaces.Where(r => r == key || r.StartsWith(key + ".", StringComparison.Ordinal) || r.StartsWith(key + "/", StringComparison.Ordinal))] };
            var scenario = block.ReadsItself ? [] : merged.DeepClone().AsObject();
            scenario.Remove(key);
            bool asWritten = true; // a primeira leitura é a do bloco que acabou de validar: se ela lança, o defeito é nosso e a conferência de campos não acontece
            string? Read(JsonNode tried)
            {
                var first = asWritten ? report : null;
                asWritten = false;
                cancel.ThrowIfCancellationRequested();
                if (!ReferenceEquals(tries[key], tried)) tries[key] = tried.Parent is null ? tried : tried.DeepClone();
                scenario.Remove(key);
                if (before.ContainsKey(key)) scenario[key] = old?.DeepClone();
                string? portrait = null;
                Guard(() =>
                {
                    try { new PackMerge(scenario).Apply(only, registry); }
                    catch (PackMerge.Refused) { return null; }
                    if (block.Read(scenario) is { } seen) portrait = PackProbe.Portrait(seen);
                    return null;
                }, $"campos do bloco {key} do pacote {pack.Id} ficaram sem conferir", first);
                any |= portrait is not null;
                return portrait;
            }

            // o bloco sozinho é copiado, escrito e relido a cada tentativa: são três passadas nele; no cenário inteiro, a releitura do resto é que pesa
            long cost = block.ReadsItself ? 3 * own : scenario.ToJsonString().Length + own;
            string? unread = new PackProbe(Read, cost, budget).FirstUnread(value, key, trustScenario ? before[key] : null);
            accepted = any;
            return unread;
        }
    }

    /// <summary>O bloco que já estava no cenário, só com os itens de lista que o pacote cita pelo <c>Id</c> ou <c>Type</c> (e os que esses citam). Nulo se nada sai.</summary>
    private static JsonNode? Cited(JsonNode old, JsonNode value)
    {
        var all = new List<(JsonArray List, JsonNode Item, string Mark, string Text)>();
        void Find(JsonNode? node)
        {
            if (node is JsonObject o) foreach (var (_, child) in o) Find(child);
            else if (node is JsonArray list)
                foreach (var item in list)
                    if (item is JsonObject named && (named["Id"] ?? named["Type"]) is { } id) all.Add((list, item, id.ToJsonString(), item.ToJsonString()));
        }
        var light = old.DeepClone();
        Find(light);
        var texts = new Queue<string>([value.ToJsonString()]);
        while (texts.TryDequeue(out string? text))
            for (int i = all.Count - 1; i >= 0; i--)
                if (text.Contains(all[i].Mark, StringComparison.Ordinal))
                {
                    texts.Enqueue(all[i].Text);
                    all.RemoveAt(i);
                }
        foreach (var (list, item, _, _) in all) list.Remove(item);
        return all.Count > 0 ? light : null;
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

    /// <param name="ground">O chão já lido, para não o refazer a cada pacote; sai nulo de um cenário em que o pacote pode mudar o mapa.</param>
    private static string? Check(JsonObject root, ref WorldMap? ground)
    {
        var valid = PeriodDefinitionValidator.Validate(root.ToJsonString(), null, ground);
        ground = valid.IsSuccess && root["Cells"] is not null ? valid.Value!.Map : null; // sem chão desenhado, o relevo sai do clima, que um pacote muda
        return valid.IsSuccess ? null : valid.Error;
    }

    /// <summary>Alguns loaders do cenário lançam em vez de devolver erro (tipo trocado num campo): aqui vira a mesma recusa.</summary>
    private static string? Guard(Func<string?> check, string doing, Action<string, Exception>? report)
    {
        try { return check(); }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException)) // chave que não existe, divisão por zero: dado ruim nunca é erro do servidor
        {
            report?.Invoke(doing, e);
            return e is NullReferenceException ? "falta um campo obrigatório" : e.Message;
        }
    }
}
