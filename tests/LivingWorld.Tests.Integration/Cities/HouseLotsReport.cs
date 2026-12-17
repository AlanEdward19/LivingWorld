using LivingWorld.Api.Periods;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#251 (AD-368): a moradia dos mundos que o jogador cria pelo menu e da vila de código, sem asserção: casas, domicílios por casa, sem
/// casa, m² por pessoa, casas vazias e cômodos jogáveis (<see cref="HouseLotStats"/>), no nascimento e nos anos de <c>LW_HOUSE_YEARS</c>
/// (padrão 0,1,5). Rode com <c>LW_HOUSE_LOTS_OUT=arquivo bash scripts/test.sh --project integration --filter HouseLotsReport</c>;
/// <c>LW_HOUSE_SEEDS</c> (padrão 7,11,99,275,5,42,123,280) e <c>LW_HOUSE_PERIODS</c> (padrão a vila de código e os três do menu) restringem.</summary>
[Trait("Category", "Report")]
public class HouseLotsReport
{
    [Fact]
    public void HouseLotsReport_writes_the_numbers()
    {
        var path = Environment.GetEnvironmentVariable("LW_HOUSE_LOTS_OUT");
        if (string.IsNullOrEmpty(path)) return;
        var years = (Environment.GetEnvironmentVariable("LW_HOUSE_YEARS") ?? "0,1,5").Split(',').Select(int.Parse).ToList();
        var seeds = (Environment.GetEnvironmentVariable("LW_HOUSE_SEEDS") ?? "7,11,99,275,5,42,123,280").Split(',').Select(ulong.Parse).ToList();
        var periods = (Environment.GetEnvironmentVariable("LW_HOUSE_PERIODS") ?? "padrao," + string.Join(',', DefaultPeriodSeeder.PresetIds)).Split(',');
        var lines = new string[periods.Length * seeds.Count][];
        Parallel.For(0, lines.Length, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i =>
        {
            string period = periods[i / seeds.Count];
            ulong seed = seeds[i % seeds.Count];
            var (world, clock) = MenuWorlds.Load(period, seed);
            var mine = new List<string>();
            int done = 0;
            foreach (int mark in years)
            {
                clock.Run(world, (long)(mark - done) * world.Calendar.HoursPerYear);
                done = mark;
                var layout = CityLayoutStats.Measure(world);
                mine.Add(HouseLotStats.Measure(world).Line($"{period} seed={seed} ano={mark}") + string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $" predios={layout.Buildings} sobrepostos={layout.Overlapping} portaSemCaminho={layout.DoorsBlocked} portaSemRua={layout.DoorsOffStreet} ruas={layout.StreetCells} densExtensao={layout.ExtentDensity:F2} casaTrabalho={layout.MeanHomeToWork:F1}"));
            }
            lines[i] = [.. mine];
        });
        File.WriteAllLines(path, lines.SelectMany(l => l));
    }
}
