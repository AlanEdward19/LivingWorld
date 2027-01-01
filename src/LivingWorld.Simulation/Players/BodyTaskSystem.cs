using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#243: dono da capacidade BODY_TASK. A ação longa do corpo conduzido (cortar madeira...) rende item unidade a unidade (e, #255, o uso de objeto da casa: caminhar até a peça e a ação em fatias): cada unidade
/// é um evento agendado no instante em que sai (<see cref="PlayerTasks.Settle"/>), também dentro da hora e nos ticks de uma hora do salto de
/// tempo. Nada por tick: sem ação em andamento, nada roda.</summary>
[LivingCapability("BODY_TASK", Events = [], Consumers = ["economy.stock", "nature.trees"])]
public sealed class BodyTaskSystem : ISimulationSystem
{
    public const string SystemName = "body-task";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload is not { } payload) return;
        var parts = payload.Split('|');
        if (parts.Length == 3 && parts[2] == "u" && long.TryParse(parts[0], out long userId) && long.TryParse(parts[1], out long begun))
        {
            if (world.FindNpc(new NpcId(userId)) is { IsAlive: true } user) LivingWorld.Simulation.Objects.ObjectUsage.Step(world, ctx, user, begun); // #255: uso de objeto
            return;
        }

        if (parts.Length == 3 && parts[2] == "g" && long.TryParse(parts[0], out long walkerId) && long.TryParse(parts[1], out long began))
        {
            if (world.FindNpc(new NpcId(walkerId)) is { IsAlive: true } walker) PlayerGo.Step(world, ctx, walker, began); // #267: ir até
            return;
        }

        if (parts.Length == 3 && parts[2] == "d" && long.TryParse(parts[0], out long homeId) && int.TryParse(parts[1], out int parcel))
        {
            LivingWorld.Simulation.Objects.HomeFreight.Arrive(world, homeId, parcel); // #265: o entregador chegou com o móvel
            return;
        }

        if (parts.Length == 3 && parts[2] == "f" && long.TryParse(parts[0], out long driverId) && long.TryParse(parts[1], out long drove))
        {
            if (world.FindNpc(new NpcId(driverId)) is { IsAlive: true } driver) LivingWorld.Simulation.Objects.HomeFreight.DriveStep(world, ctx, driver, drove); // #265: o carro da casa anda
            return;
        }

        if (parts.Length == 3 && parts[2] == "v" && long.TryParse(parts[0], out long visitorId) && long.TryParse(parts[1], out long visitSeq))
        {
            if (world.FindNpc(new NpcId(visitorId)) is { } visitor) LivingWorld.Simulation.Objects.Visits.Step(world, ctx, visitor, visitSeq); // #272: a visita de vizinho (andar, campainha, estada, volta)
            return;
        }

        if (parts.Length == 5 && parts[2] == "n" && long.TryParse(parts[0], out long sourceId) && long.TryParse(parts[1], out long sounding) && long.TryParse(parts[3], out long since))
        {
            if (world.FindNpc(new NpcId(sourceId)) is { IsAlive: true } source) LivingWorld.Simulation.Objects.Noise.Sweep(world, ctx, source, sounding, since, parts[4]); // #283: a fonte contínua de barulho na troca de faixa do sono
            return;
        }

        if (parts.Length == 3 && parts[2] is "fa" or "fw" or "fh" or "fs" or "fb" && long.TryParse(parts[0], out long bodyId) && long.TryParse(parts[1], out long faintMs))
        {
            if (world.FindNpc(new NpcId(bodyId)) is not { IsAlive: true } body) return;
            if (parts[2] == "fa") LivingWorld.Simulation.Objects.Fainting.At(world, ctx, body); // #320: o desmaio sorteado na hora
            else if (parts[2] == "fw") LivingWorld.Simulation.Objects.Fainting.Wake(world, ctx, body, faintMs); // #320: volta a si
            else if (parts[2] == "fs") LivingWorld.Simulation.Objects.Fainting.Starved(world, ctx, body); // #1361: correu até a fome derrubar
            else if (parts[2] == "fb") LivingWorld.Simulation.Objects.Fainting.Overcome(world, ctx, body); // #1361: forçou o corpo além do que ele aguenta
            else LivingWorld.Simulation.Objects.Fainting.Release(world, ctx, body, faintMs); // #320: quem acudiu volta à vida dele
            return;
        }

        if (parts.Length == 3 && parts[2] == LivingWorld.Simulation.Objects.WashWork.EndKind && long.TryParse(parts[0], out long washerId) && long.TryParse(parts[1], out long washBegun))
        {
            if (world.FindNpc(new NpcId(washerId)) is { IsAlive: true } washer) LivingWorld.Simulation.Objects.WashWork.End(world, washer, washBegun); // #1223: a água do banho em troca de serviço
            return;
        }

        if (parts.Length == 3 && parts[2] is "ia" or "ib" && long.TryParse(parts[0], out long errandId) && long.TryParse(parts[1], out long errandAt))
        {
            if (world.FindNpc(new NpcId(errandId)) is { } runner) LivingWorld.Simulation.Objects.Illness.ErrandStep(world, ctx, runner, errandAt, parts[2]); // #321: a ida à loja ou ao médico
            return;
        }

        if (parts.Length == 3 && parts[2] is "ca" or "cb" && long.TryParse(parts[0], out long shopperId) && long.TryParse(parts[1], out long shopAt))
        {
            if (world.FindNpc(new NpcId(shopperId)) is { } shopper) LivingWorld.Simulation.Objects.Wardrobe.TripEvent(world, ctx, shopper, shopAt, parts[2]); // #316: a ida à loja de roupa
            return;
        }

        if (parts.Length == 3 && parts[2] is "ga" or "gb" && long.TryParse(parts[0], out long grocerId) && long.TryParse(parts[1], out long groceryAt))
        {
            if (world.FindNpc(new NpcId(grocerId)) is { } grocer) LivingWorld.Simulation.Objects.Groceries.TripEvent(world, ctx, grocer, groceryAt, parts[2]); // #298: a ida ao mercado
            return;
        }

        if (parts.Length == 3 && parts[2] is "ra" or "rb" && long.TryParse(parts[0], out long fixerId) && long.TryParse(parts[1], out long fetchAt))
        {
            if (world.FindNpc(new NpcId(fixerId)) is { } fixer) LivingWorld.Simulation.Objects.HomeRepair.TripEvent(world, ctx, fixer, fetchAt, parts[2]); // #430: a ida à loja da peça do conserto
            return;
        }

        if (parts.Length == 3 && parts[2] == LivingWorld.Simulation.Objects.HomeHaulTrip.EventKind && long.TryParse(parts[0], out long haulerId) && long.TryParse(parts[1], out long hauled))
        {
            if (world.FindNpc(new NpcId(haulerId)) is { } hauler) LivingWorld.Simulation.Objects.HomeHaulTrip.Step(world, ctx, hauler, hauled); // #422: buscar o móvel na loja
            return;
        }

        if (parts.Length == 3 && parts[2] is "oa" or "ob" or "op" && long.TryParse(parts[0], out long outingNpc) && long.TryParse(parts[1], out long outingAt))
        {
            if (world.FindNpc(new NpcId(outingNpc)) is { } outer) LivingWorld.Simulation.Objects.PastimeOuting.Event(world, ctx, outer, outingAt, parts[2]); // #297: a caminhada, a loja olhada; #1027: a feira
            return;
        }

        if (parts.Length == 3 && parts[2] == "vo" && long.TryParse(parts[0], out long sickId))
        {
            if (world.FindNpc(new NpcId(sickId)) is { IsAlive: true } sick) LivingWorld.Simulation.Objects.Vomiting.At(world, ctx, sick); // #322: a náusea forte leva ao vaso
            return;
        }

        if (parts.Length == 4 && parts[2] is PossessionPursuit.StartKind or PossessionPursuit.StepKind && long.TryParse(parts[0], out long angryId) && long.TryParse(parts[1], out long setOut) && long.TryParse(parts[3], out long possessed))
        {
            if (world.FindNpc(new NpcId(angryId)) is { IsAlive: true } angry) PossessionPursuit.Step(world, ctx, angry, setOut, possessed, starts: parts[2] == PossessionPursuit.StartKind); // #954: quem vai até o corpo possuído
            return;
        }

        if (parts.Length == 4 && parts[2] == PossessionWitness.TellKind && long.TryParse(parts[0], out long teller) && long.TryParse(parts[1], out long rumoredMs) && long.TryParse(parts[3], out long strange))
        {
            PossessionWitness.TellLater(world, ctx, teller, rumoredMs, strange); // #1059: o boato espera quem mora junto acordar ou voltar
            return;
        }

        if (parts.Length == 3 && parts[2] == Talks.EventKind && long.TryParse(parts[0], out long speakerId) && long.TryParse(parts[1], out long talkSince))
        {
            if (world.FindNpc(new NpcId(speakerId)) is { } speaker) Talks.Step(world, ctx, speaker, talkSince); // #1450: afastar-se encerra a conversa
            return;
        }

        if (parts.Length == 3 && parts[2] == "s" && long.TryParse(parts[0], out long actorId) && long.TryParse(parts[1], out long met))
        {
            if (world.FindNpc(new NpcId(actorId)) is { IsAlive: true } actor) LivingWorld.Simulation.Objects.SocialInteractions.Step(world, ctx, actor, met); // #259: interação social
            return;
        }

        if (parts.Length == 4 && parts[3] == LivingWorld.Simulation.Objects.CarCrash.EventKind && long.TryParse(parts[0], out long crashHome) && long.TryParse(parts[1], out long crashOut) && int.TryParse(parts[2], out int crashCell))
        {
            if (world.FindBuilding(new BuildingId(crashHome)) is { } wrecked) LivingWorld.Simulation.Objects.CarCrash.OnEvent(world, ctx, wrecked, crashOut, crashCell); // #1433
            return;
        }

        if (parts.Length == 3 && parts[2] == LivingWorld.Simulation.Objects.DailyCar.EventKind && long.TryParse(parts[0], out long carHome) && long.TryParse(parts[1], out long carOut))
        {
            if (world.FindBuilding(new BuildingId(carHome)) is { } garage) LivingWorld.Simulation.Objects.DailyCar.Step(world, ctx, garage, carOut); // #296: o carro no dia a dia
            return;
        }

        if (parts.Length != 2 || !long.TryParse(parts[0], out long npcId) || !long.TryParse(parts[1], out long started)) return;
        if (world.FindNpc(new NpcId(npcId)) is { IsAlive: true } npc) PlayerTasks.Settle(world, ctx, npc, started);
    }
}
