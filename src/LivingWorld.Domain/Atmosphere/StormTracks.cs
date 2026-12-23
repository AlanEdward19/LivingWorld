using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311: nascimento, caminho e fim das tempestades. O dia em que ela nasce e a semente decidem tudo: a mesma pergunta dá a
/// mesma resposta em qualquer ordem, sem guardar estado.</summary>
internal sealed class StormTracks
{
    private const long StreamKey = 0x5702_0311;
    /// <summary>Vida máxima em horas, não em dias do planeta: o dia dele pode ter 6 h ou 240 h.</summary>
    private const int MaxLifeHours = 480;
    private const int MaxPerDay = 1024; // vagas de id por dia do planeta

    private readonly PlanetClimate _climate;
    private readonly StormRules _rules;
    private readonly WorldRng _rng;
    private readonly double _hoursPerDay, _daysPerYear;

    // [mês]: nascimentos esperados por dia e a soma acumulada por célula, para sortear o lugar
    private readonly double[][] _tropical = new double[12][], _cyclone = new double[12][];
    private readonly double[][] _shear = new double[12][];
    private readonly double _seaShift; // da temperatura do mar daqui para a do planeta de referência
    private readonly Dictionary<long, Storm[]> _born = [];
    private readonly int _lookBackDays;

    public StormTracks(PlanetClimate climate, StormRules rules, ulong seed, double hoursPerDay, double daysPerYear)
    {
        _climate = climate; _rules = rules; _hoursPerDay = hoursPerDay; _daysPerYear = daysPerYear;
        _rng = new WorldRng(seed).Derive(StreamKey);
        _lookBackDays = (int)Math.Ceiling(MaxLifeHours / hoursPerDay) + 1;
        var g = climate.Geography;
        double warmSum = 0, warmArea = 0;
        for (int i = 0; i < g.Count; i++)
        {
            if (g.Land[i] || Math.Abs(g.LatitudeOf(i / g.Width)) > 20) continue;
            for (int m = 0; m < 12; m++) warmSum += g.Cos[i / g.Width] * climate.SeaLevelC[m][i] / 12;
            warmArea += g.Cos[i / g.Width];
        }
        _seaShift = warmArea > 0 ? rules.ReferenceTropicalSeaC - warmSum / warmArea : 0;
        for (int m = 0; m < 12; m++)
        {
            double[] tropical = new double[g.Count], cyclone = new double[g.Count], shear = new double[g.Count];
            double sumT = 0, sumC = 0;
            for (int row = 0; row < g.Height; row++)
            {
                double area = g.Dx[row] * g.Dy / 1e13; // em 10 milhões de km²
                for (int col = 0; col < g.Width; col++)
                {
                    int i = row * g.Width + col;
                    int up = Math.Max(0, row - 2) * g.Width + col, down = Math.Min(g.Height - 1, row + 2) * g.Width + col;
                    shear[i] = Math.Abs(climate.SeaLevelC[m][up] - climate.SeaLevelC[m][down]) / (4 * g.Dy) * 1e6;
                    sumT += tropical[i] = area * rules.TropicalSeedsPerDay * Genesis(g, i, m, shear[i]);
                    sumC += cyclone[i] = area * rules.CycloneSeedsPerDay * climate.Storminess[m][i];
                }
            }
            double a = 0, b = 0;
            for (int i = 0; i < g.Count; i++) { tropical[i] = a += tropical[i]; cyclone[i] = b += cyclone[i]; }
            (_tropical[m], _cyclone[m], _shear[m]) = (tropical, cyclone, shear);
        }
    }

    /// <summary>A temperatura do mar na escala do planeta de referência; abaixo do piso absoluto, mar frio.</summary>
    private double Relative(double seaC) => seaC < _rules.TropicalFloorSeaC ? Math.Min(seaC, _rules.TropicalMinSeaC - 6) : seaC + _seaShift;

    /// <summary>Condição de nascer um furacão na célula (0–1): mar quente, longe do equador, ar úmido, pouco cisalhamento.</summary>
    private double Genesis(PlanetGeography g, int i, int month, double shear)
    {
        double lat = Math.Abs(g.LatitudeOf(i / g.Width));
        if (g.Land[i] || lat < _rules.TropicalMinLatitudeDeg) return 0;
        double warm = Math.Clamp((Relative(_climate.SeaLevelC[month][i]) - _rules.TropicalMinSeaC) / 1.5, 0, 1);
        double calm = Math.Clamp(1 - shear / _rules.TropicalMaxShear, 0, 1);
        double spin = Math.Min(1, Math.Abs(g.Coriolis[i / g.Width]) / 3.8e-5); // cheio a partir de 15° na Terra
        double moist = Math.Clamp((_climate.Humidity[month][i] - 0.45) / 0.2, 0, 1);
        return warm * calm * spin * moist;
    }

    /// <summary>Esperado de nascimentos por 24 h no mês (furacões e afins, ciclones).</summary>
    public (double Tropical, double Cyclone) ExpectedPerDay(int month) => (_tropical[month][^1], _cyclone[month][^1]);

    /// <summary>As tempestades vivas em algum momento entre as duas horas.</summary>
    public List<Storm> Between(double fromHour, double toHour)
    {
        var found = new List<Storm>();
        long first = (long)Math.Floor(fromHour / _hoursPerDay) - _lookBackDays, last = (long)Math.Floor(toHour / _hoursPerDay);
        for (long day = first; day <= last; day++)
            foreach (var storm in BornOn(day))
                if (storm.BornHour <= toHour && storm.EndHour >= fromHour) found.Add(storm);
        return found;
    }

    public Storm[] BornOn(long day)
    {
        lock (_born)
        {
            if (_born.TryGetValue(day, out var known)) return known;
            if (_born.Count >= 20 * _lookBackDays) _born.Clear();
            return _born[day] = Create(day);
        }
    }

    private Storm[] Create(long day)
    {
        ulong stream = _rng.DeriveState(day);
        double year = day / _daysPerYear, season = (year - Math.Floor(year)) * 12;
        // o mês é sorteado entre os dois vizinhos, então a estação muda aos poucos
        double x = season - 0.5;
        int month = (int)Math.Floor(x);
        if (WorldRng.NextDouble(ref stream) < x - month) month++;
        month = ((month % 12) + 12) % 12;
        var storms = new List<Storm>();
        foreach (bool tropical in new[] { true, false })
        {
            var cumulative = tropical ? _tropical[month] : _cyclone[month];
            int count = Poisson(cumulative[^1] * _hoursPerDay / 24, ref stream); // as regras contam por 24 h
            for (int k = 0; k < count && storms.Count < MaxPerDay; k++)
            {
                double pick = WorldRng.NextDouble(ref stream) * cumulative[^1];
                int cell = Array.BinarySearch(cumulative, pick);
                if (cell < 0) cell = ~cell;
                cell = Math.Min(cell, cumulative.Length - 1);
                long id = day * MaxPerDay + storms.Count;
                double hour = (day + WorldRng.NextDouble(ref stream)) * _hoursPerDay;
                ulong own = _rng.Derive(day).DeriveState(k * 2 + (tropical ? 1 : 2));
                var track = tropical ? TropicalTrack(cell, hour, ref own) : CycloneTrack(cell, hour, month, ref own);
                if (track.Count > 1) storms.Add(new Storm(id, tropical, track));
            }
        }
        return [.. storms];
    }

    private double YearFraction(double hour)
    {
        double year = hour / _hoursPerDay / _daysPerYear;
        return year - Math.Floor(year);
    }

    /// <summary>O furacão: vai com o vento e deriva para o polo (efeito beta), ganha força sobre mar quente rumo ao vento potencial da
    /// temperatura do mar, perde em terra e em mar frio, e acaba quando o vento cai abaixo de uma depressão fraca.</summary>
    private List<StormFix> TropicalTrack(int cell, double hour, ref ulong rng)
    {
        var g = _climate.Geography;
        double lat = g.LatitudeOf(cell / g.Width) + (WorldRng.NextDouble(ref rng) - 0.5) * 180.0 / g.Height;
        double lon = g.LongitudeOf(cell % g.Width) + (WorldRng.NextDouble(ref rng) - 0.5) * 360.0 / g.Width;
        double wind = _rules.TropicalSeedWindMs, reach = 0.25 + 0.7 * WorldRng.NextDouble(ref rng); // ar seco e mistura: poucos chegam ao potencial
        double wobbleU = 0, wobbleV = 0, kmPerDeg = 2 * Math.PI * g.RadiusM / 1000 / 360;
        var track = new List<StormFix>();
        for (int step = 0; step < MaxLifeHours / Storm.StepHours; step++)
        {
            int i = g.IndexOf(lat, lon);
            double season = YearFraction(hour);
            double u = PlanetClimate.AtYear(_climate.U, i, season) * _rules.SteeringShare, v = 0; // na camada funda o vento norte–sul se anula (a célula volta por cima)
            // variação do vento de grande escala: AR(1) de ~2 dias
            wobbleU = 0.88 * wobbleU + 1.2 * (WorldRng.NextDouble(ref rng) + WorldRng.NextDouble(ref rng) - 1);
            wobbleV = 0.88 * wobbleV + 1.0 * (WorldRng.NextDouble(ref rng) + WorldRng.NextDouble(ref rng) - 1);
            double pole = lat >= 0 ? 1 : -1;
            u += wobbleU - 0.5 * _rules.BetaDriftMs;
            v += wobbleV + pole * _rules.BetaDriftMs;
            track.Add(new StormFix(hour, lat, Storm.Wrap(lon), wind, _rules.TropicalRadiusKm * (0.6 + 0.4 * Math.Min(1, wind / _rules.HurricaneWindMs)), Heading(u, v)));
            if (wind < 0.75 * _rules.TropicalSeedWindMs || Math.Abs(lat) > 70) break;

            // força
            double sea = Relative(PlanetClimate.AtYear(_climate.SeaLevelC, i, season));
            if (g.Land[i])
                wind = _rules.LandResidualWindMs * 0.6 + (wind - _rules.LandResidualWindMs * 0.6) * DeterministicMath.Exp(-_rules.LandDecayPerHour * Storm.StepHours);
            else if (sea < _rules.TropicalMinSeaC)
                wind *= DeterministicMath.Exp(-_rules.ColdSeaDecayPerDay * Math.Min(1.5, (_rules.TropicalMinSeaC - sea) / 3) * Storm.StepHours / 24);
            else
            {
                double potential = _rules.PotentialBaseMs + _rules.PotentialSpanMs * DeterministicMath.Exp(_rules.PotentialPerC * (sea - 30));
                double calm = Math.Clamp(1.3 - AtMonth(_shear, i, season) / _rules.TropicalMaxShear, 0.1, 1);
                wind += (potential * reach * calm - wind) * Math.Min(1, _rules.IntensificationPerDay * Storm.StepHours / 24);
            }
            // caminho
            double km = Storm.StepHours * 3.6;
            lat += v * km / kmPerDeg;
            lon += u * km / (kmPerDeg * Math.Max(0.15, DeterministicMath.CosTurns(lat / 360)));
            hour += Storm.StepHours;
        }
        return track;
    }

    private static double AtMonth(double[][] months, int cell, double season) => months[Math.Min(11, (int)(season * 12))][cell];

    /// <summary>O ciclone das latitudes médias: nasce onde a temperatura cai depressa para o polo, anda com o vento térmico (leste,
    /// quando o polo é mais frio) e um pouco para o polo, cresce e se enche.</summary>
    private List<StormFix> CycloneTrack(int cell, double hour, int month, ref ulong rng)
    {
        var g = _climate.Geography;
        double lat = g.LatitudeOf(cell / g.Width), lon = g.LongitudeOf(cell % g.Width) + (WorldRng.NextDouble(ref rng) - 0.5) * 360.0 / g.Width;
        double life = _rules.CycloneLifeDays * (0.6 + 0.8 * WorldRng.NextDouble(ref rng)), size = 0.6 + 0.8 * WorldRng.NextDouble(ref rng);
        double peak = _rules.CycloneMaxWindMs * (0.45 + 0.55 * WorldRng.NextDouble(ref rng)) * (0.5 + 0.5 * _climate.Storminess[month][cell]);
        double poleward = 0.1 + 0.4 * WorldRng.NextDouble(ref rng), speed = _rules.CycloneSpeedMs * (0.7 + 0.6 * WorldRng.NextDouble(ref rng));
        double kmPerDeg = 2 * Math.PI * g.RadiusM / 1000 / 360;
        int steps = Math.Max(2, (int)Math.Round(life * 24 / Storm.StepHours));
        var track = new List<StormFix>(steps + 1);
        for (int step = 0; step <= steps; step++)
        {
            double age = (double)step / steps, strength = DeterministicMath.SinTurns(Math.Min(0.25, age / 0.45 * 0.25) + Math.Max(0, age - 0.45) / 0.55 * 0.25);
            double u = speed * (1 - 0.6 * age), v = (lat >= 0 ? 1 : -1) * speed * poleward * (Math.Abs(lat) > 75 ? 0 : 1);
            track.Add(new StormFix(hour, lat, Storm.Wrap(lon), 5 + (peak - 5) * strength, _rules.CycloneRadiusKm * size * (0.4 + 0.6 * Math.Min(1, age / 0.45)), Heading(u, v)));
            double km = Storm.StepHours * 3.6;
            lat = Math.Clamp(lat + v * km / kmPerDeg, -85, 85);
            lon += u * km / (kmPerDeg * Math.Max(0.15, DeterministicMath.CosTurns(lat / 360)));
            hour += Storm.StepHours;
        }
        return track;
    }

    /// <summary>Rumo (graus a partir do norte, sentido horário) da velocidade.</summary>
    internal static double Heading(double east, double north)
    {
        double speed = Math.Sqrt(east * east + north * north);
        if (speed < 1e-9) return 0;
        // arco pelo meio-ângulo: atan2(y, x) = 2·atan(y / (r + x)), com o arco-tangente em série depois de reduzir duas vezes
        double x = north, y = east;
        if (speed + x < 1e-12) return 180;
        double t = y / (speed + x), r = Math.Sqrt(1 + t * t);
        t /= 1 + r; r = Math.Sqrt(1 + t * t); t /= 1 + r; // cada redução divide o ângulo por dois: |t| ≤ 0,2
        double t2 = t * t, atan = t * (1 - t2 * (1.0 / 3 - t2 * (1.0 / 5 - t2 * (1.0 / 7 - t2 * (1.0 / 9 - t2 / 11)))));
        double degrees = 8 * atan * 180 / Math.PI;
        return degrees < 0 ? degrees + 360 : degrees;
    }

    /// <summary>Poisson pelo produto; a média grande (dia longo) entra em parcelas, para o produto não sumir.</summary>
    private static int Poisson(double mean, ref ulong rng)
    {
        int n = 0;
        for (; mean > 0 && n < MaxPerDay; mean -= 30)
        {
            double limit = DeterministicMath.Exp(-Math.Min(mean, 30)), product = WorldRng.NextDouble(ref rng);
            while (product > limit) { product *= WorldRng.NextDouble(ref rng); n++; }
        }
        return n;
    }
}
