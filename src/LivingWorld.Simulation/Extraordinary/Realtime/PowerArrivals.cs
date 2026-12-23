using System.Globalization;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#697 (ADR-0076): os elos que levam um poder a alguém sem ninguém o ter escrito: o objeto que cai do céu, que vem com quem fugiu de
/// outro mundo ou que alguém faz de outro; o corpo feito para outro planeta; e o esforço. Cada elo lê o de antes e o deixa como causa.
/// O contato com o que emana é de <see cref="PowerEmissions"/>. Uma conferência por dia, e só do que o dado declara.</summary>
internal static class PowerArrivals
{
    internal const string FallKind = "fall", FoundKind = "found";
    private const string Source = PowerRealtimeSystem.SystemName;

    /// <summary>A taxa de impactos da Terra: a mesma que o cosmo usa. Céu com o dobro das pedras, o dobro dos achados; sem pedras, nenhum.</summary>
    private static readonly double EarthRate = new ImpactRules().PerYearAbove1Kt;

    private static PowerArrivalKind KindOf(PowerArrival arrival) => PowerFormTokens.Arrival(arrival.From).Value.Kind;

    internal static void Daily(WorldState world, TickContext ctx, PowerOriginRules rules)
    {
        foreach (var artifact in rules.Artifacts)
            if (artifact.Arrival is { } arrival)
                switch (KindOf(arrival))
                {
                    case PowerArrivalKind.Fall: Fall(world, ctx, artifact, arrival); break;
                    case PowerArrivalKind.Made: Make(world, ctx, artifact, arrival); break;
                }
        Biology(world, ctx, rules);
        // o esforço de anos não muda de um dia para o outro: uma vez por mês
        if (rules.Training is { Count: > 0 } training && ctx.CurrentTick % world.Calendar.HoursPerMonth == 0) Train(world, ctx, training);
    }

    // ---- o que cai ----

    /// <summary>Cai hoje? A área em que alguém veria, vezes a taxa por km² e ano, na proporção das pedras deste céu.</summary>
    private static void Fall(WorldState world, TickContext ctx, PowerArtifact artifact, PowerArrival arrival)
    {
        if (world.CosmosRules is not { } cosmos || PowerArtifacts.Problem(world) is not null) return;
        double area = CosmosMath.TwoPi / 2 * arrival.SeenKm * arrival.SeenKm;
        double perDay = arrival.PerKm2Year * area * cosmos.Events.Impacts.PerYearAbove1Kt / EarthRate * world.Calendar.HoursPerDay / world.Calendar.HoursPerYear;
        if (perDay <= 0) return;
        var rng = ctx.OneShot($"{FallKind}-{artifact.Id}-{ctx.CurrentTick}");
        if (rng.NextDouble() >= perDay) return;
        // qualquer ponto do círculo em volta do mapa vale igual
        double km = arrival.SeenKm * Math.Sqrt(rng.NextDouble()), turn = rng.NextDouble(), cells = km * 1000 / WorldScale.CellMeters;
        long x = (long)Math.Round(world.Map.Width / 2.0 + cells * DeterministicMath.CosTurns(turn)), y = (long)Math.Round(world.Map.Height / 2.0 + cells * DeterministicMath.SinTurns(turn));
        long hour = ctx.CurrentTick + (long)(rng.NextDouble() * world.Calendar.HoursPerDay);
        ctx.ScheduleEvent(Math.Max(ctx.CurrentTick + 1, hour), Source, string.Create(CultureInfo.InvariantCulture, $"{FallKind}|{x}|{y}|{artifact.Id}"));
    }

    internal static void HandleEvent(WorldState world, TickContext ctx, string[] parts)
    {
        if (parts is not [var kind, var px, var py, var id, ..] || world.Extraordinary.Origins?.Artifacts.FirstOrDefault(a => a.Id == id) is not { Arrival: { } arrival } artifact) return;
        long x = long.Parse(px, CultureInfo.InvariantCulture), y = long.Parse(py, CultureInfo.InvariantCulture);
        var finder = Strangers.Nearest(world, x, y);
        if (kind == FoundKind)
        {
            if (finder?.Household is not { } home || world.FindHousehold(home) is not { } household) return; // sem casa onde guardar, fica lá
            long item = PowerArtifacts.Bring(world, ctx, artifact, household, -1);
            Know(world, item, ctx.LogEvent(WorldEventKind.RelicFound, $"{finder.Id.Value}|{artifact.Id}|{item}|{FallKind}", Source, long.Parse(parts[4], CultureInfo.InvariantCulture)));
            return;
        }
        double km = finder is null ? double.MaxValue : Strangers.Km(finder, x, y);
        long fell = ctx.LogEvent(WorldEventKind.RelicFell, $"{FallKind}|{artifact.Id}|{x}|{y}", Source);
        if (km > arrival.SeenKm) return; // ninguém viu
        long hours = Math.Max(1, (long)Math.Ceiling(km / arrival.SearchKmPerHour));
        ctx.ScheduleEvent(ctx.CurrentTick + hours, Source, string.Create(CultureInfo.InvariantCulture, $"{FoundKind}|{x}|{y}|{artifact.Id}|{fell}"));
    }

    /// <summary>Quem foi achado trouxe alguma coisa? Fica na casa que o acolheu; sem casa ainda, na de quem o achou.</summary>
    internal static void OnStranger(WorldState world, TickContext ctx, string voyage, Npc stranger, Npc finder, long foundEvent)
    {
        if (world.Extraordinary is not { Enabled: true, Origins.Artifacts: { Count: > 0 } artifacts } || PowerArtifacts.Problem(world) is not null) return;
        if ((stranger.Household ?? finder.Household) is not { } id || world.FindHousehold(id) is not { } home) return;
        foreach (var artifact in artifacts)
        {
            if (artifact.Arrival is not { } arrival || KindOf(arrival) != PowerArrivalKind.Stranger) continue;
            if (ctx.OneShot($"{voyage}-{artifact.Id}").NextDouble() >= arrival.Share) continue;
            long item = PowerArtifacts.Bring(world, ctx, artifact, home, -1);
            Know(world, item, ctx.LogEvent(WorldEventKind.RelicFound, $"{finder.Id.Value}|{artifact.Id}|{item}|{arrival.From}", Source, foundEvent));
        }
    }

    private static void Know(WorldState world, long itemId, long eventId) => PowerArtifacts.Remember(world, itemId, eventId);

    // ---- o que se faz ----

    /// <summary>A peça de origem está há tempo bastante numa casa: quem mais sabe do ofício na cidade a transforma, e a obra é da casa que a tinha.</summary>
    private static void Make(WorldState world, TickContext ctx, PowerArtifact artifact, PowerArrival arrival)
    {
        if (world.PowerOrigins is not { Artifacts.Count: > 0 } origins) return;
        string of = PowerFormTokens.Arrival(arrival.From).Value.Of;
        foreach (var raw in origins.Artifacts.Where(a => a.ArtifactId == of).ToList())
        {
            if (PowerArtifacts.HomeOf(world, raw) is not var (home, builtTick) || ctx.CurrentTick - builtTick < arrival.Hours) continue;
            var skill = new SkillType(arrival.Skill);
            Npc? maker = null;
            double most = Math.Max(arrival.Level, double.Epsilon);
            foreach (var npc in world.AliveNpcIndex.Alive)
                if (npc.City == home.City && npc.Skills.Get(skill) is var level && (level > most || level == most && maker is null)) (maker, most) = (npc, level);
            if (maker is null) continue;
            PowerArtifacts.Spend(world, ctx, raw);
            long item = PowerArtifacts.Bring(world, ctx, artifact, home, maker.Id.Value);
            Know(world, item, ctx.LogEvent(WorldEventKind.RelicMade, $"{maker.Id.Value}|{artifact.Id}|{item}|{of}", Source, raw.Event));
        }
    }

    // ---- o corpo de outro lugar e o esforço ----

    /// <summary>Quem veio de fora, e quem descende dele, na idade do dado. Quem nasceu daqui tem razão 1 e nenhuma regra o pega.</summary>
    private static void Biology(WorldState world, TickContext ctx, PowerOriginRules rules)
    {
        if (rules.Biology is not { Count: > 0 } biology || world.Sky?.Strangers is not { } strangers) return;
        var here = PowerBody.EnvironmentOf(world);
        foreach (var from in strangers)
        {
            if (world.FindNpc(new NpcId(from.Npc)) is not { IsAlive: true } npc) continue;
            foreach (var rule in biology)
            {
                if (rule.GravityRatio > from.GravityG / here.GravityG || rule.LightRatio > here.Star / from.Starlight || npc.AgeYears(world.CurrentDate) < rule.FromAgeYears) continue;
                foreach (string power in rule.Powers) Awaken(world, ctx, npc, power, $"biology:{from.Body}", from.FoundEvent > 0 ? from.FoundEvent : null);
            }
        }
    }

    private static void Train(WorldState world, TickContext ctx, IReadOnlyList<PowerTraining> training)
    {
        foreach (var npc in world.AliveNpcIndex.Alive.ToList())
            foreach (var rule in training)
                if (npc.Skills.Get(new SkillType(rule.Skill)) >= rule.Level) Awaken(world, ctx, npc, rule.Power, $"training:{rule.Skill}", null);
    }

    /// <summary>O poder chega a quem ainda não o tem e cuja genética o permite, com a origem no registro.</summary>
    internal static void Awaken(WorldState world, TickContext ctx, Npc npc, string power, string origin, long? cause)
    {
        if (world.CarrierOf(npc.Id)?.PowerIds.Contains(power) == true || !ExtraordinaryStateSystem.PassesGenotypeGate(world, npc, power)) return;
        long awakened = ctx.LogEvent(WorldEventKind.PowerAwakened, $"{npc.Id.Value}|{power}|{origin}", Source, cause);
        ExtraordinaryStateSystem.Acquire(world, ctx, npc, power, origin, awakened);
    }
}
