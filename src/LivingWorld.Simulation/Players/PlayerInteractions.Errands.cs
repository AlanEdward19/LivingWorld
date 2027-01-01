using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// Parte de PlayerInteractions: as idas fora do mapa que o jogador ordena de dentro de casa (#298): "Ir ao mercado" (com a lista) e "Ir ao posto de saúde". O corpo sai pelo MESMO caminho
// do NPC (Groceries.PlayerGo, Illness.PlayerDoctor): as mesmas guardas (o lugar aberto na chegada, a taxa paga, o turno), a compra no balcão, o atestado no posto.
public static partial class PlayerInteractions
{
    public const string ErrandsKind = "errands";
    public const string MarketVerb = "market";
    public const string DoctorVerb = "doctor";
    public const string HelpVerb = "help";
    public const string CravingVerb = "craving";
    public const string StorePrefix = "store:"; // #349: "store:<tipo do lugar>": a feira, a outra loja do bairro
    public const string EatOutPrefix = "eatout:"; // #349: "eatout:<tipo do lugar>": comer fora

    private static void ErrandOffers(WorldState world, Npc npc, CellCoord at, BuildingId? inside, Household? household, List<InteractionOffer> offers)
    {
        if (household is null || inside is null || household.Dwelling != inside) return;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        var uses = new List<OfferUse>();
        List<InteractionResource>? shelf = null;
        if (Objects.Groceries.RulesOf(world)?.Groceries is not null)
        {
            long list = Objects.Groceries.ListUnits(world, npc, nowMs);
            string rain = Objects.Groceries.CanWaitRain(world, npc, nowMs) ? "chove; a comida dá para esperar" : ""; // #362: a mesma regra do NPC; o jogador ainda pode ir
            string label = (list > 0, rain.Length > 0) switch
            {
                (true, true) => $"Ir ao mercado (lista: {list}; {rain})",
                (true, false) => $"Ir ao mercado (lista: {list})",
                (false, true) => $"Ir ao mercado ({rain})",
                _ => "Ir ao mercado",
            };
            uses.Add(new OfferUse(MarketVerb, label, 0, null, false, list));
            if (Objects.Groceries.Shelf(world) is { } stock) shelf = [stock]; // #298 (cliente): o que o mercado tem e a que preço, para a lista do jogador
            if (Objects.Groceries.CravingOffer(world, npc, nowMs) is { } want) // #420: o desejo da gestante sem nada dele em casa: a mesma ida do NPC, oferecida ao jogador
                uses.Add(new OfferUse(CravingVerb, want.Her.Id == npc.Id ? $"Comprar {want.Kind.Name} (desejo)" : $"Comprar {want.Kind.Name} para {want.Her.GivenName} (desejo)", 0, null, false));
        }

        foreach (var (type, name, price, min, car, list) in Objects.Groceries.StoreOffers(world, npc, nowMs)) // #349: a outra loja e a feira, abertas na chegada
            uses.Add(new OfferUse($"{StorePrefix}{type}", $"Comprar · {name} ({price} a unidade, {min} min {(car ? "de carro" : "a pé")}, lista: {list})", 0, null, false, list));
        foreach (var (type, name, price, min, car) in Objects.MealsOut.Offers(world, npc, nowMs))
            uses.Add(new OfferUse($"{EatOutPrefix}{type}", $"Comer fora · {name} ({Objects.MealsOut.CostText(world, npc, price, nowMs)}, {min} min {(car ? "de carro" : "a pé")})", 0, null, false));
        if (Objects.Illness.DoctorOf(world) is { } doctor) uses.Add(new OfferUse(DoctorVerb, $"Ir ao {doctor.Name} (consulta: {doctor.Fee})", 0, null, false));
        if (Objects.Shortfall.CanAsk(world, npc, nowMs)) uses.Add(new OfferUse(HelpVerb, "Pedir ajuda (ligar para a família ou um vizinho)", 0, null, false)); // #360: a mesma regra do NPC no aperto
        if (uses.Count > 0) offers.Add(Offer(ErrandsKind, household.Id.Value, "Sair", uses.Select(u => u.Id).ToList(), at, shelf) with { Uses = uses });
    }

    /// <summary>A ordem: <c>market</c> (a quantidade, se dada, é a lista do jogador; sem ela, a lista da casa) ou <c>doctor</c>. A recusa vem com o motivo (409).</summary>
    private static Result<InteractionResult> ErrandInteract(WorldState world, TickContext ctx, Npc npc, long id, string verb, long? quantity)
    {
        if (Offers(world, npc).FirstOrDefault(o => o.Kind == ErrandsKind && o.Id == id && o.Verbs.Contains(verb)) is null)
            return Fail($"{PlayerCommands.Conflict} interact: {ErrandsKind} {verb} indisponível agora (só de dentro de casa)");
        if (quantity is <= 0) return Fail("interact: quantidade deve ser > 0");
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (verb == HelpVerb) // #360: o pedido de ajuda é um telefonema: o corpo fica em casa
        {
            string? no = Objects.Shortfall.PlayerAsk(world, ctx, npc, nowMs, out bool waiting);
            if (no is not null) return Fail($"{PlayerCommands.Conflict} ajuda: {no}");
            return Result<InteractionResult>.Ok(new InteractionResult(ErrandsKind, id, verb, 0, 0, waiting ? "waiting" : "lent", waiting ? "Pediu ajuda; espera a resposta" : "Conseguiu ajuda"));
        }

        if (PlaceOf(verb, StorePrefix) is { } store)
            return Objects.Groceries.PlayerGo(world, ctx, npc, quantity ?? 0, nowMs, store) is { } closed ? Fail($"{PlayerCommands.Conflict} compras: {closed}")
                : Result<InteractionResult>.Ok(new InteractionResult(ErrandsKind, id, verb, quantity ?? 0, 0, "going", "Saiu para as compras"));
        if (PlaceOf(verb, EatOutPrefix) is { } eatery)
            return Objects.MealsOut.PlayerGo(world, ctx, npc, eatery, nowMs) is { } shut ? Fail($"{PlayerCommands.Conflict} fora: {shut}")
                : Result<InteractionResult>.Ok(new InteractionResult(ErrandsKind, id, verb, 0, 0, "going", "Saiu para comer fora"));
        bool market = verb is MarketVerb or CravingVerb;
        string? refused = verb switch
        {
            MarketVerb => Objects.Groceries.PlayerGo(world, ctx, npc, quantity ?? 0, nowMs),
            CravingVerb => Objects.Groceries.PlayerCraving(world, ctx, npc, nowMs), // #420
            _ => Objects.Illness.PlayerDoctor(world, ctx, npc, nowMs),
        };
        if (refused is not null) return Fail($"{PlayerCommands.Conflict} {(market ? "mercado" : "posto")}: {refused}");
        return Result<InteractionResult>.Ok(new InteractionResult(ErrandsKind, id, verb, quantity ?? 0, 0, "going", market ? "Saiu para o mercado" : "Saiu para o posto de saúde"));
    }

    private static int? PlaceOf(string verb, string prefix) =>
        verb.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(verb.AsSpan(prefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int type) ? type : null;

    public const string LoanKind = "loan";
    public const string LendVerb = "lend";
    public const string RefuseVerb = "refuse";

    /// <summary>#360: quem está no aperto e ligou para o corpo do jogador: a oferta "loan" (emprestar, recusar), em qualquer lugar (é um telefonema), com as frases do dado (<c>Shopping.texts</c>).</summary>
    private static void LoanOffers(WorldState world, Npc npc, CellCoord at, List<InteractionOffer> offers)
    {
        foreach (var req in Objects.Shortfall.RequestsTo(world, npc.Id.Value))
        {
            if (world.FindNpc(new NpcId(req.Borrower)) is not { } who) continue;
            var texts = Objects.Groceries.RulesOf(world)?.Texts;
            string Line(string key, string fallback) => (texts?.GetValueOrDefault(key) ?? fallback).Replace("{who}", PossessorLore.NameFor(world, npc, who)).Replace("{coins}", req.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            offers.Add(Offer(LoanKind, who.Id.Value, PossessorLore.NameFor(world, npc, who), [LendVerb, RefuseVerb], at) with
            {
                Uses = [new OfferUse(LendVerb, Line("lendUse", "Emprestar {coins} moedas a {who}"), 0, null, false), new OfferUse(RefuseVerb, Line("refuseUse", "Não emprestar a {who}"), 0, null, false)],
            });
        }
    }

    /// <summary>#360: a resposta do jogador ao pedido de ajuda. A recusa do motor (o pedido caiu, a carteira vazia) vem com o motivo (409).</summary>
    private static Result<InteractionResult> LoanAnswer(WorldState world, TickContext ctx, Npc npc, long id, string verb)
    {
        if (verb is not (LendVerb or RefuseVerb)) return Fail($"{PlayerCommands.Conflict} interact: {LoanKind} {verb} indisponível");
        long before = npc.Wallet.Amount;
        string? no = Objects.Shortfall.Answer(world, ctx, npc, id, verb == LendVerb, world.CurrentDate.TotalMilliseconds);
        if (no is not null) return Fail($"{PlayerCommands.Conflict} empréstimo: {no}");
        long lent = before - npc.Wallet.Amount;
        return Result<InteractionResult>.Ok(new InteractionResult(LoanKind, id, verb, 0, lent, verb == LendVerb ? "lent" : "refused", verb == LendVerb ? $"Emprestou {lent} moedas" : "Não emprestou"));
    }
}
