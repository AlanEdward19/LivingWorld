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
    internal const string FallKind = "fall";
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

    /// <summary>Cai uma, depois de amanhã? A área em que alguém veria, vezes a taxa por km² e ano, na proporção das pedras deste céu. O sorteio é antes
    /// da queda para quem olha o céu a ler chegando.</summary>
    private static void Fall(WorldState world, TickContext ctx, PowerArtifact artifact, PowerArrival arrival)
    {
        if (world.CosmosRules is not { } cosmos || PowerArtifacts.Problem(world) is not null) return;
        double perDay = FallsPerDay(world, cosmos, arrival);
        if (perDay <= 0) return;
        var rng = ctx.OneShot(FallKey(artifact.Id, ctx.CurrentTick));
        if (rng.NextDouble() >= perDay) return;
        // qualquer célula do mapa vale igual: além dele não há chão onde andar
        long x = (long)(rng.NextDouble() * world.Map.Width), y = (long)(rng.NextDouble() * world.Map.Height);
        long hour = ctx.CurrentTick + world.Calendar.HoursPerDay + (long)(rng.NextDouble() * world.Calendar.HoursPerDay);
        string id = string.Create(CultureInfo.InvariantCulture, $"{artifact.Id}-{ctx.CurrentTick}");
        Landings.Aim(world, id, CosmosEventKind.Fall, WorldMillis.FromHours(hour), x, y, artifact.Id);
        ctx.ScheduleEvent(hour, Source, $"{FallKind}|{id}");
    }

    /// <summary>A chance de uma cair num dia: a área em que alguém a veria, vezes a taxa por km² e ano, na proporção das pedras deste céu.</summary>
    internal static double FallsPerDay(WorldState world, CosmosRules cosmos, PowerArrival arrival)
    {
        double area = CosmosMath.TwoPi / 2 * arrival.SeenKm * arrival.SeenKm;
        return arrival.PerKm2Year * area * cosmos.Events.Impacts.PerYearAbove1Kt / EarthRate * world.Calendar.HoursPerDay / world.Calendar.HoursPerYear;
    }

    /// <summary>A chave do sorteio do dia: o primeiro número diz se cai. Só depende da semente, do objeto e da hora.</summary>
    internal static string FallKey(string artifact, long tick) => $"{FallKind}-{artifact}-{tick}";

    /// <summary>Caiu: a pedra fica no chão, sem dono, e quem viu decide se vai lá.</summary>
    internal static void Land(WorldState world, TickContext ctx, string id)
    {
        if (world.Cosmos is null || Landings.Find(world, id) is not { Stage: SkyFallStage.Coming } coming
            || world.Extraordinary.Origins?.Artifacts.FirstOrDefault(a => a.Id == coming.Artifact) is not { Arrival: { } arrival } artifact || PowerArtifacts.Problem(world) is not null) return;
        var fall = Landings.Touch(world, coming);
        long fell = ctx.LogEvent(WorldEventKind.RelicFell, $"{FallKind}|{artifact.Id}|{fall.X}|{fall.Y}", Source);
        var (item, leaving) = PowerArtifacts.Drop(world, ctx, artifact, new CellCoord(fall.X, fall.Y));
        PowerArtifacts.Remember(world, item, fell);
        Landings.Open(world, ctx, Landings.Put(world, fall with { Event = fell, Leaving = leaving, Stage = SkyFallStage.Waiting }), arrival.SeenKm);
    }

    /// <summary>Alguém a recolheu: é da casa dele, e o achado passa a ser a causa do que ela fizer.</summary>
    internal static void Picked(WorldState world, TickContext ctx, Npc finder, string artifact, long itemId, long? fell) =>
        PowerArtifacts.Remember(world, itemId, ctx.LogEvent(WorldEventKind.RelicFound, $"{finder.Id.Value}|{artifact}|{itemId}|{FallKind}", Source, fell));

    /// <summary>Quem foi achado trouxe alguma coisa? Fica na casa que o acolheu; sem casa ainda, na de quem o achou; sem nenhuma, no chão ao lado.</summary>
    internal static void OnStranger(WorldState world, TickContext ctx, string voyage, Npc stranger, Npc finder, long foundEvent)
    {
        if (world.Extraordinary is not { Enabled: true, Origins.Artifacts: { Count: > 0 } artifacts } || PowerArtifacts.Problem(world) is not null) return;
        var home = (stranger.Household ?? finder.Household) is { } id ? world.FindHousehold(id) : null;
        if (home is null && !world.InventionRules!.Leavings.Enabled) return;
        foreach (var artifact in artifacts)
        {
            if (artifact.Arrival is not { } arrival || KindOf(arrival) != PowerArrivalKind.Stranger) continue;
            if (ctx.OneShot($"{voyage}-{artifact.Id}").NextDouble() >= arrival.Share) continue;
            long item = home is not null ? PowerArtifacts.Bring(world, ctx, artifact, home, -1) : PowerArtifacts.Drop(world, ctx, artifact, stranger.CurrentLocation).Item;
            PowerArtifacts.Remember(world, item, ctx.LogEvent(WorldEventKind.RelicFound, $"{finder.Id.Value}|{artifact.Id}|{item}|{arrival.From}", Source, foundEvent));
        }
    }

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
            PowerArtifacts.Remember(world, item, ctx.LogEvent(WorldEventKind.RelicMade, $"{maker.Id.Value}|{artifact.Id}|{item}|{of}", Source, raw.Event));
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
