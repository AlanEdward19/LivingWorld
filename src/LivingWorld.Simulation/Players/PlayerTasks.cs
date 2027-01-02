using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#241: a ação em andamento que ocupa o corpo do jogador, como o cliente a vê: o quê (<c>Action</c>), quando acaba (<c>UntilMs</c>,
/// ms de mundo), o tempo total e o que falta (<c>RemainingMs</c>, para o cliente não depender do relógio do mundo).
/// <c>Accelerated</c> (aditivo): o mundo corre acelerado até a ação acabar (o jogador está sozinho: o salto de tempo). <c>Units</c>,
/// <c>Done</c> e <c>ResourceId</c> (#243, aditivos, só na coleta): quantas unidades a sessão planejou, quantas já saíram até agora e o recurso.</summary>
public sealed record BusyView(string Action, long UntilMs, long TotalMs, long RemainingMs, bool Accelerated = false, long? Units = null, long? Done = null, int? ResourceId = null)
{
    /// <summary>#255 (aditivos, só no uso de objeto): o uso do catálogo (<c>Use</c>) e o nome que o jogador lê (<c>Label</c>), a fase (<c>walk</c>: o corpo vai até a peça;
    /// <c>do</c>: a ação corre), a pose declarada, onde o corpo fica (<c>SlotFx</c>, <c>SlotFy</c>, em células) e para onde olha (<c>Facing</c>, graus).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? Use { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? Label { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? Phase { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? Pose { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public double? SlotFx { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public double? SlotFy { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public double? Facing { get; init; }

    /// <summary>#259 (aditivo, só na interação social): o outro corpo (<c>With</c>, id do NPC) para quem este se vira, e se foi este quem começou (<c>Initiator</c>).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public long? With { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public bool? Initiator { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? PartnerPose { get; init; }

    /// <summary>#205 (aditivo, só no corte): verdadeiro quando ele corta sem ferramenta (e por isso demora).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public bool? Untooled { get; init; }
}

/// <summary>#241/#243: tarefas que ocupam o corpo conduzido (hoje, cortar madeira e catar lenha na mata). O padrão de toda ação que rende item: a unidade
/// <c>k</c> sai da fonte (a árvore, que é estado do mundo e finita: <see cref="PlayerNature.Take"/>) e vai para as mãos em
/// <c>início + k × ritmo</c> (o ritmo por unidade dos NPCs da obra); parar a qualquer hora deixa o que já saiu, sem entrega adiantada e
/// sem devolução; a árvore que se esgota acaba a tarefa. O motor decide a duração e quando o corpo volta a andar.</summary>
public static class PlayerTasks
{
    public const string Gather = "gather";

    /// <summary>A tarefa em curso agora, ou nula (nunca houve, ou já venceu).</summary>
    public static BusyView? Of(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (npc.BodyTask is not { } task || now >= task.UntilMs) return null;
        var view = new BusyView(task.Action, task.UntilMs, task.UntilMs - task.StartedAtMs, task.UntilMs - now);
        if (task.Action == LivingWorld.Simulation.Objects.ObjectUsage.Action && LivingWorld.Simulation.Objects.ObjectUsage.View(world, task) is { } use)
            return view with { Use = use.Use, Label = use.Label, Phase = use.Phase, Pose = use.Pose, SlotFx = use.Fx, SlotFy = use.Fy, Facing = use.Facing };
        if (task.Action == LivingWorld.Simulation.Objects.SocialInteractions.Action && LivingWorld.Simulation.Objects.SocialInteractions.ViewOf(world, task) is { } social)
            return view with { Use = social.Id, Label = social.Name, Phase = social.Phase, Pose = social.Pose, With = social.With, Initiator = social.Initiator, PartnerPose = social.PartnerPose };
        if (task.Action == LivingWorld.Simulation.Objects.Visits.Action && LivingWorld.Simulation.Objects.Visits.ViewOf(world, task) is { } visit)
            return view with { Use = task.Use, Label = visit.Label, Phase = visit.Phase, With = task.Partner }; // #272
        if (LivingWorld.Simulation.Objects.Fainting.ViewOf(world, npc) is { } body) return view with { Use = task.Action, Label = body.Label, Phase = "do", Pose = body.Pose, With = body.With }; // #320: caído ou acudindo
        if (LivingWorld.Simulation.Fire.FireCrew.ViewOf(world, npc) is { } fire) return view with { Use = task.Use, Label = fire.Label, Phase = "do", Pose = fire.Pose }; // #210
        if (LivingWorld.Simulation.Objects.HomeHaulTrip.ViewOf(world, task) is { } haul) return view with { Use = task.Action, Label = haul.Label, Phase = "walk", SlotFx = haul.Fx, SlotFy = haul.Fy }; // #422: buscando o móvel na loja
        if (PlayerGo.View(task) is { } go) return view with { Use = PlayerGo.Action, Label = go.Label, Phase = "walk", SlotFx = go.Fx, SlotFy = go.Fy }; // #267
        return task is { Action: Gather or PlayerFirewood.Verb, PerUnitMs: > 0 }
            ? view with { Units = task.Units, Done = Math.Min(task.Units, (now - task.StartedAtMs) / task.PerUnitMs), ResourceId = task.ResourceId, Untooled = task.Action == Gather && Felling.ToolOf(world) is not null && task.ToolHome is null ? true : null }
            : view;
    }

    /// <summary>#271: o que o motor diz que a pessoa faz ou vai fazer (o uso do catálogo, a conversa, o "ir até"), com "Indo: " enquanto o corpo anda até lá; sem tarefa, parada, o porquê do motor (#289, <see cref="LivingWorld.Simulation.Objects.IdleWhy"/>);
    /// nulo sem nada disso (o cliente cai no rótulo da ação). Alimenta o balão sobre a cabeça.</summary>
    public static string? ThoughtOf(WorldState world, Npc npc) =>
        Of(world, npc) is { Label: { Length: > 0 } label } busy ? (busy.Phase == "walk" ? "Indo: " + label : label) : LivingWorld.Simulation.Objects.IdleWhy.Text(world, npc)
            ?? LivingWorld.Simulation.Cognition.FreeHands.Say(world, npc) // #1428
            ?? (npc.CurrentAction == Domain.Behavior.ActionType.Eat ? LivingWorld.Simulation.Behavior.Decision.RoutineWhy.Text(world, npc) : null); // #1392: bebe ou come

    /// <summary>O que uma sessão de corte rende e dura: o tempo de cortar por unidade é o dos NPCs da obra (<c>WorkHaul.CutHours</c> da carga
    /// que o corpo aguenta, sem a viagem: o jogador anda de verdade, em ms inteiros) e a sessão é o período todo até a árvore acabar:
    /// as unidades são as da madeira que resta (<paramref name="left"/>), no limite do que cabe nas mãos e do que o jogador pediu.
    /// Ficar até o fim derruba a árvore; parar antes deixa o que já saiu.</summary>
    internal static (long Units, long PerUnitMs) CutSession(WorldState world, Npc npc, ResourceType resource, CellCoord from, CellCoord wood, long? wanted, long left, bool? tooled = null)
    {
        long cap = WorkHaul.CapacityUnits(world, npc, resource);
        // #205: a mesma conta dos NPCs: com ferramenta de casa, pela prática, pelo corpo e pela árvore
        double factor = Felling.Factor(world, npc, wood, tooled ?? ToolHome(world, npc) is not null);
        long perUnitMs = Math.Max(1, (long)Math.Ceiling(WorkHaul.CutHours(world, from, wood, cap) * factor * WorldMillis.PerHour / cap));
        long units = Math.Clamp(Math.Max(1, left), 1, Math.Max(1, Room(world, npc, resource)));
        if (wanted is { } w) units = Math.Min(units, Math.Max(1, w));
        return (units, perUnitMs);
    }

    /// <summary>#205: a casa do corpo conduzido, se ela tem uma ferramenta de corte livre (a que outro levou à mata não conta); nula, ele corta sem.</summary>
    internal static long? ToolHome(WorldState world, Npc npc) =>
        Felling.ToolOf(world) is { } tool && npc.Household is { } h ? Felling.HomeWithTool(world, h.Value, new ResourceType(tool), npc.Id.Value)?.Id.Value : null;

    /// <summary>#205: o que o jogador lê antes de cortar: o tempo da sessão e, sem ferramenta, o tempo com uma e por que não a tem; nulo sem a regra.</summary>
    internal static CutTime? CutOf(WorldState world, Npc npc, ResourceType resource, CellCoord from, CellCoord wood, long left)
    {
        if (Felling.ToolOf(world) is not { } tool) return null;
        bool tooled = ToolHome(world, npc) is not null;
        var (units, perUnitMs) = CutSession(world, npc, resource, from, wood, null, left, tooled);
        if (tooled) return new(units * perUnitMs);
        var (_, faster) = CutSession(world, npc, resource, from, wood, null, left, tooled: true);
        bool owned = npc.Household is { } h && world.FindHousehold(h)?.Stock.GetValueOrDefault(new ResourceType(tool)) > 0;
        return new(units * perUnitMs, units * faster, owned ? "in-use" : "none");
    }

    /// <summary>Quantas unidades ainda cabem nas mãos: a carga que o corpo aguenta menos o que já leva do mesmo recurso (0 se leva outra coisa).</summary>
    internal static long Room(WorldState world, Npc npc, ResourceType resource)
    {
        var (held, had) = LivingWorld.Simulation.Invention.Hands.Of(world, npc);
        if (had > 0 && held != resource.Id) return 0;
        return Math.Max(0, WorkHaul.CapacityUnits(world, npc, resource) - had);
    }

    /// <summary>Começa o corte: o corpo fica ocupado as <paramref name="units"/> unidades no ritmo <paramref name="perUnitMs"/>, e a
    /// primeira sai ao fim da primeira unidade de tempo (nada entregue de antemão).</summary>
    internal static void BeginGather(WorldState world, TickContext ctx, Npc npc, ResourceType resource, CellCoord tree, long units, long perUnitMs, string action = Gather)
    {
        long now = world.CurrentDate.TotalMilliseconds, start = Math.Max(now, npc.StepReadyAtMs), until = start + units * perUnitMs; // #604: o passo em curso acaba antes do 1º golpe
        npc.Step(until, 0, now);
        npc.SetBodyTask(new BodyTask(action, start, until)
        { ResourceId = resource.Id, Units = units, PerUnitMs = perUnitMs, CellX = tree.X, CellY = tree.Y, ToolHome = action == Gather ? ToolHome(world, npc) : null });
        ScheduleNext(ctx, npc, start + perUnitMs, start);
    }

    private static void ScheduleNext(TickContext ctx, Npc npc, long atMs, long startedAtMs) =>
        ctx.ScheduleEventAtMs(atMs, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{startedAtMs}");

    /// <summary>Entrega as unidades que já saíram até agora (uma a uma, da árvore para as mãos) e agenda a próxima. A árvore sem madeira
    /// (outro a cortou) ou mãos que não comportam mais acabam a tarefa aí; a última unidade a encerra e libera o corpo.</summary>
    internal static void Settle(WorldState world, TickContext ctx, Npc npc, long startedAtMs)
    {
        if (npc.BodyTask is not { Action: Gather or PlayerFirewood.Verb } task || task.StartedAtMs != startedAtMs || task.PerUnitMs <= 0) return; // evento velho: a ação foi interrompida
        long now = world.CurrentDate.TotalMilliseconds;
        if (npc.ControllerId is null)
        {
            npc.SetBodyTask(null); // ninguém conduz mais o corpo (saiu do personagem): o corte para onde está, o que saiu fica
            return;
        }
        long due = Math.Min(task.Units, (now - task.StartedAtMs) / task.PerUnitMs);
        var resource = new ResourceType(task.ResourceId);
        var tree = new CellCoord(task.CellX, task.CellY);
        long done = task.Done;
        bool ended = false;
        for (; done < due && !ended; done++)
        {
            bool firewood = task.Action == PlayerFirewood.Verb;
            if ((firewood ? PlayerFirewood.Take(world, npc) : PlayerNature.Take(world, tree, now, 1)) < 1) { ended = true; break; } // a árvore (ou a mata) acabou
            if (!LivingWorld.Simulation.Invention.Hands.Add(world, npc, resource, 1, WorkHaul.CapacityUnits(world, npc, resource)).IsSuccess)
            {
                if (firewood) PlayerFirewood.Give(world, npc); else PlayerNature.Give(world, tree, now, 1); // não coube nas mãos: a madeira volta para a árvore
                ended = true;
                break;
            }
            if (firewood) PlayerFirewood.Tire(world, npc);
            world.RecordResourceProduced(resource, 1);
            if (Felling.ToolOf(world) is null) continue;
            double hours = task.PerUnitMs / (double)WorldMillis.PerHour; // #205: quem corta aprende e gasta a ferramenta, como o NPC
            if (!firewood) Felling.Practice(world, npc, hours); // catar lenha não ensina a obra a ninguém
            if (task.ToolHome is { } home && Felling.Wear(world, home, -1, hours)) { done++; ended = true; break; } // acabou na mão: o ritmo era o dela, e o corte para
        }
        if (ended || done >= task.Units)
        {
            npc.Step(now, 0, now); // o corpo volta a andar
            npc.SetBodyTask(null);
            return;
        }
        npc.SetBodyTask(task with { Done = done });
        ScheduleNext(ctx, npc, task.StartedAtMs + (done + 1) * task.PerUnitMs, task.StartedAtMs);
    }

    /// <summary>Para o que o corpo faz agora: o que já saiu da árvore (até este instante) fica nas mãos, o resto não existiu. Sem
    /// tarefa em curso, recusa (409) e o mundo não muda.</summary>
    public static Result<BusyView> Interrupt(WorldState world, TickContext ctx, Npc npc)
    {
        if (Of(world, npc) is not { } busy || npc.BodyTask is not { } task)
            return Result<BusyView>.Fail($"{PlayerCommands.Conflict} interrupt: não há ação em andamento");
        if (task.Action == LivingWorld.Simulation.Objects.Fainting.FaintAction) return Result<BusyView>.Fail($"{PlayerCommands.Conflict} interrupt: sem sentidos"); // #320: desmaiado não se levanta por ordem
        if (task.Action == LivingWorld.Simulation.Fire.FireCrew.Action && npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Travel) return Result<BusyView>.Fail($"{PlayerCommands.Conflict} interrupt: saindo do fogo"); // #746: não se para no meio das chamas, com alguém nos braços
        long now = world.CurrentDate.TotalMilliseconds;
        if (task.Action == LivingWorld.Simulation.Objects.ObjectUsage.Action) // #255: o que já subiu fica; a fila vai embora com o uso
        {
            LivingWorld.Simulation.Objects.ObjectUsage.Stop(world, ctx, npc);
            return Result<BusyView>.Ok(busy);
        }
        if (task.Action == LivingWorld.Simulation.Objects.SocialInteractions.Action) // #259: a fração vivida vale; o outro corpo é solto junto
        {
            LivingWorld.Simulation.Objects.SocialInteractions.Stop(world, ctx, npc);
            return Result<BusyView>.Ok(busy);
        }
        if (task.Action == PlayerGo.Action) // #267: parou onde está
        {
            PlayerGo.Stop(world, npc);
            return Result<BusyView>.Ok(busy);
        }
        if (task.Action is Gather or PlayerFirewood.Verb) Settle(world, ctx, npc, task.StartedAtMs); // o que já devia ter saído entre dois ticks sai agora
        npc.Step(now, 0, now);
        npc.SetBodyTask(null);
        return Result<BusyView>.Ok(busy);
    }
}
