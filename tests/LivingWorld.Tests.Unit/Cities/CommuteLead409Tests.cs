using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#409: no passo fino a saída para o turno (e para a cama noutro lugar) conta o caminho real em ms. Antes, sem o ritmo pessoal ou com cargo no local, a ida de segundos contava como uma hora:
/// a pessoa saía uma hora antes e ficava essa hora no posto. A ida de horas do mapa de região segue coberta.</summary>
public class CommuteLead409Tests
{
    private sealed record Leave(string Name, long LeadMs, long PathMs);

    /// <summary>As saídas de casa para o turno: quanto falta para o começo dele e quanto o caminho dura, no instante da saída. Quem sai com o turno já correndo (voltou do almoço) não conta.</summary>
    private static void Watch(WorldState w, Dictionary<long, bool> travelling, List<Leave> leaves)
    {
        long now = w.CurrentDate.TotalMilliseconds;
        foreach (var n in w.Npcs)
        {
            bool going = n.IsAlive && n.CurrentAction == ActionType.Travel && n.TravelPurpose == ActionType.Work && n.TravelLegTo is not null;
            bool was = travelling.GetValueOrDefault(n.Id.Value);
            travelling[n.Id.Value] = going;
            if (!going || was) continue;
            long left = n.ActionStartedAtMs;
            var profession = n.Profession == ProfessionType.None ? (ProfessionType?)null : n.Profession;
            var stage = w.LifeStageRules.LifeStageOf(n.AgeYears(w.CurrentDate));
            if (CareerRoutine.AtMs(w, n, w.ActionCatalog, profession, stage, left) == ActionType.Work) continue;
            long start = BehaviorDecisionSystem.NextStartMs(w, n, w.ActionCatalog, profession, stage, left, ActionType.Work, 24 * WorldMillis.PerHour);
            if (start != long.MaxValue) leaves.Add(new Leave(n.Name, start - left, n.TravelLegEndMs - left));
        }
    }

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(4UL)]
    public void In_the_sandbox_a_walk_of_seconds_leaves_minutes_before_the_shift_not_an_hour(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var leaves = new List<Leave>();
        var travelling = new Dictionary<long, bool>();
        Live(run, 7, w => Watch(w, travelling, leaves));
        Assert.True(leaves.Count >= 5, $"só {leaves.Count} saídas para o turno em 7 dias");
        Assert.All(leaves, l => Assert.True(l.PathMs <= 5 * 60_000L, $"{l.Name}: a ida dura {l.PathMs / 1000} s; a premissa é a ida curta"));
        Assert.All(leaves, l => Assert.True(l.LeadMs <= 15 * 60_000L, $"{l.Name}: saiu {l.LeadMs / 60_000.0:F1} min antes do turno para uma ida de {l.PathMs / 1000} s"));
    }

    /// <summary>O mundo salvo antes da #409 com alguém a caminho do posto uma hora antes do turno: reaberto, a pessoa chega na hora da perna gravada, não fica presa no caminho e trabalha quando o turno começa.</summary>
    [Theory]
    [InlineData(275UL, false)]
    [InlineData(11UL, false)]
    [InlineData(4UL, false)]
    [InlineData(275UL, true)]
    [InlineData(11UL, true)]
    [InlineData(4UL, true)]
    public void Who_was_saved_on_the_way_an_hour_early_arrives_and_works_the_shift(ulong seed, bool positional)
    {
        const long Minute = 60_000L;
        var run = Couple(body: false, 7, seed);
        Npc? early = null;
        long start = 0;
        Live(run, 3, w =>
        {
            long at = w.CurrentDate.TotalMilliseconds;
            if (early is not null || at < 24 * WorldMillis.PerHour) return;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.CurrentAction != ActionType.Idle || n.BodyTask is not null || n.Household is not { } h || n.CurrentLocation != w.FindHousehold(h)!.Location) continue;
                var profession = n.Profession == ProfessionType.None ? (ProfessionType?)null : n.Profession;
                var stage = w.LifeStageRules.LifeStageOf(n.AgeYears(w.CurrentDate));
                if (CareerRoutine.AtMs(w, n, w.ActionCatalog, profession, stage, at) == ActionType.Work) continue;
                long next = BehaviorDecisionSystem.NextStartMs(w, n, w.ActionCatalog, profession, stage, at, ActionType.Work, 24 * WorldMillis.PerHour);
                if (next == long.MaxValue || next - at < 45 * Minute || next - at > 65 * Minute) continue;
                n.SetCurrentActionAtMs(ActionType.Travel, at); // a saída de antes: a ida de segundos contada como uma hora
                n.SetTravelPurpose(ActionType.Work);
                if (BehaviorDecisionSystem.TravelLegFresh(w, n, LivingWorld.Simulation.Economy.Market.MarketIndex.BuildForTick(w)) is not { } leg) { n.SetCurrentActionAtMs(ActionType.Idle, at); continue; }
                n.SetTravelLeg(leg.To, leg.EndMs);
                w.ReplaceNpcWakeAtMs(n.Id.Value, leg.EndMs);
                (early, start) = (n, next);
                Saved = WorldSnapshot.Serialize(w);
                return;
            }
        });
        Assert.NotNull(early);

        var world = WorldSnapshot.Deserialize(Saved!);
        if (positional) world = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _)); // o formato binário das gravações do servidor
        var clock = run.Clock;
        var walker = world.FindNpc(early.Id)!;
        var post = world.FindWorkplace(walker.Employer!.Value)!.Location; // #772: a perna acaba no posto da pessoa, que pode ser fora do prédio
        long arrival = walker.TravelLegEndMs, arrived = 0, worked = 0;
        Assert.Equal((ActionType.Travel, ActionType.Work), (walker.CurrentAction, walker.TravelPurpose));
        while (world.CurrentDate.TotalMilliseconds < start + 30 * Minute && worked == 0)
        {
            clock.Run(world, 1, 10_000);
            long at = world.CurrentDate.TotalMilliseconds;
            if (arrived == 0 && walker.CurrentLocation == post) arrived = at;
            if (at >= start && walker.CurrentLocation == post && walker.CurrentAction == ActionType.Work) worked = at;
        }

        Assert.InRange(arrived, arrival, arrival + Minute);
        Assert.True(worked > 0, $"{walker.Name}: 30 min depois do começo do turno está em {walker.CurrentLocation} ({walker.CurrentAction}), não no posto {post}");
    }

    private string? Saved { get; set; }

    /// <summary>O outro lado: no mapa de região (célula de ~250 m) o posto a 28 células fica a horas de caminho. A pessoa sai essas horas antes do turno da tabela e chega no começo dele.</summary>
    [Fact]
    public void On_the_regional_map_a_trip_of_hours_leaves_hours_before_and_arrives_when_the_shift_starts()
    {
        const int shiftHour = 14;
        const long H = WorldMillis.PerHour;
        var table = ActionCatalog.Create(Enum.GetValues<ActionType>().ToDictionary(a => a, _ => 4), [new RoutineSlot(null, LifeStage.Adult, shiftHour, 20, ActionType.Work)], ActionType.Idle).Value!;
        var (world, clock) = ScenarioRunner.Create(3, actionCatalog: table, costWeights: ScenarioRunner.RegionalCostWeights);
        clock.Run(world, 48); // a contratação diária já empregou gente
        while (world.CurrentDate.Hour != 1) clock.Run(world, 1);
        var npc = world.Npcs.First(n => n.IsAlive && n.Employer is not null && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult);
        var work = world.FindWorkplace(npc.Employer!.Value)!.Location;
        npc.ExitBuilding(); // o corpo sai do prédio antes de ir para longe: a viagem parte de onde ele está (#614)
        npc.MoveTo(new CellCoord(work.X + 28, work.Y + 28), world.CurrentDate.TotalHours);
        world.TickDeltaMs = 300_000;
        long path = BehaviorDecisionSystem.CommuteLeadMs(world, npc, ActionType.Work);
        Assert.True(path >= 2 * H, $"a premissa é a ida de horas: {path / 60_000} min");
        long start = world.CurrentDate.TotalMilliseconds + (shiftHour - 1) * H;

        world.CurrentDate = world.CurrentDate.AddMilliseconds(start - path - 30 * 60_000L - world.CurrentDate.TotalMilliseconds); // meia hora antes da hora de sair
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var set in new Action<int, long>[] { npc.SetHunger, npc.SetThirst, (v, t) => npc.SetSleep(v, t), npc.SetSocial }) set(100, world.CurrentDate.TotalHours);
        npc.SetCurrentActionAtMs(ActionType.Idle, now);
        Assert.Equal(start - path, NpcWakeScheduler.RoutineBoundaryWakeMs(npc, table, now, world, null)); // a saída marcada: o começo do turno menos o caminho

        // e o mundo que anda (5 min por passo) a põe a caminho nessa hora, não antes nem no começo do turno
        world.ReplaceNpcWakeAtMs(npc.Id.Value, start - path);
        while (world.CurrentDate.TotalMilliseconds < start && npc.TravelPurpose != ActionType.Work) clock.Run(world, 1, 300_000);
        Assert.Equal((ActionType.Travel, ActionType.Work), (npc.CurrentAction, npc.TravelPurpose));
        Assert.InRange(npc.ActionStartedAtMs, start - path, start - path + 300_000);
        Assert.InRange(npc.TravelLegEndMs, start - 10 * 60_000L, start + 10 * 60_000L);
    }
}
