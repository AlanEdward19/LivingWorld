using System.Globalization;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#455: uma fala que o jogador pode escolher na conversa. <c>Text</c>: o que ele diz. <c>Interaction</c>: a interação social do catálogo que ela dispara (nula: só
/// conversa). <c>Effect</c>: o que o motor faz ao escolhê-la (<c>social</c>, <c>apply</c>, <c>repay</c>, <c>collect</c>; nulo: nada além da fala). <c>Available</c>/<c>Reason</c>: se vale agora
/// e, se não, o motivo do motor. <c>End</c>: a despedida (encerra a conversa depois de dita).</summary>
public sealed record DialogueChoice(string Id, string Text, string? Interaction, bool Available, string? Reason, string? Effect, bool End);

/// <summary>#455 (AD-342): as falas da conversa do jogador vêm do motor, derivadas do estado (a relação, as metas do jogador, o que a outra pessoa sabe e a hora), com o texto
/// do catálogo (<c>Social.dialogue</c>). Só lê, sem sorteio, e só sob pedido (nunca por tick): a mesma situação dá a mesma lista. Escolher uma fala (<see cref="Choose"/>) faz a
/// interação pelo mesmo caminho dos NPCs (a interação social de <see cref="SocialInteractions.Start"/>, a candidatura de <see cref="CareerWork.BeginApply"/>, o acerto das dívidas
/// de <see cref="Shortfall.Settle"/>); a resposta falada continua pelo provedor de conversa, que nunca escreve no mundo.</summary>
public static class DialogueOffers
{
    /// <summary>O <c>kind</c> do <c>interact</c> que escolhe uma fala: <c>id</c> é a pessoa, <c>verb</c> é o id da fala.</summary>
    public const string Kind = "dialogue";

    public const string Social = "social", Apply = "apply", Repay = "repay", Collect = "collect", Name = "name";

    /// <summary>Sem o bloco no cenário (mundo sem vida social): as falas de sempre, todas só conversa.</summary>
    private static readonly DialogueRules Plain = new(9,
    [
        new("greet", "Oi, {target}! Como vai?"), new("news", "Tem alguma novidade por aqui?"), new("help", "Preciso de ajuda."),
        new("offer-help", "Posso ajudar em algo?"), new("bye", "Até logo.", End: true),
    ], new Dictionary<string, string>());

    /// <summary>O que <paramref name="actor"/> (o corpo do jogador) pode dizer a <paramref name="other"/> agora, na ordem do catálogo, até o máximo do dado. Passando do máximo,
    /// ficam a despedida e as falas que o estado pediu (fome, vaga, dívida, parente, briga), depois as que só a relação permite; as demais entram na ordem até encher.</summary>
    public static IReadOnlyList<DialogueChoice> For(WorldState world, Npc actor, Npc other)
    {
        if (!actor.IsAlive || !other.IsAlive || actor.Id == other.Id) return [];
        var catalog = SocialInteractions.CatalogOf(world);
        var rules = catalog?.Dialogue ?? Plain;
        var scene = new Scene(world, actor, other, catalog);
        var eligible = new List<(DialogueLineDef Line, DialogueChoice Choice)>();
        bool named = !PossessorLore.NameUnknown(world, actor, other); // #209: sem saber o nome, a primeira fala que o usaria vira a escolha dele
        foreach (var line in rules.Lines)
        {
            if (Offer(scene, rules, line) is not { } choice) continue;
            if (!named && line is { End: false, Interaction: null, Topic: null } && line.Say.Contains("{target}", StringComparison.Ordinal))
            {
                foreach (var guess in PossessorLore.NameChoices(world, actor, other))
                    eligible.Add((line, new DialogueChoice(PossessorLore.NameVerb + guess.Id.Value.ToString(CultureInfo.InvariantCulture),
                        line.Say.Replace("{target}", guess.Name).Replace("{actor}", actor.Name), null, true, null, Name, false)));
                named = true;
            }
            eligible.Add((line, choice));
        }
        if (eligible.Count <= rules.Max) return eligible.ConvertAll(e => e.Choice);

        // passando do máximo: a despedida e o que o estado pediu ficam; depois o que só a relação de vocês permite (o abraço do amigo, o beijo do cônjuge); o resto na ordem até encher
        var keep = new bool[eligible.Count];
        int room = rules.Max;
        for (int tier = 0; tier < 3 && room > 0; tier++)
            for (int i = 0; i < eligible.Count && room > 0; i++)
                if (!keep[i] && (eligible[i].Choice.Effect == Name ? 0 : Tier(eligible[i].Line)) == tier) { keep[i] = true; room--; }
        var kept = new List<DialogueChoice>(rules.Max);
        for (int i = 0; i < eligible.Count; i++)
            if (keep[i]) kept.Add(eligible[i].Choice);
        return kept;
    }

    private static int Tier(DialogueLineDef line) => line.End || line.Topic is not null ? 0 : line.States is not null ? 1 : 2;

    /// <summary>A fala <paramref name="choiceId"/> dita a <paramref name="otherId"/>: validada contra a oferta deste instante (fora dela ou indisponível, 409 com o motivo) e feita pelo
    /// caminho de sempre. A recusa da outra pessoa não é erro: é <c>refused</c> com a frase do motor. Só conversa: <c>said</c>, sem mudar o mundo.</summary>
    public static Result<InteractionResult> Choose(WorldState world, TickContext ctx, Npc actor, long otherId, string choiceId)
    {
        if (world.FindNpc(new NpcId(otherId)) is not { } other) return Fail($"{PlayerCommands.NotFound} fala: pessoa desconhecida");
        if (!HandReach.Level(world, actor, other)) return Fail($"{PlayerCommands.Conflict} fala: {PossessorLore.NameFor(world, actor, other)} está longe"); // #1368
        var choice = For(world, actor, other).FirstOrDefault(c => c.Id == choiceId) ?? Called(world, actor, other, choiceId);
        if (choice is null) return Fail($"{PlayerCommands.Conflict} fala: '{choiceId}' não está na conversa de agora");
        if (!choice.Available) return Fail($"{PlayerCommands.Conflict} fala: {choice.Reason}");
        long now = world.CurrentDate.TotalMilliseconds;
        var rules = SocialInteractions.CatalogOf(world)?.Dialogue ?? Plain;
        switch (choice.Effect)
        {
            case Name:
                if (!PlayerInteractions.Offers(world, actor).Any(o => o.Kind == "person" && o.Id == otherId)) // chama-se pelo nome quem está ao alcance
                    return Fail($"{PlayerCommands.Conflict} fala: {PossessorLore.NameFor(world, actor, other)} está longe");
                var guess = world.FindNpc(new NpcId(long.Parse(choiceId[PossessorLore.NameVerb.Length..], CultureInfo.InvariantCulture)))!;
                var (right, note) = PossessorLore.CallByName(world, ctx, actor, other, guess);
                return Done(otherId, choiceId, 0, right ? "done" : "refused", note);
            case Social:
                var social = PlayerInteractions.Interact(world, ctx, actor, "person", otherId, "social:" + choice.Interaction);
                return social.IsSuccess ? Done(otherId, choiceId, 0, social.Value!.Outcome ?? "done", social.Value.Note) : Fail(social.Error!);
            case Apply:
                if (new Scene(world, actor, other, SocialInteractions.CatalogOf(world)).Vacancy is not { } vacancy || CareerWork.CatalogOf(world) is not { } careers)
                    return Fail($"{PlayerCommands.Conflict} fala: a vaga não existe mais");
                if (!CareerWork.SearchIsValid(world, careers, actor, now)) CareerWork.Search(world, actor, now, notify: false); // soube da vaga por quem trabalha lá: vale como ter procurado
                var applied = CareerWork.BeginApply(world, ctx, actor, vacancy.Career.Id, vacancy.Employer.Id.Value, now);
                return applied.IsSuccess ? Done(otherId, choiceId, 0, applied.Value.Outcome, applied.Value.Note) : Fail(applied.Error!);
            case Repay:
                long paid = Shortfall.Settle(world, actor, other, ownWallet: true, now);
                return paid > 0 ? Done(otherId, choiceId, paid, "done", Say(rules, "repaid", "{actor} pagou {coins} moedas a {target}", actor, other, paid))
                    : Fail($"{PlayerCommands.Conflict} fala: {Say(rules, "noMoney", "você não tem dinheiro na carteira", actor, other, 0)}");
            case Collect:
                long got = Shortfall.Settle(world, other, actor, ownWallet: false, now);
                return got > 0 ? Done(otherId, choiceId, got, "done", Say(rules, "collected", "{target} pagou {coins} moedas a {actor}", actor, other, got))
                    : Done(otherId, choiceId, 0, "refused", Say(rules, "cannotPay", "{target} ainda não tem como pagar", actor, other, 0));
            default:
                return Done(otherId, choiceId, 0, "said", null);
        }
    }

    /// <summary>#707: no texto livre chama-se por qualquer nome de gente do mundo, não só pelos da oferta; vale enquanto há o que aprender.</summary>
    private static DialogueChoice? Called(WorldState world, Npc actor, Npc other, string choiceId) =>
        choiceId.StartsWith(PossessorLore.NameVerb, StringComparison.Ordinal) && PossessorLore.NameUnknown(world, actor, other)
        && long.TryParse(choiceId.AsSpan(PossessorLore.NameVerb.Length), NumberStyles.None, CultureInfo.InvariantCulture, out long id)
        && id != actor.Id.Value && world.FindNpc(new NpcId(id)) is { IsAlive: true } named
            ? new DialogueChoice(choiceId, named.GivenName, null, true, null, Name, false) : null;

    private static DialogueChoice? Offer(Scene s, DialogueRules rules, DialogueLineDef line)
    {
        if (line.FromHour is { } from && line.ToHour is { } to && !InHours(s.Hour, from, to)) return null;
        if (line.States is { } states && (s.State is not { } state || !states.Contains(state))) return null;
        string text = line.Say;
        switch (line.Topic)
        {
            case null: break;
            case DialogueTopics.Hungry when s.Hungry: break;
            case DialogueTopics.Job when s.Vacancy is { } v:
                text = text.Replace("{place}", v.Career.Name).Replace("{title}", v.Entry.Title);
                break;
            case DialogueTopics.Owe when s.Owe > 0:
                text = text.Replace("{coins}", s.Owe.ToString(CultureInfo.InvariantCulture));
                break;
            case DialogueTopics.Owed when s.Owed > 0:
                text = text.Replace("{coins}", s.Owed.ToString(CultureInfo.InvariantCulture));
                break;
            case DialogueTopics.Relative when s.Relative is { } kin && !PossessorLore.NameUnknown(s.World, s.Actor, kin): // #209
                text = text.Replace("{relative}", kin.Name);
                break;
            case DialogueTopics.Quarrel when s.Quarrel: break;
            case DialogueTopics.Favor when s.Favor(s.Other, s.Actor): break; // #206
            case DialogueTopics.FavorOwed when s.Favor(s.Actor, s.Other): break;
            default: return null;
        }

        if (PossessorLore.NameUnknown(s.World, s.Actor, s.Other)) // #209: fala sem dizer o nome que não sabe
            text = text.Replace(", {target}", "").Replace("{target}", PossessorLore.RulesFor(s.World, s.Actor)!.Text("you"));
        text = text.Replace("{target}", s.Other.Name).Replace("{actor}", s.Actor.Name);
        string? reason = null, effect = null;
        if (line.Interaction is { } id)
        {
            if (s.Catalog?.Find(id) is not { } def) return null;
            effect = Social;
            reason = PossessorLore.Mask(s.World, s.Actor, s.Other, SocialInteractions.Unavailable(s.World, s.Catalog, def, s.Actor, s.Other, s.Now));
        }
        else if (line.Topic == DialogueTopics.Job) effect = Apply;
        else if (line.Topic == DialogueTopics.Owe)
        {
            effect = Repay;
            if (s.Actor.Wallet.Amount <= 0) reason = Say(rules, "noMoney", "você não tem dinheiro na carteira", s.Actor, s.Other, 0);
        }
        else if (line.Topic == DialogueTopics.Owed) effect = Collect;

        return new DialogueChoice(line.Id, text, line.Interaction, reason is null, reason, effect, line.End);
    }

    private static bool InHours(int hour, int from, int to) => from <= to ? hour >= from && hour < to : hour >= from || hour < to;

    private static string Say(DialogueRules rules, string key, string fallback, Npc actor, Npc target, long coins) =>
        rules.Texts.GetValueOrDefault(key, fallback).Replace("{actor}", actor.Name).Replace("{target}", target.Name).Replace("{coins}", coins.ToString(CultureInfo.InvariantCulture));

    private static Result<InteractionResult> Done(long otherId, string choiceId, long value, string outcome, string? note) =>
        Result<InteractionResult>.Ok(new InteractionResult(Kind, otherId, choiceId, 0, value, outcome, note));

    private static Result<InteractionResult> Fail(string error) => Result<InteractionResult>.Fail(error);

    /// <summary>O que o estado diz para as falas, lido uma vez por pedido.</summary>
    private sealed class Scene
    {
        public readonly WorldState World;
        public readonly Npc Actor, Other;
        public readonly SocialCatalog? Catalog;
        public readonly long Now;
        public readonly int Hour;
        public readonly string? State;
        public readonly bool Hungry, Quarrel;
        public readonly CareerWork.Vacancy? Vacancy;
        public readonly long Owe, Owed;
        public readonly Npc? Relative;

        public Scene(WorldState world, Npc actor, Npc other, SocialCatalog? catalog)
        {
            (World, Actor, Other, Catalog) = (world, actor, other, catalog);
            Now = world.CurrentDate.TotalMilliseconds;
            Hour = world.CurrentDate.Hour;
            State = catalog is null ? null : SocialInteractions.StateOf(world, catalog, other, actor)?.Id;
            Hungry = PlayerGoals.Deficit(actor.HungerAt(world.CurrentDate.TotalHours)) >= PlayerGoals.MinNeedDeficit; // a meta need.hunger, pela mesma linha
            Vacancy = VacancyWith(world, actor, other);
            Owe = Shortfall.OwedTo(world, actor.Id.Value, other.Id.Value);
            Owed = Shortfall.OwedTo(world, other.Id.Value, actor.Id.Value);
            Relative = RelativeKnownBy(world, actor, other);
            Quarrel = catalog is not null && Quarreled(world, catalog, actor, other);
        }

        /// <summary>#206: a casa de <paramref name="debtor"/> recebeu ajuda numa obra da casa de <paramref name="creditor"/> e não a devolveu no tempo.</summary>
        public bool Favor(Npc debtor, Npc creditor) =>
            debtor.Household is { } owes && creditor.Household is { } gave && LivingWorld.Simulation.Cities.Works.WorkFavors.Overdue(World, owes.Value, gave.Value);

        /// <summary>A vaga para o jogador sem emprego onde a outra pessoa trabalha (o emprego dela, a casa de comércio de que é dona, ou o posto em que está empregada).</summary>
        private static CareerWork.Vacancy? VacancyWith(WorldState world, Npc actor, Npc other)
        {
            if (CareerWork.CatalogOf(world) is null || world.Careers?.JobOf(actor.Id.Value) is not null) return null;
            long? place = world.Careers?.JobOf(other.Id.Value)?.Employer ?? other.Employer?.Value;
            if (place is null)
                foreach (var w in world.Workplaces.OrderBy(w => w.Id.Value))
                    if (w.Owner == other.Id) { place = w.Id.Value; break; }
            if (place is null) return null;
            if (world.Careers?.SearchOf(actor.Id.Value) is { PendingCareer: not null } pending && pending.PendingEmployer == place) return null; // já vai se candidatar (ou tem entrevista) lá: não se pede duas vezes
            foreach (var v in CareerWork.Vacancies(world, actor))
                if (v.Employer.Id.Value == place) return v;
            return null;
        }

        /// <summary>O parente do jogador (pais, filhos, irmãos, cônjuge), vivo e fora da casa dele, que a outra pessoa conhece (tem laço com ele): o que o jogador vê há mais tempo. Ninguém sabe de quem nunca viu.</summary>
        private static Npc? RelativeKnownBy(WorldState world, Npc actor, Npc other)
        {
            Npc? best = null;
            long bestSeen = long.MaxValue;
            foreach (var kin in world.AliveNpcIndex.Alive)
            {
                if (kin.Id == actor.Id || kin.Id == other.Id || (actor.Household is { } h && kin.Household == h) || !Kin(actor, kin)) continue;
                if (!world.Relationships.ContainsKey(new RelationshipKey(other.Id, kin.Id))) continue;
                long seen = world.Relationships.TryGetValue(new RelationshipKey(actor.Id, kin.Id), out var mine) ? mine.LastContactTick : -1;
                if (seen < bestSeen || seen == bestSeen && kin.Id.Value < best!.Id.Value) (best, bestSeen) = (kin, seen);
            }

            return best;
        }

        private static bool Kin(Npc a, Npc b) =>
            a.Spouse == b.Id || a.MotherId == b.Id || a.FatherId == b.Id || b.MotherId == a.Id || b.FatherId == a.Id
            || (a.MotherId is { } mother && mother == b.MotherId) || (a.FatherId is { } father && father == b.FatherId);

        /// <summary>A última coisa entre os dois, do lado dela, a magoou (a interação do catálogo tira afeto de quem a recebe: a reclamação, a discussão) e nada aconteceu depois.</summary>
        private static bool Quarreled(WorldState world, SocialCatalog catalog, Npc actor, Npc other) =>
            world.Relationships.TryGetValue(new RelationshipKey(other.Id, actor.Id), out var rel) && rel.LastSocial is { } last
            && catalog.Find(last) is { } def && def.Effects.Target.Affection < 0;
    }
}
