using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Press;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Phones;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>Uma matéria como o leitor a vê. <see cref="Body"/> nulo: a edição ainda não foi lida (o jornal de papel se compra).</summary>
public sealed record PressArticleView(long Id, string Topic, bool Cover, string Title, string TitleEn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Body, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BodyEn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Byline, long Ms, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AboutYou,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Photo = null);

public sealed record PressEditionView(int No, long Ms, bool Read, IReadOnlyList<PressArticleView> Articles);

/// <summary>Um jornal: por onde esta pessoa pode lê-lo agora (<see cref="Channels"/> vazio = não tem onde ler) e as edições guardadas, da mais nova à mais velha.</summary>
public sealed record PressOutletView(string Id, string Name, string Style, string City, int Price, IReadOnlyList<string> Channels, IReadOnlyList<PressEditionView> Editions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PressLook? Look = null);

/// <summary>Uma decisão que espera por ela: a chantagem que recebeu, ou o segredo que descobriu como repórter.</summary>
public sealed record PressDealView(long Id, bool Victim, string Who, string Persona, long Amount, long DueMs, IReadOnlyList<string> Verbs);

public sealed record PressView(IReadOnlyList<PressOutletView> Outlets, IReadOnlyList<PressDealView> Deals, IReadOnlyList<long> Cover);

/// <summary>#1566: o jornal para o jogador: o que ele pode ler, onde, e o que faz dele. O jornal do povo escondido não aparece para quem é de fora.</summary>
public static class PressViews
{
    public const string Kind = "press", ReadVerb = "read", CoverVerb = "cover";

    private const int Shown = 30, PlazaCells = 30, SceneCells = 20;

    private static readonly string[] Victim = [PressSecrets.Pay, PressSecrets.Refuse, PressSecrets.Report, PressSecrets.Confront, PressSecrets.Confess], Author = [PressDeal.Publish, PressDeal.Guard, PressDeal.Blackmail, PressDeal.Sale];

    public static PressView? Of(WorldState world, Npc npc, Func<int, string?>? place = null)
    {
        if (world.PressRules is not { } rules || world.Press is not { } press) return null;
        var outlets = new List<PressOutletView>();
        foreach (var outlet in rules.Outlets)
        {
            if (outlet.Folk && !PressSystem.Folk(world, npc)) continue;
            var desk = press.DeskOf(outlet.Id);
            var channels = Channels(world, npc, outlet, desk);
            var editions = new List<PressEditionView>();
            if (desk is not null && channels.Count > 0)
                for (int i = desk.Editions.Count - 1; i >= 0 && editions.Count < Shown; i--) editions.Add(View(world, npc, outlet, desk.Editions[i], Free(outlet, channels), place));
            outlets.Add(new PressOutletView(outlet.Id, outlet.Name, outlet.Style, desk is null ? outlet.City ?? "" : world.FindCity(new CityId(desk.City))?.Name ?? "", outlet.Price, channels, editions, outlet.Look));
        }
        return new PressView(outlets, [.. Deals(world, npc)], [.. Scenes(world, npc).Select(l => l.Id)]);
    }

    private static PressEditionView View(WorldState world, Npc npc, PressOutlet outlet, PressEdition edition, bool free, Func<int, string?>? place)
    {
        bool read = free || Has(world, npc, outlet, edition);
        var articles = new List<PressArticleView>(edition.Articles.Count);
        foreach (var a in edition.Articles)
        {
            var (title, body) = PressWriter.Of(world, outlet, a, place);
            articles.Add(new PressArticleView(a.Id, a.Topic, articles.Count == 0, title.Pt, title.En, read ? body.Pt : null, read ? body.En : null, a.Byline, a.Ms, a.Actor == npc.Id.Value, outlet.Folk ? Photo(world, a) : null));
        }
        return new PressEditionView(edition.No, edition.Ms, read, articles);
    }

    /// <summary>De quem é a foto, que no jornal do povo escondido se mexe: só de quem a matéria diz o nome.</summary>
    private static long? Photo(WorldState world, PressArticle a) => a.Who is not null && world.FindNpc(new NpcId(a.Actor)) is not null ? a.Actor : a.Whom is not null && world.FindNpc(new NpcId(a.Victim)) is not null ? a.Victim : null;

    /// <summary>Quem aparece nas fotos das edições guardadas do jornal do povo escondido, sem repetir.</summary>
    public static IEnumerable<long> Pictured(WorldState world) => world.PressRules is not { } rules || world.Press is not { } press ? []
        : rules.Outlets.Where(o => o.Folk).Select(o => press.DeskOf(o.Id)).OfType<PressDesk>().SelectMany(d => d.Editions.TakeLast(Shown)).SelectMany(e => e.Articles).Select(a => Photo(world, a)).OfType<long>().Distinct();

    private static bool Has(WorldState world, Npc npc, PressOutlet outlet, PressEdition edition) => world.Press!.Bought?.Exists(b => b.Npc == npc.Id.Value && b.Outlet == outlet.Id && b.No == edition.No) == true;

    private static bool Free(PressOutlet outlet, IReadOnlyList<string> channels) => outlet.Price == 0 || channels.Any(c => c != PressOutlet.Paper);

    /// <summary>Por onde ela pode ler agora: o papel na cidade dele, o aparelho que há em casa, o celular no bolso, o arauto e o mural na praça.</summary>
    internal static IReadOnlyList<string> Channels(WorldState world, Npc npc, PressOutlet outlet, PressDesk? desk)
    {
        var found = new List<string>();
        bool here = desk is not null && npc.City.Value == desk.City, home = npc.Household is { } h && world.FindHousehold(h)?.Dwelling is { } dwelling && PlayerGround.InsideBuilding(world, npc) == dwelling.Value;
        bool plaza = here && world.FindCity(npc.City) is { } city && Emergencies.Scenes.Cells(city.Location, PlayerGround.PoseOf(world, npc)) <= PlazaCells;
        foreach (string channel in outlet.Channels)
            if (channel switch
            {
                PressOutlet.Paper => here,
                PressOutlet.Phone => Phone(world, npc),
                PressOutlet.Tv or PressOutlet.Computer => home && Owns(world, world.FindHousehold(npc.Household!.Value)!.Dwelling!.Value, channel),
                _ => plaza,
            }) found.Add(channel);
        return found;
    }

    internal static bool Phone(WorldState world, Npc npc) => PhoneWork.CatalogOf(world) is { } phones && PhoneWork.Has(world, phones, npc);

    internal static bool Owns(WorldState world, BuildingId dwelling, string id)
    {
        if (world.ObjectCatalog is not { } catalog || world.FindBuilding(dwelling) is not { Position: not null } building) return false;
        foreach (var piece in HomeFurniture.Of(building, catalog)) if (piece.Id == id && piece.Spot is not null) return true;
        return false;
    }

    private static IEnumerable<PressDealView> Deals(WorldState world, Npc npc)
    {
        foreach (var deal in world.Press!.Deals)
        {
            bool victim = deal.Actor == npc.Id.Value && deal is { Kind: PressDeal.Blackmail, Amount: > 0, DueMs: > 0 }, author = deal.Reporter == npc.Id.Value && deal is { Kind: PressDeal.Decide, DueMs: > 0 };
            if ((victim || author) && world.FindNpc(new NpcId(victim ? deal.Reporter : deal.Actor)) is { } other && world.FindNpc(new NpcId(deal.Actor)) is { } hero)
                yield return new PressDealView(deal.Id, victim, other.Name, DoubleLife.NameOf(world, hero) ?? "", deal.Amount, deal.DueMs, !victim ? Author : PressSecrets.Courts(world) ? Victim : [.. Victim.Where(v => v != PressSecrets.Report)]);
        }
    }

    /// <summary>As pautas que esta pessoa, repórter, pode cobrir de onde está.</summary>
    private static IEnumerable<PressLead> Scenes(WorldState world, Npc npc)
    {
        if (world.Careers?.JobOf(npc.Id.Value) is not { } job) yield break;
        var at = PlayerGround.PoseOf(world, npc);
        foreach (var outlet in world.PressRules!.Outlets)
            if (outlet.Career == job.Career)
                foreach (var lead in world.Press!.Leads)
                    if (lead.Known.Exists(k => k.Outlet == outlet.Id && !k.There) && Emergencies.Scenes.Cells(new(lead.X, lead.Y), at) <= SceneCells) yield return lead;
    }

    internal static void Offers(WorldState world, Npc npc, Domain.Geography.CellCoord at, List<InteractionOffer> offers)
    {
        if (world.Press is null) return;
        foreach (var deal in Deals(world, npc))
            offers.Add(Of(deal.Id, deal.Victim ? $"{deal.Who} quer {deal.Amount} moedas para calar" : $"O segredo de {deal.Persona}", [.. deal.Verbs.Select(v => new OfferUse(v, Name(v), 0, null, false))]));
        PressTips.Offers(world, npc, at, offers);
        foreach (var lead in Scenes(world, npc)) offers.Add(Of(lead.Id, "Pauta do jornal", [new OfferUse(CoverVerb, "Ouvir quem viu", 20, null, false)]));

        InteractionOffer Of(long id, string label, IReadOnlyList<OfferUse> uses) => new(Kind, id, label, [.. uses.Select(u => u.Id)], at.X, at.Y, []) { Uses = uses };
    }

    private static string Name(string verb) => verb switch
    {
        PressSecrets.Pay => "Pagar",
        PressSecrets.Refuse => "Recusar",
        PressSecrets.Report => "Denunciar",
        PressSecrets.Confront => "Confrontar",
        PressSecrets.Confess => "Contar à família e recusar",
        PressDeal.Publish => "Publicar",
        PressDeal.Guard => "Guardar o segredo",
        PressDeal.Blackmail => "Cobrar para calar",
        _ => "Vender a informação",
    };

    /// <summary><c>interact {kind:"press"}</c>: ler (<c>read:jornal</c>, com o número da edição em <paramref name="id"/>), cobrir uma pauta ou responder a uma decisão.</summary>
    internal static Result<string> Apply(WorldState world, TickContext ctx, Npc npc, long id, string verb)
    {
        if (world.PressRules is not { } rules || world.Press is not { } press) return Result<string>.Fail($"{PlayerCommands.NotFound} press: este mundo não tem jornal");
        string[] asked = verb.Split(':', 2);
        if (asked[0] == ReadVerb) return Read(world, ctx, npc, rules, press, asked.Length > 1 ? asked[1] : "", id);
        if (PressTips.Is(asked[0])) return PressTips.Apply(world, ctx, rules, npc, id, asked[0], asked.Length > 1 ? asked[1] : "");
        if (asked[0] == CoverVerb)
        {
            if (Scenes(world, npc).FirstOrDefault(l => l.Id == id) is not { } lead || rules.Outlets.FirstOrDefault(o => o.Career == world.Careers!.JobOf(npc.Id.Value)!.Career) is not { } own) return Result<string>.Fail($"{PlayerCommands.Conflict} press: nenhuma pauta aqui");
            PressTrips.Cover(world, ctx, rules, own, lead, npc);
            world.PressChanged();
            return Result<string>.Ok("Você ouviu quem viu. A matéria sai na próxima edição");
        }
        if (Deals(world, npc).FirstOrDefault(d => d.Id == id && d.Verbs.Contains(asked[0])) is not { } open) return Result<string>.Fail($"{PlayerCommands.Conflict} press: {asked[0]} indisponível agora");
        var deal = press.Deals.Find(d => d.Id == id)!;
        Npc reporter = world.FindNpc(new NpcId(deal.Reporter))!, hero = world.FindNpc(new NpcId(deal.Actor))!;
        if (!open.Victim)
        {
            if (PressSecrets.Blocked(world, rules, deal, reporter, hero, asked[0]) is { } why) return Result<string>.Fail($"{PlayerCommands.Conflict} press: {why}");
            PressSecrets.Choose(world, ctx, rules, deal, reporter, hero, asked[0]);
            return Result<string>.Ok(deal.Kind == PressDeal.Publish ? "A matéria está na mesa do editor" : deal.Kind == PressDeal.Guard ? "Você guardou o segredo" : deal.Kind == PressDeal.Blackmail ? "Você cobrou para calar" : "Você vendeu a informação");
        }
        string did = PressSecrets.Answer(world, ctx, rules, deal, reporter, hero, asked[0], ctx.OneShot($"press-answer-{deal.Id}-{ctx.CurrentMs}"));
        return Result<string>.Ok(did == PressSecrets.Pay ? "Você pagou" : did == PressSecrets.Report ? "Você denunciou a chantagem" : deal.Kind == PressDeal.Guard ? "Vai ficar calado" : "Você não pagou");
    }

    private static Result<string> Read(WorldState world, TickContext ctx, Npc npc, PressRules rules, PressLedger press, string id, long no)
    {
        if (rules.Outlets.FirstOrDefault(o => o.Id == id) is not { } outlet || outlet.Folk && !PressSystem.Folk(world, npc) || press.DeskOf(id) is not { } desk || desk.Editions.Find(e => e.No == no) is not { } edition)
            return Result<string>.Fail($"{PlayerCommands.NotFound} press: edição não existe");
        var channels = Channels(world, npc, outlet, desk);
        if (channels.Count == 0) return Result<string>.Fail($"{PlayerCommands.Conflict} press: não há onde ler {outlet.Name} aqui");
        if (Has(world, npc, outlet, edition)) return Result<string>.Ok(outlet.Name);
        if (!Free(outlet, channels))
        {
            if (!npc.TryDebitWallet(new Money(outlet.Price)).IsSuccess) return Result<string>.Fail($"{PlayerCommands.Conflict} press: falta dinheiro para comprar o jornal");
            if (PressSystem.Till(world, outlet, PressSystem.Staff(world, outlet).FirstOrDefault()) is { } till) till.CreditTreasury(new Money(outlet.Price));
            else world.FindCity(new CityId(desk.City))!.CreditTreasury(new Money(outlet.Price));
        }
        var bought = press.Bought ??= [];
        bought.Add(new PressBought(npc.Id.Value, outlet.Id, edition.No));
        bought.RemoveAll(b => press.DeskOf(b.Outlet) is not { Editions: [var oldest, ..] } || b.No < oldest.No);
        long tick = ctx.CurrentTick;
        PressReaders.Know(world, npc, edition.Articles[0], tick, outlet.Folk);
        if (edition.Articles[0].Fact >= 0 && PressReaders.Felt(edition.Articles[0]) is { } mood) PsycheMechanic.Feel(world, npc, tick, mood);
        foreach (var a in edition.Articles)
            if (a.Topic == "identity" && a.Who is not null && a.Actor != npc.Id.Value && world.FindNpc(new NpcId(a.Actor)) is { } hero && !DoubleLife.Knows(world, hero, npc)) DoubleLife.Learn(world, ctx, hero, npc, $"leu em {outlet.Name}", keep: true);
        world.PressChanged();
        return Result<string>.Ok(outlet.Name);
    }
}
