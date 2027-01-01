using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Favors;

/// <summary>O que dá para responder: o verbo de <c>interact</c> (tipo <c>favor</c>, o número do pedido) e as palavras.</summary>
public sealed record FavorChoice(string Verb, string Text);

/// <summary>#1444: um pedido como a tela o mostra. <c>Mine</c>: foi quem o jogador conduz que pediu. <c>State</c>: open (falta responder), promised, done, failed, over. <c>Left</c>: a parte do
/// prazo que resta (0 a 1). <c>Goal</c>: o objetivo que dá para fixar na tela.</summary>
public sealed record FavorCard(
    long Id, string Kind, string Name, string Text, string Who, bool Mine, string State, string Status, double Left, string Deadline, string Reward, IReadOnlyList<string> People,
    IReadOnlyList<FavorChoice> Choices, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Goal);

/// <summary>O que falta a quem o jogador conduz e ele ainda não pediu a ninguém.</summary>
public sealed record FavorNeedView(string Kind, string Name, string Text);

/// <summary>#1444: a aba Pedidos: o que lhe pediram, o que ele pediu e o que poderia pedir. Só o que ele sabe: a desculpa e a mentira dos outros aparecem como eles as contaram.</summary>
public sealed record FavorsView(IReadOnlyList<FavorCard> Cards, IReadOnlyList<FavorNeedView> Needs, string Hint)
{
    public static FavorsView For(WorldState world, Npc npc)
    {
        var cards = new List<FavorCard>();
        foreach (var favor in world.Favors?.Entries ?? [])
            if (FavorBook.Rules.Find(favor.Kind) is { } rule && (favor.From == npc.Id.Value ? Mine(world, npc, favor, rule) : favor.Of(npc.Id.Value) is { } oath ? Asked(world, npc, favor, oath, rule) : null) is { } card)
                cards.Add(card);
        cards.Sort((a, b) => (Rank(a.State), b.Id).CompareTo((Rank(b.State), a.Id)));
        bool fresh = false;
        var needs = FavorNeeds.All(world, FavorBook.Rules, npc).Where(n => FavorBook.Latest(world, n) is not { Open: true })
            .Select(n =>
            {
                fresh |= !FavorBook.AskedLately(world, n);
                return new FavorNeedView(n.Kind, FavorBook.Rules.Find(n.Kind)!.Name, Text(world, npc, FavorBook.Rules.Find(n.Kind)!, n.Subject, n.Amount));
            }).ToList();
        return new FavorsView(cards, needs, needs.Count == 0 ? "" : fresh ? "Fique ao lado de alguém de fora da sua casa e escolha pedir ajuda." : "Você já pediu isto há pouco. Espere uns dias para pedir de novo.");
    }

    private static bool Late(Favor favor) => favor.EndTick >= favor.UntilTick;

    private static int Rank(string state) => state switch { "open" => 0, "promised" => 1, _ => 2 };

    /// <summary>As metas de quem prometeu: cada promessa de pé, com o passo até a pessoa.</summary>
    internal static IEnumerable<(Favor Favor, FavorKindRule Rule, Npc From, Npc Partner)> Promised(WorldState world, Npc npc)
    {
        foreach (var favor in world.Favors?.Entries ?? [])
            if (favor.Open && favor.Of(npc.Id.Value) is { State: OathState.Promised } && FavorNeeds.Fits(world, favor, npc) && FavorBook.Rules.Find(favor.Kind) is { } rule && world.FindNpc(new NpcId(favor.From)) is { } from
                && world.FindNpc(new NpcId(FavorDeeds.Partner(favor))) is { IsAlive: true } partner) yield return (favor, rule, from, partner);
    }

    internal static string GoalOf(Favor favor) => string.Create(CultureInfo.InvariantCulture, $"{FavorBook.Kind}.{favor.Id}");

    private static FavorCard? Asked(WorldState world, Npc npc, Favor favor, FavorOath oath, FavorKindRule rule)
    {
        if (world.FindNpc(new NpcId(favor.From)) is not { } from) return null;
        string who = PossessorLore.NameFor(world, npc, from);
        var (state, status) = oath.State switch
        {
            OathState.Asked when favor.Open => ("open", "Espera a sua resposta"),
            OathState.Promised when favor.Open => ("promised", "Você prometeu"),
            OathState.Claimed when favor.Open => ("over", "Você disse que já fez"),
            OathState.Kept => ("done", "Você cumpriu"),
            OathState.Broken => ("failed", "Você prometeu e não fez: a confiança caiu"),
            OathState.Caught => ("failed", "A sua mentira apareceu: a confiança caiu"),
            OathState.Refused or OathState.Excused => ("over", "Você disse que não"),
            _ => ("over", favor.Oaths.Exists(o => o.State == OathState.Kept) ? "Outra pessoa resolveu antes" : Late(favor) ? "O prazo passou" : "Já não é preciso"),
        };
        long until = oath.State == OathState.Promised ? oath.ByTick : favor.UntilTick, start = oath.AtTick;
        bool live = state is "open" or "promised";
        return new FavorCard(favor.Id, favor.Kind, rule.Name, Text(world, npc, rule, favor.Subject, favor.Amount, told: true), who, false, state, status, live ? Part(world, start, until) : 0, live ? Deadline(world, until) : "",
            oath.Reward <= 0 ? "" : oath.State == OathState.Kept ? $"Recebeu {oath.Reward} moedas" : live ? $"Oferece {oath.Reward} moedas" : "", [],
            [.. FavorBook.Choices(world, FavorBook.Rules, favor, oath).Select(v => new FavorChoice(v, Words(v)))], state == "promised" ? GoalOf(favor) : null);
    }

    private static FavorCard Mine(WorldState world, Npc npc, Favor favor, FavorKindRule rule)
    {
        bool done = favor.Oaths.Exists(o => o.State == OathState.Kept), waits = favor.Oaths.Exists(o => o.State == OathState.Promised);
        var people = favor.Oaths.Select(o => world.FindNpc(new NpcId(o.Npc)) is { } other ? $"{PossessorLore.NameFor(world, npc, other)} {Said(world, o)}" : null).OfType<string>().ToList();
        return new FavorCard(favor.Id, favor.Kind, rule.Name, Text(world, npc, rule, favor.Subject, favor.Amount), "Você", true, !favor.Open ? done ? "done" : "over" : waits ? "promised" : "open",
            !favor.Open ? done ? "Ajudaram você" : Late(favor) ? "Ninguém ajudou a tempo" : "Já não é preciso" : waits ? "Prometeram ajudar" : "Ninguém prometeu ainda", favor.Open ? Part(world, favor.AtTick, favor.UntilTick) : 0,
            favor.Open ? Deadline(world, favor.UntilTick) : "", "", people, [], null);
    }

    private static string Said(WorldState world, FavorOath oath) => oath.State switch
    {
        OathState.Asked => "ainda vai responder",
        OathState.Promised => $"prometeu ajudar ({Deadline(world, oath.ByTick).ToLowerInvariant()})",
        OathState.Kept => oath.Reward > 0 ? $"cumpriu e recebeu {oath.Reward} moedas" : "cumpriu",
        OathState.Claimed => "disse que já fez",
        OathState.Broken => "prometeu e não fez",
        OathState.Caught => "mentiu para você",
        OathState.Freed => "não precisou mais ajudar",
        _ => "disse que não pode",
    };

    private static string Words(string verb) => verb switch
    {
        FavorBook.Accept => "Prometer ajudar",
        FavorBook.Haggle => "Pedir mais",
        FavorBook.Refuse => "Recusar",
        FavorBook.Excuse => "Inventar uma desculpa",
        FavorBook.Quit => "Avisar que não vai fazer",
        _ => "Mentir que já fez",
    };

    /// <summary>O pedido em palavras. Com <paramref name="told"/>, quem fala é o vizinho, e ele diz o nome da pessoa; sem ele, vale o que o corpo sabe.</summary>
    internal static string Text(WorldState world, Npc npc, FavorKindRule rule, long subject, long amount, bool told = false)
    {
        string Who(long id) => id == npc.Id.Value ? "você" : world.FindNpc(new NpcId(id)) is { } other ? told ? other.Name : PossessorLore.NameFor(world, npc, other) : "alguém";
        return rule.Text.Replace("{amount}", amount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("{dead}", Who(subject), StringComparison.Ordinal)
            .Replace("{whom}", Who(rule.Id == FavorKinds.News ? amount : subject), StringComparison.Ordinal);
    }

    private static double Part(WorldState world, long start, long until) => Math.Round(Math.Clamp((until - world.CurrentDate.TotalHours) / (double)Math.Max(1, until - start), 0, 1), 2);

    private static string Deadline(WorldState world, long until)
    {
        long hours = Math.Max(0, until - world.CurrentDate.TotalHours), days = hours / world.Calendar.HoursPerDay;
        return days > 1 ? $"Faltam {days} dias" : days == 1 ? "Falta 1 dia" : hours > 1 ? $"Faltam {hours} horas" : "Acaba agora";
    }
}
