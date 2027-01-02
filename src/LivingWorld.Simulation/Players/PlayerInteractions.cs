using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>Um recurso de uma oferta: quanto há (estoque, mãos) e o preço da banca (0 fora de banca).</summary>
public sealed record InteractionResource(int ResourceId, long Quantity, long Price);

/// <summary>O que o corpo conduzido alcança agora e o que pode fazer ali (AD-197d). <c>Kind</c>: <c>door</c> (prédio: enter, exit),
/// <c>stock</c> (casa: take, deposit), <c>stall</c> (oficina com preço: buy, sell), <c>bed</c> (casa: sleep), <c>person</c> (pessoa:
/// talk, strike, abandon), <c>house</c> (a própria casa: sell), <c>nature</c> (mata ao alcance: gather, #239), <c>elevator</c> (ride, com um recurso por andar, #1369), <c>car</c> (carro parado, para quem tem força: #1369). O cliente mostra só isto.
/// <c>ReachCells</c> (só fonte e mata, #237): o alcance, em células, da posição fina à borda da célula da oferta; com ele o cliente
/// tira a dica assim que o corpo sai do alcance, sem esperar a próxima leitura.</summary>
public sealed record InteractionOffer(
    string Kind, long Id, string Label, IReadOnlyList<string> Verbs, int X, int Y, IReadOnlyList<InteractionResource> Resources,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    double? ReachCells = null)
{
    /// <summary>#241: onde está o alvo em células (fração), quando não é o centro da célula (a árvore da <c>nature</c>): o cliente mira o tronco.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? Fx { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? Fy { get; init; }

    /// <summary>#1451: a comida está num saco no chão que não vem na planta da casa: o cliente o desenha no lugar da oferta.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Sack { get; init; }

    /// <summary>#255: os usos que o catálogo dá ao objeto (a roda mostra um item por objeto e os usos num submenu); o verbo de cada um é <c>use:{id}</c>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OfferUse>? Uses { get; init; }

    /// <summary>#259 (pessoa): as interações sociais do catálogo para esta pessoa (as que valem e as que não, com o motivo) e a relação dela com quem joga: afeto, confiança, estado, humor, último fato.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SocialOption>? Social { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RelationView? Relation { get; init; }

    /// <summary>#1462 (pessoa): quem conduz o corpo não tem o nome dela: o <c>Label</c> a descreve (o ofício, a vizinhança, a aparência).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Unnamed { get; init; }

    /// <summary>#1462 (pessoa): o corpo sabe o nome e quem o possui ainda não alcança a lembrança: a frase diz isso, o nível que abre e como chegar lá.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Unreached { get; init; }

    /// <summary>#1462 (pessoa): golpear não é do jeito da pessoa possuída, e por quê.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? OddStrike { get; init; }

    /// <summary>#1534 (só em <c>fashion</c>): a arara da loja, as peças soltas e as roupas do guarda-roupa.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Objects.FashionPanel? Fashion { get; init; }

    /// <summary>#955 (só em <c>proposal</c>): a proposta que a vida fez: o que muda, até quando e que sem resposta vale a recusa.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LifeOfferView? Proposal { get; init; }
}

/// <summary>#255: um uso do objeto como o cliente o lê: <c>Id</c> do catálogo, o nome (<c>Name</c>), os minutos de mundo, a necessidade que mais sobe (<c>Need</c>) e se já tem quem o ocupa (<c>Busy</c>).
/// #298: <c>Quantity</c> (só na ida ao mercado): a lista da casa em unidades, o que falta e cabe frio (a roda oferece comprar essa lista ou outra quantidade).</summary>
public sealed record OfferUse(string Id, string Name, int Minutes, string? Need, bool Busy,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? Quantity = null);

/// <summary>O que a interação fez: a quantidade e o valor que mudaram de mão (0 quando não é troca). #259 (aditivos, só na social): <c>Outcome</c> (<c>done</c> ou <c>refused</c>) e <c>Note</c>,
/// a frase do catálogo (com o motivo, na recusa).</summary>
public sealed record InteractionResult(string Kind, long Id, string Verb, long Quantity, long Value, string? Outcome = null, string? Note = null);

/// <summary>Interagir com o que está perto (AD-197d, decisão do dono: "pode interagir com as coisas"), resolvido no motor pelos
/// mesmos sistemas de qualquer NPC: a porta é o passo pela soleira (<see cref="PlayerGround"/>); o estoque é a despensa da casa e as
/// mãos (<see cref="Npc.PickUp(ResourceType, long)"/>, <see cref="Npc.GiveCarriedTo"/>); a banca é a troca de mercado
/// (<see cref="MarketTransaction"/>, preço da banca, tesouro, livro de trocas e o laço com quem atende); a cama é o sono que o
/// jogador já pede; a pessoa é a conversa (a disponibilidade de sempre e o laço de conversa), o golpe e, com o filho dependente, o
/// abandono; a casa própria é a venda. As ordens contra o que a pessoa valoriza passam pela disputa de vontade
/// (<see cref="PlayerOrders"/>). Toda interação é validada contra a oferta do mesmo instante: fora dela, recusa sem mudar o mundo.</summary>
public static partial class PlayerInteractions
{
    public static IReadOnlyList<InteractionOffer> Offers(WorldState world, Npc npc)
    {
        var offers = new List<InteractionOffer>();
        var at = PlayerGround.PoseOf(world, npc);
        bool aloft = LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.Aloft(world, npc);
        var inside = aloft ? null : PlayerGround.At(world, at)?.Building.Id; // #1368: por cima do prédio, não dentro
        var household = npc.Household is { } h ? world.FindHousehold(h) : null;

        int floor = PlayerGround.FloorOf(npc);
        if (floor > 0) inside = npc.Interior!.Building;
        foreach (var building in world.Buildings.OrderBy(b => b.Id.Value))
            if (floor == 0 && PlayerGround.DoorOf(building) is { } door && building.CompletedAtTick <= world.CurrentDate.TotalHours)
            {
                if (at == door.Doorstep || at != door.Door && Chebyshev(at, door.Doorstep) <= DoorReachCells(world)) // #269: "Entrar" também a poucos passos da soleira
                {
                    if (Visits.OthersHome(world, npc, building)) // #272: a casa de outra pessoa: toca a campainha (quem atende decide se abre)
                        offers.Add(Offer("door", building.Id.Value, "", [RingVerb], door.Door) with { Uses = [new OfferUse(RingVerb, Visits.RingText(world), 0, null, false)] });
                    else offers.Add(Offer("door", building.Id.Value, "", ["enter"], door.Door));
                }
                else if (at == door.Door) offers.Add(Offer("door", building.Id.Value, "", ["exit"], door.Doorstep));
            }

        InteractionOffer? sale = null; // #260: vender a casa nunca é a oferta principal: vai para o fim da lista (e a casa de dentro nem a mostra no cliente)
        if (household is not null && Near(at, inside, household.Location, household.Dwelling))
        {
            // #260: com a mobília do catálogo na casa, a cama e a geladeira já são os móveis (cada um com o nome do cenário e os usos dele);
            // a "Cama" genérica e a "Despensa" ao lado deles eram o mesmo móvel com outro nome
            var home = inside is { } within && household.Dwelling == within ? CatalogHome(world, within) : null;
            var stock = household.Stock.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key.Id)
                .Select(kv => new InteractionResource(kv.Key.Id, kv.Value, 0)).ToList();
            var verbs = new List<string>();
            if (!LivingWorld.Simulation.Invention.Hands.Busy(world, npc) && stock.Count > 0 && home?.Pantry is null) verbs.Add("take");
            if (LivingWorld.Simulation.Invention.Hands.Busy(world, npc) || Laden(world, npc)) verbs.Add("deposit");
            if (verbs.Count > 0 && StockOffer(world, npc, at, inside, household, verbs, stock) is { } pantry) offers.Add(pantry);
            var bed = world.BedOf(household.Id)?.Location ?? household.Location;
            if (home?.HasBed != true && Near(at, inside, bed, household.Dwelling))
                offers.Add(world.ObjectCatalog is not null && inside is not null ? Offer("bed", household.Id.Value, FloorBed, ["sleep"], at) : Offer("bed", household.Id.Value, "", ["sleep"], bed)); // #1451: sem cama posta, dorme-se no chão, onde o corpo está
            if (household.Dwelling is { } dwelling && OwnedHome(world, dwelling) && !LivingWorld.Simulation.Phones.LeaseRules.BelongsToAnother(world, npc, dwelling.Value)
                && !LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, dwelling.Value) && world.FindBuilding(dwelling) is { Position: { } spot }) // #1434: a que ninguém compra também não se oferece
                sale = Offer("house", dwelling.Value, "", ["sell"], spot);
        }

        if (world.EconomyRules.Enabled)
            foreach (var stall in world.Workplaces.OrderBy(w => w.Id.Value))
            {
                if (stall.Prices.Count == 0 || (stall.Building is not null && !Near(at, inside, stall.Location, stall.Building)) || !Objects.Groceries.HasStallNow(world, stall)) continue;
                var counter = Objects.FairGround.CounterNear(world, stall, at); // #788: na feira, a frente da barraca mais perto
                if (!Near(at, inside, counter, stall.Building)) continue;
                if (stall.Building is null && inside is { } indoors && PlayerGround.BuildingIdAt(world, counter) != indoors.Value) continue; // #349: a barraca encostada na parede de fora não se alcança de dentro de casa
                var goods = stall.Prices.Where(p => p.Value > 0).OrderBy(p => p.Key.Id)
                    .Select(p => new InteractionResource(p.Key.Id, stall.Stock.GetValueOrDefault(p.Key), p.Value)).ToList();
                var verbs = new List<string>();
                if (goods.Any(g => g.Quantity > 0)) verbs.Add("buy");
                if (LivingWorld.Simulation.Invention.Hands.Of(world, npc) is { Quantity: > 0 } hands && stall.Prices.GetValueOrDefault(new ResourceType(hands.ResourceId)) > 0) verbs.Add("sell");
                if (CanSteal(world, npc) && Outsider(npc, stall) && goods.Any(g => g.Quantity > 0)) verbs.Add("steal");
                if (Objects.MealsOut.ServesNow(world, npc, stall) is var (_, meal)) // #1505: comer ali, e não só levar para casa; vem primeiro: é o que se espera de um balcão que serve
                    offers.Add(Offer(EateryKind, stall.Id.Value, Objects.Groceries.SignOf(world, stall), ["eat"], counter) with { Uses = [new OfferUse("eat", $"Comer aqui ({meal} moedas)", 0, null, false)] });
                if (verbs.Count > 0) offers.Add(Offer("stall", stall.Id.Value, "", verbs, counter, goods));
            }

        var socialCatalog = SocialInteractions.CatalogOf(world);
        int approachCells = socialCatalog is null ? 1 : Math.Max(1, (int)Math.Ceiling(socialCatalog.Rules.ApproachM / Math.Max(0.1, world.Players.CellM)) + 1); // #261: o menu social vale ao alcance da vista
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Id == npc.Id || other.City != npc.City) continue;
            if (world.Careers is not null && CareerWork.IsAway(world, other)) { AtFairStall(world, npc, other, at, offers); continue; } // #868: na barraca da feira ela está à vista; // #263: quem está no trabalho não está aqui
            if (other.CurrentAction != ActionType.Travel && other.Interior is null && Chebyshev(other.CurrentLocation, at) > approachCells) continue;
            var pose = PlayerGround.PoseOf(world, other);
            if (Chebyshev(pose, at) > approachCells || !PlayerGround.SameLevel(npc, other)) continue;
            bool adjacent = Chebyshev(pose, at) <= 1 && HandReach.Touches(world, npc, other);
            if (!adjacent && (socialCatalog is null || !SocialInteractions.InSight(world, socialCatalog, npc, other))) continue; // longe: só o menu social, e com linha de visão
            var verbs = new List<string>();
            if (adjacent)
            {
                verbs.Add("talk");
                if (world.CrimeOn) verbs.Add("strike");
                if (PlayerOrders.DependentChild(world, npc, other)) verbs.Add("abandon");
                if (LiftedPeople.Offered(world, npc, other)) verbs.Add(LiftedPeople.LiftVerb); // #1361
                else if (other.CarriedBy == npc.Id.Value && LiftedPeople.Held(world, npc)?.Id == other.Id) verbs.Add(LiftedPeople.PutVerb);
                if (DoubleLife.Confides(world, npc, other)) verbs.Add(DoubleLife.ConfessVerb); // #1369
                if (LiftedPeople.Asked(world, other, npc)) verbs.Insert(0, LiftedPeople.LetVerb); // a pergunta vem primeiro: é o que o corpo mostra
                if (npc.CarriedBy == other.Id.Value && other.Arms is { Lifted: true, AskedDownMs: null }) verbs.Insert(0, LiftedPeople.DownVerb);
            }

            bool unnamed = PossessorLore.NameUnknown(world, npc, other); // #1462: quem o corpo só conhece de vista, ou nem isso
            offers.Add(Offer("person", other.Id.Value, PossessorLore.LabelFor(world, npc, other), verbs, pose) with
            {
                Unnamed = unnamed ? true : null,
                Unreached = unnamed ? PossessorLore.UnreachedText(world, npc, other) : null,
                Social = PossessionManner.Mark(world, npc, other, unnamed ? PossessorLore.Mask(world, npc, other, SocialInteractions.OptionsFor(world, npc, other)) : SocialInteractions.OptionsFor(world, npc, other)),
                OddStrike = verbs.Contains("strike") ? PossessionManner.Odd(world, npc, other, PossessionManner.Strike) : null,
                Relation = SocialInteractions.RelationOf(world, npc, other) is { } tie && unnamed ? tie with { Last = PossessorLore.Mask(world, npc, other, tie.Last) } : SocialInteractions.RelationOf(world, npc, other),
            });
        }
        WorldOffers(world, npc, at, floor, inside, household, offers);
        FireOffers(world, npc, at, inside, offers); // #746
        CareerOffers(world, npc, at, inside, household, offers); // #263
        GuildOffers(world, npc, at, offers); // #813
        ErrandOffers(world, npc, at, inside, household, offers); // #298: ir ao mercado, ir ao posto
        VisitOffers(world, npc, offers); // #272
        if (Objects.FashionShop.PanelFor(world, npc, inside, inside is { } shop ? StoreName(world, shop) : "") is { } racks && Objects.FashionShop.VerbsOf(racks.Panel) is { Count: > 0 } wears) // #1534
            offers.Add(Offer(Objects.FashionShop.Kind, racks.Id, racks.Panel.Place == "home" ? "Guarda-roupa" : racks.Panel.Name, wears, at) with { Fashion = racks.Panel });
        LoanOffers(world, npc, at, offers); // #360: o pedido de ajuda de quem está no aperto
        LifeChoices(world, npc, at, offers); // #955
        FreightOffers(world, npc, at, offers); // #265
        DoubleLife.Offers(world, npc, at, inside, household, offers); // #1369
        Press.PressViews.Offers(world, npc, at, offers); // #1566
        Emergencies.EmergencyOffers.Offers(world, npc, offers); // #1369
        CarLift.Offers(world, npc, at, inside, offers); // #1369
        PlayerRite.Offers(world, npc, offers); // #208: chamar quem trate, recusar o ritual
        if (LivingWorld.Simulation.Multiverse.CrossingMeans.HeldArtifact(world, npc) is { } key) // #1167: o que leva nas mãos abre passagem; o destino se escolhe na régua
            offers.Add(Offer(CrossingKind, key.ResourceId, "", [.. new[] { key.Jump ? "jump" : null, key.Cross ? "cross" : null }.OfType<string>()], at, [new InteractionResource(key.ResourceId, 1, 0)]));
        if (IncursionActs.InHand(world, npc) is { } rift) // #695: o artefato que rasga a fronteira, o remédio que fecha a fenda
            offers.Add(Offer(RiftKind, rift.ResourceId, "", [rift.Verb], at, [new InteractionResource(rift.ResourceId, 1, 0)]));
        // #267: vender a casa só do menu dela (de dentro): na soleira, o E principal nunca é "Vender · Sua casa"
        if (sale is not null) offers.Add(sale);
        if (aloft) // #1368; #1369: o socorro confere o próprio alcance, e quem voa é quem o alcança no alto
        {
            var rescues = offers.FindAll(o => o.Kind == Emergencies.EmergencyOffers.Kind);
            offers = HandReach.FromTheAir(world, npc, offers);
            offers.RemoveAll(o => o.Kind == Emergencies.EmergencyOffers.Kind);
            offers.AddRange(rescues);
        }

        return PlayerCustody.Offers(world, npc, offers); // #165: preso, só o que cabe na cela e os pedidos à corte
    }

    /// <summary>#1534: o nome da loja: o do tipo de lugar no cenário.</summary>
    private static string StoreName(WorldState world, BuildingId building) =>
        world.Workplaces.FirstOrDefault(w => w.Building == building) is { } w ? CareerWork.CatalogOf(world)?.PlaceOf(w.LocationType.Id)?.Name ?? "" : "";

    /// <summary>#1451: a cama que a casa não tem.</summary>
    private const string FloorBed = "Chão";

    /// <summary>#1451: a despensa de uma casa é um móvel que se vê: a oferta sai dele, com o nome e no lugar dele, e só a até um passo. Fora de casa (quem dorme ao
    /// relento) ou sem catálogo de objetos, é o saco no lugar da família, que o cliente desenha pela própria oferta (<c>Sack</c>).</summary>
    private static InteractionOffer? StockOffer(WorldState world, Npc npc, CellCoord at, BuildingId? inside, Household home, IReadOnlyList<string> verbs,
        IReadOnlyList<InteractionResource> stock, string suffix = "")
    {
        if (home.Dwelling is { } dwelling && Objects.HomeStorage.Planned(world, dwelling)) // de fora, através da parede, não; e planta cheia, sem móvel nem canto para o saco: nada à vista, nada a pegar
            return inside == dwelling && world.FindBuilding(dwelling) is { } house && Objects.HomeStorage.Of(world, house) is { } place && place.Within(world, house, at, PlayerGround.FloorOf(npc)) ? Offer("stock", home.Id.Value, place.Name + suffix, verbs, place.Cell, stock) : null;
        return Offer("stock", home.Id.Value, Objects.HomeStorage.Sack.Name + suffix, verbs, home.Location, stock) with { Sack = true };
    }

    /// <summary>#260: o que o catálogo do cenário já cobre na casa onde o corpo está: o nome do móvel que gasta da despensa (a geladeira) e se há cama
    /// com lugar na planta. Tudo vem do catálogo; sem ele (ou fora do dado) é nulo e as ofertas genéricas ficam como eram.</summary>
    private static (string? Pantry, bool HasBed)? CatalogHome(WorldState world, BuildingId dwelling)
    {
        if (world.ObjectCatalog is not { } catalog || world.FindBuilding(dwelling) is not { Position: not null } building) return null;
        string? pantry = null;
        bool hasBed = false;
        foreach (var piece in Objects.HomeFurniture.Of(building, catalog))
        {
            if (piece.Spot is null || catalog.Find(piece.Id) is not { } descriptor) continue;
            if (descriptor.Uses?.Any(u => u.Consumes is { Count: > 0 }) == true && pantry is null) pantry = Objects.ObjectLooks.NameOf(descriptor);
            if (descriptor.Uses?.Any(u => u.Action == (int)ActionType.Sleep) == true || descriptor.UsePoints.Any(p => p.Action == (int)ActionType.Sleep)) hasBed = true;
        }
        return pantry is null && !hasBed ? null : (pantry, hasBed);
    }

    /// <summary>#1167: o objeto que atravessa. A oferta só diz que dá: quem abre a passagem, com o destino, é <c>POST /multiverse/jump</c> ou <c>/enter</c>.</summary>
    public const string CrossingKind = "crossing";

    /// <summary>#695: rasgar a fronteira entre universos, ou fechar a fenda, com o que se leva nas mãos. O poder que faz o mesmo é um poder como outro qualquer.</summary>
    public const string RiftKind = "rift";

    /// <summary>Faz a interação, se ela está na oferta de agora. Erros começam como os de <see cref="PlayerCommands"/> (a borda mapeia
    /// 404, 409, 400); a recusa da vontade começa com <see cref="PlayerCommands.Refused"/>.</summary>
    public static Result<InteractionResult> Interact(WorldState world, TickContext ctx, Npc npc, string kind, long id, string verb,
        int? resourceId = null, long? quantity = null)
    {
        if (kind == PlayerCustody.Kind) return PlayerCustody.Apply(world, ctx, npc, verb); // #165
        if (kind == PlayerRite.Kind) return PlayerRite.Apply(world, ctx, npc, id, verb); // #208
        if (kind == WillKind) return FreeWillSwitch(world, npc, verb); // #268: o livre-arbítrio do corpo, ligado ou desligado no HUD
        if (kind == DoubleLife.Kind) // #1369: o verbo do começo pode trazer o nome escolhido
        {
            if (Offers(world, npc).FirstOrDefault(o => o.Kind == kind && o.Verbs.Contains(verb.Split(':', 2)[0])) is null) return Fail($"{PlayerCommands.Conflict} interact: {verb} indisponível agora");
            var worn = DoubleLife.Apply(world, ctx, npc, verb);
            return worn.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult(kind, npc.Id.Value, verb, 0, 0, "done", worn.Value)) : Fail(worn.Error!);
        }
        if (kind == Emergencies.EmergencyOffers.Kind) // #1369: o socorro
        {
            var helped = Emergencies.EmergencyOffers.Apply(world, ctx, npc, id, verb);
            return helped.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult(kind, id, verb, 0, 0, "done", helped.Value)) : Fail(helped.Error!);
        }
        if (kind == Press.PressViews.Kind) // #1566: ler, cobrir uma pauta, responder a uma chantagem
        {
            var told = Press.PressViews.Apply(world, ctx, npc, id, verb);
            return told.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult(kind, id, verb, 0, 0, "done", told.Value)) : Fail(told.Error!);
        }
        if (kind is JobKind or BillsKind or RepairKind) return CareerInteract(world, ctx, npc, kind, id, verb); // #263; #427: consertar
        if (kind == Phones.PhoneWork.Kind) return PhoneInteract(world, ctx, npc, id, verb); // #1366
        if (kind == ErrandsKind) return ErrandInteract(world, ctx, npc, id, verb, quantity); // #298
        if (kind == LoanKind) return LoanAnswer(world, ctx, npc, id, verb); // #360
        if (kind == LifeOffers.Kind) return LifeAnswered(LifeOffers.Answer(world, ctx, npc, id, verb), kind, id, verb); // #955
        if (kind == LifeRequests.Kind) return LifeAsked(world, ctx, npc, id, verb);
        if (kind == Favors.FavorBook.Kind) return LifeAnswered(Favors.FavorBook.Answer(world, ctx, npc, id, verb), kind, id, verb); // #1444
        if (kind == FreightKind && verb == GoShopVerb) return GoShop(world, ctx, npc); // #268
        if (kind == FreightKind) return Objects.HomeCommands.Apply(world, ctx, npc, id, verb); // #265: o transporte do móvel, pela roda do E
        if (kind == "home") return Objects.HomeCommands.Apply(world, ctx, npc, id, verb); // #264: comprar, mover, vender e construir na própria casa
        if (kind == "queue") return ObjectUsage.Dequeue(npc, (int)id) is { IsSuccess: false } gone ? Fail(gone.Error!) : Result<InteractionResult>.Ok(new InteractionResult(kind, id, verb, 0, 0)); // #255: tirar da fila
        if (kind == DialogueOffers.Kind) return DialogueOffers.Choose(world, ctx, npc, id, verb); // #455: a fala escolhida na conversa, validada contra a oferta do motor
        if (kind == "person" && verb.StartsWith("social:", StringComparison.Ordinal)) return Social(world, ctx, npc, id, verb[7..]); // #259
        if (kind == "person" && verb == Talks.GoodbyeVerb) return Talks.Goodbye(world, npc, id) ? Result<InteractionResult>.Ok(new InteractionResult(kind, id, verb, 0, 0)) : Fail($"{PlayerCommands.Conflict} interact: não há conversa"); // #1450
        if (kind == "person" && verb == "call") return CallOver(world, ctx, npc, id); // #268: chamar quem está num móvel
        string lookup = verb.StartsWith("queue:", StringComparison.Ordinal) ? "use:" + verb[6..] : verb; // #255: pôr na fila vale para o que a roda oferece como uso
        var offer = Offers(world, npc).FirstOrDefault(o => o.Kind == kind && o.Id == id && o.Verbs.Contains(lookup));
        if (offer is null && LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.Aloft(world, npc)) return Fail($"{PlayerCommands.Conflict} interact: não se alcança do ar: pouse antes"); // #1368
        if (offer is null) return Fail($"{PlayerCommands.Conflict} interact: {kind} {id} {verb} fora do alcance ou indisponível agora");
        if (quantity is <= 0) return Fail("interact: quantidade deve ser > 0");
        return (kind, verb) switch
        {
            ("visit", _) => VisitAnswer(world, ctx, npc, offer, verb),
            (GuildKind, _) => GuildInteract(world, ctx, npc, offer, verb), // #813
            ("door", RingVerb) => RingDoor(world, ctx, npc, offer),
            ("door", _) => Walk(world, ctx, npc, offer.Verbs.Count == 1 ? offer : offer with { Verbs = [verb] }),
            ("elevator", _) => Ride(world, npc, offer, resourceId),
            (CarLift.Kind, _) => CarLift.Apply(world, ctx, npc, id, verb, resourceId) is { IsSuccess: false } heavy ? Fail(heavy.Error!) : Done(offer, verb, 0, 0),
            ("stairs", _) => Climb(world, npc, offer, verb == "up" ? 1 : -1),
            (FireKind, _) => FightFire(world, ctx, npc, offer, verb), // #746
            ("person", RescueVerb) => RescueFrom(world, ctx, npc, offer),
            (_, "steal") => Steal(world, ctx, npc, offer, resourceId),
            ("object", _) => Use(world, ctx, npc, offer, lookup, verb),
            ("item", _) => Carry(world, npc, offer, verb),
            ("workshop" or "field", "work") => PlayerCommands.Act(world, npc.Id, npc.ControllerId!, ActionType.Work) is { IsSuccess: false } busy
                ? Fail(busy.Error!) : Done(offer, verb, 0, 0),
            ("nature", "gather") => Gather(world, ctx, npc, offer, quantity),
            (PlayerFirewood.Kind, _) => GatherFirewood(world, ctx, npc, offer, quantity),
            ("water", _) => Water(world, npc, offer, verb),
            ("leaving", _) => Collect(world, ctx, npc, offer),
            (FallenKind or LivingWorld.Simulation.Population.Family.StrandedChildren.OfferKind, _) => PickUp(world, ctx, npc, offer),
            ("stock", "take") => Take(world, npc, world.FindHousehold(new HouseholdId(id))!, resourceId, quantity, offer),
            ("stock", _) => Deposit(world, ctx, npc, world.FindHousehold(new HouseholdId(id))!, offer),
            (Objects.FashionShop.Kind, _) => Objects.FashionShop.Apply(world, ctx, npc, id, verb) is var dressed && dressed.Error is { } not // #1534
                ? Fail($"{PlayerCommands.Conflict} roupa: {not}") : Result<InteractionResult>.Ok(new InteractionResult(kind, id, verb, 1, dressed.Value, "done", dressed.Note)),
            (EateryKind, _) => Objects.MealsOut.EatHere(world, npc, world.FindWorkplace(new WorkplaceId(id))!, world.CurrentDate.TotalMilliseconds) is { } paid
                ? Done(offer, verb, 1, paid) : Fail("interact: não há refeição à venda agora"),
            ("stall", "buy") => Buy(world, npc, world.FindWorkplace(new WorkplaceId(id))!, resourceId, quantity ?? 1, offer),
            ("stall", _) => Sell(world, npc, world.FindWorkplace(new WorkplaceId(id))!, offer),
            ("bed", _) => PlayerCommands.Act(world, npc.Id, npc.ControllerId!, ActionType.Sleep) is { IsSuccess: false } refused
                ? Fail(refused.Error!) : Done(offer, verb, 0, 0),
            ("person", "talk") => Talk(world, ctx, npc, world.FindNpc(new NpcId(id))!, offer),
            ("person", "strike") => PlayerCommands.Strike(world, ctx, npc.Id, npc.ControllerId!, new NpcId(id)) is { IsSuccess: false } hit
                ? Fail(hit.Error!) : Done(offer, verb, 0, 0),
            ("person", DoubleLife.ConfessVerb) => Confess(world, ctx, npc, offer),
            ("person", LiftedPeople.LiftVerb) => Lift(world, ctx, npc, offer),
            ("person", LiftedPeople.PutVerb) => PutDown(world, ctx, npc, offer),
            ("person", LiftedPeople.LetVerb) => LiftedPeople.Let(world, ctx, world.FindNpc(new NpcId(id))!, npc) is { IsSuccess: false } late
                ? Fail(late.Error!) : Done(offer, verb, 0, 0),
            ("person", LiftedPeople.DownVerb) => AskDown(world, ctx, npc, offer),
            ("person", _) => PlayerOrders.AbandonChild(world, ctx, npc, world.FindNpc(new NpcId(id))!) is { IsSuccess: false } left
                ? Fail(left.Error!) : Done(offer, verb, 0, 0),
            (RiftKind, _) => (verb == IncursionActs.TearVerb ? IncursionActs.Tear(world, ctx, npc) : IncursionActs.Mend(world, ctx, npc)) is { IsSuccess: false } kept
                ? Fail($"{PlayerCommands.Conflict} {kept.Error}") : Done(offer, verb, 0, 0),
            (CrossingKind, _) => Fail("interact: a passagem se abre com o destino escolhido"),
            _ => Sale(world, ctx, npc, new BuildingId(id), offer),
        };
    }

    private static Result<InteractionResult> Lift(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer)
    {
        var asked = LiftedPeople.Ask(world, ctx, npc, world.FindNpc(new NpcId(offer.Id))!);
        return asked.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult(offer.Kind, offer.Id, LiftedPeople.LiftVerb, 0, 0, "done", asked.Value)) : Fail(asked.Error!);
    }

    private static Result<InteractionResult> Confess(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer)
    {
        DoubleLife.Confess(world, ctx, npc, world.FindNpc(new NpcId(offer.Id))!); // #1369
        return Done(offer, DoubleLife.ConfessVerb, 0, 0);
    }

    private static Result<InteractionResult> AskDown(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer)
    {
        LiftedPeople.AskDown(world, ctx, world.FindNpc(new NpcId(offer.Id))!, npc);
        return Done(offer, LiftedPeople.DownVerb, 0, 0);
    }

    private static Result<InteractionResult> PutDown(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer)
    {
        if (npc.Fine is { } pose && (pose.HeadingX != 0 || pose.HeadingY != 0) || Impacts.Down(world, npc)) return Fail($"{PlayerCommands.Conflict} interact: pare antes de pôr {offer.Label} no chão");
        LiftedPeople.PutDown(world, npc, ctx);
        return Done(offer, LiftedPeople.PutVerb, 0, 0);
    }

    /// <summary>#259: uma interação social do catálogo com a pessoa ao alcance (o mesmo <see cref="SocialInteractions.Start"/> que a iniciativa de quem ninguém conduz usa). A recusa do alvo
    /// não é erro: é a resposta <c>refused</c> com a frase e o motivo; o que não vale agora (ocupado, longe, falta afeto) é 409 com o motivo.</summary>
    private static Result<InteractionResult> Social(WorldState world, TickContext ctx, Npc npc, long id, string interaction)
    {
        var offer = Offers(world, npc).FirstOrDefault(o => o.Kind == "person" && o.Id == id);
        if (offer is null || world.FindNpc(new NpcId(id)) is not { } other) return Fail($"{PlayerCommands.Conflict} interact: person {id} social:{interaction} fora do alcance ou indisponível agora");
        var started = SocialInteractions.Start(world, ctx, npc, other, interaction);
        if (!started.IsSuccess) return Fail(started.Error!);
        var begun = started.Value!;
        if (SocialInteractions.CatalogOf(world)?.Find(interaction) is { } def && PossessionManner.Hurts(def))
            PossessionWitness.OnHarsh(world, ctx, npc, other); // #1462
        return Result<InteractionResult>.Ok(new InteractionResult("person", id, "social:" + interaction, 0, 0, begun.Accepted ? "done" : "refused", PossessorLore.Mask(world, npc, other, begun.Note)));
    }

    /// <summary>#268: chama a pessoa que usa um móvel: ela levanta se quiser (decisão do motor); a recusa é a resposta <c>refused</c> com o motivo.</summary>
    private static Result<InteractionResult> CallOver(WorldState world, TickContext ctx, Npc npc, long id)
    {
        if (world.FindNpc(new NpcId(id)) is not { } other) return Fail($"{PlayerCommands.NotFound} interact: pessoa ausente");
        var called = SocialInteractions.Call(world, ctx, npc, other);
        if (!called.IsSuccess) return Fail(called.Error!);
        return Result<InteractionResult>.Ok(new InteractionResult("person", id, "call", 0, 0, called.Value!.Accepted ? "done" : "refused", PossessorLore.Mask(world, npc, other, called.Value.Note)));
    }

    private static Result<InteractionResult> Sale(WorldState world, TickContext ctx, Npc npc, BuildingId house, InteractionOffer offer)
    {
        var sold = PlayerOrders.SellHouse(world, ctx, npc, world.FindHousehold(npc.Household!.Value)!, world.FindBuilding(house)!);
        return sold.IsSuccess ? Done(offer, "sell", 1, sold.Value) : Fail(sold.Error!);
    }

    /// <summary>#269: quantas células da soleira ainda valem para a porta (o dado <c>Players.DoorReachMeters</c> sobre a célula do cenário).</summary>
    private static int DoorReachCells(WorldState world) => Math.Max(0, (int)Math.Floor(world.Players.DoorReachM / Math.Max(0.1, world.Players.CellM) + 1e-9));

    private static Result<InteractionResult> Walk(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer)
    {
        var to = new CellCoord(offer.X, offer.Y);
        var from = PlayerGround.PoseOf(world, npc);
        if (offer.Verbs.Contains("enter") && world.FindBuilding(new BuildingId(offer.Id)) is { } place && PlayerGround.DoorOf(place) is { } door && from != door.Doorstep)
        {
            // #269: a poucos passos da porta: o corpo anda até a soleira e entra ao chegar (o mesmo "ir até" do clique)
            var going = PlayerGo.Begin(world, ctx, npc, new PlayerGo.Target(door.Doorstep, null, place.Id.Value + 1), null);
            return going.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult("door", offer.Id, "enter", 0, 0, "going")) : Fail(going.Error!);
        }

        var step = PlayerGround.Step(world, npc, from, to);
        if (!step.IsSuccess) return Fail(step.Error!);
        var walked = PlayerCommands.Walk(world, ctx, npc, from, to); // a porta é um passo: no tempo do corpo
        return walked.IsSuccess ? Done(offer, offer.Verbs[0], 0, 0) : Fail(walked.Error!);
    }

    private static Result<InteractionResult> Take(WorldState world, Npc npc, Household home, int? resourceId, long? quantity,
        InteractionOffer offer)
    {
        var pick = offer.Resources.FirstOrDefault(r => resourceId is null || r.ResourceId == resourceId);
        if (pick is null) return Fail("interact: a despensa não tem esse recurso");
        long capacity = Math.Max(1, npc.CarryCapacity > 0 ? npc.CarryCapacity : Npc.DefaultCarryCapacity);
        long n = Math.Min(quantity ?? Math.Min(pick.Quantity, capacity), pick.Quantity);
        if (n > capacity) return Fail("interact: excede o que as mãos levam");
        var resource = new ResourceType(pick.ResourceId);
        if (!home.Withdraw(resource, n).IsSuccess) return Fail("interact: a despensa não tem tanto");
        var held = LivingWorld.Simulation.Invention.Hands.PickUp(world, npc, resource, n, capacity);
        if (!held.IsSuccess)
        {
            home.Deposit(resource, n); // devolve: nada some
            return Fail(held.Error!);
        }
        return Done(offer, "take", n, 0);
    }

    /// <summary>Guardar: o que vai nas mãos e a carga trazida (a água da fonte, o espólio recolhido), como em toda volta para casa.</summary>
    private static Result<InteractionResult> Deposit(WorldState world, TickContext ctx, Npc npc, Household home, InteractionOffer offer)
    {
        long n = LivingWorld.Simulation.Invention.Hands.Of(world, npc).Quantity;
        if (n > 0 && LivingWorld.Simulation.Invention.Hands.GiveTo(world, npc, home) is { IsSuccess: false } given) return Fail(given.Error!);
        if (Laden(world, npc))
        {
            LivingWorld.Simulation.Invention.Spill.OnPlayerStores(world, ctx, npc, home); // #176: o jogador derrama como qualquer um
            LivingWorld.Simulation.Invention.PersonalCarry.Unpack(world, npc, home);
        }
        return Done(offer, "deposit", n, 0);
    }

    /// <summary>Comprar na banca: o mesmo caminho da compra de qualquer NPC (preço da banca, carteira, estoque, tesouro, entrega na
    /// despensa da casa, livro de trocas); sem casa, nas mãos.</summary>
    private static Result<InteractionResult> Buy(WorldState world, Npc npc, Workplace stall, int? resourceId, long quantity, InteractionOffer offer)
    {
        var item = offer.Resources.FirstOrDefault(r => r.ResourceId == resourceId && r.Quantity > 0);
        if (item is null) return Fail("interact: a banca não vende esse recurso agora");
        var resource = new ResourceType(item.ResourceId);
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        var tx = new TransactionContext(npc.Wallet, stall.Treasury, stall.Stock.GetValueOrDefault(resource),
            home?.Stock.GetValueOrDefault(resource) ?? 0, resource, item.Price, quantity);
        var check = MarketTransaction.Execute(tx);
        if (!check.IsSuccess) return Fail($"interact: compra recusada ({check.Error})");
        if (home is null && !LivingWorld.Simulation.Invention.Hands.PickUp(world, npc, resource, quantity, npc.CarryCapacity).IsSuccess) return Fail("interact: sem casa e sem como levar");
        var price = new Money(item.Price * quantity);
        npc.TryDebitWallet(price);
        stall.Withdraw(resource, quantity);
        stall.CreditTreasury(price);
        home?.Deposit(resource, quantity);
        LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.NoteTrade(world, npc, stall, resource, quantity, price.Amount);
        LivingWorld.Simulation.Objects.FairSellers.PlayerBought(world, npc, stall, price.Amount); // #1027: a parte de quem vende na feira
        if (home is not null) LivingWorld.Simulation.Objects.FoodSpoilage.Bought(world, npc, resource, quantity, price.Amount); // #322: a parte fresca tem validade; a compra entra na conta da casa
        return Done(offer, "buy", quantity, price.Amount);
    }

    /// <summary>Vender à banca o que se leva nas mãos, ao preço dela, pago do tesouro dela (a mesma troca, de mão trocada).</summary>
    private static Result<InteractionResult> Sell(WorldState world, Npc npc, Workplace stall, InteractionOffer offer)
    {
        var (held, n) = LivingWorld.Simulation.Invention.Hands.Of(world, npc);
        var resource = new ResourceType(held);
        long unit = stall.Prices.GetValueOrDefault(resource);
        var tx = new TransactionContext(stall.Treasury, npc.Wallet, n, stall.Stock.GetValueOrDefault(resource), resource, unit, n);
        var check = MarketTransaction.Execute(tx);
        if (!check.IsSuccess) return Fail($"interact: a banca não paga agora ({check.Error})");
        var price = new Money(unit * n);
        stall.TryDebitTreasury(price);
        npc.CreditWallet(price);
        LivingWorld.Simulation.Invention.Hands.Take(world, npc);
        long lost = stall.Deposit(resource, n, world.EconomyRules);
        world.RecordTrade(stall.Id, resource, world.CurrentDate.TotalHours / world.CurrentDate.Calendar.HoursPerDay, n - lost, price.Amount);
        return Done(offer, "sell", n, price.Amount);
    }

    /// <summary>Puxar conversa: a pessoa aceita ou não pela disponibilidade de sempre (ocupada, hostil); aceitando, o encontro conta como
    /// conversa no laço dos dois e quem foi chamado reage já.</summary>
    private static Result<InteractionResult> Talk(WorldState world, TickContext ctx, Npc npc, Npc other, InteractionOffer offer)
    {
        long hours = world.CurrentDate.TotalHours;
        var decision = LivingWorld.Simulation.Llm.ConversationAvailabilityPolicy.Evaluate(other, world.NeedsRules,
            LivingWorld.Simulation.Llm.ConversationAvailabilityPolicy.PlayerRules,
            LivingWorld.Simulation.Llm.Hostility.Against(world, other, npc, LivingWorld.Simulation.Llm.ConversationAvailabilityPolicy.PlayerRules), hours);
        if (decision.Result != LivingWorld.Domain.Llm.ConversationStartDecision.Accepted)
            return Fail($"{PlayerCommands.Conflict} conversa recusada: {decision.Result}{(decision.Why is { } why ? $": {why}" : "")}");
        bool stranger = !PossessorLore.Acquainted(world, npc, other); // #1462: conversar não é apresentar-se: o laço conta, e o nome ainda falta
        bool fresh = !world.Relationships.TryGetValue(new RelationshipKey(other.Id, npc.Id), out var felt) || felt.LastContactTick < hours;
        foreach (var key in new[] { new RelationshipKey(npc.Id, other.Id), new RelationshipKey(other.Id, npc.Id) })
        {
            var relationship = world.GetOrCreateRelationship(key, hours);
            if (stranger && key.From == npc.Id) relationship.Nameless = true;
            relationship.ApplyEvent(RelationshipEventType.Conversation, world.FamilyRules);
            relationship.MarkContact(hours);
        }
        // #255: quem está com higiene baixa (ou outra necessidade do catálogo com peso nos laços) piora a conversa: o laço de quem ouve cai
        HomeLife.WeighBond(world, npc, other, world.CurrentDate.TotalMilliseconds);
        LivingWorld.Simulation.Crime.PrisonVisits.Seen(world, npc, other, hours); // #1022: conversar com quem está preso é visita
        LivingWorld.Simulation.Multiverse.LostInTime.Talked(world, npc, other); // #1167: quem caiu de outro tempo descobre que dia é
        PlayerCommands.WakeNow(world, other);
        Talks.Begin(world, ctx, npc, other, fresh); // #1450
        return Done(offer, "talk", 0, 0);
    }

    /// <summary>Perto de um lugar: a uma célula dele, ou dentro do prédio dele.</summary>
    private static bool Near(CellCoord at, BuildingId? inside, CellCoord place, BuildingId? building) =>
        Chebyshev(at, place) <= 1 || (inside is { } i && building is { } b && i == b);

    private static int Chebyshev(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>Casa própria: não é vaga de hospedagem (essas são da oficina que aluga).</summary>
    internal static bool OwnedHome(WorldState world, BuildingId dwelling) =>
        world.FindBuilding(dwelling) is { } building
        && !(world.CityCatalog.BuildingRecipes.TryGetValue(building.BuildingTypeId, out var recipe) && recipe.Lodging is not null);

    /// <summary>#1505: o balcão onde se come na hora.</summary>
    internal const string EateryKind = "eatery";

    private static InteractionOffer Offer(string kind, long id, string label, IReadOnlyList<string> verbs, CellCoord at,
        IReadOnlyList<InteractionResource>? resources = null, double? reachCells = null) =>
        new(kind, id, label, verbs, at.X, at.Y, resources ?? [], reachCells);

    private static Result<InteractionResult> Done(InteractionOffer offer, string verb, long quantity, long value) =>
        Result<InteractionResult>.Ok(new InteractionResult(offer.Kind, offer.Id, verb, quantity, value));

    private static Result<InteractionResult> Fail(string error) => Result<InteractionResult>.Fail(error);
}
