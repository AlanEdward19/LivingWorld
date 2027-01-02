using System.Globalization;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Press;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: a imprensa. Uma vez por dia cada jornal fica sabendo do que houve, põe gente atrás e fecha a edição da manhã; o resto são eventos (o repórter que vai ao lugar, a hora de sair). Redação
/// vazia não publica. Sem o bloco <c>Press</c>, sai na primeira linha.</summary>
[LivingCapability("PRESS", Events = [WorldEventKind.NewsPublished, WorldEventKind.SecretBlackmailed, WorldEventKind.SecretSold],
    Consumers = ["cognition.gossip", "population.honor", "crime.justice", "player.press"])]
public sealed class PressSystem : ISimulationSystem
{
    public const string SystemName = "press";
    internal const string Edition = "edition", Trip = "trip", There = "there", Back = "back", Reading = "reading";
    private const int NoticeKeep = 60;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.PressRules is not { } rules || world.Press is not { } press) return;
        long now = ctx.CurrentMs, dayMs = (long)world.Calendar.HoursPerDay * WorldMillis.PerHour, day = now / dayMs;
        PressAgenda.Daily(world, ctx, day);
        foreach (var outlet in rules.Outlets)
        {
            var staff = Staff(world, outlet);
            var desk = Desk(world, press, outlet, staff);
            if (desk is null || (staff = Ready(world, ctx, outlet, desk, staff)).Count == 0) continue;
            Hear(world, ctx, rules, outlet, desk, staff, day);
            PressSecrets.Follow(world, ctx, rules, outlet, desk, staff, day);
            ctx.ScheduleEventAtMs(day * dayMs + (long)outlet.Hour * dayMs / 24, SystemName, $"{Edition}|{outlet.Id}");
        }
        PressSecrets.Daily(world, ctx, rules, day);
        press.Leads.RemoveAll(l => now - l.Ms > rules.LeadDays * dayMs);
        world.PressChanged();
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (world.PressRules is not { } rules || world.Press is not { } press || evt.Payload?.Split('|') is not { Length: >= 2 } p) return;
        if (rules.Outlets.FirstOrDefault(o => o.Id == p[1]) is not { } outlet || press.DeskOf(outlet.Id) is not { } desk) return;
        switch (p[0])
        {
            case Edition:
                PressEditor.Close(world, ctx, rules, outlet, desk, Staff(world, outlet));
                break;
            case Reading when p.Length == 3 && desk.Editions.Find(e => e.No == Id(p[2])) is { } edition:
                PressReaders.Spread(world, ctx, rules, outlet, desk, edition);
                break;
            case Trip or There or Back when p.Length == 4 && press.LeadOf(Id(p[2])) is { } lead && world.FindNpc(new NpcId(Id(p[3]))) is { IsAlive: true } npc:
                PressTrips.Step(world, ctx, rules, outlet, lead, npc, p[0], evt.TargetMs);
                break;
            case There or Back when p.Length == 4 && world.FindNpc(new NpcId(Id(p[3]))) is { IsAlive: true } late: // a pista venceu com ele na rua
                PressTrips.Release(world, late);
                break;
        }
        world.PressChanged();
    }

    private static long Id(string text) => long.Parse(text, CultureInfo.InvariantCulture);

    // ---------------- quem faz ----------------

    /// <summary>Quem trabalha no jornal, em ordem de id.</summary>
    internal static List<Npc> Staff(WorldState world, PressOutlet outlet)
    {
        var staff = new List<Npc>();
        if (outlet.Career is null || world.Careers is not { } careers) return staff;
        foreach (var job in careers.Jobs)
            if (job.Career == outlet.Career && world.FindNpc(new NpcId(job.Npc)) is { IsAlive: true } npc && !world.IsHeld(npc.Id)) staff.Add(npc);
        return staff;
    }

    /// <summary>O caixa de onde o jornal paga e para onde o leitor paga.</summary>
    internal static Workplace? Till(WorldState world, PressOutlet outlet, Npc? worker) =>
        outlet.Career is not null && worker is not null && world.Careers?.JobOf(worker.Id.Value) is { } job ? world.FindWorkplace(new WorkplaceId(job.Employer)) : null;

    private static PressDesk? Desk(WorldState world, PressLedger press, PressOutlet outlet, List<Npc> staff)
    {
        if (press.DeskOf(outlet.Id) is { } desk) return desk;
        var city = outlet.City is { } name ? world.ActiveCities().FirstOrDefault(c => c.Name == name)
            : (Till(world, outlet, staff.FirstOrDefault())?.City is { } at ? world.FindCity(at) : null) ?? world.ActiveCities().FirstOrDefault();
        if (city is null) return null;
        press.Desks.Add(desk = new PressDesk { Outlet = outlet.Id, City = city.Id.Value });
        return desk;
    }

    /// <summary>Quem está de serviço: a redação, ou o morador que faz o jornal da vila. Ele é escolhido pelo jeito, e outro entra quando ele morre, se muda ou é preso.</summary>
    private static List<Npc> Ready(WorldState world, TickContext ctx, PressOutlet outlet, PressDesk desk, List<Npc> staff)
    {
        if (!outlet.Voice) return staff;
        if (Works(world, outlet, desk, world.FindNpc(new NpcId(desk.Voice)))) return [world.FindNpc(new NpcId(desk.Voice))!];
        Npc? best = null;
        double most = -1;
        var rng = ctx.OneShot($"press-voice-{outlet.Id}-{ctx.CurrentTick}");
        foreach (var npc in world.AliveNpcIndex.LivingIn(new CityId(desk.City)))
        {
            double worth = npc.Personality.Extroversion + 0.5 * npc.Personality.Openness + 20 * rng.NextDouble();
            if (worth > most && Works(world, outlet, desk, npc)) (best, most) = (npc, worth);
        }
        desk.Voice = best?.Id.Value ?? -1;
        return best is null ? [] : [best];
    }

    private static bool Works(WorldState world, PressOutlet outlet, PressDesk desk, Npc? npc) =>
        npc is { IsAlive: true } && npc.City.Value == desk.City && npc.AgeYears(world.CurrentDate) is >= 16 and < 75 && !world.IsHeld(npc.Id) && (!outlet.Folk || Folk(world, npc));

    /// <summary>É do povo escondido, ou mora com ele.</summary>
    internal static bool Folk(WorldState world, Npc npc) => StudyPeople.Rules(world) is { } study && StudyPeople.Knows(world, study, npc);

    // ---------------- o que chega à redação ----------------

    /// <summary>Cada pista chega, ou não, a cada jornal: por quem viu e conta, pela polícia, pelo tamanho do que houve e pela distância. Quem pega a pista ouve quem viu.</summary>
    private static void Hear(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, PressDesk desk, List<Npc> staff, long day)
    {
        var busy = new Dictionary<long, int>();
        int trips = 0;
        foreach (var lead in world.Press!.Leads)
        {
            var topic = PressWords.Default.Topics[lead.Topic];
            if (topic.Folk != outlet.Folk && (topic.Folk || !Reaches(world, lead))) continue;
            if (PressWords.Default.WeightOf(rules, outlet, lead.Topic) <= 0) continue; // no povo escondido, um feitiço não é notícia
            var known = lead.Known.Find(k => k.Outlet == outlet.Id);
            if (known is null)
            {
                int weight = PressWords.Default.WeightOf(rules, outlet, lead.Topic), seers = lead.Seers.Count(s => s.Npc >= 0) + Math.Min(6, lead.Crowd);
                double chance = lead.Official ? 0.9 : 0.35 + 0.15 * seers + weight / 200.0;
                if (lead.City != desk.City) chance *= 0.3 + weight / 120.0; // de longe só chega o que é grande
                var draw = ctx.OneShot($"press-learn-{lead.Id}-{outlet.Id}-{day}");
                if (draw.NextDouble() >= Math.Min(0.97, chance)) continue;
                known = new PressKnown { Outlet = outlet.Id, Reporter = Assign(world, desk, lead, staff, busy, draw).Id.Value };
                lead.Known.Add(known);
            }
            if (known.Stage != PressKnown.Heard || world.FindNpc(new NpcId(known.Reporter)) is not { IsAlive: true } reporter) continue;
            PressTalk.Interview(world, ctx, rules, outlet, lead, known, reporter, there: false);
            if (lead.City != desk.City || !world.Map.TryGetCell(new CellCoord(lead.X, lead.Y), out _) || trips >= Math.Max(1, staff.Count / 2)) continue;
            trips++;
            PressTrips.Plan(world, ctx, outlet, lead, reporter, day, trips);
        }
    }

    /// <summary>O jornal do povo escondido só conta do resto do mundo o que é público ou o que um dos seus viu.</summary>
    private static bool Reaches(WorldState world, PressLead lead) =>
        lead.Official || lead.Seers.Exists(s => s.Npc >= 0 && world.FindNpc(new NpcId(s.Npc)) is { } who && Folk(world, who)) || world.FindNpc(new NpcId(lead.Actor)) is { } actor && Folk(world, actor);

    /// <summary>Quem já acompanha a pessoa fica com a história; senão, quem tem menos na mão. O chefe da redação só pega o que sobra.</summary>
    private static Npc Assign(WorldState world, PressDesk desk, PressLead lead, List<Npc> staff, Dictionary<long, int> busy, WorldRng rng)
    {
        Npc? best = null;
        double most = double.MinValue;
        long follows = PressEditor.StoryOf(world, desk, lead)?.Reporter ?? -1;
        foreach (var npc in staff)
        {
            double worth = (npc.Id.Value == follows ? 5 : 0) - busy.GetValueOrDefault(npc.Id.Value) + npc.Personality.Openness / 200.0 + rng.NextDouble();
            if (worth > most) (best, most) = (npc, worth);
        }
        busy[best!.Id.Value] = busy.GetValueOrDefault(best.Id.Value) + 1;
        return best;
    }

    internal static void Tell(WorldState world, TickContext ctx, Npc npc, string text, string? verb = null)
    {
        if (npc.ControllerId is null) return;
        world.CareersLedger().Notify(ctx.CurrentMs, npc.Id.Value, npc.Household?.Value ?? 0, SystemName, text, 0, verb, CareerWork.CatalogOf(world)?.Rules.NoticeKeep ?? NoticeKeep);
        world.CareersChanged();
    }
}
