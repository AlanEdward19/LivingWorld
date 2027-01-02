using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Crime;

/// <summary>#1020: os lugares por onde a guarda de uma cidade passa, na ordem de quem varre o mapa em faixas: as casas com gente e teto e as bancas. Fica pronto de uma
/// pergunta para a outra (o guarda pergunta a cada parada), então achar o próximo lugar é olhar uns poucos à frente. Se a banca fechou, confere-se na hora.</summary>
internal sealed class WatchRound
{
    private readonly record struct Stop(int Band, int Along, int X) : IComparable<Stop>
    {
        public static Stop Of(CellCoord at, int stride)
        {
            int band = at.X / stride;
            return new(band, band % 2 == 0 ? at.Y : -at.Y, at.X);
        }

        public int CompareTo(Stop other) => Band != other.Band ? Band.CompareTo(other.Band) : Along != other.Along ? Along.CompareTo(other.Along) : X.CompareTo(other.X);
    }

    private readonly int _stride;
    private Stop[] _order = [];
    private (CellCoord At, Workplace? Shop, int Pm)[] _places = []; // sem banca = casa; o mesmo lugar pode aparecer mais de uma vez, sempre seguidas; #1367: Pm, de cada mil passadas, em quantas a ronda para ali
    private int _count;
    private (long Homes, long Residents, int Shops) _stamp = (-1, -1, -1);

    internal WatchRound(int stride) => _stride = stride;

    internal int Stride => _stride;

    /// <summary>Refaz a lista se as casas, os moradores ou as bancas mudaram desde a última vez, nos mesmos vetores.</summary>
    internal WatchRound UpTo((long Homes, long Residents, int Shops) stamp, List<Household> homes, List<Workplace> shops, CityId city, NeighborhoodRules? areas = null)
    {
        if (_stamp == stamp) return this;
        (_stamp, _count) = (stamp, 0);
        if (_order.Length < homes.Count + shops.Count)
        {
            _order = new Stop[(homes.Count + shops.Count) * 5 / 4 + 4];
            _places = new (CellCoord, Workplace?, int)[_order.Length];
        }
        foreach (var home in homes) if (home.City == city && !home.IsEmpty && !home.IsHomeless) Add(home.Location, null, areas);
        foreach (var shop in shops) if (shop.City == city) Add(shop.Location, shop, areas);
        Array.Sort(_order, _places, 0, _count);
        return this;
    }

    private void Add(CellCoord at, Workplace? shop, NeighborhoodRules? areas)
    {
        _order[_count] = Stop.Of(at, _stride);
        _places[_count++] = (at, shop, areas is null ? 1000 : (int)Math.Round(areas.PatrolAt(at) * 1000));
    }

    /// <summary>A partir de <paramref name="here"/>, o lugar de número <paramref name="skip"/> (de zero) entre os que ficam a uma faixa ou mais; com menos que isso, o
    /// último deles; sem nenhum longe (vila pequena), o primeiro de todos. <paramref name="back"/>: a volta ao contrário. Nulo = não há outro lugar. #1367: no bairro que a ronda
    /// esquece, alguns lugares ficam de fora hoje; quais, muda com <paramref name="day"/>.</summary>
    internal CellCoord? Next(CellCoord here, bool back, int skip, long day = 0)
    {
        if (_count == 0) return null;
        int found = Array.BinarySearch(_order, 0, _count, Stop.Of(here, _stride));
        int start = found >= 0 ? found : back ? ~found - 1 : ~found;
        CellCoord? next = null, far = null;
        for (int k = 0; k < _count; k++)
        {
            int i = back ? start - k : start + k;
            if (i < 0) i += _count;
            else if (i >= _count) i -= _count;
            var (at, shop, pm) = _places[i];
            if (at == here || at == far || shop is { Closed: true } || pm < 1000 && (int)(StableHash.Mix(((long)at.X << 42) ^ ((long)at.Y << 21) ^ day) % 1000) >= pm) continue;
            next ??= at;
            if (Math.Max(Math.Abs(at.X - here.X), Math.Abs(at.Y - here.Y)) < _stride) continue;
            far = at;
            if (skip-- == 0) break;
        }
        return far ?? next;
    }
}
