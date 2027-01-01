using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Health;

/// <summary>Doença de época (disease-epidemics, AD-137), <c>Daily</c>. Cada infecção passa por incubação, doença (de cama ou
/// andando, com quem cuida) e desfecho decidido no sintoma: cura com imunidade (e às vezes sequela) ou morte agendada numa hora da
/// doença. O contágio sai só de quem está contagioso, pela convivência real: a casa, a turma de trabalho (se ainda trabalha) e os
/// encontros na vila (mercado, conversa; visita, se está de cama), sem varrer pares. Casos novos vêm também do ambiente (água,
/// frio), por idade e mês, e de fora (bexigas, sarampo, peste), abrindo um surto que entra na história. Custo por doente e por
/// caso, nunca por NPC; tudo em ordem de id e com streams nomeados.</summary>
[LivingCapability("OUTBREAK", Events = [WorldEventKind.OutbreakStarted, WorldEventKind.OutbreakEnded,
    WorldEventKind.DiseaseEmerged, WorldEventKind.DiseaseBecameEndemic, WorldEventKind.DiseaseExtinct, WorldEventKind.DiseaseIntroduced,
    WorldEventKind.HouseholdQuarantined], Consumers = ["timeline.outbreak"])]
[RunsAfter(typeof(MortalitySystem))]
public sealed class OutbreakSystem : ISimulationSystem
{
    public const string SystemName = "health-outbreak";
    public const string DeathPayloadPrefix = "disease-death|";

    private readonly List<Infection> _work = [];
    private readonly List<Infection> _caught = [];
    private readonly List<Infection> _ended = [];
    private readonly List<(int Disease, int Sick)> _infectious = []; // #166: doentes contagiosos do dia por linhagem do mundo
    [ThreadStatic] private static double _anomaly;
    [ThreadStatic] private static double _indoors; // #167

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        DiseaseIntroductions.OfTheDay(world, ctx, ctx.CurrentTick / world.Calendar.HoursPerDay); // #166: as que o cenário marcou para hoje
        var rules = world.DiseaseRulesNow;
        if (!rules.Enabled || (rules.Diseases.Count == 0 && world.Diseases is null)) return;

        long now = ctx.CurrentTick;
        long day = now / world.Calendar.HoursPerDay;
        int month = world.SeasonDate().Month; // as épocas da doença são da estação do lugar
        _indoors = Climate.WeatherNow.IndoorContagion(world, world.CurrentDate.TotalHours);
        // AD-180: o desvio do tempo do dia na vila (mais frio ou mais quente que o normal) pesa sobre o calendário da doença
        _anomaly = world.WeatherOn && world.ActiveCities().FirstOrDefault() is { } village
            ? LivingWorld.Simulation.Climate.WeatherNow.AnomalyC(world, village.Location) : 0;

        _infectious.Clear();
        world.PurgeExpiredImmunities();
        if (world.Infections.Count > 0)
        {
            ProcessOnsets(world, ctx, rules, now);
            ResolveRecoveries(world, ctx, rules, now);
            DiseaseEvolution.OpenHouses(world, rules, now);
            Spread(world, ctx, rules, now, day, month);
        }

        Environmental(world, ctx, rules, now, day, month);
        Import(world, ctx, rules, now, day, month);
        DiseaseEvolution.Spillover(world, ctx, rules, now, day);
        DiseaseEvolution.EndOfDay(world, ctx, _infectious, now);
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload is not { } payload || !payload.StartsWith(DeathPayloadPrefix, StringComparison.Ordinal)) return;
        var parts = payload[DeathPayloadPrefix.Length..].Split('|');
        var id = new NpcId(long.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture));
        int disease = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
        int index = world.FirstInfectionIndex(id);
        Infection? infection = null;
        for (int i = index; i >= 0 && i < world.Infections.Count && world.Infections[i].Npc == id; i++)
            if (world.Infections[i].Disease == disease) infection = world.Infections[i];
        if (infection is not { DeathTick: { } due } || due != ctx.CurrentTick) return; // já sarou de outro jeito ou morreu antes
        if (world.FindNpc(id) is not { IsAlive: true } npc) return;

        world.RemoveInfection(id, disease);
        DiseaseEvolution.CountDeath(world, disease, npc);
        ctx.LogEvent(WorldEventKind.Disease, $"{id.Value}|{disease}", sourceSystem: SystemName);
        var home = ChemistryInvention.Rules(world) is not null && npc.Household is { } h ? world.FindHousehold(h)?.Members.ToList() : null;
        NpcDeath.Apply(world, ctx, npc, WorldEventKind.Disease);
        ChemistryInvention.Outcome(world, ctx, infection, home ?? [], survived: false); // #177: quem o tratou viu que não serviu
        ChemistryInvention.OnDiseaseDeath(world, npc, world.DiseaseFamily(disease).Root, home ?? [], ctx.CurrentTick); // #177: quem o perdeu busca remédio
        _ended.Clear();
        _ended.Add(infection);
        CloseFinishedOutbreaks(world, ctx);
    }

    /// <summary>Quanto a doença em curso tira do teto de saúde do NPC (lido pela fisiologia diária): o caso de cama tira tudo, o
    /// leve uma fração; quem ainda incuba não sente nada.</summary>
    public static double HealthPenalty(WorldState world, Npc npc, double ageYears)
    {
        _ = ageYears;
        if (world.Infections.Count == 0) return 0;
        double penalty = 0;
        var infections = world.Infections;
        for (int i = world.FirstInfectionIndex(npc.Id); i >= 0 && i < infections.Count && infections[i].Npc == npc.Id; i++)
        {
            var infection = infections[i];
            if (!infection.Symptomatic || world.FindDisease(infection.Disease) is not { } profile) continue;
            penalty = Math.Max(penalty, profile.HealthPenalty * (infection.Bedridden ? 1.0 : profile.MildSeverity));
        }

        return penalty;
    }

    /// <summary>Nova infecção pelo perfil: incubação sorteada, fim pela duração (menor com medicina).</summary>
    public static Infection NewInfection(WorldState world, DiseaseRules rules, DiseaseProfile profile, NpcId npc, long now, WorldRng rng,
        long outbreakTick = -1, CityId outbreakCity = default)
    {
        long hoursPerDay = world.Calendar.HoursPerDay;
        int incubation = profile.IncubationDays + (int)(rng.NextDouble() * (profile.IncubationJitterDays + 1));
        long onset = now + Math.Max(0, incubation) * hoursPerDay;
        double duration = Math.Max(1, profile.DurationDays * (1 - Math.Clamp(rules.CareLevel * profile.DurationReductionAtFullCare, 0, 0.9)));
        return new Infection(npc, profile.Id, onset + (long)(duration * hoursPerDay))
        {
            InfectedTick = now,
            OnsetTick = onset,
            OutbreakTick = outbreakTick,
            OutbreakCity = outbreakCity,
        };
    }

    private void ProcessOnsets(WorldState world, TickContext ctx, DiseaseRules rules, long now)
    {
        _work.Clear();
        var infections = world.Infections; // por índice, aqui e nos laços de cada doente: o foreach sobre a interface aloca um enumerador por volta
        for (int i = 0; i < infections.Count; i++)
            if (infections[i] is { Symptomatic: false } infection && infection.OnsetTick <= now) _work.Add(infection);

        foreach (var infection in _work)
        {
            if (world.FindNpc(infection.Npc) is not { IsAlive: true } npc || world.FindDisease(infection.Disease) is not { } profile)
            {
                world.RemoveInfection(infection.Npc, infection.Disease);
                continue;
            }

            var rng = ctx.StreamFor("disease-onset", DiseaseEvolution.Key(unchecked(infection.Npc.Value * 1_000_003L + infection.OnsetTick), infection.Disease));
            double age = Math.Max(0, now - npc.BirthDate.TotalHours) / (double)world.Calendar.HoursPerYear;
            bool bedridden = rng.NextDouble() < profile.BedriddenShare;
            // #177: quem se trata tem o cuidado do preparado (o maior entre ele e a medicina da época), sobre as reduções da doença; ele vale para a família dela (#166)
            var remedy = ChemistryInvention.Treat(world, ctx, npc, world.DiseaseFamily(infection.Disease).Root);
            double care = Math.Max(rules.CareLevel, remedy?.Care ?? 0);
            double lethality = profile.LethalityFor(age, npc.Undernutrition)
                * (1 - Math.Clamp(care * profile.LethalityReductionAtFullCare, 0, 1));
            NpcId? caregiver = SickBehavior.ChooseCaregiver(world, rules, npc, now);
            if (caregiver is null) lethality = Math.Min(1, lethality * rules.UncaredLethalityMultiplier);
            bool fatal = rng.NextDouble() < lethality;
            long end = Math.Max(infection.EndTick, now + 1);
            if (remedy is not null && care > rules.CareLevel) // a duração já veio com a medicina da época: encurta só a diferença
                end = now + Math.Max(1, (long)((end - now) * (1 - Math.Clamp(care * profile.DurationReductionAtFullCare, 0, 0.9))
                    / (1 - Math.Clamp(rules.CareLevel * profile.DurationReductionAtFullCare, 0, 0.9))));
            long? death = null;
            if (fatal)
            {
                bedridden = true;
                long span = Math.Max(1, end - now);
                death = now + 1 + Math.Min(span - 1, (long)((0.3 + 0.7 * rng.NextDouble()) * span));
                ctx.ScheduleEvent(death.Value, SystemName, $"{DeathPayloadPrefix}{infection.Npc.Value}|{infection.Disease}");
            }

            // #166: com medo da doença, quem manda na casa pode fechar a porta
            var closing = bedridden ? DiseaseEvolution.CloseHouse(world, ctx, rules, profile, infection, npc, now) : null;
            world.ReplaceInfection(infection with
            {
                Symptomatic = true,
                Bedridden = bedridden,
                DeathTick = death,
                EndTick = end,
                Caregiver = bedridden ? caregiver : null,
                ClosedHouse = closing is null ? null : npc.Household?.Value,
                ClosedUntilTick = closing?.Until,
                RemedyId = remedy?.Preparation.Id ?? 0,
                RemedyFrom = remedy?.From,
            });
            DiseaseEvolution.CountSick(world, ctx, infection.Disease, npc.City);
            if (closing?.Decider is { } who)
                ctx.LogEvent(WorldEventKind.HouseholdQuarantined, $"{npc.Household!.Value.Value}|{who.Value}|{npc.Id.Value}|{profile.Id}", sourceSystem: SystemName);
            if (bedridden) LivingWorld.Simulation.Cognition.LifeEventIntake.OnFellIll(world, npc, now);
            if (remedy is { } taken) ChemistryInvention.SideEffects(world, ctx, npc, taken.Preparation);
            else if (bedridden) ChemistryInvention.OnUntreated(world, npc, caregiver, world.DiseaseFamily(infection.Disease).Root, profile.HealthPenalty);
        }
    }

    private void ResolveRecoveries(WorldState world, TickContext ctx, DiseaseRules rules, long now)
    {
        _ended.Clear();
        var infections = world.Infections;
        for (int i = 0; i < infections.Count; i++)
            if (infections[i] is { Symptomatic: true, DeathTick: null } over && over.EndTick <= now) _ended.Add(over);
        if (_ended.Count == 0) return;

        foreach (var infection in _ended)
        {
            world.RemoveInfection(infection.Npc, infection.Disease);
            if (world.FindNpc(infection.Npc) is not { IsAlive: true } npc || world.FindDisease(infection.Disease) is not { } profile) continue;
            if (infection.RemedyId != 0) ChemistryInvention.Outcome(world, ctx, infection, npc.Household is { } h && world.FindHousehold(h) is { } home ? home.Members : [npc.Id], survived: true);
            if (profile.ImmunityDays > 0)
                world.SetImmunity(npc.Id, profile.Id, now + (long)profile.ImmunityDays * world.Calendar.HoursPerDay);
            if (profile.SequelaChance > 0
                && ctx.DrawFor("disease-sequela", DiseaseEvolution.Key(npc.Id.Value, profile.Id)) < profile.SequelaChance)
                npc.ShiftLifespanOffset((long)(profile.SequelaFrailtyYears * world.Calendar.HoursPerYear));
        }

        CloseFinishedOutbreaks(world, ctx);
    }

    /// <summary>Surto importado que ficou sem nenhum caso termina com evento (doença, cidade, início) para a história.</summary>
    private void CloseFinishedOutbreaks(WorldState world, TickContext ctx)
    {
        foreach (var gone in _ended)
        {
            if (gone.OutbreakTick < 0) continue;
            bool open = false;
            foreach (var infection in world.Infections)
                if (infection.Disease == gone.Disease && infection.OutbreakTick == gone.OutbreakTick) { open = true; break; }
            if (open) continue;
            bool logged = false;
            foreach (var earlier in _ended)
            {
                if (ReferenceEquals(earlier, gone)) break;
                if (earlier.Disease == gone.Disease && earlier.OutbreakTick == gone.OutbreakTick) { logged = true; break; }
            }

            if (!logged)
                ctx.LogEvent(WorldEventKind.OutbreakEnded, $"{gone.Disease}|{gone.OutbreakCity.Value}|{gone.OutbreakTick}", sourceSystem: SystemName);
        }

        _ended.Clear();
    }

    private void Spread(WorldState world, TickContext ctx, DiseaseRules rules, long now, long day, int month)
    {
        long hoursPerDay = world.Calendar.HoursPerDay;
        _work.Clear();
        var infections = world.Infections;
        for (int i = 0; i < infections.Count; i++)
        {
            var infection = infections[i];
            if (world.FindDisease(infection.Disease) is not { } profile) continue;
            long from = infection.OnsetTick - profile.ContagiousBeforeOnsetDays * hoursPerDay;
            long until = profile.ContagiousDays is { } days ? infection.OnsetTick + days * hoursPerDay : infection.EndTick;
            if (now < from || now >= until) continue;
            _work.Add(infection);
            if (world.Diseases is not null) CountInfectious(infection.Disease);
        }

        _caught.Clear();
        foreach (var source in _work)
        {
            var profile = world.FindDisease(source.Disease)!;
            if (world.FindNpc(source.Npc) is not { IsAlive: true } sick) continue;
            double season = profile.Season(month, _anomaly) * Indoors(profile);
            bool inBed = source.Symptomatic && source.Bedridden;
            bool closed = world.IsHouseClosed(sick.Household); // #166: de quarentena, só a casa convive com ele
            var rng = ctx.StreamFor("disease-spread", DiseaseEvolution.Key(unchecked(source.Npc.Value * 1_000_003L + day), source.Disease));

            if (sick.Household is { } householdId && world.FindHousehold(householdId) is { } household)
            {
                // #189: na casa sem fogo a doença que o frio favorece passa mais
                double home = profile.Household * season * (profile.ColdSensitivityPerC > 0 ? LivingWorld.Simulation.Hearth.HearthNow.ContagionFactor(world, household) : 1.0);
                var members = household.Members;
                for (int i = 0; i < members.Count; i++)
                {
                    var member = members[i];
                    if (member == sick.Id) continue;
                    double rate = home * (source.Caregiver == member ? rules.CaregiverExposureMultiplier : 1.0);
                    TryInfect(world, rules, profile, source, member, rate, rng, now);
                }
                if (source.Caregiver is { } visitor && !household.Members.Contains(visitor) && world.FindNpc(visitor) is { IsAlive: true }) // #1444: quem veio de outra casa cuidar também se expõe
                    TryInfect(world, rules, profile, source, visitor, home * rules.CaregiverExposureMultiplier, rng, now);
            }

            if (!inBed && !closed && profile.Crew > 0 && sick.Employer is { } employer && world.FindWorkplace(employer) is { } workplace)
            {
                var employees = workplace.Employees;
                int self = -1;
                for (int i = 0; i < employees.Count; i++)
                    if (employees[i] == sick.Id) { self = i; break; }
                int crew = Math.Min(rules.WorkCrewSize, employees.Count - 1);
                for (int step = 0, met = 0; self >= 0 && met < crew && step <= crew + 1; step++)
                {
                    int offset = step / 2 + 1;
                    int j = step % 2 == 0 ? self + offset : self - offset;
                    j = ((j % employees.Count) + employees.Count) % employees.Count;
                    if (j == self) continue;
                    if (world.FindNpc(employees[j]) is { } mate && world.IsHouseClosed(mate.Household)) continue; // de quarentena, não foi trabalhar
                    met++;
                    TryInfect(world, rules, profile, source, employees[j], profile.Crew * season, rng, now);
                }
            }

            // AD-192: a parede-meia — o ar e o contato passam para os moradores das casas que encostam nesta
            if (WallSpreads(world, profile) && sick.Household is { } wallHome && world.FindHousehold(wallHome) is { Dwelling: { } dwelling }
                && world.FindBuilding(dwelling) is { } house)
                WallSpread(world, rules, profile, source, sick, house, season * (inBed ? rules.BedriddenVisitFactor : 1.0), rng, now);

            double contacts = rules.CommunityContactsPerDay * (inBed ? rules.BedriddenVisitFactor : 1.0);
            double fear = DiseaseEvolution.Fear(world, profile, sick.City);
            if (fear > 0 && KnownInCity(world, source, sick)) contacts *= 1 - fear;
            if (closed) contacts = 0;
            int count = (int)contacts + (rng.NextDouble() < contacts - (int)contacts ? 1 : 0);
            var alive = world.AliveNpcIndex.Alive;
            for (int c = 0; c < count && profile.Community > 0 && alive.Count > 1; c++)
            {
                var other = alive[Math.Min(alive.Count - 1, (int)(rng.NextDouble() * alive.Count))];
                if (other.Id == sick.Id || other.City != sick.City || world.IsHouseClosed(other.Household)) continue;
                TryInfect(world, rules, profile, source, other.Id, profile.Community * season, rng, now);
            }
        }

        _caught.Sort((a, b) => a.Npc.Value != b.Npc.Value ? a.Npc.Value.CompareTo(b.Npc.Value) : a.Disease.CompareTo(b.Disease));
        AddCaught(world, now);
    }

    /// <summary>Já pegou hoje esta doença ou uma da mesma família (#166: a filha que acabou de surgir conta).</summary>
    private bool AlreadyCaught(WorldState world, NpcId target, int disease)
    {
        foreach (var pending in _caught)
            if (pending.Npc == target && (pending.Disease == disease
                || (world.Diseases is not null && world.DiseaseFamily(pending.Disease).Root == world.DiseaseFamily(disease).Root))) return true;
        return false;
    }

    private void AddCaught(WorldState world, long now)
    {
        foreach (var infection in _caught)
        {
            world.AddInfection(infection);
            if (world.Diseases is not null) DiseaseEvolution.CountCase(world, infection, now);
        }
    }

    private void CountInfectious(int disease)
    {
        for (int i = 0; i < _infectious.Count; i++)
            if (_infectious[i].Disease == disease) { _infectious[i] = (disease, _infectious[i].Sick + 1); return; }
        _infectious.Add((disease, 1));
    }

    private static bool WallSpreads(WorldState world, DiseaseProfile profile) =>
        world.StreetRules.WallContagion && world.StreetsOn && profile.Community > 0
        && profile.Route is DiseaseRoute.Respiratory or DiseaseRoute.Contact;

    private readonly List<long> _walls = [];
    private readonly List<NpcId> _beyond = [];

    /// <summary>AD-192: encontros por dia de quem está contagioso com os moradores das casas coladas à dele (escada, laje, parede-meia,
    /// a viela de um passo) e das outras famílias do mesmo prédio: <see cref="LivingWorld.Domain.Cities.StreetRules.WallContactsPerDay"/>
    /// × (vizinhas + o próprio prédio, até 4)/4, cada um à taxa do encontro na vila. Os vizinhos em ordem de id; sorteio do mesmo stream do doente.</summary>
    private void WallSpread(WorldState world, DiseaseRules rules, DiseaseProfile profile, Infection source, Npc sick,
        LivingWorld.Domain.Cities.Buildings.Building house, double weight, WorldRng rng, long now)
    {
        LivingWorld.Simulation.Cities.Quarter.WallNeighbours(world, house, _walls);
        int walls = _walls.Count;
        // as outras famílias do mesmo prédio (de favor, andares, cortiço) também
        _walls.Add(house.Id.Value);
        _walls.Sort();
        _beyond.Clear();
        var households = world.Households;
        for (int i = 0; i < households.Count; i++)
            if (households[i] is { Dwelling: { } d } household && household.Id != sick.Household && _walls.BinarySearch(d.Value) >= 0)
                for (int m = 0; m < household.Members.Count; m++) _beyond.Add(household.Members[m]);
        if (_beyond.Count == 0) return;
        _beyond.Sort((a, b) => a.Value.CompareTo(b.Value));
        double contacts = world.StreetRules.WallContactsPerDay * Math.Min(1.0, (walls + (_beyond.Count > 0 ? 1 : 0)) / 4.0);
        int count = (int)contacts + (rng.NextDouble() < contacts - (int)contacts ? 1 : 0);
        for (int c = 0; c < count; c++)
        {
            var other = _beyond[Math.Min(_beyond.Count - 1, (int)(rng.NextDouble() * _beyond.Count))];
            TryInfect(world, rules, profile, source, other, profile.Community * weight, rng, now);
        }
    }

    /// <summary>O surto é conhecido na cidade: ao menos dois doentes com sintoma da mesma doença.</summary>
    internal static bool KnownInCity(WorldState world, Infection source, Npc sick)
    {
        int cases = 0;
        var infections = world.Infections;
        for (int i = 0; i < infections.Count; i++)
            if (infections[i] is { Symptomatic: true } infection && infection.Disease == source.Disease && world.FindNpc(infection.Npc) is { } other
                && other.City == sick.City && ++cases >= 2) return true;
        return false;
    }

    private void TryInfect(WorldState world, DiseaseRules rules, DiseaseProfile profile, Infection source, NpcId target, double rate,
        WorldRng rng, long now)
    {
        double roll = rng.NextDouble(); // sempre sorteia: a sequência não depende de quem já é imune
        if (RoughFactor(world, profile) is > 1 and var rough && SleptInFrost(world, target)) rate *= rough; // #167
        if (rate <= 0 || roll >= rate) return;
        if (!IsSusceptible(world, profile, target, now)) return;
        if (AlreadyCaught(world, target, profile.Id)) return;
        var caught = DiseaseEvolution.MaybeMutate(world, rules, profile, world.FindNpc(target)!.City, now, rng); // #166
        _caught.Add(NewInfection(world, rules, caught, target, now, rng, source.OutbreakTick, source.OutbreakCity));
    }

    /// <summary>#167: a gente junta dentro de casa nos meses frios, para a doença que o frio favorece.</summary>
    private static double Indoors(DiseaseProfile profile) => profile.ColdSensitivityPerC > 0 ? _indoors : 1;

    /// <summary>#167: quantas vezes mais quem dorme na geada pega a doença que o frio favorece; 1 = nada (regra desligada ou doença que o frio não ajuda).</summary>
    private static double RoughFactor(WorldState world, DiseaseProfile profile) =>
        profile.ColdSensitivityPerC > 0 && world.WeatherOn ? world.ClimateRules.Weather!.RoughSleepContagion ?? 1 : 1;

    private static bool AnyFrost(WorldState world)
    {
        if (!world.WeatherOn || world.Weather is not { } sky) return false;
        foreach (var row in sky.Regions)
            if (row.Frost) return true;
        return false;
    }

    /// <summary>#167: sem casa, num lugar em que hoje geou.</summary>
    private static bool SleptInFrost(WorldState world, NpcId id) =>
        world.FindNpc(id) is { } npc && !(npc.Household is { } h && world.FindHousehold(h) is { } home
            && (!home.LostHome || home.ShelterSinceTick is not null && !(Climate.WeatherSystem.RoughNightC(world, npc) < 0))) // #831: o abrigo livra da geada fraca
        && Climate.WeatherNow.RowAt(world, npc.CurrentLocation) is { Frost: true };

    /// <summary>Vivo, sem a doença agora, sem imunidade vigente e sem a imunidade de infância de quem já existia no começo do mundo.</summary>
    public static bool IsSusceptible(WorldState world, DiseaseProfile profile, NpcId target, long now)
    {
        if (world.IsInfected(target, profile.Id) || world.IsImmune(target, profile.Id)) return false;
        if (world.FindNpc(target) is not { IsAlive: true } npc) return false;
        return !HadAsFounder(world, profile, npc, now) && !DiseaseEvolution.ProtectedByFamily(world, profile, npc, now);
    }

    /// <summary>Quem já existia no começo do mundo e teve esta doença na infância, pela chance da idade.</summary>
    internal static bool HadAsFounder(WorldState world, DiseaseProfile profile, Npc npc, long now)
    {
        if (profile.FounderImmunityByAge is not { } founder || npc.GestationAtBirthDays is not null) return false;
        long hoursPerYear = world.Calendar.HoursPerYear;
        long reference = npc.BirthDate.TotalHours < 0 ? 0 : now;
        double age = Math.Max(0, reference - npc.BirthDate.TotalHours) / (double)hoursPerYear;
        return world.Rng.DrawFor("disease-founder-immunity", DiseaseEvolution.Key(npc.Id.Value, profile.Id)) < founder.At(age);
    }

    private void Environmental(WorldState world, TickContext ctx, DiseaseRules rules, long now, long day, int month)
    {
        var alive = world.AliveNpcIndex.Alive;
        if (alive.Count == 0) return;
        double daysPerYear = world.Calendar.DaysPerMonth * (double)world.Calendar.MonthsPerYear;
        _caught.Clear();
        for (int p = 0; SourceAt(world, rules, p) is { } profile; p++)
        {
            if (profile.EnvironmentalIncidenceByAge is not { } incidence) continue;
            double max = incidence.Max();
            if (max <= 0) continue;
            var rng = ctx.StreamFor("disease-environment", DiseaseEvolution.Key(day, profile.Id));
            // AD-192: água e comida, piolho e pulga pegam mais na casa suja (apinhada, colada, sem escoamento, água longe ou suja)
            bool hygiene = Hygienic(world, profile);
            double scale = hygiene ? Math.Max(1, world.StreetRules.HygieneMax) : 1;
            double rough = AnyFrost(world) ? RoughFactor(world, profile) : 1; // #167: o relento de geada também pega o que vem do ar e do corpo gelado
            scale *= rough;
            int cases = Poisson(alive.Count * max * profile.Season(month, _anomaly) * Indoors(profile) / daysPerYear * scale, rng);
            for (int i = 0; i < cases; i++)
            {
                var npc = alive[Math.Min(alive.Count - 1, (int)(rng.NextDouble() * alive.Count))];
                double age = Math.Max(0, now - npc.BirthDate.TotalHours) / (double)world.Calendar.HoursPerYear;
                if (rng.NextDouble() * max >= incidence.At(age)) continue;
                var caught = DiseaseEvolution.PickFromFamily(world, profile, rng); // #166: o que está na água e no ar pode ser a filha dela
                if (!IsSusceptible(world, caught, npc.Id, now)) continue;
                if ((hygiene || rough > 1)
                    && rng.NextDouble() * scale >= (hygiene ? HygieneOf(world, npc) : 1) * (rough > 1 && SleptInFrost(world, npc.Id) ? rough : 1)) continue;
                if (!AlreadyCaught(world, npc.Id, caught.Id))
                    _caught.Add(NewInfection(world, rules, DiseaseEvolution.MaybeMutate(world, rules, caught, npc.City, now, rng), npc.Id, now, rng));
            }
        }

        _caught.Sort((a, b) => a.Npc.Value != b.Npc.Value ? a.Npc.Value.CompareTo(b.Npc.Value) : a.Disease.CompareTo(b.Disease));
        AddCaught(world, now);
    }

    /// <summary>As doenças com fonte própria, no meio ou fora: as do cenário e depois as que alguém soltou no mundo (#166); nulo no fim.</summary>
    private static DiseaseProfile? SourceAt(WorldState world, DiseaseRules rules, int index)
    {
        if (index < rules.Diseases.Count) return rules.Diseases[index];
        if (world.Diseases is not { } book) return null;
        int at = rules.Diseases.Count;
        foreach (var strain in book.Living)
            if (strain.Origin == DiseaseOrigin.Authored && at++ == index) return strain.Profile;
        return null;
    }

    /// <summary>AD-192: o perfil de água e comida ou de vetor pesa pela higiene da casa (com a chave e o traçado da cidade).</summary>
    private static bool Hygienic(WorldState world, DiseaseProfile profile) =>
        world.StreetRules.QuarterHygiene && world.CityRules.EffectiveLayout().Enabled
        && profile.Route is DiseaseRoute.WaterFood or DiseaseRoute.Vector;

    /// <summary>AD-192: o fator da higiene da casa de quem pega (sem casa: a sujeira toda).</summary>
    private static double HygieneOf(WorldState world, Npc npc)
    {
        double squalor = npc.Household is { } h && world.FindHousehold(h) is { } home
            ? LivingWorld.Simulation.Cities.Quarter.HomeSqualor(world, home) : 1;
        return LivingWorld.Simulation.Cities.Quarter.HygieneFactor(world.StreetRules, squalor);
    }

    private static void Import(WorldState world, TickContext ctx, DiseaseRules rules, long now, long day, int month)
    {
        double daysPerYear = world.Calendar.DaysPerMonth * (double)world.Calendar.MonthsPerYear;
        WorldRng? rng = null;
        for (int p = 0; SourceAt(world, rules, p) is { } profile; p++)
        {
            if (profile.ImportAnnualChance is not { } annual)
            {
                if (p < rules.Diseases.Count) LegacyOutbreak(world, ctx, rules, profile, now, day);
                continue;
            }

            if (annual <= 0) continue;
            rng ??= ctx.StreamFor("disease-import", day);
            foreach (var city in world.Cities)
            {
                if (city.MergedIntoCityId is not null) continue;
                if (!(rng.NextDouble() < annual * profile.Season(month, _anomaly) / daysPerYear)) continue;
                var arriving = DiseaseEvolution.PickFromFamily(world, profile, rng); // #166: lá fora pode circular a filha dela
                if (HasCaseIn(world, arriving.Id, city.Id)) continue;
                var alive = world.AliveNpcIndex.Alive;
                for (int attempt = 0; attempt < 20 && alive.Count > 0; attempt++)
                {
                    var zero = alive[Math.Min(alive.Count - 1, (int)(rng.NextDouble() * alive.Count))];
                    if (zero.City != city.Id || !IsSusceptible(world, arriving, zero.Id, now)) continue;
                    var infection = NewInfection(world, rules, arriving, zero.Id, now, rng, now, city.Id);
                    world.AddInfection(infection);
                    if (world.Diseases is not null) DiseaseEvolution.CountCase(world, infection, now);
                    ctx.LogEvent(WorldEventKind.OutbreakStarted, $"{arriving.Id}|{zero.Id.Value}|{city.Id.Value}", sourceSystem: SystemName);
                    break;
                }
            }
        }
    }

    private static bool HasCaseIn(WorldState world, int disease, CityId city)
    {
        foreach (var infection in world.Infections)
            if (infection.Disease == disease && world.FindNpc(infection.Npc) is { } npc && npc.City == city) return true;
        return false;
    }

    /// <summary>O surto do modelo antigo: sem caso no mundo, chance diária na maior cidade acima do limiar de população.</summary>
    private static void LegacyOutbreak(WorldState world, TickContext ctx, DiseaseRules rules, DiseaseProfile profile, long now, long day)
    {
        foreach (var infection in world.Infections)
            if (infection.Disease == profile.Id) return;
        if (!(ctx.OneShot($"outbreak-{profile.Id}-{day}").NextDouble() < rules.OutbreakDailyChance)) return; // NaN nunca dispara

        var crowded = world.Npcs.Where(n => n.IsAlive).GroupBy(n => n.City)
            .Select(g => (City: g.Key, Members: g.OrderBy(n => n.Id.Value).ToList()))
            .Where(g => g.Members.Count >= rules.OutbreakPopulationThreshold)
            .OrderByDescending(g => g.Members.Count).ThenBy(g => g.City.Value)
            .FirstOrDefault();
        if (crowded.Members is null) return;

        var rng = ctx.OneShot($"outbreak-zero-{profile.Id}-{day}");
        var patientZero = crowded.Members[Math.Min((int)(rng.NextDouble() * crowded.Members.Count), crowded.Members.Count - 1)];
        if (!IsSusceptible(world, profile, patientZero.Id, now)) return;

        world.AddInfection(NewInfection(world, rules, profile, patientZero.Id, now, rng, now, crowded.City));
        ctx.LogEvent(WorldEventKind.OutbreakStarted, $"{profile.Id}|{patientZero.Id.Value}|{crowded.City.Value}", sourceSystem: SystemName);
    }

    /// <summary>Sorteio de Poisson por inversão (λ pequeno: casos do dia).</summary>
    internal static int Poisson(double lambda, WorldRng rng)
    {
        if (lambda <= 0) return 0;
        double limit = DeterministicMath.Exp(-Math.Min(lambda, 50)), product = rng.NextDouble();
        int k = 0;
        while (product > limit && k < 1000) { k++; product *= rng.NextDouble(); }
        return k;
    }
}
