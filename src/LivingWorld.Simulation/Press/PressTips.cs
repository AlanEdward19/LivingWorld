using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Press;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergencies;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: quem um jogador conduz procura o jornal para contar, ou vender, o que viu ou o segredo que sabe (o próprio, inclusive). Ninguém conta por ele.</summary>
internal static class PressTips
{
    internal const string TellScene = "tell-scene", SellScene = "sell-scene", TellSecret = "tell-secret", SellSecret = "sell-secret";

    private const int NearCells = 30, Listed = 3;

    internal static bool Is(string verb) => verb is TellScene or SellScene or TellSecret or SellSecret;

    internal static void Offers(WorldState world, Npc npc, CellCoord at, List<InteractionOffer> offers)
    {
        foreach (var outlet in world.PressRules!.Outlets)
        {
            if (Desk(world, npc, outlet) is not { } desk) continue;
            int shown = 0;
            for (int i = world.Press!.Leads.Count - 1; i >= 0 && shown < Listed; i--)
                if (Seen(world.Press.Leads[i], npc, outlet) is not null)
                {
                    shown++;
                    offers.Add(Offer(world.Press.Leads[i].Id, $"{outlet.Name}: o que você viu", TellScene, SellScene, outlet, at));
                }
            foreach (var life in world.DoubleLives ?? [])
                if (Secret(world, npc, outlet, desk, life.Npc) is not null)
                    offers.Add(Offer(life.Npc, life.Npc == npc.Id.Value ? $"{outlet.Name}: dizer que {life.Name} é você" : $"{outlet.Name}: quem é {life.Name}", TellSecret, SellSecret, outlet, at));
        }
    }

    private static InteractionOffer Offer(long id, string label, string tell, string sell, PressOutlet outlet, CellCoord at)
    {
        List<OfferUse> uses = [new($"{tell}:{outlet.Id}", "Contar ao jornal", 10, null, false)];
        if (outlet.TipPay > 0) uses.Add(new($"{sell}:{outlet.Id}", "Vender ao jornal", 10, null, false));
        return new InteractionOffer(PressViews.Kind, id, label, [.. uses.Select(u => u.Id)], at.X, at.Y, []) { Uses = uses };
    }

    internal static Result<string> Apply(WorldState world, TickContext ctx, PressRules rules, Npc npc, long id, string verb, string outletId)
    {
        if (rules.Outlets.FirstOrDefault(o => o.Id == outletId) is not { } outlet || Desk(world, npc, outlet) is not { } desk) return No("não dá para falar com esse jornal daqui");
        bool sells = verb is SellScene or SellSecret;
        if (sells && outlet.TipPay == 0) return No($"{outlet.Name} não paga por informação");
        var reporter = Reporter(world, outlet, desk, npc, verb is TellSecret or SellSecret ? id : -1);
        if (reporter is null) return No("ninguém na redação agora");
        if (verb is TellScene or SellScene)
        {
            if (world.Press!.LeadOf(id) is not { } lead || Seen(lead, npc, outlet) is not { } seer) return No("o jornal já sabe disso, ou você não viu");
            if (sells && !Paid(world, outlet, reporter, npc, Math.Max(1, outlet.TipPay / 3))) return No("o jornal não tem dinheiro para pagar");
            var known = lead.Known.Find(k => k.Outlet == outlet.Id);
            if (known is null) lead.Known.Add(known = new PressKnown { Outlet = outlet.Id, Reporter = reporter.Id.Value });
            known.Stage = Math.Max(known.Stage, PressKnown.Sent);
            known.Tipped = true;
            known.Spoke |= lead.Victim == npc.Id.Value;
            if (lead.Actor >= 0 && world.FindNpc(new NpcId(lead.Actor)) is { } actor) known.Level = PressTalk.Max(known.Level, PressTalk.Shown(lead, PressTalk.Hidden(world, lead, actor), seer.Level));
            world.PressChanged();
            return Result<string>.Ok(sells ? "O jornal pagou pelo que você viu" : "O jornal anotou o que você viu");
        }

        if (Secret(world, npc, outlet, desk, id) is not { } hero) return No("o jornal não tem interesse nisso agora");
        if (sells && !Paid(world, outlet, reporter, npc, outlet.TipPay)) return No("o jornal não tem dinheiro para pagar");
        PressSecrets.Asks(world, outlet.Id, hero, npc);
        if (hero.Id == npc.Id) PressSecrets.Own(world, ctx, rules, outlet, reporter, hero); // dito por ele mesmo, não falta prova
        else PressSecrets.Clue(world, ctx, rules, outlet, reporter, hero, names: true, npc.Id.Value);
        world.PressChanged();
        return Result<string>.Ok(hero.Id == npc.Id ? "O repórter vai publicar quem é você"
            : DoubleLife.Knows(world, hero, reporter) ? "O repórter já tem como provar. Agora ele decide o que faz"
            : DoubleLife.SawIt(world, hero, npc.Id.Value) ? "O repórter anotou. Uma fonte só não basta para publicar" : "O repórter anotou, mas quem só ouviu dizer não prova");

        static Result<string> No(string why) => Result<string>.Fail($"{PlayerCommands.Conflict} press: {why}");
    }

    private static PressSeer? Seen(PressLead lead, Npc npc, PressOutlet outlet) =>
        lead.Known.Find(k => k.Outlet == outlet.Id) is { } known && (known.Tipped || known.Stage == PressKnown.Printed) ? null : lead.Seers.Find(s => s.Npc == npc.Id.Value);

    /// <summary>De quem é o segredo, se esta pessoa o sabe e o jornal se interessa: já falou do mascarado, e ainda não o ouviu dela.</summary>
    private static Npc? Secret(WorldState world, Npc npc, PressOutlet outlet, PressDesk desk, long id)
    {
        if (outlet.Folk || world.DoubleLifeOf(id) is not { Public: null } || desk.StoryOf(id) is null || world.FindNpc(new NpcId(id)) is not { IsAlive: true } hero || PressIntake.Child(world, hero)) return null;
        return (hero.Id == npc.Id || DoubleLife.Knows(world, hero, npc)) && world.Press!.ProbeOf(outlet.Id, id)?.Asked.Contains(npc.Id.Value) != true ? hero : null;
    }

    /// <summary>O jornal com quem ela pode falar agora: por telefone, na redação ou, onde um morador o faz, perto dele.</summary>
    private static PressDesk? Desk(WorldState world, Npc npc, PressOutlet outlet)
    {
        if (world.Press!.DeskOf(outlet.Id) is not { } desk || outlet.Folk && !PressSystem.Folk(world, npc)) return null;
        if (PressViews.Phone(world, npc)) return desk;
        var at = PlayerGround.PoseOf(world, npc);
        if (outlet.Voice) return world.FindNpc(new NpcId(desk.Voice)) is { IsAlive: true } voice && Scenes.Cells(at, PlayerGround.PoseOf(world, voice)) <= NearCells ? desk : null;
        return PressSystem.Till(world, outlet, PressSystem.Staff(world, outlet).FirstOrDefault()) is { } room && Scenes.Cells(at, room.Location) <= NearCells ? desk : null;
    }

    private static Npc? Reporter(WorldState world, PressOutlet outlet, PressDesk desk, Npc npc, long hero)
    {
        if (outlet.Voice) return world.FindNpc(new NpcId(desk.Voice)) is { IsAlive: true } voice && voice.Id != npc.Id && voice.Id.Value != hero ? voice : null;
        var staff = PressSystem.Staff(world, outlet).FindAll(n => n.Id != npc.Id && n.Id.Value != hero);
        return staff.Find(n => n.Id.Value == desk.StoryOf(hero)?.Reporter) ?? staff.FirstOrDefault();
    }

    private static bool Paid(WorldState world, PressOutlet outlet, Npc reporter, Npc npc, int price)
    {
        if (PressSystem.Till(world, outlet, reporter) is not { } till || till.Treasury.Amount < price * 20L || !till.TryDebitTreasury(new Money(price)).IsSuccess) return false;
        npc.CreditWallet(new Money(price));
        return true;
    }
}
