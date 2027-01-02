using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#165: por que o corpo do jogador não sai de onde está, como o cliente mostra. <c>Kind</c>: <c>awaiting</c> (à espera da corte),
/// <c>sentence</c> (cumprindo pena), <c>asylum</c>, <c>hidden</c> (banido que voltou) ou <c>captive</c> (sequestrado). <c>UntilMs</c> e
/// <c>RemainingMs</c>: quando acaba e quanto falta, em ms de mundo; nulos sem prazo. <c>Progress</c>: 0..1 do prazo já cumprido.</summary>
public sealed record CustodyView(string Kind, string Text, long? UntilMs, long? RemainingMs, double Progress);

/// <summary>#165: o jogador sob custódia (cadeia, asilo, esconderijo ou cativeiro): a ordem que o tiraria dali é recusada com o motivo e o
/// prazo, dentro da cela ele anda, e o que a corte dá a qualquer pessoa (fiança, apelação, perdão, entregar-se) ele pede pela oferta
/// <see cref="Kind"/>. Só vale para quem é conduzido: os outros presos seguem a rotina do motor (<c>CourtCustody.Hold</c>).</summary>
public static class PlayerCustody
{
    public const string Kind = "custody";
    public const string BailVerb = "bail", AppealVerb = "appeal", PardonVerb = "pardon", SurrenderVerb = "surrender";

    /// <summary>A cela: a célula onde a pessoa está presa e as vizinhas (3 × 3 células de 1,5 m).</summary>
    private const int CellRadius = 1;

    private readonly record struct Hold(CellCoord Cell, bool WholeBuilding, Custody? Court);

    private static Hold? HoldOf(WorldState world, Npc npc)
    {
        if (world.Crime is not { AnyHeld: true } crime || LivingWorld.Simulation.Fire.FireRescue.Opened(world, npc.Id)) return null; // #1338: a cela aberta por causa do fogo
        if (crime.CaptivityOf(npc.Id.Value) is { } captive) return new Hold(new CellCoord(captive.HoldX, captive.HoldY), false, null);
        return crime.Court?.CustodyOf(npc.Id.Value) is { } held
            ? new Hold(new CellCoord(held.X, held.Y), held.Kind is CustodyKind.Hidden or CustodyKind.Asylum, held) : null;
    }

    /// <summary>Quem ninguém conduz fica parado na célula; quem é conduzido anda pela cela (asilo e esconderijo: pelo prédio todo).</summary>
    internal static bool KeepsIn(WorldState world, Npc npc, CellCoord to) => HoldOf(world, npc) is not { } hold || Inside(world, hold, to);

    private static bool Inside(WorldState world, Hold hold, CellCoord to) =>
        Math.Max(Math.Abs(to.X - hold.Cell.X), Math.Abs(to.Y - hold.Cell.Y)) <= CellRadius
        || hold.WholeBuilding && PlayerGround.At(world, hold.Cell) is { } home && PlayerGround.At(world, to)?.Building.Id == home.Building.Id;

    /// <summary>Por que o passo a <paramref name="to"/> não vale para o corpo conduzido, ou nulo.</summary>
    internal static string? LeaveRefusal(WorldState world, Npc npc, CellCoord to) =>
        npc.ControllerId is not null && HoldOf(world, npc) is { } hold && !Inside(world, hold, to) ? Refused(world, npc) : null;

    /// <summary>O andar para fora da cela, quando o corpo já está na beira dela e nenhum dos dois eixos do rumo fica dentro.</summary>
    internal static string? WalkRefusal(WorldState world, Npc npc, int dx, int dy)
    {
        if (npc.ControllerId is null || HoldOf(world, npc) is not { } hold) return null;
        var at = PlayerGround.PoseOf(world, npc);
        bool Leaves(int x, int y) => (x != 0 || y != 0) && !Inside(world, hold, new CellCoord(at.X + x, at.Y + y));
        int sx = Math.Sign(dx), sy = Math.Sign(dy);
        return Leaves(sx, sy) && (sx == 0 || Leaves(sx, 0)) && (sy == 0 || Leaves(0, sy)) ? Refused(world, npc) : null;
    }

    /// <summary>A ação que não cabe a quem está preso: trabalhar, comprar, comer por conta própria (quem paga por ele o alimenta)...</summary>
    internal static string? ActRefusal(WorldState world, Npc npc, ActionType? action) =>
        action is null or ActionType.Idle or ActionType.Sleep or ActionType.Cry || HoldOf(world, npc) is null ? null : Refused(world, npc);

    /// <summary>A interação que o tiraria dali ou que não há numa cela. Conversar, bater em quem está junto, os pedidos à corte e
    /// responder a uma proposta (#955) valem.</summary>
    internal static string? InteractRefusal(WorldState world, Npc npc, string kind) =>
        HoldOf(world, npc) is { } hold && !Allows(hold, kind) ? Refused(world, npc) : null;

    private static bool Allows(Hold hold, string kind) => kind is Kind or PlayerInteractions.WillKind or "queue" or "person" or DialogueOffers.Kind or LifeOffers.Kind or Favors.FavorBook.Kind
        || hold.WholeBuilding && kind is "object" or "stock" or "bed" or "item" or "stairs" or "elevator";

    private static string Refused(WorldState world, Npc npc) => $"{PlayerCommands.Conflict} {View(world, npc)!.Text}: não dá para sair daqui";

    /// <summary>Como a pessoa está quando não sai dali ("preso", "sequestrada"...), para a frase que recusa; nulo para quem está livre.</summary>
    internal static string? WordOf(WorldState world, Npc npc) => HoldOf(world, npc) is not { } hold ? null : hold.Court switch
    {
        null => Gendered.Pick("sequestrado", "sequestrada", npc.Sex),
        { Kind: CustodyKind.Asylum } => "no asilo",
        { Kind: CustodyKind.Hidden } => Gendered.Pick("escondido", "escondida", npc.Sex),
        _ => Gendered.Pick("preso", "presa", npc.Sex),
    };

    /// <summary>O estado de quem está preso para a tela, ou nulo para quem está livre.</summary>
    public static CustodyView? View(WorldState world, Npc npc)
    {
        if (HoldOf(world, npc) is not { } hold) return null;
        string Of(string male, string female) => Gendered.Pick(male, female, npc.Sex);
        if (hold.Court is not { } held) return new CustodyView("captive", $"{Of("Sequestrado", "Sequestrada")} — à espera do resgate ou de uma chance de fuga", null, null, 0);
        var crime = world.Crime!.Cases.Find(c => c.Id == held.CaseId);
        string why = crime is null ? "" : " por " + CrimeText(crime.Kind);
        long now = world.CurrentDate.TotalMilliseconds;
        long? until = held.UntilTick is { } tick ? tick * WorldMillis.PerHour : held.Kind == CustodyKind.Awaiting ? NextCourtMs(world, npc) : null;
        long? left = until is { } end ? Math.Max(0, end - now) : null;
        long start = held.StartTick * WorldMillis.PerHour;
        double progress = until is { } stop && stop > start ? Math.Clamp((now - start) / (double)(stop - start), 0, 1) : 0;
        string term = left is { } ms ? Term(world, ms) : "";
        return held.Kind switch
        {
            CustodyKind.Awaiting => new("awaiting", $"{Of("Preso", "Presa")}{why} — julgamento em {term}", until, left, progress),
            CustodyKind.Sentence => new("sentence", $"{Of("Preso", "Presa")}{why} — faltam {term} de pena", until, left, progress),
            CustodyKind.Asylum => new("asylum", $"No asilo — vale por mais {term}", until, left, progress),
            _ => new("hidden", $"{Of("Escondido", "Escondida")} na casa da família — fora dela a guarda {Of("o", "a")} reconhece", null, null, 0),
        };
    }

    private static string CrimeText(CrimeKind kind) => kind switch
    {
        CrimeKind.Theft => "furto",
        CrimeKind.Assault => "agressão",
        CrimeKind.DomesticAssault => "violência em casa",
        CrimeKind.Kidnapping => "sequestro",
        CrimeKind.SexualAssault => "violência sexual",
        CrimeKind.Damage => "dano",
        CrimeKind.Escape => "fuga",
        CrimeKind.Infanticide => "infanticídio",
        CrimeKind.EndedPregnancy => "aborto",
        _ => "homicídio",
    };

    private static string Term(WorldState world, long ms)
    {
        long hours = (ms + WorldMillis.PerHour - 1) / WorldMillis.PerHour, days = hours / world.Calendar.HoursPerDay;
        long year = world.Calendar.HoursPerYear / world.Calendar.HoursPerDay;
        if (days >= 2 * year) return $"{days / year} anos"; // #1023: a pena longa
        return days >= 2 ? $"{days} dias" : hours <= 1 ? "1 hora" : $"{hours} horas";
    }

    private static long CourtPeriod(WorldState world) =>
        world.CurrentDate.TotalHours / world.Calendar.HoursPerDay / Math.Max(1, world.CrimeRules!.Justice.CourtEveryDays);

    /// <summary>Quando a próxima corte julga: na virada do dia dela ou, com a ronda da guarda (#1020), na hora da corte. O fora da lei que voltou é julgado sempre na virada
    /// do dia.</summary>
    private static long NextCourtMs(WorldState world, Npc npc)
    {
        long every = Math.Max(1, world.CrimeRules!.Justice.CourtEveryDays) * (long)world.Calendar.HoursPerDay;
        long hour = world.Crime?.Court?.OutlawOf(npc.Id.Value) is null && CivicDuty.Rules(world) is { } patrol ? patrol.CourtHour : 0, now = world.CurrentDate.TotalHours;
        return (now < hour ? hour : ((now - hour) / every + 1) * every + hour) * WorldMillis.PerHour;
    }

    /// <summary>O que o corpo alcança quando está preso: só o que cabe ali, mais os pedidos à corte (por último: nunca a ação principal do E).</summary>
    internal static IReadOnlyList<InteractionOffer> Offers(WorldState world, Npc npc, List<InteractionOffer> offers)
    {
        if (HoldOf(world, npc) is not { } hold) return offers;
        offers.RemoveAll(o => !Allows(hold, o.Kind));
        var asks = Asks(world, npc, hold.Court);
        if (asks.Count > 0)
            offers.Add(new InteractionOffer(Kind, npc.Id.Value, View(world, npc)!.Text, asks.ConvertAll(a => a.Id), npc.CurrentLocation.X, npc.CurrentLocation.Y, []) { Uses = asks });
        return offers;
    }

    private static CrimeCase? OpenCase(WorldState world, Custody? held) =>
        held is { Kind: CustodyKind.Awaiting } ? world.Crime!.Cases.Find(c => c.Id == held.CaseId && !c.Closed) : null;

    private static List<OfferUse> Asks(WorldState world, Npc npc, Custody? held)
    {
        var asks = new List<OfferUse>();
        void Ask(string verb, string text) => asks.Add(new OfferUse(verb, text, 0, null, false));
        if (OpenCase(world, held) is { } crime && world.Crime!.Court!.OutlawOf(npc.Id.Value) is null)
        {
            if (crime.Kind is not (CrimeKind.Homicide or CrimeKind.Infanticide)) Ask(BailVerb, $"Pagar a fiança ({CourtCustody.BailOf(world, crime)} moedas, devolvidas no julgamento)");
            if (crime.Appeal is null && CourtSession.CanAppeal(crime)) Ask(AppealVerb, "Avisar que vai apelar, se for condenação");
        }
        if (held is { Kind: CustodyKind.Hidden }) Ask(PardonVerb, "Pedir perdão à corte");
        if (held is { Kind: CustodyKind.Hidden or CustodyKind.Asylum }) Ask(SurrenderVerb, "Entregar-se à guarda");
        return asks;
    }

    internal static Result<InteractionResult> Apply(WorldState world, TickContext ctx, Npc npc, string verb)
    {
        Result<InteractionResult> Fail(string why) => Result<InteractionResult>.Fail($"{PlayerCommands.Conflict} {why}");
        Result<InteractionResult> Done(string outcome, string note, long coin = 0) =>
            Result<InteractionResult>.Ok(new InteractionResult(Kind, npc.Id.Value, verb, 0, coin, outcome, note));
        if (HoldOf(world, npc)?.Court is not { } held || !Asks(world, npc, held).Exists(a => a.Id == verb)) return Fail("custody: não há esse pedido agora");
        switch (verb)
        {
            case BailVerb:
                var crime = OpenCase(world, held)!;
                long bail = CourtCustody.BailOf(world, crime);
                // a família responde uma vez por dia; quem tem a moeda no bolso não depende dela
                if (npc.Wallet.Amount < bail && !CourtCustody.FamilyWouldPay(world, npc, crime.Kind, bail, ctx.OneShot($"player-bail-{npc.Id.Value}-{ctx.CurrentTick / world.Calendar.HoursPerDay}")))
                    return Fail($"faltam {bail - npc.Wallet.Amount} moedas para a fiança e hoje ninguém da família paga");
                return CourtCustody.PayBail(world, ctx, npc, crime, npc.Wallet.Amount >= bail ? npc : CourtCustody.PayerOf(world, npc, bail, crime.Kind)!, bail)
                    ? Done("done", $"A fiança de {bail} moedas foi paga: volta a quem pagou no julgamento", bail) : Fail("a cidade não aceitou a fiança");
            case AppealVerb:
                OpenCase(world, held)!.Appeal = true;
                return Done("done", "Se a sentença for cadeia ou mais, outra pessoa julga de novo");
            case PardonVerb:
                // o mesmo pedido que a família faz: a resposta é uma por corte
                return CourtSession.Petition(world, ctx, npc, ctx.OneShot($"player-pardon-{npc.Id.Value}-{CourtPeriod(world)}"))
                    ? Done("done", "A corte perdoou: pode voltar a viver na cidade") : Done("refused", "A corte recusou o perdão; dá para pedir de novo depois do próximo julgamento");
            default:
                var kind = world.Crime!.Court!.OutlawOf(npc.Id.Value)?.Kind ?? world.Crime.Cases.Find(c => c.Id == held.CaseId)?.Kind ?? CrimeKind.Theft;
                return CourtCustody.Arrest(world, ctx, npc, held.CaseId, Justice.KindName(kind), "entregou-se")
                    ? Done("done", "A guarda leva até a cela, à espera da corte") : Fail("não há guarda a quem se entregar");
        }
    }
}
