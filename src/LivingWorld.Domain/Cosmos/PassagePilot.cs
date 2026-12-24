using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#1179: quem leva uma nave da partida ao fim (<see cref="Passage"/>): a cada volta acha o que vem primeiro (perigo, ordem, tanque seco,
/// fim do suporte de vida ou a chegada), leva a nave até ali e aplica. O sorteio de cada perigo é do trecho dele, então ordem nenhuma muda o que já houve.</summary>
internal sealed class PassagePilot
{
    /// <summary>O que não muda na viagem: escape do motor (c), saúde que a radiação tira por ano a bordo e o combustível que a viagem pede (em massas da nave seca).</summary>
    internal readonly record struct Fixed(double ExhaustC, double HealthPerYear, double TripFuel);

    /// <summary>O que separa o sorteio do caminho dos outros da mesma semente: o número da issue, sem escolha.</summary>
    private const long Dice = 1179;

    private const int MaxStretches = 1000;
    private readonly record struct Peril(double Tau, CraftHazard Hazard, double Strength, ulong Dice, bool Other);

    private readonly CosmosWorld _world;
    private readonly Castaway _who;
    private readonly CraftRules _rules;
    private readonly Outlook? _outlook;
    private readonly VoyageOrder[] _orders;
    private readonly Fixed _fixed;
    private readonly double _stores, _since;
    private readonly List<CraftLeg> _turns = [];
    private readonly List<PassageMoment> _moments = [];

    private CraftLeg _craft;
    private Voyage? _then;
    private List<Peril> _perils = [];
    private int _peril, _order, _leg;
    private bool _ensured, _barred, _found;
    private double _offKm;
    private (int X, int Y)? _cell;
    private bool _away;

    public PassagePilot(CosmosWorld world, Castaway who, IReadOnlyList<VoyageOrder> orders, Outlook? outlook)
    {
        (_world, _who, _rules, _outlook) = (world, who, world.Rules.Events.Flight.Craft!, outlook);
        _orders = [.. orders.Where(o => o.Voyage == who.Id).OrderBy(o => o.AtMs)];
        var trip = who.Voyage;
        double Best(Span s) => s.Min + (s.Max - s.Min) * who.Quality;
        _fixed = new Fixed(_rules.ExhaustVelocityC, _rules.RadiationSvPerYear * (1 - Best(_rules.Shielding)) * _rules.HealthPerSv, Tank(trip.Burn));
        _stores = trip.ShipYears * Best(_rules.SupportMargin);
        _since = outlook is null ? double.PositiveInfinity : Year(outlook.SinceMs);
        _craft = On(trip, 0, 0, new CraftLeg(null, 0, 0, 0, 0, 0, trip.FromLy, default, 0, 1, 0, _fixed.TripFuel * Best(_rules.FuelMargin), 1, _stores, 1));
        Log(PassageMomentKind.Departed);
        _turns.Add(_craft);
        _perils = Perils(trip, 0);
    }

    private double Year(long ms) => (ms - _who.Voyage.DepartMs) / Voyage.YearMs;
    // a folga é a do arredondamento em séculos: o que houve num milissegundo volta a ele
    private long Ms(double year) => _who.Voyage.DepartMs + (long)Math.Ceiling(year * Voyage.YearMs - 0.05);

    /// <summary>O combustível (em massas da nave seca) que dá a rapidez pedida, e a rapidez que ele ainda dá.</summary>
    private double Tank(double burn) => CosmosMath.Exp(burn / _rules.ExhaustVelocityC) - 1;
    private double Reach => CosmosMath.Log(1 + _craft.Fuel) * _rules.ExhaustVelocityC;

    private static CraftLeg On(Voyage route, double year, double tau, CraftLeg craft) =>
        craft with { Route = route, Start = year, From = tau, Tau = tau, Delayed = 0, Owed = 0, Along = (route.ToLy - route.FromLy).Unit() };

    private void Log(PassageMomentKind kind, string? what = null) => _moments.Add(new PassageMoment(Ms(_craft.Now), kind, what));

    private Passage Done(PassageEnd end) => new(_who, _fixed, _turns, _moments, end, _offKm) { Cell = _cell, Away = _away };

    public Passage Fly()
    {
        while (true)
        {
            if ((_craft.Route is null ? Drift() : Follow()) is { } over) return over;
            _turns.Add(_craft);
        }
    }

    /// <summary>Quanto tempo a bordo quem vai dentro ainda aguenta.</summary>
    private double Endures => _ensured ? double.PositiveInfinity
        : Math.Max(0, Math.Min(_craft.Support, _fixed.HealthPerYear > 0 ? _craft.Health / _fixed.HealthPerYear : double.PositiveInfinity));

    private VoyageOrder? NextOrder(double before) => _order < _orders.Length && Year(_orders[_order].AtMs) <= before ? _orders[_order] : null;

    // ---- com rota ----

    private Passage? Follow()
    {
        var route = _craft.Route!;
        double end = route.Years, stop = end;
        Peril? peril = null;
        for (; _peril < _perils.Count; _peril++)
        {
            var next = _perils[_peril];
            if (next.Tau < _craft.Tau || _craft.When(next.Tau) < _since == next.Other) continue; // já passou, ou é do outro futuro
            if (next.Tau < stop) (stop, peril) = (next.Tau, next);
            break;
        }
        bool dry = !_ensured && route.YearsWhenBurned(route.At(_craft.Tau).Burned + Reach) is { } empty && empty <= stop && empty < end;
        if (dry) (stop, peril) = (Math.Max(_craft.Tau, route.YearsWhenBurned(route.At(_craft.Tau).Burned + Reach)!.Value), null);

        double endures = Endures;
        bool dead = _craft.AboardTo(stop) + (stop >= end ? Math.Max(0, _craft.Owed - (end - _craft.Tau)) : 0) >= endures;
        double when = dead ? Death(stop, endures) : stop >= end ? _craft.Arrival : _craft.When(stop);
        if (NextOrder(when) is { } order)
        {
            _craft = _craft.Until(_fixed, Year(order.AtMs));
            return Obey(order);
        }
        _craft = stop >= end || dead ? _craft.Until(_fixed, when) : _craft.To(_fixed, stop);
        if (dead) return Die();
        if (dry)
        {
            _craft = _craft with { Fuel = 0 };
            Log(PassageMomentKind.FuelOut);
            LetGo();
            return null;
        }
        if (peril is { } hit)
        {
            _peril++;
            return Suffer(hit.Hazard, hit.Strength, hit.Dice);
        }
        if (_then is { } onward)
        {
            _then = null;
            Take(onward, 0);
            return null;
        }
        Log(PassageMomentKind.Arrived);
        _turns.Add(_craft);
        return Done(PassageEnd.Arrived);
    }

    /// <summary>O ano da viagem em que quem vai dentro chega ao limite, antes de <paramref name="stop"/>.</summary>
    private double Death(double stop, double endures)
    {
        double all = _craft.AboardTo(stop);
        if (all < endures) return _craft.When(stop) + (endures - all);
        double low = _craft.Tau, high = stop;
        for (int i = 0; i < 60; i++)
        {
            double mid = (low + high) / 2;
            if (_craft.AboardTo(mid) < endures) low = mid; else high = mid;
        }
        return _craft.When(high);
    }

    private Passage Die(PassageEnd end = PassageEnd.Died)
    {
        Log(end == PassageEnd.Destroyed ? PassageMomentKind.Destroyed : PassageMomentKind.Died);
        _turns.Add(_craft);
        return Done(end);
    }

    private double Gamma => _craft.Route is { } route ? route.At(_craft.Tau).Gamma : _craft.DriftGamma;

    /// <summary>O perigo acontece: tira o que o dado manda e, se sobrou nave e gente, segue.</summary>
    private Passage? Suffer(CraftHazard hazard, double strength, ulong dice)
    {
        if (_ensured) return null;
        if (hazard.BySpeed) strength *= _who.Voyage.At(_who.Voyage.Years / 2).Gamma is > 1 and var fastest ? (Gamma - 1) / (fastest - 1) : 0;
        double Roll(Span s) => strength * CosmosMath.Range(ref dice, s.Min, s.Max);
        double hull = Roll(hazard.Hull), fuel = Math.Min(1, Roll(hazard.Fuel)) * _craft.Fuel, support = Math.Min(1, Roll(hazard.Support)) * _craft.Support, health = Roll(hazard.Health),
            days = Roll(hazard.DelayDays), off = Roll(hazard.OffKm);
        _moments.Add(new PassageMoment(Ms(_craft.Now), PassageMomentKind.Hazard, hazard.Id, hull, fuel / _fixed.TripFuel, support, health, days, off));
        _offKm += off;
        _craft = _craft with
        {
            Hull = _craft.Hull - hull,
            Fuel = _craft.Fuel - fuel,
            Support = _craft.Support - support,
            Health = _craft.Health - health,
            Owed = _craft.Route is null ? 0 : _craft.Owed + days * CosmosEvents.DayMs / Voyage.YearMs,
        };
        return _craft.Hull <= 0 ? Die(PassageEnd.Destroyed) : _craft.Health <= 0 ? Die() : null;
    }

    // ---- à deriva ----

    /// <summary>Sem motor: segue reto, na velocidade em que estava, e passa do destino.</summary>
    private void LetGo()
    {
        var (_, speed, gamma, _, _) = _craft.Route!.At(_craft.Tau);
        _craft = _craft with { Drift = _craft.Place, Start = _craft.Now, From = 0, Tau = 0, Delayed = 0, Owed = 0, DriftSpeed = speed, DriftGamma = speed > 0 ? gamma : 1, Route = null };
        _then = null;
    }

    private Passage? Drift()
    {
        double from = _craft.Start, dies = _craft.Now + Endures * _craft.DriftGamma, stop = Math.Min(dies, Math.Max(_craft.Now, from + _rules.DriftYears));
        bool found = false;
        if (!_barred && !_found && Meeting(from) is var met && met >= _craft.Now && met < stop) (stop, found) = (met, true);
        if (NextOrder(stop) is { } order)
        {
            _craft = _craft.Until(_fixed, Year(order.AtMs));
            return Obey(order);
        }
        _craft = _craft.Until(_fixed, stop);
        if (!found)
        {
            Log(stop >= dies ? PassageMomentKind.Died : PassageMomentKind.GivenUp);
            _turns.Add(_craft);
            return Done(PassageEnd.Adrift);
        }
        _found = true;
        Log(PassageMomentKind.Found);
        var (brake, onward, need) = Return();
        if ((brake?.Years ?? 0) / 2 + onward.Years > 2 * _rules.DriftYears) // longe demais: quem o achou o leva para outro lugar
        {
            _turns.Add(_craft);
            return Done(PassageEnd.Adrift);
        }
        _craft = _craft with { Fuel = Math.Max(_craft.Fuel, Tank(need) * Math.Max(1, _rules.FuelMargin.Max)), Support = Math.Max(_craft.Support, _stores) };
        Resume();
        return null;
    }

    /// <summary>Quando alguém o acha (ano da viagem), se ninguém o buscar antes.</summary>
    private double Meeting(double from)
    {
        if (_rules.FoundPerYear <= 0) return double.PositiveInfinity;
        double Draw(double since, ulong salt)
        {
            ulong dice = Key("found", _leg, 0, salt);
            return since - CosmosMath.Log(1 - WorldRng.NextDouble(ref dice)) / _rules.FoundPerYear;
        }
        double met = Draw(from, 0);
        return met < _since ? met : _outlook!.Salt is { } salt ? Draw(Math.Max(from, _since), salt) : double.PositiveInfinity;
    }

    /// <summary>Parar e ir do ponto em que está até o destino, e a rapidez que isso pede.</summary>
    private (Voyage? Brake, Voyage Onward, double Burn) Return()
    {
        var trip = _who.Voyage;
        var brake = _craft.DriftSpeed > 0 ? Voyage.Braking(trip, _craft.Drift, _craft.Along, _craft.DriftGamma) : null;
        var onward = trip with { FromLy = brake?.ToLy ?? _craft.Drift };
        return (brake, onward, (brake?.Burn ?? 0) / 2 + onward.Burn);
    }

    private void Resume()
    {
        var (brake, onward, _) = Return();
        _then = brake is null ? null : onward;
        Take(brake ?? onward, brake is null ? 0 : brake.Years / 2);
    }

    private void Take(Voyage route, double tau)
    {
        _craft = On(route, _craft.Now, tau, _craft);
        _perils = Perils(route, ++_leg);
        _peril = 0;
    }

    // ---- ordens ----

    private Passage? Obey(VoyageOrder order)
    {
        _order++;
        Log(PassageMomentKind.Ordered, order.Kind.ToString());
        switch (order.Kind)
        {
            case VoyageOrderKind.Refuel when order.Amount is { } amount: _craft = _craft with { Fuel = _craft.Fuel + amount * _fixed.TripFuel }; break;
            case VoyageOrderKind.Refuel: Fill(); break;
            case VoyageOrderKind.Repair: _craft = _craft with { Hull = 1, Support = Math.Max(_craft.Support, _stores) }; break;
            case VoyageOrderKind.Fault when _rules.Hazards.FirstOrDefault(h => h.Id == order.Hazard) is { } hazard:
                if (Suffer(hazard, 1, Key(hazard.Id, -1, order.AtMs, 0)) is { } over) return over;
                break;
            case VoyageOrderKind.Divert:
                _cell = order is { X: { } x, Y: { } y } ? (x, y) : null;
                _away = _cell is null;
                break;
            case VoyageOrderKind.Ensure:
                (_ensured, _barred) = (true, false);
                Fill();
                _craft = _craft with { Hull = Math.Max(_craft.Hull, 0.05), Support = Math.Max(_craft.Support, _stores), Health = Math.Max(_craft.Health, 0.05) };
                break;
            case VoyageOrderKind.Prevent:
                (_ensured, _barred) = (false, true);
                if (_craft.Route is not null) LetGo();
                break;
        }
        if (_craft.Route is null && !_barred && Reach >= Return().Burn - 1e-9) Resume();
        return null;
    }

    private void Fill()
    {
        double need = _craft.Route is { } route ? route.Burn - route.At(_craft.Tau).Burned + (_then?.Burn ?? 0) : Return().Burn;
        _craft = _craft with { Fuel = Math.Max(_craft.Fuel, Tank(need) * Math.Max(1, _rules.FuelMargin.Max)) };
    }

    // ---- os perigos ----

    private ulong Key(string of, int leg, long at, ulong salt)
    {
        ulong rng = CosmosMath.Mix(CosmosMath.Mix(_world.Seed, Dice), unchecked((long)salt));
        foreach (char c in $"{_who.Id}|{of}") rng = CosmosMath.Mix(rng, c);
        return CosmosMath.Mix(CosmosMath.Mix(rng, leg), at);
    }

    /// <summary>O que espera a nave nesta perna, em ordem: o do mundo e, num outro futuro, o dele.</summary>
    private List<Peril> Perils(Voyage route, int leg)
    {
        var all = new List<Peril>();
        double distance = route.DistanceLy;
        if (distance <= 0) return all;
        int stretches = (int)Math.Clamp(Math.Ceiling(distance / _rules.StretchLy), 1, MaxStretches);
        foreach (var hazard in _rules.Hazards)
        {
            if (hazard.NearStarLy is { } near)
            {
                foreach (var (ly, apart, star) in _world.StarsAlong(route.FromLy, route.ToLy, near))
                    foreach (bool other in _outlook is null ? [false] : new[] { false, true })
                        all.Add(new Peril(route.YearsAt(ly), hazard, 1 - apart / near, Key(hazard.Id, leg, unchecked((long)star), 0), other));
                continue;
            }
            Draw(hazard, 0, false);
            if (_outlook?.Salt is { } salt) Draw(hazard, salt, true);
        }
        all.Sort((a, b) => a.Tau != b.Tau ? a.Tau.CompareTo(b.Tau) : a.Hazard.Id != b.Hazard.Id ? string.CompareOrdinal(a.Hazard.Id, b.Hazard.Id) : a.Dice.CompareTo(b.Dice));
        return all;

        void Draw(CraftHazard hazard, ulong salt, bool other)
        {
            double length = distance / stretches, share = 1 - hazard.ByQuality * _who.Quality, before = 0;
            for (int i = 0; i < stretches; i++)
            {
                double aboard = hazard.PerYear > 0 ? route.At(route.YearsAt((i + 1) * length)).Aboard : 0;
                ulong dice = Key(hazard.Id, leg, i, salt);
                int count = CosmosMath.Poisson(ref dice, (hazard.PerLy * length + hazard.PerYear * (aboard - before)) * share);
                before = aboard;
                for (int n = 0; n < count; n++)
                {
                    double at = route.YearsAt((i + WorldRng.NextDouble(ref dice)) * length);
                    all.Add(new Peril(at, hazard, 1, CosmosMath.Mix(dice, n), other));
                }
            }
        }
    }
}
