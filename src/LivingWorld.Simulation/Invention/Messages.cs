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

/// <summary>O recado (#187): a necessidade de uma casa só chega a quem mora longe quando alguém a leva. A pé, um adulto da casa por dia vai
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
        long now = ctx.CurrentMs, fresh = now - WorldMillis.FromHours(rules.NewsDays * (long)world.Calendar.HoursPerDay);
        if (ledger.Messages.RemoveAll(m => m.ArriveMs < fresh) > 0) ledger.Touch();
        int found = ledger.Messages.FindIndex(m => m.HouseholdId == house.Id.Value && m.ReceiverId == helper.Id.Value);
        if (found < 0) { Send(world, ctx, rules, ledger, house, sender, helper, home, meters); return false; }
        if (!ledger.Messages[found].Heard) return false; // a caminho
        cause = ledger.Messages[found].EventId;
        return true;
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
            int adults = 0, away = 0;
            foreach (var id in house.Members)
                if (world.FindNpc(id) is { IsAlive: true } m && world.LifeStageRules.LifeStageOf(m.AgeYears(world.CurrentDate)) == Domain.Population.Body.LifeStage.Adult
                    && !Health.SickBehavior.IsBedridden(world, m.Id)) adults++;
            foreach (var m in ledger.Messages)
                if (m.HouseholdId == house.Id.Value && m.DesignId == 0 && now < m.ArriveMs + (m.ArriveMs - m.SentMs)) away++; // ainda na ida ou na volta
            if (away >= adults) { Wait(world, ledger, sender, world.Calendar.HoursPerDay * 60L, meters); return; } // ninguém livre para levar hoje
            long walk = WalkMs(world, house.Location, home.Location);
            arrive = now + walk;
            Wait(world, ledger, sender, 2 * walk / 60_000, meters);
        }
        long sent = ctx.LogEvent(WorldEventKind.HelpAsked, string.Create(CultureInfo.InvariantCulture,
            $"{sender.Id.Value}|{helper.Id.Value}|{house.City.Value}|{(design > 0 ? "toque" : "a-pe")}|{house.Location.X}|{house.Location.Y}|{design}|{(arrive - now) / 60_000}"), sourceSystem: InventionSystem.SystemName);
        if (design > 0) world.InventionTally.MessagesByDesign++; else world.InventionTally.MessagesOnFoot++;
        ledger.Messages.Add(new HelpMessage(house.Id.Value, sender.Id.Value, helper.Id.Value, design, relays, now, arrive, sent));
        ledger.Touch();
        ctx.ScheduleEventAtMs(arrive, Population.Family.MutualAidSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"recado|{house.Id.Value}|{helper.Id.Value}"));
    }

    /// <summary>O recado chega: vira evento e devolve o id dele, para a decisão de quem ouviu apontar para a causa. Nulo se já não vale.
    /// Quem leva a pé combina o toque quando uma das casas já tem com que tocar.</summary>
    internal static long? Arrive(WorldState world, TickContext ctx, HouseholdId from, Npc receiver)
    {
        if (Rules(world) is not { } rules || world.Invention!.Signals is not { } ledger) return null;
        int at = ledger.Messages.FindIndex(m => m.HouseholdId == from.Value && m.ReceiverId == receiver.Id.Value && !m.Heard && m.ArriveMs <= ctx.CurrentMs);
        if (at < 0) return null;
        var message = ledger.Messages[at];
        if (message.DesignId == 0 && receiver.Household is { } home
            && (Best(world, rules, ledger, from.Value).DesignId > 0 || Best(world, rules, ledger, home.Value).DesignId > 0)) ledger.Agree(from.Value, home.Value);
        long id = ctx.LogEvent(WorldEventKind.HelpHeard, string.Create(CultureInfo.InvariantCulture,
            $"{message.ReceiverId}|{message.SenderId}|{(message.DesignId > 0 ? "toque" : "a-pe")}|{message.DesignId}|{message.Relays}|{(message.ArriveMs - message.SentMs) / 60_000}"),
            sourceSystem: InventionSystem.SystemName, causeEventId: message.SentEventId);
        ledger.Messages[at] = message with { EventId = id };
        ledger.Touch();
        return id;
    }

    /// <summary>As horas sem resposta pesam em quem pede: o mesmo limiar das outras frustrações decide se tenta algo novo.</summary>
    private static void Wait(WorldState world, SignalLedger ledger, Npc sender, long minutes, long meters)
    {
        if (sender.AgeYears(world.CurrentDate) < world.InventionRules!.MinInventorAgeYears) return;
        int i = ledger.MindIndex(sender.Id.Value);
        var mind = i >= 0 ? ledger.Minds[i] : new InventionMind(sender.Id.Value, 0, 0, 0, 0, FailureMode.None, null, 0);
        ledger.Put(mind with
        {
            FrustrationMinutes = (int)Math.Min(int.MaxValue / 2, mind.FrustrationMinutes + minutes),
            NeedMl = (int)Math.Clamp(Math.Max(mind.NeedMl, meters), 0, int.MaxValue / 2),
        });
    }

    /// <summary>A peça da casa que se ouve mais longe (m, já com a qualidade); 0 se não tem.</summary>
    internal static (int DesignId, long RangeM) Best(WorldState world, SignalRules rules, SignalLedger ledger, long household)
    {
        (int DesignId, long RangeM) best = default;
        if (ledger.Designs.Count == 0) return best;
        foreach (var item in world.Invention!.Items)
        {
            if (item.HouseholdId != household || item.ForSale || ledger.Designs.BinarySearch(item.DesignId) < 0 || world.Invention.FindDesign(item.DesignId) is not { } design) continue;
            long range = PhysicsEvaluator.Sound(design.Parts, world.InventionRules!, rules).RangeM * item.QualityPm / 1000;
            if (range > best.RangeM) best = (item.DesignId, range);
        }
        return best;
    }

    /// <summary>O caminho do toque até a casa de destino: busca em largura pelas casas que têm uma peça e um código combinado com a anterior
    /// (a rede de muitos pontos nasce de ligar as casas, não de um item).</summary>
    private static (int DesignId, int Relays, long Meters)? Relay(WorldState world, SignalRules rules, SignalLedger ledger, Household from, Household to)
    {
        var first = Best(world, rules, ledger, from.Id.Value);
        if (first.DesignId == 0) return null;
        var seen = new HashSet<long> { from.Id.Value };
        var frontier = new List<(Household House, long RangeM, long Meters)> { (from, first.RangeM, 0) };
        for (int relays = 0; relays <= rules.MaxRelays && frontier.Count > 0; relays++)
        {
            var next = new List<(Household, long, long)>();
            foreach (var (house, range, meters) in frontier)
            {
                long direct = Meters(world, house.Location, to.Location);
                if (direct <= range && ledger.Shares(house.Id.Value, to.Id.Value)) return (first.DesignId, relays, meters + direct);
                foreach (var code in ledger.Codes)
                {
                    long other = code.HouseA == house.Id.Value ? code.HouseB : code.HouseB == house.Id.Value ? code.HouseA : -1;
                    if (other < 0 || seen.Contains(other) || world.FindHousehold(new HouseholdId(other)) is not { } relay) continue;
                    long hop = Meters(world, house.Location, relay.Location);
                    var own = hop <= range ? Best(world, rules, ledger, other) : default;
                    if (own.DesignId == 0) continue;
                    seen.Add(other);
                    next.Add((relay, own.RangeM, meters + hop));
                }
            }
            frontier = next;
        }
        return null;
    }

    /// <summary>Quem morreu não espera mais; o recado que levava ou esperava fica como estava.</summary>
    internal static void Forget(WorldState world, long npcId)
    {
        if (world.Invention?.Signals is not { } ledger) return;
        int i = ledger.MindIndex(npcId);
        if (i >= 0) { ledger.Minds.RemoveAt(i); ledger.Touch(); }
    }
}
