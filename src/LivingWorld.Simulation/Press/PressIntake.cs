using System.Globalization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Emergencies;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: o que aconteceu e pode virar matéria. Guarda a pista com quem viu e quanto cada um viu; sem testemunha e sem fonte oficial não há pista. Só é chamado no mundo com imprensa.</summary>
internal static class PressIntake
{
    private const int MaxSeers = 24;

    /// <summary>Por quantos dias uma corrida ou um poder à mostra de quem o jornal já conhece não é novidade.</summary>
    private const int UsedToDays = 20;

    // ---------------- o que o mundo registra ----------------

    internal static void OnEvent(WorldState world, TickContext ctx, WorldEventKind kind, string payload, string source)
    {
        if (!Listens(kind) || SignificanceCalculator.IsOfNature(source)) return;
        var p = payload.Split('|');
        switch (kind)
        {
            case WorldEventKind.Assault: // quem feriu e quem apanhou; em casa, às escondidas, é outro evento
                if (Person(world, p, 0) is { } hitter && Person(world, p, 1) is { } hurt)
                    Crime(world, ctx, p[4] == "morto" ? "murder" : "assault", hitter, hurt, official: p[4] == "morto", dead: p[4] == "morto" ? 1 : 0);
                break;
            case WorldEventKind.Homicide when Person(world, p, 0) is { } dead:
                Put(world, ctx, new PressLead { Topic = "murder", Victim = dead.Id.Value, Child = Child(world, dead), Official = true, Dead = 1 }, Nearest(world, dead.CurrentLocation), dead.CurrentLocation);
                break;
            case WorldEventKind.TheftCommitted when p[7] == "levou" && Person(world, p, 0) is { } thief:
                Theft(world, ctx, thief, Person(world, p, 1), Long(p, 6), Long(p, 8), Long(p, 9));
                break;
            case WorldEventKind.KidnappingEnded when Person(world, p, 0) is { } free: // só volta nos jornais quem os jornais souberam que sumiu
                bool missed = world.Press!.Agenda.Remove(AwayKey(free.Id.Value), out long told);
                if (missed) world.PressChanged();
                if (!missed || !free.IsAlive || p[2] is not ("resgate" or "soltura" or "fuga" or "achada")) break;
                var back = HomeOf(world, free);
                Put(world, ctx, new PressLead { Topic = "kidnap-end", Victim = free.Id.Value, Child = Child(world, free), Nameless = told < 0, Official = true }, Nearest(world, back), back);
                break;
            case WorldEventKind.Verdict when p[4] == "culpado" && !RefusedBirths.IsSecret(p[3]) && Person(world, p, 0) is { } convict: // a vítima nunca sai
                Put(world, ctx, new PressLead { Topic = "verdict", Actor = convict.Id.Value, Thing = p[3], Official = true }, Court(world, Long(p, 2), convict), world.FindCity(Court(world, Long(p, 2), convict))?.Location ?? convict.CurrentLocation, named: true);
                break;
            case WorldEventKind.Executed when Person(world, p, 0) is { } hanged:
                Put(world, ctx, new PressLead { Topic = "execution", Actor = hanged.Id.Value, Official = true }, Nearest(world, hanged.CurrentLocation), hanged.CurrentLocation, named: true);
                break;
            case WorldEventKind.FireOut when Long(p, 6) >= 100 || Long(p, 9) > 0:
                var burnt = new CellCoord((int)Long(p, 1), (int)Long(p, 2));
                Put(world, ctx, new PressLead { Topic = "fire", Count = Long(p, 7), Dead = (int)Long(p, 9), Official = true }, Nearest(world, burnt), burnt);
                break;
            case WorldEventKind.AsteroidImpact:
                Everywhere(world, ctx, "asteroid", (long)double.Parse(p[2], CultureInfo.InvariantCulture));
                break;
            case WorldEventKind.GridFailure:
                Everywhere(world, ctx, "blackout", (long)double.Parse(p[2], CultureInfo.InvariantCulture));
                break;
            case WorldEventKind.GalePassed:
                Everywhere(world, ctx, "gale", Long(p, 1));
                break;
            case WorldEventKind.OutbreakStarted when Guid.TryParse(p[2], out var sick):
                if (world.FindCity(new CityId(sick)) is { } ill) Put(world, ctx, new PressLead { Topic = "outbreak", Official = true }, ill.Id, ill.Location);
                break;
            case WorldEventKind.HouseDestroyed or WorldEventKind.BuildingWrecked when world.FindBuilding(new BuildingId(Long(p, 1))) is { } fell:
                var ruin = fell.Position ?? world.FindCity(fell.City)?.Location ?? default;
                Put(world, ctx, new PressLead { Topic = "wreck", Official = true }, fell.City, ruin);
                break;
            case WorldEventKind.OfficeTaken when Person(world, p, 0) is { } officer:
                Put(world, ctx, new PressLead { Topic = "office", Actor = officer.Id.Value, Thing = p[2], Official = true }, Guid.TryParse(p[1], out var seat) ? new CityId(seat) : officer.City, officer.CurrentLocation, named: true);
                break;
            case WorldEventKind.BuildWorkStarted when p.Length > 5 && p[5] == "cidade" && Guid.TryParse(p[1], out var builder) && world.FindCity(new CityId(builder)) is { } works: // a obra pública
                Put(world, ctx, new PressLead { Topic = "works", Official = true }, works.Id, new CellCoord((int)Long(p, 3), (int)Long(p, 4)));
                break;
            case WorldEventKind.BuildWorkDone when Guid.TryParse(p[1], out var owner) && world.FindCity(new CityId(owner)) is { } grown:
                Put(world, ctx, new PressLead { Topic = "built", Count = Long(p, 9), Official = true }, grown.Id, new CellCoord((int)Long(p, 3), (int)Long(p, 4)));
                break;
            case WorldEventKind.WorkplaceBankrupt when world.FindWorkplace(new WorkplaceId(Long(p, 0))) is { } broke:
                Put(world, ctx, new PressLead { Topic = "bankrupt", Count = Long(p, 5), Official = true }, broke.City, broke.Location);
                break;
            case WorldEventKind.VehicleCrashed when Person(world, p, 0) is { } driver: // o nome de quem dirigia não sai
                Put(world, ctx, new PressLead { Topic = "crash", Official = true }, Nearest(world, new CellCoord((int)Long(p, 2), (int)Long(p, 3))), new CellCoord((int)Long(p, 2), (int)Long(p, 3)));
                break;
            case WorldEventKind.Banished when p[3] == "sentenca" && !RefusedBirths.IsSecret(p[2]) && Person(world, p, 0) is { } exile: // quem fugiu antes da sentença não foi banido pela corte
                Put(world, ctx, new PressLead { Topic = "banished", Actor = exile.Id.Value, Official = true }, Court(world, Long(p, 1), exile), exile.CurrentLocation, named: true);
                break;
            case WorldEventKind.RetiredFromWork when Person(world, p, 0) is { } rests:
                Put(world, ctx, new PressLead { Topic = "retired", Actor = rests.Id.Value, Count = rests.AgeYears(world.CurrentDate), Official = true }, rests.City, rests.CurrentLocation, named: true);
                break;
            case WorldEventKind.VentureFounded when Person(world, p, 1) is { } founder:
                Put(world, ctx, new PressLead { Topic = "venture", Actor = founder.Id.Value, Official = true }, Nearest(world, founder.CurrentLocation), founder.CurrentLocation, named: true);
                break;
            case WorldEventKind.DesignPrototyped when p[2] == "0" && Person(world, p, 0) is { } inventor:
                Put(world, ctx, new PressLead { Topic = "invention", Actor = inventor.Id.Value, Official = true }, Nearest(world, inventor.CurrentLocation), inventor.CurrentLocation, named: true);
                break;
            case WorldEventKind.Marriage when Person(world, p, 0) is { } one && Person(world, p, 1) is { } two && !Child(world, one) && !Child(world, two):
                Put(world, ctx, new PressLead { Topic = "wedding", Actor = one.Id.Value, Victim = two.Id.Value, Official = true }, Nearest(world, one.CurrentLocation), one.CurrentLocation, named: true);
                break;
            case WorldEventKind.Birth when Person(world, p, 0) is { } baby:
                Put(world, ctx, new PressLead { Topic = "birth", Official = true }, Nearest(world, baby.CurrentLocation), baby.CurrentLocation);
                break;
            case WorldEventKind.OldAge or WorldEventKind.Disease when Person(world, p, 0) is { } gone && !Child(world, gone):
                Put(world, ctx, new PressLead { Topic = "obituary", Victim = gone.Id.Value, Count = gone.AgeYears(world.CurrentDate), Official = true }, Nearest(world, gone.CurrentLocation), gone.CurrentLocation);
                break;
            case WorldEventKind.PowerSecretBroken when Person(world, p, 0) is { } shower:
                Put(world, ctx, new PressLead { Topic = "secret-broken", Actor = shower.Id.Value, Official = true }, Nearest(world, shower.CurrentLocation), shower.CurrentLocation, named: true);
                break;
            case WorldEventKind.PowerTrialHeld when Person(world, p, 0) is { } tried:
                Put(world, ctx, new PressLead { Topic = Long(p, 3) > 0 ? "trial" : "trial-free", Actor = tried.Id.Value, Count = Long(p, 3), Official = true }, Nearest(world, tried.CurrentLocation), tried.CurrentLocation, named: true);
                break;
            case WorldEventKind.PowerMatchPlayed or WorldEventKind.PowerCupWon when world.Cities is [var home, ..]:
                bool cup = kind == WorldEventKind.PowerCupWon, second = !cup && Long(p, 4) > Long(p, 2);
                Put(world, ctx, new PressLead { Topic = cup ? "cup" : "match", Thing = House(world, p[second ? 3 : 1]), Count = Long(p, second ? 4 : 2), Official = true }, home.Id, home.Location);
                break;
        }
    }

    /// <summary>A cidade da corte que julgou: a do caso.</summary>
    private static CityId Court(WorldState world, long caseId, Npc convict) => world.Crime?.Cases.Find(c => c.Id == caseId) is { } tried ? new CityId(tried.City) : convict.City;

    /// <summary>A marca de quem já se sabe que sumiu: a hora; negativa quando o nome não pode sair.</summary>
    private static string AwayKey(long victim) => string.Create(CultureInfo.InvariantCulture, $"away|{victim}");

    private static CellCoord HomeOf(WorldState world, Npc npc) => (npc.Household is { } home ? world.FindHousehold(home)?.Location : null) ?? world.FindCity(npc.City)?.Location ?? default;

    /// <summary>Alguém viu uma pessoa ser levada à força, e de onde. O cativeiro o jornal não sabe.</summary>
    internal static void Taken(WorldState world, TickContext ctx, Npc victim, string motive, CellCoord from) => Away(world, ctx, victim, "kidnap", motive, from);

    private static void Away(WorldState world, TickContext ctx, Npc victim, string topic, string motive, CellCoord at)
    {
        bool nameless = motive == "posse";
        if (world.Crime?.CaptivityOf(victim.Id.Value) is not null) world.Press!.Agenda[AwayKey(victim.Id.Value)] = nameless ? -1 - ctx.CurrentTick : ctx.CurrentTick;
        Put(world, ctx, new PressLead { Topic = topic, Victim = victim.Id.Value, Child = Child(world, victim), Nameless = nameless, Official = true }, Nearest(world, at), at);
    }

    /// <summary>Ninguém viu, mas quem mora com a pessoa dá falta depois de umas horas sem ela aparecer.</summary>
    internal static void Missed(WorldState world, TickContext ctx)
    {
        if (world.Crime?.Captives is not { } captives) return;
        foreach (var held in captives)
            if (ctx.CurrentTick - held.StartTick >= MissedHours && !world.Press!.Agenda.ContainsKey(AwayKey(held.Victim)) && world.FindNpc(new NpcId(held.Victim)) is { IsAlive: true, Household: { } home } gone
                && world.FindHousehold(home)?.Members.Any(m => m != gone.Id && world.FindNpc(m) is { IsAlive: true } kin && !Child(world, kin) && !world.IsHeld(m)) == true)
                Away(world, ctx, gone, "missing", held.Motive, HomeOf(world, gone));
    }

    private const int MissedHours = 6;

    private static bool Listens(WorldEventKind kind) => kind is WorldEventKind.Assault or WorldEventKind.Homicide or WorldEventKind.TheftCommitted
        or WorldEventKind.KidnappingEnded or WorldEventKind.Verdict or WorldEventKind.Executed or WorldEventKind.FireOut or WorldEventKind.AsteroidImpact or WorldEventKind.GridFailure
        or WorldEventKind.GalePassed or WorldEventKind.OutbreakStarted or WorldEventKind.HouseDestroyed or WorldEventKind.BuildingWrecked or WorldEventKind.OfficeTaken
        or WorldEventKind.VentureFounded or WorldEventKind.DesignPrototyped or WorldEventKind.Marriage or WorldEventKind.Birth or WorldEventKind.OldAge or WorldEventKind.Disease
        or WorldEventKind.PowerSecretBroken or WorldEventKind.PowerTrialHeld or WorldEventKind.PowerMatchPlayed or WorldEventKind.PowerCupWon or WorldEventKind.BuildWorkStarted
        or WorldEventKind.BuildWorkDone or WorldEventKind.WorkplaceBankrupt or WorldEventKind.VehicleCrashed or WorldEventKind.Banished or WorldEventKind.RetiredFromWork;

    private static string House(WorldState world, string id) =>
        world.Extraordinary.Study?.Society?.Schools.SelectMany(s => s.Houses).FirstOrDefault(h => h.Id == id)?.Name ?? id;

    /// <summary>O furto só tem autor se alguém o aponta: quem sabe do caso e quem ele acusa (que pode não ser quem foi). Sem testemunha, a desconfiança da vítima não é testemunho. A vítima que não viu dá queixa do que sumiu, e de mais nada.</summary>
    private static void Theft(WorldState world, TickContext ctx, Npc thief, Npc? victim, long value, long seers, long caseId)
    {
        var at = PlayerGround.PoseOf(world, thief);
        var told = world.Crime?.Cases.Find(c => c.Id == caseId);
        var accused = told is { Accused: >= 0 } && (seers > 0 || told.Witnesses > 0) ? world.FindNpc(new NpcId(told.Accused)) : null;
        var lead = new PressLead { Topic = "theft", Actor = accused?.Id.Value ?? -1, Victim = victim?.Id.Value ?? -1, Child = victim is not null && Child(world, victim), Official = value >= 200, Count = value };
        bool hearsay = told?.Knowers.Count(k => k.Accused == told.Accused) > seers; // mais gente aponta do que viu: a vítima ausente soube por quem viu
        if (accused is not null)
            foreach (var knower in told!.Knowers)
                if (!(hearsay && knower.Npc == victim?.Id.Value) && knower.Accused == accused.Id.Value && lead.Seers.Count < MaxSeers && world.FindNpc(new NpcId(knower.Npc)) is { } who && who.Id != accused.Id) lead.Seers.Add(new PressSeer(knower.Npc, LevelOf(world, who, accused)));
        if (victim is { IsAlive: true } && !lead.Seers.Exists(s => s.Npc == victim.Id.Value)) lead.Seers.Add(new PressSeer(victim.Id.Value, PressLevel.None));
        if (lead.Actor >= 0 && lead.Seers.TrueForAll(s => s.Level == PressLevel.None)) lead.Actor = -1;
        Put(world, ctx, lead, Nearest(world, at), at);
    }

    private static void Crime(WorldState world, TickContext ctx, string topic, Npc actor, Npc? victim, bool official, int dead = 0, long count = 0)
    {
        var lead = new PressLead
        {
            Topic = topic,
            Actor = actor.Id.Value,
            Victim = victim?.Id.Value ?? -1,
            Child = victim is not null && Child(world, victim),
            Official = official,
            Dead = dead,
            Count = count,
            Seers = Watchers(world, actor),
        };
        if (victim is { IsAlive: true }) See(world, lead, victim, actor);
        Put(world, ctx, lead, Nearest(world, PlayerGround.PoseOf(world, actor)), PlayerGround.PoseOf(world, actor));
    }

    private static void Everywhere(WorldState world, TickContext ctx, string topic, long count)
    {
        if (world.ActiveCities().FirstOrDefault() is { } city) Put(world, ctx, new PressLead { Topic = topic, Count = count, Official = true }, city.Id, city.Location);
    }

    // ---------------- o que as pessoas veem ----------------

    /// <summary>Uma emergência acabou: o salvamento, com quem salvou, ou o que se perdeu.</summary>
    internal static void Ended(WorldState world, TickContext ctx, EmergencyScene scene, bool good, long now, Npc?[] lived)
    {
        if (scene.Kind == EmergencyScene.Flight) return;
        var (x, y, _) = scene.At(now);
        var at = new CellCoord((int)x, (int)y);
        var hero = good ? lived.FirstOrDefault(n => n is not null && n.Id.Value != scene.Who && scene.Held?.Contains(n.Id.Value) != true) : null;
        bool robbed = scene.Kind is EmergencyScene.Holdup or EmergencyScene.Robbery;
        string? topic = scene.Kind switch
        {
            EmergencyScene.Plane => hero is not null ? "rescue-plane" : good ? null : "plane-crash",
            EmergencyScene.Holdup or EmergencyScene.Robbery => hero is not null ? "rescue-holdup" : good ? null : scene.Kind == EmergencyScene.Robbery ? "robbery" : "holdup",
            _ => hero is not null ? "rescue-fall" : good ? null : "fall",
        };
        if (topic is null) return;
        var actor = hero ?? (robbed ? world.FindNpc(new NpcId(scene.Who)) : null);
        var victim = robbed ? scene.Held is [var held, ..] ? held : -1 : scene.Aircraft ? -1 : scene.Who;
        var lead = new PressLead
        {
            Topic = topic,
            Actor = actor?.Id.Value ?? -1,
            Victim = victim,
            Official = scene.Aircraft || topic == "fall",
            Count = scene.Taken,
            Dead = topic == "fall" && world.FindNpc(new NpcId(scene.Who)) is not { IsAlive: true } ? 1 : 0,
            Thing = scene.Aircraft ? world.EmergencyRules?.Flights?.FirstOrDefault(f => f.Id == scene.Line)?.Name : null,
            Crowd = scene.Aircraft ? world.EmergencyRules?.Flights?.FirstOrDefault(f => f.Id == scene.Line)?.Aboard ?? 0 : 0,
        };
        if (actor is not null)
        {
            lead.Seers = Watchers(world, actor);
            foreach (var n in lived) if (n is { IsAlive: true }) See(world, lead, n, actor);
            foreach (long id in scene.Held ?? []) if (world.FindNpc(new NpcId(id)) is { IsAlive: true } h) See(world, lead, h, actor);
            lead.Power = hero is not null && scene.Kind is EmergencyScene.Plane || PowerMobility.HeightM(world, actor) > 0 || HighSpeed.Blurred(world, actor);
        }
        Put(world, ctx, lead, Nearest(world, at), at);
    }

    /// <summary>Alguém passou correndo como ninguém corre, ou parou à vista.</summary>
    internal static void Ran(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<(Npc Who, bool Followed)> seen, bool shown)
    {
        bool masked = DoubleLife.Masked(world, npc);
        var best = seen.Any(s => s.Followed) ? masked ? PressLevel.Suit : PressLevel.Face : PressLevel.Blur;
        if (!Fresh(world, ctx, npc, best)) return;
        var lead = new PressLead { Topic = "runner", Actor = npc.Id.Value, Power = true };
        foreach (var (who, followed) in seen)
            if (lead.Seers.Count < MaxSeers && who.Household != npc.Household) lead.Seers.Add(new PressSeer(who.Id.Value, followed ? LevelOf(world, who, npc, followed: true) : PressLevel.Blur));
        Put(world, ctx, lead, Nearest(world, PlayerGround.PoseOf(world, npc)), PlayerGround.PoseOf(world, npc));
    }

    /// <summary>Um poder apareceu na rua.</summary>
    internal static void Shown(WorldState world, TickContext ctx, Npc npc)
    {
        if (!Fresh(world, ctx, npc, DoubleLife.Masked(world, npc) ? PressLevel.Suit : PressLevel.Face)) return;
        var seers = Watchers(world, npc);
        if (seers.Count > 0) Put(world, ctx, new PressLead { Topic = "power", Actor = npc.Id.Value, Power = true, Seers = seers }, Nearest(world, PlayerGround.PoseOf(world, npc)), PlayerGround.PoseOf(world, npc));
    }

    /// <summary>Ainda é novidade: nenhum jornal o mostrou tão bem há pouco, e a pista de hoje ainda não tem gente bastante. Barato: é perguntado a cada uso de poder.</summary>
    private static bool Fresh(WorldState world, TickContext ctx, Npc npc, PressLevel level)
    {
        long id = npc.Id.Value, old = ctx.CurrentMs - (long)UsedToDays * world.Calendar.HoursPerDay * WorldMillis.PerHour, day = Day(world, ctx.CurrentMs);
        foreach (var lead in world.Press!.Leads)
            if (lead.Actor == id && lead.Power && Day(world, lead.Ms) == day && lead.Seers.Count >= 6 && lead.Seers.Max(s => s.Level) >= level) return false;
        bool known = false;
        foreach (var desk in world.Press.Desks)
        {
            if (desk.StoryOf(id) is not { } story || story.Ms < old || story.LastLevel < level) return true;
            known = true;
        }
        return !known;
    }

    private static List<PressSeer> Watchers(WorldState world, Npc actor)
    {
        var all = new List<PressSeer>();
        foreach (var who in PowerWitness.Watching(world, actor))
            if (all.Count < MaxSeers && !(who.Household is { } home && home == actor.Household)) all.Add(new PressSeer(who.Id.Value, LevelOf(world, who, actor)));
        return all;
    }

    private static void See(WorldState world, PressLead lead, Npc who, Npc actor)
    {
        if (who.Id != actor.Id && !lead.Seers.Exists(s => s.Npc == who.Id.Value)) lead.Seers.Add(new PressSeer(who.Id.Value, LevelOf(world, who, actor)));
    }

    /// <summary>Quanto esta pessoa percebe de quem fez, agora: o rastro, a máscara, um rosto que não conhece, ou quem é.</summary>
    /// <param name="followed">O olho dele já o acompanhou: freou ali, mesmo que o corpo ainda deslize.</param>
    internal static PressLevel LevelOf(WorldState world, Npc observer, Npc actor, bool followed = false)
    {
        if (!followed && !HighSpeed.Recognizes(world, observer, actor)) return PressLevel.Blur;
        if (DoubleLife.Masked(world, actor)) return DoubleLife.Knows(world, actor, observer) ? PressLevel.Name : PressLevel.Suit;
        return Recognized(world, observer, actor);
    }

    /// <summary>Um rosto só tem nome para quem conhece a pessoa, ou leu ou ouviu falar dela pelo nome.</summary>
    private static PressLevel Recognized(WorldState world, Npc observer, Npc actor) =>
        DoubleLife.Acquainted(world, actor, observer) || observer.Psyche?.Heard?.Any(h => h.What == WorldEventKind.NewsPublished && h.Who == actor.Id.Value) == true ? PressLevel.Name : PressLevel.Face;

    // ---------------- guardar ----------------

    /// <param name="named">O registro público diz quem é.</param>
    internal static PressLead? Put(WorldState world, TickContext ctx, PressLead lead, CityId city, CellCoord at, bool named = false)
    {
        var press = world.Press!;
        if (named && lead.Actor >= 0) lead.Seers.Add(new PressSeer(-1, PressLevel.Name));
        if (!lead.Official && lead.Seers.Count == 0 && lead.Crowd == 0) return null; // ninguém viu
        (lead.Ms, lead.City, lead.X, lead.Y) = (ctx.CurrentMs, city.Value, at.X, at.Y);
        if (lead.Actor >= 0 && world.FindNpc(new NpcId(lead.Actor)) is { } actor) lead.Masked = DoubleLife.Masked(world, actor);
        if (Same(press, lead) is { } had) Join(had, lead);
        else
        {
            lead.Id = press.NextId++;
            press.Leads.Add(lead);
            if (press.Leads.Count > PressLedger.MaxLeads) press.Leads.RemoveAt(Lightest(press));
        }
        world.PressChanged();
        return lead;
    }

    /// <summary>O mesmo acontecimento contado de dois jeitos (o golpe e a morte, o salvamento e o poder que se viu): na mesma hora, com a mesma pessoa.</summary>
    private static PressLead? Same(PressLedger press, PressLead lead)
    {
        for (int i = press.Leads.Count - 1; i >= 0; i--)
        {
            var had = press.Leads[i];
            if (lead.Ms - had.Ms > WorldMillis.PerHour) return null;
            if (had.Known.Count > 0 || had.City != lead.City) continue;
            if (had.Topic == lead.Topic && lead.Actor < 0 && had.Actor < 0 && lead.Victim == had.Victim && had.X == lead.X && had.Y == lead.Y) return had;
            if (PressEditor.Rescue(had.Topic) && PressEditor.Crime(lead.Topic) || PressEditor.Crime(had.Topic) && PressEditor.Rescue(lead.Topic)) continue; // salvar e assaltar nunca são a mesma história
            if (lead.Actor >= 0 && had.Actor == lead.Actor && (Moment(had.Topic) && Moment(lead.Topic) || lead.Victim >= 0 && had.Victim == lead.Victim)) return had;
            if (lead.Topic == "murder" && had.Topic is "murder" or "assault" && lead.Victim == had.Victim) return had;
        }
        return null;
    }

    private static bool Moment(string topic) => topic is "runner" or "power" || topic.StartsWith("rescue", StringComparison.Ordinal) || topic is "holdup" or "robbery" or "theft";

    private static void Join(PressLead had, PressLead more)
    {
        var topics = PressWords.Default.Topics;
        if (topics[more.Topic].Weight > topics[had.Topic].Weight) (had.Topic, had.Thing, had.Count, had.X, had.Y) = (more.Topic, more.Thing, more.Count, more.X, more.Y);
        if (had.Actor < 0) had.Actor = more.Actor;
        if (had.Victim < 0) (had.Victim, had.Child) = (more.Victim, more.Child);
        had.Nameless |= more.Nameless;
        had.Power |= more.Power;
        had.Masked |= more.Masked;
        had.Official |= more.Official;
        had.Dead = Math.Max(had.Dead, more.Dead);
        had.Crowd = Math.Max(had.Crowd, more.Crowd);
        foreach (var seer in more.Seers)
        {
            int at = had.Seers.FindIndex(s => s.Npc == seer.Npc);
            if (at < 0) { if (had.Seers.Count < MaxSeers) had.Seers.Add(seer); }
            else if (seer.Level > had.Seers[at].Level) had.Seers[at] = seer;
        }
    }

    private static int Lightest(PressLedger press)
    {
        int least = 0;
        for (int i = 1; i < press.Leads.Count - 1; i++)
            if (PressWords.Default.Topics[press.Leads[i].Topic].Weight < PressWords.Default.Topics[press.Leads[least].Topic].Weight) least = i;
        return least;
    }

    internal static long Day(WorldState world, long ms) => ms / (WorldMillis.PerHour * (long)world.Calendar.HoursPerDay);

    internal static bool Child(WorldState world, Npc npc) => npc.AgeYears(world.CurrentDate) < 18;

    /// <summary>De menor o jornal não diz o nome. Quem leva vida dupla escolheu o peso dela: depois que se publicou quem é, é tratado como qualquer pessoa pública.</summary>
    internal static bool Unnamed(WorldState world, Npc npc) => Child(world, npc) && !(DoubleLife.NameOf(world, npc) is not null && world.Press!.Exposed(npc.Id.Value));

    private static Npc? Person(WorldState world, string[] p, int field) => field < p.Length && long.TryParse(p[field], out long id) && id >= 0 ? world.FindNpc(new NpcId(id)) : null;

    private static long Long(string[] p, int field) => field < p.Length && long.TryParse(p[field], out long value) ? value : 0;

    internal static CityId Nearest(WorldState world, CellCoord at)
    {
        Domain.Cities.City? best = null;
        double least = double.MaxValue;
        foreach (var city in world.ActiveCities())
            if (Scenes.Cells(city.Location, at) is var far && far < least) (best, least) = (city, far);
        return best?.Id ?? (world.Cities is [var only, ..] ? only.Id : default);
    }
}
