using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;

namespace LivingWorld.Simulation.Observation;

/// <summary>Colhe do mundo o que o índice de vivacidade mede (issue #143). Só lê, entre um tick e outro: o hash canônico é o mesmo com e sem
/// ele. As horas são amostradas em <see cref="WindowsPerYear"/> janelas por ano; laços, ofício e casa, uma vez por mês; os eventos de
/// vida vêm do sink. A conta é da <see cref="LivelinessTally"/>.</summary>
public sealed class LivelinessObserver : IWorldEventSink
{
    /// <summary>Janelas por ano, igualmente espaçadas: uma por estação.</summary>
    public const int WindowsPerYear = 4;

    /// <summary>Dias seguidos por janela: o bastante para comparar um dia com o mesmo dia da semana anterior.</summary>
    public const int WindowDays = LivelinessTally.WeekLag + 1;

    /// <summary>Anos em que duas vidas são comparadas (as mesmas pessoas do começo ao fim do bloco).</summary>
    public const int LifeBlockYears = 10;

    private readonly WorldState _world;
    private readonly IWorldEventSink _next;
    private readonly LivelinessTally _tally;
    private readonly DecisionProbe _probe;
    private readonly int _hoursPerDay, _daysPerYear, _horizonYears;
    private readonly Dictionary<long, byte[]> _today = [];
    private readonly Dictionary<long, int> _craft = [];
    private readonly Dictionary<long, long> _home = [];
    private readonly Dictionary<long, List<LifeYear>> _lives = [];
    private readonly long _firstWakes, _firstIdleWakes;
    private long _personDays, _hungerDeaths, _pantrySamples;
    private double _pantryDays;

    public LivelinessObserver(WorldState world, IWorldEventSink next, int horizonYears)
    {
        _world = world;
        _next = next;
        _horizonYears = horizonYears;
        _hoursPerDay = world.Calendar.HoursPerDay;
        _daysPerYear = world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear;
        _tally = new LivelinessTally(Enum.GetValues<ActionType>().Length, _hoursPerDay);
        _probe = new DecisionProbe(_tally);
        world.DecisionProbe = _probe;
        _firstWakes = world.WakeCounters.Wakes;
        _firstIdleWakes = world.WakeCounters.WakesWithoutEffect;
        SampleMonth(first: true);
    }

    /// <summary>Um ano inteiro de ticks de uma hora, os mesmos de <c>clock.Run(world, HoursPerYear)</c>, com as amostras no meio.</summary>
    public void RunYear(WorldClock clock)
    {
        int gap = Math.Max(1, _daysPerYear / WindowsPerYear);
        for (int day = 0; day < _daysPerYear; day++)
        {
            bool sampled = day / gap < WindowsPerYear && day % gap < WindowDays;
            _probe.Listening = sampled;
            if (sampled) RunSampledDay(clock);
            else clock.Run(_world, _hoursPerDay);
            _personDays += _world.AliveNpcIndex.Alive.Count;
            if ((day + 1) % _world.Calendar.DaysPerMonth == 0) SampleMonth(first: false);
        }

        _probe.Listening = false;
        SampleLives();
    }

    public void Record(WorldEvent evt)
    {
        _next.Record(evt);
        switch (evt.Kind)
        {
            case WorldEventKind.Marriage:
                Mark(LifeMark.Marriage, evt.Payload, 0);
                Mark(LifeMark.Marriage, evt.Payload, 1);
                return;
            case WorldEventKind.UnionEnded:
                Mark(LifeMark.Separation, evt.Payload, 0);
                Mark(LifeMark.Separation, evt.Payload, 1);
                return;
            case WorldEventKind.VentureFounded:
                Mark(LifeMark.Venture, evt.Payload, 1);
                return;
            case WorldEventKind.TheftCommitted or WorldEventKind.Assault or WorldEventKind.DomesticViolence or WorldEventKind.Kidnapped
                or WorldEventKind.SexualAssault:
                Mark(LifeMark.CrimeSuffered, evt.Payload, 1);
                return;
        }

        if (evt.SourceSystem != YearEventTally.DeathSource || PersonIn(evt.Payload, 0) is not { } dead) return;
        if (YearEventTally.CauseOf(evt.Kind) == "hunger_thirst") _hungerDeaths++;
        Mourn(dead);
    }

    /// <summary>As métricas do mundo desde o começo, com o que toda melhoria tem de mostrar junto (população, emprego, despensa, fome) e o
    /// custo em despertares (determinístico, ao contrário do tempo de relógio).</summary>
    public IReadOnlyDictionary<string, double> Compute()
    {
        var result = _tally.Compute();
        var alive = _world.AliveNpcIndex.Alive;
        var adults = alive.Where(n => StageOf(n) == LifeStage.Adult).ToList();
        double wakes = _world.WakeCounters.Wakes - _firstWakes;
        result["guard_population"] = alive.Count;
        result["guard_employment"] = adults.Count == 0 ? 0 : (double)adults.Count(n => n.Employer is not null) / adults.Count;
        result["guard_pantry_days"] = _pantrySamples == 0 ? 0 : _pantryDays / _pantrySamples;
        result["guard_hunger_deaths"] = _hungerDeaths;
        result["guard_wakes_per_day"] = _personDays == 0 ? 0 : wakes / _personDays;
        result["guard_wakes_without_effect"] = wakes <= 0 ? 0 : (_world.WakeCounters.WakesWithoutEffect - _firstIdleWakes) / wakes;
        return result;
    }

    private void RunSampledDay(WorldClock clock)
    {
        _today.Clear();
        long day = _world.CurrentDate.TotalHours / _hoursPerDay;
        for (int hour = 0; hour < _hoursPerDay; hour++)
        {
            clock.Run(_world, 1);
            long now = _world.CurrentDate.TotalHours;
            foreach (var npc in _world.AliveNpcIndex.Alive)
            {
                var stage = StageOf(npc);
                if (stage == LifeStage.Child) continue;
                if (!_today.TryGetValue(npc.Id.Value, out var hours))
                {
                    if (hour > 0) continue; // fez aniversário ou chegou no meio do dia: entra no próximo dia inteiro
                    _today[npc.Id.Value] = hours = new byte[_hoursPerDay];
                }

                hours[hour] = (byte)(npc.CurrentAction is { } action ? 1 + (int)action : 0);
                if (stage == LifeStage.Adult && !SickBehavior.IsBedridden(_world, npc.Id) && PsycheMechanic.AffectOf(_world, npc, now).Grief <= 0)
                    _tally.AddHealthyHour(npc.CurrentAction is null or ActionType.Idle);
            }
        }

        var people = new List<PersonDay>(_today.Count);
        foreach (var npc in _world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value))
            if (_today.TryGetValue(npc.Id.Value, out var hours))
                people.Add(new PersonDay(npc.Id.Value, (long)npc.Profession.Id << 2 | (long)StageOf(npc), hours));
        _tally.AddDay(day, people);
    }

    private void SampleMonth(bool first)
    {
        var alive = _world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).ToList();
        if (!first) _tally.AddPersonYears((double)alive.Count / _world.Calendar.MonthsPerYear);
        foreach (var npc in alive)
        {
            long id = npc.Id.Value;
            if (_craft.TryGetValue(id, out int craft) && craft != 0 && craft != npc.Profession.Id && npc.Profession.Id != 0) _tally.AddMark(LifeMark.CraftChange);
            _craft[id] = npc.Profession.Id;
            if (npc.Household is { } houseId && _world.FindHousehold(houseId) is { } house)
            {
                long place = (long)house.Location.X << 32 | (uint)house.Location.Y;
                if (_home.TryGetValue(id, out long before) && before != place) _tally.AddMark(LifeMark.Move);
                _home[id] = place;
            }

            if (!first && StageOf(npc) != LifeStage.Child) SampleBonds(npc);
        }

        if (first || _world.EconomyRules is not { Enabled: true } economy) return;
        var food = new ResourceType(economy.FoodResourceId);
        foreach (var house in _world.Households)
        {
            if (house.IsEmpty) continue;
            _pantryDays += (double)house.Stock.GetValueOrDefault(food) / house.Members.Count;
            _pantrySamples++;
        }
    }

    /// <summary>Laço forte: o mesmo limiar com que a pessoa decide procurar companhia, e com quem está vivo.</summary>
    private void SampleBonds(Npc npc)
    {
        int bonds = 0, outside = 0;
        var targets = _world.RelationshipTargetsOf(npc.Id);
        var relations = _world.RelationshipsFrom(npc.Id);
        for (int i = 0; i < targets.Count; i++)
        {
            if (relations![i].Trust < BehaviorDecisionSystem.StrongBond && relations[i].Affection < BehaviorDecisionSystem.StrongBond) continue;
            if (_world.FindNpc(targets[i]) is not { IsAlive: true } other) continue;
            bonds++;
            if (IsOutside(npc, other)) outside++;
        }

        _tally.AddNetwork(bonds, outside);
    }

    /// <summary>Laço de fora: nem da mesma casa, nem do mesmo trabalho, nem da família próxima.</summary>
    internal static bool IsOutside(Npc a, Npc b) =>
        !(a.Household is not null && a.Household == b.Household) && !(a.Employer is not null && a.Employer == b.Employer) && !IsCloseKin(a, b);

    private static bool IsCloseKin(Npc a, Npc b) =>
        a.Spouse == b.Id || a.MotherId == b.Id || a.FatherId == b.Id || b.MotherId == a.Id || b.FatherId == a.Id
        || a.MotherId is not null && a.MotherId == b.MotherId || a.FatherId is not null && a.FatherId == b.FatherId;

    /// <summary>O estado de cada adulto no fim do ano. Fechado o bloco, compara as vidas de quem passou por ele inteiro.</summary>
    private void SampleLives()
    {
        int block = Math.Min(LifeBlockYears, _horizonYears);
        var owners = _world.Workplaces.Where(w => w.Owner is not null).Select(w => w.Owner!.Value.Value).ToHashSet();
        var parents = _world.AliveNpcIndex.Alive.SelectMany(n => new[] { n.MotherId, n.FatherId }).Where(p => p is not null)
            .Select(p => p!.Value.Value).ToHashSet();
        foreach (var npc in _world.AliveNpcIndex.Alive)
        {
            if (StageOf(npc) == LifeStage.Child) continue;
            if (!_lives.TryGetValue(npc.Id.Value, out var years)) _lives[npc.Id.Value] = years = [];
            years.Add(new LifeYear(npc.Id.Value,
            [
                npc.Profession.Id, npc.Employer is null ? 0 : 1, npc.Spouse is null ? 0 : 1, parents.Contains(npc.Id.Value) ? 1 : 0,
                owners.Contains(npc.Id.Value) ? 1 : 0,
            ]));
        }

        if (++_yearsInBlock < block) return;
        _tally.AddLives(_lives.Where(l => l.Value.Count == block).OrderBy(l => l.Key).Select(l => (IReadOnlyList<LifeYear>)l.Value).ToList());
        _lives.Clear();
        _yearsInBlock = 0;
    }

    private int _yearsInBlock;

    private void Mourn(Npc dead)
    {
        foreach (var npc in _world.AliveNpcIndex.Alive)
            if (npc.Id != dead.Id && (npc.Spouse == dead.Id || dead.Spouse == npc.Id || npc.MotherId == dead.Id || npc.FatherId == dead.Id
                || dead.MotherId == npc.Id || dead.FatherId == npc.Id))
                _tally.AddMark(LifeMark.Mourning);
    }

    private void Mark(LifeMark mark, string payload, int field)
    {
        if (PersonIn(payload, field) is not null) _tally.AddMark(mark);
    }

    private Npc? PersonIn(string payload, int field)
    {
        var parts = payload.Split('|');
        return field < parts.Length && long.TryParse(parts[field], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)
            ? _world.FindNpc(new NpcId(id)) : null;
    }

    private LifeStage StageOf(Npc npc) => _world.LifeStageRules.LifeStageOf(npc.AgeYears(_world.CurrentDate));
}
