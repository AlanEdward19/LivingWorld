using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;
using Who = LivingWorld.Simulation.Extraordinary.Culture.PowerLegendsLoader.Who;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: as peças de que há uma só (<see cref="StudyRelics"/>). São objetos de poder como os outros (caem, são herdadas, ficam com a casa); aqui se decide com quem começam, o
/// que a que serve de arma faz num duelo, e a quem ela passa quando o dono perde.</summary>
internal static class StudyLegends
{
    private const int GriefHour = 21, HurtBelow = 35;
    private const double GriefFrom = 0.35;

    internal static StudyRelics? Rules(WorldState world) => StudySocietyLife.Rules(world)?.Relics;

    /// <summary>Este objeto é uma delas: entra no mundo pela mão do dono, e não por sorteio de lugar.</summary>
    internal static bool Owns(WorldState world, string artifact) => Rules(world)?.Of(artifact) is not null;

    /// <summary>Uma vez, com as figuras já escolhidas: cada uma à sua mão. As de família antiga vão a pessoas diferentes, quando há.</summary>
    internal static void Start(WorldState world, TickContext ctx, StudySociety society, List<Npc> folk, bool opening)
    {
        if (society.Relics is not { } relics || world.PowerStudy?.Commons is { Legends: true } || PowerArtifacts.Problem(world) is not null) return;
        var adults = folk.FindAll(n => n.Household is not null && n.ControllerId is null && n.AgeYears(world.CurrentDate) >= 18);
        if (adults.Count == 0) return;
        StudySocietyLife.Commons(world).Legends = true;
        var old = adults.Where(n => !StudyFigures.Is(world, n, Who.Head) && !StudyFigures.Is(world, n, Who.Lord)).OrderByDescending(n => StudyPeople.Of(world, n.Id)?.Kin == StudyFamilies.Old)
            .ThenBy(n => ctx.OneShot($"study-relic-{n.Id.Value}").NextDouble()).ToList();
        int turn = 0;
        foreach (var relic in relics.Items)
        {
            var holder = relic.Holder == Who.Old ? null : StudyFigures.Of(world, relic.Holder);
            holder ??= old.Count > 0 ? old[turn++ % old.Count] : adults[0];
            PowerArtifacts.Give(world, ctx, holder, relic.Artifact, opening);
        }
    }

    /// <summary>Tem à mão o que conduz este feitiço: a peça de todos, ou a relíquia que faz as vezes dela.</summary>
    internal static bool Conducts(WorldState world, NpcId id, string conduit) => PowerArtifacts.Bears(world, id, conduit) || Arm(world, id, conduit) is not null;

    private static StudyRelic? Arm(WorldState world, NpcId id, string? conduit)
    {
        if (Rules(world) is { } relics)
            foreach (var relic in relics.Items)
                if (relic.As is not null && (conduit is null || relic.As == conduit) && PowerArtifacts.Bears(world, id, relic.Artifact)) return relic;
        return null;
    }

    /// <summary>Quanto (‰) ela tira do erro (e pesa num ataque a uma escola).</summary>
    internal static int Help(WorldState world, NpcId id, string? conduit = null) => Arm(world, id, conduit)?.HelpPm ?? 0;

    /// <summary>A peça que passaria a quem o vencesse; nulo se não tem nenhuma.</summary>
    internal static long? AtStake(WorldState world, Npc npc) => world.PowerStudy is not null && Arm(world, npc.Id, null) is { } relic ? PowerArtifacts.ItemBorne(world, npc.Id, relic.Artifact) : null;

    /// <summary>Venceu o dono (tirou-a da mão dele, ou o matou): a peça agora lhe obedece.</summary>
    internal static void Won(WorldState world, TickContext ctx, Npc winner, Npc loser, long? item)
    {
        if (item is not { } piece || !winner.IsAlive || winner.Household is null || Rules(world) is not { } relics || StudyPeople.Rules(world) is not { } rules || !StudyPeople.Folk(world, rules, winner)
            || PowerArtifacts.Pass(world, ctx, piece, winner) is not { } artifact || relics.Of(artifact) is not { } relic) return;
        string who = StudyFigures.Is(world, winner, Who.Lord) ? StudyFigures.NameOf(rules.Society!.Figures!.Lord!, winner) : winner.Name;
        StudySocietyLife.Tell(world, ctx, $"{relic.Name} mudou de mão: {who} venceu {loser.Name}.");
        StudySocietyLife.Notify(world, winner, $"{relic.Name} agora obedece a você.");
        StudySocietyLife.Notify(world, loser, $"{relic.Name} já não obedece a você.");
    }

    /// <summary>De noite, quem sofre por alguém e tem como ouvi-lo chama a voz dele.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, long hour)
    {
        if (hour != GriefHour || Rules(world) is not { } relics) return;
        foreach (var relic in relics.Items)
            if (PowerArtifacts.BearerOf(world, relic.Artifact) is { IsAlive: true, ControllerId: null } npc && PsycheMechanic.AffectOf(world, npc, ctx.CurrentTick).Grief >= GriefFrom
                && PowerOf(world, relic, SpellEchoMechanic.Key) is { } power && PowerCommands.UseRefusal(world, ctx, npc, power) is null) PowerCommands.Use(world, ctx, npc, power, null, null);
    }

    /// <summary>Muito ferido num duelo, e com um manto destes: some.</summary>
    internal static bool Vanish(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.Health >= HurtBelow || SpellDark.Veiled(world, npc) || Rules(world) is not { } relics) return false;
        foreach (var relic in relics.Items)
            if (PowerArtifacts.Bears(world, npc.Id, relic.Artifact) && PowerOf(world, relic, SpellVeilMechanic.Key) is { } power && PowerCommands.UseRefusal(world, ctx, npc, power) is null)
                return PowerCommands.Use(world, ctx, npc, power, null, null) is { IsSuccess: true, Value.Applied: true };
        return false;
    }

    private static string? PowerOf(WorldState world, StudyRelic relic, string effect) =>
        world.Extraordinary.Origins?.Artifacts.FirstOrDefault(a => a.Id == relic.Artifact)?.Powers.FirstOrDefault(p => PowerEffects.Find(world, p)?.Effects.Any(e => e.StartsWith(effect, StringComparison.Ordinal)) == true);

    // --- a voz de quem se foi ---

    /// <summary>De quem ela sente mais falta: a lembrança de morte que mais pesa; nulo se não perdeu ninguém.</summary>
    internal static long? Missed(Npc npc)
    {
        long? who = null;
        int most = 0;
        foreach (var memory in npc.Psyche?.Memories ?? [])
            if (memory.Kind is LifeEventKind.ChildDied or LifeEventKind.SpouseDied or LifeEventKind.ParentDied or LifeEventKind.SiblingDied or LifeEventKind.FriendDied or LifeEventKind.KinMurdered && memory.Salience > most)
                (who, most) = (memory.Other, memory.Salience);
        return who;
    }

    /// <summary>A voz vem, e o luto alivia por ora; quem a ouve fica um pouco mais longe dos vivos.</summary>
    internal static void Hear(WorldState world, TickContext ctx, Npc npc, long dead, double easePercent)
    {
        PsycheMechanic.Console(world, npc, ctx.CurrentTick, easePercent / 100);
        PsycheMechanic.Feel(world, npc, ctx.CurrentTick, new LifeEventImpact(10, Joy: 0.1), loneliness: 0.15);
        string name = world.FindNpc(new NpcId(dead))?.GivenName ?? "Quem você perdeu";
        StudySocietyLife.Notify(world, npc, $"{name} está aqui, só na voz: «Não dói. Vá dormir, e amanhã vá ver gente.» Depois, silêncio.");
    }

    // --- contar ---

    /// <summary>A história, com quem o povo acha que tem cada uma, e as figuras de agora.</summary>
    internal static string Tale(WorldState world, StudySociety society)
    {
        var lines = new List<string>();
        foreach (string who in new[] { Who.Head, Who.Lord })
            if (StudyFigures.Rule(society, who) is { } figure && StudyFigures.Of(world, who) is { } npc)
                lines.Add(who == Who.Head ? $"{npc.Name} é {figure.Title}" : $"{(figure.Assumed.Length > 0 ? figure.Assumed : figure.Title)} chefia {society.Circle!.Name}, e ninguém sabe quem é");
        if (society.Relics is not { } relics) return string.Join(". ", lines) + ".";
        foreach (var relic in relics.Items)
            lines.Add($"{relic.Name}: {(PowerArtifacts.BearerOf(world, relic.Artifact) is not { IsAlive: true } npc ? "perdida, para quem a achar" : relic.As is null ? "dizem que está com alguém de família antiga" : StudyFigures.Is(world, npc, Who.Lord) ? "está em mãos ruins" : $"está com {npc.Name}")}");
        return $"{relics.Story} {string.Join(". ", lines)}.".Trim();
    }

    /// <summary>As que esta pessoa tem, pelo nome.</summary>
    internal static IEnumerable<string> NamesOf(WorldState world, Npc npc) => Rules(world)?.Items.Where(r => PowerArtifacts.Bears(world, npc.Id, r.Artifact)).Select(r => r.Name) ?? [];
}
