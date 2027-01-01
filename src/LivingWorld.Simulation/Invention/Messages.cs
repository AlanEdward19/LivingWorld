using System.Globalization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Invention;

/// <summary>O recado (#187): a necessidade de uma casa só chega a quem mora longe quando alguém a leva. A pé, alguém crescido da casa por dia vai
/// no tempo do caminho e, chegando, combina o que o toque da casa quer dizer. Com um oco que se ouve longe e o código combinado, o pedido
/// chega na hora a todos ao alcance, e as casas que têm o seu repetem para as de trás. A espera é a frustração que faz inventar.
/// Consumidor causal: <c>MutualAidSystem</c>, em que só ajuda quem soube.</summary>
public static class Messages
{
    internal static SignalRules? Rules(WorldState world) => world.InventionOn ? world.InventionRules!.Signals : null;

    /// <summary>Metros de uma célula nesta escala de mapa (a do passo de referência: 1,5 m na vila, ~250 m na região).</summary>
    internal static double CellMeters(WorldState world) => world.Map.Cost.Base * 3600 * WorldScale.ReferenceWalkMps;

    internal static long Meters(WorldState world, CellCoord a, CellCoord b)
    {
        long dx = a.X - b.X, dy = a.Y - b.Y;
        return (long)(PhysicsEvaluator.ISqrt((dx * dx + dy * dy) * 10_000) / 100.0 * CellMeters(world));
    }

    /// <summary><paramref name="helper"/> sabe hoje que a casa precisa? Mora perto, ouviu nos últimos dias, ou ouve agora o pedido que a casa
    /// manda. Quem não sabe não ajuda. <paramref name="cause"/>: o evento da chegada do recado, se foi por recado.</summary>
    internal static bool Knows(WorldState world, TickContext ctx, Household house, Npc sender, Npc helper, out long? cause)
    {
        cause = null;
        if (Rules(world) is not { } rules) return true;
        if (helper.Household is not { } hid || world.FindHousehold(hid) is not { } home || home.Id == house.Id) return true;
        long meters = Meters(world, house.Location, home.Location);
        if (meters <= rules.ContactM) return true;

        var ledger = world.Invention!.Signals ??= new SignalLedger();
        long now = ctx.CurrentMs;
        int found = ledger.IndexOf(house.Id.Value, helper.Id.Value);
        if (found >= 0 && (ledger.Messages[found] is var old) && (old.ArriveMs < Fresh(world, rules, now) || (old.Lost && now >= BackMs(old))))
        {
            if (old.Lost) Wait(world, ledger, sender, now, world.Calendar.HoursPerDay * 60L, meters); // não havia ninguém lá: um dia sem resposta
            ledger.Messages.RemoveAt(found);
            ledger.Touch();
            found = -1;
        }
        if (found < 0) { Send(world, ctx, rules, ledger, house, sender, helper, home, meters); return false; }
        if (!ledger.Messages[found].Heard) return false; // a caminho, ou com quem o guarda para o ausente
        cause = ledger.Messages[found].EventId;
        return true;
    }

    private static long Fresh(WorldState world, SignalRules rules, long now) => now - WorldMillis.FromHours(rules.NewsDays * (long)world.Calendar.HoursPerDay);

    /// <summary>Quando quem mandou pode mandar de novo: o toque, logo; quem foi a pé, ao voltar.</summary>
    private static long BackMs(HelpMessage m) => m.DesignId > 0 ? m.ArriveMs : m.ArriveMs + (m.ArriveMs - m.SentMs);

    /// <summary>Uma vez por dia: o recado velho deixa de valer.</summary>
    internal static void Prune(WorldState world, long now)
    {
        if (Rules(world) is not { } rules || world.Invention!.Signals is not { Messages.Count: > 0 } ledger) return;
        long fresh = Fresh(world, rules, now);
        if (ledger.Messages.RemoveAll(m => m.ArriveMs < fresh) > 0) ledger.Touch();
    }

    /// <summary>As duas casas se sabem pelo contato do dia a dia, sem recado (sempre, sem o bloco).</summary>
    internal static bool Near(WorldState world, CellCoord a, CellCoord b) => Rules(world) is not { } rules || Meters(world, a, b) <= rules.ContactM;

    /// <summary>#1444: até quantas células vai o contato do dia a dia; nulo = sem o bloco, qualquer distância.</summary>
    internal static int? ContactCells(WorldState world) => Rules(world) is { } rules ? (int)Math.Ceiling((rules.ContactM + 1) / CellMeters(world)) : null;

    /// <summary>Quem mora em <paramref name="b"/> nota o que acontece com quem está só em <paramref name="a"/> (sempre, sem o bloco).</summary>
    internal static bool Notices(WorldState world, CellCoord a, CellCoord b) =>
        Rules(world) is not { } rules || Meters(world, a, b) <= Math.Max(rules.ContactM, rules.NoticeRangeM);

    /// <summary>A pessoa está em casa: à distância da voz dela e em mãos próprias (quem viaja, está preso ou em cativeiro não está; o banido escondido entre os seus está).</summary>
    private static bool Present(WorldState world, SignalRules rules, Npc npc, Household home) =>
        npc.IsAlive && world.Crime?.CaptivityOf(npc.Id.Value) is null && world.Crime?.Court?.AwayFromHome(npc.Id.Value) != true
        && (npc.CurrentLocation == home.Location || Meters(world, npc.CurrentLocation, home.Location) <= rules.VoiceRangeM);

    private static bool Grown(WorldState world, Npc npc) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != Domain.Population.Body.LifeStage.Child;

    /// <summary>Quem bate o toque: crescido (o jovem e o idoso também), de pé e solto (#165). O corpo que alguém conduz não bate por conta própria.</summary>
    private static bool CanStrike(WorldState world, Npc npc) =>
        npc.ControllerId is null && Grown(world, npc) && !Health.SickBehavior.IsBedridden(world, npc.Id) && !world.IsHeld(npc.Id);

    /// <summary>Quem sai com o recado: quem poderia bater e não tem de ficar em casa (#151: quem cuida de um idoso, o idoso que depende, a parida).</summary>
    private static bool CanGo(WorldState world, Npc npc) =>
        CanStrike(world, npc) && world.HouseholdCare?.IsCaregiver(npc.Id.Value) != true
        && !Population.Family.HouseholdCare.StaysHome(world, npc, world.CurrentDate.TotalHours);

    /// <summary>Alguém em casa que não seja <paramref name="except"/> e que sirva para <paramref name="fit"/>: ouvir pelo ausente, bater o toque ou sair.</summary>
    private static Npc? Someone(WorldState world, SignalRules rules, Household home, Func<WorldState, Npc, bool> fit, NpcId? except = null)
    {
        foreach (var id in home.Members)
            if (id != except && world.FindNpc(id) is { } m && Present(world, rules, m, home) && fit(world, m)) return m;
        return null;
    }

    /// <summary>A casa tem quem possa sair com o recado, mesmo que agora esteja fora.</summary>
    private static bool CanSend(WorldState world, Household house)
    {
        foreach (var id in house.Members)
            if (world.FindNpc(id) is { IsAlive: true } m && CanGo(world, m)) return true;
        return false;
    }

    /// <summary>A casa habitada mais perto, até <see cref="SignalRules.NoticeRangeM"/>, com alguém que possa sair: a que nota que a outra parou.</summary>
    private static Household? Noticer(WorldState world, SignalRules rules, Household house)
    {
        Household? nearest = null;
        long best = rules.NoticeRangeM;
        foreach (var other in world.Households)
        {
            if (other.Id == house.Id || other.IsEmpty || other.IsHomeless) continue;
            long meters = Meters(world, house.Location, other.Location);
            if (meters > best || (meters == best && nearest is not null && other.Id.Value > nearest.Id.Value)) continue;
            if (Someone(world, rules, other, CanGo) is null) continue;
            (nearest, best) = (other, meters);
        }
        return nearest;
    }

    /// <summary>Tempo de quem leva a pé (ms): a rota de verdade, no passo do mundo.</summary>
    private static long WalkMs(WorldState world, CellCoord from, CellCoord to)
    {
        double hours = world.StreetsOn ? Cities.Streets.StreetRoutes.CostOf(world, from, to).Cost
            : MapPathfinder.ShortestCost(world.Map, from, to) is { IsSuccess: true } cost ? cost.Value : Cities.Streets.StreetRoutes.Ticks(world, from, to);
        return Math.Max(1, (long)(hours * WorldMillis.PerHour));
    }

    private static void Send(WorldState world, TickContext ctx, SignalRules rules, SignalLedger ledger, Household house, Npc sender, Npc helper, Household home, long meters)
    {
        long now = ctx.CurrentMs;
        var path = Relay(world, rules, ledger, house, home);
        long arrive;
        int relays = 0, design = 0;
        if (path is { } heard)
        {
            (design, relays) = (heard.DesignId, heard.Relays);
            // o som cruza o caminho e cada casa bate o toque inteiro: um sinal para o que é e os que distinguem a casa
            int signs = 2;
            for (int n = world.Households.Count; n > 1; n >>= 1) signs++;
            arrive = now + Math.Max(1, heard.Meters * 1000 / rules.SoundMps + (relays + 1) * signs * 60_000L / rules.SignsPerMinute);
        }
        else
        {
            // ninguém da casa pode sair (de cama, preso, cuidando de alguém, só crianças): quem mora perto nota, vai ver e leva a notícia
            var from = CanSend(world, house) ? house : Noticer(world, rules, house);
            if (from is null) { Wait(world, ledger, sender, now, world.Calendar.HoursPerDay * 60L, meters); return; }
            long walk = from == house ? WalkMs(world, house.Location, home.Location)
                : WalkMs(world, from.Location, house.Location) + WalkMs(world, house.Location, home.Location);
            int able = 0, away = 0;
            foreach (var id in from.Members)
                if (world.FindNpc(id) is { } m && Present(world, rules, m, from) && CanGo(world, m)) able++;
            for (int i = ledger.FirstOf(house.Id.Value); i < ledger.Messages.Count && ledger.Messages[i].HouseholdId == house.Id.Value; i++)
                if (ledger.Messages[i].DesignId == 0 && now < BackMs(ledger.Messages[i])) away++; // ainda na ida ou na volta
            if (away >= able && from != home) { Wait(world, ledger, sender, now, world.Calendar.HoursPerDay * 60L, meters); return; } // ninguém livre para levar hoje
            arrive = now + walk;
            Wait(world, ledger, sender, now, 2 * walk / 60_000, meters);
        }
        long sent = ctx.LogEvent(WorldEventKind.HelpAsked, string.Create(CultureInfo.InvariantCulture,
            $"{sender.Id.Value}|{helper.Id.Value}|{house.City.Value}|{(design > 0 ? "toque" : "a-pe")}|{house.Location.X}|{house.Location.Y}|{design}|{(arrive - now) / 60_000}"), sourceSystem: InventionSystem.SystemName);
        if (design > 0) world.InventionTally.MessagesByDesign++; else world.InventionTally.MessagesOnFoot++;
        ledger.Messages.Insert(~ledger.IndexOf(house.Id.Value, helper.Id.Value), new HelpMessage(house.Id.Value, sender.Id.Value, helper.Id.Value, design, relays, now, arrive, sent));
        ledger.Touch();
        Remind(ctx, arrive, house.Id.Value, helper.Id.Value);
    }

    private static void Remind(TickContext ctx, long atMs, long house, long receiver) =>
        ctx.ScheduleEventAtMs(atMs, Population.Family.MutualAidSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"recado|{house}|{receiver}"));

    /// <summary>O recado chega: vira evento e devolve o id dele, para a decisão de quem ouviu apontar para a causa. Nulo se já não vale.
    /// Só ouve quem está em casa: o ausente recebe na volta, de quem ficou; sem ninguém lá, o recado se perde e a casa tem de mandar outro.
    /// Quem leva a pé combina o toque com quem o recebe quando uma das casas já tem com que tocar.</summary>
    internal static long? Arrive(WorldState world, TickContext ctx, HouseholdId from, Npc receiver)
    {
        if (Rules(world) is not { } rules || world.Invention!.Signals is not { } ledger) return null;
        int at = ledger.IndexOf(from.Value, receiver.Id.Value);
        if (at < 0 || ledger.Messages[at] is not { EventId: HelpMessage.Pending } message || message.ArriveMs > ctx.CurrentMs) return null;
        if (receiver.Household is not { } hid || world.FindHousehold(hid) is not { } home) return null;
        bool present = Present(world, rules, receiver, home), first = message.KeeperId < 0;
        var keeper = present || !first ? null : Someone(world, rules, home, Grown, except: receiver.Id);
        if (!present && first && keeper is null)
        {
            ledger.Messages[at] = message with { EventId = HelpMessage.Unheard };
            ledger.Touch();
            return null;
        }
        if (first && message.DesignId == 0
            && (Best(world, rules, ledger, from.Value).DesignId > 0 || Best(world, rules, ledger, hid.Value).DesignId > 0)) ledger.Agree(from.Value, hid.Value);
        if (!present)
        {
            if (keeper is not null) { ledger.Messages[at] = message with { KeeperId = keeper.Id.Value }; ledger.Touch(); }
            long again = ctx.CurrentMs + WorldMillis.PerHour; // quem ficou com o recado o dá quando o ausente chega
            if (message.ArriveMs >= Fresh(world, rules, again)) Remind(ctx, again, from.Value, receiver.Id.Value);
            return null;
        }
        long id = ctx.LogEvent(WorldEventKind.HelpHeard, string.Create(CultureInfo.InvariantCulture,
            $"{message.ReceiverId}|{message.SenderId}|{(message.DesignId > 0 ? "toque" : "a-pe")}|{message.DesignId}|{message.Relays}|{((first ? message.ArriveMs : ctx.CurrentMs) - message.SentMs) / 60_000}"),
            sourceSystem: InventionSystem.SystemName, causeEventId: message.SentEventId);
        ledger.Messages[at] = message with { EventId = id };
        ledger.Touch();
        return id;
    }

    /// <summary>As horas sem resposta pesam em quem pede, uma vez por dia por mais gente que chame: o mesmo limiar das outras frustrações
    /// decide se tenta algo novo.</summary>
    private static void Wait(WorldState world, SignalLedger ledger, Npc sender, long now, long minutes, long meters)
    {
        if (sender.AgeYears(world.CurrentDate) < world.InventionRules!.MinInventorAgeYears) return;
        minutes = ledger.NewWait(sender.Id.Value, now / WorldMillis.FromHours(world.Calendar.HoursPerDay), minutes);
        int i = ledger.MindIndex(sender.Id.Value);
        var mind = i >= 0 ? ledger.Minds[i] : new InventionMind(sender.Id.Value, 0, 0, 0, 0, FailureMode.None, null, 0);
        ledger.Put(mind with
        {
            FrustrationMinutes = (int)Math.Min(int.MaxValue / 2, mind.FrustrationMinutes + minutes),
            NeedMl = (int)Math.Clamp(Math.Max(mind.NeedMl, meters), 0, int.MaxValue / 2),
        });
    }

    /// <summary>A peça da casa que se ouve mais longe (m, já com a qualidade); 0 se não tem.</summary>
    internal static (int DesignId, long RangeM) Best(WorldState world, SignalRules rules, SignalLedger ledger, long household) =>
        ledger.Designs.Count == 0 ? default : ledger.BestOf(household, world.Invention!.Touches, () => BestByHouse(world, rules, ledger));

    private static Dictionary<long, (int DesignId, long RangeM)> BestByHouse(WorldState world, SignalRules rules, SignalLedger ledger)
    {
        var best = new Dictionary<long, (int DesignId, long RangeM)>();
        var ranges = new Dictionary<int, long>();
        foreach (var item in world.Invention!.Items)
        {
            if (item.ForSale || ledger.Designs.BinarySearch(item.DesignId) < 0) continue;
            if (!ranges.TryGetValue(item.DesignId, out long range))
                ranges[item.DesignId] = range = world.Invention.FindDesign(item.DesignId) is { } design ? PhysicsEvaluator.Sound(design.Parts, world.InventionRules!, rules).RangeM : 0;
            range = range * item.QualityPm / 1000;
            if (range > best.GetValueOrDefault(item.HouseholdId).RangeM) best[item.HouseholdId] = (item.DesignId, range);
        }
        return best;
    }

    /// <summary>O caminho do toque até a casa de destino: busca em largura pelas casas que têm uma peça e um código combinado com a anterior
    /// (a rede de muitos pontos nasce de ligar as casas, não de um item). Em cada uma, a primeira também, alguém apto tem de estar lá para bater.</summary>
    private static (int DesignId, int Relays, long Meters)? Relay(WorldState world, SignalRules rules, SignalLedger ledger, Household from, Household to)
    {
        var first = Best(world, rules, ledger, from.Id.Value);
        if (first.DesignId == 0 || Someone(world, rules, from, CanStrike) is null) return null;
        var seen = new HashSet<long> { from.Id.Value };
        var frontier = new List<(Household House, long RangeM, long Meters)> { (from, first.RangeM, 0) };
        for (int relays = 0; relays <= rules.MaxRelays && frontier.Count > 0; relays++)
        {
            var next = new List<(Household, long, long)>();
            foreach (var (house, range, meters) in frontier)
            {
                long direct = Meters(world, house.Location, to.Location);
                if (direct <= range && ledger.Shares(house.Id.Value, to.Id.Value)) return (first.DesignId, relays, meters + direct);
                foreach (long other in ledger.LinksOf(house.Id.Value))
                {
                    if (seen.Contains(other) || world.FindHousehold(new HouseholdId(other)) is not { } relay) continue;
                    long hop = Meters(world, house.Location, relay.Location);
                    var own = hop <= range ? Best(world, rules, ledger, other) : default;
                    if (own.DesignId == 0 || Someone(world, rules, relay, CanStrike) is null) continue;
                    seen.Add(other);
                    next.Add((relay, own.RangeM, meters + hop));
                }
            }
            frontier = next;
        }
        return null;
    }

    /// <summary>Todo mês: o que se combinou com casa que acabou não vale mais.</summary>
    internal static void ForgetEmptyHouses(WorldState world) =>
        world.Invention?.Signals?.ForgetCodes(id => world.FindHousehold(new HouseholdId(id)) is not { IsEmpty: false });

    /// <summary>Quem morreu não espera mais; o recado que levava ou esperava fica como estava.</summary>
    internal static void Forget(WorldState world, long npcId)
    {
        if (world.Invention?.Signals is not { } ledger) return;
        int i = ledger.MindIndex(npcId);
        if (i >= 0) { ledger.Minds.RemoveAt(i); ledger.Touch(); }
    }
}
