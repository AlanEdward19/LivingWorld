using System.Globalization;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Phones;

/// <summary>#1366: o que se faz pelo celular (interação <c>phone</c>): mandar mensagem e dinheiro a quem se conhece, responder, pagar conta, procurar vaga, sair do emprego, alugar e entregar a
/// moradia. O celular não tem regra própria de trabalho, conta nem casa: chama as do motor. Só mostra e só alcança quem a pessoa conhece.</summary>
public static class PhoneWork
{
    public const string Kind = "phone";
    private const string MoneyKind = "money";
    private const string Yes = "yes", No = "no";

    public static PhoneCatalog? CatalogOf(WorldState world) => world.ObjectCatalog?.Phone;

    internal static bool Has(WorldState world, PhoneCatalog catalog, Npc npc) => npc.IsAlive && npc.AgeYears(world.CurrentDate) >= catalog.MinAgeYears;

    private static double Affection(WorldState world, Npc from, Npc to) =>
        world.Relationships.TryGetValue(new LivingWorld.Domain.Population.Family.RelationshipKey(from.Id, to.Id), out var bond) ? bond.Affection : 0;

    /// <summary>Os contatos: quem mora junto e quem se conhece, vivos e com celular; os de casa primeiro, depois os mais queridos.</summary>
    internal static List<Npc> Contacts(WorldState world, PhoneCatalog catalog, Npc npc)
    {
        var known = new SortedSet<long>();
        if (npc.Household is { } hid && world.FindHousehold(hid) is { } home)
            foreach (var member in home.Members) known.Add(member.Value);
        foreach (var bond in world.RelationshipsFrom(npc.Id) ?? []) known.Add(bond.To.Value);
        known.Remove(npc.Id.Value);
        return known.Select(id => world.FindNpc(new NpcId(id))).OfType<Npc>().Where(n => Has(world, catalog, n))
            .OrderByDescending(n => n.Household is not null && n.Household == npc.Household).ThenByDescending(n => Affection(world, npc, n)).ThenBy(n => n.Id.Value).ToList();
    }

    /// <summary>Lê e responde agora: acordado, livre e fora do trabalho.</summary>
    private static bool Reads(WorldState world, Npc npc) => npc.CurrentAction != Domain.Behavior.ActionType.Sleep && npc.ControlledAction != Domain.Behavior.ActionType.Sleep
        && !Fainting.Down(npc) && !world.IsHeld(npc.Id) && !CareerWork.IsAway(world, npc);

    /// <summary>Por que esta mensagem não sai agora (nulo = sai).</summary>
    internal static string? CannotSend(WorldState world, PhoneMessage message, Npc from, Npc to, long nowMs)
    {
        if (message.Visit && !LeaseRules.MayInvite(world, from, to)) return "convite para casa entre adulto e menor só na família";
        if (Affection(world, to, from) < message.AffectionMin) return $"{to.GivenName} ainda não é próximo o bastante para isso".Replace("próximo", Gendered.Pick("próximo", "próxima", to.Sex));
        if (world.Careers?.Phone is { } notes)
            for (int i = notes.Count - 1; i >= 0; i--)
                if (notes[i] is var n && n.From == from.Id.Value && n.To == to.Id.Value && n.Kind == message.Id && nowMs - n.SentMs < message.CooldownMin * (long)WorldMillis.PerHour / 60)
                    return $"você já mandou isso; espere {Math.Max(1, (int)Math.Ceiling((message.CooldownMin * (long)WorldMillis.PerHour / 60 - (nowMs - n.SentMs)) / (double)WorldMillis.PerHour))} h";
        return null;
    }

    private static PhoneNote Write(WorldState world, PhoneCatalog catalog, Npc from, Npc to, string kind, string text, long amount, long nowMs)
    {
        var ledger = world.CareersLedger();
        var notes = ledger.Phone ??= [];
        var note = new PhoneNote { Id = ++ledger.NextPhone, From = from.Id.Value, To = to.Id.Value, Kind = kind, Text = text, Amount = amount, SentMs = nowMs };
        notes.Add(note);
        if (notes.Count > catalog.KeepMessages) notes.RemoveRange(0, notes.Count - catalog.KeepMessages);
        if (to.ControllerId is not null && CareerWork.CatalogOf(world) is { } careers) // o aviso na tela de quem recebe
            CareerWork.Notify(world, ledger, careers, nowMs, to, amount > 0 ? "phone-money" : "phone", $"{catalog.Name}: {from.GivenName}: {text}", amount, null);
        world.CareersChanged();
        return note;
    }

    /// <summary>A resposta de quem recebeu: a vontade dele pesa nos termos do dado e o sorteio é do mundo. Sim e não têm efeito nos dois.</summary>
    private static string Settle(WorldState world, TickContext ctx, SocialCatalog social, PhoneMessage message, Npc from, Npc to, bool yes, long nowMs)
    {
        if (yes && message.Visit && !Visits.SeekOut(world, ctx, to, from, message.Id, double.MaxValue, nowMs))
            return "Agora não consigo ir. Fica para outra hora!"; // quer, mas não dá (é noite, está de saída, você não está em casa): sem efeito
        SocialInteractions.ApplyEffects(world, yes ? message.Effects : message.Refused, from, to, 1, nowMs, $"phone:{message.Id}");
        SocialInteractions.NoteContact(world, from, to, nowMs);
        var lines = yes ? message.Yes : message.No;
        int pick = (int)(world.Rng.OneShot($"phone-line-{from.Id.Value}-{to.Id.Value}-{nowMs}").NextDouble() * lines.Count);
        return SocialInteractions.Format(lines[Math.Min(pick, lines.Count - 1)], from.GivenName, to.GivenName, 0, null);
    }

    private static bool Wants(WorldState world, SocialCatalog social, PhoneMessage message, Npc from, Npc to, long nowMs) =>
        world.Rng.OneShot($"phone-{message.Id}-{from.Id.Value}-{to.Id.Value}-{nowMs}").NextDouble() * 100 < SocialInteractions.EvaluateAccept(world, social, message.Accept, from, to, nowMs).Chance;

    /// <summary>Faz o que o jogador pediu no celular; devolve o desfecho e o texto.</summary>
    internal static Result<(string Outcome, string Text)> Do(WorldState world, TickContext ctx, Npc npc, string verb)
    {
        static Result<(string, string)> Fail(string why) => Result<(string, string)>.Fail(why.StartsWith(PlayerCommands.Conflict, StringComparison.Ordinal) ? why : $"{PlayerCommands.Conflict} {why}");
        static Result<(string, string)> Done(string? why, string text) => why is null ? Result<(string, string)>.Ok(("done", text)) : Fail(why);
        if (CatalogOf(world) is not { } catalog || SocialInteractions.CatalogOf(world) is not { } social) return Fail("não há celular neste mundo");
        if (!Has(world, catalog, npc)) return Fail($"celular só a partir de {catalog.MinAgeYears} anos");
        long nowMs = world.CurrentDate.TotalMilliseconds;
        var parts = verb.Split(':');
        long Number(int i) => parts.Length > i && long.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out long n) ? n : -1;
        Npc? Contact(int i) => Contacts(world, catalog, npc).Find(n => n.Id.Value == Number(i));
        switch (parts[0])
        {
            case "message" when parts.Length == 3: // message:<pessoa>:<mensagem>
                if (Contact(1) is not { } friend) return Fail("essa pessoa não está nos seus contatos");
                if (catalog.Find(parts[2]) is not { } message) return Fail("mensagem desconhecida");
                if (CannotSend(world, message, npc, friend, nowMs) is { } wait) return Fail(wait);
                var note = Write(world, catalog, npc, friend, message.Id, SocialInteractions.Format(message.Text, npc.GivenName, friend.GivenName, 0, null), 0, nowMs);
                if (friend.ControllerId is not null || !Reads(world, friend)) return Done(null, $"Mensagem enviada. {friend.GivenName} ainda não viu.");
                Answer(world, ctx, social, message, note, npc, friend, nowMs);
                return Done(null, $"{friend.GivenName}: {note.Reply}");
            case "answer" when parts.Length == 3 && parts[2] is Yes or No: // answer:<nota>:yes|no
                if (world.Careers?.Phone?.Find(n => n.Id == Number(1)) is not { Reply: null } asked || asked.To != npc.Id.Value || catalog.Find(asked.Kind) is not { } kind) return Fail("essa mensagem já foi respondida");
                if (world.FindNpc(new NpcId(asked.From)) is not { IsAlive: true } sender) return Fail("não há mais a quem responder");
                asked.Reply = kind.Visit && parts[2] == Yes ? "Combinado, passo aí." : Settle(world, ctx, social, kind, sender, npc, parts[2] == Yes, nowMs);
                asked.ReplyMs = nowMs;
                world.CareersChanged();
                return Done(null, asked.Reply);
            case "send" when parts.Length == 3: // send:<pessoa>:<moedas>
                if (Contact(1) is not { } payee) return Fail("essa pessoa não está nos seus contatos");
                if (Number(2) is not (> 0 and var amount)) return Fail("diga quantas moedas");
                if (amount > catalog.MaxTransfer) return Fail($"cada envio vai até {catalog.MaxTransfer} moedas");
                if (!npc.TryDebitWallet(new Money(amount)).IsSuccess) return Fail($"faltam {amount - npc.Wallet.Amount} moedas");
                payee.CreditWallet(new Money(amount));
                SocialInteractions.NoteContact(world, npc, payee, nowMs);
                Write(world, catalog, npc, payee, MoneyKind, $"Enviou {amount} moedas", amount, nowMs);
                return Done(null, $"{amount} moedas para {payee.GivenName}.");
            case "pay" when parts.Length == 2:
                var paid = CareerWork.PayBill(world, ctx, npc, parts[1], nowMs);
                return paid.IsSuccess ? Done(null, paid.Value!) : Fail(paid.Error!);
            case "search" when parts.Length == 1:
                if (CareerWork.CatalogOf(world) is null) return Fail("não há vagas anunciadas neste mundo");
                CareerWork.Search(world, npc, nowMs, notify: false);
                int found = CareerWork.Vacancies(world, npc).Count;
                return Done(null, found == 0 ? "Nenhuma vaga aberta para você agora." : $"{found} {(found == 1 ? "vaga aberta" : "vagas abertas")}.");
            case "quit" when parts.Length == 1:
                if (world.Careers?.JobOf(npc.Id.Value) is null) return Fail("você não tem emprego para deixar");
                CareerWork.Quit(world, ctx, npc);
                return Done(null, "Você pediu demissão. A vaga abriu para outra pessoa.");
            case "rent" when parts.Length == 2:
                return Done(RentalWork.Sign(world, npc, Number(1), nowMs), "Contrato assinado: vocês se mudaram.");
            case "leave" when parts.Length == 1:
                if (RentalWork.WhyNotLeave(world, npc) is { } stays) return Fail(stays);
                var harm = npc.Household is { } hid && world.FindHousehold(hid) is { } home ? PlayerOrders.SaleHarm(world, npc, home) : null; // como vender a casa: tira o teto de todos
                if (harm is not null && PlayerOrders.Refusal(world, ctx, npc, harm, "não entrega as chaves") is { } no) return Result<(string, string)>.Fail(no);
                var left = RentalWork.Leave(world, npc);
                if (left is null && harm is not null) PlayerOrders.Objection(world, ctx, npc, harm);
                return Done(left, "Chaves entregues. O aluguel parou, e vocês estão sem teto até achar outro lugar.");
            default:
                return Fail("o celular não faz isso");
        }
    }

    private static void Answer(WorldState world, TickContext ctx, SocialCatalog social, PhoneMessage message, PhoneNote note, Npc from, Npc to, long nowMs)
    {
        note.Reply = Settle(world, ctx, social, message, from, to, Wants(world, social, message, from, to, nowMs), nowMs);
        note.ReplyMs = nowMs;
        world.CareersChanged();
    }

    /// <summary>De hora em hora: responde o que ficou esperando (quem dormia ou trabalhava viu a mensagem) e, na hora do hábito, quem ninguém conduz e sente falta de gente escreve a alguém.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, long nowMs, int hourOfDay)
    {
        if (CatalogOf(world) is not { } catalog || SocialInteractions.CatalogOf(world) is not { } social) return;
        if (world.Careers?.Phone is { } notes)
            foreach (var note in notes.ToList())
                if (note.Reply is null && catalog.Find(note.Kind) is { } waiting && world.FindNpc(new NpcId(note.To)) is { IsAlive: true, ControllerId: null } reader && Reads(world, reader)
                    && world.FindNpc(new NpcId(note.From)) is { IsAlive: true } writer)
                    Answer(world, ctx, social, waiting, note, writer, reader, nowMs);

        if (catalog.Habit is not { } habit || hourOfDay != habit.Hour || catalog.Find(habit.Message) is not { } message) return;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.ControllerId is not null || npc.ExtraNeeds is null || !Has(world, catalog, npc) || !Reads(world, npc) || !(HomeLife.Value(world, npc, habit.Need, nowMs) < habit.Below)) continue;
            Npc? best = null;
            double most = message.AffectionMin;
            foreach (var bond in world.RelationshipsFrom(npc.Id) ?? [])
            {
                if (bond.Affection < most || world.FindNpc(bond.To) is not { } friend || !Has(world, catalog, friend) || friend.Household is not null && friend.Household == npc.Household || message.Visit && !LeaseRules.MayInvite(world, npc, friend)) continue;
                if (best is not null && bond.Affection == most && friend.Id.Value > best.Id.Value || SocialInteractions.HoursSinceContact(world, npc, friend, nowMs) < habit.QuietHours) continue;
                (best, most) = (friend, bond.Affection);
            }

            if (best is null) continue;
            if (best.ControllerId is null) { if (Reads(world, best)) Settle(world, ctx, social, message, npc, best, Wants(world, social, message, npc, best, nowMs), nowMs); }
            else if (CannotSend(world, message, npc, best, nowMs) is null)
            {
                SocialInteractions.NoteContact(world, npc, best, nowMs); // o intervalo do hábito vale também para quem escreve a quem joga
                Write(world, catalog, npc, best, message.Id, SocialInteractions.Format(message.Text, npc.GivenName, best.GivenName, 0, null), 0, nowMs);
            }
        }
    }
}
