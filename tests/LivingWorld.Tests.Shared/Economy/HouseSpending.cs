using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Shared.Economy;

/// <summary>#694: o que cada casa gastou, somado de hora em hora. Só conta quem morava ali na hora anterior e continua: quem casa e se muda leva a própria carteira, e isso não é despesa. Contava como se fosse, e a
/// casa de onde a pessoa saiu parecia gastar 16 a 32 mil no mês dos casamentos (um mês custa uns 600 por pessoa).</summary>
public sealed class HouseSpending
{
    private readonly Dictionary<long, Dictionary<long, long>> _purse = []; // casa → as moedas de cada morador na última hora
    private readonly Dictionary<long, long> _spent = [];

    public long Of(long household) => _spent.GetValueOrDefault(household);

    public long Total => _spent.Values.Sum();

    /// <summary>Começa outro mês. As carteiras da última hora continuam.</summary>
    public void Restart() => _spent.Clear();

    public void Hour(WorldState world)
    {
        foreach (var home in world.Households)
        {
            long key = home.Id.Value, before = 0, after = 0;
            var now = home.Members.ToDictionary(m => m.Value, m => world.FindNpc(m)?.Wallet.Amount ?? 0);
            foreach (var (who, had) in _purse.GetValueOrDefault(key) ?? [])
                if (now.TryGetValue(who, out long has)) { before += had; after += has; }
            _spent[key] = _spent.GetValueOrDefault(key) + Math.Max(0, before - after);
            _purse[key] = now;
        }
    }
}
