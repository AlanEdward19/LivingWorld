using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Body;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Scheduling;
using System.Globalization;

namespace LivingWorld.Simulation.Multiverse;

// Parte de Guardians: os agentes, que chegam pela mesma porta de qualquer viajante (Crossing.Arrive).
public static partial class Guardians
{
    private static GuardianCase Send(WorldState world, TickContext ctx, Guardian who, GuardianCase open, int count)
    {
        var city = world.Cities.FirstOrDefault(c => c.Id == open.City) ?? world.Cities.OrderBy(c => c.Id.Value).First();
        var place = open.Place ?? city.Location;
        var agents = new List<NpcId>(open.Agents);
        for (int i = 0; i < count; i++)
        {
            long number = world.TouchMultiverse().TakeCrossingNumber();
            string crossing = string.Create(CultureInfo.InvariantCulture, $"guardian-{world.Seed:x}-{number}");
            var made = Made(world, ctx, crossing, new NpcId(number + 1), city);
            var body = Crossing.Arrive(world, ctx, new TravelerCapsule(crossing, HomeSeed, made.Id, HomeSeed, made.Id, world.PeriodId, world.CurrentDate.TotalMilliseconds, 0, TravelerBody.Leaving(world, made), [], [],
                Words: world.Multiverse!.Rules.Words));
            if (body.City != city.Id) body.JoinCity(city.Id);
            body.MoveTo(ArrivalAt(world, body, place), ctx.CurrentTick);
            agents.Add(body.Id);
        }
        return open with { Agents = agents, Sent = open.Sent + count, Place = place, City = city.Id, SeenMs = Math.Max(open.SeenMs, world.CurrentDate.TotalMilliseconds) };
    }

    private static CellCoord ArrivalAt(WorldState world, Npc npc, CellCoord aim) => ArrivalSpot.Near(world, npc, aim) ?? world.FindCity(npc.City)?.Location ?? npc.CurrentLocation;

    /// <summary>Um adulto como outro qualquer, com o corpo e o jeito sorteados desta travessia; o número é o dele lá fora.</summary>
    private static Npc Made(WorldState world, TickContext ctx, string crossing, NpcId id, City city)
    {
        var body = world.BodyRules;
        WorldRng Rng(string of) => ctx.OneShot($"{crossing}-{of}");
        var sex = Rng("sex").NextDouble() < 0.5 ? Sex.Female : Sex.Male;
        var culture = world.AliveNpcIndex.Alive.FirstOrDefault(n => n.City == city.Id)?.Culture ?? world.Npcs.First().Culture;
        return new Npc(
            id, PersonNaming.NameStranger(world, culture, sex, id), sex, world.CurrentDate.AddHours(-(long)((28 + Rng("age").NextDouble() * 20) * world.Calendar.HoursPerYear)), culture, city.Location,
            motherId: null, fatherId: null, household: null, health: 100, personality: Personality.RollFrom(Rng("personality"), world.NeedsRules.Psyche.PersonalityOrDefault.BirthSpread),
            profession: ProfessionType.None, currentLocation: city.Location, rateGene: RateGene.RollInitial(Rng("rategene")), vitality: HeredityService.RollInitialVitality(Rng("vitality")),
            upbringing: HeredityService.RollInitialUpbringing(Rng("upbringing")), city: city.Id, height: BodyGeneration.RollHeight(Rng("height"), body), weight: BodyGeneration.RollWeight(Rng("weight"), body),
            muscleMass: BodyGeneration.RollMuscleMass(Rng("musclemass"), body), appearance: world.AppearanceRules is null ? null : Appearance.RollFrom(Rng("appearance")));
    }
}
