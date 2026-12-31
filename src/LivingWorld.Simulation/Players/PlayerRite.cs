using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#208: o que o jogador lê do ritual que toca o corpo dele. <c>AtMs</c>: quando saíram, começaram ou acabaram; <c>Outcome</c>: como
/// acabou (o <c>como</c> de <c>RiteHeld</c>), nulo enquanto anda.</summary>
public sealed record RiteNote(string Text, long AtMs, string? Outcome);

/// <summary>#208: o ritual para quem é conduzido, pela mesma regra dos outros (<see cref="PossessionTreatment"/>). O corpo que concluiu que
/// alguém está possuído só chama quem trate se o jogador pedir, com a paga e o material dele; o corpo tido por possuído recusa o ritual que
/// vem ou que já começou, e recusar é conduta que se estranha.</summary>
public static class PlayerRite
{
    public const string Kind = "rite";
    public const string SeekVerb = "seek", RefuseVerb = "refuse";

    internal static void Offers(WorldState world, Npc npc, List<InteractionOffer> offers)
    {
        if (world.Possession is not { } book || PossessionTreatment.RulesOf(world) is not { } rules) return;
        var at = npc.CurrentLocation;
        void Add(long id, string label, string verb, string text) =>
            offers.Add(new InteractionOffer(Kind, id, label, [verb], at.X, at.Y, []) { Uses = [new OfferUse(verb, text, 0, null, false)] });
        if (Ongoing(book, npc) is { } mine) Add(npc.Id.Value, "Ritual", RefuseVerb, $"Recusar o ritual de {Name(world, npc, mine.Healer)}");
        foreach (var s in book.Suspicions)
            if (s.Observer == npc.Id.Value && Suspect(world, npc, s) is { } body)
                Add(s.Body, PossessorLore.NameFor(world, npc, body), SeekVerb, $"Chamar quem trate {PossessorLore.NameFor(world, npc, body)}" + (rules.Fee > 0 ? $" (paga: {rules.Fee} moedas)" : ""));
    }

    private static RiteCase? Ongoing(PossessionLedger book, Npc body) => book.CaseOf(body.Id.Value) is { Stage: not RiteStage.Waiting } rite ? rite : null;

    private static Npc? Suspect(WorldState world, Npc npc, Suspicion s) =>
        s.Concluded && world.FindNpc(new NpcId(s.Body)) is { IsAlive: true } body && body.City == npc.City && PossessionTreatment.Possessed(world, body) ? body : null;

    internal static Result<InteractionResult> Apply(WorldState world, TickContext ctx, Npc npc, long id, string verb)
    {
        Result<InteractionResult> Say(string outcome, string note) => Result<InteractionResult>.Ok(new InteractionResult(Kind, id, verb, 0, 0, outcome, note));
        var gone = Result<InteractionResult>.Fail($"{PlayerCommands.Conflict} rite: não há isso a fazer agora");
        if (world.Possession is not { } known || PossessionTreatment.RulesOf(world) is not { } rules) return gone;
        long now = world.CurrentDate.TotalMilliseconds;
        if (verb == RefuseVerb)
        {
            if (id != npc.Id.Value || Ongoing(known, npc) is null) return gone;
            var refused = world.PossessionBook().CaseOf(id)!;
            var healer = refused.Stage == RiteStage.Holding ? world.FindNpc(new NpcId(refused.Healer)) : null;
            PossessionTreatment.End(world, ctx, rules, refused, PossessionTreatment.Declined, now);
            PossessionWitness.OnGap(world, ctx, npc, world.Players.Possession.OffRoutineDeviation, healer, PossessionManner.Order);
            return Say("done", NoteFor(world, npc)!.Text);
        }

        if (verb != SeekVerb || known.Suspicions.Find(s => s.Observer == npc.Id.Value && s.Body == id) is not { } belief || Suspect(world, npc, belief) is not { } body) return gone;
        string name = PossessorLore.NameFor(world, npc, body);
        if (PossessionTreatment.Jailed(world, body) && !RiteVisits.LetsIn(world, body)) return Say("refused", $"{name} está {Gendered.Pick("preso", "presa", body.Sex)}: {(RiteVisits.InCell(world, body) ? "a guarda não abre a cela de noite" : "ninguém entra para tratar")}");
        var open = known.CaseOf(id);
        if (open is { Stage: not RiteStage.Waiting }) return Say("refused", $"Já há quem trate {name}");
        if (open is { How: not null } last && last.SinceMs + rules.EveryHours * WorldMillis.PerHour is var again && again > now)
            return Say("refused", $"O último ritual por {name} foi há pouco: dá para tentar de novo em {Hours(again - now)}");
        var (best, someone) = PossessionTreatment.FindHealer(world, rules, body, npc);
        if (!someone) return Say("refused", "Ninguém na cidade sabe tratar isso");
        if (best is not null && PossessionTreatment.Short(world, rules, npc, best) is { } lacking)
            return Say("refused", lacking == PossessionTreatment.NoPay ? $"Faltam {rules.Fee - npc.Wallet.Amount} moedas para a paga de {Name(world, npc, best.Id.Value)}" : "Falta o material que o ritual gasta");

        var book = world.PossessionBook();
        if (open is null) book.Open(open = new RiteCase { Body = id });
        open.Seeker = npc.Id.Value;
        open.Asked = true;
        PossessionTreatment.Call(world, ctx, rules, open, npc, body, now);
        return open.Stage == RiteStage.Going ? Say("going", NoteFor(world, npc)!.Text) : Say("later", $"Quem sabe tratar está sem tempo agora: vai até {name} assim que puder");
    }

    /// <summary>O ritual em que este corpo está (tratado, ou quem o pediu), ou como acabou o da última hora; nulo fora disso.</summary>
    public static RiteNote? NoteFor(WorldState world, Npc npc)
    {
        if (world.Possession?.Rites is not { } rites) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        RiteCase? best = null;
        foreach (var rite in rites)
            if ((rite.Body == npc.Id.Value || rite.Seeker == npc.Id.Value) && (rite.Stage != RiteStage.Waiting || rite.How is not null && now - rite.SinceMs <= WorldMillis.PerHour)
                && (best is null || rite.SinceMs > best.SinceMs)) best = rite;
        if (best is null) return null;

        string healer = Name(world, npc, best.Healer), body = Name(world, npc, best.Body);
        string text = best.Stage switch
        {
            RiteStage.Going => best.Body == npc.Id.Value ? $"{healer} vem fazer um ritual sobre {body}, a pedido de {Name(world, npc, best.Seeker)}" : $"{healer} vai fazer um ritual por {body}",
            RiteStage.Holding => $"{healer} começou o ritual por {body}",
            _ => best.How switch
            {
                PossessionTreatment.Strengthened => $"O ritual de {healer} deu certo: a vontade de {body} ganhou força",
                PossessionTreatment.Failed => $"O ritual de {healer} falhou: a prática não bastou, e {body} perdeu saúde e vontade",
                PossessionTreatment.Escaped => $"O ritual de {healer} não acabou: {body} não ficou até o fim",
                PossessionTreatment.NoMaterial => $"{healer} não fez o ritual: faltou o material",
                PossessionTreatment.NoPay => $"{healer} não fez o ritual: faltou a paga",
                PossessionTreatment.Declined => $"{body} recusou o ritual de {healer}",
                _ => $"O ritual de {healer} foi interrompido",
            },
        };
        return new RiteNote(text, best.SinceMs, best.How);
    }

    private static string Name(WorldState world, Npc npc, long id) => world.FindNpc(new NpcId(id)) is not { } who ? "alguém" : who.Id == npc.Id ? who.Name : PossessorLore.NameFor(world, npc, who);

    private static string Hours(long ms) => (ms + WorldMillis.PerHour - 1) / WorldMillis.PerHour is var hours && hours <= 1 ? "1 hora" : $"{hours} horas";
}
